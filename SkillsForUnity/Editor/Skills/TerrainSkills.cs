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
    public static class TerrainSkills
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

        public static object TerrainSmooth(
            float normalizedX, float normalizedZ,
            float radius = 0.1f,
            int iterations = 1,
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var data = terrain.terrainData;
            WorkflowManager.SnapshotObject(data);
            Undo.RegisterCompleteObjectUndo(data, "Smooth Terrain");

            int resolution = data.heightmapResolution;
            int centerX = Mathf.RoundToInt(normalizedX * (resolution - 1));
            int centerZ = Mathf.RoundToInt(normalizedZ * (resolution - 1));
            int radiusPixels = Mathf.RoundToInt(radius * resolution);

            int startX = Mathf.Max(1, centerX - radiusPixels);
            int startZ = Mathf.Max(1, centerZ - radiusPixels);
            int endX = Mathf.Min(resolution - 2, centerX + radiusPixels);
            int endZ = Mathf.Min(resolution - 2, centerZ + radiusPixels);

            int width = endX - startX + 1;
            int length = endZ - startZ + 1;

            for (int iter = 0; iter < iterations; iter++)
            {
                float[,] heights = data.GetHeights(startX - 1, startZ - 1, width + 2, length + 2);
                float[,] smoothed = new float[length, width];

                for (int z = 0; z < length; z++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        // Average with the surrounding 8-neighborhood
                        float sum = 0f;
                        for (int dz = 0; dz <= 2; dz++)
                        {
                            for (int dx = 0; dx <= 2; dx++)
                            {
                                sum += heights[z + dz, x + dx];
                            }
                        }
                        smoothed[z, x] = sum / 9f;
                    }
                }

                data.SetHeights(startX, startZ, smoothed);
            }

            return new
            {
                success = true,
                centerX = normalizedX,
                centerZ = normalizedZ,
                radius,
                iterations,
                affectedArea = new { startX, startZ, width, length }
            };
        }

        public static object TerrainFlatten(
            float normalizedX, float normalizedZ,
            float targetHeight = 0.5f,
            float radius = 0.1f,
            float strength = 1f,
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var data = terrain.terrainData;
            WorkflowManager.SnapshotObject(data);
            Undo.RegisterCompleteObjectUndo(data, "Flatten Terrain");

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
                        float falloff = Mathf.Cos(distance * Mathf.PI * 0.5f);
                        heights[z, x] = Mathf.Lerp(heights[z, x], targetHeight, strength * falloff);
                    }
                }
            }

            data.SetHeights(startX, startZ, heights);

            return new
            {
                success = true,
                centerX = normalizedX,
                centerZ = normalizedZ,
                targetHeight,
                radius,
                strength
            };
        }

        public static object TerrainPaintTexture(
            float normalizedX, float normalizedZ,
            int layerIndex,
            float strength = 1f,
            int brushSize = 10,
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var data = terrain.terrainData;

            // A negative index used to pass this check, repaint every layer toward zero, then crash reading the name.
            if (data.terrainLayers == null || layerIndex < 0 || layerIndex >= data.terrainLayers.Length)
                return new
                {
                    success = false,
                    error = $"Layer index {layerIndex} out of range. Terrain has {data.terrainLayers?.Length ?? 0} layers.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "layerIndex",
                };

            WorkflowManager.SnapshotObject(data);
            Undo.RegisterCompleteObjectUndo(data, "Paint Terrain Texture");

            int alphamapRes = data.alphamapResolution;
            int centerX = Mathf.RoundToInt(normalizedX * (alphamapRes - 1));
            int centerZ = Mathf.RoundToInt(normalizedZ * (alphamapRes - 1));

            int halfBrush = Mathf.Max(1, brushSize / 2);
            int startX = Mathf.Clamp(centerX - halfBrush, 0, alphamapRes - 1);
            int startZ = Mathf.Clamp(centerZ - halfBrush, 0, alphamapRes - 1);
            int endX = Mathf.Clamp(centerX + halfBrush, 0, alphamapRes - 1);
            int endZ = Mathf.Clamp(centerZ + halfBrush, 0, alphamapRes - 1);

            int width = endX - startX + 1;
            int height = endZ - startZ + 1;

            float[,,] alphamaps = data.GetAlphamaps(startX, startZ, width, height);
            int layerCount = alphamaps.GetLength(2);

            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    // Apply the brush with falloff
                    float dist = Vector2.Distance(new Vector2(x, z), new Vector2(width / 2f, height / 2f));
                    float falloff = Mathf.Clamp01(1f - dist / halfBrush);
                    float paintStrength = strength * falloff;

                    // Reduce other layers' weight, raise the target layer's
                    for (int l = 0; l < layerCount; l++)
                    {
                        if (l == layerIndex)
                            alphamaps[z, x, l] = Mathf.Lerp(alphamaps[z, x, l], 1f, paintStrength);
                        else
                            alphamaps[z, x, l] = Mathf.Lerp(alphamaps[z, x, l], 0f, paintStrength);
                    }

                    // Alphamap requires each pixel's per-layer weights to sum to 1; must renormalize after editing
                    float sum = 0;
                    for (int l = 0; l < layerCount; l++) sum += alphamaps[z, x, l];
                    if (sum > 0)
                    {
                        for (int l = 0; l < layerCount; l++) alphamaps[z, x, l] /= sum;
                    }
                }
            }

            data.SetAlphamaps(startX, startZ, alphamaps);

            return new
            {
                success = true,
                layerIndex,
                layerName = data.terrainLayers[layerIndex]?.name,
                centerX,
                centerZ,
                brushSize,
                strength
            };
        }

        public static object TerrainTreesDetails(
            string mode, string name, int instanceId, string path, string entityId,
            int? prototypeIndex, float? normalizedX, float? normalizedZ,
            float widthScale, float heightScale, float rotation, int density, int brushSize)
        {
            var (terrain, findError) = FindTerrain(name, instanceId, path, entityId);
            if (findError != null)
                return findError;

            var data = terrain.terrainData;
            var resolvedMode = string.IsNullOrWhiteSpace(mode) ? "info" : mode.Trim().ToLowerInvariant();

            switch (resolvedMode)
            {
                case "info":
                {
                    var treePrototypes = (data.treePrototypes ?? System.Array.Empty<TreePrototype>())
                        .Select((p, idx) => new { index = idx, prefab = p.prefab != null ? p.prefab.name : null })
                        .ToArray();
                    var detailPrototypes = (data.detailPrototypes ?? System.Array.Empty<DetailPrototype>())
                        .Select((p, idx) => new
                        {
                            index = idx,
                            prototype = p.prototype != null ? p.prototype.name : null,
                            prototypeTexture = p.prototypeTexture != null ? p.prototypeTexture.name : null,
                            usePrototypeMesh = p.usePrototypeMesh
                        })
                        .ToArray();

                    return new
                    {
                        success = true,
                        mode = "info",
                        treePrototypeCount = treePrototypes.Length,
                        treePrototypes,
                        treeInstanceCount = data.treeInstanceCount,
                        detailPrototypeCount = detailPrototypes.Length,
                        detailPrototypes,
                        detailResolution = data.detailResolution
                    };
                }

                case "add_tree":
                {
                    int protoCount = data.treePrototypes?.Length ?? 0;
                    int idx = prototypeIndex ?? 0;
                    if (protoCount == 0 || idx < 0 || idx >= protoCount)
                        return new
                        {
                            success = false,
                            error = $"Tree prototype index {idx} out of range. Terrain has {protoCount} tree prototypes.",
                            errorCode = SkillParamUtil.SemanticInvalidCode,
                            parameter = "prototypeIndex"
                        };
                    if (!normalizedX.HasValue) return Validate.Required(null, "normalizedX");
                    if (!normalizedZ.HasValue) return Validate.Required(null, "normalizedZ");

                    float nx = Mathf.Clamp01(normalizedX.Value);
                    float nz = Mathf.Clamp01(normalizedZ.Value);
                    float ny = data.GetInterpolatedHeight(nx, nz) / Mathf.Max(0.0001f, data.size.y);

                    WorkflowManager.SnapshotObject(data);
                    Undo.RegisterCompleteObjectUndo(data, "Add Terrain Tree");
                    var tree = new TreeInstance
                    {
                        prototypeIndex = idx,
                        position = new Vector3(nx, ny, nz),
                        widthScale = widthScale,
                        heightScale = heightScale,
                        rotation = rotation * Mathf.Deg2Rad,
                        color = Color.white,
                        lightmapColor = Color.white
                    };
                    terrain.AddTreeInstance(tree);
                    terrain.Flush();

                    return new
                    {
                        success = true,
                        mode = "add_tree",
                        prototypeIndex = idx,
                        treePrototypeCount = protoCount,
                        treeInstanceCount = data.treeInstanceCount,
                        detailPrototypeCount = data.detailPrototypes?.Length ?? 0,
                        detailResolution = data.detailResolution
                    };
                }

                case "clear_trees":
                {
                    int removed = data.treeInstanceCount;
                    WorkflowManager.SnapshotObject(data);
                    Undo.RegisterCompleteObjectUndo(data, "Clear Terrain Trees");
                    data.treeInstances = System.Array.Empty<TreeInstance>();
                    terrain.Flush();

                    return new
                    {
                        success = true,
                        mode = "clear_trees",
                        removed,
                        treePrototypeCount = data.treePrototypes?.Length ?? 0,
                        treeInstanceCount = data.treeInstanceCount,
                        detailPrototypeCount = data.detailPrototypes?.Length ?? 0,
                        detailResolution = data.detailResolution
                    };
                }

                case "set_detail":
                {
                    int detailCount = data.detailPrototypes?.Length ?? 0;
                    int idx = prototypeIndex ?? 0;
                    if (detailCount == 0 || idx < 0 || idx >= detailCount)
                        return new
                        {
                            success = false,
                            error = $"Detail prototype index {idx} out of range. Terrain has {detailCount} detail prototypes.",
                            errorCode = SkillParamUtil.SemanticInvalidCode,
                            parameter = "prototypeIndex"
                        };
                    if (!normalizedX.HasValue) return Validate.Required(null, "normalizedX");
                    if (!normalizedZ.HasValue) return Validate.Required(null, "normalizedZ");

                    int detailRes = data.detailResolution;
                    if (detailRes <= 0)
                        return new { success = false, error = "Terrain detailResolution is 0." };

                    int cx = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(normalizedX.Value) * (detailRes - 1)), 0, detailRes - 1);
                    int cz = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(normalizedZ.Value) * (detailRes - 1)), 0, detailRes - 1);
                    int half = Mathf.Max(0, brushSize / 2);
                    int sx = Mathf.Clamp(cx - half, 0, detailRes - 1);
                    int sz = Mathf.Clamp(cz - half, 0, detailRes - 1);
                    int ex = Mathf.Clamp(cx + half, 0, detailRes - 1);
                    int ez = Mathf.Clamp(cz + half, 0, detailRes - 1);
                    int w = ex - sx + 1;
                    int h = ez - sz + 1;
                    int clampedDensity = Mathf.Max(0, density);

                    WorkflowManager.SnapshotObject(data);
                    Undo.RegisterCompleteObjectUndo(data, "Paint Terrain Detail");
                    var layer = data.GetDetailLayer(sx, sz, w, h, idx);
                    for (int dz = 0; dz < h; dz++)
                        for (int dx = 0; dx < w; dx++)
                            layer[dz, dx] = clampedDensity;
                    data.SetDetailLayer(sx, sz, idx, layer);
                    terrain.Flush();

                    return new
                    {
                        success = true,
                        mode = "set_detail",
                        prototypeIndex = idx,
                        density = clampedDensity,
                        treePrototypeCount = data.treePrototypes?.Length ?? 0,
                        treeInstanceCount = data.treeInstanceCount,
                        detailPrototypeCount = detailCount,
                        detailResolution = detailRes
                    };
                }

                case "clear_details":
                {
                    int detailCount = data.detailPrototypes?.Length ?? 0;
                    int detailRes = data.detailResolution;
                    if (prototypeIndex.HasValue && (prototypeIndex.Value < 0 || prototypeIndex.Value >= detailCount))
                        return new
                        {
                            success = false,
                            error = $"Detail prototype index {prototypeIndex.Value} out of range. Terrain has {detailCount} detail prototypes.",
                            errorCode = SkillParamUtil.SemanticInvalidCode,
                            parameter = "prototypeIndex"
                        };

                    WorkflowManager.SnapshotObject(data);
                    Undo.RegisterCompleteObjectUndo(data, "Clear Terrain Details");
                    if (detailRes > 0 && detailCount > 0)
                    {
                        var zeros = new int[detailRes, detailRes];
                        if (prototypeIndex.HasValue)
                            data.SetDetailLayer(0, 0, prototypeIndex.Value, zeros);
                        else
                            for (int i = 0; i < detailCount; i++)
                                data.SetDetailLayer(0, 0, i, zeros);
                    }
                    terrain.Flush();

                    return new
                    {
                        success = true,
                        mode = "clear_details",
                        treePrototypeCount = data.treePrototypes?.Length ?? 0,
                        treeInstanceCount = data.treeInstanceCount,
                        detailPrototypeCount = detailCount,
                        detailResolution = detailRes
                    };
                }

                default:
                    return SkillParamUtil.InvalidValueError(mode, "mode", TreesDetailsModes);
            }
        }

        /// <summary>
        /// The terrain the locators name (entityId, instanceId, path, name, as GameObjectFinder orders them), or with no
        /// locator at all the first terrain in the open scenes. A locator that names nothing is an error, never that fallback.
        /// </summary>
        private static (Terrain terrain, object error) FindTerrain(string name, int instanceId, string path, string entityId)
        {
            if (string.IsNullOrEmpty(name) && instanceId == 0 && string.IsNullOrEmpty(path) && !UnityObjectIdUtility.IsGivenEntityId(entityId))
            {
                var any = UnityEngine.Object.FindAnyObjectByType<Terrain>();
                if (any == null)
                    return (null, new { success = false, error = "Terrain not found; create one with terrain (action='create') first." });
                return (any, null);
            }

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null)
                return (null, error);

            var terrain = go.GetComponent<Terrain>();
            if (terrain == null)
                return (null, new { success = false, error = $"No Terrain component on {go.name}; create one with terrain (action='create') first." });
            return (terrain, null);
        }
    }
}

// Producer:Betsy
