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
    public static partial class BehaviorSkills
    {
        // ==================================================================================
        // Blackboard (2 skills)
        // ==================================================================================

        public static object BehaviorBlackboardList(string graphAssetPath = null, string name = null,
            int instanceId = 0, string path = null, string entityId = null)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();

            var hasGameObject = !string.IsNullOrWhiteSpace(name) || instanceId != 0 || !string.IsNullOrWhiteSpace(path) ||
                UnityObjectIdUtility.IsGivenEntityId(entityId);
            if (!hasGameObject && string.IsNullOrWhiteSpace(graphAssetPath))
            {
                return new
                {
                    error = "Provide either graphAssetPath (asset defaults) or a GameObject locator (name/entityId/instanceId/path) for an agent.",
                    suggestedFixes = new[]
                    {
                        "behavior:list_graphs returns the graphAssetPath values in this project.",
                        "behavior:list_agents returns the GameObjects carrying a BehaviorGraphAgent."
                    }
                };
            }

            if (hasGameObject)
            {
                var (agent, agentError) = FindAgentOrError(name, instanceId, path, entityId);
                if (agentError != null) return agentError;

                var graph = BehaviorReflectionHelper.GetMemberOrNull(agent, "Graph") as UnityEngine.Object;
                if (graph == null)
                {
                    return new
                    {
                        error = $"BehaviorGraphAgent on '{agent.gameObject.name}' has no graph assigned.",
                        suggestedFixes = new[] { "Bind one with behavior:assign_graph first." }
                    };
                }

                var runtimeVariables = BehaviorReflectionHelper.GetRuntimeVariables(graph);
                var overrides = BehaviorReflectionHelper
                    .GetMemberOrNull(agent, "m_BlackboardVariableOverridesList") as IList;

                return new
                {
                    success = true,
                    source = "agent",
                    gameObject = agent.gameObject.name,
                    graphName = graph.name,
                    graphAssetPath = AssetDatabase.GetAssetPath(graph),
                    count = runtimeVariables?.Count ?? 0,
                    variables = runtimeVariables?.Cast<object>()
                        .Select(variable => BehaviorReflectionHelper.DescribeRuntimeVariable(variable, "graph"))
                        .Where(item => item != null)
                        .ToArray() ?? Array.Empty<object>(),
                    overrides = overrides?.Cast<object>()
                        .Select(variable => BehaviorReflectionHelper.DescribeRuntimeVariable(variable, "agentOverride"))
                        .Where(item => item != null)
                        .ToArray() ?? Array.Empty<object>(),
                    note = "In edit mode the graph values are the shared asset defaults; per-agent values live in overrides."
                };
            }

            if (Validate.SafePath(graphAssetPath, "graphAssetPath") is object pathError) return pathError;
            if (!BehaviorReflectionHelper.TryLoadAuthoringGraph(graphAssetPath, out var authoring, out var loadError))
                return loadError;
            if (!BehaviorReflectionHelper.TryGetAuthoringBlackboard(authoring, out var blackboard, out var blackboardError))
                return blackboardError;
            if (!BehaviorReflectionHelper.TryGetAuthoringVariables(blackboard, out var variables, out var variablesError))
                return variablesError;

            return new
            {
                success = true,
                source = "asset",
                graphAssetPath,
                graphName = authoring.name,
                blackboardName = (blackboard as UnityEngine.Object)?.name,
                count = variables.Count,
                variables = variables.Cast<object>()
                    .Select(BehaviorReflectionHelper.DescribeAuthoringVariable)
                    .Where(item => item != null)
                    .ToArray()
            };
        }

        public static object BehaviorBlackboardSet(string variable, object value = null, string graphAssetPath = null,
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            if (!BehaviorReflectionHelper.IsInstalled) return BehaviorReflectionHelper.NotInstalled();
            if (Validate.Required(variable, "variable") is object requiredError) return requiredError;

            var hasGameObject = !string.IsNullOrWhiteSpace(name) || instanceId != 0 || !string.IsNullOrWhiteSpace(path) ||
                UnityObjectIdUtility.IsGivenEntityId(entityId);
            if (!hasGameObject && string.IsNullOrWhiteSpace(graphAssetPath))
            {
                return new
                {
                    error = "Provide either a GameObject locator (name/entityId/instanceId/path) to set an agent override, " +
                            "or graphAssetPath to set the graph asset default.",
                    suggestedFixes = new[]
                    {
                        "behavior:list_agents returns the GameObjects carrying a BehaviorGraphAgent.",
                        "behavior:blackboard shows the available variable names and their declared types."
                    }
                };
            }

            return hasGameObject
                ? SetAgentBlackboardVariable(variable, value, name, instanceId, path, entityId)
                : SetAssetBlackboardVariable(variable, value, graphAssetPath);
        }

        // ==================================================================================
        // Internal implementation
        // ==================================================================================

        private static object SetAgentBlackboardVariable(string variableName, object value, string name,
            int instanceId, string path, string entityId)
        {
            var (agent, agentError) = FindAgentOrError(name, instanceId, path, entityId);
            if (agentError != null) return agentError;

            var graph = BehaviorReflectionHelper.GetMemberOrNull(agent, "Graph") as UnityEngine.Object;
            if (graph == null)
            {
                return new
                {
                    error = $"BehaviorGraphAgent on '{agent.gameObject.name}' has no graph assigned.",
                    suggestedFixes = new[] { "Bind one with behavior:assign_graph first." }
                };
            }

            var graphVariables = BehaviorReflectionHelper.GetRuntimeVariables(graph);
            var overrides = BehaviorReflectionHelper
                .GetMemberOrNull(agent, "m_BlackboardVariableOverridesList") as IList;

            var declaredType = BehaviorReflectionHelper.FindVariableType(overrides, variableName)
                               ?? BehaviorReflectionHelper.FindVariableType(graphVariables, variableName);

            if (declaredType == null)
            {
                return new
                {
                    error = $"Blackboard variable '{variableName}' was not found on graph '{graph.name}'.",
                    availableVariables = BehaviorReflectionHelper.ListVariableNames(graphVariables),
                    suggestedFixes = new[] { "Variable names are case-sensitive: call behavior:blackboard to see the exact variable names." }
                };
            }

            if (!BehaviorReflectionHelper.TryConvertValue(value, declaredType, out var converted, out var convertError))
            {
                return new
                {
                    error = $"Cannot set '{variableName}' ({declaredType.Name}): {convertError}",
                    variable = variableName,
                    expectedType = declaredType.FullName
                };
            }

            // BehaviorGraphAgent.SetVariableValue<TValue>(string, TValue) writes an agent-level override
            // when the agent isn't yet initialized (always true in edit mode), and writes to the running
            // graph instance in play mode.
            var setter = BehaviorReflectionHelper.AgentType
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, "SetVariableValue", StringComparison.Ordinal) &&
                    candidate.IsGenericMethodDefinition &&
                    candidate.GetGenericArguments().Length == 1 &&
                    candidate.GetParameters().Length == 2 &&
                    candidate.GetParameters()[0].ParameterType == typeof(string));

            if (setter == null)
                return BehaviorReflectionHelper.ApiMismatch("BehaviorGraphAgent.SetVariableValue<T>(string, T) was not found");

            Undo.RegisterCompleteObjectUndo(agent, $"Set Behavior Variable {variableName}");

            bool applied;
            try
            {
                var result = setter.MakeGenericMethod(declaredType).Invoke(agent, new[] { variableName, converted });
                applied = result is bool boolResult && boolResult;
            }
            catch (Exception ex)
            {
                return new
                {
                    error = $"BehaviorGraphAgent.SetVariableValue threw: {ex.InnerException?.Message ?? ex.Message}",
                    variable = variableName
                };
            }

            if (!applied)
            {
                return new
                {
                    error = $"The agent rejected the write to '{variableName}'. The variable may not exist on the bound graph.",
                    variable = variableName,
                    availableVariables = BehaviorReflectionHelper.ListVariableNames(graphVariables)
                };
            }

            EditorUtility.SetDirty(agent);
            WorkflowManager.SnapshotObject(agent);

            return new
            {
                success = true,
                target = "agent",
                gameObject = agent.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(agent.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(agent.gameObject),
                graphName = graph.name,
                variable = variableName,
                type = declaredType.Name,
                value = RenderPipelineSkillsCommon.ToSerializableValue(converted),
                note = Application.isPlaying
                    ? "Play mode: written to the running graph instance."
                    : "Edit mode: written as an agent-level override, visible in the Inspector."
            };
        }

        private static object SetAssetBlackboardVariable(string variableName, object value, string graphAssetPath)
        {
            if (Validate.SafePath(graphAssetPath, "graphAssetPath") is object pathError) return pathError;
            if (!BehaviorReflectionHelper.TryLoadAuthoringGraph(graphAssetPath, out var authoring, out var loadError))
                return loadError;
            if (!BehaviorReflectionHelper.TryGetAuthoringBlackboard(authoring, out var blackboard, out var blackboardError))
                return blackboardError;
            if (!BehaviorReflectionHelper.TryGetAuthoringVariables(blackboard, out var variables, out var variablesError))
                return variablesError;

            object target = null;
            foreach (var candidate in variables)
            {
                if (candidate == null) continue;
                if (string.Equals(BehaviorReflectionHelper.GetMemberOrNull(candidate, "Name")?.ToString(),
                        variableName, StringComparison.Ordinal))
                {
                    target = candidate;
                    break;
                }
            }

            if (target == null)
            {
                return new
                {
                    error = $"Blackboard variable '{variableName}' was not found on graph asset '{graphAssetPath}'.",
                    availableVariables = BehaviorReflectionHelper.ListVariableNames(variables),
                    suggestedFixes = new[] { "Call behavior:blackboard with graphAssetPath to see the exact names." }
                };
            }

            var declaredType = BehaviorReflectionHelper.GetMemberOrNull(target, "Type") as Type;
            if (declaredType == null)
                return BehaviorReflectionHelper.ApiMismatch("VariableModel.Type was not readable");

            if (!BehaviorReflectionHelper.TryConvertValue(value, declaredType, out var converted, out var convertError))
            {
                return new
                {
                    error = $"Cannot set '{variableName}' ({declaredType.Name}): {convertError}",
                    variable = variableName,
                    expectedType = declaredType.FullName
                };
            }

            var blackboardObject = blackboard as UnityEngine.Object;

            WorkflowManager.SnapshotObject(authoring);
            if (blackboardObject != null)
                Undo.RegisterCompleteObjectUndo(blackboardObject, $"Set Behavior Variable {variableName}");
            Undo.RegisterCompleteObjectUndo(authoring, $"Set Behavior Variable {variableName}");

            if (!BehaviorReflectionHelper.TrySetMember(target, converted, out var setError, "ObjectValue"))
                return BehaviorReflectionHelper.ApiMismatch(setError);

            // Mirrors the order of BehaviorAuthoringGraph.RebuildGraphAndBlackboardRuntimeData():
            // mark the blackboard dirty and rebake it first, then rebake and save the graph, so the runtime sub-assets stay in sync with it.
            // Each result is checked: the rebake is what makes the new value visible to agents, and unlike
            // behavior:create_graph (which verifies by reloading the runtime graph) this used to report success either way.
            var rebuildFailures = new List<string>();
            void Rebake(object target, string method, object[] args)
            {
                if (!BehaviorReflectionHelper.TryInvoke(target, method, args, out _, out var invokeError))
                    rebuildFailures.Add($"{method} ({invokeError})");
            }
            Rebake(blackboard, "SetAssetDirty", null);
            Rebake(blackboard, "BuildRuntimeBlackboard", null);
            Rebake(authoring, "SetAssetDirty", new object[] { true });
            Rebake(authoring, "BuildRuntimeGraph", new object[] { true });
            Rebake(authoring, "SaveAsset", null);

            if (blackboardObject != null) EditorUtility.SetDirty(blackboardObject);
            EditorUtility.SetDirty(authoring);
            AssetDatabase.SaveAssets();

            return new
            {
                success = true,
                target = "asset",
                graphAssetPath,
                graphName = authoring.name,
                variable = variableName,
                type = declaredType.Name,
                value = RenderPipelineSkillsCommon.ToSerializableValue(converted),
                note = "Written as the graph asset default. Existing agents keep their own overrides.",
                warning = rebuildFailures.Count > 0
                    ? $"The graph asset value was written, but rebaking the runtime blackboard failed: {string.Join(", ", rebuildFailures)}. " +
                      "Open the graph once in the Behavior editor window before relying on agents seeing the new value."
                    : null
            };
        }

        /// <summary>Locates the GameObject and requires that it has a BehaviorGraphAgent attached.</summary>
        private static (Component agent, object error) FindAgentOrError(string name, int instanceId, string path, string entityId)
        {
            var agentType = BehaviorReflectionHelper.AgentType;
            if (agentType == null)
                return (null, BehaviorReflectionHelper.ApiMismatch("type Unity.Behavior.BehaviorGraphAgent was not found"));

            var (go, findError) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findError != null) return (null, findError);

            var agent = go.GetComponent(agentType);
            if (agent == null)
            {
                return (null, new
                {
                    error = $"GameObject '{go.name}' has no BehaviorGraphAgent component.",
                    suggestedFixes = new[] { "Add one with behavior:add_agent." }
                });
            }

            return (agent, null);
        }

        /// <summary>
        /// Resolves the caller-supplied authoring asset path to the baked runtime BehaviorGraph.
        /// Returns null on success, a structured error object on failure.
        /// </summary>
        private static object ResolveRuntimeGraph(string graphAssetPath, out UnityEngine.Object runtimeGraph)
        {
            runtimeGraph = null;

            if (Validate.SafePath(graphAssetPath, "graphAssetPath") is object pathError) return pathError;
            if (!BehaviorReflectionHelper.TryLoadAuthoringGraph(graphAssetPath, out _, out var loadError))
                return loadError;
            if (!BehaviorReflectionHelper.TryLoadRuntimeGraph(graphAssetPath, out runtimeGraph, out var runtimeError))
                return runtimeError;

            // BehaviorGraphAgent.Graph's setter iterates RootGraph.BlackboardGroupReferences,
            // and an uncompiled graph throws inside the package, so it's rejected up front. Note: RootGraph
            // being missing as a member itself indicates a layout change rather than an uncompiled graph;
            // that case is let through, so it surfaces as a set error instead.
            if (BehaviorReflectionHelper.TryGetMember(runtimeGraph, out var rootGraph, out _, "RootGraph") &&
                rootGraph == null)
            {
                runtimeGraph = null;
                return new
                {
                    error = $"The behavior graph at {graphAssetPath} has no compiled root graph.",
                    errorCode = "RUNTIME_GRAPH_MISSING",
                    suggestedFixes = new[]
                    {
                        "Open the graph once in the Behavior editor window so Unity compiles it.",
                        "Or reimport the asset with asset_import:reimport and retry."
                    }
                };
            }

            return null;
        }

        /// <summary>Writes an already-resolved runtime graph onto the agent. Returns null on success.</summary>
        private static object AssignResolvedGraph(Component agent, UnityEngine.Object runtimeGraph)
        {
            Undo.RegisterCompleteObjectUndo(agent, "Set Behavior Graph");

            if (!BehaviorReflectionHelper.TrySetMember(agent, runtimeGraph, out var setError, "Graph", "m_Graph"))
                return BehaviorReflectionHelper.ApiMismatch(setError);

            EditorUtility.SetDirty(agent);
            return null;
        }

        /// <summary>Describes an authoring NodeModel for graph-info output; falls back to null if a member is missing.</summary>
        private static object DescribeNodeModel(object node)
        {
            var position = BehaviorReflectionHelper.GetMemberOrNull(node, "Position");
            return new
            {
                id = BehaviorReflectionHelper.GetMemberOrNull(node, "ID")?.ToString(),
                type = node.GetType().Name,
                isRoot = BehaviorReflectionHelper.GetMemberOrNull(node, "IsRoot") as bool?,
                position = position is Vector2 vector ? new { x = vector.x, y = vector.y } : null
            };
        }
    }
}

// Producer:Betsy
