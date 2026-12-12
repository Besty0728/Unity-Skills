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
    /// <summary>
    /// A bounded, durable history of managed Unity log callbacks. The threaded callback deliberately
    /// uses only CLR APIs: Unity objects and editor APIs are not safe to touch from worker threads.
    /// </summary>
    [InitializeOnLoad]
    internal static partial class ConsoleLogHistoryService
    {
        internal const int MaxEntries = 50000;
        internal const long MaxBytes = 64L * 1024L * 1024L;
        internal const int DefaultReadLimit = 100;
        internal const int MaxReadLimit = 1000;
        // A full history evicts on every add. Evicted rows stay in the file until this many have piled up, so the file
        // is rewritten once per quarter turnover instead of on every flush (issue #65: a 50,000-row rewrite each second).
        internal const int CompactEvictionCount = MaxEntries / 4;
        internal const long CompactEvictionBytes = MaxBytes / 4;
        // A reload parses only this much of the file's end; older rows are read when a reader first needs them.
        private const long TailReadBytes = 1L << 20;

        private const string RelativeLogPath = "Library/UnitySkills/console_log_history.jsonl";
        private const string RelativeStatePath = "Library/UnitySkills/console_log_history_state.json";
        private const long FlushIntervalTicks = TimeSpan.TicksPerSecond;
        private const int ReadChunkBytes = 1 << 16;
        // How far the persisted seq reservation runs ahead of the live counter. A kill can lose at most the records
        // since the last flush; the next load resumes above the reservation, so none of their seqs is handed out again.
        internal const long SeqReservationBlock = 10000;
        private const string SessionKeyId = "UnitySkills_ConsoleLogHistorySessionId";
        private const string SessionKeyCaptureStart = "UnitySkills_ConsoleLogHistoryCaptureStart";
        private const string SessionKeyCapturing = "UnitySkills_ConsoleLogHistoryCapturing";
        private static readonly object SyncRoot = new object();
        private static readonly List<ConsoleLogHistoryRecord> Records = new List<ConsoleLogHistoryRecord>();
        private static readonly List<ConsoleLogHistoryRecord> PendingPersistence = new List<ConsoleLogHistoryRecord>();
        private static readonly HashSet<string> NativeKeys = new HashSet<string>(StringComparer.Ordinal);
        // Retained managed records by type and message, so a native import finds a managed twin without a scan. Tuple
        // equality compares the strings ordinally.
        private static readonly Dictionary<(string type, string message), int> ManagedCounts = new Dictionary<(string type, string message), int>();
        // One serializer for every row a load reads, configured as JsonConvert.DeserializeObject configures its own per call.
        private static readonly JsonSerializer RowSerializer = CreateRowSerializer();
        private static readonly byte[] NewLineBytes = Encoding.ASCII.GetBytes(Environment.NewLine);
        private const string RowSeqPrefix = "{\"seq\":";
        private static string _sessionId;
        private static string _logPath;
        private static string _statePath;
        private static string _editorLogPath;
        private static long _seq;
        private static long _bytes;
        private static long _dropped;
        private static long _corruptRows;
        // Rows counted in _corruptRows that are still in the file; the next compaction drops them.
        private static long _uncompactedCorruptRows;
        // Records with seq at or below this may be missing (unreadable rows, an unclean stop). Persisted and monotonic.
        private static long _incompleteThroughSeq;
        // Persisted upper bound of every seq this writer has handed out; equal to _seq after a final flush.
        private static long _reservedSeq;
        // Set by the final flush of a reloading or quitting domain: later records are never served, so they reserve nothing.
        private static bool _finalFlushDone;
        private static long _generation;
        private static long _captureStartSeq;
        private static bool _capturing;
        private static bool _dirty;
        private static bool _needsCompact;
        // Evicted from memory since the last rewrite but still in the file; the next load trims them again.
        private static long _evictedSinceCompact;
        private static long _evictedBytesSinceCompact;
        private static bool _persistenceFailed;
        private static long _nextFlushUtcTicks;
        // Rows and bytes of the file exactly as this writer left it, persisted so the next load can read only its tail;
        // -1 rows while the file may hold anything else (unreadable rows, a failed write, a clear not yet rewritten).
        private static long _fileRows = -1;
        private static long _fileBytes;
        private static long _fileLastSeq;
        // The start of the file a tail-only load left unparsed; null once every row of the file has been read.
        private static UnparsedHead _head;
        private static long _tailBytes = TailReadBytes;
        private static int _headChunkBytes = ReadChunkBytes;
        private static long _parsedRows;
        private static long _serializedRows;
        private static bool _failReadsForTests;

        static ConsoleLogHistoryService()
        {
            try
            {
                // An asset import worker loads this assembly against the same Library folder. Its records are not this
                // editor's console, and a second writer with its own seq counter tears lines and repeats seqs.
                if (ImportWorkerGate.IsWorkerProcess)
                    return;

                // This constructor is run by Unity on the editor thread. The callback below must not
                // resolve this path or access Application/Editor APIs after it is registered.
                _logPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", RelativeLogPath));
                _statePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", RelativeStatePath));
                _editorLogPath = Application.consoleLogPath;
                LoadPersistedHistory();
                _sessionId = SessionState.GetString(SessionKeyId, string.Empty);
                if (string.IsNullOrEmpty(_sessionId))
                {
                    _sessionId = Guid.NewGuid().ToString("N");
                    SessionState.SetString(SessionKeyId, _sessionId);
                }
                long.TryParse(SessionState.GetString(SessionKeyCaptureStart, "0"), out _captureStartSeq);
                _capturing = SessionState.GetBool(SessionKeyCapturing, false);
                Application.logMessageReceivedThreaded += OnLogMessageReceivedThreaded;
                EditorApplication.update += FlushWhenDue;
                // Final flushes: beforeAssemblyReload and quitting end the served history; DomainUnload, the last
                // managed callback of a reloading domain, also persists what other reload handlers logged after them.
                AssemblyReloadEvents.beforeAssemblyReload += FinalFlush;
                EditorApplication.quitting += FinalFlush;
                AppDomain.CurrentDomain.DomainUnload += OnDomainUnload;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Console log history initialization failed: " + ex.Message);
            }
        }

        internal sealed class ConsoleLogHistoryRecord
        {
            public long seq;
            public string type;
            public string message;
            public string stackTrace;
            public string utc;
            public bool timeKnown;
            public string sessionId;
            public string source;
            [JsonProperty] internal string nativeKey;
            internal long ApproximateBytes;
            // The row as serialized on add, held only until a flush writes it.
            internal string PendingLine;
        }

        private sealed class PersistedState
        {
            public long seq;
            public long dropped;
            public long generation;
            public long reservedSeq;
            public long incompleteThroughSeq;
            public long corruptRows;
            // What the file holds, so a load can read only its tail; null while it may differ, absent in older states.
            public long? fileRows;
            public long? fileBytes;
            // The file's oldest rows that are already evicted; the retained history starts right after them.
            public long? fileEvictedRows;
            public long? fileEvictedBytes;
            // Seq of the file's last row: a file of the same length written by someone else does not match it.
            public long? fileLastSeq;
        }

        /// <summary>
        /// Bytes [0, End) of the file, which a tail-only load did not parse. Its first rows are evicted ones the file keeps
        /// until compaction; from <see cref="RetainedOffset"/> on, <see cref="RetainedRows"/> rows still belong to the history.
        /// </summary>
        private sealed class UnparsedHead
        {
            internal long End;
            internal long RetainedOffset;
            internal long RetainedRows;
            // The first seq the tail load kept: every row of the head is older.
            internal long LoadedFromSeq;
            // Seq of the row at RetainedOffset; 0 until read.
            internal long OldestSeq;
            // A fixed-size slice of the file, so evicting head rows one at a time neither reopens the file for each row
            // nor allocates on the log thread; a row longer than the slice is scanned across several reads of it.
            internal byte[] Chunk;
            internal long ChunkStart;
            internal int ChunkLength;
        }

        /// <summary>
        /// The load rules for one line at a time: unreadable and out-of-order rows are counted and mark the gap they hide.
        /// The counts apply on <see cref="ApplyLocked"/>, so a read that fails halfway and is retried counts nothing twice.
        /// </summary>
        private sealed class RowReader
        {
            internal long LastSeq;
            internal bool UnreadableRowPending;
            // False once a line was skipped: the file then differs from anything this writer produces.
            internal bool Clean = true;
            private long _unreadableRows;
            private long _gapThroughSeq;

            internal void ApplyLocked()
            {
                _corruptRows += _unreadableRows;
                _uncompactedCorruptRows += _unreadableRows;
                MarkIncompleteThroughLocked(_gapThroughSeq);
            }

            internal ConsoleLogHistoryRecord Read(string line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    Clean = false;
                    return null;
                }
                var record = ParseRow(line);
                if (record == null || record.seq <= 0)
                {
                    // A torn line (an append a kill cut short) hides a record whose seq lies before the next
                    // readable one. Keep every other line instead of treating the whole history as corrupt.
                    _unreadableRows++;
                    UnreadableRowPending = true;
                    Clean = false;
                    return null;
                }

                if (record.seq <= LastSeq)
                {
                    // A repeated or backwards seq means a second writer; windows reaching back to it are
                    // ambiguous. Keeping seqs unique and ascending is what cursors rely on.
                    _unreadableRows++;
                    _gapThroughSeq = Math.Max(_gapThroughSeq, LastSeq);
                    Clean = false;
                    return null;
                }

                if (UnreadableRowPending)
                {
                    _gapThroughSeq = Math.Max(_gapThroughSeq, record.seq - 1);
                    UnreadableRowPending = false;
                }
                LastSeq = record.seq;
                return record;
            }
        }

        internal sealed class ConsoleLogHistoryWindow
        {
            public List<ConsoleLogHistoryRecord> logs;
            public long cursor;
            public long snapshotSeq;
            public long totalMatched;
            public bool hasMore;
            public bool complete;
            public long dropped;
            public object coverage;
        }

        internal sealed class ConsoleLogHistoryPage
        {
            public List<object> logs;
            public int count;
            public string cursor;
            public string nextCursor;
            public long totalMatched;
            public bool hasMore;
            public bool complete;
            public long dropped;
            public object coverage;
            internal string errorParameter;
        }

        internal static long GetCurrentSeq()
        {
            lock (SyncRoot)
                return _seq;
        }

        internal static void StartCaptureSession()
        {
            lock (SyncRoot)
            {
                _capturing = true;
                _captureStartSeq = _seq;
                SessionState.SetBool(SessionKeyCapturing, true);
                SessionState.SetString(SessionKeyCaptureStart, _captureStartSeq.ToString(CultureInfo.InvariantCulture));
            }
        }

        internal static int StopCaptureSession()
        {
            lock (SyncRoot)
            {
                _capturing = false;
                SessionState.SetBool(SessionKeyCapturing, false);
                EnsureLoadedAfterLocked(_captureStartSeq);
                return Records.Count(record => record.seq > _captureStartSeq);
            }
        }

        internal static bool IsCapturing
        {
            get { lock (SyncRoot) return _capturing; }
        }

        internal static long CaptureStartSeq
        {
            get { lock (SyncRoot) return _captureStartSeq; }
        }

        internal static void Clear()
        {
            lock (SyncRoot)
            {
                Records.Clear();
                NativeKeys.Clear();
                ManagedCounts.Clear();
                PendingPersistence.Clear();
                _head = null;
                // Until the rewrite below lands, the file still holds the cleared rows.
                _fileRows = -1;
                _bytes = 0;
                _dropped = 0;
                // The rewrite below holds no rows at all, so no unreadable row survives it.
                _corruptRows = 0;
                _uncompactedCorruptRows = 0;
                _evictedSinceCompact = 0;
                _evictedBytesSinceCompact = 0;
                _generation++;
                _captureStartSeq = _seq;
                SessionState.SetString(SessionKeyCaptureStart, _captureStartSeq.ToString(CultureInfo.InvariantCulture));
                _dirty = true;
                _needsCompact = true;
            }
        }

        /// <summary>Imports old native Console entries once. They have no trustworthy timestamp, so utc stays null.</summary>
        internal static void ImportNativeEntries(IEnumerable<DebugSkills.LogEntryInfo> entries)
        {
            if (entries == null) return;
            var oldestFirst = entries.Reverse().ToList();
            if (oldestFirst.Count == 0) return;
            lock (SyncRoot)
            {
                // Native keys and managed twins of the rows only the file holds count as well; while that file cannot
                // be read, importing could duplicate them, so the next call imports instead.
                if (!EnsureCompleteLocked()) return;
                foreach (var entry in oldestFirst)
                {
                    if (entry == null) continue;
                    string key = NativeKey(entry.type, entry.message, entry.file, entry.line);
                    if (NativeKeys.Contains(key) || HasManagedEquivalentLocked(entry.type, entry.message))
                        continue;

                    NativeKeys.Add(key);
                    AddLocked(new ConsoleLogHistoryRecord
                    {
                        type = entry.type ?? "Log",
                        message = entry.message ?? string.Empty,
                        stackTrace = null,
                        utc = null,
                        timeKnown = false,
                        sessionId = "native",
                        source = "native",
                        nativeKey = key,
                    }, persistAppend: true);
                }
            }
        }

        /// <summary>
        /// Returns raw records in ascending seq order after a caller's saved cursor. Runtime jobs use
        /// this rather than refreshing the Console, so their evidence is tied to one fixed snapshot.
        /// </summary>
        internal static ConsoleLogHistoryWindow ReadWindow(long afterSeq, long throughSeq = 0,
            int limit = MaxReadLimit, bool includeStackTrace = true, ICollection<string> types = null,
            ICollection<string> stackTraceTypes = null)
        {
            limit = Math.Max(1, Math.Min(MaxReadLimit, limit));
            lock (SyncRoot)
            {
                EnsureLoadedAfterLocked(afterSeq);
                long snapshot = throughSeq > 0 ? Math.Min(throughSeq, _seq) : _seq;
                long oldest = OldestSeqLocked();
                var matching = Records.Where(record => record.seq > afterSeq && record.seq <= snapshot
                    && (types == null || types.Contains(record.type, StringComparer.OrdinalIgnoreCase))).ToList();
                bool hasMore = matching.Count > limit;
                var returned = matching.Take(limit).Select(record => CopyRecord(record, includeStackTrace &&
                    (stackTraceTypes == null || stackTraceTypes.Contains(record.type, StringComparer.OrdinalIgnoreCase)))).ToList();
                return new ConsoleLogHistoryWindow
                {
                    logs = returned,
                    cursor = returned.Count > 0 ? returned[returned.Count - 1].seq : afterSeq,
                    snapshotSeq = snapshot,
                    totalMatched = matching.Count,
                    hasMore = hasMore,
                    complete = IsCompleteLocked(afterSeq, matching),
                    dropped = _dropped,
                    coverage = CoverageLocked(oldest, snapshot, matching.Count(record => !record.timeKnown))
                };
            }
        }

        internal static ConsoleLogHistoryWindow GetWindow(string fromUtc, string toUtc, int limit = MaxReadLimit,
            bool includeStackTrace = true)
        {
            DateTime? from = ParseUtcOrNull(fromUtc);
            DateTime? to = ParseUtcOrNull(toUtc);
            limit = Math.Max(1, Math.Min(MaxReadLimit, limit));
            lock (SyncRoot)
            {
                EnsureLoadedAfterLocked(0);
                long oldest = OldestSeqLocked();
                var matching = FilterByUtc(Records, from, to).ToList();
                bool hasMore = matching.Count > limit;
                var returned = matching.Take(limit).Select(record => CopyRecord(record, includeStackTrace)).ToList();
                return new ConsoleLogHistoryWindow
                {
                    logs = returned,
                    cursor = returned.Count > 0 ? returned[returned.Count - 1].seq : _seq,
                    snapshotSeq = _seq,
                    totalMatched = matching.Count,
                    hasMore = hasMore,
                    complete = IsCompleteLocked(0, Records),
                    dropped = _dropped,
                    coverage = CoverageLocked(oldest, _seq, Records.Count(record => !record.timeKnown))
                };
            }
        }

        internal static List<ConsoleLogHistoryRecord> SnapshotAll(bool includeStackTrace, out long dropped, out bool complete, long afterSeq = 0)
        {
            lock (SyncRoot)
            {
                EnsureLoadedAfterLocked(afterSeq);
                dropped = _dropped;
                var matching = Records.Where(record => record.seq > afterSeq).ToList();
                complete = IsCompleteLocked(afterSeq, matching);
                return matching.Select(record => CopyRecord(record, includeStackTrace)).ToList();
            }
        }

        internal static ConsoleLogHistoryPage ReadPage(int targetMask, string filter, int limit, bool collapse,
            string fromUtc, string toUtc, string groupId, string cursor, bool includeStackTrace, long afterSeq = 0)
        {
            limit = Math.Max(1, Math.Min(MaxReadLimit, limit));
            if (!TryParseCursor(cursor, out var cursorGeneration, out var snapshot, out var offset))
                return ErrorPage("cursor");
            DateTime? from = ParseUtcOrNull(fromUtc);
            DateTime? to = ParseUtcOrNull(toUtc);
            lock (SyncRoot)
            {
                if (!string.IsNullOrEmpty(cursor) && cursorGeneration != _generation)
                    return ErrorPage("cursor");
                if (string.IsNullOrEmpty(cursor))
                {
                    snapshot = _seq;
                    offset = 0;
                }
                else
                {
                    snapshot = Math.Min(snapshot, _seq);
                }

                // Coverage counts unknown-time rows over the whole history, not only the rows after afterSeq.
                EnsureLoadedAfterLocked(0);
                long oldest = OldestSeqLocked();
                var matching = Records
                    .Where(record => record.seq > afterSeq && record.seq <= snapshot)
                    .Where(record => MatchesMask(record.type, targetMask))
                    .Where(record => MatchesText(record, filter))
                    .Where(record => MatchesUtc(record, from, to))
                    .Where(record => string.IsNullOrEmpty(groupId) || string.Equals(GroupId(record), groupId, StringComparison.Ordinal))
                    .OrderByDescending(record => record.seq)
                    .ToList();

                long totalMatched = matching.LongCount();

                List<object> displayed;
                long nextOffset;
                bool hasMore;
                if (collapse)
                {
                    var groups = matching.GroupBy(GroupId).Select(group => new
                    {
                        groupId = group.Key,
                        type = group.First().type,
                        message = group.First().message,
                        stackTrace = includeStackTrace ? group.First().stackTrace : null,
                        count = group.All(record => record.source == "managed") ? (int?)group.Count() : null,
                        countKnown = group.All(record => record.source == "managed"),
                        firstUtc = group.Where(record => record.timeKnown).OrderBy(record => record.utc).Select(record => record.utc).FirstOrDefault(),
                        lastUtc = group.Where(record => record.timeKnown).OrderByDescending(record => record.utc).Select(record => record.utc).FirstOrDefault(),
                        firstSeq = group.Min(record => record.seq),
                        lastSeq = group.Max(record => record.seq),
                        timeKnown = group.All(record => record.timeKnown),
                        source = group.All(record => record.source == "managed") ? "managed" : "mixed",
                    }).OrderByDescending(group => group.lastSeq).ToList();
                    var page = groups.Skip((int)Math.Min(offset, int.MaxValue)).Take(limit).ToList();
                    displayed = page.Cast<object>().ToList();
                    nextOffset = offset + page.Count;
                    hasMore = nextOffset < groups.Count;
                }
                else
                {
                    var page = matching.Skip((int)Math.Min(offset, int.MaxValue)).Take(limit).ToList();
                    displayed = page.Select(record => (object)CopyRecord(record, includeStackTrace)).ToList();
                    nextOffset = offset + page.Count;
                    hasMore = nextOffset < matching.Count;
                }

                return new ConsoleLogHistoryPage
                {
                    logs = displayed,
                    count = displayed.Count,
                    cursor = MakeCursor(_generation, snapshot, offset),
                    nextCursor = hasMore ? MakeCursor(_generation, snapshot, nextOffset) : null,
                    totalMatched = totalMatched,
                    hasMore = hasMore,
                    complete = IsCompleteLocked(afterSeq, matching),
                    dropped = _dropped,
                    coverage = CoverageLocked(oldest, snapshot, Records.Count(record => !record.timeKnown))
                };
            }
        }

        private static ConsoleLogHistoryPage ErrorPage(string parameter)
        {
            return new ConsoleLogHistoryPage { logs = new List<object>(), count = 0, complete = false, errorParameter = parameter, coverage = new { error = "Invalid " + parameter } };
        }

        private static void OnLogMessageReceivedThreaded(string message, string stackTrace, LogType type)
        {
            // No Unity API, SessionState, SkillsLogger, or other editor-affine operation is permitted here.
            try
            {
                lock (SyncRoot)
                {
                    AddLocked(new ConsoleLogHistoryRecord
                    {
                        type = type.ToString(),
                        message = message ?? string.Empty,
                        stackTrace = stackTrace ?? string.Empty,
                        utc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                        timeKnown = true,
                        sessionId = _sessionId,
                        source = "managed",
                    }, persistAppend: true);
                }
            }
            catch
            {
                // Logging an error here would recursively invoke this callback.
            }
        }

        private static void AddLocked(ConsoleLogHistoryRecord record, bool persistAppend)
        {
            record.seq = ++_seq;
            // The callback does not touch SessionState; the durable JSONL seq remains the reload authority. A seq past
            // the persisted reservation extends it before any reader can see the record (rare: the flush keeps half a
            // block of headroom), so a kill can never lead to its reuse. CLR-only file I/O, safe on this thread.
            if (_seq > _reservedSeq && !_finalFlushDone)
                ReserveSeqLocked();
            string line = SerializeRow(record);
            record.ApproximateBytes = RowBytes(line);
            AppendRecordLocked(record);
            // After a tail-only load the oldest rows are still in the file; evicting them reads their sizes from it.
            EvictOverCapLocked();
            if (persistAppend)
            {
                _dirty = true;
                // The flush writes this line instead of serializing the record a second time.
                record.PendingLine = line;
                PendingPersistence.Add(record);
            }
        }
    }
}

// Producer:Betsy
