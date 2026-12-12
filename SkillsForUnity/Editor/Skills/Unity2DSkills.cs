using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.U2D;
using UnitySkills.Internal;
using Object = UnityEngine.Object;
#if COM_UNITY_MODULES_TILEMAP
using UnityEngine.Tilemaps;
#endif

namespace UnitySkills
{
    public static class Unity2DSkills
    {
        private const string TilemapPackage = "com.unity.modules.tilemap";
        private const string PhysicsPackage = "com.unity.modules.physics2d";
        private const string PipelinePackage = "com.unity.render-pipelines.universal";
        private const string SortingKey = "unity2d.sortingLayers";
        private const string CollisionKey = "unity2d.collisionMatrix";
        private const int MaxCells = 16384;

        [InitializeOnLoadMethod]
        private static void RegisterRestorers()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;
            WorkflowSettingRestorerRegistry.Register(SortingKey, CaptureSortingLayers, RestoreSortingLayers);
#if COM_UNITY_MODULES_PHYSICS2D
            WorkflowSettingRestorerRegistry.Register(CollisionKey, CaptureCollisionMatrix, RestoreCollisionMatrix);
#endif
        }

        [UnitySkill("unity_2d", "Inspect and edit Tilemaps, Sprite Atlases, 2D collision settings, URP Light2D and sorting layers.",
            Category = SkillCategory.Unity2D, Operation = SkillOperation.Query | SkillOperation.Modify,
            Tags = new[] { "2d", "tilemap", "sprite atlas", "physics2d", "sorting layer", "light2d" })]
        [SkillAction("tilemap_query", "Read the occupied cells and tile asset paths on a Tilemap. Paginate with offset and limit.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            RequiresPackages = new[] { TilemapPackage },
            Params = new[] { "name", "path", "instanceId", "entityId", "offset", "limit" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "bounds", "tiles", "totalOccupied", "hasMore", "nextOffset" })]
        [SkillAction("tilemap_paint", "Paint a tile or rectangle at x, y, z, or give items with per-cell tilePath overrides. Width and height define the rectangle.",
            Operation = SkillOperation.Modify, MutatesScene = true, TracksWorkflow = true, SupportsBatchItems = true,
            RequiresPackages = new[] { TilemapPackage },
            Params = new[] { "name", "path", "instanceId", "entityId", "x", "y", "z", "width", "height", "tilePath", "items" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "changed", "painted" }, BatchOutputs = new[] { "changed", "painted" })]
        [SkillAction("tilemap_clear", "Clear all tiles from a Tilemap. The Tilemap and its components are kept.",
            Operation = SkillOperation.Delete, MutatesScene = true, TracksWorkflow = true,
            RequiresPackages = new[] { TilemapPackage },
            Params = new[] { "name", "path", "instanceId", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "cleared", "usedTiles" })]
        [SkillAction("sprite_atlas", "Read, create, add or remove packables, or pack a Sprite Atlas preview.",
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify, MutatesAssets = true, TracksWorkflow = true,
            Params = new[] { "assetPath", "mode", "packables" }, RequiredParams = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "packables", "spriteCount" })]
        [SkillAction("physics2d_query", "Raycast or overlap a circle against the active Physics2D scene. Coordinates are world space.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            RequiresPackages = new[] { PhysicsPackage },
            Params = new[] { "mode", "originX", "originY", "directionX", "directionY", "distance", "radius", "layerMask", "limit" },
            Outputs = new[] { "hits", "count" })]
        [SkillAction("physics2d_layer_matrix", "Inspect the collision setting between two layers, or set enableCollision for that pair.",
            Operation = SkillOperation.Query | SkillOperation.Modify, MutatesAssets = true, TracksWorkflow = true,
            RequiresPackages = new[] { PhysicsPackage }, Params = new[] { "layer1", "layer2", "enableCollision" },
            Outputs = new[] { "layer1", "layer2", "collisionEnabled" })]
        [SkillAction("light2d_configure", "Add or configure a URP Light2D on a GameObject. Accepts lightType, intensity, HTML color and sortingLayers.",
            Operation = SkillOperation.Modify, MutatesScene = true, TracksWorkflow = true, RequiresPackages = new[] { PipelinePackage },
            Params = new[] { "name", "path", "entityId", "instanceId", "lightType", "intensity", "color", "sortingLayers" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "gameObject", "lightType", "intensity", "color", "sortingLayers" })]
        [SkillAction("sorting_layer", "List layers, add a new sorting layer, or assign a layer and order to SortingGroup or SpriteRenderer.",
            Operation = SkillOperation.Query | SkillOperation.Modify, MutatesScene = true, MutatesAssets = true, TracksWorkflow = true,
            Params = new[] { "mode", "layerName", "sortingOrder", "componentType", "name", "path", "entityId", "instanceId" },
            Outputs = new[] { "layers", "layerName", "sortingOrder", "gameObject" })]
        public static object Manage(string action,
            string name = null, string path = null, string entityId = null, int instanceId = 0,
            [SkillParam("Sprite Atlas: get/create/add/remove/pack. 2D query: raycast/overlap. Sorting layer: list/add/set.")] string mode = null,
            string tilePath = null, int x = 0, int y = 0, int z = 0, int width = 1, int height = 1,
            [SkillParam("Tile coordinates with x, y, z and optional tilePath overriding the top-level tilePath.")] TilePlacement[] items = null,
            int offset = 0, int limit = 100, string assetPath = null,
            [SkillParam("Sprite or Texture2D asset paths or asset folders to add or remove.")] string[] packables = null,
            float originX = 0f, float originY = 0f, float directionX = 1f, float directionY = 0f,
            float distance = 1000f, float radius = 1f, int layerMask = -1,
            int layer1 = -1, int layer2 = -1, bool? enableCollision = null, string lightType = null,
            float? intensity = null, string color = null, string[] sortingLayers = null, string layerName = null,
            int? sortingOrder = null, string componentType = "SpriteRenderer")
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "tilemap_query":
                case "tilemap_paint":
                case "tilemap_clear":
