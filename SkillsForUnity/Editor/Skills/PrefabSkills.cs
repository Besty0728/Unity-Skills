using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Prefab skills (v3.5.0):
    /// - <c>prefab</c>: Actions for scene instances, variants, and non-deleting prefab asset edits or inspection.
    /// - <c>prefab_edit</c>: atomic transactional asset editor via <c>ops: [...]</c> (and multi-asset <c>items</c>).
    /// </summary>
    public static class PrefabSkills
    {
        #region Consolidated Skill: prefab

        [UnitySkill("prefab", "Manage prefab instances, variants, and prefab asset inspection or non-deleting edits (create, instantiate, apply, revert, unpack, create_variant, edit, get_overrides, find_instances, get_info, get_hierarchy, list_components, get_serialized). Instance actions accept name/entityId/instanceId/path; write actions support items batch.",
            Category = SkillCategory.Prefab,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify,
            Tags = new[] { "prefab", "instance", "variant", "overrides", "asset", "hierarchy" },
            Outputs = new[] { "prefabPath", "name", "connected", "entityId", "instanceId", "appliedTo", "reverted", "unpacked", "variantPath", "hasOverrides", "instances", "results" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("create", "Create a prefab asset from a scene GameObject and connect it. Supports items batch.",
            Operation = SkillOperation.Create,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, SupportsBatchItems = true,
            RiskLevel = "medium",
            Params = new[] { "name", "entityId", "instanceId", "path", "savePath" },
            RequiredParams = new[] { "savePath" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "prefabPath", "name", "connected" })]
        [SkillAction("instantiate", "Instantiate a prefab in the scene with optional local position/rotation/scale and parent. Supports atomic items batch.",
            Operation = SkillOperation.Create,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true,
            Params = new[] { "prefabPath", "x", "y", "z", "rotX", "rotY", "rotZ", "scaleX", "scaleY", "scaleZ", "name", "parentName", "parentEntityId", "parentInstanceId", "parentPath" },
            RequiredParams = new[] { "prefabPath" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "position", "localPosition" })]
        [SkillAction("apply", "Apply all overrides from a prefab instance back to its source prefab asset. Supports items batch.",
            Operation = SkillOperation.Modify,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, SupportsBatchItems = true,
            RiskLevel = "medium",
            Params = new[] { "name", "entityId", "instanceId", "path" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "appliedTo" })]
        [SkillAction("revert", "Revert all overrides on a prefab instance back to its source prefab asset values. Supports items batch.",
            Operation = SkillOperation.Modify,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true,
            Params = new[] { "name", "entityId", "instanceId", "path" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "reverted" })]
        [SkillAction("unpack", "Unpack a prefab instance (completely=false unpacks outermost root only; completely=true unpacks all nested prefabs). Supports items batch.",
            Operation = SkillOperation.Modify,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true,
            RiskLevel = "medium",
            Params = new[] { "name", "entityId", "instanceId", "path", "completely" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "unpacked" })]
        [SkillAction("create_variant", "Create a prefab variant asset inheriting from an existing prefab asset.",
            Operation = SkillOperation.Create,
            TracksWorkflow = true, MutatesAssets = true,
            Params = new[] { "sourcePrefabPath", "variantPath" },
            RequiredParams = new[] { "sourcePrefabPath", "variantPath" },
            Outputs = new[] { "sourcePath", "variantPath", "name", "isVariant" })]
        [SkillAction("edit", "Atomically edit a prefab asset with ordered ops, or edit several assets with items. Use prefab_edit for delete_gameobject or remove_component.",
            Operation = SkillOperation.Modify,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, SupportsBatchItems = true,
            RiskLevel = "medium",
            Params = new[] { "prefabPath", "ops" },
            RequiredParams = new[] { "prefabPath", "ops" },
            Outputs = new[] { "prefabPath", "count", "results" },
            BatchOutputs = new[] { "totalItems", "successCount", "failCount", "results", "completed", "assetCount", "countsUnit" })]
        [SkillAction("get_overrides", "Count overrides on a prefab instance (property overrides, added/removed components, added GameObjects); includeDetails=true also lists each override.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "entityId", "instanceId", "path", "includeDetails", "limit" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "prefabPath", "propertyOverrides", "addedComponents", "removedComponents", "addedGameObjects", "hasOverrides" })]
        [SkillAction("find_instances", "Find instance roots of a prefab in the current scene (active only unless includeInactive=true).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "prefabPath", "limit", "includeInactive" },
            RequiredParams = new[] { "prefabPath" },
            Outputs = new[] { "prefabPath", "count", "totalMatched", "truncated", "instances" })]
        [SkillAction("get_info", "Read one node of a prefab asset (root when gameObjectPath is omitted).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "prefabPath", "gameObjectPath" },
            RequiredParams = new[] { "prefabPath" },
            Outputs = new[] { "prefabPath", "gameObject", "gameObjectPath" })]
        [SkillAction("get_hierarchy", "List all nodes (including inactive) in a prefab asset up to limit (default 200).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "prefabPath", "limit" },
            RequiredParams = new[] { "prefabPath" },
            Outputs = new[] { "prefabPath", "total", "truncated", "nodes" })]
        [SkillAction("list_components", "List components on a prefab asset node (optionally with serialized properties and hidden fields).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "prefabPath", "gameObjectPath", "includeProperties", "includeHidden" },
            RequiredParams = new[] { "prefabPath" },
            Outputs = new[] { "prefabPath", "gameObjectPath", "components" })]
        [SkillAction("get_serialized", "Read serialized properties of a component on a prefab asset node.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "prefabPath", "componentType", "gameObjectPath", "componentIndex", "includeChildren", "limit", "includeHidden" },
            RequiredParams = new[] { "prefabPath", "componentType" },
            Outputs = new[] { "prefabPath", "gameObjectPath", "componentType", "componentIndex", "properties" })]
        public static object Prefab(
            [SkillParam("Action: create, instantiate, apply, revert, unpack, create_variant, edit, get_overrides, find_instances, get_info, get_hierarchy, list_components, get_serialized.")]
            string action,
            [SkillParam("Target GameObject name (create/apply/revert/unpack/get_overrides) or custom instance name (instantiate).")]
            string name = null,
            [SkillParam("Exact entityId of the target scene GameObject (preferred when known).")]
            string entityId = null,
            int instanceId = 0,
            [SkillParam("Hierarchy path of the target GameObject or prefab instance (or any child inside it), e.g. Level/Enemy.")]
            string path = null,
            [SkillParam("Asset path under Assets/ (or writable package) for create; '.prefab' is appended when missing.")]
            string savePath = null,
            [SkillParam("Exact .prefab asset path (instantiate, find_instances, get_info, get_hierarchy, list_components, get_serialized, edit).")]
            string prefabPath = null,
            [SkillParam("x/y/z: localPosition relative to parent* locator; with no parent, equals world position at scene root.")]
            float x = 0, float y = 0, float z = 0,
            float rotX = 0, float rotY = 0, float rotZ = 0,
            float scaleX = 1, float scaleY = 1, float scaleZ = 1,
            string parentName = null,
            string parentEntityId = null,
            int parentInstanceId = 0,
            string parentPath = null,
            [SkillParam("false (default): unpack outermost root only; true: fully unpack all nested prefabs.")]
            bool completely = false,
            [SkillParam("Source .prefab asset path for create_variant.")]
            string sourcePrefabPath = null,
            [SkillParam("Destination .prefab path for create_variant; '.prefab' is appended if missing.")]
            string variantPath = null,
            [SkillParam("false (default): counts only. true: also lists each override (kind, gameObjectPath, component, componentIndex, property, value).")]
            bool includeDetails = false,
            [SkillParam("false (default): only active instances in hierarchy. true: inactive instances too.")]
            bool includeInactive = false,
            [SkillParam("Root-relative node path inside the prefab asset (empty/omitted = root).")]
            string gameObjectPath = null,
            [SkillParam("Component type name for get_serialized.")]
            string componentType = null,
            [SkillParam("Zero-based index among components of the exact requested type (default 0).")]
            int componentIndex = 0,
            [SkillParam("With list_components: include each component's serialized properties (default false).")]
            bool includeProperties = false,
            [SkillParam("With get_serialized: recurse into child serialized properties (default true).")]
            bool includeChildren = true,
            [SkillParam(SerializedPropertySkillUtility.IncludeHiddenNote)]
            bool includeHidden = false,
            [SkillParam("Max entries returned (default 50 for get_overrides/find_instances; default 200 for get_hierarchy/get_serialized).")]
            int? limit = null,
            [SkillParam("Per-item objects for create, instantiate, apply, revert, unpack or edit. For edit, pass [{prefabPath, ops}] with at most 50 ops across all assets.")]
            string items = null,
            [SkillParam("For edit: 1-50 ordered operations, each {op, ...}. Supported ops: create_gameobject, duplicate_gameobject, rename_gameobject, set_transform, set_parent, set_active, set_sibling_index, add_component, set_component_enabled, set_serialized_property.")]
            string ops = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return !string.IsNullOrEmpty(items)
                        ? CreateBatch(items)
                        : CreateSingle(name, instanceId, path, savePath, entityId);
                case "instantiate":
                    return !string.IsNullOrEmpty(items)
                        ? InstantiateBatch(items)
                        : InstantiateSingle(prefabPath, x, y, z, rotX, rotY, rotZ, scaleX, scaleY, scaleZ, name, parentName, parentInstanceId, parentPath, parentEntityId);
                case "apply":
                    return !string.IsNullOrEmpty(items)
                        ? ApplyBatch(items)
                        : ApplySingle(name, instanceId, path, entityId);
                case "revert":
                    return !string.IsNullOrEmpty(items)
                        ? RevertBatch(items)
                        : RevertSingle(name, instanceId, path, entityId);
                case "unpack":
                    return !string.IsNullOrEmpty(items)
                        ? UnpackBatch(items)
                        : UnpackSingle(name, instanceId, path, completely, entityId);
                case "create_variant":
                    return CreateVariant(sourcePrefabPath, variantPath);
                case "edit":
                    return EditPrefabAssets(prefabPath, ops, items, allowDeletion: false);
                case "get_overrides":
                    return GetOverrides(name, instanceId, path, includeDetails, limit ?? 50, entityId);
                case "find_instances":
                    return FindInstances(prefabPath, limit ?? 50, includeInactive);
                case "get_info":
                    return PrefabAssetEditor.Read(prefabPath, root => PrefabAssetEditor.DescribeNode(root, PrefabAssetEditor.Resolve(root, gameObjectPath)));
                case "get_hierarchy":
                    return PrefabAssetEditor.Read(prefabPath, root => PrefabAssetEditor.DescribeHierarchy(root, limit ?? 200));
                case "list_components":
                    return PrefabAssetEditor.Read(prefabPath, root => PrefabAssetEditor.DescribeComponents(root, PrefabAssetEditor.Resolve(root, gameObjectPath), includeProperties, includeHidden));
                case "get_serialized":
                    return PrefabAssetEditor.Read(prefabPath, root => PrefabAssetEditor.DescribeProperties(root, PrefabAssetEditor.Resolve(root, gameObjectPath), componentType, componentIndex, includeChildren, limit ?? 200, includeHidden));
                default:
                    return new
                    {
                        error = $"Unknown prefab action '{action}'. Valid actions: create, instantiate, apply, revert, unpack, create_variant, edit, get_overrides, find_instances, get_info, get_hierarchy, list_components, get_serialized.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = new[] { "create", "instantiate", "apply", "revert", "unpack", "create_variant", "edit", "get_overrides", "find_instances", "get_info", "get_hierarchy", "list_components", "get_serialized" }
                    };
            }
        }

        #endregion

        #region Consolidated Skill: prefab_edit

        [UnitySkill("prefab_edit", "Atomically edit a prefab asset via ordered ops: [...] (1-50 operations; all-or-nothing save; preserves variants and nested prefabs; records Undo and Workflow snapshot). Supports multi-asset batch via items: [{prefabPath, ops}]. NeverInSemi.",
            Category = SkillCategory.Prefab,
            Operation = SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "prefab", "asset", "edit", "transaction", "batch" },
            Outputs = new[] { "prefabPath", "results" },
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, RiskLevel = "high")]
        public static object PrefabEdit(
            [SkillParam("Exact .prefab asset path to edit atomically (omit when using items).")]
            string prefabPath = null,
            [SkillParam("JSON array of 1-50 ordered ops: {op, ...}. set_serialized_property takes componentType, propertyPath, value or assetPath, and optional gameObjectPath. Other ops: create_gameobject, delete_gameobject, duplicate_gameobject, rename_gameobject, set_transform, set_parent, set_active, set_sibling_index, add_component, remove_component, set_component_enabled.")]
            string ops = null,
            [SkillParam("Multi-asset batch: JSON array of {prefabPath, ops} (at most 50 total ops). Each asset is saved atomically; successful assets remain saved if another asset fails.")]
            string items = null)
        {
            return EditPrefabAssets(prefabPath, ops, items, allowDeletion: true);
        }

        private static object EditPrefabAssets(string prefabPath, string ops, string items, bool allowDeletion)
        {
            if (!string.IsNullOrEmpty(items))
                return PrefabAssetEditor.EditAssetsBatch(items, allowDeletion);

            if (Validate.Required(prefabPath, "prefabPath") is object pathErr) return pathErr;
            if (Validate.Required(ops, "ops") is object opsErr) return opsErr;

            return PrefabAssetEditor.EditOps(prefabPath, ops, allowDeletion);
        }

        #endregion

        #region Instance & Variant Actions

        private static string WithPrefabExtension(string assetPath) =>
            assetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) ? assetPath : assetPath + ".prefab";

        private static object CreateSingle(string name, int instanceId, string path, string savePath, string entityId)
        {
            if (Validate.Required(savePath, "savePath") is object reqErr) return reqErr;
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;

            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            savePath = WithPrefabExtension(savePath);
            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(go, savePath, InteractionMode.UserAction);
            if (prefab == null)
                return new { error = $"Failed to save '{go.name}' as a prefab at '{savePath}'" };

            WorkflowManager.SnapshotCreatedAsset(prefab);

            var prefabPath = AssetDatabase.GetAssetPath(prefab);
            return new
            {
                success = true,
                prefabPath,
                name = prefab.name,
                connected = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go) == prefabPath
            };
        }

        private static object CreateBatch(string items)
        {
            return BatchExecutor.Execute<BatchPrefabCreateItem>(items, item =>
            {
                var result = CreateSingle(item.name, item.instanceId, item.path, item.savePath, item.entityId);
                if (SkillResultHelper.TryGetError(result, out string errorText))
                    return new { error = errorText, target = item.name ?? item.path ?? item.entityId ?? item.savePath };
                return result;
            }, item => item.name ?? item.path ?? item.entityId ?? item.savePath);
        }

        private sealed class BatchPrefabCreateItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string savePath { get; set; }
        }

        private static object InstantiateSingle(string prefabPath, float x, float y, float z,
            float rotX, float rotY, float rotZ, float scaleX, float scaleY, float scaleZ,
            string name, string parentName, int parentInstanceId, string parentPath, string parentEntityId)
        {
            if (Validate.Required(prefabPath, "prefabPath") is object reqErr) return reqErr;

            GameObject parentGo = null;
            if (!string.IsNullOrEmpty(parentEntityId) || !string.IsNullOrEmpty(parentName) || parentInstanceId != 0 || !string.IsNullOrEmpty(parentPath))
            {
                var (found, parentErr) = GameObjectFinder.FindOrError(parentName, parentInstanceId, parentPath, entityId: parentEntityId);
                if (parentErr != null) return parentErr;
                parentGo = found;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
                return new { error = $"Prefab not found: {prefabPath}" };

            var instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (instance == null)
                return new { error = $"Failed to instantiate prefab: {prefabPath}" };

            if (parentGo != null)
                instance.transform.SetParent(parentGo.transform, false);

            instance.transform.localPosition = new Vector3(x, y, z);

            if (rotX != 0 || rotY != 0 || rotZ != 0)
                instance.transform.eulerAngles = new Vector3(rotX, rotY, rotZ);

            if (scaleX != 1 || scaleY != 1 || scaleZ != 1)
                instance.transform.localScale = new Vector3(scaleX, scaleY, scaleZ);

            if (!string.IsNullOrEmpty(name))
                instance.name = name;

            Undo.RegisterCreatedObjectUndo(instance, "Instantiate Prefab");
            WorkflowManager.SnapshotObject(instance, SnapshotType.Created);

            var world = instance.transform.position;
            var local = instance.transform.localPosition;
            return new
            {
                success = true,
                name = instance.name,
                entityId = UnityObjectIdUtility.GetEntityId(instance),
                instanceId = UnityObjectIdUtility.GetObjectId(instance),
                path = GameObjectFinder.GetPath(instance),
                position = new { x = world.x, y = world.y, z = world.z },
                localPosition = new { x = local.x, y = local.y, z = local.z }
            };
        }

        private static object InstantiateBatch(string items)
        {
            var prefabCache = new Dictionary<string, GameObject>();

            return BatchExecutor.Execute<BatchInstantiateItem>(items, item =>
            {
                if (string.IsNullOrEmpty(item.prefabPath))
                    return new { error = "prefabPath required" };

                if (!prefabCache.TryGetValue(item.prefabPath, out var prefab))
                {
                    prefab = AssetDatabase.LoadAssetAtPath<GameObject>(item.prefabPath);
                    if (prefab == null)
                    {
                        var guids = AssetDatabase.FindAssets(item.prefabPath + " t:Prefab");
                        if (guids.Length > 0)
                            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guids[0]));
                    }

                    if (prefab != null)
                        prefabCache[item.prefabPath] = prefab;
                }

                if (prefab == null)
                    return new { error = $"Prefab not found: {item.prefabPath}" };

                GameObject parentGo = null;
                if (!string.IsNullOrEmpty(item.parentEntityId) || !string.IsNullOrEmpty(item.parentName) || item.parentInstanceId != 0 || !string.IsNullOrEmpty(item.parentPath))
                {
                    var (foundParent, parentErr) = GameObjectFinder.FindOrError(item.parentName, item.parentInstanceId, item.parentPath, entityId: item.parentEntityId);
                    if (parentErr != null) return new { error = $"Parent not found for '{item.name ?? item.prefabPath}'" };
                    parentGo = foundParent;
                }

                var instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
                if (instance == null)
                    return new { error = $"Failed to instantiate prefab: {item.prefabPath}" };

                if (parentGo != null)
                    instance.transform.SetParent(parentGo.transform, false);

                instance.transform.localPosition = new Vector3(item.x, item.y, item.z);

                if (item.rotX != 0 || item.rotY != 0 || item.rotZ != 0)
                    instance.transform.eulerAngles = new Vector3(item.rotX, item.rotY, item.rotZ);

                if (item.scaleX != 1 || item.scaleY != 1 || item.scaleZ != 1)
                    instance.transform.localScale = new Vector3(item.scaleX, item.scaleY, item.scaleZ);

                if (!string.IsNullOrEmpty(item.name))
                    instance.name = item.name;

                Undo.RegisterCreatedObjectUndo(instance, "Batch Instantiate Prefab");
                WorkflowManager.SnapshotObject(instance, SnapshotType.Created);

                var world = instance.transform.position;
                var local = instance.transform.localPosition;
                return new
                {
                    success = true,
                    name = instance.name,
                    entityId = UnityObjectIdUtility.GetEntityId(instance),
                    instanceId = UnityObjectIdUtility.GetObjectId(instance),
                    path = GameObjectFinder.GetPath(instance),
                    position = new { x = world.x, y = world.y, z = world.z },
                    localPosition = new { x = local.x, y = local.y, z = local.z }
                };
            }, item => item.prefabPath, atomic: true);
        }

        private sealed class BatchInstantiateItem
        {
            public string prefabPath { get; set; }
            public float x { get; set; }
            public float y { get; set; }
            public float z { get; set; }
            public string name { get; set; }
            public float rotX { get; set; }
            public float rotY { get; set; }
            public float rotZ { get; set; }
            public float scaleX { get; set; } = 1;
            public float scaleY { get; set; } = 1;
            public float scaleZ { get; set; } = 1;
            public string parentName { get; set; }
            public string parentEntityId { get; set; }
            public int parentInstanceId { get; set; }
            public string parentPath { get; set; }
        }

        private static object ApplySingle(string name, int instanceId, string path, string entityId)
        {
            var (go, goErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (goErr != null) return goErr;

            var prefabRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            if (prefabRoot == null)
                return new { error = "GameObject is not a prefab instance" };

            WorkflowManager.SnapshotObject(prefabRoot);
            PushInstanceOverridesToSource(prefabRoot);
            var prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(prefabRoot);
            PrefabUtility.ApplyPrefabInstance(prefabRoot, InteractionMode.UserAction);

            return new { success = true, appliedTo = prefabPath };
        }

        private static object ApplyBatch(string items)
        {
            return BatchExecutor.Execute<BatchPrefabTargetItem>(items, item =>
            {
                var result = ApplySingle(item.name, item.instanceId, item.path, item.entityId);
                if (SkillResultHelper.TryGetError(result, out string errorText))
                    return new { error = errorText, target = item.name ?? item.path ?? item.entityId };
                return result;
            }, item => item.name ?? item.path ?? item.entityId);
        }

        private static object RevertSingle(string name, int instanceId, string path, string entityId)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            var prefabRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            if (prefabRoot == null) return new { error = "Not a prefab instance" };

            WorkflowManager.SnapshotObject(prefabRoot);
            Undo.RecordObject(prefabRoot, "Revert Prefab Overrides");
            PullSourceValuesToInstance(prefabRoot);
            PrefabUtility.RevertPrefabInstance(prefabRoot, InteractionMode.UserAction);

            return new { success = true, reverted = prefabRoot.name };
        }

        private static object RevertBatch(string items)
        {
            return BatchExecutor.Execute<BatchPrefabTargetItem>(items, item =>
            {
                var result = RevertSingle(item.name, item.instanceId, item.path, item.entityId);
                if (SkillResultHelper.TryGetError(result, out string errorText))
                    return new { error = errorText, target = item.name ?? item.path ?? item.entityId };
                return result;
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private static object UnpackSingle(string name, int instanceId, string path, bool completely, string entityId)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            WorkflowManager.SnapshotObject(go);
            var mode = completely ? PrefabUnpackMode.Completely : PrefabUnpackMode.OutermostRoot;
            PrefabUtility.UnpackPrefabInstance(go, mode, InteractionMode.UserAction);

            return new { success = true, unpacked = go.name };
        }

        private static object UnpackBatch(string items)
        {
            return BatchExecutor.Execute<BatchPrefabTargetItem>(items, item =>
            {
                var result = UnpackSingle(item.name, item.instanceId, item.path, item.completely, item.entityId);
                if (SkillResultHelper.TryGetError(result, out string errorText))
                    return new { error = errorText, target = item.name ?? item.path ?? item.entityId };
                return result;
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private sealed class BatchPrefabTargetItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public bool completely { get; set; }
        }

        private static object CreateVariant(string sourcePrefabPath, string variantPath)
        {
            if (Validate.Required(sourcePrefabPath, "sourcePrefabPath") is object err) return err;
            if (Validate.Required(variantPath, "variantPath") is object varErr) return varErr;
            if (Validate.SafePath(variantPath, "variantPath") is object pathErr) return pathErr;

            var source = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePrefabPath);
            if (source == null) return new { error = $"Prefab not found: {sourcePrefabPath}" };

            variantPath = WithPrefabExtension(variantPath);
            var dir = Path.GetDirectoryName(variantPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var instance = PrefabUtility.InstantiatePrefab(source) as GameObject;
            if (instance == null) return new { error = $"Failed to instantiate prefab: {sourcePrefabPath}" };
            GameObject variant;
            try
            {
                variant = PrefabUtility.SaveAsPrefabAssetAndConnect(instance, variantPath, InteractionMode.AutomatedAction);
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
            if (variant == null)
                return new { error = $"Failed to save a variant of '{sourcePrefabPath}' at '{variantPath}'" };

            WorkflowManager.SnapshotCreatedAsset(variant);

            return new
            {
                success = true,
                sourcePath = sourcePrefabPath,
                variantPath = AssetDatabase.GetAssetPath(variant),
                name = variant.name,
                isVariant = PrefabUtility.GetPrefabAssetType(variant) == PrefabAssetType.Variant
            };
        }

        private static object GetOverrides(string name, int instanceId, string path, bool includeDetails, int limit, string entityId)
        {
            var (go, goErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (goErr != null) return goErr;

            var prefabRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
            if (prefabRoot == null) return new { error = "Not a prefab instance" };

            var overrides = PrefabUtility.GetPropertyModifications(prefabRoot);
            var addedComponents = PrefabUtility.GetAddedComponents(prefabRoot);
            var removedComponents = PrefabUtility.GetRemovedComponents(prefabRoot);
            var addedObjects = PrefabUtility.GetAddedGameObjects(prefabRoot);

            var propOverrides = new List<(PropertyModification modification, Object live)>();
            if (overrides != null)
            {
                var liveBySource = new Dictionary<Object, Object>();
                void RegisterLive(Object live)
                {
                    if (live == null) return;
                    var src = PrefabUtility.GetCorrespondingObjectFromSource(live);
                    if (src != null) liveBySource[src] = live;
                }
                RegisterLive(prefabRoot);
                foreach (var t in prefabRoot.GetComponentsInChildren<Transform>(true))
                {
                    RegisterLive(t.gameObject);
                    foreach (var comp in t.GetComponents<Component>())
                        RegisterLive(comp);
                }

                foreach (var o in overrides)
                {
                    if (o.target == null) continue;
                    if (o.propertyPath == "m_Name") continue;

                    if (!liveBySource.TryGetValue(o.target, out var liveInstance))
                    {
                        propOverrides.Add((o, null));
                        continue;
                    }

                    var instProp = new SerializedObject(liveInstance).FindProperty(o.propertyPath);
                    var srcProp = new SerializedObject(o.target).FindProperty(o.propertyPath);
                    if (instProp != null && srcProp != null && SerializedProperty.DataEquals(instProp, srcProp))
                        continue;

                    propOverrides.Add((o, liveInstance));
                }
            }

            var response = new Dictionary<string, object>
            {
                ["success"] = true,
                ["prefabPath"] = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(prefabRoot),
                ["propertyOverrides"] = propOverrides.Count,
                ["addedComponents"] = addedComponents.Count,
                ["removedComponents"] = removedComponents.Count,
                ["addedGameObjects"] = addedObjects.Count,
                ["hasOverrides"] = propOverrides.Count > 0 || addedComponents.Count > 0 || removedComponents.Count > 0 || addedObjects.Count > 0
            };

            if (includeDetails)
            {
                var all = DescribeInstanceOverrides(prefabRoot, propOverrides, addedComponents, removedComponents, addedObjects);
                var page = all.Take(Math.Max(0, limit)).ToList();
                response["count"] = page.Count;
                response["totalMatched"] = all.Count;
                response["truncated"] = all.Count > page.Count;
                response["overrides"] = page;
            }

            return response;
        }

        internal static List<object> DescribeInstanceOverrides(
            GameObject instanceRoot,
            List<(PropertyModification modification, Object live)> propertyOverrides,
            List<UnityEditor.SceneManagement.AddedComponent> addedComponents,
            List<UnityEditor.SceneManagement.RemovedComponent> removedComponents,
            List<UnityEditor.SceneManagement.AddedGameObject> addedObjects)
        {
            var entries = new List<object>();

            foreach (var (modification, live) in propertyOverrides)
            {
                var owner = live as GameObject ?? (live as Component)?.gameObject;
                var entry = new Dictionary<string, object>
                {
                    ["kind"] = "property",
                    ["gameObjectPath"] = owner != null ? PathFromInstanceRoot(instanceRoot, owner) : null,
                    ["component"] = ComponentLabel(modification.target),
                    ["componentIndex"] = live is Component liveComponent ? ComponentIndex(liveComponent) : 0,
                    ["property"] = modification.propertyPath,
                    ["value"] = modification.value
                };
                if (modification.objectReference != null)
                    entry["objectReference"] = DescribeReferenceTarget(modification.objectReference);
                if (owner == null)
                    entry["target"] = modification.target.name;
                entries.Add(entry);
            }

            foreach (var added in addedComponents)
            {
                var component = added.instanceComponent;
                entries.Add(new Dictionary<string, object>
                {
                    ["kind"] = "addedComponent",
                    ["gameObjectPath"] = component != null ? PathFromInstanceRoot(instanceRoot, component.gameObject) : null,
                    ["component"] = component != null ? component.GetType().Name : null,
                    ["componentIndex"] = component != null ? ComponentIndex(component) : 0
                });
            }

            foreach (var removed in removedComponents)
            {
                var owner = removed.containingInstanceGameObject;
                entries.Add(new Dictionary<string, object>
                {
                    ["kind"] = "removedComponent",
                    ["gameObjectPath"] = owner != null ? PathFromInstanceRoot(instanceRoot, owner) : null,
                    ["component"] = removed.assetComponent != null ? removed.assetComponent.GetType().Name : null
                });
            }

            foreach (var added in addedObjects)
            {
                var addedGameObject = added.instanceGameObject;
                entries.Add(new Dictionary<string, object>
                {
                    ["kind"] = "addedGameObject",
                    ["gameObjectPath"] = addedGameObject != null ? PathFromInstanceRoot(instanceRoot, addedGameObject) : null,
                    ["component"] = "GameObject",
                    ["name"] = addedGameObject != null ? addedGameObject.name : null
                });
            }

            return entries;
        }

        private static string ComponentLabel(Object target) =>
            target is Component component ? component.GetType().Name : "GameObject";

        private static int ComponentIndex(Component component) =>
            PrefabAssetEditor.IndexOfComponent(component.gameObject, component);

        private static string PathFromInstanceRoot(GameObject instanceRoot, GameObject target)
        {
            var parts = new List<string>();
            for (var node = target.transform; node != null && node != instanceRoot.transform; node = node.parent)
                parts.Add(node.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string DescribeReferenceTarget(Object reference)
        {
            var assetPath = AssetDatabase.GetAssetPath(reference);
            if (!string.IsNullOrEmpty(assetPath)) return assetPath;
            var go = reference as GameObject ?? (reference as Component)?.gameObject;
            return go != null ? GameObjectFinder.GetPath(go) : reference.name;
        }

        private static object FindInstances(string prefabPath, int limit, bool includeInactive)
        {
            if (Validate.Required(prefabPath, "prefabPath") is object err) return err;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return new { error = $"Prefab not found: {prefabPath}" };

            var matches = GameObjectFinder.GetSceneObjects()
                .Where(go => go != null &&
                    PrefabUtility.IsAnyPrefabInstanceRoot(go) &&
                    PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go) == prefabPath &&
                    (includeInactive || go.activeInHierarchy));

            var page = TakeWithTotal(matches, limit, out var total);
            var instances = page
                .Select(go => new
                {
                    name = go.name,
                    path = GameObjectFinder.GetPath(go),
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    active = go.activeInHierarchy,
                    nested = PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go
                })
                .ToArray();

            return new { success = true, prefabPath, count = instances.Length, totalMatched = total, truncated = total > instances.Length, instances };
        }

        private static List<T> TakeWithTotal<T>(IEnumerable<T> source, int limit, out int total)
        {
            var cap = Math.Max(0, limit);
            var taken = new List<T>();
            total = 0;
            foreach (var item in source)
            {
                total++;
                if (taken.Count < cap)
                    taken.Add(item);
            }
            return taken;
        }

        #endregion

        #region Override Sync & Preserved SerializedProperty Helper

        private static List<(Object live, Object source, string propertyPath)> FindGenuineOverrides(GameObject instanceRoot)
        {
            var result = new List<(Object, Object, string)>();
            var overrides = PrefabUtility.GetPropertyModifications(instanceRoot);
            if (overrides == null) return result;

            var liveBySource = new Dictionary<Object, Object>();
            void RegisterLive(Object live)
            {
                if (live == null) return;
                var src = PrefabUtility.GetCorrespondingObjectFromSource(live);
                if (src != null) liveBySource[src] = live;
            }
            RegisterLive(instanceRoot);
            foreach (var t in instanceRoot.GetComponentsInChildren<Transform>(true))
            {
                RegisterLive(t.gameObject);
                foreach (var comp in t.GetComponents<Component>())
                    RegisterLive(comp);
            }

            foreach (var o in overrides)
            {
                if (o.target == null) continue;
                if (o.propertyPath == "m_Name") continue;
                if (!liveBySource.TryGetValue(o.target, out var liveInstance)) continue;

                var instProp = new SerializedObject(liveInstance).FindProperty(o.propertyPath);
                var srcProp = new SerializedObject(o.target).FindProperty(o.propertyPath);
                if (instProp == null || srcProp == null) continue;
                if (SerializedProperty.DataEquals(instProp, srcProp)) continue;

                result.Add((liveInstance, o.target, o.propertyPath));
            }
            return result;
        }

        private static void PushInstanceOverridesToSource(GameObject instanceRoot)
        {
            var diffs = FindGenuineOverrides(instanceRoot);
            var touchedSources = new HashSet<Object>();
            foreach (var (live, source, propertyPath) in diffs)
            {
                var liveProp = new SerializedObject(live).FindProperty(propertyPath);
                var srcSO = new SerializedObject(source);
                var srcProp = srcSO.FindProperty(propertyPath);
                if (liveProp == null || srcProp == null) continue;
                try { srcProp.boxedValue = liveProp.boxedValue; }
                catch { continue; }
                srcSO.ApplyModifiedProperties();
                EditorUtility.SetDirty(source);
                touchedSources.Add(source);
            }
            if (touchedSources.Count > 0)
                AssetDatabase.SaveAssets();
        }

        private static void PullSourceValuesToInstance(GameObject instanceRoot)
        {
            var diffs = FindGenuineOverrides(instanceRoot);
            foreach (var (live, source, propertyPath) in diffs)
            {
                var liveSO = new SerializedObject(live);
                var liveProp = liveSO.FindProperty(propertyPath);
                var srcProp = new SerializedObject(source).FindProperty(propertyPath);
                if (liveProp == null || srcProp == null) continue;
                try { liveProp.boxedValue = srcProp.boxedValue; }
                catch { continue; }
                liveSO.ApplyModifiedProperties();
                EditorUtility.SetDirty(live);
            }
        }

        /// <summary>Preserved internal helper for setting a SerializedProperty from a string value.</summary>
        internal static bool SetSerializedPropertyValue(SerializedProperty prop, string value, out bool typeSupported,
            out string error, out string warning)
        {
            typeSupported = true;
            error = null;
            warning = null;
            switch (prop.propertyType)
            {
                case SerializedPropertyType.Integer:
                    if (int.TryParse(value, out var intVal)) { prop.intValue = intVal; return true; }
                    if (long.TryParse(value, out var longVal)) { prop.longValue = longVal; return true; }
                    return false;

                case SerializedPropertyType.Float:
                    if (float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var floatVal))
                    { prop.floatValue = floatVal; return true; }
                    if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var doubleVal))
                    { prop.doubleValue = doubleVal; return true; }
                    return false;

                case SerializedPropertyType.Boolean:
                    if (SerializedPropertySkillUtility.IsTypeDefaultText(value)) { prop.boolValue = false; return true; }
                    if (SkillParamUtil.TryParseBoolText(value, out var boolVal)) { prop.boolValue = boolVal; return true; }
                    error = "valid values are true, false, 1, 0, yes, no, on, off";
                    return false;

                case SerializedPropertyType.String:
                    prop.stringValue = value;
                    return true;

                case SerializedPropertyType.Enum:
                    return SerializedPropertySkillUtility.TrySetEnum(prop, value, out error, out warning);

                case SerializedPropertyType.Color:
                    var color = ComponentSkills.ConvertValue(value, typeof(Color));
                    if (color is Color c) { prop.colorValue = c; return true; }
                    return false;

                case SerializedPropertyType.Vector2:
                    var v2 = ComponentSkills.ConvertValue(value, typeof(Vector2));
                    if (v2 is Vector2 vec2) { prop.vector2Value = vec2; return true; }
                    return false;

                case SerializedPropertyType.Vector3:
                    var v3 = ComponentSkills.ConvertValue(value, typeof(Vector3));
                    if (v3 is Vector3 vec3) { prop.vector3Value = vec3; return true; }
                    return false;

                case SerializedPropertyType.Vector4:
                    var v4 = ComponentSkills.ConvertValue(value, typeof(Vector4));
                    if (v4 is Vector4 vec4) { prop.vector4Value = vec4; return true; }
                    return false;

                case SerializedPropertyType.Quaternion:
                    var quat = ComponentSkills.ConvertValue(value, typeof(Quaternion));
                    if (quat is Quaternion q) { prop.quaternionValue = q; return true; }
                    return false;

                case SerializedPropertyType.Rect:
                    var rect = ComponentSkills.ConvertValue(value, typeof(Rect));
                    if (rect is Rect r) { prop.rectValue = r; return true; }
                    return false;

                case SerializedPropertyType.Bounds:
                    var bounds = ComponentSkills.ConvertValue(value, typeof(Bounds));
                    if (bounds is Bounds b) { prop.boundsValue = b; return true; }
                    return false;

                case SerializedPropertyType.Vector2Int:
                    var v2i = ComponentSkills.ConvertValue(value, typeof(Vector2Int));
                    if (v2i is Vector2Int vec2i) { prop.vector2IntValue = vec2i; return true; }
                    return false;

                case SerializedPropertyType.Vector3Int:
                    var v3i = ComponentSkills.ConvertValue(value, typeof(Vector3Int));
                    if (v3i is Vector3Int vec3i) { prop.vector3IntValue = vec3i; return true; }
                    return false;

                case SerializedPropertyType.LayerMask:
                    if (int.TryParse(value, out var mask)) { prop.intValue = mask; return true; }
                    var layer = LayerMask.NameToLayer(value);
                    if (layer >= 0) { prop.intValue = 1 << layer; return true; }
                    return false;

                default:
                    typeSupported = false;
                    return false;
            }
        }

        #endregion
    }
}

// Producer:Betsy
