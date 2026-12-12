using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal static partial class WorkflowStore
    {
        #region Initialization and legacy history

        /// <summary>
        /// Runs once per domain, on the first store access: moves a pre-3.0 history aside (it is not migrated), creates the
        /// store and reads head.json. Costs a few stats and no directory enumeration once the store exists.
        /// </summary>
        internal static void EnsureInitialized()
        {
            if (_initialized)
                return;
            _initialized = true;
            _head = new Head();
            _headReadable = false;
            _nextSeqWithoutReplay = 0;
            _bytesSinceSizeCheck = 0;

            bool rootExisted = Directory.Exists(Root);
            if (rootExisted)
                _headReadable = TryReadHead(out _head);
            _head ??= new Head();

            long movedAtMs = MoveLegacyHistory(scanCorruptCopies: !rootExisted);
            if (movedAtMs > 0 && _head.LegacyMovedAtMs == 0)
                _head.LegacyMovedAtMs = movedAtMs;
            if (!rootExisted || (movedAtMs > 0 && _headReadable))
            {
                try
                {
                    Directory.CreateDirectory(Root);
                    WriteHead();
                    _headReadable = true;
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogError($"Failed to create the workflow history store: {ex.Message}");
                }
            }

            _activeBytes = 0;
            _activeLines = 0;
            if (File.Exists(ActiveLogPath))
            {
                _activeBytes = new FileInfo(ActiveLogPath).Length;
                _activeLines = -1;
            }
        }

        /// <summary>
        /// Moves workflow_history.json (with its .bak, .tmp and quarantined copies) and workflow_files/ into
        /// workflow_legacy/. Returns the move time, or 0 when nothing was moved; an item that cannot be moved (a Windows
        /// lock) stays and is retried at the next initialization.
        /// </summary>
        private static long MoveLegacyHistory(bool scanCorruptCopies)
        {
            string parent = ParentDirectory;
            string history = Path.Combine(parent, LegacyHistoryName);
            var files = new List<string> { history, history + ".bak", history + LibraryStateFile.TempSuffix }
                .Where(File.Exists).ToList();
            string blobs = Path.Combine(parent, LegacyFilesName);
            bool hasBlobs = Directory.Exists(blobs);
            if ((scanCorruptCopies || files.Count > 0 || hasBlobs) && Directory.Exists(parent))
            {
                DirectoryEnumerationsForTests++;
                files.AddRange(Directory.GetFiles(parent, "workflow_history.corrupt.*.json"));
            }
            if (files.Count == 0 && !hasBlobs)
                return 0;

            int moved = 0;
            var failures = new List<string>();
            try
            {
                Directory.CreateDirectory(LegacyRoot);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Workflow history: could not create {LegacyDirectoryName}/: {ex.Message}");
                return 0;
            }

            foreach (string file in files)
            {
                try
                {
                    File.Move(file, FreeLegacyPath(Path.GetFileName(file)));
                    moved++;
                }
                catch (Exception ex)
                {
                    failures.Add(Path.GetFileName(file) + ": " + ex.Message);
                }
            }
            if (hasBlobs)
            {
                try
                {
                    Directory.Move(blobs, FreeLegacyPath(LegacyFilesName));
                    moved++;
                }
                catch (Exception ex)
                {
                    failures.Add(LegacyFilesName + ": " + ex.Message);
                }
            }

            SkillsLogger.LogVerbose(
                $"Workflow history: moved {moved} pre-3.0 item(s) to {LegacyDirectoryName}/ (old tasks are not migrated)" +
                (failures.Count > 0 ? "; retrying later: " + string.Join("; ", failures) : "."));
            return moved > 0 ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : 0;
        }

        private static string FreeLegacyPath(string name)
        {
            string path = Path.Combine(LegacyRoot, name);
            if (!File.Exists(path) && !Directory.Exists(path))
                return path;
            return Path.Combine(LegacyRoot, name + "." + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture));
        }

        internal static WorkflowLegacyBackupInfo GetLegacyBackupInfo()
        {
            EnsureInitialized();
            string root = LegacyRoot;
            if (!Directory.Exists(root))
                return null;

            long total = 0;
            DirectoryEnumerationsForTests++;
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(file).Length; }
                catch (Exception) { /* A file that vanished or is locked does not count. */ }
            }

            DateTime movedAtUtc = _head.LegacyMovedAtMs > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(_head.LegacyMovedAtMs).UtcDateTime
                : Directory.GetCreationTimeUtc(root);
            return new WorkflowLegacyBackupInfo(total, movedAtUtc);
        }

        internal static bool DeleteLegacyBackup()
        {
            EnsureInitialized();
            try
            {
                if (Directory.Exists(LegacyRoot))
                    Directory.Delete(LegacyRoot, true);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"Failed to delete the old workflow history backup {LegacyRoot}: {ex.Message}");
                return false;
            }

            // An unreadable head is rewritten by the next replay; writing this one now would reset its seq.
            if (_head.LegacyMovedAtMs != 0 && _headReadable)
            {
                _head.LegacyMovedAtMs = 0;
                TryWriteHead();
            }
            return true;
        }

        /// <summary>Deletes workflow_legacy/ once it is <see cref="LegacyBackupKeepDays"/> days old.</summary>
        internal static void CleanUpLegacyIfDue()
        {
            EnsureInitialized();
            if (_head.LegacyMovedAtMs <= 0)
                return;
            long ageMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _head.LegacyMovedAtMs;
            if (ageMs >= LegacyBackupKeepDays * 24L * 3600 * 1000)
                DeleteLegacyBackup();
        }

        private static bool TryReadHead(out Head head)
        {
            head = null;
            try
            {
                if (!File.Exists(HeadPath))
                    return false;
                head = JsonConvert.DeserializeObject<Head>(File.ReadAllText(HeadPath, SkillsCommon.Utf8NoBom));
                return head != null;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Workflow history head is unreadable, rebuilding it from the log: {ex.Message}");
                head = null;
                return false;
            }
        }

        private static void WriteHead() =>
            LibraryStateFile.WriteAllText(HeadPath, JsonConvert.SerializeObject(_head, Formatting.None));

        private static void TryWriteHead()
        {
            try
            {
                WriteHead();
                _headReadable = true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"Failed to write the workflow history head: {ex.Message}");
            }
        }

        #endregion

        #region Append and seq

        /// <summary>Appends <paramref name="lines"/> to the active segment in one write. False (logged) when it failed.</summary>
        internal static bool Append(IReadOnlyCollection<string> lines)
        {
            if (lines == null || lines.Count == 0)
                return true;
            if (AppendFailsForTests)
                return false;
            EnsureInitialized();

            var text = new StringBuilder();
            foreach (string line in lines)
                text.Append(line).Append('\n');
            byte[] bytes = SkillsCommon.Utf8NoBom.GetBytes(text.ToString());
            try
            {
                LibraryStateFile.AppendLines(ActiveLogPath, bytes);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError($"Failed to save workflow history: {ex.Message}");
                return false;
            }

            AppendsForTests++;
            _activeBytes += bytes.Length;
            if (_activeLines >= 0)
                _activeLines += lines.Count;
            _bytesSinceSizeCheck += bytes.Length;
            return true;
        }

        /// <summary>
        /// Whether the log and the blobs grew by a tenth of <paramref name="capacityBytes"/> since the last size check, so
        /// the next maintenance pass should measure the store.
        /// </summary>
        internal static bool GrewPastSizeCheck(long capacityBytes)
        {
            _bytesSinceSizeCheck += WorkflowFileStore.TakeNewBlobBytes();
            return capacityBytes > 0 && _bytesSinceSizeCheck * 10 >= capacityBytes;
        }

        /// <summary>
        /// The next seq without replaying the log, for the first write after a domain reload: the head's nextSeq, or past
        /// the last newly recorded task in the active segment's tail. False when the head is missing or unreadable, or the
        /// active segment cannot be read; the caller then loads the history.
        /// </summary>
        internal static bool TryAllocateSeqWithoutReplay(out long seq)
        {
            if (!TryPeekSeqWithoutReplay(out seq))
                return false;
            _nextSeqWithoutReplay++;
            return true;
        }

        /// <summary>The seq <see cref="TryAllocateSeqWithoutReplay"/> would return next, without taking it; false as there.</summary>
        internal static bool TryPeekSeqWithoutReplay(out long seq)
        {
            seq = 0;
            EnsureInitialized();
            if (_nextSeqWithoutReplay <= 0)
            {
                if (!_headReadable || !TryReadLastNewSeq(out long lastNew))
                    return false;
                _nextSeqWithoutReplay = Math.Max(_head.NextSeq, lastNew + 1);
            }
            seq = _nextSeqWithoutReplay;
            return true;
        }

        /// <summary>
        /// Seq of the newest "new" task or restore record in the active segment, read backwards from its end in growing
        /// windows; 0 when it holds none (the head then has the answer).
        /// </summary>
        private static bool TryReadLastNewSeq(out long seq)
        {
            seq = 0;
            if (!File.Exists(ActiveLogPath))
                return true;
            try
            {
                using (var stream = new FileStream(ActiveLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long length = stream.Length;
                    for (long window = TailWindowBytes; ; window *= 4)
                    {
                        long start = Math.Max(0, length - window);
                        var buffer = new byte[length - start];
                        stream.Seek(start, SeekOrigin.Begin);
                        int read = 0;
                        while (read < buffer.Length)
                        {
                            int n = stream.Read(buffer, read, buffer.Length - read);
                            if (n <= 0) break;
                            read += n;
                        }

                        string[] lines = SkillsCommon.Utf8NoBom.GetString(buffer, 0, read).Split('\n');
                        // A window that starts mid-file starts mid-line; that partial line is read whole by the next window.
                        int first = start > 0 ? 1 : 0;
                        for (int i = lines.Length - 1; i >= first; i--)
                        {
                            if (string.IsNullOrWhiteSpace(lines[i])) continue;
                            var record = Parse(lines[i]);
                            if (record != null && ((record.Kind == "task" && record.IsNew != 0) || record.Kind == "restore"))
                            {
                                seq = record.Seq;
                                return true;
                            }
                        }
                        if (start == 0)
                            return true;
                    }
                }
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Workflow history tail could not be read: {ex.Message}");
                return false;
            }
        }

        #endregion

        #region Replay

        /// <summary>Everything one replay builds: the tasks, the checkpoints by id and the restore records.</summary>
        private sealed class ReplayState
        {
            public readonly StackBuilder Tasks = new StackBuilder();
            public readonly List<WorkflowCheckpoint> Checkpoints = new List<WorkflowCheckpoint>();
            public readonly List<WorkflowRestoreRecord> Restores = new List<WorkflowRestoreRecord>();
            public readonly Dictionary<string, int> CheckpointIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        }

        /// <summary>One stack under construction: records address tasks by id, in O(1), keeping first-seen order.</summary>
        private sealed class StackBuilder
        {
            private readonly List<WorkflowTask> _items = new List<WorkflowTask>();
            private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.Ordinal);

            public void Put(WorkflowTask task)
            {
                if (_index.TryGetValue(task.id, out int i))
                {
                    _items[i] = task;
                    return;
                }
                _index[task.id] = _items.Count;
                _items.Add(task);
            }

            public void Remove(string id)
            {
                if (id == null || !_index.TryGetValue(id, out int i))
                    return;
                _items[i] = null;
                _index.Remove(id);
            }

            public WorkflowTask Find(string id) => id != null && _index.TryGetValue(id, out int i) ? _items[i] : null;

            public void Clear()
            {
                _items.Clear();
                _index.Clear();
            }

            public List<WorkflowTask> Build() => _items.Where(task => task != null).ToList();
        }

        /// <summary>
        /// Rebuilds the history from every segment, oldest first. A sealed segment missing its .refs gets them rebuilt.
        /// <paramref name="unreadable"/> is set when a segment could not be read or its .refs could not be written: what
        /// was rebuilt then references fewer blobs than the store holds.
        /// </summary>
        internal static WorkflowHistoryData Replay(out bool unreadable)
        {
            EnsureInitialized();
            FullReplaysForTests++;
            unreadable = false;
            LastReplaySkippedLines = 0;

            var state = new ReplayState();
            long maxSeq = 0;
            var segments = ListSealedSegments();
            foreach (int n in segments)
            {
                var refs = File.Exists(RefsPath(n)) ? null : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!ReplayFile(SegmentPath(n), state, refs, ref maxSeq, out _))
                {
                    unreadable = true;
                    continue;
                }
                if (refs != null && !TryWriteRefs(n, refs))
                    unreadable = true;
            }

            _activeLines = 0;
            if (File.Exists(ActiveLogPath))
            {
                if (ReplayFile(ActiveLogPath, state, null, ref maxSeq, out int lines))
                    _activeLines = lines;
                else
                {
                    unreadable = true;
                    _activeLines = -1;
                }
            }

            var history = new WorkflowHistoryData
            {
                tasks = state.Tasks.Build(),
                checkpoints = state.Checkpoints,
                restores = state.Restores,
                nextSeq = Math.Max(_head.NextSeq, maxSeq + 1)
            };

            int lastSegment = segments.Count > 0 ? segments[segments.Count - 1] : 0;
            if (!_headReadable || _head.LastSegment < lastSegment)
            {
                _head.LastSegment = Math.Max(_head.LastSegment, lastSegment);
                _head.NextSeq = history.nextSeq;
                TryWriteHead();
            }
            _nextSeqWithoutReplay = 0;
            return history;
        }

        private static bool ReplayFile(string path, ReplayState state, HashSet<string> refs, ref long maxSeq, out int lineCount)
        {
            lineCount = 0;
            try
            {
                if (SegmentReadFailsForTests != null && SegmentReadFailsForTests(path))
                    throw new IOException("simulated read failure");

                foreach (string line in ReadLinesShared(path))
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    lineCount++;
                    var record = Parse(line);
                    if (record == null || !Apply(record, state))
                    {
                        LastReplaySkippedLines++;
                        continue;
                    }
                    if (record.Kind != "task" && record.Kind != "restore")
                        continue;
                    maxSeq = Math.Max(maxSeq, record.Seq);
                    if (refs != null)
                        AddRecordRefs(record, refs);
                }
                return true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError(
                    $"Failed to read workflow history segment {Path.GetFileName(path)}: {ex.Message}. Workflow store cleanup " +
                    "is paused for this session so the backups of the unread tasks are kept; clear the history to resume it.");
                return false;
            }
        }

        private static bool Apply(Record record, ReplayState state)
        {
            // The undone stack is retired: its records from earlier versions are read and dropped.
            if (record.Stack == UndoneStack)
                return true;
            var stack = record.Stack == TasksStack ? state.Tasks : null;
            switch (record.Kind)
            {
                case "task":
                    if (stack == null || string.IsNullOrEmpty(record.Id))
                        return false;
                    stack.Put(ToTask(record));
                    return true;
                case "cp":
                    if (string.IsNullOrEmpty(record.Id))
                        return false;
                    PutCheckpoint(state, ToCheckpoint(record));
                    return true;
                case "label":
                    if (string.IsNullOrEmpty(record.Id))
                        return false;
                    if (state.CheckpointIndex.TryGetValue(record.Id, out int labelled))
                        state.Checkpoints[labelled].label = record.Label;
                    return true;
                case "restore":
                    if (record.Seq <= 0)
                        return false;
                    state.Restores.Add(ToRestore(record));
                    return true;
                case "drop":
                    if (stack == null)
                        return false;
                    stack.Remove(record.Id);
                    return true;
                case "clear":
                    if (stack == null)
                        return false;
                    stack.Clear();
                    return true;
                case "agent":
                    if (stack == null)
                        return false;
                    var task = stack.Find(record.Id);
                    if (task != null)
                        task.agent = record.Agent;
                    return true;
                default:
                    // A record kind from a newer version: nothing in these two stacks depends on it.
                    return true;
            }
        }

        /// <summary>
        /// Adds a checkpoint, or merges it into the one with its id (see <see cref="MergeCheckpoint"/>), keeping the list order
        /// of first appearance.
        /// </summary>
        private static void PutCheckpoint(ReplayState state, WorkflowCheckpoint checkpoint)
        {
            if (state.CheckpointIndex.TryGetValue(checkpoint.id, out int i))
            {
                state.Checkpoints[i] = MergeCheckpoint(state.Checkpoints[i], checkpoint);
                return;
            }
            state.CheckpointIndex[checkpoint.id] = state.Checkpoints.Count;
            state.Checkpoints.Add(checkpoint);
        }

        /// <summary>
        /// The checkpoint an id holds after <paramref name="incoming"/> is recorded at it. An auto or guard checkpoint never replaces
        /// an existing one, so a position holds one checkpoint and an explicit one is never downgraded or relabelled. Any other kind
        /// replaces it, keeping the existing label unless the new one has a label.
        /// </summary>
        internal static WorkflowCheckpoint MergeCheckpoint(WorkflowCheckpoint existing, WorkflowCheckpoint incoming)
        {
            if (existing == null)
                return incoming;
            if (incoming.kind == WorkflowCheckpoint.KindAuto || incoming.kind == WorkflowCheckpoint.KindGuard)
                return existing;
            if (string.IsNullOrEmpty(incoming.label))
                incoming.label = existing.label;
            return incoming;
        }

        private static WorkflowCheckpoint ToCheckpoint(Record record) => new WorkflowCheckpoint
        {
            id = record.Id,
            seq = record.Seq,
            timestampMs = record.Timestamp,
            agent = record.Agent,
            kind = record.CheckpointKind,
            label = record.Label,
            cursor = record.Cursor
        };

        private static WorkflowRestoreRecord ToRestore(Record record) => new WorkflowRestoreRecord
        {
            seq = record.Seq,
            to = record.To,
            guard = record.Guard,
            agent = record.Agent,
            steps = record.Steps ?? new List<long>(),
            aliases = record.Aliases ?? new List<string[]>(),
            scope = record.Scope
        };

        private static WorkflowTask ToTask(Record record)
        {
            var task = new WorkflowTask
            {
                id = record.Id,
                seq = record.Seq,
                tag = record.Tag,
                description = record.Description,
                timestamp = record.Timestamp,
                sessionId = record.SessionId,
                agent = record.Agent,
                group = record.Group,
                target = record.Target,
                idSession = record.IdSession,
                cursorStart = record.CursorStart,
                cursorEnd = record.CursorEnd,
                snapshotsSkipped = record.SnapshotsSkipped,
                snapshots = new List<ObjectSnapshot>(record.Changes?.Count ?? 0)
            };
            if (record.Changes != null)
            {
                foreach (var change in record.Changes)
                    if (change != null)
                        task.snapshots.Add(ToStub(change));
            }
            return task;
        }

        /// <summary>Every blob hash a segment's records name; false when the segment could not be read.</summary>
        private static bool TryScanRefs(string path, HashSet<string> refs, ref long maxSeq)
        {
            try
            {
                if (SegmentReadFailsForTests != null && SegmentReadFailsForTests(path))
                    throw new IOException("simulated read failure");

                foreach (string line in ReadLinesShared(path))
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    var record = Parse(line);
                    if (record == null || (record.Kind != "task" && record.Kind != "restore"))
                        continue;
                    maxSeq = Math.Max(maxSeq, record.Seq);
                    AddRecordRefs(record, refs);
                }
                return true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError($"Failed to read workflow history segment {Path.GetFileName(path)}: {ex.Message}. " +
                                      "Workflow store cleanup is paused for this session; clear the history to resume it.");
                return false;
            }
        }

        private static IEnumerable<string> ReadLinesShared(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, SkillsCommon.Utf8NoBom))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    yield return line;
            }
        }

        private static List<int> ListSealedSegments()
        {
            var segments = new List<int>();
            if (!Directory.Exists(Root))
                return segments;

            DirectoryEnumerationsForTests++;
            foreach (string path in Directory.EnumerateFiles(Root, "log.*"))
            {
                string name = Path.GetFileName(path);
                if (!name.EndsWith(".jsonl", StringComparison.Ordinal) || name.Length <= "log..jsonl".Length)
                    continue;
                string number = name.Substring(4, name.Length - 4 - ".jsonl".Length);
                if (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0)
                    segments.Add(n);
            }
            segments.Sort();
            return segments;
        }

        private static bool TryWriteRefs(int n, HashSet<string> refs)
        {
            try
            {
                var text = new StringBuilder();
                foreach (string hash in refs)
                    text.Append(hash).Append('\n');
                LibraryStateFile.WriteAllText(RefsPath(n), text.ToString());
                return true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError($"Failed to write the reference list of workflow history segment {n}: {ex.Message}");
                return false;
            }
        }

        /// <summary>A sealed segment's references, rebuilt from the segment when its .refs is missing.</summary>
        private static HashSet<string> ReadOrRebuildRefs(int n)
        {
            var refs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string refsPath = RefsPath(n);
            if (File.Exists(refsPath))
            {
                try
                {
                    foreach (string line in ReadLinesShared(refsPath))
                        if (!string.IsNullOrWhiteSpace(line))
                            refs.Add(line.Trim());
                    return refs;
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogVerbose($"Workflow segment {n} reference list unreadable, rebuilding it: {ex.Message}");
                    refs.Clear();
                }
            }

            long ignored = 0;
            return TryScanRefs(SegmentPath(n), refs, ref ignored) && TryWriteRefs(n, refs) ? refs : null;
        }

        #endregion
    }
}

// Producer:Betsy
