using UnityEngine;
using UnityEditor;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Sample/convenience skills: simplified APIs for common operations. See GameObjectSkills and SceneSkills for full functionality.
    /// </summary>
    public static class SampleSkills
    {
        [UnitySkill("sample", "Run a small scene smoke check or the primitive creation and transform examples.",
            Category = SkillCategory.Sample, Operation = SkillOperation.Create | SkillOperation.Delete | SkillOperation.Query | SkillOperation.Modify,
            Tags = new[] { "sample", "smoke", "primitive", "transform" })]
        [SkillAction("create_cube", "Create a cube at the specified position",
            Operation = SkillOperation.Create, MutatesScene = true, Params = new[] { "x", "y", "z", "name" },
            Outputs = new[] { "name", "instanceId", "position", "message" })]
        [SkillAction("create_sphere", "Create a sphere at the specified position",
            Operation = SkillOperation.Create, MutatesScene = true, Params = new[] { "x", "y", "z", "name" },
            Outputs = new[] { "name", "instanceId", "position", "message" })]
        [SkillAction("delete_object", "Delete a GameObject by name",
            Operation = SkillOperation.Delete, TracksWorkflow = true, RiskLevel = "medium",
            Params = new[] { "objectName" }, RequiredParams = new[] { "objectName" },
            Outputs = new[] { "deleted", "message" })]
        [SkillAction("get_scene_info", "Get current scene information",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "sceneName", "scenePath", "rootObjectCount", "rootObjects" })]
        [SkillAction("set_position", "Set position of a GameObject",
            Operation = SkillOperation.Modify, MutatesScene = true, Params = new[] { "objectName", "x", "y", "z" },
            RequiredParams = new[] { "objectName", "x", "y", "z" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "position", "message" })]
        [SkillAction("set_rotation", "Set rotation of a GameObject (Euler angles)",
            Operation = SkillOperation.Modify, MutatesScene = true, Params = new[] { "objectName", "x", "y", "z" },
            RequiredParams = new[] { "objectName", "x", "y", "z" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "rotation", "message" })]
        [SkillAction("set_scale", "Set scale of a GameObject",
            Operation = SkillOperation.Modify, MutatesScene = true, Params = new[] { "objectName", "x", "y", "z" },
            RequiredParams = new[] { "objectName", "x", "y", "z" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "scale", "message" })]
        [SkillAction("find_objects", "Find all GameObjects containing a name (supports nameContains/name alias)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "nameContains", "name" }, RequiresInput = new[] { "nameContains|name" },
            Outputs = new[] { "query", "count", "objects" })]
        public static object RunSample(string action,
            float? x = null, float? y = null, float? z = null, string name = null, string objectName = null,
            string nameContains = null)
        {
            switch (action?.ToLowerInvariant())
            {
                case "create_cube":
                    return CreateCube(x ?? 0, y ?? 0, z ?? 0, name ?? "Cube");
                case "create_sphere":
                    return CreateSphere(x ?? 0, y ?? 0, z ?? 0, name ?? "Sphere");
                case "delete_object":
                    return DeleteObject(objectName);
                case "get_scene_info":
                    return GetSceneInfo();
                case "set_position":
                    return SetObjectPosition(
                        objectName, x.GetValueOrDefault(), y.GetValueOrDefault(), z.GetValueOrDefault());
                case "set_rotation":
                    return SetObjectRotation(
                        objectName, x.GetValueOrDefault(), y.GetValueOrDefault(), z.GetValueOrDefault());
                case "set_scale":
                    return SetObjectScale(objectName, x.GetValueOrDefault(), y.GetValueOrDefault(), z.GetValueOrDefault());
                case "find_objects":
                    return FindObjectsByName(nameContains, name);
                default:
                    return new { error = $"Unknown sample action: {action}." };
            }
        }

        public static object CreateCube(float x = 0, float y = 0, float z = 0, string name = "Cube")
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.position = new Vector3(x, y, z);
            Undo.RegisterCreatedObjectUndo(cube, "Create " + name);
            WorkflowManager.SnapshotObject(cube, SnapshotType.Created);
            return new { success = true, name = cube.name, entityId = UnityObjectIdUtility.GetEntityId(cube), instanceId = UnityObjectIdUtility.GetObjectId(cube), position = new { x, y, z }, message = $"Created {name} at ({x},{y},{z})" };
        }

        public static object CreateSphere(float x = 0, float y = 0, float z = 0, string name = "Sphere")
        {
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sphere.name = name;
            sphere.transform.position = new Vector3(x, y, z);
            Undo.RegisterCreatedObjectUndo(sphere, "Create " + name);
            WorkflowManager.SnapshotObject(sphere, SnapshotType.Created);
            return new { success = true, name = sphere.name, entityId = UnityObjectIdUtility.GetEntityId(sphere), instanceId = UnityObjectIdUtility.GetObjectId(sphere), position = new { x, y, z }, message = $"Created {name} at ({x},{y},{z})" };
        }

        public static object DeleteObject(string objectName)
        {
            var (obj, err) = GameObjectFinder.FindOrError(objectName);
            if (err != null) return err;
            WorkflowManager.DeleteSceneObject(obj);
            return new { success = true, deleted = objectName, message = $"Deleted {objectName}" };
        }

        public static object GetSceneInfo()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            return new
            {
                sceneName = scene.name,
                scenePath = scene.path,
                rootObjectCount = roots.Length,
                rootObjects = System.Array.ConvertAll(roots, go => go.name)
            };
        }

        public static object SetObjectPosition(string objectName, float x, float y, float z)
        {
            var (obj, err) = GameObjectFinder.FindOrError(objectName);
            if (err != null) return err;
            Undo.RecordObject(obj.transform, "Set Position");
            obj.transform.position = new Vector3(x, y, z);
            return new { success = true, name = objectName, position = new { x, y, z }, message = $"Set {objectName} position to ({x},{y},{z})" };
        }

        public static object SetObjectRotation(string objectName, float x, float y, float z)
        {
            var (obj, err) = GameObjectFinder.FindOrError(objectName);
            if (err != null) return err;
            Undo.RecordObject(obj.transform, "Set Rotation");
            obj.transform.rotation = Quaternion.Euler(x, y, z);
            return new { success = true, name = objectName, rotation = new { x, y, z }, message = $"Set {objectName} rotation to ({x},{y},{z})" };
        }

        public static object SetObjectScale(string objectName, float x, float y, float z)
        {
            var (obj, err) = GameObjectFinder.FindOrError(objectName);
            if (err != null) return err;
            Undo.RecordObject(obj.transform, "Set Scale");
            obj.transform.localScale = new Vector3(x, y, z);
            return new { success = true, name = objectName, scale = new { x, y, z }, message = $"Set {objectName} scale to ({x},{y},{z})" };
        }

        public static object FindObjectsByName(string nameContains = null, string name = null)
        {
            nameContains = nameContains ?? name;
            if (Validate.Required(nameContains, "nameContains") is object err) return err;

            var allObjects = FindHelper.FindAll<GameObject>();
            var matches = System.Array.FindAll(allObjects,
                go => go != null && go.name.IndexOf(nameContains, System.StringComparison.OrdinalIgnoreCase) >= 0);
            return new
            {
                query = nameContains,
                count = matches.Length,
                objects = System.Array.ConvertAll(matches, go => new
                {
                    name = go.name,
                    position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z }
                })
            };
        }
    }
}

// Producer:Betsy
