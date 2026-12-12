using UnityEngine;
using UnityEditor;
using System.Linq;
using System.Collections.Generic;

namespace UnitySkills
{
    /// <summary>
    /// Unified Terrain skill (<c>terrain</c>): create terrain, inspect info and heights, edit heightmaps
    /// (single point, rectangular region, smooth hill, or batch items), generate Perlin noise, smooth,
    /// flatten, paint texture layers, and manage trees/details.
    /// </summary>
    public static partial class TerrainSkills
    {
        private static readonly string[] ValidActions =
        {
            "create", "get_info", "get_height", "heightmap", "perlin", "smooth", "flatten", "paint_texture", "trees_details", "clear_vegetation"
        };

        private static readonly string[] HeightmapModes = { "get", "set", "set_batch", "add_hill" };
        private static readonly string[] TreesDetailsModes = { "info", "add_tree", "clear_trees", "set_detail", "clear_details" };

        private class TerrainHeightmapItem
        {
            public string name { get; set; }
            public int instanceId { get; set; }
            public string entityId { get; set; }
            public string path { get; set; }
            public string mode { get; set; }
            public float? worldX { get; set; }
            public float? worldZ { get; set; }
            public float? normalizedX { get; set; }
            public float? normalizedZ { get; set; }
            public float? height { get; set; }
            public int? startX { get; set; }
            public int? startZ { get; set; }
            public float[][] heights { get; set; }
            public float? radius { get; set; }
            public float? smoothness { get; set; }
        }

