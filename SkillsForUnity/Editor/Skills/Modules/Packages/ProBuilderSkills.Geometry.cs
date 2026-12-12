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
        // Edge operations
        // ==================================================================================

        public static object ProBuilderBevelEdges(
            string name = null, int instanceId = 0, string path = null,
            string edgeIndexes = null,
            float amount = 0.2f, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (amount <= 0f || amount > 1f)
                return new { error = "amount must be between 0 (exclusive) and 1 (inclusive)" };

            IList<Edge> edges;
            if (string.IsNullOrEmpty(edgeIndexes))
            {
                // edgeIndexes not specified: bevel all edges
                var edgeSet = new HashSet<Edge>();
                foreach (var face in pbMesh.faces)
                    foreach (var edge in face.edges)
                        edgeSet.Add(edge);
                edges = edgeSet.ToList();
            }
            else
            {
                edges = ParseEdgeList(pbMesh, edgeIndexes);
                if (edges == null || edges.Count == 0)
                    return new { error = "Invalid edgeIndexes. Use pairs like \"0-1,2-3\" (vertex index pairs)." };
            }

            Undo.RecordObject(pbMesh, "Bevel Edges");
            WorkflowManager.SnapshotObject(pbMesh);

            var newFaces = Bevel.BevelEdges(pbMesh, edges, amount);

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                beveledEdgeCount = edges.Count,
                newFaceCount = newFaces?.Count ?? 0,
                amount,
                totalFaces = pbMesh.faceCount,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        public static object ProBuilderExtrudeEdges(
            string name = null, int instanceId = 0, string path = null,
            string edgeIndexes = null,
            float distance = 0.5f,
            bool extrudeAsGroup = true,
            bool enableManifoldExtrude = false, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (string.IsNullOrEmpty(edgeIndexes))
                return new { error = "edgeIndexes is required (vertex pairs, e.g. \"0-1,2-3\")" };

            var edges = ParseEdgeList(pbMesh, edgeIndexes);
            if (edges == null || edges.Count == 0)
                return new { error = "Invalid edgeIndexes. Use pairs like \"0-1,2-3\" (vertex index pairs)." };

            Undo.RecordObject(pbMesh, "Extrude Edges");
            WorkflowManager.SnapshotObject(pbMesh);

            var newEdges = pbMesh.Extrude(edges, distance, extrudeAsGroup, enableManifoldExtrude);

            // Unless enableManifoldExtrude is true, Extrude() silently drops edges shared by more than 2 faces
            // (ProBuilder's own editor action gates this the same way, hidden behind the global "Allow
            // non-manifold actions" preference), and returns null once every requested edge has been filtered
            // out this way — which, by default, is every single edge on a closed/watertight mesh. So
            // extrudedEdgeCount can't just report the requested count: that would make a completely no-op call
            // on a closed mesh read as success with a plausible-looking count.
            if (newEdges == null || newEdges.Length == 0)
            {
                return new
                {
                    error = enableManifoldExtrude
                        ? "Extrude produced no new edges. None of the requested edges could be extruded."
                        : $"None of the {edges.Count} requested edge(s) were extruded: they are all manifold (shared by 2 faces), and enableManifoldExtrude=false only extrudes boundary/open edges. Pass enableManifoldExtrude=true to allow extruding manifold edges too.",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                    parameter = "enableManifoldExtrude"
                };
            }

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                extrudedEdgeCount = newEdges.Length,
                requestedEdgeCount = edges.Count,
                newEdgeCount = newEdges.Length,
                distance,
                extrudeAsGroup,
                enableManifoldExtrude,
                totalFaces = pbMesh.faceCount,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        public static object ProBuilderBridgeEdges(
            string name = null, int instanceId = 0, string path = null,
            string edgeA = null,
            string edgeB = null,
            bool allowNonManifold = false, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (string.IsNullOrEmpty(edgeA) || string.IsNullOrEmpty(edgeB))
                return new { error = "Both edgeA and edgeB are required (e.g. edgeA=\"0-1\", edgeB=\"4-5\")" };

            var edgesA = ParseEdgeList(pbMesh, edgeA);
            var edgesB = ParseEdgeList(pbMesh, edgeB);
            if (edgesA == null || edgesA.Count == 0 || edgesB == null || edgesB.Count == 0)
                return new { error = "Invalid edge format. Use \"vertexA-vertexB\" (e.g. \"0-1\")." };

            Undo.RecordObject(pbMesh, "Bridge Edges");
            WorkflowManager.SnapshotObject(pbMesh);

            var newFace = pbMesh.Bridge(edgesA[0], edgesB[0], allowNonManifold);
            if (newFace == null)
                return new { error = "Failed to bridge edges. Ensure both edges exist and can be connected." };

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                bridgedEdge = new { a = edgeA, b = edgeB },
                totalFaces = pbMesh.faceCount,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        // ==================================================================================
        // Mesh operations
        // ==================================================================================

        public static object ProBuilderSubdivide(
            string name = null, int instanceId = 0, string path = null,
            string faceIndexes = null, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (!string.IsNullOrEmpty(faceIndexes))
            {
                var faces = SelectFaces(pbMesh, faceIndexes);
                if (faces.Count == 0)
                    return new { error = "No valid face indices provided." };
            }

            Undo.RecordObject(pbMesh, "Subdivide");
            WorkflowManager.SnapshotObject(pbMesh);

            if (string.IsNullOrEmpty(faceIndexes))
            {
                var allFaces = pbMesh.faces.ToArray();
                ConnectElements.Connect(pbMesh, allFaces);
            }
            else
            {
                ConnectElements.Connect(pbMesh, SelectFaces(pbMesh, faceIndexes));
            }

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                totalFaces = pbMesh.faceCount,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        public static object ProBuilderConformNormals(
            string name = null, int instanceId = 0, string path = null,
            string faceIndexes = null, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            var faces = SelectFaces(pbMesh, faceIndexes);
            if (faces.Count == 0)
                return new { error = "No faces selected. Provide faceIndexes or omit to conform all." };

            Undo.RecordObject(pbMesh, "Conform Normals");
            WorkflowManager.SnapshotObject(pbMesh);

            var result = pbMesh.ConformNormals(faces);

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                status = result.status.ToString(),
                notification = result.notification ?? "",
                faceCount = faces.Count
            };
#endif
        }

        public static object ProBuilderWeldVertices(
            string name = null, int instanceId = 0, string path = null,
            string vertexIndexes = null,
            float radius = 0.01f, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (string.IsNullOrEmpty(vertexIndexes))
                return new { error = "vertexIndexes is required (comma-separated, e.g. \"0,1,2,3\")" };

            var indices = ParseIntList(vertexIndexes);
            if (indices == null || indices.Count == 0)
                return new { error = "Invalid vertexIndexes format" };

            if (radius <= 0f)
                return new { error = "radius must be greater than 0" };

            var positions = pbMesh.positions;
            var validIndices = indices.Where(i => i >= 0 && i < positions.Count).ToList();
            if (validIndices.Count == 0)
                return new { error = $"No valid vertex indices. Mesh has {positions.Count} vertices (0-{positions.Count - 1})." };

            Undo.RecordObject(pbMesh, "Weld Vertices");
            WorkflowManager.SnapshotObject(pbMesh);

            var vertexCountBeforeWeld = pbMesh.vertexCount;

            // Reproduces the editor's built-in "Weld Vertices" action (WeldVertices.cs): first ToMesh() to put
            // the mesh into a known-consistent state, then weld shared-vertex groups, then — a step this skill
            // used to be missing — remove triangles that degenerate to zero area from welding before writing
            // back the render mesh. Without this step, vertexCount would never decrease even when
            // spatially-coincident vertices were genuinely merged into the same shared-vertex group: welding
            // only updates the topology layer (which original vertices share a position), not the per-face
            // corner-position array that vertexCount reflects — compacting that array is exactly what
            // RemoveDegenerateTriangles does.
            pbMesh.ToMesh();
            var weldedIndices = pbMesh.WeldVertices(validIndices, radius);

            var removedVertices = new List<int>();
            if (MeshValidation.ContainsDegenerateTriangles(pbMesh))
                MeshValidation.RemoveDegenerateTriangles(pbMesh, removedVertices);

            pbMesh.ToMesh();
            pbMesh.Refresh();
            pbMesh.Optimize();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                inputVertexCount = validIndices.Count,
                weldedVertexCount = weldedIndices?.Length ?? 0,
                degenerateVerticesRemoved = removedVertices.Count,
                radius,
                vertexCountBeforeWeld,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        public static object ProBuilderSetFaceMaterial(
            string name = null, int instanceId = 0, string path = null,
            string faceIndexes = null,
            string materialPath = null,
            int submeshIndex = -1, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            var faces = SelectFaces(pbMesh, faceIndexes);
            if (faces.Count == 0)
                return new { error = "No faces selected. Provide faceIndexes or omit to apply to all." };

            // Input validation must happen before Undo/Snapshot
            if (!string.IsNullOrEmpty(materialPath))
            {
                if (Validate.SafePath(materialPath, "materialPath") is object pathErr) return pathErr;
            }
            else if (submeshIndex < 0)
            {
                return new { error = "Provide either materialPath or submeshIndex" };
            }

            var renderer = pbMesh.GetComponent<MeshRenderer>();
            if (renderer == null)
                return new { error = $"'{pbMesh.gameObject.name}' has no MeshRenderer component" };

            Undo.RecordObject(pbMesh, "Set Face Material");
            Undo.RecordObject(renderer, "Set Face Material");
            WorkflowManager.SnapshotObject(pbMesh);

            if (!string.IsNullOrEmpty(materialPath))
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (mat == null)
                    return new { error = $"Material not found: {materialPath}" };

                var sharedMats = renderer.sharedMaterials;
                int matIndex = Array.IndexOf(sharedMats, mat);

                if (matIndex < 0)
                {
                    // Renderer doesn't have this material yet, so append a new slot
                    var newMats = new Material[sharedMats.Length + 1];
                    Array.Copy(sharedMats, newMats, sharedMats.Length);
                    newMats[sharedMats.Length] = mat;
                    renderer.sharedMaterials = newMats;
                    matIndex = sharedMats.Length;
                }

                foreach (var face in faces)
                    face.submeshIndex = matIndex;
            }
            else
            {
                foreach (var face in faces)
                    face.submeshIndex = submeshIndex;
            }

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                affectedFaces = faces.Count,
                materialCount = pbMesh.GetComponent<MeshRenderer>().sharedMaterials.Length
            };
#endif
        }

        // ==================================================================================
        // Info and transform
        // ==================================================================================

        public static object ProBuilderGetInfo(
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            var go = pbMesh.gameObject;
            var renderer = pbMesh.GetComponent<MeshRenderer>();
            var bounds = pbMesh.GetComponent<MeshFilter>()?.sharedMesh?.bounds ?? new Bounds();

            // ProBuilderShape is internal, so the shape type name can only be obtained via reflection
            var shapeTypeName = GetShapeTypeName(go);

            var submeshes = new Dictionary<int, int>();
            foreach (var face in pbMesh.faces)
            {
                if (!submeshes.ContainsKey(face.submeshIndex))
                    submeshes[face.submeshIndex] = 0;
                submeshes[face.submeshIndex]++;
            }

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                isProBuilder = true,
                vertexCount = pbMesh.vertexCount,
                faceCount = pbMesh.faceCount,
                edgeCount = pbMesh.edgeCount,
                triangleCount = pbMesh.triangleCount,
                shapeType = shapeTypeName,
                position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                bounds = new { center = new { x = bounds.center.x, y = bounds.center.y, z = bounds.center.z }, size = new { x = bounds.size.x, y = bounds.size.y, z = bounds.size.z } },
                materials = renderer?.sharedMaterials?.Select((m, i) => new { index = i, name = m != null ? m.name : "(null)" }).ToArray(),
                submeshFaceCounts = submeshes.Select(kv => new { submeshIndex = kv.Key, faceCount = kv.Value }).ToArray()
            };
#endif
        }

        public static object ProBuilderCenterPivot(
            string name = null, int instanceId = 0, string path = null,
            float? worldX = null, float? worldY = null, float? worldZ = null, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            Undo.RecordObject(pbMesh.transform, "Center Pivot");
            Undo.RecordObject(pbMesh, "Center Pivot");
            WorkflowManager.SnapshotObject(pbMesh.gameObject);

            if (worldX.HasValue || worldY.HasValue || worldZ.HasValue)
            {
                var pos = pbMesh.transform.position;
                var worldPos = new Vector3(worldX ?? pos.x, worldY ?? pos.y, worldZ ?? pos.z);
                pbMesh.SetPivot(worldPos);
            }
            else
            {
                pbMesh.CenterPivot(null);
            }

            pbMesh.ToMesh();
            pbMesh.Refresh();

            var newPos = pbMesh.transform.position;
            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                pivot = new { x = newPos.x, y = newPos.y, z = newPos.z }
            };
#endif
        }

        // ==================================================================================
        // UV operations
        // ==================================================================================

        public static object ProBuilderProjectUV(
            string name = null, int instanceId = 0, string path = null,
            string faceIndexes = null,
            int channel = 0, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            var faces = SelectFaces(pbMesh, faceIndexes);
            if (faces.Count == 0)
                return new { error = "No faces selected. Provide faceIndexes or omit to project all." };

            if (channel < 0 || channel > 3)
                return new { error = "UV channel must be 0-3 (0=primary, 1=lightmap)" };

            Undo.RecordObject(pbMesh, "Project UV");
            WorkflowManager.SnapshotObject(pbMesh);

            // UVEditing is internal, so this can only be reached via reflection
            if (!InvokeProjectFacesBox(pbMesh, faces.ToArray(), channel))
                return new { error = "Failed to project UVs. UVEditing.ProjectFacesBox is not accessible in this ProBuilder version." };

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                projectedFaceCount = faces.Count,
                channel,
                method = "Box"
            };
#endif
        }
    }
}

// Producer:Betsy
