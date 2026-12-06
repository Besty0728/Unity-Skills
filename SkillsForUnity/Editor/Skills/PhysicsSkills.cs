using UnityEngine;
using UnityEditor;
using System.Linq;
using Newtonsoft.Json;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Physics skills: raycasting, overlap detection, gravity settings.
    /// </summary>
    public static class PhysicsSkills
    {
        private const string LayerMaskNote = "Layer bit mask (bit n = layer n, e.g. 256 = layer 8 only), not a layer index; -1 = all layers.";
        private const string LayerIndexNote = "Layer index 0-31. Omit it and pass the layer name instead when addressing the layer by name.";
        private const string LayerNameNote = "Layer name from Tags & Layers, e.g. \"Enemy\". When given, it overrides the index of the same side.";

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

        [UnitySkill("physics_raycast", "Cast a ray and get hit info. Returns: {hit, collider, point, normal, distance}",
            Category = SkillCategory.Physics, Operation = SkillOperation.Query,
            Tags = new[] { "raycast", "collision", "detection", "line-of-sight" },
            Outputs = new[] { "hit", "collider", "point", "normal", "distance" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto)]
        public static object PhysicsRaycast(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float maxDistance = 1000f,
            [SkillParam(LayerMaskNote)] int layerMask = -1 // Default: all layers
        )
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

        [UnitySkill("physics_check_overlap", "Check for colliders in a sphere. Returns list of hit colliders.",
            Category = SkillCategory.Physics, Operation = SkillOperation.Query,
            Tags = new[] { "overlap", "sphere", "collision", "detection" },
            Outputs = new[] { "count", "colliders" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto)]
        public static object PhysicsCheckOverlap(
            float x, float y, float z,
            float radius,
            [SkillParam(LayerMaskNote)] int layerMask = -1
        )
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

        [UnitySkill("physics_get_gravity", "Get global gravity setting",
            Category = SkillCategory.Physics, Operation = SkillOperation.Query,
            Tags = new[] { "gravity", "global", "setting" },
            Outputs = new[] { "x", "y", "z" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto)]
        public static object PhysicsGetGravity()
        {
            var g = Physics.gravity;
            return new { x = g.x, y = g.y, z = g.z };
        }

        [UnitySkill("physics_set_gravity", "Set global gravity setting", TracksWorkflow = true,
            Category = SkillCategory.Physics, Operation = SkillOperation.Modify,
            Tags = new[] { "gravity", "global", "setting" },
            Outputs = new[] { "success", "gravity" }, MutatesAssets = true)]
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

        [UnitySkill("physics_raycast_all", "Cast a ray and return ALL hits (penetrating)",
            Category = SkillCategory.Physics, Operation = SkillOperation.Query,
            Tags = new[] { "raycast", "penetrating", "collision", "detection" },
            Outputs = new[] { "count", "hits" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto)]
        public static object PhysicsRaycastAll(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float maxDistance = 1000f, [SkillParam(LayerMaskNote)] int layerMask = -1)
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

        [UnitySkill("physics_spherecast", "Cast a sphere along a direction and get hit info",
            Category = SkillCategory.Physics, Operation = SkillOperation.Query,
            Tags = new[] { "spherecast", "collision", "detection", "sweep" },
            Outputs = new[] { "hit", "objectName", "point", "distance" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto)]
        public static object PhysicsSphereCast(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float radius, float maxDistance = 1000f, [SkillParam(LayerMaskNote)] int layerMask = -1)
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

        [UnitySkill("physics_boxcast", "Cast a box along a direction and get hit info",
            Category = SkillCategory.Physics, Operation = SkillOperation.Query,
            Tags = new[] { "boxcast", "collision", "detection", "sweep" },
            Outputs = new[] { "hit", "objectName", "point", "distance" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto)]
        public static object PhysicsBoxCast(
            float originX, float originY, float originZ,
            float dirX, float dirY, float dirZ,
            float halfExtentX = 0.5f, float halfExtentY = 0.5f, float halfExtentZ = 0.5f,
            float maxDistance = 1000f, [SkillParam(LayerMaskNote)] int layerMask = -1)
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

        [UnitySkill("physics_overlap_box", "Check for colliders overlapping a box volume",
            Category = SkillCategory.Physics, Operation = SkillOperation.Query,
            Tags = new[] { "overlap", "box", "collision", "detection" },
            Outputs = new[] { "count", "colliders" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto)]
        public static object PhysicsOverlapBox(
            float x, float y, float z,
            float halfExtentX = 0.5f, float halfExtentY = 0.5f, float halfExtentZ = 0.5f,
            [SkillParam(LayerMaskNote)] int layerMask = -1)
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

        [UnitySkill("physics_create_material", "Create a PhysicMaterial asset. Automatically uses `PhysicsMaterial` on Unity 6+, `PhysicMaterial` on earlier versions.", TracksWorkflow = true,
            Category = SkillCategory.Physics, Operation = SkillOperation.Create,
            Tags = new[] { "material", "friction", "bounciness", "asset" },
            Outputs = new[] { "success", "path" }, MutatesAssets = true)]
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
            // material_create uses, for the same reason. It must run before GenerateUniqueAssetPath,
            // which returns "" for a path whose folder does not exist yet.
            RenderPipelineSkillsCommon.EnsureAssetFolderExists(path);
            path = AssetDatabase.GenerateUniqueAssetPath(path);
            AssetDatabase.CreateAsset(mat, path);
            WorkflowManager.SnapshotCreatedAsset(mat);
            AssetDatabase.SaveAssets();
            return new { success = true, path };
        }

        [UnitySkill("physics_set_material", "Set PhysicMaterial on a collider (supports name/entityId/instanceId/path). Automatically uses `PhysicsMaterial` on Unity 6+, `PhysicMaterial` on earlier versions.", TracksWorkflow = true,
            Category = SkillCategory.Physics, Operation = SkillOperation.Modify,
            Tags = new[] { "material", "collider", "friction", "bounciness" },
            Outputs = new[] { "success", "gameObject", "material", "collider" },
            RequiresInput = new[] { "gameObject", "materialPath" }, MutatesScene = true)]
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
            return new {
                success = true,
                gameObject = go.name,
                material = AssetDatabase.GetAssetPath(collider.sharedMaterial),
                collider = collider.GetType().Name,
            };
        }

        [UnitySkill("physics_get_layer_collision", "Get whether two layers collide",
            Category = SkillCategory.Physics, Operation = SkillOperation.Query,
            Tags = new[] { "layer", "collision", "matrix" },
            Outputs = new[] { "layer1", "layer2", "collisionEnabled" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto)]
        public static object PhysicsGetLayerCollision(
            [SkillParam(LayerIndexNote)] int layer1 = -1, [SkillParam(LayerIndexNote)] int layer2 = -1,
            [SkillParam(LayerNameNote)] string layer1Name = null, [SkillParam(LayerNameNote)] string layer2Name = null)
        {
            if (ResolveLayer(layer1Name, layer1, "layer1", "layer1Name", out int resolved1) is object err1) return err1;
            if (ResolveLayer(layer2Name, layer2, "layer2", "layer2Name", out int resolved2) is object err2) return err2;
            bool ignored = Physics.GetIgnoreLayerCollision(resolved1, resolved2);
            return new { layer1 = resolved1, layer2 = resolved2, collisionEnabled = !ignored };
        }

        [UnitySkill("physics_set_layer_collision", "Set whether two layers collide", TracksWorkflow = true,
            Category = SkillCategory.Physics, Operation = SkillOperation.Modify,
            Tags = new[] { "layer", "collision", "matrix" },
            Outputs = new[] { "success", "layer1", "layer2", "collisionEnabled" }, MutatesAssets = true)]
        public static object PhysicsSetLayerCollision(
            [SkillParam(LayerIndexNote)] int layer1 = -1, [SkillParam(LayerIndexNote)] int layer2 = -1, bool enableCollision = true,
            [SkillParam(LayerNameNote)] string layer1Name = null, [SkillParam(LayerNameNote)] string layer2Name = null)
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
            return new { success = true, layer1 = resolved1, layer2 = resolved2, collisionEnabled = enableCollision };
        }
    }
}

// Producer:Betsy