#if COM_UNITY_MODULES_TILEMAP
                    return TilemapAction(action.Trim().ToLowerInvariant(), name, path, entityId, instanceId, tilePath,
                        x, y, z, width, height, items, offset, limit);
#else
                    return Missing(TilemapPackage);
#endif
                case "sprite_atlas":
                    return SpriteAtlasAction(assetPath, mode, packables);
                case "physics2d_query":
#if COM_UNITY_MODULES_PHYSICS2D
                    return QueryPhysics(mode, originX, originY, directionX, directionY, distance, radius, layerMask, limit);
#else
                    return Missing(PhysicsPackage);
#endif
                case "physics2d_layer_matrix":
#if COM_UNITY_MODULES_PHYSICS2D
                    return CollisionMatrix(layer1, layer2, enableCollision);
#else
                    return Missing(PhysicsPackage);
#endif
                case "light2d_configure":
                    return Light(name, path, entityId, instanceId, lightType, intensity, color, sortingLayers);
                case "sorting_layer":
                    return Sort(mode, layerName, sortingOrder, componentType, name, path, entityId, instanceId);
                default:
                    return Bad($"Unknown unity_2d action '{action}'.");
            }
        }

        public sealed class TilePlacement
        {
            public int x { get; set; }
            public int y { get; set; }
            public int z { get; set; }
            public string tilePath { get; set; }
        }

