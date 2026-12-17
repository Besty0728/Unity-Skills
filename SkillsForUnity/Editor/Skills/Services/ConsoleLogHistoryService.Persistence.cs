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
        private static void FlushWhenDue()
        {
            if (_finalFlushDone)
            {
                // A final flush ran but this domain lives on; take the reservation up again before serving more seqs.
                lock (SyncRoot)
                {
                    _finalFlushDone = false;
                    ReserveSeqLocked();
                }
            }
            if (!_dirty || DateTime.UtcNow.Ticks < _nextFlushUtcTicks) return;
            FlushNow(final: false, deferCompaction: EditorApplication.isPlayingOrWillChangePlaymode);
        }

        private static void FinalFlush() => FlushNow(final: true);

        private static void OnDomainUnload(object sender, EventArgs e) => FlushNow(final: true);

        /// <summary>
        /// Persists pending records, then the state. A final flush also releases the seq reservation: it is the last
        /// write of a domain whose history nobody reads any more, so the next domain continues exactly at its seq.
        /// </summary>
        private static void FlushNow(bool final, bool deferCompaction = false)
        {
            lock (SyncRoot)
            {
                if (!_dirty && !final) return;
                try
                {
                    if (_dirty)
                    {
                        if (!(_needsCompact || CompactionDueLocked(deferCompaction)))
                        {
                            AppendPendingPersistenceLocked();
                        }
                        // The rewrite is made from memory, so the rows a tail-only load left in the file are read first.
                        else if (EnsureCompleteLocked())
                        {
                            RewritePersistenceLocked();
                            _uncompactedCorruptRows = 0;
                            _evictedSinceCompact = 0;
                            _evictedBytesSinceCompact = 0;
                        }
                        else if (_needsCompact)
                        {
                            // Only a rewrite is safe now and the file cannot be read: keep everything in memory, retry later.
                            ReleasePendingLinesLocked();
                            _persistenceFailed = true;
                            _nextFlushUtcTicks = DateTime.UtcNow.Ticks + FlushIntervalTicks;
                            return;
                        }
                        else
                        {
                            // The compaction waits for a readable file; meanwhile the rows are appended as before it was due.
                            AppendPendingPersistenceLocked();
                        }
                        ReleasePendingLinesLocked();
                        PendingPersistence.Clear();
                        _needsCompact = false;
                    }

                    if (final)
                    {
                        _reservedSeq = _seq;
                        _finalFlushDone = true;
                    }
                    else if (_reservedSeq < _seq + SeqReservationBlock / 2)
                    {
                        _reservedSeq = _seq + SeqReservationBlock;
                    }
                    WriteStateLocked();
                    _dirty = false;
                    _persistenceFailed = false;
                    _nextFlushUtcTicks = DateTime.UtcNow.Ticks + FlushIntervalTicks;
                }
                catch
                {
                    // A later editor tick retries. An append may have landed in part, so the retry rewrites the file
                    // from memory instead of appending the same records twice. Do not log from here because this can
                    // be entered while Unity itself is processing a log callback.
                    ReleasePendingLinesLocked();
                    _persistenceFailed = true;
                    _needsCompact = true;
                    _dirty = true;
                    _fileRows = -1;
                }
            }
        }

        /// <summary>
        /// Whether enough evicted rows have piled up in the file to rewrite it. Play Mode (<paramref name="defer"/>) waits
        /// for a full turnover, which bounds the file at about twice the cap; the next load trims and compacts it anyway.
        /// </summary>
        private static bool CompactionDueLocked(bool defer)
        {
            if (_evictedSinceCompact >= MaxEntries || _evictedBytesSinceCompact >= MaxBytes) return true;
            return !defer && (_evictedSinceCompact >= CompactEvictionCount || _evictedBytesSinceCompact >= CompactEvictionBytes);
        }

        /// <summary>
        /// Rewrites the file to hold exactly the retained rows. The ones the file ends with are copied from it byte for byte
        /// (issue #65: serializing 50,000 rows stalled the editor); any doubt about that copy writes every row from memory.
        /// </summary>
        private static void RewritePersistenceLocked()
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            var sizes = new long[Records.Count];
            int copied = CopyableRowsLocked(out long copyFrom);
            if (copied > 0)
            {
                try
                {
                    WriteRetainedRowsLocked(copied, copyFrom, sizes);
                }
                catch
                {
                    // The file is not what this writer left, or cannot be read right now.
                    copied = 0;
                }
            }
            if (copied == 0) WriteRetainedRowsLocked(0, 0, sizes);
            // Rows read from an older file can serialize differently; the sizes now match the file a tail load walks.
            _bytes = 0;
            for (int i = 0; i < Records.Count; i++)
            {
                Records[i].ApproximateBytes = sizes[i];
                _bytes += sizes[i];
            }
            _fileRows = Records.Count;
            _fileBytes = _bytes;
            _fileLastSeq = Records.Count == 0 ? 0 : Records[Records.Count - 1].seq;
        }

        /// <summary>
        /// How many of the oldest records are rows the file ends with, so a rewrite can copy them; <paramref name="copyFrom"/>
        /// is where the first of them starts. 0 while the file may hold anything but what this writer left. Eviction takes the
        /// oldest first and pending rows are newer than every row in the file, so the retained file rows are its last ones.
        /// </summary>
        private static int CopyableRowsLocked(out long copyFrom)
        {
            copyFrom = 0;
            if (_fileRows < 0) return 0;
            int rows = 0;
            long bytes = 0;
            while (rows < Records.Count && Records[rows].seq <= _fileLastSeq)
                bytes += Records[rows++].ApproximateBytes;
            if (rows == 0 || rows > _fileRows || bytes > _fileBytes || Records[rows - 1].seq != _fileLastSeq) return 0;
            copyFrom = _fileBytes - bytes;
            return rows;
        }

        /// <summary>Writes the first <paramref name="copied"/> records by copying them from <paramref name="copyFrom"/> on, the rest from memory.</summary>
        private static void WriteRetainedRowsLocked(int copied, long copyFrom, long[] sizes)
        {
            // Temp file + rename: a kill or a reload mid-compaction leaves the previous file, never a truncated one.
            LibraryStateFile.Write(_logPath, stream =>
            {
                if (copied > 0) CopyFileRowsLocked(stream, copyFrom, copied, sizes);
                using (var writer = new StreamWriter(stream, SkillsCommon.Utf8NoBom, 1 << 16))
                {
                    for (int i = copied; i < Records.Count; i++)
                    {
                        string line = RowLine(Records[i]);
                        writer.Write(line);
                        writer.Write(Environment.NewLine);
                        sizes[i] = RowBytes(line);
                    }
                }
            });
        }

        /// <summary>
        /// Copies the file from <paramref name="from"/> to its end, which must be exactly the lines of the first
        /// <paramref name="rows"/> records, each of its record's size and seq. Throws on any difference or read failure.
        /// </summary>
        private static void CopyFileRowsLocked(Stream output, long from, int rows, long[] sizes)
        {
            using (var source = OpenLogForRead())
            {
                if (source.Length != _fileBytes) throw new InvalidDataException("The history file changed length.");
                if (from > 0)
                {
                    source.Seek(from - 1, SeekOrigin.Begin);
                    if (source.ReadByte() != '\n') throw new InvalidDataException("No row starts where the retained rows do.");
                }
                var row = new byte[ReadChunkBytes];
                for (int i = 0; i < rows; i++)
                {
                    int length = (int)Records[i].ApproximateBytes;
                    if (row.Length < length) row = new byte[Math.Max(length, row.Length * 2)];
                    for (int read = 0; read < length;)
                    {
                        int n = source.Read(row, read, length - read);
                        if (n <= 0) throw new EndOfStreamException();
                        read += n;
                    }
                    if (!IsRowOf(row, length, Records[i].seq)) throw new InvalidDataException("A row differs from its record.");
                    output.Write(row, 0, length);
                    sizes[i] = length;
                }
            }
        }

        /// <summary>
        /// Whether the first <paramref name="length"/> bytes of <paramref name="row"/> are one line as this writer ends it,
        /// with <paramref name="seq"/> first: the object closes, then the line's only newline ends it as Environment.NewLine.
        /// </summary>
        private static bool IsRowOf(byte[] row, int length, long seq)
        {
            string start = RowSeqPrefix + seq.ToString(CultureInfo.InvariantCulture) + ",";
            int end = length - NewLineBytes.Length;
            if (end <= start.Length || row[end - 1] != '}' || Array.IndexOf(row, (byte)'\n', 0, length) != length - 1) return false;
            for (int i = 0; i < start.Length; i++)
                if (row[i] != start[i]) return false;
            for (int i = 0; i < NewLineBytes.Length; i++)
                if (row[end + i] != NewLineBytes[i]) return false;
            return true;
        }

        private static void AppendPendingPersistenceLocked()
        {
            if (PendingPersistence.Count == 0 || string.IsNullOrEmpty(_logPath)) return;
            int bufferSize = Math.Min(ReadChunkBytes, Math.Max(1024, PendingPersistence.Count * 256));
            long bytesWritten = LibraryStateFile.AppendLines(_logPath, stream =>
            {
                using (var writer = new StreamWriter(stream, SkillsCommon.Utf8NoBom, bufferSize, leaveOpen: true))
                {
                    foreach (var record in PendingPersistence)
                    {
                        writer.Write(RowLine(record));
                        writer.Write(Environment.NewLine);
                    }
                }
            });
            if (_fileRows < 0) return;
            _fileRows += PendingPersistence.Count;
            _fileBytes += bytesWritten;
            _fileLastSeq = PendingPersistence[PendingPersistence.Count - 1].seq;
        }

        /// <summary>Returns false when a state file exists but cannot be read.</summary>
        private static bool LoadStateLocked(out PersistedState state)
        {
            state = null;
            if (string.IsNullOrEmpty(_statePath) || !File.Exists(_statePath)) return true;
            try
            {
                state = JsonConvert.DeserializeObject<PersistedState>(File.ReadAllText(_statePath), SkillsCommon.JsonSettings);
                if (state == null) return false;
                _seq = Math.Max(_seq, state.seq);
                _dropped = Math.Max(0, state.dropped);
                _generation = Math.Max(0, state.generation);
                _reservedSeq = Math.Max(0, state.reservedSeq);
                _incompleteThroughSeq = Math.Max(_incompleteThroughSeq, state.incompleteThroughSeq);
                _corruptRows = Math.Max(0, state.corruptRows);
                return true;
            }
            catch
            {
                state = null;
                return false;
            }
        }

        private static void WriteStateLocked()
        {
            if (string.IsNullOrEmpty(_statePath)) return;
            // With rows still pending (a reservation between flushes), some evictions may have made room for rows a kill
            // would lose; such a state leaves the next load to read the whole file. After a flush every eviction is in it.
            bool exact = _fileRows >= 0 && PendingPersistence.Count == 0;
            LibraryStateFile.WriteAllText(_statePath, JsonConvert.SerializeObject(new PersistedState
            {
                seq = _seq,
                // Evicted rows still in the file are counted again when the next load trims them.
                dropped = Math.Max(0, _dropped - _evictedSinceCompact),
                generation = _generation,
                reservedSeq = _reservedSeq,
                incompleteThroughSeq = _incompleteThroughSeq,
                // Rows still in the file are counted again by the next load; persist only those compaction removed.
                corruptRows = _corruptRows - _uncompactedCorruptRows,
                fileRows = exact ? _fileRows : (long?)null,
                fileBytes = exact ? _fileBytes : (long?)null,
                fileEvictedRows = exact ? _evictedSinceCompact : (long?)null,
                fileEvictedBytes = exact ? _evictedBytesSinceCompact : (long?)null,
                fileLastSeq = exact ? _fileLastSeq : (long?)null,
            }, Formatting.None, SkillsCommon.JsonSettings));
        }

        private static bool HasManagedEquivalentLocked(string type, string message)
        {
            return ManagedCounts.ContainsKey((type, message ?? string.Empty));
        }

        /// <summary>Tracks the rows <see cref="HasManagedEquivalentLocked"/> can match: the retained managed ones.</summary>
        private static void CountManagedLocked(ConsoleLogHistoryRecord record, int delta)
        {
            if (record.source != "managed") return;
            var key = (record.type, record.message);
            ManagedCounts.TryGetValue(key, out int count);
            count += delta;
            if (count > 0) ManagedCounts[key] = count;
            else ManagedCounts.Remove(key);
        }

        private static ConsoleLogHistoryRecord CopyRecord(ConsoleLogHistoryRecord record, bool includeStackTrace)
        {
            return new ConsoleLogHistoryRecord
            {
                seq = record.seq, type = record.type, message = record.message,
                stackTrace = includeStackTrace ? record.stackTrace : null,
                utc = record.utc, timeKnown = record.timeKnown, sessionId = record.sessionId, source = record.source
            };
        }

        private static IEnumerable<ConsoleLogHistoryRecord> FilterByUtc(IEnumerable<ConsoleLogHistoryRecord> source, DateTime? from, DateTime? to)
        {
            return source.Where(record => MatchesUtc(record, from, to));
        }

        private static bool MatchesUtc(ConsoleLogHistoryRecord record, DateTime? from, DateTime? to)
        {
            if (!from.HasValue && !to.HasValue) return true;
            if (!record.timeKnown || !DateTime.TryParse(record.utc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc)) return false;
            return (!from.HasValue || utc >= from.Value) && (!to.HasValue || utc < to.Value);
        }

        private static bool MatchesText(ConsoleLogHistoryRecord record, string filter)
        {
            return string.IsNullOrEmpty(filter) || (record.message ?? string.Empty).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (record.stackTrace ?? string.Empty).IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool MatchesMask(string type, int mask)
        {
            if (string.Equals(type, "Warning", StringComparison.OrdinalIgnoreCase)) return (mask & DebugSkills.WarningModeMask) != 0;
            if (string.Equals(type, "Error", StringComparison.OrdinalIgnoreCase) || string.Equals(type, "Exception", StringComparison.OrdinalIgnoreCase) || string.Equals(type, "Assert", StringComparison.OrdinalIgnoreCase)) return (mask & DebugSkills.ErrorModeMask) != 0;
            return (mask & DebugSkills.LogModeMask) != 0;
        }

        private static string GroupId(ConsoleLogHistoryRecord record)
        {
            string text = (record.type ?? string.Empty) + "\u001f" + (record.message ?? string.Empty) + "\u001f" + (record.stackTrace ?? string.Empty);
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static string NativeKey(string type, string message, string file, int line)
        {
            return string.Concat(type ?? string.Empty, "\u001f", message ?? string.Empty, "\u001f", file ?? string.Empty, "\u001f", line.ToString(CultureInfo.InvariantCulture));
        }

        private static string SerializeRow(ConsoleLogHistoryRecord record)
        {
            _serializedRows++;
            return JsonConvert.SerializeObject(record, Formatting.None, SkillsCommon.JsonSettings);
        }

        /// <summary>The record's row: the line serialized on add while it is pending, else serialized again.</summary>
        private static string RowLine(ConsoleLogHistoryRecord record) => record.PendingLine ?? SerializeRow(record);

        /// <summary>Pending records let go of their lines once written, or once a write failed; a retry serializes them again.</summary>
        private static void ReleasePendingLinesLocked()
        {
            foreach (var record in PendingPersistence)
                record.PendingLine = null;
        }

        /// <summary>A row's size in the file: its UTF-8 line plus the newline this writer ends it with.</summary>
        private static long RowBytes(string line)
        {
            return SkillsCommon.Utf8NoBom.GetByteCount(line) + Environment.NewLine.Length;
        }

        private static object CoverageLocked(long oldest, long snapshot, int unknownTimeCount)
        {
            return new { oldestSeq = oldest, newestSeq = _seq, snapshotSeq = snapshot, retained = RetainedRowsLocked(), capacity = MaxEntries, maxBytes = MaxBytes, unknownTimeCount, nativeTime = "unknown", nativeMessageMayBeTruncated = true, fullTextGuaranteedFor = "managed", corruptRows = _corruptRows, incompleteThroughSeq = _incompleteThroughSeq, durabilityIssue = _persistenceFailed, editorLogPath = _editorLogPath, editorLogAvailable = !string.IsNullOrEmpty(_editorLogPath) && File.Exists(_editorLogPath), editorLogSource = "Editor.log is an external fallback; it is not imported into cursor history." };
        }

        /// <summary>
        /// A window is complete when every record after <paramref name="afterSeq"/> is still retained. Unreadable rows and
        /// unclean stops only affect windows reaching back to <see cref="_incompleteThroughSeq"/>; a persistence failure
        /// loses nothing that is still in memory and stays visible as coverage.durabilityIssue.
        /// </summary>
        private static bool IsCompleteLocked(long afterSeq, IEnumerable<ConsoleLogHistoryRecord> matching)
        {
            // Rows after afterSeq that only the file holds, because reading it just failed, are not in matching.
            if (_head != null && _head.RetainedRows > 0 && afterSeq + 1 < _head.LoadedFromSeq) return false;
            long oldest = OldestSeqLocked();
            return afterSeq + 1 >= oldest && afterSeq >= _incompleteThroughSeq && !matching.Any(record => !record.timeKnown);
        }

        private static DateTime? ParseUtcOrNull(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed) ? parsed.ToUniversalTime() : (DateTime?)null;
        }

        private static bool TryParseCursor(string cursor, out long generation, out long snapshot, out long offset)
        {
            generation = 0; snapshot = 0; offset = 0;
            if (string.IsNullOrEmpty(cursor)) return true;
            var parts = cursor.Split(':');
            return parts.Length == 4 && parts[0] == "v1" && long.TryParse(parts[1], out generation) &&
                long.TryParse(parts[2], out snapshot) && long.TryParse(parts[3], out offset) && snapshot >= 0 && offset >= 0;
        }

        private static string MakeCursor(long generation, long snapshot, long offset)
        {
            return string.Concat("v1:", generation.ToString(CultureInfo.InvariantCulture), ":", snapshot.ToString(CultureInfo.InvariantCulture), ":", offset.ToString(CultureInfo.InvariantCulture));
        }

        internal static void ResetForTests(string path = null)
        {
            lock (SyncRoot)
            {
                _logPath = path ?? _logPath;
                _statePath = string.IsNullOrEmpty(_logPath) ? null : _logPath + ".state";
                Records.Clear(); NativeKeys.Clear(); PendingPersistence.Clear(); _seq = 0; _bytes = 0; _dropped = 0; _corruptRows = 0; _generation = 0; _captureStartSeq = 0; _capturing = false;
                _uncompactedCorruptRows = 0; _incompleteThroughSeq = 0; _reservedSeq = 0; _finalFlushDone = false; _persistenceFailed = false;
                _dirty = false; _needsCompact = false; _evictedSinceCompact = 0; _evictedBytesSinceCompact = 0;
                ManagedCounts.Clear(); _head = null; _fileRows = 0; _fileBytes = 0; _fileLastSeq = 0; _failReadsForTests = false;
                DeleteTestFiles();
            }
        }

        private static void DeleteTestFiles()
        {
            foreach (var file in new[] { _logPath, _statePath })
            {
                if (string.IsNullOrEmpty(file)) continue;
                if (File.Exists(file)) File.Delete(file);
                if (File.Exists(file + LibraryStateFile.TempSuffix)) File.Delete(file + LibraryStateFile.TempSuffix);
            }
        }

        internal static IDisposable BeginTestScope(string path)
        {
            return new TestScope(path);
        }

        private sealed class TestScope : IDisposable
        {
            private readonly string _oldPath;
            private readonly string _oldStatePath;
            private readonly List<ConsoleLogHistoryRecord> _oldRecords;
            private readonly HashSet<string> _oldNativeKeys;
            private readonly long _oldSeq;
            private readonly long _oldBytes;
            private readonly long _oldDropped;
            private readonly long _oldCorruptRows;
            private readonly long _oldUncompactedCorruptRows;
            private readonly long _oldIncompleteThroughSeq;
            private readonly long _oldReservedSeq;
            private readonly bool _oldFinalFlushDone;
            private readonly long _oldGeneration;
            private readonly long _oldCaptureStartSeq;
            private readonly bool _oldCapturing;
            private readonly bool _oldDirty;
            private readonly bool _oldNeedsCompact;
            private readonly long _oldEvictedSinceCompact;
            private readonly long _oldEvictedBytesSinceCompact;
            private readonly bool _oldPersistenceFailed;
            private readonly List<ConsoleLogHistoryRecord> _oldPendingPersistence;
            private readonly long _oldNextFlushUtcTicks;
            private readonly Dictionary<(string type, string message), int> _oldManagedCounts;
            private readonly UnparsedHead _oldHead;
            private readonly long _oldFileRows;
            private readonly long _oldFileBytes;
            private readonly long _oldFileLastSeq;
            private readonly long _oldTailBytes;
            private readonly int _oldHeadChunkBytes;

            internal TestScope(string path)
            {
                lock (SyncRoot)
                {
                    _oldPath = _logPath; _oldStatePath = _statePath;
                    _oldRecords = new List<ConsoleLogHistoryRecord>(Records);
                    _oldNativeKeys = new HashSet<string>(NativeKeys, StringComparer.Ordinal);
                    _oldManagedCounts = new Dictionary<(string type, string message), int>(ManagedCounts);
                    _oldHead = _head; _oldFileRows = _fileRows; _oldFileBytes = _fileBytes; _oldFileLastSeq = _fileLastSeq;
                    _oldTailBytes = _tailBytes; _oldHeadChunkBytes = _headChunkBytes;
                    _oldSeq = _seq; _oldBytes = _bytes; _oldDropped = _dropped; _oldCorruptRows = _corruptRows; _oldGeneration = _generation;
                    _oldUncompactedCorruptRows = _uncompactedCorruptRows; _oldIncompleteThroughSeq = _incompleteThroughSeq; _oldReservedSeq = _reservedSeq; _oldFinalFlushDone = _finalFlushDone;
                    _oldCaptureStartSeq = _captureStartSeq; _oldCapturing = _capturing; _oldDirty = _dirty; _oldNeedsCompact = _needsCompact; _oldPersistenceFailed = _persistenceFailed;
                    _oldEvictedSinceCompact = _evictedSinceCompact; _oldEvictedBytesSinceCompact = _evictedBytesSinceCompact;
                    _oldPendingPersistence = new List<ConsoleLogHistoryRecord>(PendingPersistence); _oldNextFlushUtcTicks = _nextFlushUtcTicks;
                }
                ResetForTests(path);
            }

            public void Dispose()
            {
                lock (SyncRoot)
                {
                    // This scope only ever owns the temporary path installed by ResetForTests.
                    // Delete it before restoring the live history path, so editor tests cannot
                    // accumulate artifacts under the system temp directory.
                    DeleteTestFiles();
                    _logPath = _oldPath; _statePath = _oldStatePath;
                    Records.Clear(); Records.AddRange(_oldRecords);
                    NativeKeys.Clear(); foreach (var key in _oldNativeKeys) NativeKeys.Add(key);
                    ManagedCounts.Clear(); foreach (var pair in _oldManagedCounts) ManagedCounts.Add(pair.Key, pair.Value);
                    _head = _oldHead; _fileRows = _oldFileRows; _fileBytes = _oldFileBytes; _fileLastSeq = _oldFileLastSeq;
                    _tailBytes = _oldTailBytes; _headChunkBytes = _oldHeadChunkBytes; _failReadsForTests = false;
                    _seq = _oldSeq; _bytes = _oldBytes; _dropped = _oldDropped; _corruptRows = _oldCorruptRows; _generation = _oldGeneration;
                    _uncompactedCorruptRows = _oldUncompactedCorruptRows; _incompleteThroughSeq = _oldIncompleteThroughSeq; _reservedSeq = _oldReservedSeq; _finalFlushDone = _oldFinalFlushDone;
                    PendingPersistence.Clear(); PendingPersistence.AddRange(_oldPendingPersistence);
                    _captureStartSeq = _oldCaptureStartSeq; _capturing = _oldCapturing; _dirty = _oldDirty; _needsCompact = _oldNeedsCompact; _persistenceFailed = _oldPersistenceFailed; _nextFlushUtcTicks = _oldNextFlushUtcTicks;
                    _evictedSinceCompact = _oldEvictedSinceCompact; _evictedBytesSinceCompact = _oldEvictedBytesSinceCompact;
                }
            }
        }

        /// <summary>The periodic flush; <paramref name="inPlayMode"/> stands for EditorApplication.isPlayingOrWillChangePlaymode.</summary>
        internal static void FlushForTests(bool inPlayMode = false) => FlushNow(final: false, deferCompaction: inPlayMode);

        /// <summary>The flush beforeAssemblyReload runs; records added after it still reach the DomainUnload flush.</summary>
        internal static void FinalFlushForTests() => FlushNow(final: true);

        internal static void AppendCorruptTailForTests() => AppendRawForTests("{corrupt-tail" + Environment.NewLine);

        /// <summary>Flushes, then appends <paramref name="raw"/> verbatim (no newline added), like a torn or foreign write.</summary>
        internal static void AppendRawForTests(string raw)
        {
            FlushNow(final: false);
            lock (SyncRoot)
            {
                if (!string.IsNullOrEmpty(_logPath))
                    File.AppendAllText(_logPath, raw, new UTF8Encoding(false));
            }
        }

        /// <summary>
        /// Simulates a domain reload (<paramref name="clean"/>: the final flush runs first) or an editor kill (nothing
        /// is flushed, so pending records are lost) followed by the next load.
        /// </summary>
        internal static void ReloadForTests(bool clean = true)
        {
            if (clean) FlushNow(final: true);
            lock (SyncRoot)
            {
                Records.Clear(); NativeKeys.Clear(); PendingPersistence.Clear(); _seq = 0; _bytes = 0; _dropped = 0; _corruptRows = 0; _generation = 0; _dirty = false; _needsCompact = false; _persistenceFailed = false;
                _uncompactedCorruptRows = 0; _incompleteThroughSeq = 0; _reservedSeq = 0; _finalFlushDone = false; _evictedSinceCompact = 0; _evictedBytesSinceCompact = 0;
                ManagedCounts.Clear(); _head = null; _fileRows = -1; _fileBytes = 0; _fileLastSeq = 0;
                LoadPersistedHistory();
            }
        }

        /// <summary>Sets how much of the file's end a reload parses, so tests reach tail-only loads with small files.</summary>
        internal static void SetTailBytesForTests(long bytes)
        {
            lock (SyncRoot)
                _tailBytes = bytes;
        }

        /// <summary>Sets the slice of the file a tail-only load reads its unparsed head through, so tests reach rows longer than it.</summary>
        internal static void SetHeadChunkBytesForTests(int bytes)
        {
            lock (SyncRoot)
                _headChunkBytes = bytes;
        }

        /// <summary>While set, every read of the history file fails, like a file another process holds without read sharing.</summary>
        internal static void SetReadsFailForTests(bool fail)
        {
            lock (SyncRoot)
                _failReadsForTests = fail;
        }

        /// <summary>Rows parsed from the file so far, by loads, on-demand completion and oldest-seq reads.</summary>
        internal static long ParsedRowsForTests
        {
            get { lock (SyncRoot) return _parsedRows; }
        }

        /// <summary>Rows serialized so far, by adds and by rewrites that could not copy a row from the file.</summary>
        internal static long SerializedRowsForTests
        {
            get { lock (SyncRoot) return _serializedRows; }
        }

        /// <summary>A flush that compacts, as one does once enough evicted rows have piled up in the file.</summary>
        internal static void CompactForTests()
        {
            lock (SyncRoot)
            {
                _needsCompact = true;
                _dirty = true;
            }
            FlushNow(final: false);
        }

        internal static void RecordForTests(string message, string stackTrace = "", LogType type = LogType.Log, DateTime? utc = null)
        {
            lock (SyncRoot)
            {
                AddLocked(new ConsoleLogHistoryRecord { type = type.ToString(), message = message ?? string.Empty, stackTrace = stackTrace ?? string.Empty,
                    utc = (utc ?? DateTime.UtcNow).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture), timeKnown = true, sessionId = _sessionId, source = "managed" }, true);
            }
        }
    }
}

// Producer:Betsy
