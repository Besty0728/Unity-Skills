using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

#if PROBUILDER
using UnityEngine.ProBuilder;
using UnityEngine.ProBuilder.MeshOperations;
using UnityEngine.ProBuilder.Shapes;
using UnityEditor.ProBuilder;
#endif

namespace UnitySkills
{
    public static partial class ProBuilderSkills
    {
        // ==================================================================================
        // Private helpers
        // ==================================================================================

#if PROBUILDER
        private static readonly Dictionary<string, Type> ShapeTypeMap = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase)
        {
            { "Cube", typeof(Cube) }, { "Sphere", typeof(Sphere) }, { "Cylinder", typeof(Cylinder) },
            { "Cone", typeof(Cone) }, { "Torus", typeof(Torus) }, { "Prism", typeof(Prism) },
            { "Arch", typeof(Arch) }, { "Pipe", typeof(Pipe) }, { "Stairs", typeof(Stairs) },
            { "Door", typeof(Door) }, { "Plane", typeof(UnityEngine.ProBuilder.Shapes.Plane) },
        };

        private static ProBuilderMesh CreatePBShape(Type shapeType, string objName, Vector3 pos, Vector3 size, Vector3 rot, GameObject parent)
        {
            var pbMesh = ShapeFactory.Instantiate(shapeType);
            if (pbMesh == null) return null;

            var go = pbMesh.gameObject;
            if (!string.IsNullOrEmpty(objName)) go.name = objName;

            // Apply size via localScale then freeze it (baked into vertices), to avoid reflecting into the
            // internal ProBuilderShape API
            go.transform.localScale = size;
            pbMesh.FreezeScaleTransform();
            pbMesh.ToMesh();
            pbMesh.Refresh();

            // Position/rotation must be set after freeze
            go.transform.position = pos;
            go.transform.eulerAngles = rot;

            if (parent != null)
                go.transform.SetParent(parent.transform, true);

            return pbMesh;
        }

        private static (GameObject parent, object error) ResolveShapeParent(string parentName)
        {
            if (string.IsNullOrEmpty(parentName))
                return (null, null);
            return GameObjectFinder.FindOrError(name: parentName);
        }

        /// <summary>The shape's extent read back from its mesh: bounds are local and the scale was frozen into the vertices, so lossyScale converts them to world units.</summary>
        private static Vector3 MeasureShapeSize(ProBuilderMesh pbMesh)
        {
            var filter = pbMesh.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            return mesh != null ? Vector3.Scale(mesh.bounds.size, pbMesh.transform.lossyScale) : Vector3.zero;
        }

        private static bool SizeDiffers(Vector3 measured, Vector3 requested)
        {
            const float tolerance = 1e-4f;
            return Mathf.Abs(measured.x - requested.x) > tolerance ||
                   Mathf.Abs(measured.y - requested.y) > tolerance ||
                   Mathf.Abs(measured.z - requested.z) > tolerance;
        }

        // ProBuilderShape is internal in ProBuilder 5.x, so read-only queries go through reflection

        private static Type _pbShapeType;
        private static PropertyInfo _pbShapeShapeProp;

        private static string GetShapeTypeName(GameObject go)
        {
            if (_pbShapeType == null)
                _pbShapeType = typeof(ProBuilderMesh).Assembly.GetType("UnityEngine.ProBuilder.Shapes.ProBuilderShape");
            if (_pbShapeType == null) return "Unknown";

            var comp = go.GetComponent(_pbShapeType);
            if (comp == null) return "Unknown";

            if (_pbShapeShapeProp == null)
                _pbShapeShapeProp = _pbShapeType.GetProperty("shape", BindingFlags.Public | BindingFlags.Instance);
            var shape = _pbShapeShapeProp?.GetValue(comp);
            return shape?.GetType().Name ?? "Unknown";
        }

        // UVEditing is internal in ProBuilder 5.x; this is a reflection helper for it

        private static MethodInfo _projectFacesBoxMethod;

        private static bool InvokeProjectFacesBox(ProBuilderMesh mesh, Face[] faces, int channel)
        {
            if (_projectFacesBoxMethod == null)
            {
                var uvType = typeof(ProBuilderMesh).Assembly.GetType("UnityEngine.ProBuilder.MeshOperations.UVEditing");
                if (uvType == null) return false;
                _projectFacesBoxMethod = uvType.GetMethod("ProjectFacesBox",
                    BindingFlags.Public | BindingFlags.Static,
                    null, new[] { typeof(ProBuilderMesh), typeof(Face[]), typeof(int) }, null);
            }
            if (_projectFacesBoxMethod == null) return false;
            _projectFacesBoxMethod.Invoke(null, new object[] { mesh, faces, channel });
            return true;
        }
#endif

