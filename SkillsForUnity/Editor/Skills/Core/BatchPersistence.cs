using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{

    internal static partial class BatchPersistence
    {
        internal const int MaxPersistedLogWindowEntries = 30;
        internal const int MaxPersistedLogMessageChars = 1024;
        internal const int MaxPersistedLogStackTraceChars = 2048;
        private const int StreamBufferBytes = 16 * 1024;

        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.None
        };

        private static readonly JsonSerializer Serializer = JsonSerializer.Create(JsonSettings);

        private static readonly object SyncRoot = new object();
        private static BatchStorageState _state;
        private static bool _dirty;
        [ThreadStatic] private static int _transientScopeDepth;

        // Writers build the entire index under SyncRoot. HTTP readers always see a complete generation.
        private sealed class JobIndex
        {
            public readonly Dictionary<string, ImmutableJobSnapshot> ById;
            public readonly ImmutableJobSnapshot[] Ordered;
            public readonly int Active;
            public readonly bool HasActiveCompileJobs;
            public readonly string ActiveCompileJobId;

            public JobIndex(Dictionary<string, ImmutableJobSnapshot> byId, ImmutableJobSnapshot[] ordered, int active, bool hasActiveCompileJobs, string activeCompileJobId)
            {
                ById = byId;
                Ordered = ordered;
                Active = active;
                HasActiveCompileJobs = hasActiveCompileJobs;
                ActiveCompileJobId = activeCompileJobId;
            }
        }

        private static volatile JobIndex _published;
        private static long _snapshotVersion;
        private static readonly object _snapshotSignalLock = new object();
        private static readonly ManualResetEventSlim _snapshotChanged = new ManualResetEventSlim(false);

        private static string _storageDirectoryForTests;

        private static string StorageDirectory => _storageDirectoryForTests ?? Path.Combine(Application.dataPath, "../Library/UnitySkills");
        private static string StoragePath => Path.Combine(StorageDirectory, "batch_state.json");
        // The generation each save replaces. The loader falls back to it only when the current file is unreadable.
        private static string BackupPath => StoragePath + ".bak";
        // An unreadable current file is copied here before anything overwrites it, so the evidence survives.
        private static string CorruptPath => StoragePath + ".corrupt";

        internal static BatchStorageState State
        {
            get
            {
                EnsureLoaded();
                return _state;
            }
        }

        internal static void EnsureLoaded()
        {
            if (_state != null)
                return;

            lock (SyncRoot)
            {
                if (_state != null)
                    return;

                // An asset import worker shares this Library folder but not the job table: it never parses the file
                // the main editor may be rewriting, and Save never lets it write its copy over the editor's.
                bool recovered = false;
                _state = ImportWorkerGate.IsWorkerProcess ? new BatchStorageState() : LoadStateLocked(out recovered);
                EnsureDefaults();
                CompactLoadedStateLocked();
                if (recovered)
                    PersistRecoveredStateLocked();
                PruneExpiredPreviews();
                NormalizeRunningJobsAfterReload();
                RebuildSnapshotsLocked();
            }
        }

        /// <summary>
        /// Reads the current file. Save swaps whole documents in by rename, so an unreadable current file means outside
        /// damage: its bytes are kept as batch_state.json.corrupt and the previous generation is used instead.
        /// </summary>
        private static BatchStorageState LoadStateLocked(out bool recoveredFromBackup)
        {
            recoveredFromBackup = false;
            string path = StoragePath;
            if (!File.Exists(path))
            {
                // An editor kill between the two renames of a backed-up swap leaves the next generation, complete,
                // under the temp name. A deleted state file with no temp file is a deliberate reset: start empty.
                string tmp = path + LibraryStateFile.TempSuffix;
                return File.Exists(tmp) && TryReadState(tmp, out var promoted, out _) ? promoted : new BatchStorageState();
            }

            if (TryReadState(path, out var current, out string error))
                return current;

            bool kept = TryKeepUnreadableCopy(path);
            string keptNote = kept ? $" The unreadable file is kept as {Path.GetFileName(CorruptPath)}." : string.Empty;
            if (File.Exists(BackupPath) && TryReadState(BackupPath, out var previous, out _))
            {
                recoveredFromBackup = true;
                int failed = FailUnfinishedJobs(previous);
                SkillsLogger.LogWarning($"Failed to load batch state: {error} Restored {previous.jobs?.Count ?? 0} jobs from the previous generation; " +
                    $"{failed} unfinished jobs from it were marked failed instead of resumed.{keptNote}");
                return previous;
            }

            SkillsLogger.LogWarning($"Failed to load batch state: {error} No readable previous generation; starting empty.{keptNote}");
            return new BatchStorageState();
        }

        private static bool TryReadState(string path, out BatchStorageState state, out string error)
        {
            try
            {
                // Every save writes an object, so an empty or null document is damage, not an empty job table.
                // Stream directly from disk to avoid allocating a whole-file string in Mono's Boehm LOH.
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new StreamReader(stream, SkillsCommon.Utf8NoBom, detectEncodingFromByteOrderMarks: true, bufferSize: StreamBufferBytes))
                using (var jsonReader = new JsonTextReader(reader))
                {
                    state = Serializer.Deserialize<BatchStorageState>(jsonReader);
                    if (state != null && jsonReader.Read())
                        throw new JsonReaderException("Unexpected trailing content after batch state JSON.");
                }
                error = state == null ? "The file holds no JSON object." : null;
                return state != null;
            }
            catch (Exception ex)
            {
                state = null;
                error = ex.Message;
                return false;
            }
        }

        private static void WriteStateToStream(Stream stream, BatchStorageState state)
        {
            using (var writer = new StreamWriter(stream, SkillsCommon.Utf8NoBom, StreamBufferBytes, leaveOpen: true))
            using (var jsonWriter = new JsonTextWriter(writer) { CloseOutput = false })
            {
                Serializer.Serialize(jsonWriter, state);
                jsonWriter.Flush();
                writer.Flush();
            }
        }

        private static bool TryKeepUnreadableCopy(string path)
        {
            try
            {
                File.Copy(path, CorruptPath, true);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// A previous generation can predate a job's last progress, so resuming its unfinished jobs could repeat work
        /// that already ran. They end as failed with the reason; finished jobs keep their results.
        /// </summary>
        private static int FailUnfinishedJobs(BatchStorageState state)
        {
            if (state?.jobs == null)
                return 0;

            const string Stage = "state_recovery";
            const string Message = "The batch state file was unreadable and this job was restored from the previous generation, " +
                "which may predate its last progress; it was not resumed. Check the project state before submitting it again.";
            int failed = 0;
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var job in state.jobs.Where(job => job != null && !IsTerminalStatus(job.status)))
            {
                job.status = "failed";
                job.currentStage = Stage;
                job.progressStage = Stage;
                job.error = Message;
                job.resultSummary = Message;
                job.updatedAt = now;
                job.logs ??= new System.Collections.Generic.List<BatchJobLogEntry>();
                job.logs.Add(new BatchJobLogEntry { timestamp = now, level = "error", stage = Stage, message = Message, code = "state_recovered_from_backup" });
                failed++;
            }
            return failed;
        }

        private static bool IsTerminalStatus(string status) =>
            status == "completed" || status == "failed" || status == "cancelled";

        /// <summary>
        /// Writes the restored generation over the unreadable file at once, without rotating that file into the backup
        /// slot, so a kill before the next regular save does not lose the recovery.
        /// </summary>
        private static void PersistRecoveredStateLocked()
        {
            try
            {
                PruneExpiredPreviews();
                LibraryStateFile.Write(StoragePath, stream => WriteStateToStream(stream, _state));
                _dirty = false;
            }
            catch (Exception ex)
            {
                _dirty = true;
                SkillsLogger.LogWarning($"Failed to save the restored batch state: {ex.Message}");
            }
        }

        internal static bool IsTransientScopeActive => _transientScopeDepth > 0;

        internal static IDisposable BeginTransientScope()
        {
            _transientScopeDepth++;
            return new TransientScopeHandle();
        }

        internal static void Save()
        {
            EnsureLoaded();

            lock (SyncRoot)
            {
                EnsureDefaults();
                PruneExpiredPreviews();
                RebuildSnapshotsLocked();
                if (ImportWorkerGate.IsWorkerProcess)
                    return;

                // Temp file + rename: a reload, a kill or a reader never sees half a document, and the replaced
                // generation stays behind as the backup the loader can fall back to. Stream straight to the temp
                // file instead of materializing multi-megabyte JSON strings and UTF-8 buffers on every save.
                LibraryStateFile.Write(StoragePath, stream => WriteStateToStream(stream, _state), BackupPath);
                _dirty = false;
            }
        }

        /// <summary>
        /// Flush pending writes to disk when state has been modified. Should be called at key state transitions (job completed, cancelled, failed).
        /// </summary>
        internal static void FlushIfDirty()
        {
            if (_dirty) Save();
        }

        internal static void UpsertPreview(BatchPreviewEnvelope preview)
        {
            if (IsTransientScopeActive)
                return;

            EnsureLoaded();
            lock (SyncRoot)
            {
                _state.previews.RemoveAll(p => p.confirmToken == preview.confirmToken);
                _state.previews.Add(preview);
            }
            Save();
        }

        internal static BatchPreviewEnvelope GetPreview(string confirmToken)
        {
            EnsureLoaded();
            PruneExpiredPreviews();
            return _state.previews.FirstOrDefault(p => string.Equals(p.confirmToken, confirmToken, StringComparison.OrdinalIgnoreCase));
        }

        internal static void RemovePreview(string confirmToken)
        {
            if (IsTransientScopeActive)
                return;

            EnsureLoaded();
            lock (SyncRoot)
            {
                _state.previews.RemoveAll(p => string.Equals(p.confirmToken, confirmToken, StringComparison.OrdinalIgnoreCase));
            }
            Save();
        }

        internal static void UpsertReport(BatchReportRecord report)
        {
            if (IsTransientScopeActive)
                return;

            EnsureLoaded();
            lock (SyncRoot)
            {
                _state.reports.RemoveAll(r => r.reportId == report.reportId);
                CompactReport(report);
                _state.reports.Add(report);
                _state.reports = _state.reports
                    .OrderByDescending(r => r.createdAt)
                    .Take(100)
                    .ToList();
            }
            Save();
        }

        internal static BatchReportRecord GetReport(string reportId)
        {
            EnsureLoaded();
            return _state.reports.FirstOrDefault(r => string.Equals(r.reportId, reportId, StringComparison.OrdinalIgnoreCase));
        }

        internal static BatchReportRecord[] ListReports(int limit)
        {
            EnsureLoaded();
            return _state.reports
                .OrderByDescending(r => r.createdAt)
                .Take(Mathf.Max(1, limit))
                .ToArray();
        }

        internal static void UpsertJob(BatchJobRecord job)
        {
            if (IsTransientScopeActive)
                return;

            EnsureLoaded();
            lock (SyncRoot)
            {
                _state.jobs.RemoveAll(j => string.Equals(j.jobId, job.jobId, StringComparison.OrdinalIgnoreCase));
                CompactJob(job);
                _state.jobs.Add(job);
                _state.jobs = _state.jobs
                    .OrderByDescending(j => j.updatedAt)
                    .Take(100)
                    .ToList();
                _dirty = true;
                PublishJobsLocked(job);
            }
        }

        internal static BatchJobRecord GetJob(string jobId)
        {
            EnsureLoaded();
            return _state.jobs.FirstOrDefault(j => string.Equals(j.jobId, jobId, StringComparison.OrdinalIgnoreCase));
        }

        internal static BatchJobRecord[] ListJobs(int limit)
        {
            EnsureLoaded();
            return _state.jobs
                .OrderByDescending(j => j.updatedAt)
                .Take(Mathf.Max(1, limit))
                .ToArray();
        }

        internal static void RemoveJob(string jobId)
        {
            if (IsTransientScopeActive)
                return;

            EnsureLoaded();
            lock (SyncRoot)
            {
                _state.jobs.RemoveAll(j => string.Equals(j.jobId, jobId, StringComparison.OrdinalIgnoreCase));
                _dirty = true;
                PublishJobsLocked();
            }
        }

        internal static bool HasSnapshot => _published != null;
        internal static long SnapshotVersion => Interlocked.Read(ref _snapshotVersion);
        internal static int ActiveJobCount => _published?.Active ?? 0;
        internal static bool HasActiveCompileJobs => _published?.HasActiveCompileJobs == true;
        internal static string ActiveCompileJobId => _published?.ActiveCompileJobId;

        internal static ImmutableJobSnapshot GetJobSnapshot(string jobId)
        {
            if (string.IsNullOrEmpty(jobId))
                return null;
            var index = _published;
            return index != null && index.ById.TryGetValue(jobId, out var snap) ? snap : null;
        }

        internal static ImmutableJobSnapshot[] ListJobSnapshots(int limit)
        {
            int clamped = Math.Max(1, limit);
            var ordered = _published?.Ordered;
            if (ordered == null || ordered.Length == 0)
                return Array.Empty<ImmutableJobSnapshot>();
            var slice = new ImmutableJobSnapshot[Math.Min(ordered.Length, clamped)];
            Array.Copy(ordered, slice, slice.Length);
            return slice;
        }

        internal static bool WaitSnapshotChange(int timeoutMs) =>
            WaitSnapshotChange(Interlocked.Read(ref _snapshotVersion), timeoutMs);

        internal static bool WaitSnapshotChange(long seenVersion, int timeoutMs)
        {
            if (Interlocked.Read(ref _snapshotVersion) != seenVersion)
                return true;

            int boundedMs = Math.Max(0, timeoutMs);
            if (boundedMs == 0)
                return false;

            lock (_snapshotSignalLock)
            {
                if (Interlocked.Read(ref _snapshotVersion) != seenVersion)
                    return true;
                _snapshotChanged.Reset();
                Monitor.Wait(_snapshotSignalLock, boundedMs);
                return Interlocked.Read(ref _snapshotVersion) != seenVersion;
            }
        }

        internal static void PulseSnapshotWaiters()
        {
            lock (_snapshotSignalLock)
            {
                _snapshotChanged.Set();
                Monitor.PulseAll(_snapshotSignalLock);
            }
        }

        private static void RebuildSnapshotsLocked() => PublishJobsLocked(rebuild: true);

        // A save may follow in-place record changes. On incremental updates reuse unchanged snapshots
        // but rebuild membership from the retained job list so evicted IDs cannot survive the 100-job cap.
        private static void PublishJobsLocked(BatchJobRecord changed = null, bool rebuild = false)
        {
            var previous = rebuild ? null : _published;
            var jobs = _state.jobs;
            var byId = new Dictionary<string, ImmutableJobSnapshot>(jobs.Count, StringComparer.OrdinalIgnoreCase);
            var ordered = new List<ImmutableJobSnapshot>(jobs.Count);
            int active = 0;
            bool hasActiveCompileJobs = false;
            foreach (var job in jobs)
            {
                if (job == null || string.IsNullOrEmpty(job.jobId))
                    continue;
                if (previous == null || ReferenceEquals(job, changed) ||
                    !previous.ById.TryGetValue(job.jobId, out var snap))
                    snap = ImmutableJobSnapshot.FromRecord(job);
                byId[job.jobId] = snap;
                ordered.Add(snap);
                if (!snap.terminal)
                {
                    active++;
                    if (string.Equals(snap.kind, "compile", StringComparison.OrdinalIgnoreCase))
                        hasActiveCompileJobs = true;
                }
            }
            ordered.Sort((a, b) => b.updatedAt.CompareTo(a.updatedAt));
            string activeCompileJobId = null;
            if (hasActiveCompileJobs)
            {
                foreach (var snap in ordered)
                {
                    if (!snap.terminal && string.Equals(snap.kind, "compile", StringComparison.OrdinalIgnoreCase))
                    {
                        activeCompileJobId = snap.jobId;
                        break;
                    }
                }
            }
            _published = new JobIndex(byId, ordered.ToArray(), active, hasActiveCompileJobs, activeCompileJobId);
            NotifySnapshotChanged();
        }

        private static void NotifySnapshotChanged()
        {
            lock (_snapshotSignalLock)
            {
                Interlocked.Increment(ref _snapshotVersion);
                _snapshotChanged.Set();
                Monitor.PulseAll(_snapshotSignalLock);
            }
        }

        private static void NormalizeRunningJobsAfterReload()
        {
            if (_state?.jobs == null)
                return;

            foreach (var job in _state.jobs.Where(j => j != null))
            {
                if (job.status != "completed" &&
                    job.status != "failed" &&
                    job.status != "cancelled")
                {
                    job.status = "reconnecting";
                    job.currentStage = "domain_reload_recovery";
                    job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    job.logs.Add(new BatchJobLogEntry
                    {
                        timestamp = job.updatedAt,
                        level = "warn",
                        stage = "recovery",
                        message = "Job reloaded after domain reload and will resume automatically.",
                        code = "domain_reload_recovery"
                    });
                }
            }
        }

        private static void PruneExpiredPreviews()
        {
            if (_state?.previews == null)
                return;

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            _state.previews.RemoveAll(p => p == null || p.expiresAt <= now);
        }

        private static void EnsureDefaults()
        {
            _state ??= new BatchStorageState();
            _state.previews ??= new System.Collections.Generic.List<BatchPreviewEnvelope>();
            _state.reports ??= new System.Collections.Generic.List<BatchReportRecord>();
            _state.jobs ??= new System.Collections.Generic.List<BatchJobRecord>();

            foreach (var preview in _state.previews.Where(preview => preview != null))
            {
                preview.items ??= new System.Collections.Generic.List<BatchPreviewItem>();
                preview.operation ??= new System.Collections.Generic.Dictionary<string, object>();
            }

            foreach (var report in _state.reports.Where(report => report != null))
            {
                report.operation ??= new System.Collections.Generic.Dictionary<string, object>();
                report.items ??= new System.Collections.Generic.List<BatchReportItemRecord>();
                report.failureGroups ??= new System.Collections.Generic.List<BatchFailureGroup>();
                report.totals ??= new BatchReportTotals();
            }

            foreach (var job in _state.jobs.Where(job => job != null))
            {
                if (job.preview != null)
                {
                    job.preview.items ??= new System.Collections.Generic.List<BatchPreviewItem>();
                    job.preview.operation ??= new System.Collections.Generic.Dictionary<string, object>();
                }
                job.items ??= new System.Collections.Generic.List<BatchReportItemRecord>();
                job.logs ??= new System.Collections.Generic.List<BatchJobLogEntry>();
                job.warnings ??= new System.Collections.Generic.List<string>();
                job.metadata ??= new System.Collections.Generic.Dictionary<string, object>();
                job.resultData ??= new System.Collections.Generic.Dictionary<string, object>();
            }
        }

        private static void CompactReport(BatchReportRecord report)
        {
            if (report == null)
                return;

            report.items ??= new System.Collections.Generic.List<BatchReportItemRecord>();
            report.failureGroups ??= new System.Collections.Generic.List<BatchFailureGroup>();

            if (report.items.Count > 200)
                report.items = report.items.Take(200).ToList();

            if (report.failureGroups.Count > 50)
                report.failureGroups = report.failureGroups.Take(50).ToList();
        }

        private static void CompactJob(BatchJobRecord job)
        {
            if (job == null)
                return;

            job.items ??= new System.Collections.Generic.List<BatchReportItemRecord>();
            job.logs ??= new System.Collections.Generic.List<BatchJobLogEntry>();
            job.progressEvents ??= new System.Collections.Generic.List<BatchJobProgressEvent>();
            job.warnings ??= new System.Collections.Generic.List<string>();
            job.resultData ??= new System.Collections.Generic.Dictionary<string, object>();

            if (job.items.Count > 100)
                job.items = job.items.Take(100).ToList();

            if (job.logs.Count > 100)
                job.logs = job.logs.Skip(job.logs.Count - 100).ToList();

            if (job.progressEvents.Count > 100)
                job.progressEvents = job.progressEvents.Skip(job.progressEvents.Count - 100).ToList();

            if (job.warnings.Count > 20)
                job.warnings = job.warnings.Take(20).ToList();

            CompactLogWindow(job.resultData);
        }

        private static void CompactLoadedStateLocked()
        {
            if (_state == null)
                return;

            if (_state.reports != null)
            {
                foreach (var report in _state.reports)
                    CompactReport(report);
            }

            if (_state.jobs != null)
            {
                foreach (var job in _state.jobs)
                    CompactJob(job);
            }
        }

        private static void CompactLogWindow(Dictionary<string, object> resultData)
        {
            if (resultData == null || !resultData.TryGetValue("logWindow", out var rawWindow))
                return;
            if (!(rawWindow is JObject logWindow) || !(logWindow["logs"] is JArray logs))
                return;

            if (logs.Count > MaxPersistedLogWindowEntries)
            {
                var trimmed = new JArray();
                int start = logs.Count - MaxPersistedLogWindowEntries;
                for (int i = start; i < logs.Count; i++)
                    trimmed.Add(logs[i]);
                logWindow["logs"] = trimmed;
                logWindow["persistedTruncated"] = true;
                logs = trimmed;
            }

            for (int i = 0; i < logs.Count; i++)
            {
                if (!(logs[i] is JObject entry))
                    continue;
                TruncateStringField(entry, "message", MaxPersistedLogMessageChars);
                TruncateStringField(entry, "stackTrace", MaxPersistedLogStackTraceChars);
            }
        }

        private static void TruncateStringField(JObject entry, string fieldName, int maxChars)
        {
            var token = entry[fieldName];
            if (token == null || token.Type != JTokenType.String)
                return;
            string value = token.Value<string>();
            if (value != null && value.Length > maxChars)
                entry[fieldName] = value.Substring(0, maxChars);
        }

        /// <summary>Points persistence at <paramref name="directory"/> with nothing loaded; Dispose restores the live state.</summary>
        internal static IDisposable BeginTestScope(string directory) => new TestScope(directory);

        internal static bool HasUnflushedChangesForTests => _dirty;

        /// <summary>Drops the in-memory state and loads it again, as a domain reload does.</summary>
        internal static void ReloadForTests()
        {
            lock (SyncRoot)
            {
                _state = null;
                _dirty = false;
                _published = null;
                NotifySnapshotChanged();
            }
            EnsureLoaded();
        }

        private sealed class TestScope : IDisposable
        {
            private readonly string _oldDirectory;
            private readonly BatchStorageState _oldState;
            private readonly bool _oldDirty;
            private readonly JobIndex _oldIndex;

            internal TestScope(string directory)
            {
                lock (SyncRoot)
                {
                    _oldDirectory = _storageDirectoryForTests;
                    _oldState = _state;
                    _oldDirty = _dirty;
                    _oldIndex = _published;

                    _storageDirectoryForTests = directory;
                    _state = null;
                    _dirty = false;
                    _published = null;
                    NotifySnapshotChanged();
                }
            }

            public void Dispose()
            {
                lock (SyncRoot)
                {
                    _storageDirectoryForTests = _oldDirectory;
                    _state = _oldState;
                    _dirty = _oldDirty;
                    _published = _oldIndex;
                    NotifySnapshotChanged();
                }
            }
        }

        private sealed class TransientScopeHandle : IDisposable
        {
            private bool _disposed;

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                if (_transientScopeDepth > 0)
                    _transientScopeDepth--;
            }
        }
    }
}

// Producer:Betsy
