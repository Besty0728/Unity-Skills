using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class WorkflowManager
    {
        // The objects a checkpoint restore has recreated so far, keyed by their old ids. Set only while a restore runs, so a
        // later Modified item resolves an object that an earlier Deleted item in the same restore brought back.
        private static RestoredObjectMap _restoreScopeObjects;
        // The alias map a restore resolves ids through, so ids captured before an earlier recreate still find the object.
        private static Dictionary<string, string> _restoreScopeAliases;

        private static void NotifyComponentTopologyChanged(GameObject owner, Type componentType)
        {
            if (owner == null || componentType == null) return;
            try { ComponentTopologyChanged?.Invoke(owner, componentType); }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Component topology callback failed for {componentType.Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Undoes the steps <paramref name="taskId"/> names (see <see cref="FindStepsForUndo"/>): their targets go back to the state
        /// before the earliest of them, and steps on other targets stay. The restore is recorded, so <see cref="RedoTask"/> can take it back.
        /// </summary>
        public static TaskUndoResult UndoTask(string taskId, string conflicts = null)
        {
            var steps = FindStepsForUndo(taskId);
            if (steps.Count == 0)
                return new TaskUndoResult { error = "Task not found" };
            return ToTaskUndoResult(RestoreSteps(steps, taskId, ResolveCallerAgent(), conflicts));
        }

        /// <summary>Undoes a restore's own step (see <see cref="RedoRestore"/>).</summary>
        public static TaskUndoResult RedoTask(string taskId, string conflicts = null) => ToTaskUndoResult(RedoRestore(taskId, conflicts));

        /// <summary>A task is addressed by its UUID or by the short s&lt;seq&gt; id the compact list shows.</summary>
        internal static bool MatchesTaskId(WorkflowTask task, string taskId)
        {
            if (task == null || string.IsNullOrEmpty(taskId))
                return false;
            if (task.id == taskId)
                return true;
            return taskId.Length > 1 && (taskId[0] == 's' || taskId[0] == 'S') && task.seq > 0 &&
                   long.TryParse(taskId.Substring(1), out long seq) && seq == task.seq;
        }

        /// <summary>
        /// The steps an undo of <paramref name="taskId"/> covers, in seq order: a step by its s&lt;seq&gt; id or UUID, every step of a
        /// group by its group id (g&lt;n&gt; or b&lt;n&gt;), or, for c&lt;n&gt;, every step of the group of the step at seq n. Empty when nothing matches.
        /// </summary>
        internal static List<WorkflowTask> FindStepsForUndo(string taskId)
        {
            if (string.IsNullOrEmpty(taskId))
                return new List<WorkflowTask>();

            var tasks = History.tasks;
            var steps = tasks.Where(task => MatchesTaskId(task, taskId)).ToList();
            if (steps.Count == 0)
                steps = tasks.Where(task => task.group == taskId).ToList();
            if (steps.Count == 0 && TryParseCheckpointSeq(taskId, out long position))
            {
                var step = tasks.FirstOrDefault(task => task.seq == position);
                if (step != null)
                {
                    steps = string.IsNullOrEmpty(step.group)
                        ? new List<WorkflowTask> { step }
                        : tasks.Where(task => task.group == step.group).ToList();
                }
            }
            return steps.OrderBy(task => task.seq).ToList();
        }

        private static bool TryParseCheckpointSeq(string id, out long seq)
        {
            seq = 0;
            return id.Length > 1 && (id[0] == 'c' || id[0] == 'C') && long.TryParse(id.Substring(1), out seq);
        }

        /// <summary>The steps of one session, every agent's, in seq order.</summary>
        internal static List<WorkflowTask> FindStepsForSession(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId))
                return new List<WorkflowTask>();
            return History.tasks.Where(task => task.sessionId == sessionId).OrderBy(task => task.seq).ToList();
        }

        /// <summary>Undoes every step of a session, the same way <see cref="UndoTask"/> undoes a step.</summary>
        public static TaskUndoResult UndoSession(string sessionId, string conflicts = null) =>
            ToTaskUndoResult(RestoreSession(sessionId, conflicts));

        internal static RestoreOutcome RestoreSession(string sessionId, string conflicts = null)
        {
            if (string.IsNullOrEmpty(sessionId))
                return RestoreRefused(SkillErrorCode.SemanticInvalid, "sessionId is required");
            var steps = FindStepsForSession(sessionId);
            if (steps.Count == 0)
                return RestoreRefused(SkillErrorCode.NotFound, $"No tasks found for session: {sessionId}");
            return RestoreSteps(steps, "session " + sessionId, ResolveCallerAgent(), conflicts);
        }

        /// <summary>The step <see cref="RedoRestore"/> undoes: the restore step of the restore a taskId names, or none.</summary>
        internal static List<WorkflowTask> FindStepsForRedo(string taskId)
        {
            var restore = FindRestoreForRedo(taskId, ResolveCallerAgent());
            var step = restore == null ? null : History.tasks.FirstOrDefault(task => task.seq == restore.seq);
            return step == null ? new List<WorkflowTask>() : new List<WorkflowTask> { step };
        }

        /// <summary>
        /// Redoes a restore by undoing its own step, the way <see cref="UndoTask"/> undoes any step: only the targets the restore
        /// changed go back, and later steps stay. See <see cref="FindRestoreForRedo"/> for which restore a taskId names.
        /// </summary>
        internal static RestoreOutcome RedoRestore(string taskId, string conflicts = null)
        {
            var steps = FindStepsForRedo(taskId);
            if (steps.Count == 0)
                return RestoreRefused(SkillErrorCode.NotFound, "No undone tasks to redo");
            return RestoreSteps(steps, steps[0].DisplayId, ResolveCallerAgent(), conflicts);
        }

        /// <summary>The preview of <see cref="RedoRestore"/>: the same steps and planning, applied to nothing.</summary>
        internal static RestorePreview PreviewRedo(string taskId, string caller)
        {
            var steps = FindStepsForRedo(taskId);
            if (steps.Count == 0)
                return RestorePreview.Refused(taskId, NormalizeAgent(caller), RestoreRefused(SkillErrorCode.NotFound, "No undone tasks to redo"));
            return PreviewSteps(steps, steps[0].DisplayId, caller);
        }

        /// <summary>
        /// The restore a redo takes back: with no id, the newest undoable restore of the caller; an s&lt;n&gt; or c&lt;n&gt; id names the
        /// restore with that seq or guard; any other id is a step, and the newest undoable restore that reverted it is taken.
        /// </summary>
        private static WorkflowRestoreRecord FindRestoreForRedo(string taskId, string caller)
        {
            var undoable = GetUndoableRestores();
            if (string.IsNullOrEmpty(taskId))
                return undoable.FirstOrDefault(restore => restore.agent == caller);

            var named = undoable.FirstOrDefault(restore =>
                string.Equals(taskId, "s" + restore.seq, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(taskId, restore.guard, StringComparison.OrdinalIgnoreCase));
            if (named != null)
                return named;

            var step = History.tasks.FirstOrDefault(task => MatchesTaskId(task, taskId));
            return step == null ? null : undoable.FirstOrDefault(restore => restore.steps.Contains(step.seq));
        }

        /// <summary>
        /// The restores that can still be undone, newest first: every restore with a recorded step that no later restore reverted.
        /// A restore without a step changed nothing, so there is nothing to undo.
        /// </summary>
        internal static List<WorkflowRestoreRecord> GetUndoableRestores()
        {
            var history = History;
            var restores = history.restores;
            var stepSeqs = new HashSet<long>(history.tasks.Select(task => task.seq));
            var undoable = new List<WorkflowRestoreRecord>();
            for (int i = restores.Count - 1; i >= 0; i--)
            {
                if (stepSeqs.Contains(restores[i].seq) && !RestoreRevertedLater(restores, i))
                    undoable.Add(restores[i]);
            }
            return undoable;
        }

        /// <summary>
        /// The seqs of steps a restore undid: every step of a whole restore that no later restore undid itself. A scoped restore only
        /// partly reverts its steps, so it undoes none of them. A restore whose own step a later restore lists is itself reverted, so its
        /// steps are live again.
        /// </summary>
        internal static HashSet<long> UndoneSteps(IList<WorkflowRestoreRecord> restores)
        {
            var undone = new HashSet<long>();
            for (int i = 0; i < restores.Count; i++)
            {
                if (RestoreRevertedLater(restores, i) || !string.IsNullOrEmpty(restores[i].scope))
                    continue;
                foreach (long step in restores[i].steps)
                    undone.Add(step);
            }
            return undone;
        }

        /// <summary>Whether a later whole restore lists this restore's step, which reverts it. A later scoped restore reverts only part of it.</summary>
        internal static bool RestoreRevertedLater(IList<WorkflowRestoreRecord> restores, int index)
        {
            for (int j = index + 1; j < restores.Count; j++)
            {
                if (restores[j].steps.Contains(restores[index].seq) && string.IsNullOrEmpty(restores[j].scope))
                    return true;
            }
            return false;
        }

        private static TaskUndoResult ToTaskUndoResult(RestoreOutcome outcome)
        {
            var result = new TaskUndoResult
            {
                total = outcome.restored + outcome.merged + outcome.deleted + outcome.recreated + outcome.failed + outcome.skipped,
                succeeded = outcome.restored + outcome.merged + outcome.deleted + outcome.recreated,
                failed = outcome.failed,
                error = outcome.error
            };
            result.success = result.error == null && result.failed == 0 && outcome.matchedSteps > 0;
            foreach (string item in outcome.failedItems)
                result.details.Add(new SnapshotUndoResult { success = false, objectName = item, error = item });
            foreach (var conflict in outcome.conflicts ?? new List<RestoreConflict>())
                result.details.Add(new SnapshotUndoResult
                {
                    success = false,
                    objectName = conflict.target,
                    error = $"{conflict.id}: {conflict.by} {conflict.what}"
                });
            return result;
        }

        /// <summary>An alias for UndoTask (backward compatibility).</summary>
        public static TaskUndoResult RevertTask(string taskId)
        {
            return UndoTask(taskId);
        }

        // ===== Undo/Redo Snapshot Dispatch =====

        /// <summary>
        /// Undoes a single snapshot, recording its inverse operation into redoTask.
        /// </summary>
        private static SnapshotUndoResult UndoSnapshot(ObjectSnapshot snapshot, WorkflowTask redoTask, string currentSettingValue,
            (string fileHash, string metaHash)? createdAssetBackup)
        {
            var result = new SnapshotUndoResult
            {
                globalObjectId = snapshot.globalObjectId,
                objectName = snapshot.objectName
            };

            int inverseCountBefore = redoTask.snapshots.Count;
            WorkflowFileStore.ClearLastIntegrityError();
            if (!TryHydrate(snapshot, out string hydrateError))
            {
                result.error = hydrateError;
                return result;
            }
            try
            {
                switch (snapshot.type)
                {
                    case SnapshotType.Modified:
                        result.success = UndoModifiedSnapshot(snapshot, redoTask);
                        break;
                    case SnapshotType.Created:
                        result.success = UndoCreatedSnapshot(snapshot, redoTask, createdAssetBackup);
                        break;
                    case SnapshotType.Deleted:
                        result.success = UndoDeletedSnapshot(snapshot, redoTask);
                        break;
                    case SnapshotType.Moved:
                        result.success = UndoMovedSnapshot(snapshot, redoTask);
                        break;
                    case SnapshotType.Setting:
                        result.success = UndoSettingSnapshot(snapshot, redoTask, currentSettingValue, out string undoSettingError);
                        if (!result.success && !string.IsNullOrEmpty(undoSettingError))
                            result.error = undoSettingError;
                        break;
                    default:
                        result.error = $"Unsupported snapshot type: {snapshot.type}";
                        break;
                }
            }
            catch (Exception ex)
            {
                result.error = ex.Message;
            }

            if (!result.success && string.IsNullOrEmpty(result.error))
                result.error = WorkflowFileStore.LastIntegrityError ?? "Unknown failure";

            if (!result.success && redoTask.snapshots.Count > inverseCountBefore)
            {
                redoTask.snapshots.RemoveRange(inverseCountBefore, redoTask.snapshots.Count - inverseCountBefore);
                redoTask.InvalidateSnapshotIndex();
            }

            return result;
        }

        /// <summary>
        /// Redoes a single snapshot, recording its inverse operation into newTask.
        /// </summary>
        private static SnapshotUndoResult RedoSnapshot(ObjectSnapshot snapshot, WorkflowTask newTask)
        {
            var result = new SnapshotUndoResult
            {
                globalObjectId = snapshot.globalObjectId,
                objectName = snapshot.objectName
            };

            WorkflowFileStore.ClearLastIntegrityError();
            if (!TryHydrate(snapshot, out string hydrateError))
            {
                result.error = hydrateError;
                return result;
            }
            try
            {
                switch (snapshot.type)
                {
                    case SnapshotType.Modified:
                        result.success = RedoModifiedSnapshot(snapshot, newTask);
                        break;
                    case SnapshotType.Created:
                        result.success = RedoCreatedSnapshot(snapshot, newTask);
                        break;
                    case SnapshotType.Deleted:
                        result.success = RedoDeletedSnapshot(snapshot, newTask);
                        break;
                    case SnapshotType.Moved:
                        result.success = RedoMovedSnapshot(snapshot, newTask);
                        break;
                    case SnapshotType.Setting:
                        result.success = RedoSettingSnapshot(snapshot, newTask, out string redoSettingError);
                        if (!result.success && !string.IsNullOrEmpty(redoSettingError))
                            result.error = redoSettingError;
                        break;
                    default:
                        result.error = $"Unsupported snapshot type: {snapshot.type}";
                        break;
                }
            }
            catch (Exception ex)
            {
                result.error = ex.Message;
            }

            if (!result.success && string.IsNullOrEmpty(result.error))
                result.error = WorkflowFileStore.LastIntegrityError ?? "Unknown failure";

            return result;
        }

        private static bool UndoModifiedSnapshot(ObjectSnapshot snapshot, WorkflowTask redoTask)
        {
            return RestoreModifiedSnapshot(snapshot, redoTask, removeFromStore: false, undoLabel: "Undo Workflow Modification");
        }

        private static bool RedoModifiedSnapshot(ObjectSnapshot snapshot, WorkflowTask newTask)
        {
            return RestoreModifiedSnapshot(snapshot, newTask, removeFromStore: false, undoLabel: "Redo Workflow Modification");
        }

        private static bool UndoCreatedSnapshot(ObjectSnapshot snapshot, WorkflowTask redoTask,
            (string fileHash, string metaHash)? assetBackup = null)
        {
            // Undo "create component"
            if (!string.IsNullOrEmpty(snapshot.componentTypeName) &&
                !string.IsNullOrEmpty(snapshot.parentGameObjectId))
            {
                if (TryResolveObject(snapshot.parentGameObjectId, snapshot.parentGameObjectEntityId, snapshot.parentGameObjectInstanceId) is GameObject go)
                {
                    var compType = Type.GetType(snapshot.componentTypeName) ??
                                   ComponentSkills.FindComponentType(snapshot.componentTypeName);
                    if (compType != null)
                    {
                        var comp = TryResolveObject(snapshot.globalObjectId, snapshot.entityId, snapshot.objectInstanceId) as Component;
                        if (comp != null && (comp.gameObject != go || !compType.IsInstanceOfType(comp)))
                            comp = null;

                        // A legacy snapshot with no object identity can only fall back to a type-based lookup.
                        // For a snapshot that does have an identity, failing is safer than deleting a different component of the same type.
                        if (comp == null && string.IsNullOrEmpty(snapshot.globalObjectId) && snapshot.objectInstanceId == 0 &&
                            string.IsNullOrEmpty(snapshot.entityId))
                            comp = go.GetComponent(compType);
                        if (comp != null)
                        {
                            var objectReferences = CaptureObjectReferences(comp, out bool objectReferencesCaptured);
                            redoTask.snapshots.Add(new ObjectSnapshot
                            {
                                globalObjectId = snapshot.globalObjectId,
                                objectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(comp),
                                entityId = UnityObjectIdUtility.GetEntityId(comp),
                                originalJson = EditorJsonUtility.ToJson(comp),
                                objectReferencesCaptured = objectReferencesCaptured,
                                objectReferences = objectReferences,
                                objectName = snapshot.objectName,
                                typeName = snapshot.typeName,
                                type = SnapshotType.Deleted,
                                componentTypeName = snapshot.componentTypeName,
                                parentGameObjectId = snapshot.parentGameObjectId,
                                parentGameObjectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(go),
                                parentGameObjectEntityId = UnityObjectIdUtility.GetEntityId(go)
                            });
                            Undo.DestroyObjectImmediate(comp);
                            NotifyComponentTopologyChanged(go, compType);
                            return true;
                        }
                    }
                }
                return false;
            }

            // Undo "create GameObject"
            if (snapshot.typeName == "GameObject")
            {
                var obj = TryResolveObject(snapshot.globalObjectId, snapshot.entityId, snapshot.objectInstanceId);
                if (!(obj is GameObject go))
                    return false;

                redoTask.snapshots.Add(CaptureGameObjectState(go, new ObjectSnapshot
                {
                    globalObjectId = snapshot.globalObjectId,
                    objectName = go.name,
                    typeName = "GameObject",
                    type = SnapshotType.Deleted,
                    primitiveType = snapshot.primitiveType,
                    gameObjectHierarchy = CaptureGameObjectHierarchy(go)
                }));
                Undo.DestroyObjectImmediate(go);
                return true;
            }

            // Undo "create asset or folder"
            if (!string.IsNullOrEmpty(snapshot.assetPath))
            {
                if (!WorkflowFileStore.TryGetSafeAssetFullPath(snapshot.assetPath, out string fullPath))
                    return false;

                bool isFolder = Directory.Exists(fullPath);
                if (isFolder)
                {
                    if (Directory.GetFileSystemEntries(fullPath).Length > 0 && !snapshot.deleteRecursively)
                    {
                        SkillsLogger.LogWarning($"[WorkflowManager] Cannot undo created folder, not empty: {snapshot.assetPath}");
                        return false;
                    }

                    return DeleteExistingAssetToInverse(snapshot, redoTask);
                }

                if (File.Exists(fullPath))
                {
                    return DeleteExistingAssetToInverse(snapshot, redoTask, assetBackup);
                }

                return false;
            }

            // Undo "create generic object"
            var genericObj = TryResolveObject(snapshot.globalObjectId, snapshot.entityId, snapshot.objectInstanceId);
            if (genericObj == null) return false;

            if (genericObj is GameObject go2) Undo.DestroyObjectImmediate(go2);
            else if (genericObj is Component comp2) Undo.DestroyObjectImmediate(comp2);
            else Undo.DestroyObjectImmediate(genericObj);

            return true;
        }

        private static bool RedoCreatedSnapshot(ObjectSnapshot snapshot, WorkflowTask newTask)
        {
            if (!string.IsNullOrEmpty(snapshot.componentTypeName) &&
                !string.IsNullOrEmpty(snapshot.parentGameObjectId))
            {
                if (TryResolveObject(snapshot.parentGameObjectId, snapshot.parentGameObjectEntityId, snapshot.parentGameObjectInstanceId) is GameObject go)
                {
                    var compType = Type.GetType(snapshot.componentTypeName) ??
                                   ComponentSkills.FindComponentType(snapshot.componentTypeName);
                    if (compType != null)
                    {
                        var comp = Undo.AddComponent(go, compType);
                        if (comp != null && !string.IsNullOrEmpty(snapshot.originalJson))
                        {
                            EditorJsonUtility.FromJsonOverwrite(snapshot.originalJson, comp);
                            RestoreObjectReferences(comp, snapshot.objectReferencesCaptured,
                                snapshot.objectReferences, null);
                        }

                        newTask.snapshots.Add(new ObjectSnapshot
                        {
                            globalObjectId = GetGlobalObjectIdString(comp),
                            objectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(comp),
                            entityId = UnityObjectIdUtility.GetEntityId(comp),
                            originalJson = "",
                            objectName = snapshot.objectName,
                            typeName = snapshot.typeName,
                            type = SnapshotType.Created,
                            componentTypeName = snapshot.componentTypeName,
                            parentGameObjectId = snapshot.parentGameObjectId,
                            parentGameObjectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(go),
                            parentGameObjectEntityId = UnityObjectIdUtility.GetEntityId(go)
                        });
                        NotifyComponentTopologyChanged(go, compType);
                        return true;
                    }
                }
                return false;
            }

            if (snapshot.typeName == "GameObject")
            {
                var newGo = snapshot.gameObjectHierarchy?.Count > 0
                    ? RestoreGameObjectHierarchy(snapshot.gameObjectHierarchy)
                    : RecreateGameObject(snapshot);
                if (newGo == null) return false;
                newTask.snapshots.Add(CaptureGameObjectState(newGo, new ObjectSnapshot
                {
                    globalObjectId = GetGlobalObjectIdString(newGo),
                    originalJson = EditorJsonUtility.ToJson(newGo),
                    objectName = newGo.name,
                    typeName = "GameObject",
                    type = SnapshotType.Created,
                    primitiveType = snapshot.primitiveType,
                    gameObjectHierarchy = CaptureGameObjectHierarchy(newGo)
                }));
                return true;
            }

            // Asset/folder branch: a Created snapshot for an asset or folder can only have entered the redo
            // stack via UndoDeletedSnapshot (a deletion was undone, restoring the asset). Reversing that
            // undo means deleting that asset/folder again — with a fresh content-addressed backup — and
            // pushing a correct Deleted inverse operation, which is exactly what UndoCreatedSnapshot's
            // asset/folder branch does. Delegating to it sidesteps an earlier bug: a restored file (with no
            // fileHash) was misjudged as a folder and deleted without a backup, corrupting the next undo.
            // The component and GameObject branches above are deliberately not self-inverse (destroy vs.
            // recreate), and are already handled before reaching this point.
            if (!string.IsNullOrEmpty(snapshot.assetPath))
            {
                return UndoCreatedSnapshot(snapshot, newTask);
            }

            return false;
        }

        private static bool DeleteExistingAssetToInverse(ObjectSnapshot snapshot, WorkflowTask inverseTask,
            (string fileHash, string metaHash)? assetBackup = null)
        {
            if (!WorkflowFileStore.TryGetSafeAssetFullPath(snapshot.assetPath, out string fullPath))
                return false;

            bool isDirectory = Directory.Exists(fullPath);
            List<WorkflowStoredPath> directoryEntries = null;
            string fileHash = null;
            string metaHash = null;
            if (isDirectory)
            {
                directoryEntries = CaptureDirectoryEntries(fullPath);
                if (directoryEntries == null) return false;
            }
            else
            {
                if (assetBackup.HasValue)
                    (fileHash, metaHash) = assetBackup.Value;
                else
                    fileHash = WorkflowFileStore.StoreFile(snapshot.assetPath, move: false, out metaHash);
                if (string.IsNullOrEmpty(fileHash)) return false;
            }

            if (!AssetDatabase.DeleteAsset(snapshot.assetPath))
                return false;

            inverseTask.snapshots.Add(new ObjectSnapshot
            {
                globalObjectId = snapshot.globalObjectId,
                objectName = snapshot.objectName,
                typeName = snapshot.typeName,
                type = SnapshotType.Deleted,
                assetPath = snapshot.assetPath,
                fileHash = fileHash,
                metaFileHash = metaHash,
                isDirectory = isDirectory,
                directoryEntries = directoryEntries ?? new List<WorkflowStoredPath>()
            });
            return true;
        }

        private static bool UndoDeletedSnapshot(ObjectSnapshot snapshot, WorkflowTask redoTask)
        {
            if (snapshot.typeName == "GameObject" && snapshot.gameObjectHierarchy?.Count > 0)
            {
                var restored = RestoreGameObjectHierarchy(snapshot.gameObjectHierarchy);
                if (restored == null) return false;
                SnapshotCreatedInverse(restored, redoTask);
                return true;
            }

            if (!string.IsNullOrEmpty(snapshot.componentTypeName) &&
                !string.IsNullOrEmpty(snapshot.parentGameObjectId))
            {
                var parent = TryResolveObject(snapshot.parentGameObjectId, snapshot.parentGameObjectEntityId,
                    snapshot.parentGameObjectInstanceId) as GameObject;
                var componentType = Type.GetType(snapshot.componentTypeName) ?? ComponentSkills.FindComponentType(snapshot.componentTypeName);
                if (parent == null || componentType == null) return false;

                // Restoring a ParticleSystem already brought its ParticleSystemRenderer back; restore onto that one.
                var restored = ReuseAutoAddedCompanion(parent, componentType);
                if (restored != null)
                    Undo.RecordObject(restored, "Restore Workflow Component");
                else
                    restored = Undo.AddComponent(parent, componentType);
                if (restored == null) return false;
                _restoreScopeObjects?.Add(snapshot.globalObjectId, snapshot.entityId, snapshot.objectInstanceId, restored);
                if (!string.IsNullOrEmpty(snapshot.originalJson))
                {
                    EditorJsonUtility.FromJsonOverwrite(snapshot.originalJson, restored);
                    RestoreObjectReferences(restored, snapshot.objectReferencesCaptured,
                        snapshot.objectReferences, null);
                }
                redoTask.snapshots.Add(new ObjectSnapshot
                {
                    globalObjectId = GetGlobalObjectIdString(restored),
                    objectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(restored),
                    entityId = UnityObjectIdUtility.GetEntityId(restored),
                    objectName = restored.name,
                    typeName = restored.GetType().Name,
                    type = SnapshotType.Created,
                    componentTypeName = restored.GetType().AssemblyQualifiedName,
                    parentGameObjectId = snapshot.parentGameObjectId,
                    parentGameObjectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(parent),
                    parentGameObjectEntityId = UnityObjectIdUtility.GetEntityId(parent)
                });
                NotifyComponentTopologyChanged(parent, componentType);
                return true;
            }

            if (string.IsNullOrEmpty(snapshot.assetPath))
                return false;

            if (!WorkflowFileStore.TryGetSafeAssetFullPath(snapshot.assetPath, out string fullPath))
                return false;

            bool isFolder = snapshot.isDirectory ||
                            (string.IsNullOrEmpty(snapshot.fileHash) && snapshot.directoryEntries?.Count == 0);

            if (File.Exists(fullPath) || (isFolder && Directory.Exists(fullPath)))
                return false; // Target already exists

            if (!isFolder && !string.IsNullOrEmpty(snapshot.fileHash))
            {
                redoTask.snapshots.Add(new ObjectSnapshot
                {
                    globalObjectId = snapshot.globalObjectId,
                    objectName = snapshot.objectName,
                    typeName = snapshot.typeName,
                    type = SnapshotType.Created,
                    assetPath = snapshot.assetPath
                });

                return WorkflowFileStore.RestoreFile(snapshot.fileHash, snapshot.metaFileHash,
                    snapshot.assetPath, removeFromStore: false);
            }

            if (isFolder)
            {
                if (snapshot.directoryEntries != null && snapshot.directoryEntries.Count > 0)
                {
                    if (!RestoreDirectorySnapshot(snapshot, fullPath))
                        return false;
                }
                else
                {
                    string parentPath = Path.GetDirectoryName(snapshot.assetPath).Replace('\\', '/');
                    string folderName = Path.GetFileName(snapshot.assetPath.TrimEnd('/', '\\'));
                    AssetDatabase.CreateFolder(parentPath, folderName);
                }

                redoTask.snapshots.Add(new ObjectSnapshot
                {
                    globalObjectId = snapshot.globalObjectId,
                    objectName = snapshot.objectName,
                    typeName = snapshot.typeName,
                    type = SnapshotType.Created,
                    assetPath = snapshot.assetPath,
                    deleteRecursively = true
                });
                return true;
            }

            return false;
        }

        private static bool RedoDeletedSnapshot(ObjectSnapshot snapshot, WorkflowTask newTask)
        {
            // Redo reverses undo, it doesn't rerun the original operation. A Deleted snapshot can only have
            // entered the redo stack via UndoCreatedSnapshot (undoing a creation = deleting that asset/
            // folder and recording a Deleted inverse operation). Reversing that undo means restoring the
            // asset/folder, which is exactly what UndoDeletedSnapshot does, so "redo a Deleted snapshot" and
            // "undo a Deleted snapshot" are exactly the same thing.
            return UndoDeletedSnapshot(snapshot, newTask);
        }
    }
}

// Producer:Betsy
