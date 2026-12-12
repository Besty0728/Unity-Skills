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
    /// <summary>
    /// ProBuilder modeling skills: create shapes, extrude, bevel, subdivide, etc.
    /// Depends on the com.unity.probuilder package (5.x and above).
    /// </summary>
    public static partial class ProBuilderSkills
    {
#if !PROBUILDER
        private static object NoProBuilder() =>
            new { error = "ProBuilder package (com.unity.probuilder) is not installed. Install via: Window > Package Manager > Unity Registry > ProBuilder" };
#endif

        // ==================================================================================
        // Shape creation
        // ==================================================================================

        [UnitySkill("probuilder", "Create or combine ProBuilder objects and inspect or center their pivots.",
            Category = SkillCategory.ProBuilder, Operation = SkillOperation.Create | SkillOperation.Query | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "probuilder", "mesh", "shape", "pivot" })]
        [SkillAction("create_shape", "Create a ProBuilder primitive shape (Cube/Sphere/Cylinder/Cone/Torus/Prism/Arch/Pipe/Stairs/Door/Plane). x/y/z and rotX/Y/Z are world-space; parent (a GameObject name) must exist and the shape keeps its world placement under it. Returns read-back position, rotation (world euler), size (mesh bounds in world units; sizeRequested is added when it differs) and parentPath.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "shape", "name", "x", "y", "z", "sizeX", "sizeY", "sizeZ", "rotX", "rotY", "rotZ", "parent" },
            Outputs = new[] { "success", "name", "instanceId", "shape", "vertexCount", "faceCount" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("create_batch", "Batch create multiple ProBuilder shapes in one call. items: JSON array of {shape, name, x, y, z, sizeX, sizeY, sizeZ, rotX, rotY, rotZ, parent, materialPath}; x/y/z and rot are world-space, parent (defaultParent when omitted) and materialPath must resolve. If any item fails the whole call is rolled back (rolledBack:true, the other items report reverted:true). Each result reads back position, rotation, size and parentPath.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "items", "defaultParent" }, RequiredParams = new[] { "items" },
            Outputs = new[] { "success", "results" }, RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("get_info", "Get ProBuilder mesh info (vertices, faces, edges, materials, bounds)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "instanceId", "path", "entityId" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "vertexCount", "faceCount", "edgeCount", "triangleCount", "shapeType", "bounds" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("pivot", "Center pivot or set pivot to a world position on a ProBuilder mesh",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "worldX", "worldY", "worldZ", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success", "pivot" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("combine", "Combine multiple ProBuilder meshes into one (for optimization). Provide comma-separated names or 'selected' for Selection",
            Operation = SkillOperation.Modify | SkillOperation.Delete, TracksWorkflow = true, MutatesScene = true,
            RiskLevel = "medium", Params = new[] { "names" }, RequiredParams = new[] { "names" },
            Outputs = new[] { "success", "combinedCount", "vertexCount", "faceCount" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        public static object ManageProBuilder(string action,
            string shape = "Cube", string name = null, float x = 0, float y = 0, float z = 0, float sizeX = 1,
            float sizeY = 1, float sizeZ = 1, float rotX = 0, float rotY = 0, float rotZ = 0, string parent = null,
            string items = null, string defaultParent = null, int instanceId = 0, string path = null,
            string entityId = null, float? worldX = null, float? worldY = null, float? worldZ = null,
            string names = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "create_shape":
                    return ProBuilderCreateShape(shape, name, x, y, z, sizeX, sizeY, sizeZ, rotX, rotY, rotZ, parent);
                case "create_batch":
                    return ProBuilderCreateBatch(items, defaultParent);
                case "get_info":
                    return ProBuilderGetInfo(name, instanceId, path, entityId);
                case "pivot":
                    return ProBuilderCenterPivot(name, instanceId, path, worldX, worldY, worldZ, entityId);
                case "combine":
                    return ProBuilderCombineMeshes(names);
                default:
                    return new { error = $"Unknown probuilder action: {action}." };
            }
        }

        [UnitySkill("probuilder_mesh", "Edit ProBuilder faces, edges, vertices, UV projection, or face materials.",
            Category = SkillCategory.ProBuilder, Operation = SkillOperation.Modify | SkillOperation.Create | SkillOperation.Query,
            Tags = new[] { "probuilder", "mesh", "vertex", "face", "edge" })]
        [SkillAction("extrude_faces", "Extrude faces on a ProBuilder mesh (method: IndividualFaces/FaceNormal/VertexNormal)",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "distance", "method", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "extrudedFaceCount", "totalFaces", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("delete_faces", "Delete faces from a ProBuilder mesh by index",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "deletedCount", "remainingFaces", "remainingVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("merge_faces", "Merge multiple faces into a single face on a ProBuilder mesh",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "mergedFromCount", "totalFaces", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("flip_normals", "Flip face normals on a ProBuilder mesh",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success", "flippedCount" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("detach_faces", "Detach faces from a ProBuilder mesh (creates independent faces or a new object)",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "deleteSourceFaces", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "detachedFaceCount", "totalFaces", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("bevel_edges", "Bevel (chamfer) edges on a ProBuilder mesh",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "edgeIndexes", "amount", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "beveledEdgeCount", "newFaceCount", "totalFaces", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("extrude_edges", "Extrude edges outward on a ProBuilder mesh to create walls, rails, or flanges",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "edgeIndexes", "distance", "extrudeAsGroup", "enableManifoldExtrude", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "extrudedEdgeCount", "newEdgeCount", "totalFaces", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("bridge_edges", "Bridge two edges with a new face (create doorways, windows, connections)",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "edgeA", "edgeB", "allowNonManifold", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "bridgedEdge", "totalFaces", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("subdivide", "Subdivide a ProBuilder mesh or selected faces",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success", "totalFaces", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("conform_normals", "Make all face normals on a ProBuilder mesh point consistently outward",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success", "status", "faceCount" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("weld_vertices", "Weld (merge) nearby vertices within a radius on a ProBuilder mesh",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "vertexIndexes", "radius", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "inputVertexCount", "weldedVertexCount", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("set_face_material", "Set material on specific faces of a ProBuilder mesh",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "materialPath", "submeshIndex", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success", "affectedFaces", "materialCount" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("project_uv", "Project UVs onto ProBuilder mesh faces using box projection",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "faceIndexes", "channel", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "projectedFaceCount", "channel", "method" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("move_vertices", "Move vertices of a ProBuilder mesh by index. Use to create ramps, slopes, and custom shapes from primitives",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "vertexIndexes", "deltaX", "deltaY", "deltaZ", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "movedVertexCount", "delta", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("set_vertices", "Set absolute positions of specific vertices on a ProBuilder mesh. vertices: JSON array of {index, x, y, z}",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "vertices", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success", "setVertexCount", "totalVertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("get_vertices", "Get vertex positions of a ProBuilder mesh (all or by index). Essential for understanding mesh topology before vertex edits",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "instanceId", "path", "vertexIndexes", "verbose", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "vertexCount", "faceCount", "vertices" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        [SkillAction("set_material", "Set material on an entire ProBuilder mesh (all faces). Quick way to color objects",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "materialPath", "r", "g", "b", "a", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "success", "material", "color" },
            RequiresPackages = new[] { "com.unity.probuilder" })]
        public static object EditProBuilderMesh(string action,
            string name = null, int instanceId = 0, string path = null, string faceIndexes = null,
            float distance = 0.5f, string method = "FaceNormal", string entityId = null,
            bool deleteSourceFaces = false, string edgeIndexes = null, float amount = 0.2f, bool extrudeAsGroup = true,
            bool enableManifoldExtrude = false, string edgeA = null, string edgeB = null,
            bool allowNonManifold = false, string vertexIndexes = null, float radius = 0.01f,
            string materialPath = null, int submeshIndex = -1, int channel = 0, float deltaX = 0, float deltaY = 0,
            float deltaZ = 0, string vertices = null, bool verbose = true, float? r = null, float? g = null,
            float? b = null, float? a = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "extrude_faces":
                    return ProBuilderExtrudeFaces(name, instanceId, path, faceIndexes, distance, method, entityId);
                case "delete_faces":
                    return ProBuilderDeleteFaces(name, instanceId, path, faceIndexes, entityId);
                case "merge_faces":
                    return ProBuilderMergeFaces(name, instanceId, path, faceIndexes, entityId);
                case "flip_normals":
                    return ProBuilderFlipNormals(name, instanceId, path, faceIndexes, entityId);
                case "detach_faces":
                    return ProBuilderDetachFaces(name, instanceId, path, faceIndexes, deleteSourceFaces, entityId);
                case "bevel_edges":
                    return ProBuilderBevelEdges(name, instanceId, path, edgeIndexes, amount, entityId);
                case "extrude_edges":
                    return ProBuilderExtrudeEdges(
                        name, instanceId, path, edgeIndexes, distance, extrudeAsGroup, enableManifoldExtrude,
                        entityId);
                case "bridge_edges":
                    return ProBuilderBridgeEdges(name, instanceId, path, edgeA, edgeB, allowNonManifold, entityId);
                case "subdivide":
                    return ProBuilderSubdivide(name, instanceId, path, faceIndexes, entityId);
                case "conform_normals":
                    return ProBuilderConformNormals(name, instanceId, path, faceIndexes, entityId);
                case "weld_vertices":
                    return ProBuilderWeldVertices(name, instanceId, path, vertexIndexes, radius, entityId);
                case "set_face_material":
                    return ProBuilderSetFaceMaterial(
                        name, instanceId, path, faceIndexes, materialPath, submeshIndex, entityId);
                case "project_uv":
                    return ProBuilderProjectUV(name, instanceId, path, faceIndexes, channel, entityId);
                case "move_vertices":
                    return ProBuilderMoveVertices(name, instanceId, path, vertexIndexes, deltaX, deltaY, deltaZ, entityId);
                case "set_vertices":
                    return ProBuilderSetVertices(name, instanceId, path, vertices, entityId);
                case "get_vertices":
                    return ProBuilderGetVertices(name, instanceId, path, vertexIndexes, verbose, entityId);
                case "set_material":
                    return ProBuilderSetMaterial(name, instanceId, path, materialPath, r, g, b, a, entityId);
                default:
                    return new { error = $"Unknown probuilder_mesh action: {action}." };
            }
        }

        public static object ProBuilderCreateShape(
            string shape = "Cube",
            string name = null,
            float x = 0, float y = 0, float z = 0,
            float sizeX = 1, float sizeY = 1, float sizeZ = 1,
            float rotX = 0, float rotY = 0, float rotZ = 0,
            string parent = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            if (!ShapeTypeMap.TryGetValue(shape, out var shapeType))
                return new { error = $"Unknown shape: {shape}. Available: {string.Join(", ", ShapeTypeMap.Keys)}" };

            // Resolved before anything is created: a parent that can't be found used to be dropped silently.
            var (parentGo, parentError) = ResolveShapeParent(parent);
            if (parentError != null) return parentError;

            var requestedSize = new Vector3(sizeX, sizeY, sizeZ);
            var pbMesh = CreatePBShape(shapeType, name, new Vector3(x, y, z), requestedSize, new Vector3(rotX, rotY, rotZ), parentGo);
            if (pbMesh == null)
                return new { error = $"Failed to create ProBuilder shape: {shape}" };

            var go = pbMesh.gameObject;

            Undo.RegisterCreatedObjectUndo(go, "Create ProBuilder Shape");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            GameObjectFinder.RegisterCreated(go);

            var t = go.transform;
            var size = MeasureShapeSize(pbMesh);
            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                shape,
                position = new { x = t.position.x, y = t.position.y, z = t.position.z },
                rotation = new { x = t.eulerAngles.x, y = t.eulerAngles.y, z = t.eulerAngles.z },
                size = new { x = size.x, y = size.y, z = size.z },
                sizeRequested = SizeDiffers(size, requestedSize) ? new { x = sizeX, y = sizeY, z = sizeZ } : null,
                parentPath = t.parent != null ? GameObjectFinder.GetPath(t.parent.gameObject) : null,
                vertexCount = pbMesh.vertexCount,
                faceCount = pbMesh.faceCount
            };
#endif
        }

        // ==================================================================================
        // Face operations
        // ==================================================================================

        public static object ProBuilderExtrudeFaces(
            string name = null, int instanceId = 0, string path = null,
            string faceIndexes = null,
            float distance = 0.5f,
            string method = "FaceNormal", string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (!Enum.TryParse<ExtrudeMethod>(method, true, out var extrudeMethod))
                return new { error = $"Unknown extrude method: {method}. Available: IndividualFaces, FaceNormal, VertexNormal" };

            var faces = SelectFaces(pbMesh, faceIndexes);
            if (faces.Count == 0)
            {
                // SelectFaces returns an empty set in exactly one situation: faceIndexes was indeed sent, but
                // every index in it either failed to parse or is out of the mesh's face range — an omitted or
                // empty faceIndexes returns *all* faces instead, never an empty list. So reaching here always
                // means an invalid value was sent, not a missing parameter. The old message started with
                // "No faces selected. Provide...", which the router's generic text classifier would read as
                // "the caller sent nothing at all" and report MISSING_PARAM, even though faceIndexes was sent — it just didn't match anything.
                return new
                {
                    error = $"No faces matched faceIndexes='{faceIndexes}'. Mesh '{pbMesh.gameObject.name}' has {pbMesh.faceCount} faces (valid range 0-{pbMesh.faceCount - 1}). Provide faceIndexes as comma-separated indices (e.g. \"0,1,2\"), or omit to extrude all faces.",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                    parameter = "faceIndexes"
                };
            }

            Undo.RecordObject(pbMesh, "Extrude Faces");
            WorkflowManager.SnapshotObject(pbMesh);

            var newFaces = pbMesh.Extrude(faces, extrudeMethod, distance);

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                extrudedFaceCount = newFaces?.Length ?? 0,
                method,
                distance,
                totalFaces = pbMesh.faceCount,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        public static object ProBuilderDeleteFaces(
            string name = null, int instanceId = 0, string path = null,
            string faceIndexes = null, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            if (string.IsNullOrEmpty(faceIndexes))
                return new { error = "faceIndexes is required (comma-separated, e.g. \"0,1,2\")" };

            var indices = ParseIntList(faceIndexes);
            if (indices == null || indices.Count == 0)
                return new { error = "Invalid faceIndexes format. Use comma-separated integers." };

            var allFaces = pbMesh.faces;
            var validIndices = indices.Where(i => i >= 0 && i < allFaces.Count).ToList();
            if (validIndices.Count == 0)
                return new { error = $"No valid face indices. Mesh has {allFaces.Count} faces (0-{allFaces.Count - 1})." };

            Undo.RecordObject(pbMesh, "Delete Faces");
            WorkflowManager.SnapshotObject(pbMesh);

            var facesToDelete = validIndices.Select(i => allFaces[i]).ToArray();
            pbMesh.DeleteFaces(facesToDelete);

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                deletedCount = validIndices.Count,
                remainingFaces = pbMesh.faceCount,
                remainingVertices = pbMesh.vertexCount
            };
#endif
        }

        public static object ProBuilderMergeFaces(
            string name = null, int instanceId = 0, string path = null,
            string faceIndexes = null, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            var faces = SelectFaces(pbMesh, faceIndexes);
            if (faces.Count < 2)
                return new { error = "At least 2 faces are required to merge. Provide faceIndexes as comma-separated indices." };

            Undo.RecordObject(pbMesh, "Merge Faces");
            WorkflowManager.SnapshotObject(pbMesh);

            var merged = MergeElements.Merge(pbMesh, faces);
            if (merged == null)
                return new { error = "Failed to merge faces. Ensure the selected faces are valid." };

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                mergedFromCount = faces.Count,
                totalFaces = pbMesh.faceCount,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }

        public static object ProBuilderFlipNormals(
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
                return new { error = "No faces selected. Provide faceIndexes or omit to flip all." };

            Undo.RecordObject(pbMesh, "Flip Normals");
            WorkflowManager.SnapshotObject(pbMesh);

            foreach (var face in faces)
                face.Reverse();

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                flippedCount = faces.Count
            };
#endif
        }

        public static object ProBuilderDetachFaces(
            string name = null, int instanceId = 0, string path = null,
            string faceIndexes = null,
            bool deleteSourceFaces = false, string entityId = null)
        {
#if !PROBUILDER
            return NoProBuilder();
#else
            var (pbMesh, err) = FindProBuilderMesh(name, instanceId, path, entityId);
            if (err != null) return err;

            var faces = SelectFaces(pbMesh, faceIndexes);
            if (faces.Count == 0)
                return new { error = "No faces selected. Provide faceIndexes or omit to detach all." };

            Undo.RecordObject(pbMesh, "Detach Faces");
            WorkflowManager.SnapshotObject(pbMesh);

            var newFaces = pbMesh.DetachFaces(faces, deleteSourceFaces);

            // DetachFaces(faces, true) both appends independent copies of the requested faces and removes the
            // originals, so totalFaces/totalVertices end up close to the starting numbers (N removed, then N
            // added back as copies) — looking at the counts alone would make a perfectly normal
            // "detach and delete" call read like a no-op. So deleteSourceFaces is instead verified with a
            // count-independent reference-identity check (ProBuilder's Face doesn't override value equality, so
            // Contains here genuinely means "is the same object still alive"), and any survivors found are force-removed —
            // this also guards against DetachFaces' internal delete step failing to match the source faces by reference.
            int sourceFacesDeleted = 0;
            if (deleteSourceFaces)
            {
                var stillPresent = faces.Where(f => pbMesh.faces.Contains(f)).ToList();
                if (stillPresent.Count > 0)
                    pbMesh.DeleteFaces(stillPresent);
                sourceFacesDeleted = faces.Count(f => !pbMesh.faces.Contains(f));
            }

            pbMesh.ToMesh();
            pbMesh.Refresh();

            return new
            {
                success = true,
                name = pbMesh.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(pbMesh.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(pbMesh.gameObject),
                detachedFaceCount = newFaces?.Count ?? 0,
                deleteSourceFaces,
                sourceFacesDeleted,
                totalFaces = pbMesh.faceCount,
                totalVertices = pbMesh.vertexCount
            };
#endif
        }
    }
}

// Producer:Betsy