#if COM_UNITY_MODULES_TILEMAP
        private static object TilemapAction(string action, string name, string path, string entityId, int instanceId, string tilePath,
            int x, int y, int z, int width, int height, TilePlacement[] items, int offset, int limit)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;
            var map = go.GetComponent<Tilemap>();
            if (map == null) return Bad("The GameObject needs a Tilemap component.");
            if (action == "tilemap_query") return QueryTiles(map, offset, limit);
            if (action == "tilemap_clear")
            {
                WorkflowManager.SnapshotObject(map);
                Undo.RegisterCompleteObjectUndo(map, "Clear Tilemap");
                map.ClearAllTiles();
                EditorUtility.SetDirty(map);
                PrefabUtility.RecordPrefabInstancePropertyModifications(map);
                return new { cleared = true, usedTiles = map.GetUsedTilesCount() };
            }

            if (items == null)
            {
                if (width < 1 || height < 1 || (long)width * height > MaxCells || (long)x + width - 1 > int.MaxValue ||
                    (long)y + height - 1 > int.MaxValue)
                    return Bad($"The rectangle must contain 1 to {MaxCells} cells.");
                items = new TilePlacement[width * height];
                for (int i = 0; i < items.Length; i++)
                    items[i] = new TilePlacement { x = x + i % width, y = y + i / width, z = z };
            }
            if (items.Length == 0 || items.Length > MaxCells) return Bad($"Supply 1 to {MaxCells} tile placements.");

            var positions = new Vector3Int[items.Length];
            var tiles = new TileBase[items.Length];
            var cached = new Dictionary<string, TileBase>(StringComparer.Ordinal);
            var unique = new HashSet<Vector3Int>();
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                if (item == null) return Bad($"items[{i}] needs tile coordinates.");
                var asset = item.tilePath ?? tilePath;
                if (Validate.Required(asset, "tilePath") is object required) return required;
                if (!cached.TryGetValue(asset, out var tile))
                {
                    if (Validate.SafePath(asset, "tilePath") is object pathError) return pathError;
                    tile = AssetDatabase.LoadAssetAtPath<TileBase>(asset);
                    if (tile == null) return Bad($"Tile asset not found: '{asset}'.");
                    cached[asset] = tile;
                }
                var cell = new Vector3Int(item.x, item.y, item.z);
                if (!unique.Add(cell)) return Bad($"Provide only one tile for cell {cell}.");
                positions[i] = cell;
                tiles[i] = tile;
            }

            WorkflowManager.SnapshotObject(map);
            Undo.RegisterCompleteObjectUndo(map, "Paint Tilemap");
            map.SetTiles(positions, tiles);
            EditorUtility.SetDirty(map);
            PrefabUtility.RecordPrefabInstancePropertyModifications(map);
            return new { changed = positions.Length, painted = positions.Count(cell => map.HasTile(cell)) };
        }

        private static object QueryTiles(Tilemap map, int offset, int limit)
        {
            if (Validate.InRange(limit, 1, 1000, "limit") is object limitError) return limitError;
            if (offset < 0) return Bad("offset must be nonnegative.");
            var bounds = map.cellBounds;
            var tiles = new List<object>();
            int totalOccupied = 0;
            if (bounds.size.x > 0 && bounds.size.y > 0 && bounds.size.z > 0)
            {
                for (int z = bounds.min.z; z < bounds.max.z; z++)
                {
                    for (int y = bounds.min.y; y < bounds.max.y; y++)
                    {
                        for (int x = bounds.min.x; x < bounds.max.x; x++)
                        {
                            var cell = new Vector3Int(x, y, z);
                            var tile = map.GetTile(cell);
                            if (tile == null) continue;
                            if (totalOccupied >= offset && tiles.Count < limit)
                            {
                                tiles.Add(new
                                {
                                    cell.x,
                                    cell.y,
                                    cell.z,
                                    name = tile.name,
                                    tilePath = AssetDatabase.GetAssetPath(tile)
                                });
                            }
                            totalOccupied++;
                        }
                    }
                }
            }

            bool hasMore = offset + tiles.Count < totalOccupied;
            return new
            {
                bounds = new { min = Coordinates(bounds.min), size = Coordinates(bounds.size) },
                tiles,
                offset,
                limit,
                totalOccupied,
                hasMore,
                nextOffset = hasMore ? (int?)(offset + tiles.Count) : null
            };
        }

        private static object Coordinates(Vector3Int point) => new { point.x, point.y, point.z };
