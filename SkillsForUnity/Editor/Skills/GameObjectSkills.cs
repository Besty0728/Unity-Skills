using UnityEngine;
using UnityEditor;
using UnityEditorInternal;
using System;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Unified GameObject skill (<c>gameobject</c>): create, find, inspect, transform, parent, toggle,
    /// layer, tag, rename, duplicate, reorder, and delete scene GameObjects (single or atomic <c>items</c> batch).
    /// Supports locating targets by entityId, legacy instanceId, hierarchy path, or name (with '/' path resolution).
    /// </summary>
    public static class GameObjectSkills
    {
        private const string TargetNameNote = "Exact name first (case-insensitive; a name containing '/' is also tried as a hierarchy path; with duplicates the pick is reported in resolutionNotes), else a unique whole-word or substring match; an ambiguous match is an error.";
        private const string TargetPathNote = "Hierarchy path 'Parent/Child' (case-insensitive, scene-name prefix optional). Lookup order entityId > instanceId > path > name; a missed path falls back to name.";
        private const string BatchItemsNote = "JSON array of per-action item objects (all-or-nothing atomic batch). When supplied, top-level single-target fields are ignored.";

        private static readonly string[] ValidActions =
        {
            "create", "find", "get_info", "set_transform", "set_parent", "set_active",
            "set_layer", "set_tag", "rename", "duplicate", "set_sibling_index", "delete"
        };

        private static readonly string[] SpaceValues = { "local", "world" };

        [UnitySkill("gameobject",
            "Manage scene GameObjects via action (create, find, get_info, set_transform, set_parent, set_active, set_layer, set_tag, rename, duplicate, set_sibling_index, delete). Locates targets by entityId > instanceId > path > name (name with '/' resolves as hierarchy path). All write actions accept an atomic items JSON array for batching.",
            Category = SkillCategory.GameObject,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "gameobject", "hierarchy", "transform", "primitive", "scene", "batch" },
            Outputs = new[] { "name", "entityId", "instanceId", "path" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create an empty GameObject or a primitive (Cube, Sphere, Capsule, Cylinder, Plane, Quad). Supports atomic items batches where later items may parent to earlier ones. x/y/z and rotX/Y/Z are local unless space='world' (applied after parenting). Scale is always localScale.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "primitiveType", "x", "y", "z", "parentName", "parentInstanceId", "parentPath", "parentEntityId", "rotX", "rotY", "rotZ", "scaleX", "scaleY", "scaleZ", "space", "items" },
            RequiredParams = new[] { "name" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "parent", "parentPath", "position", "localPosition", "rotation", "scale" })]
        [SkillAction("find",
            "Find GameObjects by name/regex, tag, layer, or component across all loaded scenes (inactive included, except Unity tag lookup).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "useRegex", "tag", "layer", "component", "limit" },
            Outputs = new[] { "count", "totalMatched", "truncated", "objects" })]
        [SkillAction("get_info",
            "Get detailed info about a GameObject (transform, tag, layer, active state, parent, children, components).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "tag", "layer", "isActive", "position", "rotation", "scale", "parent", "parentPath", "childCount", "children", "components" })]
        [SkillAction("set_transform",
            "Set world/local transform and optional UI RectTransform properties (supports atomic items batch). posX/Y/Z and rotX/Y/Z are world; localPosX/Y/Z wins on shared axes; scaleX/Y/Z is localScale; omitted axes keep current values.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "posX", "posY", "posZ", "rotX", "rotY", "rotZ", "scaleX", "scaleY", "scaleZ", "localPosX", "localPosY", "localPosZ", "anchoredPosX", "anchoredPosY", "anchorMinX", "anchorMinY", "anchorMaxX", "anchorMaxY", "pivotX", "pivotY", "sizeDeltaX", "sizeDeltaY", "width", "height", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "isUI", "position", "localPosition", "rotation", "scale" })]
        [SkillAction("set_parent",
            "Reparent a GameObject (or unparent to scene root when no parent* locator is provided; supports atomic items batch). Target child may be given via shared name/entityId/instanceId/path or child* locators.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "childName", "childInstanceId", "childPath", "childEntityId", "parentName", "parentInstanceId", "parentPath", "parentEntityId", "items" },
            Outputs = new[] { "child", "childEntityId", "parent", "parentEntityId", "parentPath", "newPath", "position", "localPosition" })]
        [SkillAction("set_active",
            "Enable or disable a GameObject (supports atomic items batch).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "active", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "active", "activeInHierarchy" })]
        [SkillAction("set_layer",
            "Set a GameObject's layer by defined layer name, optionally recursively for all descendants (supports atomic items batch).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "layer", "recursive", "items" },
            RequiredParams = new[] { "layer" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "layer" })]
        [SkillAction("set_tag",
            "Set a GameObject's tag to an existing registered Tag Manager tag (supports atomic items batch).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "tag", "items" },
            RequiredParams = new[] { "tag" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "tag" })]
        [SkillAction("rename",
            "Rename a GameObject (supports atomic items batch).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "newName", "items" },
            RequiredParams = new[] { "newName" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "oldName", "newName", "entityId", "instanceId", "path" })]
        [SkillAction("duplicate",
            "Duplicate a GameObject as a sibling named <name>_Copy (supports atomic items batch).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "originalName", "copyName", "copyEntityId", "copyInstanceId", "copyPath", "copyParentPath" })]
        [SkillAction("set_sibling_index",
            "Set a GameObject's sibling index under its parent or scene root, clamped to valid bounds (supports atomic items batch).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "index", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "path", "parent", "previousIndex", "index", "clamped" })]
        [SkillAction("delete",
            "Delete one or more GameObjects (NeverInSemi; supports atomic items batch of locator objects).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "deleted" })]
        public static object GameObject(
            [SkillParam("Action: create, find, get_info, set_transform, set_parent, set_active, set_layer, set_tag, rename, duplicate, set_sibling_index, or delete.")]
            string action,
            // Shared target locators
            [SkillParam(TargetNameNote)] string name = null,
            int instanceId = 0,
            [SkillParam(TargetPathNote)] string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")] string entityId = null,
            // Create params
            [SkillParam("Cube, Sphere, Capsule, Cylinder, Plane or Quad (case-insensitive); omit, or pass Empty/None, for an empty GameObject.")]
            string primitiveType = null,
            [SkillParam("Create position X, local to parent unless space='world' (world when unparented).")]
            float x = 0,
            [SkillParam("Create position Y, local to parent unless space='world'.")]
            float y = 0,
            [SkillParam("Create position Z, local to parent unless space='world'.")]
            float z = 0,
            [SkillParam("Coordinate space of create x/y/z and rotX/Y/Z: 'local' (default) or 'world' (applied after parenting). Scale is always localScale.")]
            string space = "local",
            // Parent & child locators (create / set_parent)
            string parentName = null, int parentInstanceId = 0,
            [SkillParam("Parent hierarchy path, e.g. 'World/Props'. Lookup order: parentEntityId > parentInstanceId > parentPath > parentName; omit all for scene root.")]
            string parentPath = null, string parentEntityId = null,
            string childName = null, int childInstanceId = 0, string childPath = null, string childEntityId = null,
            // Shared create + set_transform rotation / scale (nullable so set_transform keeps omitted axes)
            [SkillParam("rotX/rotY/rotZ: Euler angles in degrees (local unless space='world' on create; world eulerAngles on set_transform).")]
            float? rotX = null, float? rotY = null, float? rotZ = null,
            [SkillParam("scaleX/scaleY/scaleZ: localScale (defaults to 1 on create; omitted axes keep current value on set_transform).")]
            float? scaleX = null, float? scaleY = null, float? scaleZ = null,
            // set_transform world/local/UI params
            [SkillParam("posX/posY/posZ: world position; omitted axes keep their value. localPosX/Y/Z are applied after and win on the same axis.")]
            float? posX = null, float? posY = null, float? posZ = null,
            [SkillParam("localPosX/Y/Z: position relative to the parent, applied after posX/Y/Z so it wins on the same axis.")]
            float? localPosX = null, float? localPosY = null, float? localPosZ = null,
            [SkillParam("RectTransform only (ignored on non-UI objects): anchoredPosition X/Y, the pivot's offset from the anchor reference point.")]
            float? anchoredPosX = null, float? anchoredPosY = null,
            [SkillParam("RectTransform only: anchorMinX/Y and anchorMaxX/Y are 0-1 fractions of the parent rect.")]
            float? anchorMinX = null, float? anchorMinY = null,
            float? anchorMaxX = null, float? anchorMaxY = null,
            [SkillParam("RectTransform only: pivotX/Y are 0-1 fractions of the object's own rect (0.5 = centre).")]
            float? pivotX = null, float? pivotY = null,
            [SkillParam("RectTransform only: sizeDeltaX/Y = size relative to the distance between the anchors.")]
            float? sizeDeltaX = null, float? sizeDeltaY = null,
            [SkillParam("RectTransform only: width/height set the rect size for the current anchors, applied after sizeDeltaX/Y.")]
            float? width = null, float? height = null,
            // find / set_tag / set_layer / set_active / rename / set_sibling_index params
            bool useRegex = false,
            [SkillParam("Registered tag name; an unknown tag is rejected. On find, Unity's tag lookup skips inactive objects.")]
            string tag = null,
            [SkillParam("Defined layer name as in Tags & Layers (not an integer index); an unknown layer is rejected.")]
            string layer = null,
            [SkillParam("Component type name (as in component:add); an unknown type is rejected.")]
            string component = null,
            [SkillParam("Max objects returned by find (default 50). truncated=true + totalMatched report any cut.")]
            int limit = 50,
            bool active = true,
            bool recursive = false,
            string newName = null,
            int index = 0,
            // Batch payload
            [SkillParam(BatchItemsNote)]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            bool hasItems = !string.IsNullOrEmpty(items);
            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    if (hasItems) return GameObjectCreateBatch(items);
                    if (Validate.Required(name, "name") is object createNameErr) return createNameErr;
                    return GameObjectCreate(name, primitiveType, x, y, z,
                        parentName, parentInstanceId, parentPath, parentEntityId,
                        rotX ?? 0f, rotY ?? 0f, rotZ ?? 0f,
                        scaleX ?? 1f, scaleY ?? 1f, scaleZ ?? 1f, space);

                case "find":
                    return GameObjectFind(name, useRegex, tag, layer, component, limit);

                case "get_info":
                    return GameObjectGetInfo(name, instanceId, path, entityId);

                case "set_transform":
                    return hasItems
                        ? GameObjectSetTransformBatch(items)
                        : GameObjectSetTransform(name, instanceId, path,
                            posX, posY, posZ, rotX, rotY, rotZ, scaleX, scaleY, scaleZ,
                            localPosX, localPosY, localPosZ,
                            anchoredPosX, anchoredPosY, anchorMinX, anchorMinY, anchorMaxX, anchorMaxY,
                            pivotX, pivotY, sizeDeltaX, sizeDeltaY, width, height, entityId);

                case "set_parent":
                    if (hasItems) return GameObjectSetParentBatch(items);
                    var (cName, cInstanceId, cPath, cEntityId) = ResolveChildLocator(
                        childName, childInstanceId, childPath, childEntityId,
                        name, instanceId, path, entityId);
                    return GameObjectSetParent(cName, cInstanceId, cPath,
                        parentName, parentInstanceId, parentPath, cEntityId, parentEntityId);

                case "set_active":
                    return hasItems
                        ? GameObjectSetActiveBatch(items)
                        : GameObjectSetActive(name, instanceId, path, active, entityId);

                case "set_layer":
                    return hasItems
                        ? GameObjectSetLayerBatch(items)
                        : GameObjectSetLayer(name, instanceId, path, layer, recursive, entityId);

                case "set_tag":
                    return hasItems
                        ? GameObjectSetTagBatch(items)
                        : GameObjectSetTag(name, instanceId, path, tag, entityId);

                case "rename":
                    return hasItems
                        ? GameObjectRenameBatch(items)
                        : GameObjectRename(name, instanceId, path, newName, entityId);

                case "duplicate":
                    return hasItems
                        ? GameObjectDuplicateBatch(items)
                        : GameObjectDuplicate(name, instanceId, path, entityId);

                case "set_sibling_index":
                    return hasItems
                        ? GameObjectSetSiblingIndexBatch(items)
                        : GameObjectSetSiblingIndex(name, instanceId, path, index, entityId);

                case "delete":
                    return hasItems
                        ? GameObjectDeleteBatch(items)
                        : GameObjectDelete(name, instanceId, path, entityId);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        // ============================================================
        // Action implementations (internal / non-skill C# helpers)
        // ============================================================

        public static object GameObjectCreateBatch(string items)
        {
            var created = new CreatedInCall();
            return BatchExecutor.Execute<BatchCreateItem>(items, item =>
            {
                if (Validate.Required(item.name, "name") is object nameErr)
                    return nameErr;
                // Everything that can reject the item runs before its object exists, so a failed item never leaves an orphan.
                if (!TryParseSpace(item.space, out var worldSpace))
                    return SkillParamUtil.InvalidValueError(item.space, "space", SpaceValues, item.name);
                if (!TryResolvePrimitive(item.primitiveType, out var primitive, out var primitiveError))
                    return new { error = primitiveError, parameter = "primitiveType", target = item.name };

                var (parentGo, parentError) = ResolveParent(item.parentName, item.parentInstanceId, item.parentPath, item.parentEntityId, created);
                if (parentError != null)
                    return ParentItemError(parentError, item.name);

                var go = CreateConfigured(item.name, primitive, parentGo, worldSpace,
                    new Vector3(item.x, item.y, item.z),
                    new Vector3(item.rotX, item.rotY, item.rotZ),
                    new Vector3(item.scaleX, item.scaleY, item.scaleZ),
                    "Batch Create " + item.name);
                created.Add(go);
                return DescribeCreated(go);
            }, item => item.name, atomic: true);
        }

        private class BatchCreateItem
        {
            public string name { get; set; }
            public string primitiveType { get; set; }
            public float x { get; set; }
            public float y { get; set; }
            public float z { get; set; }
            public float rotX { get; set; }
            public float rotY { get; set; }
            public float rotZ { get; set; }
            public float scaleX { get; set; } = 1;
            public float scaleY { get; set; } = 1;
            public float scaleZ { get; set; } = 1;
            public string space { get; set; }
            public string parentName { get; set; }
            public string parentEntityId { get; set; }
            public int parentInstanceId { get; set; }
            public string parentPath { get; set; }
        }

        public static object GameObjectCreate(string name,
            string primitiveType = null,
            float x = 0, float y = 0, float z = 0,
            string parentName = null, int parentInstanceId = 0,
            string parentPath = null, string parentEntityId = null,
            float rotX = 0, float rotY = 0, float rotZ = 0,
            float scaleX = 1, float scaleY = 1, float scaleZ = 1,
            string space = "local")
        {
            if (!TryParseSpace(space, out var worldSpace))
                return SkillParamUtil.InvalidValueError(space, "space", SpaceValues);

            // Resolve the parent object first, so a bad parent path fails before the object is created.
            var (parentGo, parentErr) = ResolveParent(parentName, parentInstanceId, parentPath, parentEntityId, null);
            if (parentErr != null) return parentErr;

            if (!TryResolvePrimitive(primitiveType, out var primitive, out var primitiveError))
                return new { error = primitiveError };

            var go = CreateConfigured(name, primitive, parentGo, worldSpace,
                new Vector3(x, y, z), new Vector3(rotX, rotY, rotZ), new Vector3(scaleX, scaleY, scaleZ), "Create " + name);
            return DescribeCreated(go);
        }

        private static bool TryParseSpace(string space, out bool worldSpace)
        {
            worldSpace = false;
            if (string.IsNullOrEmpty(space) || space.Equals("local", StringComparison.OrdinalIgnoreCase))
                return true;
            worldSpace = space.Equals("world", StringComparison.OrdinalIgnoreCase);
            return worldSpace;
        }

        /// <summary>"Empty", "None", "" or null mean an empty GameObject (null primitive); anything else must name a PrimitiveType.</summary>
        private static bool TryResolvePrimitive(string primitiveType, out PrimitiveType? primitive, out string error)
        {
            primitive = null;
            error = null;
            if (string.IsNullOrEmpty(primitiveType) ||
                primitiveType.Equals("Empty", StringComparison.OrdinalIgnoreCase) ||
                primitiveType.Equals("None", StringComparison.OrdinalIgnoreCase))
                return true;

            if (Enum.TryParse<PrimitiveType>(primitiveType, true, out var parsed))
            {
                primitive = parsed;
                return true;
            }

            error = $"Unknown primitive type: {primitiveType}. Use: Cube, Sphere, Capsule, Cylinder, Plane, Quad, or Empty/None for empty object";
            return false;
        }

        /// <summary>
        /// Creates, parents and places one GameObject, then registers it with Undo, the workflow and the finder cache.
        /// Local space writes localPosition/localEulerAngles; world space writes position/eulerAngles after parenting,
        /// so the parent's transform can't shift the requested world values. Scale is always localScale.
        /// </summary>
        private static GameObject CreateConfigured(string name, PrimitiveType? primitive, GameObject parent, bool worldSpace,
            Vector3 position, Vector3 eulerAngles, Vector3 scale, string undoName)
        {
            GameObject go;
            if (primitive.HasValue)
            {
                go = UnityEngine.GameObject.CreatePrimitive(primitive.Value);
                go.name = name;
            }
            else
            {
                go = new GameObject(name);
            }

            var t = go.transform;
            if (parent != null)
                t.SetParent(parent.transform, false);

            if (worldSpace)
            {
                t.position = position;
                t.eulerAngles = eulerAngles;
            }
            else
            {
                t.localPosition = position;
                t.localEulerAngles = eulerAngles;
            }
            t.localScale = scale;

            Undo.RegisterCreatedObjectUndo(go, undoName);
            // The canonical enum name, not the caller's spelling: redo rebuilds the primitive with a case-sensitive parse.
            WorkflowManager.SnapshotCreatedGameObject(go, primitive?.ToString());
            GameObjectFinder.RegisterCreated(go);
            return go;
        }

        /// <summary>The created object's state read back from its Transform, with the same keys and spaces as gameobject:get_info.</summary>
        private static object DescribeCreated(GameObject go)
        {
            var t = go.transform;
            var parent = t.parent;
            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go),
                parent = parent != null ? parent.name : "(root)",
                parentPath = parent != null ? GameObjectFinder.GetPath(parent.gameObject) : null,
                position = new { x = t.position.x, y = t.position.y, z = t.position.z },
                localPosition = new { x = t.localPosition.x, y = t.localPosition.y, z = t.localPosition.z },
                rotation = new { x = t.eulerAngles.x, y = t.eulerAngles.y, z = t.eulerAngles.z },
                scale = new { x = t.localScale.x, y = t.localScale.y, z = t.localScale.z }
            };
        }

        /// <summary>
        /// Resolves a create's parent before anything exists. With <paramref name="created"/> (a batch), objects made by
        /// earlier items win: parentPath is matched against their paths, then the scene; parentName against their names
        /// (latest first), then the scene. entityId/instanceId are exact and go straight to the finder.
        /// </summary>
        private static (GameObject parent, object error) ResolveParent(string parentName, int parentInstanceId, string parentPath,
            string parentEntityId, CreatedInCall created)
        {
            if (string.IsNullOrEmpty(parentEntityId) && string.IsNullOrEmpty(parentName) &&
                parentInstanceId == 0 && string.IsNullOrEmpty(parentPath))
                return (null, null);

            if (created != null && string.IsNullOrEmpty(parentEntityId) && parentInstanceId == 0)
            {
                if (!string.IsNullOrEmpty(parentPath))
                {
                    var byPath = created.FindByPath(parentPath);
                    if (byPath != null)
                        return (byPath, null);
                    if (GameObjectFinder.FindByPath(parentPath) != null)
                        return GameObjectFinder.FindOrError(path: parentPath);
                }

                if (!string.IsNullOrEmpty(parentName))
                {
                    var byName = created.FindByName(parentName);
                    if (byName != null)
                    {
                        if (!string.IsNullOrEmpty(parentPath))
                            GameObjectFinder.AddResolutionNote($"path '{parentPath}' not found; resolved by name '{parentName}' instead (path: {GameObjectFinder.GetPath(byName)})");
                        return (byName, null);
                    }
                }
            }

            return GameObjectFinder.FindOrError(parentName, parentInstanceId, parentPath, entityId: parentEntityId);
        }

        /// <summary>A batch item's parent failure, keeping the finder's code and candidates so the item says what to fix.</summary>
        private static object ParentItemError(object finderError, string target)
        {
            SkillResultHelper.TryGetMemberValue(finderError, "error", out var message);
            SkillResultHelper.TryGetMemberValue(finderError, "errorCode", out var errorCode);
            SkillResultHelper.TryGetMemberValue(finderError, "suggestions", out var suggestions);
            SkillResultHelper.TryGetMemberValue(finderError, "candidates", out var candidates);
            return new
            {
                error = $"Parent of '{target}' could not be resolved: {message}",
                errorCode,
                parameter = "parent",
                target,
                suggestions,
                candidates
            };
        }

        /// <summary>
        /// Objects made by earlier items of the current create call. A later item's parentPath / parentName resolves here
        /// before the scene (the latest matching item wins), so one batch can build a hierarchy top-down; the planner
        /// predicts the same precedence for dryRun.
        /// </summary>
        private sealed class CreatedInCall
        {
            private readonly List<GameObject> _objects = new List<GameObject>();

            public void Add(GameObject go) => _objects.Add(go);

            public GameObject FindByPath(string path)
            {
                var wanted = GameObjectFinder.NormalizePathKey(path);
                if (wanted == null)
                    return null;

                for (int i = _objects.Count - 1; i >= 0; i--)
                {
                    var go = _objects[i];
                    if (go == null)
                        continue;
                    var actual = GameObjectFinder.GetPath(go);
                    if (actual.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
                        (go.scene.name + "/" + actual).Equals(wanted, StringComparison.OrdinalIgnoreCase))
                        return go;
                }
                return null;
            }

            public GameObject FindByName(string name)
            {
                GameObject match = null;
                int count = 0;
                for (int i = _objects.Count - 1; i >= 0; i--)
                {
                    var go = _objects[i];
                    if (go == null || !go.name.Equals(name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    count++;
                    if (match == null)
                        match = go;
                }

                if (match == null)
                    return null;
                if (!string.Equals(match.name, name, StringComparison.Ordinal))
                    GameObjectFinder.AddResolutionNote($"parent name '{name}' matched '{match.name}' case-insensitively (created earlier in this call, path: {GameObjectFinder.GetPath(match)})");
                if (count > 1)
                    GameObjectFinder.AddResolutionNote($"parent name '{name}' matches {count} objects created earlier in this call; used the latest (path: {GameObjectFinder.GetPath(match)})");
                return match;
            }
        }

        public static object GameObjectRename(string name = null, int instanceId = 0, string path = null, string newName = null, string entityId = null)
        {
            if (Validate.Required(newName, "newName") is object err) return err;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var oldName = go.name;
            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Rename GameObject");
            go.name = newName;

            return new
            {
                success = true,
                oldName,
                newName = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go)
            };
        }

        public static object GameObjectRenameBatch(string items)
        {
            return BatchExecutor.Execute<BatchRenameItem>(items, item =>
            {
                if (string.IsNullOrEmpty(item.newName))
                    return new { error = "newName is required" };

                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var oldName = go.name;
                WorkflowManager.SnapshotObject(go);
                Undo.RecordObject(go, "Batch Rename " + go.name);
                go.name = item.newName;

                return new
                {
                    success = true,
                    oldName,
                    newName = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    path = GameObjectFinder.GetPath(go)
                };
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchRenameItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string newName { get; set; }
        }

        public static object GameObjectDelete(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var deletedName = go.name;
            if (!WorkflowManager.DeleteSceneObject(go))
                return new { error = $"Failed to capture and delete: {deletedName}" };
            return new { success = true, deleted = deletedName };
        }

        public static object GameObjectDeleteBatch(string items)
        {
            if (Validate.RequiredJsonArray(items, "items") is object err) return err;

            try
            {
                var normalizedItems = NormalizeDeleteBatchItems(items);
                return BatchExecutor.Execute<BatchDeleteItem>(normalizedItems, item =>
                {
                    var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                    if (error != null)
                        return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                    var deletedName = go.name;
                    if (!WorkflowManager.DeleteSceneObject(go))
                        return new { error = "Failed to capture and delete object" };
                    return new { target = deletedName, deleted = deletedName, success = true };
                }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to parse items JSON: {ex.Message}" };
            }
        }

        private static string NormalizeDeleteBatchItems(string items)
        {
            var tokens = JArray.Parse(items);
            var normalized = tokens.Select(token =>
            {
                if (token.Type == JTokenType.String)
                    return new BatchDeleteItem { name = token.ToObject<string>() };

                return token.ToObject<BatchDeleteItem>();
            }).ToList();

            return Newtonsoft.Json.JsonConvert.SerializeObject(normalized);
        }

        private class BatchDeleteItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
        }

        public static object GameObjectFind(
            string name = null,
            bool useRegex = false,
            string tag = null,
            string layer = null,
            string component = null,
            int limit = 50)
        {
            // A tag that isn't registered in TagManager makes GameObject.FindGameObjectsWithTag throw
            // UnityException, so this must be rejected at the entry point rather than letting that call
            // become an unhandled exception.
            if (!string.IsNullOrEmpty(tag) && !SkillsCommon.IsTagDefined(tag))
                return SkillParamUtil.InvalidValueError(tag, "tag", InternalEditorUtility.tags);

            // Same reasoning for layer/component: silently skipping an unresolvable filter would
            // return every object as if it matched instead of rejecting the invalid filter.
            if (!string.IsNullOrEmpty(layer) && LayerMask.NameToLayer(layer) < 0)
            {
                var layerError = JObject.FromObject(SkillParamUtil.InvalidValueError(layer, "layer", SkillsCommon.DefinedLayerNames()));
                layerError["retryStrategy"] = SkillErrorResponse.RetryFixAndRetry;
                return layerError;
            }

            Type compType = null;
            if (!string.IsNullOrEmpty(component))
            {
                compType = ComponentSkills.FindComponentType(component);
                if (compType == null)
                {
                    var similarTypes = ComponentSkills.GetSimilarTypes(component);
                    var fixes = new List<object>();
                    if (similarTypes.Length > 0)
                        fixes.Add(new { action = "fix_param", args = new { component = similarTypes[0] }, reason = "Closest loaded component type." });
                    fixes.Add(new { action = "fix_param", skill = "script", args = new { action = "analyze" }, reason = "A script class can only be used as a filter after it compiles." });
                    return new
                    {
                        error = $"Invalid value '{component}' for parameter 'component': no loaded Component type has that name.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "component",
                        similarTypes,
                        suggestedFixes = fixes.ToArray(),
                    };
                }
            }

            System.Text.RegularExpressions.Regex regex = null;
            if (!string.IsNullOrEmpty(name) && useRegex)
            {
                try
                {
                    regex = new System.Text.RegularExpressions.Regex(name, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
                }
                catch (ArgumentException ex)
                {
                    return new
                    {
                        error = $"Invalid value '{name}' for parameter 'name': not a valid .NET regular expression ({ex.Message}).",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "name",
                        suggestedFixes = new object[] { new { action = "fix_param", args = new { useRegex = false }, reason = "Search for the literal text instead." } },
                    };
                }
            }

            // If a tag is given, narrow the scope first with FindGameObjectsWithTag (faster); filtering continues below regardless.
            IEnumerable<GameObject> results;
            if (!string.IsNullOrEmpty(tag))
                results = UnityEngine.GameObject.FindGameObjectsWithTag(tag);
            else
                results = GameObjectFinder.GetSceneObjects();

            // Filter by name (regex or contains).
            if (!string.IsNullOrEmpty(name))
            {
                results = useRegex
                    ? results.Where(go => regex.IsMatch(go.name))
                    : results.Where(go => go.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            // Re-check the tag again, in case the earlier path took the fallback branch.
            if (!string.IsNullOrEmpty(tag))
                results = results.Where(go => go.CompareTag(tag));

            if (!string.IsNullOrEmpty(layer))
            {
                int layerId = LayerMask.NameToLayer(layer);
                results = results.Where(go => go.layer == layerId);
            }

            // Filter by component type.
            if (compType != null)
                results = results.Where(go => go.GetComponent(compType) != null);

            List<GameObject> materialized;
            int total;
            try
            {
                materialized = TakeWithTotal(results, limit, out total);
            }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
            {
                return new
                {
                    error = $"Invalid value '{name}' for parameter 'name': regular expression timed out after 1 s; simplify the pattern.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    parameter = "name",
                };
            }

            var list = materialized.Select(go => new
            {
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetCachedPath(go),
                tag = go.tag,
                layer = LayerMask.LayerToName(go.layer),
                position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z }
            }).ToArray();

            return new { count = list.Length, totalMatched = total, truncated = total > list.Length, objects = list };
        }

        // Keeps the first `limit` matches and counts the rest, so a find reports its cut instead of hiding it.
        internal static List<GameObject> TakeWithTotal(IEnumerable<GameObject> matches, int limit, out int total)
        {
            var page = new List<GameObject>();
            total = 0;
            foreach (var go in matches)
            {
                if (total < limit)
                    page.Add(go);
                total++;
            }
            return page;
        }

        public static object GameObjectSetTransform(
            string name = null, int instanceId = 0, string path = null,
            float? posX = null, float? posY = null, float? posZ = null,
            float? rotX = null, float? rotY = null, float? rotZ = null,
            float? scaleX = null, float? scaleY = null, float? scaleZ = null,
            float? localPosX = null, float? localPosY = null, float? localPosZ = null,
            float? anchoredPosX = null, float? anchoredPosY = null,
            float? anchorMinX = null, float? anchorMinY = null,
            float? anchorMaxX = null, float? anchorMaxY = null,
            float? pivotX = null, float? pivotY = null,
            float? sizeDeltaX = null, float? sizeDeltaY = null,
            float? width = null, float? height = null,
            string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            WorkflowManager.SnapshotObject(go.transform);
            Undo.RecordObject(go.transform, "Set Transform");

            var rt = go.GetComponent<RectTransform>();
            bool isUI = rt != null;

            if (TryMergeVector3(posX, posY, posZ, go.transform.position, out var newPos))
                go.transform.position = newPos;
            if (TryMergeVector3(localPosX, localPosY, localPosZ, go.transform.localPosition, out var newLocalPos))
                go.transform.localPosition = newLocalPos;
            if (TryMergeVector3(rotX, rotY, rotZ, go.transform.eulerAngles, out var newRot))
                go.transform.eulerAngles = newRot;
            if (TryMergeVector3(scaleX, scaleY, scaleZ, go.transform.localScale, out var newScale))
                go.transform.localScale = newScale;

            // RectTransform-specific properties.
            if (isUI)
            {
                if (TryMergeVector2(anchoredPosX, anchoredPosY, rt.anchoredPosition, out var newAnchoredPos))
                    rt.anchoredPosition = newAnchoredPos;
                if (TryMergeVector2(anchorMinX, anchorMinY, rt.anchorMin, out var newAnchorMin))
                    rt.anchorMin = newAnchorMin;
                if (TryMergeVector2(anchorMaxX, anchorMaxY, rt.anchorMax, out var newAnchorMax))
                    rt.anchorMax = newAnchorMax;
                if (TryMergeVector2(pivotX, pivotY, rt.pivot, out var newPivot))
                    rt.pivot = newPivot;
                if (TryMergeVector2(sizeDeltaX, sizeDeltaY, rt.sizeDelta, out var newSizeDelta))
                    rt.sizeDelta = newSizeDelta;

                // width/height are convenience shorthand for sizeDelta.
                if (width.HasValue || height.HasValue)
                {
                    rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width ?? rt.rect.width);
                    rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height ?? rt.rect.height);
                }

                EditorUtility.SetDirty(rt);

                return new
                {
                    success = true,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    isUI = true,
                    anchoredPosition = new { x = rt.anchoredPosition.x, y = rt.anchoredPosition.y },
                    anchorMin = new { x = rt.anchorMin.x, y = rt.anchorMin.y },
                    anchorMax = new { x = rt.anchorMax.x, y = rt.anchorMax.y },
                    pivot = new { x = rt.pivot.x, y = rt.pivot.y },
                    sizeDelta = new { x = rt.sizeDelta.x, y = rt.sizeDelta.y },
                    rect = new { width = rt.rect.width, height = rt.rect.height },
                    localPosition = new { x = go.transform.localPosition.x, y = go.transform.localPosition.y, z = go.transform.localPosition.z },
                    position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                    rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                    scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z }
                };
            }

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                isUI = false,
                position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                localPosition = new { x = go.transform.localPosition.x, y = go.transform.localPosition.y, z = go.transform.localPosition.z },
                rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z }
            };
        }

        public static object GameObjectSetTransformBatch(string items)
        {
            return BatchExecutor.Execute<BatchTransformItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                WorkflowManager.SnapshotObject(go.transform);
                Undo.RecordObject(go.transform, "Batch Set Transform");

                var rt = go.GetComponent<RectTransform>();
                bool isUI = rt != null;

                if (TryMergeVector3(item.posX, item.posY, item.posZ, go.transform.position, out var newPos))
                    go.transform.position = newPos;
                if (TryMergeVector3(item.localPosX, item.localPosY, item.localPosZ, go.transform.localPosition, out var newLocalPos))
                    go.transform.localPosition = newLocalPos;
                if (TryMergeVector3(item.rotX, item.rotY, item.rotZ, go.transform.eulerAngles, out var newRot))
                    go.transform.eulerAngles = newRot;
                if (TryMergeVector3(item.scaleX, item.scaleY, item.scaleZ, go.transform.localScale, out var newScale))
                    go.transform.localScale = newScale;

                if (isUI)
                {
                    if (TryMergeVector2(item.anchoredPosX, item.anchoredPosY, rt.anchoredPosition, out var newAnchoredPos))
                        rt.anchoredPosition = newAnchoredPos;
                    if (TryMergeVector2(item.anchorMinX, item.anchorMinY, rt.anchorMin, out var newAnchorMin))
                        rt.anchorMin = newAnchorMin;
                    if (TryMergeVector2(item.anchorMaxX, item.anchorMaxY, rt.anchorMax, out var newAnchorMax))
                        rt.anchorMax = newAnchorMax;
                    if (TryMergeVector2(item.pivotX, item.pivotY, rt.pivot, out var newPivot))
                        rt.pivot = newPivot;
                    if (TryMergeVector2(item.sizeDeltaX, item.sizeDeltaY, rt.sizeDelta, out var newSizeDelta))
                        rt.sizeDelta = newSizeDelta;
                    if (item.width.HasValue)
                        rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, item.width.Value);
                    if (item.height.HasValue)
                        rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, item.height.Value);

                    EditorUtility.SetDirty(rt);

                    // Echo back every field this call can write, matching set_transform's two response shapes.
                    // pos is kept alongside position (world) for existing callers.
                    return new
                    {
                        success = true,
                        name = go.name,
                        entityId = UnityObjectIdUtility.GetEntityId(go),
                        instanceId = UnityObjectIdUtility.GetObjectId(go),
                        isUI = true,
                        position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                        pos = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                        localPosition = new { x = go.transform.localPosition.x, y = go.transform.localPosition.y, z = go.transform.localPosition.z },
                        rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                        scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z },
                        anchoredPosition = new { x = rt.anchoredPosition.x, y = rt.anchoredPosition.y },
                        anchorMin = new { x = rt.anchorMin.x, y = rt.anchorMin.y },
                        anchorMax = new { x = rt.anchorMax.x, y = rt.anchorMax.y },
                        pivot = new { x = rt.pivot.x, y = rt.pivot.y },
                        sizeDelta = new { x = rt.sizeDelta.x, y = rt.sizeDelta.y },
                        rect = new { width = rt.rect.width, height = rt.rect.height }
                    };
                }

                return new
                {
                    success = true,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    isUI = false,
                    position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                    pos = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                    localPosition = new { x = go.transform.localPosition.x, y = go.transform.localPosition.y, z = go.transform.localPosition.z },
                    rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                    scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z }
                };
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchTransformItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }

            // World transform
            public float? posX { get; set; }
            public float? posY { get; set; }
            public float? posZ { get; set; }
            public float? rotX { get; set; }
            public float? rotY { get; set; }
            public float? rotZ { get; set; }
            public float? scaleX { get; set; }
            public float? scaleY { get; set; }
            public float? scaleZ { get; set; }

            // Local transform
            public float? localPosX { get; set; }
            public float? localPosY { get; set; }
            public float? localPosZ { get; set; }

            // RectTransform (UI)
            public float? anchoredPosX { get; set; }
            public float? anchoredPosY { get; set; }
            public float? anchorMinX { get; set; }
            public float? anchorMinY { get; set; }
            public float? anchorMaxX { get; set; }
            public float? anchorMaxY { get; set; }
            public float? pivotX { get; set; }
            public float? pivotY { get; set; }
            public float? sizeDeltaX { get; set; }
            public float? sizeDeltaY { get; set; }
            public float? width { get; set; }
            public float? height { get; set; }
        }

        private static bool TryMergeVector3(float? x, float? y, float? z, Vector3 current, out Vector3 result)
        {
            if (!x.HasValue && !y.HasValue && !z.HasValue) { result = current; return false; }
            result = new Vector3(x ?? current.x, y ?? current.y, z ?? current.z);
            return true;
        }

        private static bool TryMergeVector2(float? x, float? y, Vector2 current, out Vector2 result)
        {
            if (!x.HasValue && !y.HasValue) { result = current; return false; }
            result = new Vector2(x ?? current.x, y ?? current.y);
            return true;
        }

        public static object GameObjectDuplicate(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var copy = UnityEngine.Object.Instantiate(go, go.transform.parent);
            copy.name = go.name + "_Copy";
            Undo.RegisterCreatedObjectUndo(copy, "Duplicate " + go.name);
            WorkflowManager.SnapshotObject(copy, SnapshotType.Created);
            GameObjectFinder.RegisterCreated(copy);

            return DescribeCopy(go, copy);
        }

        /// <summary>The copy's identity read back from the new object, including where it landed in the hierarchy.</summary>
        private static object DescribeCopy(GameObject original, GameObject copy)
        {
            return new
            {
                success = true,
                originalName = original.name,
                copyName = copy.name,
                copyEntityId = UnityObjectIdUtility.GetEntityId(copy),
                copyInstanceId = UnityObjectIdUtility.GetObjectId(copy),
                copyPath = GameObjectFinder.GetPath(copy),
                copyParentPath = copy.transform.parent != null ? GameObjectFinder.GetPath(copy.transform.parent.gameObject) : null
            };
        }

        public static object GameObjectDuplicateBatch(string items)
        {
            return BatchExecutor.Execute<BatchDuplicateItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var copy = UnityEngine.Object.Instantiate(go, go.transform.parent);
                copy.name = go.name + "_Copy";
                Undo.RegisterCreatedObjectUndo(copy, "Batch Duplicate " + go.name);
                WorkflowManager.SnapshotObject(copy, SnapshotType.Created);
                GameObjectFinder.RegisterCreated(copy);

                return DescribeCopy(go, copy);
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchDuplicateItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
        }

        private static (string name, int instanceId, string path, string entityId) ResolveChildLocator(
            string childName, int childInstanceId, string childPath, string childEntityId,
            string fallbackName, int fallbackInstanceId, string fallbackPath, string fallbackEntityId)
        {
            bool hasChild = !string.IsNullOrEmpty(childEntityId) || childInstanceId != 0 ||
                            !string.IsNullOrEmpty(childPath) || !string.IsNullOrEmpty(childName);
            return hasChild
                ? (childName, childInstanceId, childPath, childEntityId)
                : (fallbackName, fallbackInstanceId, fallbackPath, fallbackEntityId);
        }

        public static object GameObjectSetParent(string childName = null, int childInstanceId = 0, string childPath = null,
            string parentName = null, int parentInstanceId = 0, string parentPath = null,
            string childEntityId = null, string parentEntityId = null)
        {
            var (child, childError) = GameObjectFinder.FindOrError(childName, childInstanceId, childPath, entityId: childEntityId);
            if (childError != null) return childError;

            GameObject parentGo = null;
            Transform parent = null;
            if (!string.IsNullOrEmpty(parentEntityId) || !string.IsNullOrEmpty(parentName) || parentInstanceId != 0 || !string.IsNullOrEmpty(parentPath))
            {
                var (foundParentGo, parentError) = GameObjectFinder.FindOrError(parentName, parentInstanceId, parentPath, entityId: parentEntityId);
                if (parentError != null) return parentError;
                parentGo = foundParentGo;
                parent = parentGo.transform;
            }

            if (TryBlockedByPrefabStructure(child, parentGo, out var prefabError))
                return prefabError;

            WorkflowManager.SnapshotObject(child.transform);
            Undo.SetTransformParent(child.transform, parent, "Set Parent");

            if (!ReferenceEquals(child.transform.parent, parent))
                return ReparentRefusedError(child, parent);

            var t = child.transform;
            return new
            {
                success = true,
                child = child.name,
                childEntityId = UnityObjectIdUtility.GetEntityId(child),
                parent = t.parent != null ? t.parent.name : "(root)",
                parentEntityId = t.parent != null ? UnityObjectIdUtility.GetEntityId(t.parent.gameObject) : null,
                parentPath = t.parent != null ? GameObjectFinder.GetPath(t.parent.gameObject) : null,
                newPath = GameObjectFinder.GetPath(child),
                position = new { x = t.position.x, y = t.position.y, z = t.position.z },
                localPosition = new { x = t.localPosition.x, y = t.localPosition.y, z = t.localPosition.z },
            };
        }

        /// <summary>
        /// Reparenting an existing (prefab-sourced) child of a Prefab instance to a destination
        /// outside that instance isn't a supported override -- Unity's own SetParent refuses it and
        /// logs an error. Checking this before calling SetTransformParent turns that into a clean
        /// structured error instead of an editor LogError plus a silent no-op reported as success:true.
        /// The instance root itself, added overrides, and any reparent that stays inside the same
        /// instance are unaffected.
        /// </summary>
        internal static bool TryBlockedByPrefabStructure(GameObject child, GameObject newParentOrNull, out object error)
        {
            error = null;
            if (!PrefabUtility.IsPartOfPrefabInstance(child))
                return false;

            if (PrefabUtility.IsAddedGameObjectOverride(child))
                return false;

            var childInstanceRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(child);
            if (childInstanceRoot == child)
                return false;

            var targetInstanceRoot = newParentOrNull != null ? PrefabUtility.GetOutermostPrefabInstanceRoot(newParentOrNull) : null;
            if (targetInstanceRoot == childInstanceRoot)
                return false;

            error = new
            {
                error = $"'{child.name}' is a nested part of a Prefab instance and can't be reparented outside it; unpack the instance first.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                parameter = "parent",
                target = child.name,
                suggestedFixes = new object[]
                {
                    new { action = "fix_param", skill = "prefab", args = new { action = "unpack" }, reason = "Unpack the Prefab instance, then reparent freely." }
                }
            };
            return true;
        }

        /// <summary>Defense in depth for any other case Unity refuses a reparent that <see cref="TryBlockedByPrefabStructure"/> didn't predict.</summary>
        private static object ReparentRefusedError(GameObject child, Transform requestedParent)
        {
            var actualParent = child.transform.parent;
            return new
            {
                error = $"'{child.name}' was not reparented: Unity left it under '{(actualParent != null ? actualParent.name : "(root)")}' instead of '{(requestedParent != null ? requestedParent.name : "(root)")}'.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                parameter = "parent",
                target = child.name,
            };
        }

        public static object GameObjectGetInfo(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var componentBuffer = new List<Component>(8);
            go.GetComponents(componentBuffer);
            var components = new List<string>(componentBuffer.Count);
            foreach (var component in componentBuffer)
            {
                if (component != null)
                    components.Add(component.GetType().Name);
            }

            var children = new List<object>(go.transform.childCount);
            foreach (Transform child in go.transform)
            {
                children.Add(new
                {
                    name = child.name,
                    entityId = UnityObjectIdUtility.GetEntityId(child.gameObject),
                    instanceId = UnityObjectIdUtility.GetObjectId(child.gameObject),
                    path = GameObjectFinder.GetCachedPath(child.gameObject)
                });
            }

            return new
            {
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetCachedPath(go),
                tag = go.tag,
                layer = LayerMask.LayerToName(go.layer),
                isActive = go.activeSelf,
                position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z },
                parent = go.transform.parent?.name,
                parentPath = go.transform.parent != null ? GameObjectFinder.GetCachedPath(go.transform.parent.gameObject) : null,
                childCount = go.transform.childCount,
                children,
                components = components.ToArray()
            };
        }

        public static object GameObjectSetSiblingIndex(string name = null, int instanceId = 0, string path = null, int index = 0, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var t = go.transform;
            int siblingCount = t.parent != null ? t.parent.childCount : go.scene.rootCount;
            int previousIndex = t.GetSiblingIndex();
            int clampedIndex = Mathf.Clamp(index, 0, siblingCount - 1);

            WorkflowManager.SnapshotObject(t);
            Undo.SetSiblingIndex(t, clampedIndex, "Set Sibling Index");

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                path = GameObjectFinder.GetPath(go),
                parent = t.parent != null ? t.parent.name : "(scene root)",
                previousIndex,
                index = t.GetSiblingIndex(),
                clamped = clampedIndex != index
            };
        }

        public static object GameObjectSetSiblingIndexBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetSiblingIndexItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var t = go.transform;
                int siblingCount = t.parent != null ? t.parent.childCount : go.scene.rootCount;
                int previousIndex = t.GetSiblingIndex();
                int clampedIndex = Mathf.Clamp(item.index, 0, siblingCount - 1);

                WorkflowManager.SnapshotObject(t);
                Undo.SetSiblingIndex(t, clampedIndex, "Batch Set Sibling Index");

                return new
                {
                    success = true,
                    target = go.name,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    path = GameObjectFinder.GetPath(go),
                    parent = t.parent != null ? t.parent.name : "(scene root)",
                    previousIndex,
                    index = t.GetSiblingIndex(),
                    clamped = clampedIndex != item.index
                };
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchSetSiblingIndexItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public int index { get; set; }
        }

        public static object GameObjectSetActive(string name = null, int instanceId = 0, string path = null, bool active = true, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Set Active");
            go.SetActive(active);

            return new { success = true, name = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), active = go.activeSelf, activeInHierarchy = go.activeInHierarchy };
        }

        public static object GameObjectSetActiveBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetActiveItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                WorkflowManager.SnapshotObject(go);
                Undo.RecordObject(go, "Batch Set Active");
                go.SetActive(item.active);
                return new { target = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), success = true, active = go.activeSelf, activeInHierarchy = go.activeInHierarchy };
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        public class BatchSetActiveItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public bool active { get; set; } = true;
        }

        public static object GameObjectSetLayer(string name = null, int instanceId = 0, string path = null, string layer = null, bool recursive = false, string entityId = null)
        {
            if (Validate.Required(layer, "layer") is object reqErr) return reqErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            int layerId = LayerMask.NameToLayer(layer);
            if (layerId == -1)
            {
                var layerError = JObject.FromObject(SkillParamUtil.InvalidValueError(layer, "layer", SkillsCommon.DefinedLayerNames()));
                layerError["retryStrategy"] = SkillErrorResponse.RetryFixAndRetry;
                return layerError;
            }

            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Set Layer");
            go.layer = layerId;

            int childrenUpdated = 0;
            if (recursive)
            {
                foreach (Transform child in go.GetComponentsInChildren<Transform>(true))
                {
                    if (child.gameObject == go) continue;
                    WorkflowManager.SnapshotObject(child.gameObject);
                    Undo.RecordObject(child.gameObject, "Set Layer Recursive");
                    child.gameObject.layer = layerId;
                    childrenUpdated++;
                }
            }

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["name"] = go.name,
                ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                ["layer"] = LayerMask.LayerToName(go.layer),
            };
            if (recursive)
                result["childrenUpdated"] = childrenUpdated;
            return result;
        }

        public static object GameObjectSetLayerBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetLayerItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                if (string.IsNullOrEmpty(item.layer))
                    return new { error = "layer is required", target = go.name };

                int layerId = LayerMask.NameToLayer(item.layer);
                if (layerId == -1)
                    return new { error = $"Layer not found: {item.layer}", target = go.name };

                WorkflowManager.SnapshotObject(go);
                Undo.RecordObject(go, "Batch Set Layer");
                go.layer = layerId;

                int childrenUpdated = 0;
                if (item.recursive)
                {
                    foreach (Transform child in go.GetComponentsInChildren<Transform>(true))
                    {
                        if (child.gameObject == go) continue;
                        WorkflowManager.SnapshotObject(child.gameObject);
                        Undo.RecordObject(child.gameObject, "Batch Set Layer Recursive");
                        child.gameObject.layer = layerId;
                        childrenUpdated++;
                    }
                }

                var result = new Dictionary<string, object>
                {
                    ["target"] = go.name,
                    ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                    ["success"] = true,
                    ["layer"] = LayerMask.LayerToName(go.layer),
                };
                if (item.recursive)
                    result["childrenUpdated"] = childrenUpdated;
                return result;
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchSetLayerItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string layer { get; set; }
            public bool recursive { get; set; } = false;
        }

        public static object GameObjectSetTag(string name = null, int instanceId = 0, string path = null, string tag = null, string entityId = null)
        {
            if (Validate.Required(tag, "tag") is object reqErr) return reqErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            if (!SkillsCommon.IsTagDefined(tag))
                return SkillParamUtil.InvalidValueError(tag, "tag", InternalEditorUtility.tags, go.name);

            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Set Tag");
            go.tag = tag;
            return new { success = true, name = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), tag = go.tag };
        }

        public static object GameObjectSetTagBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetTagItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                // Assigning an unregistered tag to go.tag fails silently in the editor (no-op) without throwing,
                // so a misspelled tag must be rejected explicitly rather than reported as success:true.
                string target = item.name ?? item.path ?? item.entityId;
                if (!SkillsCommon.IsTagDefined(item.tag))
                    return SkillParamUtil.InvalidValueError(item.tag, "tag", InternalEditorUtility.tags, target);

                WorkflowManager.SnapshotObject(go);
                Undo.RecordObject(go, "Batch Set Tag");
                go.tag = item.tag;
                return new { target = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), success = true, tag = go.tag };
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchSetTagItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string tag { get; set; }
        }

        public static object GameObjectSetParentBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetParentItem>(items, item =>
            {
                var (cName, cInstanceId, cPath, cEntityId) = ResolveChildLocator(
                    item.childName, item.childInstanceId, item.childPath, item.childEntityId,
                    item.name, item.instanceId, item.path, item.entityId);
                var targetLabel = cName ?? cPath ?? cEntityId;

                var (child, childError) = GameObjectFinder.FindOrError(cName, cInstanceId, cPath, entityId: cEntityId);
                if (childError != null) return new { error = "Child object not found", target = targetLabel };

                GameObject parentGo = null;
                Transform parent = null;
                if (!string.IsNullOrEmpty(item.parentEntityId) || !string.IsNullOrEmpty(item.parentName) || item.parentInstanceId != 0 || !string.IsNullOrEmpty(item.parentPath))
                {
                    var (foundParentGo, parentError) = GameObjectFinder.FindOrError(item.parentName, item.parentInstanceId, item.parentPath, entityId: item.parentEntityId);
                    if (parentError != null)
                        return new { error = $"Parent not found: {item.parentName ?? item.parentPath ?? item.parentEntityId}", target = targetLabel };
                    parentGo = foundParentGo;
                    parent = parentGo.transform;
                }

                if (TryBlockedByPrefabStructure(child, parentGo, out var prefabError))
                    return prefabError;

                WorkflowManager.SnapshotObject(child.transform);
                Undo.SetTransformParent(child.transform, parent, "Batch Set Parent");

                if (!ReferenceEquals(child.transform.parent, parent))
                    return ReparentRefusedError(child, parent);

                var t = child.transform;
                return new
                {
                    target = child.name,
                    entityId = UnityObjectIdUtility.GetEntityId(child),
                    success = true,
                    parent = t.parent != null ? t.parent.name : "(root)",
                    parentPath = t.parent != null ? GameObjectFinder.GetPath(t.parent.gameObject) : null,
                    newPath = GameObjectFinder.GetPath(child),
                    position = new { x = t.position.x, y = t.position.y, z = t.position.z },
                    localPosition = new { x = t.localPosition.x, y = t.localPosition.y, z = t.localPosition.z },
                };
            }, item => item.childName ?? item.childPath ?? item.childEntityId ?? item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchSetParentItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string childName { get; set; }
            public string childEntityId { get; set; }
            public int childInstanceId { get; set; }
            public string childPath { get; set; }
            public string parentName { get; set; }
            public string parentEntityId { get; set; }
            public int parentInstanceId { get; set; }
            public string parentPath { get; set; }
        }
    }
}

// Producer:Betsy
