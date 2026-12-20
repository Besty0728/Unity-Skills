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
    public static partial class GameObjectSkills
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
            GameObjectFinder.InvalidateCache();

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
    }
}

// Producer:Betsy