        // ==================================================================================
        // Batching and level building
        // ==================================================================================

        public static object ProBuilderCreateBatch(string items, string defaultParent = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            return BatchExecutor.Execute<PBBatchItem>(items, item =>
            {
                if (!ShapeTypeMap.TryGetValue(item.shape ?? "Cube", out var shapeType))
                    return new { error = $"Unknown shape: {item.shape}" };

                // Parent and material are resolved before the shape exists, so neither is dropped silently.
                var parentName = item.parent ?? defaultParent;
                var (parentGo, parentError) = ResolveShapeParent(parentName);
                if (parentError != null)
                {
                    SkillResultHelper.TryGetError(parentError, out var parentMessage);
                    return new { error = $"Parent '{parentName}' could not be resolved: {parentMessage}", parameter = "parent", target = item.name ?? item.shape };
                }

                Material material = null;
                if (!string.IsNullOrEmpty(item.materialPath))
                {
                    material = AssetDatabase.LoadAssetAtPath<Material>(item.materialPath);
                    if (material == null)
                        return new { error = $"Material not found: {item.materialPath}", parameter = "materialPath", target = item.name ?? item.shape };
                }

                var pos = new Vector3(item.x, item.y, item.z);
                var size = new Vector3(item.sizeX, item.sizeY, item.sizeZ);
                var rot = new Vector3(item.rotX, item.rotY, item.rotZ);

                var pbMesh = CreatePBShape(shapeType, item.name, pos, size, rot, parentGo);
                if (pbMesh == null)
                    return new { error = $"Failed to create shape: {item.shape}" };

                var go = pbMesh.gameObject;
                var renderer = pbMesh.GetComponent<MeshRenderer>();
                if (material != null && renderer != null)
                    renderer.sharedMaterial = material;

                Undo.RegisterCreatedObjectUndo(go, "Create PB Shape");
                WorkflowManager.SnapshotObject(go, SnapshotType.Created);
                GameObjectFinder.RegisterCreated(go);

                var t = go.transform;
                var measured = MeasureShapeSize(pbMesh);
                return new
                {
                    success = true,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    shape = item.shape ?? "Cube",
                    position = new { x = t.position.x, y = t.position.y, z = t.position.z },
                    rotation = new { x = t.eulerAngles.x, y = t.eulerAngles.y, z = t.eulerAngles.z },
                    size = new { x = measured.x, y = measured.y, z = measured.z },
                    parentPath = t.parent != null ? GameObjectFinder.GetPath(t.parent.gameObject) : null,
                    material = renderer != null && renderer.sharedMaterial != null ? AssetDatabase.GetAssetPath(renderer.sharedMaterial) : null
                };
            }, item => item.name ?? item.shape, atomic: true);
#endif
        }

        private class PBBatchItem
        {
            public string shape { get; set; } = "Cube";
            public string name { get; set; }
            public float x { get; set; }
            public float y { get; set; }
            public float z { get; set; }
            public float sizeX { get; set; } = 1;
            public float sizeY { get; set; } = 1;
            public float sizeZ { get; set; } = 1;
            public float rotX { get; set; }
            public float rotY { get; set; }
            public float rotZ { get; set; }
            public string parent { get; set; }
            public string materialPath { get; set; }
        }