        [UnitySkill("terrain",
            "Create, inspect, sculpt, paint, and populate Unity Terrains via action (create, get_info, get_height, heightmap, perlin, smooth, flatten, paint_texture, trees_details, clear_vegetation). Existing-terrain actions locate targets by name/entityId/instanceId/path (defaulting to the first scene Terrain when no locator is supplied).",
            Category = SkillCategory.Terrain,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Execute | SkillOperation.Delete,
            Tags = new[] { "terrain", "heightmap", "landscape", "sculpt", "perlin", "splat", "trees", "details" },
            Outputs = new[] { "success", "name", "entityId", "instanceId", "height" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "low")]
        [SkillAction("create",
            "Create a new Terrain GameObject and its TerrainData asset.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "width", "length", "height", "heightmapResolution", "x", "y", "z" },
            Outputs = new[] { "success", "name", "entityId", "instanceId", "terrainDataPath", "size", "position" })]
        [SkillAction("get_info",
            "Get Terrain dimensions, resolutions, layers, and tree/detail prototype counts (also samples height when worldX and worldZ are provided).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "worldX", "worldZ" },
            Outputs = new[] { "success", "name", "entityId", "instanceId", "position", "size", "heightmapResolution", "alphamapResolution", "detailResolution", "terrainLayerCount", "layers" })]
        [SkillAction("get_height",
            "Sample Terrain height and world Y elevation at world coordinates (worldX, worldZ).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "worldX", "worldZ" },
            RequiredParams = new[] { "worldX", "worldZ" },
            Outputs = new[] { "success", "worldX", "worldZ", "height", "worldY" })]
        [SkillAction("heightmap",
            "Query or sculpt heightmap: mode='get' (worldX/worldZ), 'set' (normalizedX/Z + height 0-1), 'set_batch' (pixel startX/Z + 2D heights [z][x]), 'add_hill' (normalizedX/Z + radius + height + smoothness), or batch items JSON array.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "mode", "worldX", "worldZ", "normalizedX", "normalizedZ", "height", "startX", "startZ", "heights", "radius", "smoothness", "items" },
            Outputs = new[] { "success", "height", "worldY", "normalizedX", "normalizedZ", "pixelX", "pixelZ", "startX", "startZ", "modifiedWidth", "modifiedLength", "totalPointsModified", "centerX", "centerZ", "radius", "affectedArea", "results" })]
        [SkillAction("perlin",
            "Generate procedural terrain heights using multi-octave Perlin noise.",
            Operation = SkillOperation.Execute | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "scale", "heightMultiplier", "octaves", "persistence", "lacunarity", "seed" },
            Outputs = new[] { "success", "resolution", "scale", "heightMultiplier", "octaves", "persistence", "lacunarity", "seed" })]
        [SkillAction("smooth",
            "Smooth terrain heightmap in a circular region around normalized coordinates (normalizedX, normalizedZ).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "normalizedX", "normalizedZ", "radius", "iterations" },
            RequiredParams = new[] { "normalizedX", "normalizedZ" },
            Outputs = new[] { "success", "centerX", "centerZ", "radius", "iterations", "affectedArea" })]
        [SkillAction("flatten",
            "Flatten terrain toward targetHeight in a circular region around normalized coordinates (normalizedX, normalizedZ).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "normalizedX", "normalizedZ", "targetHeight", "radius", "strength" },
            RequiredParams = new[] { "normalizedX", "normalizedZ" },
            Outputs = new[] { "success", "centerX", "centerZ", "targetHeight", "radius", "strength" })]
        [SkillAction("paint_texture",
            "Paint a terrain texture layer (by 0-based layerIndex) at normalized coordinates (normalizedX, normalizedZ).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "normalizedX", "normalizedZ", "layerIndex", "strength", "brushSize" },
            RequiredParams = new[] { "normalizedX", "normalizedZ", "layerIndex" },
            Outputs = new[] { "success", "layerIndex", "layerName", "centerX", "centerZ", "brushSize", "strength" })]
        [SkillAction("trees_details",
            "Inspect or edit Terrain trees and detail layers: mode='info' (default), 'add_tree', or 'set_detail'. Use clear_vegetation to clear instances.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "mode", "prototypeIndex", "normalizedX", "normalizedZ", "widthScale", "heightScale", "rotation", "density", "brushSize" },
            Outputs = new[] { "success", "mode", "treePrototypeCount", "treeInstanceCount", "detailPrototypeCount", "detailResolution" })]
        [SkillAction("clear_vegetation",
            "Clear all terrain trees or detail instances (mode='clear_trees' or 'clear_details'; NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "mode", "prototypeIndex" }, RequiredParams = new[] { "mode" },
            Outputs = new[] { "success", "mode", "treePrototypeCount", "treeInstanceCount", "detailPrototypeCount", "detailResolution" })]
        public static object ManageTerrain(
            [SkillParam("Action: create, get_info, get_height, heightmap, perlin, smooth, flatten, paint_texture, trees_details, or clear_vegetation.")]
            string action,
            // Shared target locators
            [SkillParam("Terrain name (default 'Terrain' on create; locates scene Terrain on other actions).")]
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            // create
            int width = 500,
            int length = 500,
            [SkillParam("On create: terrain height in world units (default 100). On heightmap:set/add_hill: normalized height 0-1 (default 0.5 on add_hill).")]
            float? height = null,
            int heightmapResolution = 513,
            float x = 0, float y = 0, float z = 0,
            // sub-mode
            [SkillParam("Sub-mode: 'get'|'set'|'set_batch'|'add_hill' for heightmap (auto-inferred); 'info'|'add_tree'|'set_detail' for trees_details (default 'info'); 'clear_trees'|'clear_details' for clear_vegetation.")]
            string mode = null,
            // height sampling / heightmap
            float? worldX = null,
            float? worldZ = null,
            float? normalizedX = null,
            float? normalizedZ = null,
            int startX = 0,
            int startZ = 0,
            [SkillParam("2D height array [z][x] of normalized 0-1 values for heightmap:set_batch.")]
            float[][] heights = null,
            float? radius = null,
            float? smoothness = null,
            // perlin
            float scale = 20f,
            float heightMultiplier = 0.3f,
            int octaves = 4,
            float persistence = 0.5f,
            float lacunarity = 2f,
            int seed = 0,
            // smooth / flatten / paint_texture
            int iterations = 1,
            float targetHeight = 0.5f,
            float strength = 1f,
            int? layerIndex = null,
            int brushSize = 10,
            // trees_details
            int? prototypeIndex = null,
            float widthScale = 1f,
            float heightScale = 1f,
            float rotation = 0f,
            int density = 1,
            // batch items (heightmap)
            [SkillParam("JSON array of heightmap edit item objects for heightmap batch execution.")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return TerrainCreate(
                        string.IsNullOrEmpty(name) ? "Terrain" : name,
                        width, length,
                        height.HasValue ? Mathf.RoundToInt(height.Value) : 100,
                        heightmapResolution, x, y, z);

                case "get_info":
                    return TerrainGetInfo(name, instanceId, path, entityId, worldX, worldZ);

                case "get_height":
                    if (!worldX.HasValue) return Validate.Required(null, "worldX");
                    if (!worldZ.HasValue) return Validate.Required(null, "worldZ");
                    return TerrainGetHeight(worldX.Value, worldZ.Value, name, instanceId, path, entityId);

                case "heightmap":
                    if (!string.IsNullOrEmpty(items))
                        return ExecuteHeightmapItemsBatch(items, name, instanceId, path, entityId);
                    return DispatchHeightmap(mode, name, instanceId, path, entityId,
                        worldX, worldZ, normalizedX, normalizedZ, height, startX, startZ, heights, radius, smoothness);

                case "perlin":
                    return TerrainGeneratePerlin(scale, heightMultiplier, octaves, persistence, lacunarity, seed, name, instanceId, path, entityId);

                case "smooth":
                    if (!normalizedX.HasValue) return Validate.Required(null, "normalizedX");
                    if (!normalizedZ.HasValue) return Validate.Required(null, "normalizedZ");
                    return TerrainSmooth(normalizedX.Value, normalizedZ.Value, radius ?? 0.1f, iterations, name, instanceId, path, entityId);

                case "flatten":
                    if (!normalizedX.HasValue) return Validate.Required(null, "normalizedX");
                    if (!normalizedZ.HasValue) return Validate.Required(null, "normalizedZ");
                    return TerrainFlatten(normalizedX.Value, normalizedZ.Value, targetHeight, radius ?? 0.1f, strength, name, instanceId, path, entityId);

                case "paint_texture":
                    if (!normalizedX.HasValue) return Validate.Required(null, "normalizedX");
                    if (!normalizedZ.HasValue) return Validate.Required(null, "normalizedZ");
                    if (!layerIndex.HasValue) return Validate.Required(null, "layerIndex");
                    return TerrainPaintTexture(normalizedX.Value, normalizedZ.Value, layerIndex.Value, strength, brushSize, name, instanceId, path, entityId);

                case "trees_details":
                    if (string.Equals(mode?.Trim(), "clear_trees", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(mode?.Trim(), "clear_details", System.StringComparison.OrdinalIgnoreCase))
                        return Newtonsoft.Json.Linq.JObject.Parse(SkillErrorResponse.Build(
                            SkillErrorCode.SemanticInvalid, "Use terrain action 'clear_vegetation' to clear trees or details.",
                            skill: "terrain", suggestedFixes: new[]
                            {
                                new SuggestedFix { action = "retry", skill = "terrain", args = new { action = "clear_vegetation", mode }, reason = "Clearing vegetation requires the delete action's permission gate." }
                            }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));
                    return TerrainTreesDetails(mode, name, instanceId, path, entityId,
                        prototypeIndex, normalizedX, normalizedZ, widthScale, heightScale, rotation, density, brushSize);

                case "clear_vegetation":
                    if (!string.Equals(mode?.Trim(), "clear_trees", System.StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(mode?.Trim(), "clear_details", System.StringComparison.OrdinalIgnoreCase))
                        return SkillParamUtil.InvalidValueError(mode, "mode", new[] { "clear_trees", "clear_details" });
                    return TerrainTreesDetails(mode, name, instanceId, path, entityId,
                        prototypeIndex, normalizedX, normalizedZ, widthScale, heightScale, rotation, density, brushSize);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        private static object DispatchHeightmap(
            string mode, string name, int instanceId, string path, string entityId,
            float? worldX, float? worldZ, float? normalizedX, float? normalizedZ, float? height,
            int startX, int startZ, float[][] heights, float? radius, float? smoothness)
        {
            string resolvedMode;
            if (!string.IsNullOrWhiteSpace(mode))
            {
                resolvedMode = mode.Trim().ToLowerInvariant();
            }
            else if (heights != null)
            {
                resolvedMode = "set_batch";
            }
            else if (worldX.HasValue || worldZ.HasValue)
            {
                resolvedMode = "get";
            }
            else if (radius.HasValue || smoothness.HasValue)
            {
                resolvedMode = "add_hill";
            }
            else
            {
                resolvedMode = "set";
            }

            switch (resolvedMode)
            {
                case "get":
                    if (!worldX.HasValue) return Validate.Required(null, "worldX");
                    if (!worldZ.HasValue) return Validate.Required(null, "worldZ");
                    return TerrainGetHeight(worldX.Value, worldZ.Value, name, instanceId, path, entityId);

                case "set":
                    if (!normalizedX.HasValue) return Validate.Required(null, "normalizedX");
                    if (!normalizedZ.HasValue) return Validate.Required(null, "normalizedZ");
                    if (!height.HasValue) return Validate.Required(null, "height");
                    return TerrainSetHeight(normalizedX.Value, normalizedZ.Value, height.Value, name, instanceId, path, entityId);

                case "set_batch":
                    return TerrainSetHeightsBatch(startX, startZ, heights, name, instanceId, path, entityId);

                case "add_hill":
                    if (!normalizedX.HasValue) return Validate.Required(null, "normalizedX");
                    if (!normalizedZ.HasValue) return Validate.Required(null, "normalizedZ");
                    return TerrainAddHill(normalizedX.Value, normalizedZ.Value, radius ?? 0.2f, height ?? 0.5f, smoothness ?? 1f, name, instanceId, path, entityId);

                default:
                    return SkillParamUtil.InvalidValueError(mode, "mode", HeightmapModes);
            }
        }

        private static object ExecuteHeightmapItemsBatch(string items, string defaultName, int defaultInstanceId, string defaultPath, string defaultEntityId)
        {
            return BatchExecutor.Execute<TerrainHeightmapItem>(
                items,
                item =>
                {
                    bool itemHasLocator = !string.IsNullOrEmpty(item.name) || item.instanceId != 0 ||
                                          !string.IsNullOrEmpty(item.path) || UnityObjectIdUtility.IsGivenEntityId(item.entityId);
                    var tName = itemHasLocator ? item.name : defaultName;
                    var tId = itemHasLocator ? item.instanceId : defaultInstanceId;
                    var tPath = itemHasLocator ? item.path : defaultPath;
                    var tEntityId = itemHasLocator ? item.entityId : defaultEntityId;
                    return DispatchHeightmap(
                        item.mode, tName, tId, tPath, tEntityId,
                        item.worldX, item.worldZ, item.normalizedX, item.normalizedZ, item.height,
                        item.startX ?? 0, item.startZ ?? 0, item.heights, item.radius, item.smoothness);
                },
                item => item.mode ?? (item.heights != null ? "set_batch" : (item.radius.HasValue ? "add_hill" : "set")));
        }

        // ============================================================
        // Action implementations (non-skill C# helpers)
        // ============================================================

        public static object TerrainCreate(
            string name = "Terrain",
            int width = 500,
            int length = 500,
            int height = 100,
            int heightmapResolution = 513,
            float x = 0, float y = 0, float z = 0)
        {
            var terrainData = new TerrainData();
            terrainData.heightmapResolution = heightmapResolution;
            terrainData.size = new Vector3(width, height, length);

            var assetPath = $"Assets/{name}_Data.asset";
            assetPath = AssetDatabase.GenerateUniqueAssetPath(assetPath);
            AssetDatabase.CreateAsset(terrainData, assetPath);

            var terrainGO = Terrain.CreateTerrainGameObject(terrainData);
            terrainGO.name = name;
            terrainGO.transform.position = new Vector3(x, y, z);

            Undo.RegisterCreatedObjectUndo(terrainGO, "Create Terrain");
            WorkflowManager.SnapshotObject(terrainGO, SnapshotType.Created);
            AssetDatabase.SaveAssets();

            return new
            {
                success = true,
                name = terrainGO.name,
                entityId = UnityObjectIdUtility.GetEntityId(terrainGO),
                instanceId = UnityObjectIdUtility.GetObjectId(terrainGO),
                terrainDataPath = assetPath,
                size = new { width, length, height },
                position = new { x, y, z }
            };
        }

        public static object TerrainGetInfo(string name = null, int instanceId = 0, string path = null, string entityId = null,
            float? worldX = null, float? worldZ = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var data = terrain.terrainData;
            var layers = new List<object>();

            if (data.terrainLayers != null)
            {
                foreach (var layer in data.terrainLayers)
                {
                    if (layer != null)
                    {
                        layers.Add(new
                        {
                            name = layer.name,
                            diffuseTexture = layer.diffuseTexture?.name,
                            tileSize = new { x = layer.tileSize.x, y = layer.tileSize.y }
                        });
                    }
                }
            }

            object sampledHeight = null;
            if (worldX.HasValue && worldZ.HasValue)
            {
                var h = terrain.SampleHeight(new Vector3(worldX.Value, 0, worldZ.Value));
                sampledHeight = new { worldX = worldX.Value, worldZ = worldZ.Value, height = h, worldY = h + terrain.transform.position.y };
            }

            return new
            {
                success = true,
                name = terrain.name,
                entityId = UnityObjectIdUtility.GetEntityId(terrain.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(terrain.gameObject),
                position = new { x = terrain.transform.position.x, y = terrain.transform.position.y, z = terrain.transform.position.z },
                size = new { width = data.size.x, height = data.size.y, length = data.size.z },
                heightmapResolution = data.heightmapResolution,
                alphamapResolution = data.alphamapResolution,
                detailResolution = data.detailResolution,
                terrainLayerCount = data.terrainLayers?.Length ?? 0,
                layers,
                treePrototypeCount = data.treePrototypes?.Length ?? 0,
                treeInstanceCount = data.treeInstanceCount,
                detailPrototypeCount = data.detailPrototypes?.Length ?? 0,
                sampledHeight
            };
        }

        public static object TerrainGetHeight(float worldX, float worldZ, string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var height = terrain.SampleHeight(new Vector3(worldX, 0, worldZ));

            return new
            {
                success = true,
                worldX,
                worldZ,
                height,
                worldY = height + terrain.transform.position.y
            };
        }

        public static object TerrainSetHeight(
            float normalizedX, float normalizedZ, float height,
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var data = terrain.terrainData;
            WorkflowManager.SnapshotObject(data);
            Undo.RegisterCompleteObjectUndo(data, "Set Terrain Height");

            int resolution = data.heightmapResolution;
            int x = Mathf.Clamp(Mathf.RoundToInt(normalizedX * (resolution - 1)), 0, resolution - 1);
            int z = Mathf.Clamp(Mathf.RoundToInt(normalizedZ * (resolution - 1)), 0, resolution - 1);

            float[,] heights = data.GetHeights(x, z, 1, 1);
            heights[0, 0] = Mathf.Clamp01(height);
            data.SetHeights(x, z, heights);

            return new
            {
                success = true,
                normalizedX,
                normalizedZ,
                height = Mathf.Clamp01(height),
                pixelX = x,
                pixelZ = z
            };
        }

        public static object TerrainSetHeightsBatch(
            int startX, int startZ,
            float[][] heights,
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            if (heights == null || heights.Length == 0 || heights[0] == null || heights[0].Length == 0)
                return new { success = false, error = "Heights array is empty" };

            var data = terrain.terrainData;
            WorkflowManager.SnapshotObject(data);
            Undo.RegisterCompleteObjectUndo(data, "Set Terrain Heights Batch");

            int zSize = heights.Length;
            int xSize = heights[0].Length;
            int resolution = data.heightmapResolution;

            startX = Mathf.Clamp(startX, 0, resolution - 1);
            startZ = Mathf.Clamp(startZ, 0, resolution - 1);

            xSize = Mathf.Min(xSize, resolution - startX);
            zSize = Mathf.Min(zSize, resolution - startZ);

            float[,] heightData = new float[zSize, xSize];
            for (int z = 0; z < zSize; z++)
            {
                for (int x = 0; x < xSize; x++)
                {
                    if (heights[z] != null && x < heights[z].Length)
                        heightData[z, x] = Mathf.Clamp01(heights[z][x]);
                }
            }

            data.SetHeights(startX, startZ, heightData);

            return new
            {
                success = true,
                startX,
                startZ,
                modifiedWidth = xSize,
                modifiedLength = zSize,
                totalPointsModified = xSize * zSize
            };
        }

        public static object TerrainAddHill(
            float normalizedX, float normalizedZ,
            float radius = 0.2f,
            float height = 0.5f,
            float smoothness = 1f,
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var data = terrain.terrainData;
            WorkflowManager.SnapshotObject(data);
            Undo.RegisterCompleteObjectUndo(data, "Add Hill to Terrain");

            int resolution = data.heightmapResolution;
            int centerX = Mathf.RoundToInt(normalizedX * (resolution - 1));
            int centerZ = Mathf.RoundToInt(normalizedZ * (resolution - 1));
            int radiusPixels = Mathf.Max(1, Mathf.RoundToInt(radius * resolution));

            int startX = Mathf.Max(0, centerX - radiusPixels);
            int startZ = Mathf.Max(0, centerZ - radiusPixels);
            int endX = Mathf.Min(resolution - 1, centerX + radiusPixels);
            int endZ = Mathf.Min(resolution - 1, centerZ + radiusPixels);

            int width = endX - startX + 1;
            int length = endZ - startZ + 1;

            float[,] heights = data.GetHeights(startX, startZ, width, length);

            // Add a hill with a smooth falloff
            for (int z = 0; z < length; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int worldX = startX + x;
                    int worldZ = startZ + z;

                    float dx = (worldX - centerX) / (float)radiusPixels;
                    float dz = (worldZ - centerZ) / (float)radiusPixels;
                    float distance = Mathf.Sqrt(dx * dx + dz * dz);

                    if (distance <= 1f)
                    {
                        // Smooth falloff via cosine interpolation
                        float falloff = Mathf.Pow(Mathf.Cos(distance * Mathf.PI * 0.5f), smoothness);
                        float addHeight = height * falloff;
                        heights[z, x] = Mathf.Clamp01(heights[z, x] + addHeight);
                    }
                }
            }

            data.SetHeights(startX, startZ, heights);

            return new
            {
                success = true,
                centerX = normalizedX,
                centerZ = normalizedZ,
                radius,
                height,
                affectedArea = new { startX, startZ, width, length }
            };
        }

        public static object TerrainGeneratePerlin(
            float scale = 20f,
            float heightMultiplier = 0.3f,
            int octaves = 4,
            float persistence = 0.5f,
            float lacunarity = 2f,
            int seed = 0,
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var data = terrain.terrainData;
            WorkflowManager.SnapshotObject(data);
            Undo.RegisterCompleteObjectUndo(data, "Generate Perlin Terrain");

            int resolution = data.heightmapResolution;
            float[,] heights = new float[resolution, resolution];

            // Seed keeps the result reproducible
            System.Random random = seed != 0 ? new System.Random(seed) : new System.Random();
            float offsetX = random.Next(-10000, 10000);
            float offsetZ = random.Next(-10000, 10000);

            for (int z = 0; z < resolution; z++)
            {
                for (int x = 0; x < resolution; x++)
                {
                    float amplitude = 1f;
                    float frequency = 1f;
                    float noiseHeight = 0f;

                    // Stack multiple octaves of Perlin noise
                    for (int i = 0; i < octaves; i++)
                    {
                        float sampleX = (x / (float)resolution * scale + offsetX) * frequency;
                        float sampleZ = (z / (float)resolution * scale + offsetZ) * frequency;

                        float perlinValue = Mathf.PerlinNoise(sampleX, sampleZ) * 2f - 1f;
                        noiseHeight += perlinValue * amplitude;

                        amplitude *= persistence;
                        frequency *= lacunarity;
                    }

                    heights[z, x] = Mathf.Clamp01(noiseHeight * heightMultiplier + 0.5f);
                }
            }

            data.SetHeights(0, 0, heights);

            return new
            {
                success = true,
                resolution,
                scale,
                heightMultiplier,
                octaves,
                persistence,
                lacunarity,
                seed = seed != 0 ? seed : (int?)null
            };
        }
    }
}

// Producer:Betsy
