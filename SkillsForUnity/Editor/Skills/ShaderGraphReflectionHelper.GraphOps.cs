using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using PkgInfo = UnityEditor.PackageManager.PackageInfo;

namespace UnitySkills
{
    internal static partial class ShaderGraphReflectionHelper
    {
        private static bool TryReadAssetText(string assetPath, out string text, out string error)
        {
            text = null;
            error = null;

            try
            {
                var fullPath = Path.GetFullPath(assetPath);
                if (!File.Exists(fullPath))
                {
                    error = $"Shader Graph asset not found: {assetPath}";
                    return false;
                }

                text = File.ReadAllText(fullPath, Encoding.UTF8);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool TryReadGraphDocumentAndLoadGraphData(string assetPath, out ShaderGraphDocument document, out object graph, out string error)
        {
            document = null;
            graph = null;

            if (!TryReadAssetText(assetPath, out var text, out error))
                return false;

            if (!TryReadGraphDocument(assetPath, text, out document, out error))
                return false;

            TryLoadGraphData(assetPath, text, out graph, out _);
            return true;
        }

        public static bool TryReadGraphDocument(string assetPath, out ShaderGraphDocument document, out string error)
        {
            if (!TryReadAssetText(assetPath, out var text, out error))
            {
                document = null;
                return false;
            }

            return TryReadGraphDocument(assetPath, text, out document, out error);
        }

        public static bool TryReadGraphDocument(string assetPath, string text, out ShaderGraphDocument document, out string error)
        {
            document = null;
            error = null;

            try
            {
                var objects = ParseMultiJson(text);
                if (objects.Count == 0)
                {
                    error = $"No JSON objects found in Shader Graph asset: {assetPath}";
                    return false;
                }

                document = new ShaderGraphDocument
                {
                    AssetPath = assetPath,
                    Root = objects[0]
                };

                foreach (var obj in objects)
                {
                    document.OrderedObjects.Add(obj);
                    var objectId = obj["m_ObjectId"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(objectId))
                        document.ObjectsById[objectId] = obj;
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static object DescribeGraphInfo(ShaderGraphDocument document)
        {
            var propertyIds = ExtractReferenceIds(document.Root["m_Properties"]);
            var keywordIds = ExtractReferenceIds(document.Root["m_Keywords"]);
            var nodeIds = ExtractReferenceIds(document.Root["m_Nodes"]);
            var edgeCount = document.Root["m_Edges"]?.Values<JToken>().Count() ?? 0;
            var targetIds = ExtractReferenceIds(document.Root["m_ActiveTargets"]);

            var targetTypes = targetIds
                .Select(id => document.ObjectsById.TryGetValue(id, out var target) ? ShortTypeName(target["m_Type"]?.ToString()) : null)
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var nodeTypeCounts = nodeIds
                .Select(id => document.ObjectsById.TryGetValue(id, out var node) ? ShortTypeName(node["m_Type"]?.ToString()) : null)
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .GroupBy(type => type, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count())
                .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    type = group.Key,
                    count = group.Count()
                })
                .ToArray();

            return new
            {
                success = true,
                assetPath = document.AssetPath,
                kind = document.AssetPath.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase) ? "SubGraph" : "Graph",
                graphType = ShortTypeName(document.Root["m_Type"]?.ToString()),
                graphPath = document.Root["m_Path"]?.ToString(),
                precision = document.Root["m_GraphPrecision"]?.ToObject<int?>(),
                previewMode = document.Root["m_PreviewMode"]?.ToObject<int?>(),
                propertyCount = propertyIds.Count,
                keywordCount = keywordIds.Count,
                nodeCount = nodeIds.Count,
                edgeCount,
                targetTypes,
                nodeTypeCounts
            };
        }

        public static object DescribeGraphStructure(ShaderGraphDocument document, int maxNodes, int maxEdges)
        {
            var nodes = ExtractReferenceIds(document.Root["m_Nodes"])
                .Select(id => document.ObjectsById.TryGetValue(id, out var node) ? DescribeNode(node) : null)
                .Where(node => node != null)
                .Take(Math.Max(1, maxNodes))
                .ToArray();

            var edges = (document.Root["m_Edges"] as JArray ?? new JArray())
                .Select(edge => DescribeEdge(document, edge as JObject))
                .Where(edge => edge != null)
                .Take(Math.Max(1, maxEdges))
                .ToArray();

            return new
            {
                success = true,
                assetPath = document.AssetPath,
                nodes,
                edges,
                properties = GetProperties(document),
                keywords = GetKeywords(document)
            };
        }

        public static object DescribeGraphStructure(ShaderGraphDocument document, object graph, int maxNodes, int maxEdges)
        {
            if (graph == null)
                return DescribeGraphStructure(document, maxNodes, maxEdges);

            var nodes = GetGraphNodes(graph)
                .Select(node => DescribeRuntimeNode(graph, node))
                .Where(node => node != null)
                .Take(Math.Max(1, maxNodes))
                .ToArray();

            var edges = GetGraphEdges(graph)
                .Select(DescribeRuntimeEdge)
                .Where(edge => edge != null)
                .Take(Math.Max(1, maxEdges))
                .ToArray();

            return new
            {
                success = true,
                assetPath = document.AssetPath,
                nodes,
                edges,
                properties = GetProperties(document),
                keywords = GetKeywords(document)
            };
        }

        public static object[] GetProperties(ShaderGraphDocument document)
        {
            return ExtractReferenceIds(document.Root["m_Properties"])
                .Select(id => document.ObjectsById.TryGetValue(id, out var property) ? DescribeProperty(property) : null)
                .Where(property => property != null)
                .ToArray();
        }

        public static object[] GetKeywords(ShaderGraphDocument document)
        {
            return ExtractReferenceIds(document.Root["m_Keywords"])
                .Select(id => document.ObjectsById.TryGetValue(id, out var keyword) ? DescribeKeyword(keyword) : null)
                .Where(keyword => keyword != null)
                .ToArray();
        }

        public static object FindProperty(ShaderGraphDocument document, string displayName, string referenceName)
        {
            return GetProperties(document)
                .Select(JObject.FromObject)
                .FirstOrDefault(item => MatchesNamedItem(item, displayName, referenceName));
        }

        public static object FindKeyword(ShaderGraphDocument document, string displayName, string referenceName)
        {
            return GetKeywords(document)
                .Select(JObject.FromObject)
                .FirstOrDefault(item => MatchesNamedItem(item, displayName, referenceName));
        }

        public static object[] GetSupportedNodes()
        {
            return ShaderGraphNodeRegistry.GetDescriptors()
                .Select(DescribeSupportedNode)
                .Where(item => item != null)
                .ToArray();
        }

        public static bool TryAddNode(
            string assetPath,
            string nodeType,
            float x,
            float y,
            object settings,
            out object nodeInfo,
            out string error)
        {
            nodeInfo = null;
            error = null;

            var descriptor = ShaderGraphNodeRegistry.Find(nodeType);
            if (descriptor == null)
            {
                error = $"Unsupported nodeType '{nodeType}'. Use shadergraph:inspect to inspect supported values.";
                return false;
            }

            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var runtimeType = FindTypeInAssemblies(descriptor.RuntimeTypeName);
            if (runtimeType == null)
            {
                error = $"Shader Graph node runtime type not found: {descriptor.RuntimeTypeName}";
                return false;
            }

            if (!ValidateNodeGraphScope(graph, descriptor, out error))
                return false;

            try
            {
                var node = Activator.CreateInstance(runtimeType, true);
                if (!TryApplyNodeSettings(graph, node, descriptor, settings, requireSettings: false, out error))
                    return false;

                SetNodePosition(node, x, y);
                InvokeMethod(graph, "AddNode", node);
                if (!TrySaveGraphData(assetPath, graph, out error))
                    return false;

                nodeInfo = DescribeRuntimeNode(graph, node);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.InnerException?.Message ?? ex.Message;
                return false;
            }
        }

        public static bool TryRemoveNode(string assetPath, string nodeId, out object removedInfo, out string error)
        {
            removedInfo = null;
            error = null;

            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var node = FindGraphNode(graph, nodeId);
            if (node == null)
            {
                error = $"Node '{nodeId}' was not found. Node IDs come from shadergraph:inspect; re-read it after topology edits.";
                return false;
            }

            if (!TryGetBoolValue(GetMemberValue(node, "canDeleteNode"), true))
            {
                error = $"Node '{nodeId}' cannot be deleted";
                return false;
            }

            var removedEdgeCount = GetGraphEdges(graph)
                .Count(edge => EdgeTouchesNode(edge, nodeId));
            var typeName = node.GetType().Name;
            var name = GetMemberValue(node, "name")?.ToString();

            try
            {
                InvokeMethod(graph, "RemoveNode", node);
                if (!TrySaveGraphData(assetPath, graph, out error))
                    return false;

                removedInfo = new
                {
                    nodeId,
                    type = typeName,
                    name,
                    removedEdgeCount
                };
                return true;
            }
            catch (Exception ex)
            {
                error = ex.InnerException?.Message ?? ex.Message;
                return false;
            }
        }

        public static bool TryMoveNode(string assetPath, string nodeId, float x, float y, out object nodeInfo, out string error)
        {
            nodeInfo = null;
            error = null;

            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var node = FindGraphNode(graph, nodeId);
            if (node == null)
            {
                error = $"Node '{nodeId}' was not found";
                return false;
            }

            try
            {
                SetNodePosition(node, x, y);
                if (!TrySaveGraphData(assetPath, graph, out error))
                    return false;

                nodeInfo = DescribeRuntimeNode(graph, node);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.InnerException?.Message ?? ex.Message;
                return false;
            }
        }

        public static bool TryConnectNodes(
            string assetPath,
            string fromNodeId,
            int fromSlotId,
            string toNodeId,
            int toSlotId,
            out object edgeInfo,
            out string error)
        {
            edgeInfo = null;
            error = null;

            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            if (!TryResolveNodeAndSlot(graph, fromNodeId, fromSlotId, requireInput: false, out var fromNode, out _, out error))
                return false;
            if (!TryResolveNodeAndSlot(graph, toNodeId, toSlotId, requireInput: true, out var toNode, out _, out error))
                return false;

            var existing = FindExactEdge(graph, fromNodeId, fromSlotId, toNodeId, toSlotId);
            if (existing != null)
            {
                edgeInfo = DescribeRuntimeEdge(existing);
                return true;
            }

            try
            {
                var fromSlotRef = InvokeMethod(fromNode, "GetSlotReference", fromSlotId);
                var toSlotRef = InvokeMethod(toNode, "GetSlotReference", toSlotId);
                var edge = InvokeMethod(graph, "Connect", fromSlotRef, toSlotRef);
                if (!TrySaveGraphData(assetPath, graph, out error))
                    return false;

                edgeInfo = DescribeRuntimeEdge(edge);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.InnerException?.Message ?? ex.Message;
                return false;
            }
        }

        public static bool TryDisconnectNodes(
            string assetPath,
            string fromNodeId,
            int fromSlotId,
            string toNodeId,
            int toSlotId,
            out object edgeInfo,
            out string error)
        {
            edgeInfo = null;
            error = null;

            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var edge = FindExactEdge(graph, fromNodeId, fromSlotId, toNodeId, toSlotId);
            if (edge == null)
            {
                error = $"Edge {fromNodeId}:{fromSlotId} -> {toNodeId}:{toSlotId} was not found";
                return false;
            }

            edgeInfo = DescribeRuntimeEdge(edge);

            try
            {
                InvokeMethod(graph, "RemoveEdge", edge);
                if (!TrySaveGraphData(assetPath, graph, out error))
                    return false;

                return true;
            }
            catch (Exception ex)
            {
                error = ex.InnerException?.Message ?? ex.Message;
                return false;
            }
        }

        public static bool TrySetNodeDefaults(
            string assetPath,
            string nodeId,
            int slotId,
            object value,
            out object nodeInfo,
            out string error)
        {
            nodeInfo = null;
            error = null;

            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            if (!TryResolveNodeAndSlot(graph, nodeId, slotId, requireInput: true, out var node, out var slot, out error))
                return false;

            if (IsSlotConnected(graph, nodeId, slotId))
            {
                error = $"Input slot {slotId} on node '{nodeId}' is connected. Disconnect it before setting a default value.";
                return false;
            }

            if (!TrySetSlotValue(slot, value, out error))
                return false;

            SyncNodeSettingFromInputSlot(node, slotId, slot);
            InvokeNodeUpdate(node);

            if (!TrySaveGraphData(assetPath, graph, out error))
                return false;

            nodeInfo = DescribeRuntimeNode(graph, node);
            return true;
        }

        public static bool TrySetNodeSettings(
            string assetPath,
            string nodeId,
            object settings,
            out object nodeInfo,
            out string error)
        {
            nodeInfo = null;
            error = null;

            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var node = FindGraphNode(graph, nodeId);
            if (node == null)
            {
                error = $"Node '{nodeId}' was not found";
                return false;
            }

            var descriptor = ShaderGraphNodeRegistry.Find(node.GetType().Name);
            if (descriptor == null)
            {
                error = $"Node type '{node.GetType().Name}' is not in the supported editing subset";
                return false;
            }

            if (!TryApplyNodeSettings(graph, node, descriptor, settings, requireSettings: true, out error))
                return false;

            if (!TrySaveGraphData(assetPath, graph, out error))
                return false;

            nodeInfo = DescribeRuntimeNode(graph, node);
            return true;
        }
    }
}

// Producer:Betsy