        public static object ProBuilderMoveVertices(
            string name = null, int instanceId = 0, string path = null,
            string vertexIndexes = null,
            float deltaX = 0, float deltaY = 0, float deltaZ = 0, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (string.IsNullOrEmpty(vertexIndexes))
                return new { error = "vertexIndexes is required (comma-separated, e.g. \"4,5,6,7\" for top vertices of a Cube)" };

            var indices = ParseIntList(vertexIndexes);
            if (indices == null || indices.Count == 0)
                return new { error = "Invalid vertexIndexes format" };

            var positions = pbMesh.positions;
            var validIndices = indices.Where(i => i >= 0 && i < positions.Count).ToList();
            if (validIndices.Count == 0)
                return new { error = $"No valid vertex indices. Mesh has {positions.Count} vertices (0-{positions.Count - 1})." };

            Undo.RecordObject(pbMesh, "Move Vertices");
            WorkflowManager.SnapshotObject(pbMesh);

            var delta = new Vector3(deltaX, deltaY, deltaZ);

            // Writing directly into a copy of positions[] only moves the requested per-face corner slots —
            // each face owns its own vertices exclusively, even at corners that visually appear shared with a
            // neighboring face — so a shared corner (or the other side of a weld) doesn't move along with it,
            // and the mesh tears open exactly at the seam the caller expected to stay connected.
            // TranslateVertices first resolves each index to the full SharedVertex group it belongs to, then
            // moves the whole group together.
            pbMesh.TranslateVertices(validIndices, delta);

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                movedVertexCount = validIndices.Count,
                delta = new { x = deltaX, y = deltaY, z = deltaZ },
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        public static object ProBuilderSetVertices(
            string name = null, int instanceId = 0, string path = null,
            string vertices = null, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (Validate.RequiredJsonArray(vertices, "vertices") is object jsonErr) return jsonErr;

            // Validate.RequiredJsonArray only rejects null/empty/"[]" — it doesn't parse the string. So
            // malformed JSON (a trailing comma, unquoted keys, mismatched brackets, an array of wrongly-shaped
            // elements) reaches DeserializeObject completely unguarded and throws a raw
            // JsonReaderException/JsonSerializationException, aborting the whole request outright instead of
            // presenting a normal structured error that explains the expected shape.
            List<VertexPosItem> items;
            try
            {
                items = Newtonsoft.Json.JsonConvert.DeserializeObject<List<VertexPosItem>>(vertices);
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                return new
                {
                    error = $"'vertices' is not valid JSON: {ex.Message}. Expected a JSON array of {{\"index\": int, \"x\": float, \"y\": float, \"z\": float}}, e.g. [{{\"index\":0,\"x\":1,\"y\":0,\"z\":0}}].",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                    parameter = "vertices"
                };
            }
            if (items == null || items.Count == 0)
            {
                return new
                {
                    error = "'vertices' must be a non-empty JSON array of {\"index\": int, \"x\": float, \"y\": float, \"z\": float}.",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                    parameter = "vertices"
                };
            }

            Undo.RecordObject(pbMesh, "Set Vertices");
            WorkflowManager.SnapshotObject(pbMesh);

            var positions = pbMesh.positions.ToArray();
            int setCount = 0;

            foreach (var item in items)
            {
                if (item.index >= 0 && item.index < positions.Length)
                {
                    positions[item.index] = new Vector3(item.x, item.y, item.z);
                    setCount++;
                }
            }

            pbMesh.positions = positions;
            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                setVertexCount = setCount,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        private class VertexPosItem
        {
            public int index { get; set; }
            public float x { get; set; }
            public float y { get; set; }
            public float z { get; set; }
        }

        public static object ProBuilderGetVertices(
            string name = null, int instanceId = 0, string path = null,
            string vertexIndexes = null, bool verbose = true, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            var positions = pbMesh.positions;
            List<object> result;

            if (!string.IsNullOrEmpty(vertexIndexes))
            {
                var indices = ParseIntList(vertexIndexes);
                result = (indices ?? new List<int>())
                    .Where(i => i >= 0 && i < positions.Count)
                    .Select(i => (object)new { index = i, x = positions[i].x, y = positions[i].y, z = positions[i].z })
                    .ToList();
            }
            else if (verbose || positions.Count <= 100)
            {
                result = new List<object>();
                for (int i = 0; i < positions.Count; i++)
                    result.Add(new { index = i, x = positions[i].x, y = positions[i].y, z = positions[i].z });
            }
            else
            {
                // Large meshes fall back to summary mode
                var bounds = pbMesh.GetComponent<MeshFilter>()?.sharedMesh?.bounds ?? new Bounds();
                return new
                {
                    success = true,
                    name = pbMesh.gameObject.name,
                    vertexCount = positions.Count,
                    bounds = new { min = new { x = bounds.min.x, y = bounds.min.y, z = bounds.min.z }, max = new { x = bounds.max.x, y = bounds.max.y, z = bounds.max.z } },
                    note = $"Mesh has {positions.Count} vertices. Use vertexIndexes to query specific vertices, or verbose=true to get all."
                };
            }

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                vertexCount = positions.Count,
                faceCount = pbMesh.faceCount,
                vertices = result
            };
#endif
        }

        public static object ProBuilderCombineMeshes(string names = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            List<ProBuilderMesh> meshes;

            if (!string.IsNullOrEmpty(names) && !names.Equals("selected", StringComparison.OrdinalIgnoreCase))
            {
                meshes = new List<ProBuilderMesh>();
                foreach (var n in names.Split(','))
                {
                    var go = GameObjectFinder.Find(name: n.Trim());
                    if (go == null) return new { error = $"GameObject not found: {n.Trim()}" };
                    var pb = go.GetComponent<ProBuilderMesh>();
                    if (pb == null) return new { error = $"'{n.Trim()}' has no ProBuilderMesh" };
                    meshes.Add(pb);
                }
            }
            else
            {
                meshes = Selection.gameObjects
                    .Select(g => g.GetComponent<ProBuilderMesh>())
                    .Where(pb => pb != null)
                    .ToList();
            }

            if (meshes.Count < 2)
                return new { error = "At least 2 ProBuilder meshes are required to combine" };

            foreach (var m in meshes)
            {
                Undo.RecordObject(m.gameObject, "Combine Meshes");
                WorkflowManager.SnapshotObject(m.gameObject);
            }

            var target = meshes[0];
            var result = CombineMeshes.Combine(meshes, target);

            // Destroy the source meshes (keep target)
            for (int i = 1; i < meshes.Count; i++)
                Undo.DestroyObjectImmediate(meshes[i].gameObject);

            target.ToMesh();
            target.Refresh();

            return new
            {
                success = true,
                name = target.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(target.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(target.gameObject),
                combinedCount = meshes.Count,
                resultMeshCount = result?.Count ?? 1,
                vertexCount = target.vertexCount,
                faceCount = target.faceCount
            };
#endif
        }

        public static object ProBuilderSetMaterial(
            string name = null, int instanceId = 0, string path = null,
            string materialPath = null,
            float? r = null, float? g = null, float? b = null, float? a = null, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            var renderer = pbMesh.GetComponent<MeshRenderer>();
            if (renderer == null)
                return new { error = $"'{pbMesh.gameObject.name}' has no MeshRenderer component" };

            Undo.RecordObject(renderer, "Set Material");
            WorkflowManager.SnapshotObject(pbMesh.gameObject);

            if (!string.IsNullOrEmpty(materialPath))
            {
                if (Validate.SafePath(materialPath, "materialPath") is object pathErr) return pathErr;
                var mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (mat == null)
                    return new { error = $"Material not found: {materialPath}" };
                renderer.sharedMaterial = mat;
            }
            else if (r.HasValue || g.HasValue || b.HasValue)
            {
                // Build a temporary shaded material using the current render pipeline's shader
                var color = new Color(r ?? 0.5f, g ?? 0.5f, b ?? 0.5f, a ?? 1f);
                var shaderName = ProjectSkills.GetDefaultShaderName();
                var shader = Shader.Find(shaderName);
                if (shader == null)
                    return new { error = $"Cannot find shader '{shaderName}' for current render pipeline" };
                var mat = new Material(shader);
                var colorProp = ProjectSkills.GetColorPropertyName();
                if (mat.HasProperty(colorProp))
                    mat.SetColor(colorProp, color);
                else
                    mat.color = color;
                mat.name = $"PB_{pbMesh.gameObject.name}_{ColorUtility.ToHtmlStringRGB(color)}";
                renderer.sharedMaterial = mat;

                return new
                {
                    success = true,
                    name = pbMesh.gameObject.name,
                    entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                    instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                    materialName = mat.name,
                    color = new { r = color.r, g = color.g, b = color.b, a = color.a },
                    note = "Runtime material created. Use material with action 'create' and materialPath for persistent materials."
                };
            }
            else
            {
                return new { error = "Provide materialPath or color (r,g,b)" };
            }

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                material = renderer.sharedMaterial.name
            };
#endif
        }

#if PROBUILDER
        private static (ProBuilderMesh mesh, object error) FindProBuilderMesh(string name, int instanceId, string path, string entityId)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return (null, findErr);

            var pbMesh = go.GetComponent<ProBuilderMesh>();
            if (pbMesh == null)
                return (null, new { error = $"GameObject '{go.name}' does not have a ProBuilderMesh component. Regular meshes are not converted; create the shape with probuilder:create_shape instead." });

            return (pbMesh, null);
        }

