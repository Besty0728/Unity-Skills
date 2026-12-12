using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal sealed class ImmutableJobLogEntry
    {
        public long timestamp { get; }
        public string level { get; }
        public string stage { get; }
        public string message { get; }
        public string code { get; }

        internal ImmutableJobLogEntry(long timestamp, string level, string stage, string message, string code)
        {
            this.timestamp = timestamp;
            this.level = level;
            this.stage = stage;
            this.message = message;
            this.code = code;
        }
    }

    internal sealed class ImmutableJobProgressEvent
    {
        public long timestamp { get; }
        public int progress { get; }
        public string stage { get; }
        public string description { get; }

        internal ImmutableJobProgressEvent(long timestamp, int progress, string stage, string description)
        {
            this.timestamp = timestamp;
            this.progress = progress;
            this.stage = stage;
            this.description = description;
        }
    }

    /// <summary>
    /// Deep-copied, thread-safe snapshot of a <see cref="BatchJobRecord"/> for lock-free HTTP reads.
    /// Background HTTP threads must only read this immutable type and never touch mutable job lists/dictionaries.
    /// </summary>
    internal sealed class ImmutableJobSnapshot
    {
        public string jobId { get; }
        public string kind { get; }
        public string status { get; }
        public int progress { get; }
        public string currentStage { get; }
        public string progressStage { get; }
        public long startedAt { get; }
        public long updatedAt { get; }
        public int processedItems { get; }
        public int totalItems { get; }
        public string resultSummary { get; }
        public string error { get; }
        public string[] warnings { get; }
        public string reportId { get; }
        public string relatedWorkflowId { get; }
        public bool canCancel { get; }
        public bool terminal { get; }
        public ImmutableJobLogEntry[] logs { get; }
        public ImmutableJobProgressEvent[] progressEvents { get; }
        public string metadataJson { get; }
        public string resultDataJson { get; }

        private ImmutableJobSnapshot(
            string jobId,
            string kind,
            string status,
            int progress,
            string currentStage,
            string progressStage,
            long startedAt,
            long updatedAt,
            int processedItems,
            int totalItems,
            string resultSummary,
            string error,
            string[] warnings,
            string reportId,
            string relatedWorkflowId,
            bool canCancel,
            bool terminal,
            ImmutableJobLogEntry[] logs,
            ImmutableJobProgressEvent[] progressEvents,
            string metadataJson,
            string resultDataJson)
        {
            this.jobId = jobId;
            this.kind = kind;
            this.status = status;
            this.progress = progress;
            this.currentStage = currentStage;
            this.progressStage = progressStage;
            this.startedAt = startedAt;
            this.updatedAt = updatedAt;
            this.processedItems = processedItems;
            this.totalItems = totalItems;
            this.resultSummary = resultSummary;
            this.error = error;
            this.warnings = warnings;
            this.reportId = reportId;
            this.relatedWorkflowId = relatedWorkflowId;
            this.canCancel = canCancel;
            this.terminal = terminal;
            this.logs = logs;
            this.progressEvents = progressEvents;
            this.metadataJson = metadataJson;
            this.resultDataJson = resultDataJson;
        }

        internal static ImmutableJobSnapshot FromRecord(BatchJobRecord record)
        {
            if (record == null)
                return null;

            string[] warningsCopy = record.warnings == null || record.warnings.Count == 0
                ? Array.Empty<string>()
                : record.warnings.ToArray();

            ImmutableJobLogEntry[] logsCopy;
            if (record.logs == null || record.logs.Count == 0)
            {
                logsCopy = Array.Empty<ImmutableJobLogEntry>();
            }
            else
            {
                var list = new List<ImmutableJobLogEntry>(record.logs.Count);
                foreach (var entry in record.logs)
                {
                    if (entry != null)
                        list.Add(new ImmutableJobLogEntry(entry.timestamp, entry.level, entry.stage, entry.message, entry.code));
                }
                logsCopy = list.ToArray();
            }

            ImmutableJobProgressEvent[] eventsCopy;
            if (record.progressEvents == null || record.progressEvents.Count == 0)
            {
                eventsCopy = Array.Empty<ImmutableJobProgressEvent>();
            }
            else
            {
                var list = new List<ImmutableJobProgressEvent>(record.progressEvents.Count);
                foreach (var evt in record.progressEvents)
                {
                    if (evt != null)
                        list.Add(new ImmutableJobProgressEvent(evt.timestamp, evt.progress, evt.stage, evt.description));
                }
                eventsCopy = list.ToArray();
            }

            string metadataJson = null;
            if (record.metadata != null)
            {
                try { metadataJson = JsonConvert.SerializeObject(record.metadata, SkillsCommon.JsonSettings); }
                catch { metadataJson = "{}"; }
            }

            string resultDataJson = null;
            if (record.resultData != null)
            {
                try { resultDataJson = JsonConvert.SerializeObject(record.resultData, SkillsCommon.JsonSettings); }
                catch { resultDataJson = "null"; }
            }

            bool terminal = string.Equals(record.status, "completed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(record.status, "failed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(record.status, "cancelled", StringComparison.OrdinalIgnoreCase);

            return new ImmutableJobSnapshot(
                record.jobId,
                record.kind,
                record.status,
                record.progress,
                record.currentStage,
                record.progressStage,
                record.startedAt,
                record.updatedAt,
                record.processedItems,
                record.totalItems,
                record.resultSummary,
                record.error,
                warningsCopy,
                record.reportId,
                record.relatedWorkflowId,
                record.canCancel,
                terminal,
                logsCopy,
                eventsCopy,
                metadataJson,
                resultDataJson);
        }
    }

    internal static class BatchPersistence
    {
        private static readonly JsonSerializerSettings JsonSettings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented
        };

        private static readonly object SyncRoot = new object();
        private static BatchStorageState _state;
        private static bool _dirty;
        [ThreadStatic] private static int _transientScopeDepth;

        // Thread-safe immutable job snapshot store for lock-free HTTP-thread reads.
        private static readonly ConcurrentDictionary<string, ImmutableJobSnapshot> _jobSnapshots =
            new ConcurrentDictionary<string, ImmutableJobSnapshot>(StringComparer.OrdinalIgnoreCase);
        private static volatile ImmutableJobSnapshot[] _orderedJobsSnapshot = Array.Empty<ImmutableJobSnapshot>();
        private static volatile bool _hasSnapshot;
        private static int _activeJobCount;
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
                state = JsonConvert.DeserializeObject<BatchStorageState>(File.ReadAllText(path));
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
                LibraryStateFile.WriteAllText(StoragePath, JsonConvert.SerializeObject(_state, JsonSettings));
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
                // generation stays behind as the backup the loader can fall back to.
                var json = JsonConvert.SerializeObject(_state, JsonSettings);
                LibraryStateFile.WriteAllText(StoragePath, json, BackupPath);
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
                _state.jobs.RemoveAll(j => j.jobId == job.jobId);
                CompactJob(job);
                _state.jobs.Add(job);
                _state.jobs = _state.jobs
                    .OrderByDescending(j => j.updatedAt)
                    .Take(100)
                    .ToList();
                _dirty = true;
                UpsertSnapshotLocked(job);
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
                if (!string.IsNullOrEmpty(jobId))
                    _jobSnapshots.TryRemove(jobId, out _);
                RebuildOrderedSnapshotsLocked();
                NotifySnapshotChanged();
            }
        }

        internal static bool HasSnapshot => _hasSnapshot;
        internal static long SnapshotVersion => Interlocked.Read(ref _snapshotVersion);
        internal static int ActiveJobCount => Volatile.Read(ref _activeJobCount);

        internal static ImmutableJobSnapshot GetJobSnapshot(string jobId)
        {
            if (string.IsNullOrEmpty(jobId))
                return null;
            return _jobSnapshots.TryGetValue(jobId, out var snap) ? snap : null;
        }

        internal static ImmutableJobSnapshot[] ListJobSnapshots(int limit)
        {
            int clamped = Math.Max(1, limit);
            var ordered = _orderedJobsSnapshot;
            if (ordered == null || ordered.Length == 0)
                return Array.Empty<ImmutableJobSnapshot>();
            if (ordered.Length <= clamped)
                return ordered;
            var slice = new ImmutableJobSnapshot[clamped];
            Array.Copy(ordered, 0, slice, 0, clamped);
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

        private static void RebuildSnapshotsLocked()
        {
            _jobSnapshots.Clear();
            if (_state?.jobs != null)
            {
                foreach (var job in _state.jobs)
                {
                    if (job == null || string.IsNullOrEmpty(job.jobId))
                        continue;
                    var snap = ImmutableJobSnapshot.FromRecord(job);
                    if (snap != null)
                        _jobSnapshots[snap.jobId] = snap;
                }
            }

            RebuildOrderedSnapshotsLocked();
            _hasSnapshot = true;
            NotifySnapshotChanged();
        }

        private static void UpsertSnapshotLocked(BatchJobRecord job)
        {
            if (job != null && !string.IsNullOrEmpty(job.jobId))
            {
                var snap = ImmutableJobSnapshot.FromRecord(job);
                if (snap != null)
                    _jobSnapshots[snap.jobId] = snap;
            }

            RebuildOrderedSnapshotsLocked();
            _hasSnapshot = true;
            NotifySnapshotChanged();
        }

        private static void RebuildOrderedSnapshotsLocked()
        {
            if (_state?.jobs == null || _state.jobs.Count == 0)
            {
                _orderedJobsSnapshot = Array.Empty<ImmutableJobSnapshot>();
                Volatile.Write(ref _activeJobCount, 0);
                return;
            }

            var list = new List<ImmutableJobSnapshot>(_state.jobs.Count);
            int active = 0;
            foreach (var job in _state.jobs)
            {
                if (job == null || string.IsNullOrEmpty(job.jobId))
                    continue;
                if (_jobSnapshots.TryGetValue(job.jobId, out var snap))
                {
                    list.Add(snap);
                    if (!snap.terminal)
                        active++;
                }
            }
            list.Sort((a, b) => b.updatedAt.CompareTo(a.updatedAt));
            _orderedJobsSnapshot = list.ToArray();
            Volatile.Write(ref _activeJobCount, active);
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
                _jobSnapshots.Clear();
                _orderedJobsSnapshot = Array.Empty<ImmutableJobSnapshot>();
                _hasSnapshot = false;
                Volatile.Write(ref _activeJobCount, 0);
                NotifySnapshotChanged();
            }
            EnsureLoaded();
        }

        private sealed class TestScope : IDisposable
        {
            private readonly string _oldDirectory;
            private readonly BatchStorageState _oldState;
            private readonly bool _oldDirty;
            private readonly KeyValuePair<string, ImmutableJobSnapshot>[] _oldSnapshots;
            private readonly ImmutableJobSnapshot[] _oldOrdered;
            private readonly bool _oldHasSnapshot;
            private readonly int _oldActiveJobCount;

            internal TestScope(string directory)
            {
                lock (SyncRoot)
                {
                    _oldDirectory = _storageDirectoryForTests;
                    _oldState = _state;
                    _oldDirty = _dirty;
                    _oldSnapshots = _jobSnapshots.ToArray();
                    _oldOrdered = _orderedJobsSnapshot;
                    _oldHasSnapshot = _hasSnapshot;
                    _oldActiveJobCount = Volatile.Read(ref _activeJobCount);

                    _storageDirectoryForTests = directory;
                    _state = null;
                    _dirty = false;
                    _jobSnapshots.Clear();
                    _orderedJobsSnapshot = Array.Empty<ImmutableJobSnapshot>();
                    _hasSnapshot = false;
                    Volatile.Write(ref _activeJobCount, 0);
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
                    _jobSnapshots.Clear();
                    if (_oldSnapshots != null)
                    {
                        foreach (var kv in _oldSnapshots)
                            _jobSnapshots[kv.Key] = kv.Value;
                    }
                    _orderedJobsSnapshot = _oldOrdered ?? Array.Empty<ImmutableJobSnapshot>();
                    _hasSnapshot = _oldHasSnapshot;
                    Volatile.Write(ref _activeJobCount, _oldActiveJobCount);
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
