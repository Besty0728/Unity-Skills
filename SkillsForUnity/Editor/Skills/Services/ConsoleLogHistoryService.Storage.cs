using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal static partial class ConsoleLogHistoryService
    {
        private static void LoadPersistedHistory()
        {
            lock (SyncRoot)
            {
                bool stateReadable = LoadStateLocked(out var state);
                var reader = new RowReader();
                bool readComplete = true;
                long lastSeq = 0;
                if (!TryLoadTailLocked(state, out lastSeq))
                {
                    readComplete = LoadAllLocked(reader);
                    lastSeq = reader.LastSeq;
                }

                _seq = Math.Max(_seq, lastSeq);
                if (_reservedSeq > _seq || (!stateReadable && lastSeq > 0))
                {
                    // The last writer stopped without its final flush (a kill or a crash), or left no readable state:
                    // it may have handed out seqs that never reached the file. Resume above every one of them.
                    _seq = Math.Max(_reservedSeq, _seq + (stateReadable ? 0 : SeqReservationBlock));
                    MarkIncompleteThroughLocked(_seq);
                }
                if (reader.UnreadableRowPending || !readComplete)
                    MarkIncompleteThroughLocked(_seq);

                // Compaction rewrites the file from memory, so it drops unreadable rows, but only after a complete read;
                // it also turns a file the state cannot describe back into one the next load reads only the tail of.
                bool trimmed = EvictOverCapLocked();
                _needsCompact = trimmed || (readComplete && (_uncompactedCorruptRows > 0 || _fileRows < 0));
                _dirty = _needsCompact;
                _finalFlushDone = false;
                ReserveSeqLocked();
            }
        }

        /// <summary>
        /// Loads only the rows in the last <see cref="_tailBytes"/> of the file, when the state shows the file is exactly what
        /// this writer left (same length, no unreadable rows). Older rows stay in the file until a reader needs them.
        /// </summary>
        private static bool TryLoadTailLocked(PersistedState state, out long lastSeq)
        {
            lastSeq = 0;
            if (state == null || !state.fileRows.HasValue || !state.fileBytes.HasValue || !state.fileEvictedRows.HasValue ||
                !state.fileEvictedBytes.HasValue || !state.fileLastSeq.HasValue || string.IsNullOrEmpty(_logPath)) return false;
            long fileRows = state.fileRows.Value, fileBytes = state.fileBytes.Value;
            long evictedRows = state.fileEvictedRows.Value, evictedBytes = state.fileEvictedBytes.Value;
            // A file within the tail is read whole, as every load did before.
            if (fileBytes <= _tailBytes || evictedRows < 0 || evictedRows > fileRows || evictedBytes < 0 || evictedBytes > fileBytes ||
                (evictedRows == 0) != (evictedBytes == 0)) return false;

            var tail = new List<ConsoleLogHistoryRecord>();
            long tailStart = -1;
            try
            {
                using (var stream = OpenLogForRead())
                {
                    // Another length means rows the state does not describe: a kill between an append and its state write.
                    if (stream.Length != fileBytes) return false;
                    if (evictedBytes > 0)
                    {
                        stream.Seek(evictedBytes - 1, SeekOrigin.Begin);
                        if (stream.ReadByte() != '\n') return false;
                    }
                    // Starting one byte early, the first line is the rest of the row the tail begins in, or the newline
                    // just before a tail that begins on a row boundary; either way it is not part of the tail.
                    bool ended = ForEachLine(stream, fileBytes - _tailBytes - 1, fileBytes, (line, offset, length) =>
                    {
                        if (tailStart < 0)
                        {
                            tailStart = offset + length;
                            return true;
                        }
                        var record = ParseRow(line);
                        long previousSeq = tail.Count == 0 ? 0 : tail[tail.Count - 1].seq;
                        // Anything unexpected falls back to the full load, which handles it as every load did before.
                        if (record == null || record.seq <= previousSeq || length != RowBytes(line)) return false;
                        record.ApproximateBytes = length;
                        tail.Add(record);
                        return true;
                    });
                    if (!ended) return false;
                }
            }
            catch
            {
                return false;
            }

            long headRows = fileRows - evictedRows - tail.Count;
            // The same length with another last row: a file this state does not describe, such as a compaction whose
            // rename landed while its state write did not.
            if (tail.Count == 0 || tail[tail.Count - 1].seq != state.fileLastSeq.Value || headRows < 0 || tailStart < evictedBytes ||
                (headRows == 0) != (tailStart == evictedBytes)) return false;

            foreach (var record in tail)
            {
                AppendRecordLocked(record);
                if (!string.IsNullOrEmpty(record.nativeKey)) NativeKeys.Add(record.nativeKey);
            }
            _head = new UnparsedHead { End = tailStart, RetainedOffset = evictedBytes, RetainedRows = headRows, LoadedFromSeq = tail[0].seq };
            _fileRows = fileRows;
            _fileBytes = fileBytes;
            _fileLastSeq = state.fileLastSeq.Value;
            // The previous writer's evictions still in the file: a full load would trim and count exactly these.
            _dropped += evictedRows;
            _evictedSinceCompact = evictedRows;
            _evictedBytesSinceCompact = evictedBytes;
            lastSeq = tail[tail.Count - 1].seq;
            return true;
        }

        /// <summary>Reads every row, as every load did before tail loads. False when the file could not be read to its end.</summary>
        private static bool LoadAllLocked(RowReader reader)
        {
            long rows = 0, measured = 0, length = 0;
            bool readComplete = true;
            if (!string.IsNullOrEmpty(_logPath) && File.Exists(_logPath))
            {
                try
                {
                    length = new FileInfo(_logPath).Length;
                    foreach (var line in File.ReadLines(_logPath))
                    {
                        long bytes = RowBytes(line);
                        measured += bytes;
                        var record = reader.Read(line);
                        if (record == null) continue;
                        record.ApproximateBytes = bytes;
                        AppendRecordLocked(record);
                        if (!string.IsNullOrEmpty(record.nativeKey)) NativeKeys.Add(record.nativeKey);
                        rows++;
                    }
                }
                catch
                {
                    // A temporary file-system failure leaves the service live for new callbacks; the unread rest of
                    // the file is not in memory, so nothing before this point can be proven complete.
                    readComplete = false;
                }
            }
            reader.ApplyLocked();

            // Only rows this writer produced, each measured as it lies in the file, let the next load trust the counts.
            bool exact = readComplete && reader.Clean && measured == length;
            _fileRows = exact ? rows : -1;
            _fileBytes = exact ? length : 0;
            _fileLastSeq = exact ? reader.LastSeq : 0;
            return readComplete;
        }

        /// <summary>Reads the unparsed head first when a reader needs rows after <paramref name="afterSeq"/> that only the file holds.</summary>
        private static void EnsureLoadedAfterLocked(long afterSeq)
        {
            if (_head != null && _head.RetainedRows > 0 && afterSeq + 1 < _head.LoadedFromSeq)
                EnsureCompleteLocked();
        }

        /// <summary>
        /// Parses the head a tail-only load skipped, once. Its retained rows go in front of the records in memory, which
        /// already hold every later row: rows appended since the load are in memory, and pending ones are not in the file.
        /// The rest of the head (evicted rows) only contributes native keys, as a full load's trimmed rows do. False when
        /// the file cannot be read right now: nothing changes, and a later call tries again.
        /// </summary>
        private static bool EnsureCompleteLocked()
        {
            var head = _head;
            if (head == null) return true;
            var reader = new RowReader();
            var retained = new List<ConsoleLogHistoryRecord>();
            var nativeKeys = new List<string>();
            long retainedBytes = 0;
            bool ended;
            try
            {
                using (var stream = OpenLogForRead())
                    ended = ForEachLine(stream, 0, head.End, (line, offset, length) =>
                    {
                        var record = reader.Read(line);
                        if (record == null) return true;
                        if (!string.IsNullOrEmpty(record.nativeKey)) nativeKeys.Add(record.nativeKey);
                        if (offset >= head.RetainedOffset && record.seq < head.LoadedFromSeq)
                        {
                            record.ApproximateBytes = length;
                            retained.Add(record);
                            retainedBytes += length;
                        }
                        return true;
                    });
            }
            catch
            {
                if (!HeadLostLocked(head)) return false;
                // The file is gone or shorter than the head: those rows are not coming back, so they leave the history
                // as a failed load's unread rows do, and the next load reads the whole file instead of trusting counts.
                AbandonHeadRowsLocked(head);
                _head = null;
                _fileRows = -1;
                return true;
            }

            _head = null;
            reader.ApplyLocked();
            foreach (var key in nativeKeys) NativeKeys.Add(key);
            Records.InsertRange(0, retained);
            foreach (var record in retained)
            {
                _bytes += record.ApproximateBytes;
                CountManagedLocked(record, 1);
            }
            if (!ended || !reader.Clean || retained.Count != head.RetainedRows || retainedBytes != head.End - head.RetainedOffset)
            {
                // The file is not what the state described: serve the readable rows and rewrite the file from memory.
                if (reader.UnreadableRowPending || !ended) MarkIncompleteThroughLocked(head.LoadedFromSeq - 1);
                _fileRows = -1;
                _needsCompact = true;
                _dirty = true;
                EvictOverCapLocked();
            }
            return true;
        }

        /// <summary>Whether the head's rows are gone for good: the file is missing or shorter than the head.</summary>
        private static bool HeadLostLocked(UnparsedHead head)
        {
            try
            {
                var file = new FileInfo(_logPath);
                return !file.Exists || file.Length < head.End;
            }
            catch
            {
                return false;
            }
        }

        private static void MarkIncompleteThroughLocked(long seq)
        {
            if (seq > _incompleteThroughSeq) _incompleteThroughSeq = seq;
        }

        /// <summary>Persists a reservation a block ahead of the live counter; on failure the next flush retries.</summary>
        private static void ReserveSeqLocked()
        {
            if (string.IsNullOrEmpty(_statePath)) return;
            _reservedSeq = _seq + SeqReservationBlock;
            try
            {
                WriteStateLocked();
            }
            catch
            {
                // No logging: this can run inside a log callback.
                _persistenceFailed = true;
                _dirty = true;
            }
        }

        private static void AppendRecordLocked(ConsoleLogHistoryRecord record)
        {
            Records.Add(record);
            _bytes += record.ApproximateBytes;
            CountManagedLocked(record, 1);
        }

        private static long RetainedRowsLocked() => Records.Count + (_head?.RetainedRows ?? 0);

        private static long RetainedBytesLocked() => _bytes + (_head == null || _head.RetainedRows == 0 ? 0 : _head.End - _head.RetainedOffset);

        private static bool EvictOverCapLocked()
        {
            bool evicted = false;
            while ((RetainedRowsLocked() > MaxEntries || RetainedBytesLocked() > MaxBytes) && EvictOldestLocked())
                evicted = true;
            return evicted;
        }

        /// <summary>
        /// Evicts the oldest retained row: from the unparsed head while it has any (its size read from the file, CLR-only
        /// I/O that is safe on the log callback thread), else from memory. Evicted rows stay in the file until compaction.
        /// False when nothing could be evicted.
        /// </summary>
        private static bool EvictOldestLocked()
        {
            long bytes;
            var head = _head;
            if (head != null && head.RetainedRows > 0)
            {
                long length;
                try
                {
                    length = MeasureHeadRowLocked(head);
                }
                catch
                {
                    // The file cannot be read right now: stay over the cap and retry with the next record. Only rows gone
                    // for good, or an overflow past the slack compaction already allows, make the head give its rows up.
                    if (!HeadLostLocked(head) && !OverflowPastSlackLocked()) return false;
                    length = 0;
                }
                if (length <= 0)
                {
                    AbandonHeadRowsLocked(head);
                    return true;
                }
                bytes = length;
                head.RetainedOffset += length;
                head.RetainedRows--;
                head.OldestSeq = 0;
            }
            else if (Records.Count > 0)
            {
                var removed = Records[0];
                Records.RemoveAt(0);
                _bytes -= removed.ApproximateBytes;
                CountManagedLocked(removed, -1);
                bytes = removed.ApproximateBytes;
            }
            else
            {
                return false;
            }
            _dropped++;
            _evictedSinceCompact++;
            _evictedBytesSinceCompact += bytes;
            return true;
        }

        private static bool OverflowPastSlackLocked()
        {
            return RetainedRowsLocked() > MaxEntries + CompactEvictionCount || RetainedBytesLocked() > MaxBytes + CompactEvictionBytes;
        }

        /// <summary>The head's retained rows are lost: they leave the served history as if evicted, and windows reaching back to them are incomplete.</summary>
        private static void AbandonHeadRowsLocked(UnparsedHead head)
        {
            _dropped += head.RetainedRows;
            _evictedSinceCompact += head.RetainedRows;
            _evictedBytesSinceCompact += head.End - head.RetainedOffset;
            MarkIncompleteThroughLocked(head.LoadedFromSeq - 1);
            head.RetainedOffset = head.End;
            head.RetainedRows = 0;
            head.OldestSeq = 0;
        }

        /// <summary>
        /// The seq of the oldest retained row; after a tail-only load it is read from the head of the file. While that row
        /// cannot be read, the first loaded seq stands in, so windows reaching back past it report incomplete.
        /// </summary>
        private static long OldestSeqLocked()
        {
            var head = _head;
            if (head != null && head.RetainedRows > 0)
            {
                if (head.OldestSeq == 0 && TryReadHeadSeqLocked(head, out long seq) && seq > 0 && seq < head.LoadedFromSeq)
                    head.OldestSeq = seq;
                return head.OldestSeq > 0 ? head.OldestSeq : head.LoadedFromSeq;
            }
            return Records.Count == 0 ? _seq + 1 : Records[0].seq;
        }

        /// <summary>
        /// Byte length, newline included, of the row at the head's RetainedOffset, scanned forward through the head's chunk;
        /// 0 when no row ends before the tail (the file is not what the state described). Throws when the file cannot be read.
        /// </summary>
        private static long MeasureHeadRowLocked(UnparsedHead head)
        {
            for (long position = head.RetainedOffset; position < head.End; position = head.ChunkStart + head.ChunkLength)
            {
                if (!HeadChunkHolds(head, position)) ReadHeadChunk(head, position);
                int from = (int)(position - head.ChunkStart);
                int newline = Array.IndexOf(head.Chunk, (byte)'\n', from, head.ChunkLength - from);
                if (newline >= 0) return head.ChunkStart + newline + 1 - head.RetainedOffset;
            }
            return 0;
        }

        /// <summary>The seq of the row at the head's RetainedOffset, read from the row's start: this writer puts seq first.</summary>
        private static bool TryReadHeadSeqLocked(UnparsedHead head, out long seq)
        {
            seq = 0;
            try
            {
                long offset = head.RetainedOffset;
                if (!HeadChunkHolds(head, offset)) ReadHeadChunk(head, offset);
                int from = (int)(offset - head.ChunkStart);
                int newline = Array.IndexOf(head.Chunk, (byte)'\n', from, head.ChunkLength - from);
                string rowStart = SkillsCommon.Utf8NoBom.GetString(head.Chunk, from, (newline >= 0 ? newline : head.ChunkLength) - from);
                _parsedRows++;
                using (var reader = new JsonTextReader(new StringReader(rowStart)))
                {
                    if (!reader.Read() || reader.TokenType != JsonToken.StartObject) return false;
                    while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                    {
                        if ((string)reader.Value != "seq")
                        {
                            reader.Skip();
                            continue;
                        }
                        if (!reader.Read() || reader.TokenType != JsonToken.Integer) return false;
                        seq = Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture);
                        return true;
                    }
                }
                return false;
            }
            catch
            {
                // No logging: this can run inside a log callback.
                return false;
            }
        }

        private static bool HeadChunkHolds(UnparsedHead head, long position)
        {
            return head.ChunkLength > 0 && position >= head.ChunkStart && position < head.ChunkStart + head.ChunkLength;
        }

        private static void ReadHeadChunk(UnparsedHead head, long offset)
        {
            if (head.Chunk == null || head.Chunk.Length != _headChunkBytes) head.Chunk = new byte[_headChunkBytes];
            // Empty until the read below completes, so a failure halfway leaves no stale slice behind.
            head.ChunkLength = 0;
            int count = (int)Math.Min(head.Chunk.Length, head.End - offset);
            using (var stream = OpenLogForRead())
            {
                stream.Seek(offset, SeekOrigin.Begin);
                for (int read = 0; read < count;)
                {
                    int n = stream.Read(head.Chunk, read, count - read);
                    if (n <= 0) throw new EndOfStreamException();
                    read += n;
                }
            }
            head.ChunkStart = offset;
            head.ChunkLength = count;
        }

        /// <summary>
        /// Calls <paramref name="row"/> with each newline-terminated line in [<paramref name="start"/>, <paramref name="end"/>)
        /// of the stream, with its offset and its byte length, newline included. False when <paramref name="row"/> stops the
        /// scan or the range does not end with a newline; throws when the stream ends before <paramref name="end"/>.
        /// </summary>
        private static bool ForEachLine(Stream stream, long start, long end, Func<string, long, int, bool> row)
        {
            var buffer = new byte[ReadChunkBytes];
            long bufferOffset = start;
            int filled = 0;
            stream.Seek(start, SeekOrigin.Begin);
            while (bufferOffset + filled < end)
            {
                // The carried-over start of a row fills the buffer: make room for the rest of it.
                if (filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                int read = stream.Read(buffer, filled, (int)Math.Min(buffer.Length - filled, end - bufferOffset - filled));
                if (read <= 0) throw new EndOfStreamException();
                int lineStart = 0;
                int scanFrom = filled;
                filled += read;
                int newline;
                while ((newline = Array.IndexOf(buffer, (byte)'\n', scanFrom, filled - scanFrom)) >= 0)
                {
                    int length = newline + 1 - lineStart;
                    if (!row(DecodeLine(buffer, lineStart, length), bufferOffset + lineStart, length)) return false;
                    lineStart = scanFrom = newline + 1;
                }
                if (lineStart > 0)
                {
                    Buffer.BlockCopy(buffer, lineStart, buffer, 0, filled - lineStart);
                    filled -= lineStart;
                    bufferOffset += lineStart;
                }
            }
            return filled == 0;
        }

        /// <summary>The text of a line whose <paramref name="length"/> includes its newline, without that newline or a CR before it.</summary>
        private static string DecodeLine(byte[] buffer, int start, int length)
        {
            int text = length - 1;
            if (text > 0 && buffer[start + text - 1] == '\r') text--;
            return SkillsCommon.Utf8NoBom.GetString(buffer, start, text);
        }

        private static FileStream OpenLogForRead()
        {
            if (_failReadsForTests) throw new IOException("Simulated read failure.");
            return new FileStream(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        private static JsonSerializer CreateRowSerializer()
        {
            var serializer = JsonSerializer.CreateDefault(SkillsCommon.JsonSettings);
            // JsonConvert.DeserializeObject sets this too: content after the object (two rows glued together) is unreadable.
            serializer.CheckAdditionalContent = true;
            return serializer;
        }

        private static ConsoleLogHistoryRecord ParseRow(string line)
        {
            _parsedRows++;
            try
            {
                using (var reader = new JsonTextReader(new StringReader(line)))
                    return RowSerializer.Deserialize<ConsoleLogHistoryRecord>(reader);
            }
            catch
            {
                return null;
            }
        }
    }
}

// Producer:Betsy
