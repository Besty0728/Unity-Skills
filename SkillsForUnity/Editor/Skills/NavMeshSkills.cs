using UnityEngine;
using UnityEngine.AI;
using UnityEditor;
using UnityEditor.AI;
using System.Collections.Generic;

namespace UnitySkills
{
    /// <summary>
    /// Unified NavMesh skill (<c>navmesh</c>): bake/clear NavMesh data, calculate paths, sample positions,
    /// add/configure NavMeshAgent and NavMeshObstacle components, set area costs, and inspect build settings.
    /// </summary>
    public static class NavMeshSkills
    {
        private static readonly string[] ValidActions =
        {
            "bake", "clear", "calculate_path", "sample_position", "agent", "obstacle", "area_cost", "get_settings"
        };

        private static readonly string[] ComponentModes = { "add", "set" };

        [UnitySkill("navmesh",
            "Manage NavMesh baking, pathfinding queries, agents, obstacles, area costs, and build settings via action (bake, clear, calculate_path, sample_position, agent, obstacle, area_cost, get_settings). Scene actions locate targets by name/entityId/instanceId/path.",
            Category = SkillCategory.NavMesh,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Execute,
            Tags = new[] { "navmesh", "navigation", "pathfinding", "bake", "agent", "obstacle", "area" },
            Outputs = new[] { "success", "gameObject", "status", "found", "agentRadius" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("bake",
            "Bake the scene NavMesh synchronously (LongRunning: blocks the Editor main thread on large scenes).",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            LongRunning = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new string[0],
            Outputs = new[] { "success", "message" })]
        [SkillAction("clear",
            "Clear all baked NavMesh data in the scene (NeverInSemi; cannot be undone).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            MutatesScene = true, RiskLevel = "high",
            Params = new string[0],
            Outputs = new[] { "success", "warning" })]
        [SkillAction("calculate_path",
            "Calculate a NavMesh path between two world points. valid is true only for PathComplete; PathPartial still returns corners with valid=false.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "startX", "startY", "startZ", "endX", "endY", "endZ", "areaMask" },
            RequiredParams = new[] { "startX", "startY", "startZ", "endX", "endY", "endZ" },
            Outputs = new[] { "status", "valid", "distance", "cornerCount", "corners" })]
        [SkillAction("sample_position",
            "Find the nearest point on the NavMesh within maxDistance of (x, y, z).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "x", "y", "z", "maxDistance" },
            RequiredParams = new[] { "x", "y", "z" },
            Outputs = new[] { "success", "found", "point", "distance" })]
        [SkillAction("agent",
            "Add (mode='add') or configure (mode='set') a NavMeshAgent on a GameObject (auto-inferred: 'set' when any property is given, else 'add').",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "mode", "speed", "acceleration", "angularSpeed", "radius", "height", "stoppingDistance" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "gameObject", "speed", "radius" })]
        [SkillAction("obstacle",
            "Add (mode='add') or configure (mode='set') a NavMeshObstacle on a GameObject (auto-inferred: 'set' when shape/size/carving is given, else 'add').",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "mode", "carve", "shape", "sizeX", "sizeY", "sizeZ", "carving" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "gameObject", "shape", "carving" })]
        [SkillAction("area_cost",
            "Set traversal cost (>= 0) for a NavMesh area index (0-31).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "areaIndex", "cost" },
            RequiredParams = new[] { "areaIndex", "cost" },
            Outputs = new[] { "success", "areaIndex", "cost" })]
        [SkillAction("get_settings",
            "Get default NavMesh build settings (agentRadius, agentHeight, agentSlope, agentClimb).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            Outputs = new[] { "success", "agentRadius", "agentHeight", "agentSlope", "agentClimb" })]
        public static object ManageNavMesh(
            [SkillParam("Action: bake, clear, calculate_path, sample_position, agent, obstacle, area_cost, or get_settings.")]
            string action,
            // Shared target locators (agent / obstacle)
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            // mode (agent / obstacle)
            [SkillParam("Sub-mode for agent/obstacle: 'add' or 'set' (auto-inferred when omitted).")]
            string mode = null,
            // calculate_path
            float? startX = null, float? startY = null, float? startZ = null,
            float? endX = null, float? endY = null, float? endZ = null,
            int areaMask = UnityEngine.AI.NavMesh.AllAreas,
            // sample_position
            float? x = null, float? y = null, float? z = null,
            float maxDistance = 10f,
            // agent
            float? speed = null, float? acceleration = null, float? angularSpeed = null,
            float? radius = null, float? height = null, float? stoppingDistance = null,
            // obstacle
            bool carve = true,
            [SkillParam("NavMeshObstacleShape enum name (Box or Capsule); an unknown value is rejected before any write.")]
            string shape = null,
            float? sizeX = null, float? sizeY = null, float? sizeZ = null,
            bool? carving = null,
            // area_cost
            int? areaIndex = null,
            float? cost = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "bake":
                    return NavMeshBake();

                case "clear":
                    return NavMeshClear();

                case "calculate_path":
                    if (!startX.HasValue) return Validate.Required(null, "startX");
                    if (!startY.HasValue) return Validate.Required(null, "startY");
                    if (!startZ.HasValue) return Validate.Required(null, "startZ");
                    if (!endX.HasValue) return Validate.Required(null, "endX");
                    if (!endY.HasValue) return Validate.Required(null, "endY");
                    if (!endZ.HasValue) return Validate.Required(null, "endZ");
                    return NavMeshCalculatePath(startX.Value, startY.Value, startZ.Value, endX.Value, endY.Value, endZ.Value, areaMask);

                case "sample_position":
                    if (!x.HasValue) return Validate.Required(null, "x");
                    if (!y.HasValue) return Validate.Required(null, "y");
                    if (!z.HasValue) return Validate.Required(null, "z");
                    return NavMeshSamplePosition(x.Value, y.Value, z.Value, maxDistance);

                case "agent":
                {
                    bool hasSetProps = speed.HasValue || acceleration.HasValue || angularSpeed.HasValue ||
                                       radius.HasValue || height.HasValue || stoppingDistance.HasValue;
                    string resolvedMode = string.IsNullOrWhiteSpace(mode)
                        ? (hasSetProps ? "set" : "add")
                        : mode.Trim().ToLowerInvariant();
                    switch (resolvedMode)
                    {
                        case "add":
                            return NavMeshAddAgent(name, instanceId, path, entityId);
                        case "set":
                            return NavMeshSetAgent(name, instanceId, path, speed, acceleration, angularSpeed, radius, height, stoppingDistance, entityId);
                        default:
                            return SkillParamUtil.InvalidValueError(mode, "mode", ComponentModes);
                    }
                }

                case "obstacle":
                {
                    bool hasSetProps = !string.IsNullOrEmpty(shape) || sizeX.HasValue || sizeY.HasValue || sizeZ.HasValue || carving.HasValue;
                    string resolvedMode = string.IsNullOrWhiteSpace(mode)
                        ? (hasSetProps ? "set" : "add")
                        : mode.Trim().ToLowerInvariant();
                    switch (resolvedMode)
                    {
                        case "add":
                            return NavMeshAddObstacle(name, instanceId, path, carve, entityId);
                        case "set":
                            return NavMeshSetObstacle(name, instanceId, path, shape, sizeX, sizeY, sizeZ, carving, entityId);
                        default:
                            return SkillParamUtil.InvalidValueError(mode, "mode", ComponentModes);
                    }
                }

                case "area_cost":
                    if (!areaIndex.HasValue) return Validate.Required(null, "areaIndex");
                    if (!cost.HasValue) return Validate.Required(null, "cost");
                    return NavMeshSetAreaCost(areaIndex.Value, cost.Value);

                case "get_settings":
                    return NavMeshGetSettings();

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        // ============================================================
        // Action implementations (non-skill C# helpers)
        // ============================================================

        public static object NavMeshBake()
        {
            // CS0618 exemption: UnityEditor.AI.NavMeshBuilder is still the only entry point for a global editor
            // bake; the recommended replacement UnityEngine.AI.NavMeshBuilder is a runtime incremental-build API
            // (not equivalent), and componentized NavMeshSurface requires taking a dependency on the AI
            // Navigation package — both are out of scope for this skill's semantics.
#pragma warning disable 0618
            UnityEditor.AI.NavMeshBuilder.BuildNavMesh();
#pragma warning restore 0618
            return new { success = true, message = "NavMesh baked successfully" };
        }

        public static object NavMeshClear()
        {
            // CS0618 exemption: same as NavMeshBake — the legacy API is the only equivalent entry point for a global clear.
#pragma warning disable 0618
            UnityEditor.AI.NavMeshBuilder.ClearAllNavMeshes();
#pragma warning restore 0618
            return new { success = true, warning = "NavMesh cleared. This operation cannot be undone." };
        }

        public static object NavMeshCalculatePath(
            float startX, float startY, float startZ,
            float endX, float endY, float endZ,
            int areaMask = UnityEngine.AI.NavMesh.AllAreas)
        {
            var startPos = new Vector3(startX, startY, startZ);
            var endPos = new Vector3(endX, endY, endZ);

            NavMeshPath path = new NavMeshPath();
            bool hasPath = UnityEngine.AI.NavMesh.CalculatePath(startPos, endPos, areaMask, path);

            if (!hasPath)
                return new { status = "NoPath", valid = false };

            float distance = 0f;
            if (path.status == NavMeshPathStatus.PathComplete || path.status == NavMeshPathStatus.PathPartial)
            {
                for (int i = 0; i < path.corners.Length - 1; i++)
                    distance += Vector3.Distance(path.corners[i], path.corners[i + 1]);
            }

            var corners = new List<object>();
            foreach (var c in path.corners)
            {
                corners.Add(new { x = c.x, y = c.y, z = c.z });
            }

            return new
            {
                status = path.status.ToString(),
                valid = path.status == NavMeshPathStatus.PathComplete,
                distance,
                cornerCount = path.corners.Length,
                corners
            };
        }

        public static object NavMeshAddAgent(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, err) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (err != null) return err;
            if (go.GetComponent<NavMeshAgent>() != null) return new { error = $"{go.name} already has NavMeshAgent" };
            var agent = Undo.AddComponent<NavMeshAgent>(go);
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            return new { success = true, gameObject = go.name, speed = agent.speed, radius = agent.radius };
        }

        public static object NavMeshSetAgent(string name = null, int instanceId = 0, string path = null,
            float? speed = null, float? acceleration = null, float? angularSpeed = null,
            float? radius = null, float? height = null, float? stoppingDistance = null, string entityId = null)
        {
            var (go, err) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (err != null) return err;
            var agent = go.GetComponent<NavMeshAgent>();
            if (agent == null) return new { error = $"No NavMeshAgent on {go.name}" };
            WorkflowManager.SnapshotObject(agent);
            Undo.RecordObject(agent, "Set NavMeshAgent");
            if (speed.HasValue) agent.speed = speed.Value;
            if (acceleration.HasValue) agent.acceleration = acceleration.Value;
            if (angularSpeed.HasValue) agent.angularSpeed = angularSpeed.Value;
            if (radius.HasValue) agent.radius = radius.Value;
            if (height.HasValue) agent.height = height.Value;
            if (stoppingDistance.HasValue) agent.stoppingDistance = stoppingDistance.Value;
            return new { success = true, gameObject = go.name, speed = agent.speed, radius = agent.radius };
        }

        public static object NavMeshAddObstacle(string name = null, int instanceId = 0, string path = null, bool carve = true, string entityId = null)
        {
            var (go, err) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (err != null) return err;
            if (go.GetComponent<NavMeshObstacle>() != null) return new { error = $"{go.name} already has NavMeshObstacle" };
            var obs = Undo.AddComponent<NavMeshObstacle>(go);
            obs.carving = carve;
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            return new { success = true, gameObject = go.name, shape = obs.shape.ToString(), carving = obs.carving };
        }

        public static object NavMeshSetObstacle(string name = null, int instanceId = 0, string path = null,
            string shape = null, float? sizeX = null, float? sizeY = null, float? sizeZ = null, bool? carving = null, string entityId = null)
        {
            var (go, err) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (err != null) return err;
            var obs = go.GetComponent<NavMeshObstacle>();
            if (obs == null) return new { error = $"No NavMeshObstacle on {go.name}" };

            // Must resolve before any write: otherwise an invalid shape would be silently dropped while
            // size/carving in the same call still get written, and the response would still report success.
            if (!SkillParamUtil.TryParseOptionalEnum<NavMeshObstacleShape>(shape, "shape", out var s, out var shapeError))
                return shapeError;

            WorkflowManager.SnapshotObject(obs);
            Undo.RecordObject(obs, "Set NavMeshObstacle");
            if (s.HasValue) obs.shape = s.Value;
            if (sizeX.HasValue || sizeY.HasValue || sizeZ.HasValue)
            {
                var sz = obs.size;
                obs.size = new Vector3(sizeX ?? sz.x, sizeY ?? sz.y, sizeZ ?? sz.z);
            }
            if (carving.HasValue) obs.carving = carving.Value;
            return new { success = true, gameObject = go.name, shape = obs.shape.ToString(), carving = obs.carving };
        }

        public static object NavMeshSamplePosition(float x, float y, float z, float maxDistance = 10f)
        {
            var sourcePos = new Vector3(x, y, z);
            if (UnityEngine.AI.NavMesh.SamplePosition(sourcePos, out NavMeshHit hit, maxDistance, UnityEngine.AI.NavMesh.AllAreas))
                return new { success = true, found = true, point = new { x = hit.position.x, y = hit.position.y, z = hit.position.z }, distance = hit.distance };
            return new { success = true, found = false };
        }

        public static object NavMeshSetAreaCost(int areaIndex, float cost)
        {
            if (Validate.InRange(areaIndex, 0, 31, "areaIndex") is object err1) return err1;
            if (cost < 0) return new { error = "cost must be >= 0" };
            UnityEngine.AI.NavMesh.SetAreaCost(areaIndex, cost);
            return new { success = true, areaIndex, cost };
        }

        public static object NavMeshGetSettings()
        {
            var settings = UnityEngine.AI.NavMesh.GetSettingsByIndex(0);
            return new
            {
                success = true,
                agentRadius = settings.agentRadius,
                agentHeight = settings.agentHeight,
                agentSlope = settings.agentSlope,
                agentClimb = settings.agentClimb
            };
        }
    }
}

// Producer:Betsy