        private static List<Face> SelectFaces(ProBuilderMesh mesh, string faceIndexes)
        {
            var allFaces = mesh.faces;
            if (string.IsNullOrEmpty(faceIndexes))
                return allFaces.ToList();

            var indices = ParseIntList(faceIndexes);
            if (indices == null) return new List<Face>();

            return indices
                .Where(i => i >= 0 && i < allFaces.Count)
                .Select(i => allFaces[i])
                .ToList();
        }

        private static List<int> ParseIntList(string csv)
        {
            if (string.IsNullOrEmpty(csv)) return null;
            var result = new List<int>();
            foreach (var part in csv.Split(','))
            {
                if (int.TryParse(part.Trim(), out var val))
                    result.Add(val);
            }
            return result.Count > 0 ? result : null;
        }

        private static IList<Edge> ParseEdgeList(ProBuilderMesh mesh, string edgeIndexes)
        {
            if (string.IsNullOrEmpty(edgeIndexes)) return null;
            var edges = new List<Edge>();
            foreach (var pair in edgeIndexes.Split(','))
            {
                var parts = pair.Trim().Split('-');
                if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out var a) && int.TryParse(parts[1].Trim(), out var b))
                    edges.Add(new Edge(a, b));
            }
            return edges.Count > 0 ? edges : null;
        }
#endif
    }
}

// Producer:Betsy
