using UnityEngine;
using UnityEditor;
using System.Linq;
using System.Collections.Generic;

namespace UnitySkills
{
    public static partial class TerrainSkills
    {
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
