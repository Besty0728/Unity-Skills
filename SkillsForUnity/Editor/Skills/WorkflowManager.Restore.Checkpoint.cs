using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// What a checkpoint restore did: the guard it took, the counts per kind, and the script-domain paths it reported.
    /// A refusal or a position that does not resolve sets <see cref="error"/> and leaves everything else at its default.
    /// </summary>
    internal sealed class RestoreOutcome
    {
        public string error;
        public SkillErrorCode errorCode;
        public List<string> recentCheckpoints;
        // The changes a restore refused on, when errorCode is WorkflowConflict.
        public List<RestoreConflict> conflicts;
        // How far the journal covers the changes since the restore's cursor: full, partial or unknown.
        public string coverage = "unknown";
        // The position or the step set the restore went back to, as the caller named it.
        public string to;
        // How many steps the restore was asked to cover, whether or not any of them had a snapshot to restore.
        public int matchedSteps;
        public string guard;
        public int restored;
        public int merged;
        public int deleted;
        public int recreated;
        public int failed;
        public int skipped;
        public readonly List<string> failedItems = new List<string>();
        public readonly List<string> skippedItems = new List<string>();
        public string[] scriptChanges = Array.Empty<string>();
        public bool compileTriggered;
        public long refreshStartedUtcTicks;
        public int compilationStartsBefore;
    }

    /// <summary>
    /// What a restore would do, the dryRun payload of the restore skills (design section 7.4). Built without applying anything.
    /// A refusal sets <see cref="error"/> and leaves the rest at its default.
    /// </summary>
    internal sealed class RestorePreview
    {
        public string to;
        [JsonProperty("label", NullValueHandling = NullValueHandling.Ignore)]
        public string label;
        public string agent;
        public int steps;
        public RestorePlanCounts plan = new RestorePlanCounts();
        public List<string> items = new List<string>();
        [JsonProperty("moreItems", NullValueHandling = NullValueHandling.Ignore)]
        public int? moreItems;
        public List<RestoreConflict> conflicts = new List<RestoreConflict>();
        public string coverage = "unknown";
        public List<RestoreUnresolvable> unresolvable = new List<RestoreUnresolvable>();
        [JsonProperty("danglingReferences", NullValueHandling = NullValueHandling.Ignore)]
        public List<string> danglingReferences;
        public bool mayTriggerReload;
        [JsonProperty("scope", NullValueHandling = NullValueHandling.Ignore)]
        public string scope;
        [JsonProperty("error", NullValueHandling = NullValueHandling.Ignore)]
        public string error;
        [JsonProperty("errorCode", NullValueHandling = NullValueHandling.Ignore)]
        public string errorCode;
        [JsonProperty("recentCheckpoints", NullValueHandling = NullValueHandling.Ignore)]
        public List<string> recentCheckpoints;

        public static RestorePreview Refused(string to, string agent, RestoreOutcome refusal) => new RestorePreview
        {
            to = to,
            agent = agent,
            error = refusal.error,
            errorCode = refusal.errorCode.ToWireString(),
            recentCheckpoints = refusal.recentCheckpoints
        };
    }

    internal sealed class RestorePlanCounts
    {
        public int modify;
        public int delete;
        public int recreate;
        public int move;
        public int settings;
        public int merge;
    }

    /// <summary>A planned change that cannot run: its scene is not open, or its object is gone and nothing brings it back.</summary>
    internal sealed class RestoreUnresolvable
    {
        public string target;
        public string reason;
    }

    public static partial class WorkflowManager
    {
        private const int MaxListedFailedItems = 20;
        private const int MaxListedRecentCheckpoints = 5;
        private const int MaxFailureTextLength = 200;
        private const int MaxPreviewItems = 20;

        /// <summary>
        /// Puts the scene and the project assets back to the state at a position: the state before the step at that seq.
        /// Per target, the earliest snapshot among the steps from there on holds that state (design section 3.2), so each
        /// target is restored once from it, in phase order. A failing item is reported and the rest still runs. The inverse
        /// snapshots go into a restore step, which is recorded with its guard checkpoint so the restore can be undone.
        /// </summary>
        /// <summary>The steps a restore to <paramref name="to"/> would revert, or an empty list when the position does not resolve.</summary>
        internal static List<WorkflowTask> FindStepsForRestore(string to, bool allAgents, string callerAgent)
        {
            var refusal = ResolveRestoreTo(to, allAgents, callerAgent, out var steps, out _, out _);
            return refusal == null && steps != null ? steps : new List<WorkflowTask>();
        }

        internal static RestoreOutcome RestoreTo(string to, bool allAgents, string callerAgent, string conflicts = null, string scope = null)
        {
            var refusal = ResolveRestoreTo(to, allAgents, callerAgent, out var steps, out long checkpointCursor, out _);
            return refusal ?? RestoreSteps(steps, to, callerAgent, conflicts, checkpointCursor, scope);
        }

        /// <summary>
        /// The steps a restore to a position covers, and the journal cursor of the checkpoint it goes back to. Returns the refusal
        /// instead when the restore cannot run (Play Mode, compiling, or a position that does not resolve).
        /// </summary>
        private static RestoreOutcome ResolveRestoreTo(string to, bool allAgents, string callerAgent, out List<WorkflowTask> steps,
            out long checkpointCursor, out long position)
        {
            steps = null;
            checkpointCursor = 0;
            position = 0;
            var refused = RestoreRefusal();
            if (refused != null)
                return refused;

            if (!TryResolveRestorePosition(to, callerAgent, out long resolved))
            {
                var notFound = RestoreRefused(SkillErrorCode.NotFound,
                    $"Checkpoint or step not found: {to}. Use a c<n> id, an s<n> step, 'last' or a checkpoint label from workflow:list.");
                notFound.recentCheckpoints = RecentCheckpointNames();
                return notFound;
            }

            position = resolved;
            steps = History.tasks
                .Where(task => task.seq >= resolved && (allAgents || task.agent == callerAgent))
                .OrderBy(task => task.seq)
                .ToList();
            checkpointCursor = History.checkpoints.FirstOrDefault(checkpoint => checkpoint.seq == resolved)?.cursor ?? 0;
            return null;
        }

        /// <summary>
        /// The preview of <see cref="RestoreTo"/>: the same position and refusals, then <see cref="PreviewSteps"/> over the steps it covers.
        /// </summary>
        internal static RestorePreview PreviewTo(string to, bool allAgents, string callerAgent, string scope = null)
        {
            var refusal = ResolveRestoreTo(to, allAgents, callerAgent, out var steps, out long checkpointCursor, out long position);
            if (refusal != null)
                return RestorePreview.Refused(to, NormalizeAgent(callerAgent), refusal);

            var preview = PreviewSteps(steps, to, callerAgent, checkpointCursor, scope);
            string label = History.checkpoints.FirstOrDefault(checkpoint => checkpoint.seq == position)?.label;
            preview.label = string.IsNullOrEmpty(label) ? null : label;
            return preview;
        }

        /// <summary>
        /// What <see cref="RestoreSteps"/> would do with <paramref name="steps"/>, applied to nothing: the same planning and conflict scan,
        /// and each work classified the way <see cref="RunRestoreWorks"/> decides it. Writes no log, opens no undo group and takes no guard.
        /// </summary>
        internal static RestorePreview PreviewSteps(List<WorkflowTask> steps, string to, string callerAgent, long checkpointCursor = 0,
            string scope = null)
        {
            using (EnterHydrationScope())
                return PreviewStepsInScope(steps, to, callerAgent, checkpointCursor, scope);
        }

        private static RestorePreview PreviewStepsInScope(List<WorkflowTask> steps, string to, string callerAgent, long checkpointCursor,
            string scope)
        {
            string agent = NormalizeAgent(callerAgent);
            var refusal = RestoreRefusal();
            if (refusal != null)
                return RestorePreview.Refused(to, agent, refusal);
            if (!TryParseScope(scope, out var restoreScope, out string scopeError))
                return RestorePreview.Refused(to, agent, RestoreRefused(SkillErrorCode.SemanticInvalid, scopeError));

            var preview = new RestorePreview { to = to, agent = agent, steps = steps.Count, scope = restoreScope?.Raw };
            if (steps.Count == 0)
                return preview;

            var planning = PlanRestore(steps, callerAgent, checkpointCursor, new HashSet<string>(StringComparer.Ordinal), restoreScope);
            if (planning.ScopeError != null)
                return RestorePreview.Refused(to, agent, RestoreRefused(SkillErrorCode.SemanticInvalid, planning.ScopeError));
            preview.coverage = planning.Scan.Coverage;
            preview.conflicts = planning.Scan.Conflicts;

            var runs = new List<RestoreWork>();
            _restoreScopeAliases = planning.GidAliases;
            try
            {
                var doomed = DoomedGameObjects(planning.Works);
                foreach (var work in planning.Works)
                {
                    _sessionIdFallbackAllowed = IsCapturedInCurrentSession(work.Item);
                    string reason = UnresolvableReason(work);
                    if (reason != null)
                        preview.unresolvable.Add(new RestoreUnresolvable { target = PreviewName(work), reason = reason });
                    else if (work.Mode != RestoreWorkMode.Already && !IsSkippedWork(work, doomed))
                        runs.Add(work);
                }
            }
            finally
            {
                _restoreScopeAliases = null;
                _sessionIdFallbackAllowed = true;
            }

            foreach (var work in runs)
            {
                if (TryGetOpenSceneFile(work, out _))
                {
                    if (preview.items.Count < MaxPreviewItems)
                        preview.items.Add($"{PreviewName(work)} ({work.Item.Snapshot.typeName}) not written: scene is open, save it to apply");
                    continue;
                }
                string action = CountPlannedWork(preview.plan, work);
                if (preview.items.Count < MaxPreviewItems)
                    preview.items.Add($"{PreviewName(work)} ({work.Item.Snapshot.typeName}) {action}");
                preview.mayTriggerReload |= ServerAvailabilityHelper.AffectsScriptDomain(work.PathOverride ?? work.Item.Snapshot.assetPath);
            }
            if (runs.Count > MaxPreviewItems)
                preview.moreItems = runs.Count - MaxPreviewItems;
            foreach (var step in steps.Where(step => step.snapshotsSkipped > 0))
                preview.unresolvable.Add(new RestoreUnresolvable { target = step.DisplayId, reason = SkippedSnapshotsReason(step) });
            preview.danglingReferences = FindDanglingReferences(runs, steps, planning.GidAliases);
            return preview;
        }

        private static string SkippedSnapshotsReason(WorkflowTask step) =>
            $"{step.snapshotsSkipped} objects past the 500-per-step capture limit were not recorded and cannot be restored";

        /// <summary>The name a preview lists a work by: its setting key, its asset path, or its object name.</summary>
        private static string PreviewName(RestoreWork work)
        {
            var snapshot = work.Item.Snapshot;
            if (snapshot.type == SnapshotType.Setting && !string.IsNullOrEmpty(snapshot.settingKey))
                return snapshot.settingKey;
            string assetPath = work.PathOverride ?? snapshot.assetPath;
            if (!string.IsNullOrEmpty(assetPath))
                return assetPath;
            return snapshot.objectName ?? string.Empty;
        }

        /// <summary>Counts a planned work under the kind of change it makes, and returns the action word the preview shows.</summary>
        private static string CountPlannedWork(RestorePlanCounts counts, RestoreWork work)
        {
            if (work.Mode == RestoreWorkMode.Merge)
            {
                counts.merge++;
                return work.KeptLeaves.Count > 0 ? $"merge ({work.KeptLeaves.Count} kept)" : "merge";
            }

            switch (work.Item.Snapshot.type)
            {
                case SnapshotType.Created:
                    counts.delete++;
                    return "delete";
                case SnapshotType.Deleted:
                    counts.recreate++;
                    return "recreate";
                case SnapshotType.Moved:
                    counts.move++;
                    return "move";
                case SnapshotType.Setting:
                    counts.settings++;
                    return "set";
                default:
                    counts.modify++;
                    return "modify";
            }
        }

        /// <summary>The reason a work cannot run at all, or null when it can run. Mirrors the checks <see cref="RunRestoreWorks"/> makes first.</summary>
        private static string UnresolvableReason(RestoreWork work)
        {
            var snapshot = work.Item.Snapshot;
            // A payload that cannot be read back (a dropped unsaved one, or a damaged blob) fails the run the same way.
            if (snapshot.payloadError != null)
                return snapshot.payloadError;
            if (IsSceneWork(snapshot) && TryGetClosedScene(snapshot.globalObjectId, out string scenePath))
                return $"scene {scenePath} is not open";

            // A Modified object whose chain deletes it later gets its Deleted item first, which brings it back, so it can run.
            bool objectGone = snapshot.type == SnapshotType.Modified && IsSceneWork(snapshot) &&
                              TryResolveObject(snapshot.globalObjectId, snapshot.entityId, snapshot.objectInstanceId) == null;
            bool chainBringsItBack = work.Chain != null && work.Chain.Any(item => item.Snapshot.type == SnapshotType.Deleted);
            return objectGone && !chainBringsItBack ? "object no longer exists" : null;
        }

        /// <summary>
        /// Restores the targets of <paramref name="steps"/> (in seq order) to their state before the earliest of them. Each target
        /// gets the earliest state among the steps only, so later steps on other targets stay. The caller's undo of one step and of a
        /// position both come through here.
        /// <paramref name="conflicts"/> is null (a conflict refuses the restore), "keep" (conflicting targets are skipped), or the
        /// ids of the conflicts to overwrite. <paramref name="checkpointCursor"/> is the journal cursor of the checkpoint restored to, or 0.
        /// </summary>
        internal static RestoreOutcome RestoreSteps(List<WorkflowTask> steps, string to, string callerAgent, string conflicts = null,
            long checkpointCursor = 0, string scope = null)
        {
            using (EnterHydrationScope())
                return RestoreStepsInScope(steps, to, callerAgent, conflicts, checkpointCursor, scope);
        }

        private static RestoreOutcome RestoreStepsInScope(List<WorkflowTask> steps, string to, string callerAgent, string conflicts,
            long checkpointCursor, string scope)
        {
            var refused = RestoreRefusal();
            if (refused != null)
                return refused;
            if (!TryParseConflictsArgument(conflicts, out var overwrite, out string conflictsError))
                return RestoreRefused(SkillErrorCode.SemanticInvalid, conflictsError);
            if (!TryParseScope(scope, out var restoreScope, out string scopeError))
                return RestoreRefused(SkillErrorCode.SemanticInvalid, scopeError);

            var history = History;
            var outcome = new RestoreOutcome { to = to, matchedSteps = steps.Count };
            if (steps.Count == 0)
                return outcome;
            foreach (var step in steps.Where(step => step.snapshotsSkipped > 0))
                AddSkippedItem(outcome, $"{step.DisplayId}: {SkippedSnapshotsReason(step)}");

            // A conflict refuses the restore unless conflicts names its ids, so the planning takes the ids the caller passed (none on a refusal).
            var planning = PlanRestore(steps, callerAgent, checkpointCursor, overwrite ?? new HashSet<string>(StringComparer.Ordinal), restoreScope);
            if (planning.ScopeError != null)
                return RestoreRefused(SkillErrorCode.SemanticInvalid, planning.ScopeError);
            var gidAliases = planning.GidAliases;
            var works = planning.Works;

            var scan = planning.Scan;
            outcome.coverage = scan.Coverage;
            if (scan.Conflicts.Count > 0)
            {
                if (overwrite == null)
                {
                    outcome.error = $"{scan.Conflicts.Count} changes since the checkpoint would be overwritten. Ask the user, then pass conflicts:\"keep\" or the ids to overwrite.";
                    outcome.errorCode = SkillErrorCode.WorkflowConflict;
                    outcome.conflicts = scan.Conflicts;
                    return outcome;
                }
                works = KeepUnconflictedWorks(works, scan.Conflicts, overwrite, outcome);
            }

            outcome.guard = AddCheckpoint(callerAgent, WorkflowCheckpoint.KindGuard, "before restore to " + to);
            // The guard took the position the restore step gets, so both share one seq.
            var restoreTask = new WorkflowTask
            {
                id = Guid.NewGuid().ToString(),
                tag = "workflow_restore",
                description = "Restore to " + to + (restoreScope == null ? "" : " (scope " + restoreScope.Raw + ")"),
                timestamp = DateTimeOffset.Now.ToUnixTimeSeconds(),
                agent = callerAgent,
                target = to,
                idSession = CurrentIdSession(),
                snapshots = new List<ObjectSnapshot>()
            };
            restoreTask.seq = history.AllocateSeq();
            restoreTask.group = "g" + restoreTask.seq;

            var aliasPairs = new List<string[]>();
            outcome.compilationStartsBefore = CompilationResultService.CompilationStartCount;
            outcome.refreshStartedUtcTicks = DateTime.UtcNow.Ticks;
            restoreTask.cursorStart = EditorChangeTrackerService.CurrentCursor;
            var restoredObjects = new RestoredObjectMap();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Workflow: restore to " + to);
            int undoGroup = Undo.GetCurrentGroup();
            // The restore's own delayed change events are attributed to its caller, so a later restore does not report them as edits.
            EditorChangeTrackerService.BeginRestExecution();
            _restoreScopeObjects = restoredObjects;
            _restoreScopeAliases = gidAliases;
            try
            {
                // One capture for all asset work, so the whole restore triggers at most one compile.
                using (var capture = ScriptDomainImportCapture.Begin())
                {
                    RunRestoreWorks(works, restoreTask, outcome);
                    outcome.scriptChanges = capture.Paths;
                }
                aliasPairs.AddRange(RecreatedObjectAliases(restoredObjects));
            }
            finally
            {
                _restoreScopeObjects = null;
                _restoreScopeAliases = null;
                _sessionIdFallbackAllowed = true;
                Undo.CollapseUndoOperations(undoGroup);
                EditorChangeTrackerService.EndRestExecution();
            }
            restoreTask.cursorEnd = EditorChangeTrackerService.CurrentCursor;
            // The restore step is a step like any other: its inverses get the state they left behind, for a later undo of it.
            StampAfterStates(restoreTask);
            PruneUnchangedSnapshots(restoreTask);
            StampAssetFingerprints(restoreTask);

            outcome.compileTriggered = outcome.scriptChanges.Length > 0 ||
                                       CompilationResultService.CompilationStartCount != outcome.compilationStartsBefore ||
                                       ServerAvailabilityHelper.IsCompilationInProgress();

            var batch = new LogBatch();
            if (restoreTask.snapshots.Count > 0)
                AddTaskRecord(batch, WorkflowStore.TasksStack, restoreTask, isNew: true);
            // Written with the task in one append, before anything else can reload the scripts.
            var record = new WorkflowRestoreRecord
            {
                seq = restoreTask.seq,
                to = to,
                guard = outcome.guard,
                agent = callerAgent,
                steps = steps.Select(step => step.seq).ToList(),
                aliases = aliasPairs,
                scope = restoreScope?.Raw
            };
            batch.Lines.Add(WorkflowStore.BuildRestoreLine(record));
            Commit(batch);
            history.restores.Add(record);
            if (restoreTask.snapshots.Count > 0)
                history.tasks.Add(restoreTask);
            return outcome;
        }

        /// <summary>
        /// Every object the restore recreated, from its old id to the id it has now, so a later step that names the old id
        /// still chains to it. Ids that do not persist (an unsaved scene) are not recorded.
        /// </summary>
        private static List<string[]> RecreatedObjectAliases(RestoredObjectMap scope)
        {
            var pairs = new List<string[]>();
            foreach (var entry in scope.GlobalIdEntries)
            {
                if (entry.Value == null)
                    continue;
                string newGid = GlobalObjectId.GetGlobalObjectIdSlow(entry.Value).ToString();
                if (string.IsNullOrEmpty(newGid) || newGid == entry.Key || IsUnsavedSceneGlobalObjectId(newGid))
                    continue;
                pairs.Add(new[] { entry.Key, newGid });
            }

            // An object of a never-saved scene has no persistent id, so it is aliased by entity id, which holds for this session only.
            string session = CurrentIdSession();
            foreach (var entry in scope.EntityIdEntries)
            {
                if (entry.Value == null || !IsUnsavedSceneGlobalObjectId(GlobalObjectId.GetGlobalObjectIdSlow(entry.Value).ToString()))
                    continue;
                string newEntityId = UnityObjectIdUtility.GetEntityId(entry.Value);
                if (!string.IsNullOrEmpty(newEntityId) && newEntityId != entry.Key)
                    pairs.Add(new[] { EntityAliasKey(session, entry.Key), EntityAliasKey(session, newEntityId) });
            }
            return pairs;
        }

        private static string EntityAliasKey(string idSession, string entityId) => "entity:" + idSession + ":" + entityId;

        /// <summary>The entity id a restore's alias table maps an entity id of this session to, or the id itself.</summary>
        private static string ResolveEntityAlias(Dictionary<string, string> aliases, string entityId)
        {
            string key = EntityAliasKey(CurrentIdSession(), entityId);
            string resolved = ResolveGidAlias(aliases, key);
            return resolved == key ? entityId : resolved.Substring(resolved.LastIndexOf(':') + 1);
        }

        private static RestoreOutcome RestoreRefused(SkillErrorCode code, string message) =>
            new RestoreOutcome { error = message, errorCode = code };

        /// <summary>The refusal a restore gets while Play Mode runs or Unity compiles, or null when it may run.</summary>
        private static RestoreOutcome RestoreRefusal()
        {
            if (EditorApplication.isPlaying)
                return RestoreRefused(SkillErrorCode.SemanticInvalid, "Cannot restore while Play Mode is running. Exit Play Mode first.");
            if (ServerAvailabilityHelper.IsCompilationInProgress())
                return RestoreRefused(SkillErrorCode.Compiling, "Unity is compiling or updating assets. Retry the restore after it finishes.");
            return null;
        }

        /// <summary>
        /// A position is "s&lt;n&gt;" (the state before step n), "last" (the newest checkpoint the caller took), or a checkpoint
        /// id or label (see <see cref="FindCheckpoint"/>).
        /// </summary>
        private static bool TryResolveRestorePosition(string to, string callerAgent, out long position)
        {
            position = 0;
            if (string.Equals(to, "last", StringComparison.OrdinalIgnoreCase))
            {
                var newest = History.checkpoints
                    .Where(checkpoint => checkpoint.agent == callerAgent)
                    .OrderByDescending(checkpoint => checkpoint.seq)
                    .FirstOrDefault();
                if (newest == null)
                    return false;
                position = newest.seq;
                return true;
            }

            if (to.Length > 1 && (to[0] == 's' || to[0] == 'S') && long.TryParse(to.Substring(1), out long step) && step > 0)
            {
                position = step;
                return true;
            }

            var checkpoint = FindCheckpoint(to);
            if (checkpoint == null)
                return false;
            position = checkpoint.seq;
            return true;
        }

        private static List<string> RecentCheckpointNames() =>
            History.checkpoints
                .OrderByDescending(checkpoint => checkpoint.seq)
                .Take(MaxListedRecentCheckpoints)
                .Select(checkpoint => string.IsNullOrEmpty(checkpoint.label)
                    ? checkpoint.id
                    : checkpoint.id + " \"" + checkpoint.label + "\"")
                .ToList();
    }
}

// Producer:Betsy
