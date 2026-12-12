using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Shader Graph skill (<c>shadergraph</c>, v3.5.0): create (graph/subgraph),
    /// inspect (info/structure/assets/templates/supported_nodes/properties/keywords),
    /// blackboard (property &amp; keyword CRUD), node (add/remove/move/set_defaults/set_settings),
    /// edge (connect/disconnect), validate (compile check &amp; reimport), and target_settings.
    /// </summary>
    public static class ShaderGraphSkills
    {
        private static readonly string[] ValidActions =
        {
            "create", "inspect", "blackboard", "blackboard_remove", "node", "node_remove", "edge", "validate", "target_settings"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("shadergraph",
            "Create, inspect, and edit Shader Graph (.shadergraph) and Sub Graph (.shadersubgraph) assets via action (create, inspect, blackboard, blackboard_remove, node, node_remove, edge, validate, target_settings).",
            Category = SkillCategory.ShaderGraph,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Execute | SkillOperation.Analyze,
            Tags = new[] { "shadergraph", "subgraph", "shader", "node", "edge", "blackboard", "property", "keyword", "template" },
            Outputs = new[] { "path", "assetPath", "graph", "count", "assets", "templates", "nodes", "edges", "properties", "keywords", "node", "edge", "property", "keyword", "targets" },
            TracksWorkflow = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a Shader Graph asset from a package template (kind='graph', falls back to blank if package has no templates; check creationMode) or a blank Shader Sub Graph (kind='subgraph').",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.shadergraph" },
            Params = new[] { "savePath", "kind", "templateName", "templatePath", "outputType", "graphPath" },
            RequiredParams = new[] { "savePath" },
            RequiresInput = new[] { "savePath" },
            Outputs = new[] { "path" })]
        [SkillAction("inspect",
            "Read-only inspection of Shader Graph assets, templates, supported nodes, info summary, full topology structure (node/slot IDs), blackboard properties, or keywords (selected by mode).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "mode", "assetPath", "filter", "includeSubGraphs", "limit", "maxNodes", "maxEdges" },
            Outputs = new[] { "assetPath", "kind", "count", "assets", "templates", "nodes", "edges", "properties", "keywords", "nodeCount", "edgeCount", "propertyCount", "keywordCount" })]
        [SkillAction("blackboard",
            "Add, update, or list Shader Graph blackboard properties and keywords; use blackboard_remove for removal.",
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            RequiresPackages = new[] { "com.unity.shadergraph" },
            Params = new[] { "assetPath", "operation", "propertyType", "propertyName", "displayName", "referenceName", "newDisplayName", "newReferenceName", "value", "exposed", "hidden", "keywordType", "definition", "scope", "entries" },
            RequiredParams = new[] { "assetPath", "operation" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath" })]
        [SkillAction("blackboard_remove",
            "Remove a Shader Graph blackboard property or keyword (operation=remove_property or remove_keyword; NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            RequiresPackages = new[] { "com.unity.shadergraph" },
            Params = new[] { "assetPath", "operation", "propertyName", "displayName", "referenceName" },
            RequiredParams = new[] { "assetPath", "operation" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath" })]
        [SkillAction("node",
            "Edit Shader Graph nodes: operation = add, move, set_defaults, or set_settings; use node_remove for removal.",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            RequiresPackages = new[] { "com.unity.shadergraph" },
            Params = new[] { "assetPath", "operation", "nodeType", "nodeId", "x", "y", "slotId", "value", "settings" },
            RequiredParams = new[] { "assetPath", "operation" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "node" })]
        [SkillAction("node_remove",
            "Remove a Shader Graph node and its connected edges (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            RequiresPackages = new[] { "com.unity.shadergraph" },
            Params = new[] { "assetPath", "nodeId" },
            RequiredParams = new[] { "assetPath", "nodeId" },
            RequiresInput = new[] { "assetPath", "nodeId" },
            Outputs = new[] { "assetPath", "node" })]
        [SkillAction("edge",
            "Connect or disconnect an output slot to an input slot in a Shader Graph asset (operation = connect | disconnect).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.shadergraph" },
            Params = new[] { "assetPath", "operation", "fromNodeId", "fromSlotId", "toNodeId", "toSlotId" },
            RequiredParams = new[] { "assetPath", "operation", "fromNodeId", "toNodeId" },
            RequiresInput = new[] { "assetPath", "fromNodeId", "toNodeId" },
            Outputs = new[] { "assetPath", "edge" })]
        [SkillAction("validate",
            "Validate a Shader Graph asset (reads graph structure and checks compiled shader errors); pass reimport=true to force AssetDatabase reimport and refresh first.",
            Operation = SkillOperation.Analyze | SkillOperation.Execute, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "assetPath", "reimport" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "reimported" })]
        [SkillAction("target_settings",
            "Inspect active render pipeline target/subtarget settings (surfaceType, alphaClip, twoSided, renderFace, graphPrecision, graphPath) of a Shader Graph asset.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "targets" })]
        public static object ManageShaderGraph(
            [SkillParam("Action: create, inspect, blackboard, blackboard_remove, node, node_remove, edge, validate, or target_settings.")]
            string action,
            [SkillParam("Project path to a .shadergraph or .shadersubgraph asset.")]
            string assetPath = null,
            [SkillParam("Destination asset path under Assets/ for create.")]
            string savePath = null,
            [SkillParam("Asset kind for create: 'graph' (default) or 'subgraph'.")]
            string kind = "graph",
            [SkillParam("Template name for create (kind='graph', default 'Unlit Simple').")]
            string templateName = "Unlit Simple",
            [SkillParam("Explicit package template path for create (kind='graph').")]
            string templatePath = null,
            [SkillParam("Output slot type for create (kind='subgraph', default 'Vector4').")]
            string outputType = "Vector4",
            [SkillParam("Shader menu path for create (kind='subgraph', default 'Sub Graphs').")]
            string graphPath = "Sub Graphs",
            [SkillParam("Inspection mode for action='inspect': info, structure, assets, templates, supported_nodes, properties, or keywords.")]
            string mode = null,
            [SkillParam("Sub-operation for blackboard (add/update/list property or keyword), blackboard_remove (remove_property|remove_keyword), node (add|move|set_defaults|set_settings), or edge (connect|disconnect).")]
            string operation = null,
            [SkillParam("Substring filter for inspect (mode='assets' or mode='templates').")]
            string filter = null,
            [SkillParam("Include .shadersubgraph entries in inspect (default true for assets, false for templates).")]
            bool? includeSubGraphs = null,
            [SkillParam("Max assets returned in inspect mode='assets' (default 100).")]
            int limit = 100,
            [SkillParam("Max nodes returned in inspect mode='structure' (default 200).")]
            int maxNodes = 200,
            [SkillParam("Max edges returned in inspect mode='structure' (default 200).")]
            int maxEdges = 200,
            // Node params
            [SkillParam("Supported Shader Graph node type name (e.g. Vector1Node, AddNode, PropertyNode) for node operation='add'.")]
            string nodeType = null,
            [SkillParam("Node GUID from inspect (mode='structure') for node operations.")]
            string nodeId = null,
            [SkillParam("Node X position on the graph canvas (node add/move).")]
            float x = 0f,
            [SkillParam("Node Y position on the graph canvas (node add/move).")]
            float y = 0f,
            [SkillParam("Target input slot ID for node operation='set_defaults'.")]
            int slotId = 0,
            [SkillParam("Whitelisted node settings object/JSON for node add or set_settings.")]
            object settings = null,
            // Edge params
            [SkillParam("Source output node GUID for edge connect/disconnect.")]
            string fromNodeId = null,
            [SkillParam("Source output slot ID for edge connect/disconnect.")]
            int fromSlotId = 0,
            [SkillParam("Target input node GUID for edge connect/disconnect.")]
            string toNodeId = null,
            [SkillParam("Target input slot ID for edge connect/disconnect.")]
            int toSlotId = 0,
            // Blackboard property & keyword params
            [SkillParam("Blackboard property type (float, vector1, vector2, vector3, vector4, color, boolean, texture2d).")]
            string propertyType = null,
            [SkillParam("Existing blackboard property display name for update_property/remove_property.")]
            string propertyName = null,
            [SkillParam("Display name for blackboard property or keyword.")]
            string displayName = null,
            [SkillParam("HLSL reference name (e.g. '_Strength') for blackboard property or keyword.")]
            string referenceName = null,
            [SkillParam("New display name for update_property/update_keyword.")]
            string newDisplayName = null,
            [SkillParam("New HLSL reference name for update_property/update_keyword.")]
            string newReferenceName = null,
            [SkillParam("Value for node set_defaults, blackboard add/update property, or keyword default integer value.")]
            object value = null,
            [SkillParam("Whether blackboard property is exposed in the material inspector (default true on add_property).")]
            bool? exposed = null,
            [SkillParam("Whether blackboard property is hidden (default false on add_property).")]
            bool? hidden = null,
            [SkillParam("Keyword type for add_keyword: 'Boolean' (default) or 'Enum'.")]
            string keywordType = "Boolean",
            [SkillParam("Keyword definition: ShaderFeature (default), MultiCompile, Predefined, DynamicBranch.")]
            string definition = null,
            [SkillParam("Keyword scope: Local (default) or Global.")]
            string scope = null,
            [SkillParam("Comma-separated enum keyword entries for Enum keywords.")]
            string entries = null,
            // Validate params
            [SkillParam("Force AssetDatabase.ImportAsset(ForceUpdate) + Refresh on action='validate' (default false).")]
            bool reimport = false)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return CreateAsset(savePath, kind, templateName, templatePath, outputType, graphPath);
                case "inspect":
                    return InspectGraph(mode, assetPath, filter, includeSubGraphs, limit, maxNodes, maxEdges);
                case "blackboard":
                    if (string.Equals(operation?.Trim(), "remove_property", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(operation?.Trim(), "remove_keyword", StringComparison.OrdinalIgnoreCase))
                        return DeleteActionRequired("blackboard_remove");
                    return ManageBlackboard(assetPath, operation, propertyType, propertyName, displayName, referenceName,
                        newDisplayName, newReferenceName, value, exposed, hidden, keywordType, definition, scope, entries);
                case "blackboard_remove":
                    if (!string.Equals(operation?.Trim(), "remove_property", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(operation?.Trim(), "remove_keyword", StringComparison.OrdinalIgnoreCase))
                        return SkillParamUtil.InvalidValueError(operation, "operation", new[] { "remove_property", "remove_keyword" });
                    return ManageBlackboard(assetPath, operation, propertyType, propertyName, displayName, referenceName,
                        newDisplayName, newReferenceName, value, exposed, hidden, keywordType, definition, scope, entries);
                case "node":
                    if (string.Equals(operation?.Trim(), "remove", StringComparison.OrdinalIgnoreCase))
                        return DeleteActionRequired("node_remove");
                    return ManageNode(assetPath, operation, nodeType, nodeId, x, y, slotId, value, settings);
                case "node_remove":
                    return ManageNode(assetPath, "remove", nodeType, nodeId, x, y, slotId, value, settings);
                case "edge":
                    return ManageEdge(assetPath, operation, fromNodeId, fromSlotId, toNodeId, toSlotId);
                case "validate":
                    return ValidateAndReimport(assetPath, reimport);
                case "target_settings":
                    return GetTargetSettings(assetPath);
                default:
                    return new
                    {
                        error = $"Unknown shadergraph action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
        }

        private static object DeleteActionRequired(string action) => JObject.Parse(SkillErrorResponse.Build(
            SkillErrorCode.SemanticInvalid, $"Use shadergraph action '{action}' for removal.", skill: "shadergraph",
            suggestedFixes: new[]
            {
                new SuggestedFix { action = "retry", skill = "shadergraph", args = new { action }, reason = "Removal requires the delete action's permission gate." }
            }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));

        #endregion

        #region Action: create

        private static object CreateAsset(string savePath, string kind, string templateName, string templatePath, string outputType, string graphPath)
        {
            var normalizedKind = string.IsNullOrWhiteSpace(kind) ? "graph" : kind.Trim().ToLowerInvariant();
            if (normalizedKind == "subgraph")
                return CreateSubGraph(savePath, outputType, graphPath);
            if (normalizedKind == "graph")
                return CreateGraph(savePath, templateName, templatePath);

            return SkillParamUtil.InvalidValueError(kind, "kind", new[] { "graph", "subgraph" });
        }

        private static object CreateGraph(string savePath, string templateName, string templatePath)
        {
            if (!ShaderGraphReflectionHelper.HasPackageFolder)
                return ShaderGraphReflectionHelper.NoShaderGraph();
            if (Validate.Required(savePath, "savePath") is object err) return err;

            var fileName = Path.GetFileNameWithoutExtension(savePath);
            var resolvedPath = RenderPipelineSkillsCommon.ResolveAssetSavePath(savePath, string.IsNullOrWhiteSpace(fileName) ? "New Shader Graph" : fileName, ".shadergraph");
            if (Validate.SafePath(resolvedPath, "savePath") is object pathErr) return pathErr;
            if (File.Exists(resolvedPath))
                return new { error = $"Asset already exists: {resolvedPath}" };

            var useBlankGraphFallback = false;
            string resolvedTemplatePath = null;
            string warning = null;

            if (!string.IsNullOrWhiteSpace(templatePath))
            {
                resolvedTemplatePath = ShaderGraphReflectionHelper.ResolveTemplatePath(templatePath, false, out var directTemplateError);
                if (!string.IsNullOrWhiteSpace(directTemplateError))
                    return new { error = directTemplateError };
                useBlankGraphFallback = string.Equals(resolvedTemplatePath, "builtin:blank", StringComparison.OrdinalIgnoreCase);
            }
            else if (ShaderGraphReflectionHelper.HasTemplateDirectory)
            {
                resolvedTemplatePath = ShaderGraphReflectionHelper.ResolveTemplatePath(templateName, false, out var namedTemplateError);
                if (!string.IsNullOrWhiteSpace(namedTemplateError))
                    return new { error = namedTemplateError };
                useBlankGraphFallback = string.Equals(resolvedTemplatePath, "builtin:blank", StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                useBlankGraphFallback = true;
                resolvedTemplatePath = "builtin:blank";
                if (!string.IsNullOrWhiteSpace(templateName) &&
                    !string.Equals(templateName, "Blank Shader Graph", StringComparison.OrdinalIgnoreCase))
                {
                    warning = $"Installed Shader Graph package does not expose GraphTemplates. Created a blank graph instead of '{templateName}'.";
                }
            }

            RenderPipelineSkillsCommon.EnsureAssetFolderExists(resolvedPath);
            if (useBlankGraphFallback)
            {
                if (!ShaderGraphReflectionHelper.TryCreateBlankGraph(resolvedPath, "Shader Graphs", out var createError))
                    return new { error = createError };
            }
            else
            {
                if (!ShaderGraphReflectionHelper.TryCopyTemplate(resolvedTemplatePath, resolvedPath, out var copyError))
                    return new { error = copyError };
            }

            var asset = AssetDatabase.LoadMainAssetAtPath(resolvedPath);
            if (asset != null)
                WorkflowManager.SnapshotCreatedAsset(asset);

            if (!ShaderGraphReflectionHelper.TryReadGraphDocument(resolvedPath, out var document, out var readError))
                return new { success = true, path = resolvedPath, templatePath = resolvedTemplatePath, creationMode = useBlankGraphFallback ? "BlankFallback" : "TemplateCopy", warning = warning ?? readError };

            return new
            {
                success = true,
                path = resolvedPath,
                templatePath = resolvedTemplatePath,
                creationMode = useBlankGraphFallback ? "BlankFallback" : "TemplateCopy",
                warning,
                graph = ShaderGraphReflectionHelper.DescribeGraphInfo(document)
            };
        }

        private static object CreateSubGraph(string savePath, string outputType, string graphPath)
        {
            if (!ShaderGraphReflectionHelper.IsShaderGraphInstalled)
                return ShaderGraphReflectionHelper.NoShaderGraph();
            if (Validate.Required(savePath, "savePath") is object err) return err;

            var fileName = Path.GetFileNameWithoutExtension(savePath);
            var resolvedPath = RenderPipelineSkillsCommon.ResolveAssetSavePath(savePath, string.IsNullOrWhiteSpace(fileName) ? "New Shader Sub Graph" : fileName, ".shadersubgraph");
            if (Validate.SafePath(resolvedPath, "savePath") is object pathErr) return pathErr;
            if (File.Exists(resolvedPath))
                return new { error = $"Asset already exists: {resolvedPath}" };

            RenderPipelineSkillsCommon.EnsureAssetFolderExists(resolvedPath);
            if (!ShaderGraphReflectionHelper.TryCreateBlankSubGraph(resolvedPath, outputType ?? "Vector4", graphPath ?? "Sub Graphs", out var createError))
                return new { error = createError };

            var asset = AssetDatabase.LoadMainAssetAtPath(resolvedPath);
            if (asset != null)
                WorkflowManager.SnapshotCreatedAsset(asset);

            if (!ShaderGraphReflectionHelper.TryReadGraphDocument(resolvedPath, out var document, out var readError))
                return new { success = true, path = resolvedPath, warning = readError };

            return new
            {
                success = true,
                path = resolvedPath,
                graph = ShaderGraphReflectionHelper.DescribeGraphInfo(document)
            };
        }

        #endregion

        #region Action: inspect

        private static object InspectGraph(string mode, string assetPath, string filter, bool? includeSubGraphs, int limit, int maxNodes, int maxEdges)
        {
            var effectiveMode = string.IsNullOrWhiteSpace(mode)
                ? (!string.IsNullOrWhiteSpace(assetPath) ? "info" : "assets")
                : mode.Trim().ToLowerInvariant();

            switch (effectiveMode)
            {
                case "assets":
                {
                    bool includeSub = includeSubGraphs ?? true;
                    var searchFilter = string.IsNullOrWhiteSpace(filter) ? string.Empty : filter;
                    var assets = AssetDatabase.FindAssets(searchFilter, new[] { "Assets" })
                        .Select(AssetDatabase.GUIDToAssetPath)
                        .Where(p =>
                            !string.IsNullOrEmpty(p) &&
                            (p.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                             (includeSub && p.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase))))
                        .Where(p => string.IsNullOrWhiteSpace(filter) || p.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                        .Take(Math.Max(1, limit))
                        .Select(p => new
                        {
                            path = p,
                            name = Path.GetFileNameWithoutExtension(p),
                            kind = p.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase) ? "SubGraph" : "Graph"
                        })
                        .ToArray();

                    return new { success = true, count = assets.Length, assets };
                }

                case "templates":
                {
                    if (!ShaderGraphReflectionHelper.HasPackageFolder)
                        return ShaderGraphReflectionHelper.NoShaderGraph();

                    var templates = ShaderGraphReflectionHelper.GetTemplateDescriptors(includeSubGraphs ?? false)
                        .Select(JObject.FromObject)
                        .Where(item =>
                            string.IsNullOrWhiteSpace(filter) ||
                            item["name"]?.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                            item["group"]?.ToString().IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        .ToArray();

                    return new { success = true, count = templates.Length, templates };
                }

                case "supported_nodes":
                {
                    if (!ShaderGraphReflectionHelper.IsShaderGraphInstalled)
                        return ShaderGraphReflectionHelper.NoShaderGraph();

                    var nodes = ShaderGraphReflectionHelper.GetSupportedNodes();
                    return new { success = true, count = nodes.Length, nodes };
                }

                case "info":
                {
                    if (Validate.Required(assetPath, "assetPath") is object err) return err;
                    if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
                    if (!ShaderGraphReflectionHelper.TryReadGraphDocument(assetPath, out var document, out var error))
                        return new { error };
                    return ShaderGraphReflectionHelper.DescribeGraphInfo(document);
                }

                case "structure":
                {
                    if (Validate.Required(assetPath, "assetPath") is object err) return err;
                    if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
                    if (!ShaderGraphReflectionHelper.TryReadGraphDocumentAndLoadGraphData(assetPath, out var document, out var graph, out var error))
                        return new { error };
                    return graph != null
                        ? ShaderGraphReflectionHelper.DescribeGraphStructure(document, graph, maxNodes, maxEdges)
                        : ShaderGraphReflectionHelper.DescribeGraphStructure(document, maxNodes, maxEdges);
                }

                case "properties":
                {
                    if (Validate.Required(assetPath, "assetPath") is object err) return err;
                    if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
                    if (!ShaderGraphReflectionHelper.TryReadGraphDocument(assetPath, out var document, out var error))
                        return new { error };
                    var properties = ShaderGraphReflectionHelper.GetProperties(document);
                    return new { success = true, assetPath, count = properties.Length, properties };
                }

                case "keywords":
                {
                    if (Validate.Required(assetPath, "assetPath") is object err) return err;
                    if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
                    if (!ShaderGraphReflectionHelper.TryReadGraphDocument(assetPath, out var document, out var error))
                        return new { error };
                    var keywords = ShaderGraphReflectionHelper.GetKeywords(document);
                    return new { success = true, assetPath, count = keywords.Length, keywords };
                }

                default:
                    return SkillParamUtil.InvalidValueError(mode, "mode",
                        new[] { "info", "structure", "assets", "templates", "supported_nodes", "properties", "keywords" });
            }
        }

        #endregion

        #region Action: blackboard, node, edge

        private static object ManageBlackboard(
            string assetPath, string operation,
            string propertyType, string propertyName, string displayName, string referenceName,
            string newDisplayName, string newReferenceName, object value, bool? exposed, bool? hidden,
            string keywordType, string definition, string scope, string entries)
        {
            if (Validate.Required(assetPath, "assetPath") is object assetErr) return assetErr;
            if (Validate.Required(operation, "operation") is object opErr) return opErr;
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;

            switch (operation.Trim().ToLowerInvariant())
            {
                case "list_properties":
                    return InspectGraph("properties", assetPath, null, null, 100, 200, 200);
                case "list_keywords":
                    return InspectGraph("keywords", assetPath, null, null, 100, 200, 200);

                case "add_property":
                {
                    if (Validate.Required(propertyType, "propertyType") is object typeErr) return typeErr;
                    if (Validate.Required(displayName, "displayName") is object nameErr) return nameErr;
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryAddProperty(assetPath, propertyType, displayName, referenceName, value, exposed ?? true, hidden ?? false, out var propertyInfo, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, property = propertyInfo };
                }

                case "update_property":
                {
                    var effectivePropName = propertyName ?? displayName;
                    if (string.IsNullOrWhiteSpace(effectivePropName) && string.IsNullOrWhiteSpace(referenceName))
                        return new { error = "propertyName or referenceName is required" };
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryUpdateProperty(assetPath, effectivePropName, referenceName, newDisplayName, newReferenceName, value, exposed, hidden, out var propertyInfo, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, property = propertyInfo };
                }

                case "remove_property":
                {
                    var effectivePropName = propertyName ?? displayName;
                    if (string.IsNullOrWhiteSpace(effectivePropName) && string.IsNullOrWhiteSpace(referenceName))
                        return new { error = "propertyName or referenceName is required" };
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryRemoveProperty(assetPath, effectivePropName, referenceName, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, propertyName = effectivePropName, referenceName };
                }

                case "add_keyword":
                {
                    if (!TryParseOptionalInt(value, out var intVal, out var intErr)) return intErr;
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryAddKeyword(assetPath, keywordType ?? "Boolean", displayName, referenceName, definition ?? "ShaderFeature", scope ?? "Local", entries, intVal ?? 0, out var keywordInfo, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, keyword = keywordInfo };
                }

                case "update_keyword":
                {
                    if (string.IsNullOrWhiteSpace(displayName) && string.IsNullOrWhiteSpace(referenceName))
                        return new { error = "displayName or referenceName is required" };
                    if (!TryParseOptionalInt(value, out var intVal, out var intErr)) return intErr;
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryUpdateKeyword(assetPath, displayName, referenceName, newDisplayName, newReferenceName, definition, scope, entries, intVal, out var keywordInfo, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, keyword = keywordInfo };
                }

                case "remove_keyword":
                {
                    if (string.IsNullOrWhiteSpace(displayName) && string.IsNullOrWhiteSpace(referenceName))
                        return new { error = "displayName or referenceName is required" };
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryRemoveKeyword(assetPath, displayName, referenceName, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, displayName, referenceName };
                }

                default:
                    return SkillParamUtil.InvalidValueError(operation, "operation",
                        new[] { "add_property", "update_property", "remove_property", "list_properties", "add_keyword", "update_keyword", "remove_keyword", "list_keywords" });
            }
        }

        private static object ManageNode(string assetPath, string operation, string nodeType, string nodeId, float x, float y, int slotId, object value, object settings)
        {
            if (Validate.Required(assetPath, "assetPath") is object assetErr) return assetErr;
            if (Validate.Required(operation, "operation") is object opErr) return opErr;
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;

            switch (operation.Trim().ToLowerInvariant())
            {
                case "add":
                {
                    if (Validate.Required(nodeType, "nodeType") is object typeErr) return typeErr;
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryAddNode(assetPath, nodeType, x, y, settings, out var nodeInfo, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, node = nodeInfo };
                }

                case "remove":
                {
                    if (Validate.Required(nodeId, "nodeId") is object nodeErr) return nodeErr;
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryRemoveNode(assetPath, nodeId, out var removedInfo, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, node = removedInfo };
                }

                case "move":
                {
                    if (Validate.Required(nodeId, "nodeId") is object nodeErr) return nodeErr;
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TryMoveNode(assetPath, nodeId, x, y, out var nodeInfo, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, node = nodeInfo };
                }

                case "set_defaults":
                {
                    if (Validate.Required(nodeId, "nodeId") is object nodeErr) return nodeErr;
                    if (value == null) return new { error = "value is required for node operation='set_defaults'", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "value" };
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TrySetNodeDefaults(assetPath, nodeId, slotId, value, out var nodeInfo, out var error))
                        return SetNodeDefaultsError(error);
                    return new { success = true, assetPath, node = nodeInfo };
                }

                case "set_settings":
                {
                    if (Validate.Required(nodeId, "nodeId") is object nodeErr) return nodeErr;
                    if (settings == null) return new { error = "settings is required for node operation='set_settings'", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "settings" };
                    SnapshotGraphAsset(assetPath);
                    if (!ShaderGraphReflectionHelper.TrySetNodeSettings(assetPath, nodeId, settings, out var nodeInfo, out var error))
                        return GraphError(error);
                    return new { success = true, assetPath, node = nodeInfo };
                }

                default:
                    return SkillParamUtil.InvalidValueError(operation, "operation",
                        new[] { "add", "remove", "move", "set_defaults", "set_settings" });
            }
        }

        private static object ManageEdge(string assetPath, string operation, string fromNodeId, int fromSlotId, string toNodeId, int toSlotId)
        {
            if (Validate.Required(assetPath, "assetPath") is object assetErr) return assetErr;
            if (Validate.Required(operation, "operation") is object opErr) return opErr;
            if (Validate.Required(fromNodeId, "fromNodeId") is object fromErr) return fromErr;
            if (Validate.Required(toNodeId, "toNodeId") is object toErr) return toErr;
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;

            var op = operation.Trim().ToLowerInvariant();
            if (op == "connect")
            {
                SnapshotGraphAsset(assetPath);
                if (!ShaderGraphReflectionHelper.TryConnectNodes(assetPath, fromNodeId, fromSlotId, toNodeId, toSlotId, out var edgeInfo, out var error))
                    return GraphError(error);
                return new { success = true, assetPath, edge = edgeInfo };
            }
            if (op == "disconnect")
            {
                SnapshotGraphAsset(assetPath);
                if (!ShaderGraphReflectionHelper.TryDisconnectNodes(assetPath, fromNodeId, fromSlotId, toNodeId, toSlotId, out var edgeInfo, out var error))
                    return GraphError(error);
                return new { success = true, assetPath, edge = edgeInfo };
            }

            return SkillParamUtil.InvalidValueError(operation, "operation", new[] { "connect", "disconnect" });
        }

        #endregion

        #region Action: validate & target_settings

        private static object ValidateAndReimport(string assetPath, bool reimport)
        {
            if (Validate.Required(assetPath, "assetPath") is object err) return err;
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
            if (!File.Exists(Path.GetFullPath(assetPath)))
                return new { error = $"Asset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            if (reimport)
            {
                SnapshotGraphAsset(assetPath);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.Refresh();
            }

            if (!ShaderGraphReflectionHelper.TryReadGraphDocument(assetPath, out var document, out var readError))
                return new { success = false, assetPath, reimported = reimport, valid = false, error = readError };

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            int messageCount = shader != null ? ShaderUtil.GetShaderMessageCount(shader) : 0;

            return new
            {
                success = true,
                assetPath,
                reimported = reimport,
                valid = messageCount == 0,
                hasErrors = messageCount > 0,
                messageCount,
                graph = ShaderGraphReflectionHelper.DescribeGraphInfo(document)
            };
        }

        private static object GetTargetSettings(string assetPath)
        {
            if (Validate.Required(assetPath, "assetPath") is object err) return err;
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;

            if (!ShaderGraphReflectionHelper.TryReadGraphDocument(assetPath, out var document, out var readError))
                return new { error = readError };

            var targets = new List<object>();
            var activeTargetsToken = document.Root["m_ActiveTargets"] as JArray;
            if (activeTargetsToken != null)
            {
                foreach (var entry in activeTargetsToken)
                {
                    var id = entry?["m_Id"]?.ToString();
                    if (string.IsNullOrEmpty(id) || !document.ObjectsById.TryGetValue(id, out var targetObj))
                        continue;

                    string subTargetType = null;
                    var subId = targetObj["m_ActiveSubTarget"]?["m_Id"]?.ToString();
                    if (!string.IsNullOrEmpty(subId) && document.ObjectsById.TryGetValue(subId, out var subObj))
                        subTargetType = ShortType(subObj["m_Type"]?.ToString());

                    targets.Add(new
                    {
                        id,
                        targetType = ShortType(targetObj["m_Type"]?.ToString()),
                        subTargetType,
                        surfaceType = targetObj["m_SurfaceType"]?.ToObject<int?>(),
                        alphaMode = targetObj["m_AlphaMode"]?.ToObject<int?>(),
                        renderFace = targetObj["m_RenderFace"]?.ToObject<int?>(),
                        alphaClip = targetObj["m_AlphaClip"]?.ToObject<bool?>(),
                        twoSided = targetObj["m_TwoSided"]?.ToObject<bool?>(),
                        castShadows = targetObj["m_CastShadows"]?.ToObject<bool?>(),
                        zWriteControl = targetObj["m_ZWriteControl"]?.ToObject<int?>(),
                        zTestMode = targetObj["m_ZTestMode"]?.ToObject<int?>()
                    });
                }
            }

            return new
            {
                success = true,
                assetPath,
                graphPath = document.Root["m_Path"]?.ToString(),
                precision = document.Root["m_GraphPrecision"]?.ToObject<int?>(),
                previewMode = document.Root["m_PreviewMode"]?.ToObject<int?>(),
                targetCount = targets.Count,
                targets
            };
        }

        #endregion

        #region Helpers

        private static string ShortType(string fullType)
        {
            if (string.IsNullOrWhiteSpace(fullType)) return null;
            var dot = fullType.LastIndexOf('.');
            return dot >= 0 && dot + 1 < fullType.Length ? fullType.Substring(dot + 1) : fullType;
        }

        private static bool TryParseOptionalInt(object raw, out int? result, out object error)
        {
            result = null;
            error = null;
            if (raw == null) return true;
            try
            {
                if (raw is JToken token)
                {
                    if (token.Type == JTokenType.Null) return true;
                    result = token.ToObject<int>();
                    return true;
                }
                result = Convert.ToInt32(raw, CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception ex)
            {
                error = new { error = $"Invalid integer value: {ex.Message}", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "value" };
                return false;
            }
        }

        private static void SnapshotGraphAsset(string assetPath)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (asset != null)
                WorkflowManager.SnapshotObject(asset);
        }

        private static object GraphError(string error) => new
        {
            error,
            relatedSkills = new[] { "shadergraph" },
            suggestedFixes = new[]
            {
                new
                {
                    action = "find_target",
                    skill = "shadergraph",
                    args = new { action = "inspect", mode = "structure" },
                    reason = "List the graph's actual nodes, slots, edges, properties, and keywords, then retry with an id/name from that structure."
                }
            }
        };

        private static object SetNodeDefaultsError(string error)
        {
            if (!string.IsNullOrEmpty(error) && error.IndexOf("cast is not valid", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return new
                {
                    error = "The 'value' shape does not match this slot's default value type. A Vector1 (float) slot needs a bare number, e.g. 3.14. A Vector2/Vector3/Vector4/Color slot needs an object with matching component keys (x/y/z/w or r/g/b/a), a JSON array, or a comma-separated string. A boolean slot needs true/false.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "value",
                    relatedSkills = new[] { "shadergraph" },
                    suggestedFixes = new[]
                    {
                        new
                        {
                            action = "fix_param",
                            skill = "shadergraph",
                            args = new { action = "inspect", mode = "structure" },
                            reason = "Inspect the target slot's concreteValueType/slot kind, then retry with a value shaped for that type."
                        }
                    }
                };
            }

            return GraphError(error);
        }

        #endregion
    }
}

// Producer:Betsy
