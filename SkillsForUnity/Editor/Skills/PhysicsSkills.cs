using UnityEngine;
using UnityEditor;
using System.Linq;
using Newtonsoft.Json;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Unified Physics skill (<c>physics</c>): raycast/raycast_all, spherecast, boxcast, sphere/box overlap,
    /// global gravity, PhysicMaterial/PhysicsMaterial creation and collider assignment, and layer collision matrix.
    /// </summary>
    public static class PhysicsSkills
    {
        private const string LayerMaskNote = "Layer bit mask (bit n = layer n, e.g. 256 = layer 8 only), not a layer index; -1 = all layers.";
        private const string LayerIndexNote = "Layer index 0-31. Omit it and pass the layer name instead when addressing the layer by name.";
        private const string LayerNameNote = "Layer name from Tags & Layers, e.g. \"Enemy\". When given, it overrides the index of the same side.";

        private static readonly string[] ValidActions =
        {
            "raycast", "spherecast", "boxcast", "overlap", "get_gravity", "gravity", "material", "get_layer_collision", "layer_collision"
        };

        private static readonly string[] OverlapShapes = { "sphere", "box" };
        private static readonly string[] GetSetModes = { "get", "set" };
        private static readonly string[] MaterialModes = { "create", "set" };

        private sealed class GravityValue { public float x; public float y; public float z; }

        /// <summary>
        /// Registers getters/setters so physics setting changes can be rolled back through
        /// workflow undo/redo. Layer collision keys are registered as needed (their handler
        /// closures capture the specific layer pair). Runs on domain load.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RegisterSettingRestorers()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            WorkflowSettingRestorerRegistry.Register("physics.gravity",
                () => JsonConvert.SerializeObject(new GravityValue { x = Physics.gravity.x, y = Physics.gravity.y, z = Physics.gravity.z }),
                json =>
                {
                    var v = JsonConvert.DeserializeObject<GravityValue>(json);
                    if (v == null) return false;
                    Physics.gravity = new Vector3(v.x, v.y, v.z);
                    return true;
                });

            // Register a restorer for every layer pair: a domain reload clears the in-memory
            // registry, so without pre-registration, undo/redo of collision matrix changes made
            // after a reload would stop working.
            for (int a = 0; a < 32; a++)
                for (int b = a; b < 32; b++)
                    EnsureLayerCollisionRestorer(a, b);
        }

        [UnitySkill("physics",
            "Run editor-time physics queries and configure gravity, collision layers, and physics materials. Collider material assignment locates targets by name/entityId/instanceId/path.",
            Category = SkillCategory.Physics,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify,
            Tags = new[] { "physics", "raycast", "cast", "overlap", "gravity", "material", "collision", "layer" },
            Outputs = new[] { "hit", "count", "success", "path", "collisionEnabled" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "low")]
        [SkillAction("raycast",
            "Cast a ray in world space and return the first hit (all=false) or all penetrating hits sorted by distance (all=true).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "originX", "originY", "originZ", "dirX", "dirY", "dirZ", "maxDistance", "layerMask", "all" },
            RequiredParams = new[] { "originX", "originY", "originZ", "dirX", "dirY", "dirZ" },
            Outputs = new[] { "hit", "collider", "objectName", "point", "normal", "distance", "count", "hits" })]
        [SkillAction("spherecast",
            "Sweep a sphere along a world direction and return the first hit.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "originX", "originY", "originZ", "dirX", "dirY", "dirZ", "radius", "maxDistance", "layerMask" },
            RequiredParams = new[] { "originX", "originY", "originZ", "dirX", "dirY", "dirZ", "radius" },
            Outputs = new[] { "hit", "objectName", "entityId", "instanceId", "point", "distance" })]
        [SkillAction("boxcast",
            "Sweep an axis-aligned box along a world direction and return the first hit.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "originX", "originY", "originZ", "dirX", "dirY", "dirZ", "halfExtentX", "halfExtentY", "halfExtentZ", "maxDistance", "layerMask" },
            RequiredParams = new[] { "originX", "originY", "originZ", "dirX", "dirY", "dirZ" },
            Outputs = new[] { "hit", "objectName", "entityId", "instanceId", "point", "distance" })]
        [SkillAction("overlap",
            "Check for colliders overlapping a sphere (shape='sphere', requires radius) or box volume (shape='box', halfExtentX/Y/Z).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "shape", "x", "y", "z", "radius", "halfExtentX", "halfExtentY", "halfExtentZ", "layerMask" },
            RequiredParams = new[] { "x", "y", "z" },
            Outputs = new[] { "count", "colliders" })]
        [SkillAction("get_gravity", "Read the global Physics.gravity vector.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new string[0], Outputs = new[] { "x", "y", "z" })]
        [SkillAction("gravity",
            "Get (mode='get') or set (mode='set') global Physics.gravity (auto-inferred: 'set' when x/y/z provided, else 'get').",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "mode", "x", "y", "z" },
            Outputs = new[] { "x", "y", "z", "success", "gravity" })]
        [SkillAction("material",
            "Create a PhysicsMaterial/PhysicMaterial asset (mode='create') or assign one to a GameObject's Collider (mode='set', supports name/entityId/instanceId/path; auto-inferred from materialPath when mode omitted).",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "mode", "savePath", "dynamicFriction", "staticFriction", "bounciness", "materialPath" },
            Outputs = new[] { "success", "path", "gameObject", "material", "collider" })]
        [SkillAction("get_layer_collision", "Read whether two physics layers collide. Address each by index 0-31 or name.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "layer1", "layer2", "layer1Name", "layer2Name" },
            Outputs = new[] { "layer1", "layer2", "collisionEnabled" })]
        [SkillAction("layer_collision",
            "Get (mode='get') or set (mode='set') whether two physics layers collide by index 0-31 or name. When mode is omitted, supplying enableCollision selects set. Edit Mode writes update the current matrix. To persist them, use File > Save Project, which also saves other dirty project assets. Play Mode writes apply to the running session.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "mode", "layer1", "layer2", "layer1Name", "layer2Name", "enableCollision" },
            Outputs = new[] { "success", "layer1", "layer2", "collisionEnabled", "persistence" })]
        public static object ManagePhysics(
            [SkillParam("Action: raycast, spherecast, boxcast, overlap, get_gravity, gravity, material, get_layer_collision, or layer_collision.")]
            string action,
            // Shared target / asset locators
            [SkillParam("Material asset name (for material:create, default 'New PhysicMaterial') or target GameObject name (for material:set).")]
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            // Mode / shape
            [SkillParam("Sub-mode: 'get'|'set' for gravity and layer_collision; 'create'|'set' for material (auto-inferred when omitted).")]
            string mode = null,
            [SkillParam("Overlap volume shape: 'sphere' (default, requires radius) or 'box' (uses halfExtentX/Y/Z).")]
            string shape = "sphere",
            // Cast params
            float? originX = null, float? originY = null, float? originZ = null,
            float? dirX = null, float? dirY = null, float? dirZ = null,
            float maxDistance = 1000f,
            [SkillParam(LayerMaskNote)] int layerMask = -1,
            [SkillParam("When true on raycast, return all penetrating hits sorted by distance.")]
            bool all = false,
            float? radius = null,
            float halfExtentX = 0.5f, float halfExtentY = 0.5f, float halfExtentZ = 0.5f,
            // Overlap center / gravity vector
            float? x = null, float? y = null, float? z = null,
            // Material params
            string savePath = "Assets",
            float dynamicFriction = 0.6f, float staticFriction = 0.6f, float bounciness = 0f,
            string materialPath = null,
            // Layer collision params
            [SkillParam(LayerIndexNote)] int layer1 = -1,
            [SkillParam(LayerIndexNote)] int layer2 = -1,
            [SkillParam(LayerNameNote)] string layer1Name = null,
            [SkillParam(LayerNameNote)] string layer2Name = null,
            bool? enableCollision = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "raycast":
                    if (!originX.HasValue) return Validate.Required(null, "originX");
                    if (!originY.HasValue) return Validate.Required(null, "originY");
                    if (!originZ.HasValue) return Validate.Required(null, "originZ");
                    if (!dirX.HasValue) return Validate.Required(null, "dirX");
                    if (!dirY.HasValue) return Validate.Required(null, "dirY");
                    if (!dirZ.HasValue) return Validate.Required(null, "dirZ");
                    return all
                        ? PhysicsRaycastAll(originX.Value, originY.Value, originZ.Value, dirX.Value, dirY.Value, dirZ.Value, maxDistance, layerMask)
                        : PhysicsRaycast(originX.Value, originY.Value, originZ.Value, dirX.Value, dirY.Value, dirZ.Value, maxDistance, layerMask);

                case "spherecast":
                    if (!originX.HasValue) return Validate.Required(null, "originX");
                    if (!originY.HasValue) return Validate.Required(null, "originY");
                    if (!originZ.HasValue) return Validate.Required(null, "originZ");
                    if (!dirX.HasValue) return Validate.Required(null, "dirX");
                    if (!dirY.HasValue) return Validate.Required(null, "dirY");
                    if (!dirZ.HasValue) return Validate.Required(null, "dirZ");
                    if (!radius.HasValue) return Validate.Required(null, "radius");
                    return PhysicsSphereCast(originX.Value, originY.Value, originZ.Value, dirX.Value, dirY.Value, dirZ.Value, radius.Value, maxDistance, layerMask);

                case "boxcast":
                    if (!originX.HasValue) return Validate.Required(null, "originX");
                    if (!originY.HasValue) return Validate.Required(null, "originY");
                    if (!originZ.HasValue) return Validate.Required(null, "originZ");
                    if (!dirX.HasValue) return Validate.Required(null, "dirX");
                    if (!dirY.HasValue) return Validate.Required(null, "dirY");
                    if (!dirZ.HasValue) return Validate.Required(null, "dirZ");
                    return PhysicsBoxCast(originX.Value, originY.Value, originZ.Value, dirX.Value, dirY.Value, dirZ.Value,
                        halfExtentX, halfExtentY, halfExtentZ, maxDistance, layerMask);

                case "overlap":
                {
                    if (!x.HasValue) return Validate.Required(null, "x");
                    if (!y.HasValue) return Validate.Required(null, "y");
                    if (!z.HasValue) return Validate.Required(null, "z");
                    var resolvedShape = string.IsNullOrWhiteSpace(shape) ? "sphere" : shape.Trim().ToLowerInvariant();
                    switch (resolvedShape)
                    {
                        case "sphere":
                            if (!radius.HasValue) return Validate.Required(null, "radius");
                            return PhysicsCheckOverlap(x.Value, y.Value, z.Value, radius.Value, layerMask);
                        case "box":
                            return PhysicsOverlapBox(x.Value, y.Value, z.Value, halfExtentX, halfExtentY, halfExtentZ, layerMask);
                        default:
                            return SkillParamUtil.InvalidValueError(shape, "shape", OverlapShapes);
                    }
                }

                case "get_gravity":
                    return PhysicsGetGravity();

                case "gravity":
                {
                    var resolvedMode = string.IsNullOrWhiteSpace(mode)
                        ? (x.HasValue || y.HasValue || z.HasValue ? "set" : "get")
                        : mode.Trim().ToLowerInvariant();
                    switch (resolvedMode)
                    {
                        case "get":
                            return PhysicsGetGravity();
                        case "set":
                            if (!x.HasValue) return Validate.Required(null, "x");
                            if (!y.HasValue) return Validate.Required(null, "y");
                            if (!z.HasValue) return Validate.Required(null, "z");
                            return PhysicsSetGravity(x.Value, y.Value, z.Value);
                        default:
                            return SkillParamUtil.InvalidValueError(mode, "mode", GetSetModes);
                    }
                }

                case "material":
                {
                    var resolvedMode = string.IsNullOrWhiteSpace(mode)
                        ? (!string.IsNullOrEmpty(materialPath) ? "set" : "create")
                        : mode.Trim().ToLowerInvariant();
                    switch (resolvedMode)
                    {
                        case "create":
                            return PhysicsCreateMaterial(name ?? "New PhysicMaterial", savePath ?? "Assets", dynamicFriction, staticFriction, bounciness);
                        case "set":
                            if (Validate.Required(materialPath, "materialPath") is object matErr) return matErr;
                            return PhysicsSetMaterial(materialPath, name, instanceId, path, entityId);
                        default:
                            return SkillParamUtil.InvalidValueError(mode, "mode", MaterialModes);
                    }
                }

                case "get_layer_collision":
                    return PhysicsGetLayerCollision(layer1, layer2, layer1Name, layer2Name);

                case "layer_collision":
                {
                    var resolvedMode = string.IsNullOrWhiteSpace(mode)
                        ? (enableCollision.HasValue ? "set" : "get")
                        : mode.Trim().ToLowerInvariant();
                    switch (resolvedMode)
                    {
                        case "get":
                            return PhysicsGetLayerCollision(layer1, layer2, layer1Name, layer2Name);
                        case "set":
                            return PhysicsSetLayerCollision(layer1, layer2, enableCollision ?? true, layer1Name, layer2Name);
                        default:
                            return SkillParamUtil.InvalidValueError(mode, "mode", GetSetModes);
                    }
                }

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        // ============================================================
        // Helpers & action implementations (non-skill C# helpers)
        // ============================================================

        /// <summary>A layer index outside 0-31 is not a real Unity layer; Physics.GetIgnoreLayerCollision
        /// and IgnoreLayerCollision accept any int without erroring — they silently operate on or
        /// report a meaningless layer pair.</summary>
        private static object InvalidLayerIndexError(int value, string paramName) =>
            SkillParamUtil.InvalidValueError(value.ToString(), paramName, new[] { "0-31" });

        /// <summary>Resolves one side of a layer pair. A layer name wins over the index; index -1 means neither was given
        /// (the signature defaults to -1 so that a name alone is a legal call). Returns the error to report, or null.</summary>
        private static object ResolveLayer(string layerName, int index, string indexParam, string nameParam, out int layer)
        {
            layer = index;
            if (!string.IsNullOrEmpty(layerName))
            {
                layer = LayerMask.NameToLayer(layerName);
                if (layer >= 0) return null;

                var named = Enumerable.Range(0, 32)
                    .Where(i => !string.IsNullOrEmpty(LayerMask.LayerToName(i)))
                    .Select(i => $"{i}:{LayerMask.LayerToName(i)}")
                    .ToArray();
                return SkillParamUtil.InvalidValueError(layerName, nameParam, named);
            }

            if (index == -1)
                return new
                {
                    error = $"{indexParam} or {nameParam} is required",
                    errorCode = SkillErrorCode.MissingParam.ToWireString(),
                    parameter = indexParam,
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry
                };
            return index < 0 || index > 31 ? InvalidLayerIndexError(index, indexParam) : null;
        }

        /// <summary>A negative radius/half-extent is not a valid cast or overlap shape; Physics.OverlapSphere,
        /// SphereCast, OverlapBox, and BoxCast all accept it without erroring — they just return "no hit".</summary>
        private static object InvalidNonNegativeError(float value, string paramName) =>
            SkillParamUtil.InvalidValueError(SkillParamUtil.FormatFloatR(value), paramName, new[] { ">= 0" });

        private static string LayerCollisionKey(int layer1, int layer2)
        {
            int a = Mathf.Min(layer1, layer2);
            int b = Mathf.Max(layer1, layer2);
            return $"physics.layerCollision:{a}:{b}";
        }

        private static void EnsureLayerCollisionRestorer(int layer1, int layer2)
        {
            int a = Mathf.Min(layer1, layer2);
            int b = Mathf.Max(layer1, layer2);
            WorkflowSettingRestorerRegistry.Register(LayerCollisionKey(a, b),
                () => JsonConvert.SerializeObject(!Physics.GetIgnoreLayerCollision(a, b)),
                json =>
                {
                    bool collisionEnabled = JsonConvert.DeserializeObject<bool>(json);
                    Physics.IgnoreLayerCollision(a, b, !collisionEnabled);
                    return true;
                });
        }

        public static object PhysicsRaycast(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float maxDistance = 1000f,
            int layerMask = -1)
        {
            var origin = new Vector3(originX, originY, originZ);
            var direction = new Vector3(dirX, dirY, dirZ);
            if (direction.sqrMagnitude < 1e-6f)
                return new { error = "Direction vector cannot be zero" };
            direction.Normalize();

            if (Physics.Raycast(origin, direction, out RaycastHit hit, maxDistance, layerMask))
            {
                return new
                {
                    hit = true,
                    collider = hit.collider.name,
                    colliderEntityId = UnityObjectIdUtility.GetEntityId(hit.collider),
                    colliderInstanceId = UnityObjectIdUtility.GetObjectId(hit.collider),
                    objectName = hit.collider.gameObject.name,
                    objectEntityId = UnityObjectIdUtility.GetEntityId(hit.collider.gameObject),
                    objectInstanceId = UnityObjectIdUtility.GetObjectId(hit.collider.gameObject),
                    path = GameObjectFinder.GetPath(hit.collider.gameObject),
                    point = new { x = hit.point.x, y = hit.point.y, z = hit.point.z },
                    normal = new { x = hit.normal.x, y = hit.normal.y, z = hit.normal.z },
                    distance = hit.distance
                };
            }

            return new { hit = false };
        }

        public static object PhysicsCheckOverlap(
            float x, float y, float z,
            float radius,
            int layerMask = -1)
        {
            if (radius < 0f) return InvalidNonNegativeError(radius, "radius");
            var position = new Vector3(x, y, z);
            var colliders = Physics.OverlapSphere(position, radius, layerMask);

            var results = colliders.Select(c => new
            {
                collider = c.name,
                objectName = c.gameObject.name,
                path = GameObjectFinder.GetPath(c.gameObject),
                isTrigger = c.isTrigger
            }).ToArray();

            return new
            {
                count = results.Length,
                colliders = results
            };
        }

        public static object PhysicsGetGravity()
        {
            var g = Physics.gravity;
            return new { x = g.x, y = g.y, z = g.z };
        }

        public static object PhysicsSetGravity(float x, float y, float z)
        {
            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("physics.gravity",
                    JsonConvert.SerializeObject(new GravityValue { x = Physics.gravity.x, y = Physics.gravity.y, z = Physics.gravity.z }),
                    "Physics: Gravity");

            // Recorded via the DynamicsManager asset, so Undo can support it
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/DynamicsManager.asset");
            if (assets != null && assets.Length > 0)
            {
                Undo.RecordObject(assets[0], "Set Gravity");
            }

            Physics.gravity = new Vector3(x, y, z);

            if (assets != null && assets.Length > 0)
            {
                EditorUtility.SetDirty(assets[0]);
            }

            return new { success = true, gravity = new { x, y, z } };
        }

        public static object PhysicsRaycastAll(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float maxDistance = 1000f, int layerMask = -1)
        {
            var origin = new Vector3(originX, originY, originZ);
            var direction = new Vector3(dirX, dirY, dirZ);
            if (direction.sqrMagnitude < 1e-6f)
                return new { error = "Direction vector cannot be zero" };
            direction.Normalize();
            var hits = Physics.RaycastAll(origin, direction, maxDistance, layerMask);
            var results = hits.OrderBy(h => h.distance).Select(h => new
            {
                objectName = h.collider.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(h.collider.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(h.collider.gameObject),
                path = GameObjectFinder.GetPath(h.collider.gameObject),
                point = new { x = h.point.x, y = h.point.y, z = h.point.z },
                normal = new { x = h.normal.x, y = h.normal.y, z = h.normal.z },
                distance = h.distance
            }).ToArray();
            return new { count = results.Length, hits = results };
        }

        public static object PhysicsSphereCast(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float radius, float maxDistance = 1000f, int layerMask = -1)
        {
            if (radius < 0f) return InvalidNonNegativeError(radius, "radius");
            var origin = new Vector3(originX, originY, originZ);
            var direction = new Vector3(dirX, dirY, dirZ);
            if (direction.sqrMagnitude < 1e-6f)
                return new { error = "Direction vector cannot be zero" };
            direction.Normalize();
            if (Physics.SphereCast(origin, radius, direction, out RaycastHit hit, maxDistance, layerMask))
            {
                return new
                {
                    hit = true,
                    objectName = hit.collider.gameObject.name,
                    entityId = UnityObjectIdUtility.GetEntityId(hit.collider.gameObject),
                    instanceId = UnityObjectIdUtility.GetObjectId(hit.collider.gameObject),
                    point = new { x = hit.point.x, y = hit.point.y, z = hit.point.z },
                    distance = hit.distance
                };
            }
            return new { hit = false };
        }

        public static object PhysicsBoxCast(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float halfExtentX = 0.5f, float halfExtentY = 0.5f, float halfExtentZ = 0.5f,
            float maxDistance = 1000f, int layerMask = -1)
        {
            if (halfExtentX < 0f) return InvalidNonNegativeError(halfExtentX, "halfExtentX");
            if (halfExtentY < 0f) return InvalidNonNegativeError(halfExtentY, "halfExtentY");
            if (halfExtentZ < 0f) return InvalidNonNegativeError(halfExtentZ, "halfExtentZ");
            var origin = new Vector3(originX, originY, originZ);
            var direction = new Vector3(dirX, dirY, dirZ);
            if (direction.sqrMagnitude < 1e-6f)
                return new { error = "Direction vector cannot be zero" };
            direction.Normalize();
            var halfExtents = new Vector3(halfExtentX, halfExtentY, halfExtentZ);
            if (Physics.BoxCast(origin, halfExtents, direction, out RaycastHit hit, Quaternion.identity, maxDistance, layerMask))
            {
                return new
                {
                    hit = true,
                    objectName = hit.collider.gameObject.name,
                    entityId = UnityObjectIdUtility.GetEntityId(hit.collider.gameObject),
                    instanceId = UnityObjectIdUtility.GetObjectId(hit.collider.gameObject),
                    point = new { x = hit.point.x, y = hit.point.y, z = hit.point.z },
                    distance = hit.distance
                };
            }
            return new { hit = false };
        }

        public static object PhysicsOverlapBox(
            float x, float y, float z,
            float halfExtentX = 0.5f, float halfExtentY = 0.5f, float halfExtentZ = 0.5f,
            int layerMask = -1)
        {
            if (halfExtentX < 0f) return InvalidNonNegativeError(halfExtentX, "halfExtentX");
            if (halfExtentY < 0f) return InvalidNonNegativeError(halfExtentY, "halfExtentY");
            if (halfExtentZ < 0f) return InvalidNonNegativeError(halfExtentZ, "halfExtentZ");
            var center = new Vector3(x, y, z);
            var halfExtents = new Vector3(halfExtentX, halfExtentY, halfExtentZ);
            var colliders = Physics.OverlapBox(center, halfExtents, Quaternion.identity, layerMask);
            var results = colliders.Select(c => new
            {
                objectName = c.gameObject.name,
                path = GameObjectFinder.GetPath(c.gameObject),
                isTrigger = c.isTrigger
            }).ToArray();
            return new { count = results.Length, colliders = results };
        }

        public static object PhysicsCreateMaterial(
            string name = "New PhysicMaterial", string savePath = "Assets",
            float dynamicFriction = 0.6f, float staticFriction = 0.6f, float bounciness = 0f) =>
            CreatePhysicsMaterial(name, savePath, dynamicFriction, staticFriction, bounciness, MaterialSkills.CheckPackageWritability);

        /// <summary>
        /// The <paramref name="packageWritabilityCheck"/> seam lets tests stub package ownership without depending on which
        /// packages happen to be installed in the test project, as <see cref="MaterialSkills.TryResolveMaterialSavePath"/> does.
        /// </summary>
        internal static object CreatePhysicsMaterial(string name, string savePath, float dynamicFriction, float staticFriction, float bounciness,
            System.Func<string, MaterialSkills.PackageWriteCheck> packageWritabilityCheck)
        {
            if (Validate.Required(name, "name") is object nameErr) return nameErr;
            if (name.Contains("/") || name.Contains("\\") || name.Contains(".."))
                return new { error = "name must not contain path separators" };
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;

            var path = System.IO.Path.Combine(savePath, name + ".physicMaterial").Replace('\\', '/');
            while (path.Contains("//")) path = path.Replace("//", "/");

            // Rejected before anything is created: registry, git and built-in packages are read-only on disk, so writing there
            // would otherwise fail deep inside AssetDatabase (the "Packages" root and a folder no package owns included).
            if (path.StartsWith("Packages/", System.StringComparison.Ordinal))
            {
                var check = packageWritabilityCheck(path);
                if (!check.Writable)
                {
                    var reason = check.Found
                        ? $"package '{check.PackageName}' is a {check.PackageSource} package (read-only)"
                        : $"no installed package owns '{path}'";
                    return MaterialSkills.BuildPackagePathError(savePath, reason, check.PackageName, check.PackageSource,
                        "Physics materials", "Assets/PhysicsMaterials", "Save the physics material under Assets/ instead.");
                }
            }

#if UNITY_6000_0_OR_NEWER
            var mat = new PhysicsMaterial(name)
#else
            var mat = new PhysicMaterial(name)
#endif
            {
                dynamicFriction = dynamicFriction,
                staticFriction = staticFriction,
                bounciness = bounciness
            };
            // Cannot use System.IO.Directory.CreateDirectory: it only touches the filesystem, and
            // AssetDatabase doesn't know the new folder exists until a Refresh, so with the
            // parent directory not yet a *known* asset folder, savePath would make
            // AssetDatabase.CreateAsset throw a raw ArgumentException ("Invalid path").
            // EnsureAssetFolderExists instead creates folders level by level with
            // AssetDatabase.CreateFolder, registering each as it's created — the same approach
            // material:create uses, for the same reason. It must run before GenerateUniqueAssetPath,
            // which returns "" for a path whose folder does not exist yet.
            RenderPipelineSkillsCommon.EnsureAssetFolderExists(path);
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            AssetDatabase.CreateAsset(mat, path);
            WorkflowManager.SnapshotCreatedAsset(mat);
            AssetDatabase.SaveAssets();
            return new { success = true, path };
        }

        public static object PhysicsSetMaterial(
            string materialPath, string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, err) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (err != null) return err;
            var collider = go.GetComponent<Collider>();
            if (collider == null) return new { error = $"No Collider on {go.name}: add one with component action 'add', then set the material again." };
#if UNITY_6000_0_OR_NEWER
            var mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(materialPath);
#else
            var mat = AssetDatabase.LoadAssetAtPath<PhysicMaterial>(materialPath);
#endif
            if (mat == null) return new { error = $"PhysicMaterial not found: {materialPath}" };
            WorkflowManager.SnapshotObject(collider);
            Undo.RecordObject(collider, "Set PhysicMaterial");
            collider.sharedMaterial = mat;
            return new
            {
                success = true,
                gameObject = go.name,
                material = AssetDatabase.GetAssetPath(collider.sharedMaterial),
                collider = collider.GetType().Name,
            };
        }

        public static object PhysicsGetLayerCollision(
            int layer1 = -1, int layer2 = -1,
            string layer1Name = null, string layer2Name = null)
        {
            if (ResolveLayer(layer1Name, layer1, "layer1", "layer1Name", out int resolved1) is object err1) return err1;
            if (ResolveLayer(layer2Name, layer2, "layer2", "layer2Name", out int resolved2) is object err2) return err2;
            bool ignored = Physics.GetIgnoreLayerCollision(resolved1, resolved2);
            return new { layer1 = resolved1, layer2 = resolved2, collisionEnabled = !ignored };
        }

        public static object PhysicsSetLayerCollision(
            int layer1 = -1, int layer2 = -1, bool enableCollision = true,
            string layer1Name = null, string layer2Name = null)
        {
            if (ResolveLayer(layer1Name, layer1, "layer1", "layer1Name", out int resolved1) is object err1) return err1;
            if (ResolveLayer(layer2Name, layer2, "layer2", "layer2Name", out int resolved2) is object err2) return err2;
            if (WorkflowManager.IsRecording)
            {
                EnsureLayerCollisionRestorer(resolved1, resolved2);
                WorkflowManager.SnapshotSetting(LayerCollisionKey(resolved1, resolved2),
                    JsonConvert.SerializeObject(!Physics.GetIgnoreLayerCollision(resolved1, resolved2)),
                    $"Physics: Layer Collision ({resolved1}<->{resolved2})");
            }

            Physics.IgnoreLayerCollision(resolved1, resolved2, !enableCollision);
            bool collisionEnabled = !Physics.GetIgnoreLayerCollision(resolved1, resolved2);
            string persistence = Application.isPlaying
                ? "Applies to the running Play Mode session."
                : "Live in this Editor. To persist the final matrix, use File > Save Project, which also saves other dirty assets.";
            return new { success = true, layer1 = resolved1, layer2 = resolved2, collisionEnabled, persistence };
        }
    }
}

// Producer:Betsy