#endif

        private static object SpriteAtlasAction(string assetPath, string mode, string[] packables)
        {
            if (Validate.Required(assetPath, "assetPath") is object required) return required;
            if (Validate.SafePath(assetPath, "assetPath") is object pathError) return pathError;
            mode = mode?.Trim().ToLowerInvariant() ?? "get";
            var modes = new[] { "get", "create", "add", "remove", "pack" };
            if (!modes.Contains(mode)) return SkillParamUtil.InvalidValueError(mode, "mode", modes);
            bool v2 = assetPath.EndsWith(".spriteatlasv2", StringComparison.OrdinalIgnoreCase);
            if (!v2 && !assetPath.EndsWith(".spriteatlas", StringComparison.OrdinalIgnoreCase))
                return Bad("Use a .spriteatlas or .spriteatlasv2 path.");
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(assetPath);
            if (mode == "create" && (atlas != null || File.Exists(assetPath) ||
                !AssetDatabase.IsValidFolder(Path.GetDirectoryName(assetPath)?.Replace('\\', '/'))))
                return Bad("Create the atlas at a new path in an existing Assets folder.");
            if (mode != "create" && atlas == null) return Bad($"Sprite Atlas not found: '{assetPath}'.");
            if (mode != "get" && !assetPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                return Bad("Use an editable Sprite Atlas path under Assets/.");

            if (mode == "pack")
                SpriteAtlasUtility.PackAtlases(new[] { atlas }, EditorUserBuildSettings.activeBuildTarget, false);
            if (mode == "create" || mode == "add" || mode == "remove")
            {
                if (mode != "create" && (packables == null || packables.Length == 0))
                    return Bad("Pass one or more packable asset paths.");
                var objects = new List<Object>();
                foreach (var path in (packables ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal))
                {
                    if (Validate.SafePath(path, "packables") is object packableError) return packableError;
                    var item = AssetDatabase.LoadMainAssetAtPath(path);
                    if (item == null || (!(item is Texture2D) && !(item is Sprite) && !AssetDatabase.IsValidFolder(path)))
                        return Bad($"Packable '{path}' must refer to a Sprite, Texture2D or asset folder.");
                    objects.Add(item);
                }
                if (atlas != null) WorkflowManager.SnapshotObject(atlas);
                if (v2)
                {
                    var native = mode == "create" ? new SpriteAtlasAsset() : SpriteAtlasAsset.Load(assetPath);
                    if (native == null) return Bad("Unity could not read the atlas authoring asset.");
                    if (mode == "remove") native.Remove(objects.ToArray());
                    else if (objects.Count > 0) native.Add(objects.ToArray());
                    SpriteAtlasAsset.Save(native, assetPath);
                    Object.DestroyImmediate(native);
                    AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                    atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(assetPath);
                }
                else
                {
                    if (mode == "create")
                    {
                        atlas = new SpriteAtlas();
                        AssetDatabase.CreateAsset(atlas, assetPath);
                        Undo.RegisterCreatedObjectUndo(atlas, "Create Sprite Atlas");
                    }
                    else Undo.RecordObject(atlas, "Edit Sprite Atlas");
                    if (mode == "remove") atlas.Remove(objects.ToArray());
                    else if (objects.Count > 0) atlas.Add(objects.ToArray());
                    EditorUtility.SetDirty(atlas);
                    AssetDatabase.SaveAssetIfDirty(atlas);
                }
                if (atlas == null) return Bad("Unity did not import a Sprite Atlas at the requested path.");
                if (mode == "create") WorkflowManager.SnapshotCreatedAsset(atlas);
            }
            return new { assetPath, packables = atlas.GetPackables().Where(item => item != null).Select(AssetDatabase.GetAssetPath).ToArray(), atlas.spriteCount };
        }

#if COM_UNITY_MODULES_PHYSICS2D
        private static object QueryPhysics(string mode, float x, float y, float dx, float dy, float distance, float radius, int mask, int limit)
        {
            if (Validate.InRange(limit, 1, 1000, "limit") is object limitError) return limitError;
            var origin = new Vector2(x, y);
            mode = mode?.Trim().ToLowerInvariant() ?? "raycast";
            if (mode == "overlap")
            {
                if (!Finite(radius) || radius < 0 || !Finite(x) || !Finite(y))
                    return Bad("Use finite coordinates and a nonnegative radius.");
                var overlaps = Physics2D.OverlapCircleAll(origin, radius, mask);
                return new { count = overlaps.Length, hits = overlaps.Take(limit).Select(DescribeCollider).ToArray() };
            }
            if (mode != "raycast") return SkillParamUtil.InvalidValueError(mode, "mode", new[] { "raycast", "overlap" });
            if (!Finite(x) || !Finite(y) || !Finite(dx) || !Finite(dy) || (dx == 0 && dy == 0) || !Finite(distance) || distance < 0f)
                return Bad("Use finite coordinates, a nonzero direction and a nonnegative distance.");
            var hits = Physics2D.RaycastAll(origin, new Vector2(dx, dy), distance, mask);
            return new
            {
                count = hits.Length, hits = hits.Take(limit).Select(hit => new
                {
                    collider = DescribeCollider(hit.collider), hit.distance,
                    point = new { hit.point.x, hit.point.y }, normal = new { hit.normal.x, hit.normal.y }
                }).ToArray()
            };
        }

        private static object DescribeCollider(Collider2D collider) => new
        {
            name = collider.name, path = GameObjectFinder.GetPath(collider.gameObject),
            entityId = UnityObjectIdUtility.GetEntityId(collider.gameObject), collider = collider.GetType().Name
        };

        private static object CollisionMatrix(int layer1, int layer2, bool? setting)
        {
            if (Validate.InRange(layer1, 0, 31, "layer1") is object first) return first;
            if (Validate.InRange(layer2, 0, 31, "layer2") is object second) return second;
            if (setting.HasValue)
            {
                if (WorkflowManager.IsRecording)
                    WorkflowManager.SnapshotSetting(CollisionKey, CaptureCollisionMatrix(), "2D Physics: Layer Collision");
                var settings = SettingsAsset("Physics2DSettings");
                if (settings != null) Undo.RecordObject(settings.targetObject, "Set 2D Layer Collision");
                Physics2D.IgnoreLayerCollision(layer1, layer2, !setting.Value);
                if (settings != null) EditorUtility.SetDirty(settings.targetObject);
                AssetDatabase.SaveAssets();
            }
            return new { layer1, layer2, collisionEnabled = !Physics2D.GetIgnoreLayerCollision(layer1, layer2) };
        }

        private static string CaptureCollisionMatrix() =>
            JsonConvert.SerializeObject(Enumerable.Range(0, 32).Select(Physics2D.GetLayerCollisionMask).ToArray(), SkillsCommon.JsonSettings);

        private static bool RestoreCollisionMatrix(string json)
        {
            var masks = JsonConvert.DeserializeObject<int[]>(json, SkillsCommon.JsonSettings);
            if (masks?.Length != 32) return false;
            for (int i = 0; i < masks.Length; i++) Physics2D.SetLayerCollisionMask(i, masks[i]);
            var settings = SettingsAsset("Physics2DSettings");
            if (settings != null) EditorUtility.SetDirty(settings.targetObject);
            AssetDatabase.SaveAssets();
            return true;
        }
#endif

        private static object Light(string name, string path, string entityId, int instanceId,
            string desiredType, float? intensity, string htmlColor, string[] layers)
        {
            var type = SkillsCommon.FindTypeByName("UnityEngine.Rendering.Universal.Light2D");
            if (type == null) return Missing(PipelinePackage);
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;
            var typeProperty = type.GetProperty("lightType");
            var intensityProperty = type.GetProperty("intensity");
            var colorProperty = type.GetProperty("color");
            if (typeProperty == null || intensityProperty == null || colorProperty == null)
                return Bad("This URP version does not expose the expected Light2D properties.");

            object lightType = null;
            if (desiredType != null)
            {
                var values = Enum.GetNames(typeProperty.PropertyType).Where(value => value != "Parametric").ToArray();
                var selected = values.FirstOrDefault(value => string.Equals(value, desiredType, StringComparison.OrdinalIgnoreCase));
                if (selected == null) return SkillParamUtil.InvalidValueError(desiredType, "lightType", values);
                lightType = Enum.Parse(typeProperty.PropertyType, selected);
            }
            if (intensity.HasValue && (!Finite(intensity.Value) || intensity.Value < 0f)) return Bad("intensity must be finite and nonnegative.");
            Color color = default;
            if (htmlColor != null && !ColorUtility.TryParseHtmlString(htmlColor, out color)) return Bad("Use an HTML color such as #FFE080.");
            int[] layerIds = null;
            if (layers != null)
            {
                var known = SortingLayer.layers.ToDictionary(item => item.name, item => item.id, StringComparer.Ordinal);
                if (layers.Any(layer => layer == null || !known.ContainsKey(layer))) return Bad("Every sortingLayers entry must be an existing sorting layer name.");
                if (type.GetField("m_ApplyToSortingLayers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance) == null)
                    return Bad("This URP version does not expose its Light2D sorting layer selection.");
                layerIds = layers.Select(layer => known[layer]).Distinct().ToArray();
            }

            var light = go.GetComponent(type);
            if (light == null)
            {
                light = Undo.AddComponent(go, type);
                WorkflowManager.SnapshotCreatedComponent(light);
            }
            else
            {
                WorkflowManager.SnapshotObject(light);
                Undo.RecordObject(light, "Configure Light 2D");
            }
            if (lightType != null) typeProperty.SetValue(light, lightType);
            if (intensity.HasValue) intensityProperty.SetValue(light, intensity.Value);
            if (htmlColor != null) colorProperty.SetValue(light, color);
            var serialized = new SerializedObject(light);
            var targetLayers = serialized.FindProperty("m_ApplyToSortingLayers");
            if (layerIds != null)
            {
                targetLayers.arraySize = layerIds.Length;
                for (int i = 0; i < layerIds.Length; i++) targetLayers.GetArrayElementAtIndex(i).intValue = layerIds[i];
                serialized.ApplyModifiedProperties();
            }
            EditorUtility.SetDirty(light);
            PrefabUtility.RecordPrefabInstancePropertyModifications(light);
            return new
            {
                gameObject = go.name, lightType = typeProperty.GetValue(light).ToString(),
                intensity = intensityProperty.GetValue(light), color = "#" + ColorUtility.ToHtmlStringRGBA((Color)colorProperty.GetValue(light)),
                sortingLayers = targetLayers == null ? null : Enumerable.Range(0, targetLayers.arraySize)
                    .Select(i => SortingLayer.IDToName(targetLayers.GetArrayElementAtIndex(i).intValue)).ToArray()
            };
        }

        private static object Sort(string mode, string layerName, int? order, string componentType, string name, string path, string entityId, int instanceId)
        {
            mode = mode?.Trim().ToLowerInvariant() ?? "list";
            if (mode == "list") return DescribeLayers();
            if (mode != "add" && mode != "set") return SkillParamUtil.InvalidValueError(mode, "mode", new[] { "list", "add", "set" });
            if (Validate.Required(layerName, "layerName") is object required) return required;
            var layers = SortingLayer.layers.ToDictionary(layer => layer.name, layer => layer.id, StringComparer.Ordinal);
            if (mode == "add")
            {
                if (string.IsNullOrWhiteSpace(layerName) || layers.ContainsKey(layerName)) return Bad("Choose a unique sorting layer name.");
                var tagManager = SettingsAsset("TagManager");
                var list = tagManager?.FindProperty("m_SortingLayers");
                if (list == null || !list.isArray) return Bad("Unity did not expose the sorting layer list.");
                if (WorkflowManager.IsRecording)
                    WorkflowManager.SnapshotSetting(SortingKey, CaptureSortingLayers(), "Sorting Layers");
                Undo.RegisterCompleteObjectUndo(tagManager.targetObject, "Add Sorting Layer");
                int id;
                do { id = BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0) & int.MaxValue; }
                while (id == 0 || layers.Values.Contains(id));
                int index = list.arraySize;
                list.InsertArrayElementAtIndex(index);
                var element = list.GetArrayElementAtIndex(index);
                WriteSortingLayer(element, new SortingEntry { name = layerName, id = id });
                tagManager.ApplyModifiedProperties();
                AssetDatabase.SaveAssets();
                return DescribeLayers();
            }

            if (!layers.TryGetValue(layerName, out int layerId)) return Bad($"Sorting layer '{layerName}' was not found.");
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;
            if (string.Equals(componentType, "SortingGroup", StringComparison.OrdinalIgnoreCase) && go.TryGetComponent(out SortingGroup sorting))
            {
                WorkflowManager.SnapshotObject(sorting);
                Undo.RecordObject(sorting, "Set Sorting Group Layer");
                sorting.sortingLayerID = layerId;
                if (order.HasValue) sorting.sortingOrder = order.Value;
                PrefabUtility.RecordPrefabInstancePropertyModifications(sorting);
                return new { gameObject = go.name, layerName = sorting.sortingLayerName, sorting.sortingOrder };
            }
            if (string.Equals(componentType, "SpriteRenderer", StringComparison.OrdinalIgnoreCase) && go.TryGetComponent(out SpriteRenderer renderer))
            {
                WorkflowManager.SnapshotObject(renderer);
                Undo.RecordObject(renderer, "Set Sprite Sorting Layer");
                renderer.sortingLayerID = layerId;
                if (order.HasValue) renderer.sortingOrder = order.Value;
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
                return new { gameObject = go.name, layerName = renderer.sortingLayerName, renderer.sortingOrder };
            }
            return Bad("The target needs the selected SortingGroup or SpriteRenderer component.");
        }

        private static object DescribeLayers() => new { layers = SortingLayer.layers.Select(item => new { item.name, item.id, item.value }).ToArray() };

        private sealed class SortingEntry
        {
            public string name;
            public int id;
            public bool locked;
        }

        private static SerializedObject SettingsAsset(string name)
        {
            var settings = AssetDatabase.LoadAllAssetsAtPath($"ProjectSettings/{name}.asset").FirstOrDefault();
            return settings == null ? null : new SerializedObject(settings);
        }

        private static string CaptureSortingLayers()
        {
            var list = SettingsAsset("TagManager")?.FindProperty("m_SortingLayers");
            if (list == null) return null;
            var rows = new SortingEntry[list.arraySize];
            for (int i = 0; i < rows.Length; i++)
            {
                var item = list.GetArrayElementAtIndex(i);
                rows[i] = new SortingEntry
                {
                    name = item.FindPropertyRelative("name").stringValue,
                    id = item.FindPropertyRelative("uniqueID").intValue,
                    locked = item.FindPropertyRelative("locked").boolValue
                };
            }
            return JsonConvert.SerializeObject(rows, SkillsCommon.JsonSettings);
        }

        private static bool RestoreSortingLayers(string json)
        {
            var entries = JsonConvert.DeserializeObject<SortingEntry[]>(json, SkillsCommon.JsonSettings);
            var tagManager = SettingsAsset("TagManager");
            var list = tagManager?.FindProperty("m_SortingLayers");
            if (entries == null || list == null) return false;
            list.arraySize = entries.Length;
            for (int i = 0; i < entries.Length; i++) WriteSortingLayer(list.GetArrayElementAtIndex(i), entries[i]);
            tagManager.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            return true;
        }

        private static void WriteSortingLayer(SerializedProperty target, SortingEntry entry)
        {
            target.FindPropertyRelative("name").stringValue = entry.name;
            target.FindPropertyRelative("uniqueID").intValue = entry.id;
            target.FindPropertyRelative("locked").boolValue = entry.locked;
        }

        private static bool Finite(float value) => !float.IsInfinity(value) && !float.IsNaN(value);
        private static object Bad(string error) => new { error, errorCode = SkillParamUtil.SemanticInvalidCode };
        private static object Missing(string package) => new
        {
            error = $"The Unity 2D action needs {package}.",
            errorCode = SkillErrorCode.MissingPackage.ToWireString(),
            retryStrategy = SkillErrorResponse.RetryInstallAndRetry,
            suggestedFixes = new[] { SkillErrorResponse.AskUserBeforeInstall() }
        };
    }
}

// Producer:Betsy
