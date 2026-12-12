using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{

    /// <summary>
    /// Unity Behavior (com.unity.behavior) skills: discovering and inspecting behavior graph assets,
    /// attaching BehaviorGraphAgent, reading and writing blackboard variables.
    ///
    /// This package is optional, and is accessed entirely through reflection (see
    /// <see cref="BehaviorReflectionHelper"/>); when the package is missing, every skill returns the same
    /// structured installation hint, without a compile failure or a thrown exception.
    ///
    /// Node-level graph topology editing is deliberately out of scope; see the Limitations section of the
    /// module's MODULE.md.
    /// </summary>
    public static partial class BehaviorSkills
    {
        private const string PackageId = BehaviorReflectionHelper.PackageId;

        // ==================================================================================
        // Status (1 skill)
        // ==================================================================================

        [UnitySkill("behavior", "Inspect Unity Behavior graphs and agents, create graphs and wire or edit blackboard variables.",
            Category = SkillCategory.Behavior, Operation = SkillOperation.Query | SkillOperation.Analyze | SkillOperation.Create | SkillOperation.Modify,
            Tags = new[] { "behavior", "graph", "agent", "blackboard" })]
        [SkillAction("check", "Report Unity Behavior (com.unity.behavior) availability: whether the package is installed, its version, which core types resolved, and how many behavior graph assets and scene agents exist",
            Operation = SkillOperation.Query | SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "installed", "version", "types", "graphAssetCount", "agentCount" })]
        [SkillAction("list_graphs", "List behavior graph assets in the project with node count, blackboard variable count, and whether the runtime graph has been baked",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "filter", "folder", "limit" }, Outputs = new[] { "count", "graphs" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("get_info", "Read the structure summary of a behavior graph asset: node count and per-type breakdown, root nodes, blackboard variables with types and default values, subgraph dependencies, and runtime graph state",
            Operation = SkillOperation.Query | SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetPath", "maxNodes" }, RequiredParams = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "nodeCount", "nodeTypeCounts", "rootCount", "blackboard", "hasRuntimeGraph" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("create_graph", "Create an empty behavior graph asset (BehaviorAuthoringGraph) at savePath and bake its runtime graph, blackboard, and Start root through a forced reimport",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "savePath" }, RequiredParams = new[] { "savePath" },
            Outputs = new[] { "path", "name", "hasRuntimeGraph", "nodeCount" }, RequiresPackages = new[] { PackageId })]
        [SkillAction("add_agent", "Add a BehaviorGraphAgent component to a GameObject, optionally binding a behavior graph asset in the same call",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "graphAssetPath", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "instanceId", "graphAssetPath", "graphName" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("agent", "Read a BehaviorGraphAgent on a GameObject: bound graph asset, initialization/run state, and its blackboard variables plus agent-level overrides",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "instanceId", "path", "entityId" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "graphAssetPath", "isInitialised", "isStarted", "variables", "overrides" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("assign_graph", "Bind a behavior graph asset to an existing BehaviorGraphAgent by resolving the baked BehaviorGraph sub-asset at graphAssetPath",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "graphAssetPath", "name", "instanceId", "path", "entityId" },
            RequiredParams = new[] { "graphAssetPath" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "graphAssetPath", "graphName" }, RequiresPackages = new[] { PackageId })]
        [SkillAction("list_agents", "List every BehaviorGraphAgent in the loaded scenes with its bound graph, hierarchy path, and initialization/run state",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "includeInactive", "graphFilter", "limit" }, Outputs = new[] { "count", "agents" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("blackboard", "List blackboard variables with name, type, and current value. Pass graphAssetPath to read the graph asset's authoring defaults, or a GameObject to read the agent's graph variables plus its agent-level overrides",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "graphAssetPath", "name", "instanceId", "path", "entityId" },
            RequiresInput = new[] { "gameObject|graphAssetPath" }, Outputs = new[] { "source", "count", "variables" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("set_blackboard", "Set a blackboard variable value. With a GameObject locator this writes the agent-level override on that BehaviorGraphAgent; with graphAssetPath it writes the graph asset's authoring default and rebuilds the baked blackboard. Supports int/float/bool/string/enum/Vector2-3-4/Color/Quaternion and UnityEngine.Object references by asset path or scene name",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, MutatesAssets = true,
            RiskLevel = "medium",
            Params = new[] { "variable", "value", "graphAssetPath", "name", "instanceId", "path", "entityId" },
            RequiredParams = new[] { "variable" }, Outputs = new[] { "target", "variable", "type", "value", "warning" },
            RequiresPackages = new[] { PackageId })]
        public static object ManageBehavior(string action,
            string filter = null, string folder = null, int? limit = null, string assetPath = null, int maxNodes = 100,
            string savePath = null, string name = null, int instanceId = 0, string path = null,
            string graphAssetPath = null, string entityId = null, bool includeInactive = true,
            string graphFilter = null, string variable = null, object value = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "check":
                    return BehaviorStatus();
                case "list_graphs":
                    return BehaviorGraphList(filter, folder, limit ?? 100);
                case "get_info":
                    return BehaviorGraphInfo(assetPath, maxNodes);
                case "create_graph":
                    return BehaviorGraphCreate(savePath);
                case "add_agent":
                    return BehaviorAgentAdd(name, instanceId, path, graphAssetPath, entityId);
                case "agent":
                    return BehaviorAgentGet(name, instanceId, path, entityId);
                case "assign_graph":
                    return BehaviorAgentSetGraph(graphAssetPath, name, instanceId, path, entityId);
                case "list_agents":
                    return BehaviorAgentList(includeInactive, graphFilter, limit ?? 200);
                case "blackboard":
                    return BehaviorBlackboardList(graphAssetPath, name, instanceId, path, entityId);
                case "set_blackboard":
                    return BehaviorBlackboardSet(variable, value, graphAssetPath, name, instanceId, path, entityId);
                default:
                    return new { error = $"Unknown behavior action: {action}." };
            }
        }

        public static object BehaviorStatus()
        {
            var installed = BehaviorReflectionHelper.IsInstalled;
            var types = new Dictionary<string, bool>
            {
                ["BehaviorGraphAgent"] = BehaviorReflectionHelper.AgentType != null,
                ["BehaviorGraph"] = BehaviorReflectionHelper.GraphType != null,
                ["BehaviorAuthoringGraph"] = BehaviorReflectionHelper.AuthoringGraphType != null,
                ["BlackboardAsset"] = BehaviorReflectionHelper.BlackboardAssetType != null,
                ["BlackboardVariable"] = BehaviorReflectionHelper.BlackboardVariableType != null,
                ["VariableModel"] = BehaviorReflectionHelper.VariableModelType != null
            };

            if (!installed)
            {
                return new
                {
                    success = true,
                    installed = false,
                    package = PackageId,
                    version = (string)null,
                    types,
                    graphAssetCount = 0,
                    agentCount = 0,
                    hint = "Install com.unity.behavior with the package:install skill to enable the behavior_* module.",
                    docs = BehaviorReflectionHelper.DocsUrl
                };
            }

            var graphPaths = BehaviorReflectionHelper.FindGraphAssetPaths(null);
            var agentType = BehaviorReflectionHelper.AgentType;
            var agentCount = agentType != null ? FindHelper.FindAll(agentType, includeInactive: true).Length : 0;

            return new
            {
                success = true,
                installed = true,
                package = PackageId,
                version = BehaviorReflectionHelper.InstalledVersion,
                validatedVersion = "1.0.16",
                types,
                graphAssetCount = graphPaths.Length,
                agentCount,
                isPlaying = Application.isPlaying,
                docs = BehaviorReflectionHelper.DocsUrl
            };
        }

        // ==================================================================================
        // Graph assets (3 skills)
        // ==================================================================================

        public static object BehaviorGraphList(string filter = null, string folder = null, int limit = 100)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();

            var paths = BehaviorReflectionHelper.FindGraphAssetPaths(folder)
                .Where(path => string.IsNullOrWhiteSpace(filter) ||
                               path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(Math.Max(1, limit))
                .ToArray();

            var graphs = paths.Select(path =>
            {
                BehaviorReflectionHelper.TryLoadAuthoringGraph(path, out var authoring, out _);
                var nodes = authoring != null
                    ? BehaviorReflectionHelper.GetMemberOrNull(authoring, "Nodes") as IList
                    : null;

                int? variableCount = null;
                if (authoring != null &&
                    BehaviorReflectionHelper.TryGetAuthoringBlackboard(authoring, out var blackboard, out _) &&
                    BehaviorReflectionHelper.TryGetAuthoringVariables(blackboard, out var variables, out _))
                {
                    variableCount = variables.Count;
                }

                var hasRuntimeGraph = BehaviorReflectionHelper
                    .TryLoadRuntimeGraph(path, out _, out _);

                return new
                {
                    path,
                    name = Path.GetFileNameWithoutExtension(path),
                    guid = AssetDatabase.AssetPathToGUID(path),
                    nodeCount = nodes?.Count,
                    variableCount,
                    hasRuntimeGraph,
                    readable = authoring != null
                };
            }).ToArray();

            return new
            {
                success = true,
                count = graphs.Length,
                graphs
            };
        }

        public static object BehaviorGraphInfo(string assetPath, int maxNodes = 100)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();
            if (Validate.Required(assetPath, "assetPath") is object requiredError) return requiredError;
            if (Validate.SafePath(assetPath, "assetPath") is object pathError) return pathError;

            if (!BehaviorReflectionHelper.TryLoadAuthoringGraph(assetPath, out var authoring, out var loadError))
                return loadError;

            // GraphAsset.Nodes is typed List<NodeModel> (Tools/Graph/Asset/GraphAsset.cs).
            if (!BehaviorReflectionHelper.TryGetMember(authoring, out var nodesValue, out var nodesError, "Nodes"))
                return BehaviorReflectionHelper.ApiMismatch(nodesError);

            var nodes = nodesValue as IList;
            if (nodes == null)
                return BehaviorReflectionHelper.ApiMismatch("BehaviorAuthoringGraph.Nodes is not an indexable list");

            var nodeTypeCounts = nodes.Cast<object>()
                .Where(node => node != null)
                .GroupBy(node => node.GetType().Name, StringComparer.Ordinal)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new { type = group.Key, count = group.Count() })
                .ToArray();

            var describedNodes = nodes.Cast<object>()
                .Where(node => node != null)
                .Take(Math.Max(1, maxNodes))
                .Select(DescribeNodeModel)
                .ToArray();

            object blackboardInfo = null;
            string blackboardWarning = null;
            if (BehaviorReflectionHelper.TryGetAuthoringBlackboard(authoring, out var blackboard, out _) &&
                BehaviorReflectionHelper.TryGetAuthoringVariables(blackboard, out var variables, out _))
            {
                blackboardInfo = new
                {
                    name = (blackboard as UnityEngine.Object)?.name,
                    variableCount = variables.Count,
                    variables = variables.Cast<object>()
                        .Select(BehaviorReflectionHelper.DescribeAuthoringVariable)
                        .Where(item => item != null)
                        .ToArray()
                };
            }
            else
            {
                blackboardWarning = "Blackboard could not be read — open the graph once in the Behavior editor window.";
            }

            var roots = BehaviorReflectionHelper.GetMemberOrNull(authoring, "Roots") as IList;
            var subgraphs = BehaviorReflectionHelper.GetMemberOrNull(authoring, "SubgraphsInfo") as IEnumerable;
            var subgraphPaths = subgraphs?.Cast<object>()
                .Select(info => BehaviorReflectionHelper.GetMemberOrNull(info, "Asset") as UnityEngine.Object)
                .Where(asset => asset != null)
                .Select(AssetDatabase.GetAssetPath)
                .Where(path => !string.IsNullOrEmpty(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray() ?? Array.Empty<string>();

            var hasRuntimeGraph = BehaviorReflectionHelper.TryLoadRuntimeGraph(assetPath, out var runtimeGraph, out _);

            return new
            {
                success = true,
                assetPath,
                name = authoring.name,
                description = BehaviorReflectionHelper.GetMemberOrNull(authoring, "Description")?.ToString(),
                nodeCount = nodes.Count,
                nodeTypeCounts,
                nodes = describedNodes,
                nodesTruncated = nodes.Count > describedNodes.Length,
                rootCount = roots?.Count,
                blackboard = blackboardInfo,
                subgraphDependencies = subgraphPaths,
                hasRuntimeGraph,
                runtimeGraphName = (runtimeGraph as UnityEngine.Object)?.name,
                warning = blackboardWarning
            };
        }

        public static object BehaviorGraphCreate(string savePath)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();
            if (Validate.Required(savePath, "savePath") is object requiredError) return requiredError;

            var authoringType = BehaviorReflectionHelper.AuthoringGraphType;
            if (authoringType == null)
                return BehaviorReflectionHelper.ApiMismatch("type Unity.Behavior.BehaviorAuthoringGraph was not found");

            var fileName = Path.GetFileNameWithoutExtension(savePath);
            var resolvedPath = RenderPipelineSkillsCommon.ResolveAssetSavePath(
                savePath,
                string.IsNullOrWhiteSpace(fileName) ? "New Behavior Graph" : fileName,
                ".asset");

            if (Validate.SafePath(resolvedPath, "savePath") is object pathError) return pathError;
            if (File.Exists(resolvedPath))
                return new { error = $"Asset already exists: {resolvedPath}" };

            RenderPipelineSkillsCommon.EnsureAssetFolderExists(resolvedPath);

            ScriptableObject instance;
            try
            {
                instance = ScriptableObject.CreateInstance(authoringType);
            }
            catch (Exception ex)
            {
                return BehaviorReflectionHelper.ApiMismatch(
                    $"ScriptableObject.CreateInstance(BehaviorAuthoringGraph) threw: {ex.InnerException?.Message ?? ex.Message}");
            }

            if (instance == null)
                return BehaviorReflectionHelper.ApiMismatch("ScriptableObject.CreateInstance(BehaviorAuthoringGraph) returned null");

            try
            {
                AssetDatabase.CreateAsset(instance, resolvedPath);
            }
            catch (Exception ex)
            {
                UnityEngine.Object.DestroyImmediate(instance);
                return new { error = $"Failed to create asset at {resolvedPath}: {ex.Message}" };
            }

            // Behavior's asset postprocessor calls BehaviorAuthoringGraph.ValidateAsset() on import,
            // which is what creates the blackboard, the baked BehaviorGraph sub-asset, the debug info
            // sub-asset, and the required Start root node.
            AssetDatabase.ImportAsset(resolvedPath, ImportAssetOptions.ForceUpdate);

            var created = AssetDatabase.LoadMainAssetAtPath(resolvedPath);
            if (created == null)
                return new { error = $"Asset was created but could not be reloaded: {resolvedPath}" };

            string bakeWarning = null;
            if (!BehaviorReflectionHelper.TryLoadRuntimeGraph(resolvedPath, out _, out _))
            {
                // Fallback: in some import orderings the postprocessor hasn't finished baking yet.
                // Both of these members are public on BehaviorAuthoringGraph
                // （Authoring/Asset/BehaviorAuthoringGraph.cs）。
                BehaviorReflectionHelper.TryInvoke(created, "EnsureAuthoringDataIsUpToDate", null, out _, out _);
                BehaviorReflectionHelper.TryInvoke(created, "BuildRuntimeGraph", new object[] { true }, out _, out _);
                BehaviorReflectionHelper.TryInvoke(created, "SaveAsset", null, out _, out _);
                AssetDatabase.SaveAssets();
            }

            var hasRuntimeGraph = BehaviorReflectionHelper.TryLoadRuntimeGraph(resolvedPath, out var runtimeGraph, out _);
            if (!hasRuntimeGraph)
            {
                bakeWarning = "The runtime BehaviorGraph sub-asset was not baked. " +
                              "Open the graph once in the Behavior editor window before assigning it to an agent.";
            }

            WorkflowManager.SnapshotCreatedAsset(created);

            var nodes = BehaviorReflectionHelper.GetMemberOrNull(created, "Nodes") as IList;

            return new
            {
                success = true,
                path = resolvedPath,
                name = created.name,
                hasRuntimeGraph,
                runtimeGraphName = (runtimeGraph as UnityEngine.Object)?.name,
                nodeCount = nodes?.Count,
                warning = bakeWarning
            };
        }

        // ==================================================================================
        // Agent (4 skills)
        // ==================================================================================

        public static object BehaviorAgentAdd(string name = null, int instanceId = 0, string path = null,
            string graphAssetPath = null, string entityId = null)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();

            var agentType = BehaviorReflectionHelper.AgentType;
            if (agentType == null)
                return BehaviorReflectionHelper.ApiMismatch("type Unity.Behavior.BehaviorGraphAgent was not found");

            var (go, findError) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findError != null) return findError;

            // Resolve the graph before touching the scene, so a bad path doesn't leave behind a half-configured agent.
            UnityEngine.Object runtimeGraph = null;
            if (!string.IsNullOrWhiteSpace(graphAssetPath))
            {
                var resolveError = ResolveRuntimeGraph(graphAssetPath, out runtimeGraph);
                if (resolveError != null) return resolveError;
            }

            var existing = go.GetComponent(agentType);
            var created = existing == null;
            var agent = existing;

            if (created)
            {
                try
                {
                    agent = Undo.AddComponent(go, agentType);
                }
                catch (Exception ex)
                {
                    return new { error = $"Failed to add BehaviorGraphAgent to '{go.name}': {ex.Message}" };
                }

                if (agent == null)
                    return new { error = $"Failed to add BehaviorGraphAgent to '{go.name}'." };
            }

            if (runtimeGraph != null)
            {
                var assignError = AssignResolvedGraph(agent, runtimeGraph);
                if (assignError != null) return assignError;
            }

            EditorUtility.SetDirty(go);
            WorkflowManager.SnapshotObject(go, created ? SnapshotType.Created : SnapshotType.Modified);

            return new
            {
                success = true,
                gameObject = go.name,
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                entityId = UnityObjectIdUtility.GetEntityId(go),
                hierarchyPath = GameObjectFinder.GetPath(go),
                componentAdded = created,
                graphAssetPath = string.IsNullOrWhiteSpace(graphAssetPath) ? null : graphAssetPath,
                graphName = BehaviorReflectionHelper.GetMemberOrNull(agent, "Graph") is UnityEngine.Object boundGraph
                    ? boundGraph.name
                    : null
            };
        }

        public static object BehaviorAgentGet(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();

            var (agent, agentError) = FindAgentOrError(name, instanceId, path, entityId);
            if (agentError != null) return agentError;

            var graph = BehaviorReflectionHelper.GetMemberOrNull(agent, "Graph") as UnityEngine.Object;
            var variables = BehaviorReflectionHelper.GetRuntimeVariables(graph);
            var overrides = BehaviorReflectionHelper
                .GetMemberOrNull(agent, "m_BlackboardVariableOverridesList") as IList;

            return new
            {
                success = true,
                gameObject = agent.gameObject.name,
                instanceId = UnityObjectIdUtility.GetObjectId(agent.gameObject),
                entityId = UnityObjectIdUtility.GetEntityId(agent.gameObject),
                hierarchyPath = GameObjectFinder.GetPath(agent.gameObject),
                enabled = agent is Behaviour behaviour && behaviour.enabled,
                graphName = graph != null ? graph.name : null,
                graphAssetPath = graph != null ? AssetDatabase.GetAssetPath(graph) : null,
                isInitialised = BehaviorReflectionHelper.GetMemberOrNull(agent, "m_IsInitialised") as bool?,
                isStarted = BehaviorReflectionHelper.GetMemberOrNull(agent, "m_IsStarted") as bool?,
                isRunning = graph != null ? BehaviorReflectionHelper.GetMemberOrNull(graph, "IsRunning") as bool? : null,
                variableCount = variables?.Count,
                variables = variables?.Cast<object>()
                    .Select(variable => BehaviorReflectionHelper.DescribeRuntimeVariable(variable, "graph"))
                    .Where(item => item != null)
                    .ToArray(),
                overrides = overrides?.Cast<object>()
                    .Select(variable => BehaviorReflectionHelper.DescribeRuntimeVariable(variable, "agentOverride"))
                    .Where(item => item != null)
                    .ToArray()
            };
        }

        public static object BehaviorAgentSetGraph(string graphAssetPath, string name = null, int instanceId = 0,
            string path = null, string entityId = null)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();
            if (Validate.Required(graphAssetPath, "graphAssetPath") is object requiredError) return requiredError;

            var (agent, agentError) = FindAgentOrError(name, instanceId, path, entityId);
            if (agentError != null) return agentError;

            var resolveError = ResolveRuntimeGraph(graphAssetPath, out var runtimeGraph);
            if (resolveError != null) return resolveError;

            var assignError = AssignResolvedGraph(agent, runtimeGraph);
            if (assignError != null) return assignError;

            WorkflowManager.SnapshotObject(agent);

            var graph = BehaviorReflectionHelper.GetMemberOrNull(agent, "Graph") as UnityEngine.Object;
            return new
            {
                success = true,
                gameObject = agent.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(agent.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(agent.gameObject),
                graphAssetPath,
                graphName = graph != null ? graph.name : null
            };
        }

        public static object BehaviorAgentList(bool includeInactive = true, string graphFilter = null, int limit = 200)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();

            var agentType = BehaviorReflectionHelper.AgentType;
            if (agentType == null)
                return BehaviorReflectionHelper.ApiMismatch("type Unity.Behavior.BehaviorGraphAgent was not found");

            var agents = FindHelper.FindAll(agentType, includeInactive)
                .OfType<Component>()
                .Select(agent =>
                {
                    var graph = BehaviorReflectionHelper.GetMemberOrNull(agent, "Graph") as UnityEngine.Object;
                    return new
                    {
                        gameObject = agent.gameObject.name,
                        instanceId = UnityObjectIdUtility.GetObjectId(agent.gameObject),
                        entityId = UnityObjectIdUtility.GetEntityId(agent.gameObject),
                        hierarchyPath = GameObjectFinder.GetPath(agent.gameObject),
                        activeInHierarchy = agent.gameObject.activeInHierarchy,
                        enabled = agent is Behaviour behaviour && behaviour.enabled,
                        graphName = graph != null ? graph.name : null,
                        graphAssetPath = graph != null ? AssetDatabase.GetAssetPath(graph) : null,
                        isInitialised = BehaviorReflectionHelper.GetMemberOrNull(agent, "m_IsInitialised") as bool?,
                        isStarted = BehaviorReflectionHelper.GetMemberOrNull(agent, "m_IsStarted") as bool?,
                        isRunning = graph != null
                            ? BehaviorReflectionHelper.GetMemberOrNull(graph, "IsRunning") as bool?
                            : null
                    };
                })
                .Where(agent => string.IsNullOrWhiteSpace(graphFilter) ||
                                (agent.graphName ?? string.Empty).IndexOf(graphFilter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                (agent.graphAssetPath ?? string.Empty).IndexOf(graphFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(agent => agent.hierarchyPath, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Max(1, limit))
                .ToArray();

            return new
            {
                success = true,
                count = agents.Length,
                isPlaying = Application.isPlaying,
                agents
            };
        }

    }
}

// Producer:Betsy
