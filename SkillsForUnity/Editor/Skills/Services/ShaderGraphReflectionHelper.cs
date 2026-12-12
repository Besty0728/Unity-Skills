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
    internal sealed class ShaderGraphDocument
    {
        public string AssetPath { get; set; }
        public JObject Root { get; set; }
        public Dictionary<string, JObject> ObjectsById { get; } = new Dictionary<string, JObject>(StringComparer.Ordinal);
        public List<JObject> OrderedObjects { get; } = new List<JObject>();
    }

    internal static partial class ShaderGraphReflectionHelper
    {
        private const BindingFlags InstanceFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private const BindingFlags StaticFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private const string PackageRoot = "Packages/com.unity.shadergraph";
        private const string TemplatesRoot = "Packages/com.unity.shadergraph/GraphTemplates";
        private const string BuiltinBlankTemplatePath = "builtin:blank";

        private static readonly Dictionary<string, string> PropertyTypeMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["float"] = "UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty",
                ["vector1"] = "UnityEditor.ShaderGraph.Internal.Vector1ShaderProperty",
                ["vector2"] = "UnityEditor.ShaderGraph.Internal.Vector2ShaderProperty",
                ["vector3"] = "UnityEditor.ShaderGraph.Internal.Vector3ShaderProperty",
                ["vector4"] = "UnityEditor.ShaderGraph.Internal.Vector4ShaderProperty",
                ["color"] = "UnityEditor.ShaderGraph.Internal.ColorShaderProperty",
                ["boolean"] = "UnityEditor.ShaderGraph.Internal.BooleanShaderProperty",
                ["bool"] = "UnityEditor.ShaderGraph.Internal.BooleanShaderProperty",
                ["texture2d"] = "UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty"
            };

        private static readonly Dictionary<int, string> KeywordTypeNames =
            new Dictionary<int, string>
            {
                [0] = "Boolean",
                [1] = "Enum"
            };

        private static readonly Dictionary<int, string> KeywordDefinitionNames =
            new Dictionary<int, string>
            {
                [0] = "ShaderFeature",
                [1] = "MultiCompile",
                [2] = "Predefined",
                [3] = "DynamicBranch"
            };

        private static readonly Dictionary<int, string> KeywordScopeNames =
            new Dictionary<int, string>
            {
                [0] = "Local",
                [1] = "Global"
            };

        public static object NoShaderGraph()
        {
            return new
            {
                error = "Shader Graph package (com.unity.shadergraph) is not installed. Install URP/HDRP with Shader Graph support via Package Manager."
            };
        }

        public static bool IsShaderGraphInstalled
        {
            get { return FindTypeInAssemblies("UnityEditor.ShaderGraph.GraphData") != null; }
        }

        public static bool HasPackageFolder
        {
            get
            {
                return TryGetPackageRoot(out _, out _);
            }
        }

        public static bool HasTemplateDirectory
        {
            get
            {
                return TryGetTemplatesDirectory(out _);
            }
        }

        public static Type FindTypeInAssemblies(string fullName) => SkillsCommon.FindTypeByName(fullName);

        public static IEnumerable<object> GetTemplateDescriptors(bool includeSubGraphs)
        {
            if (!TryGetPackageRoot(out var packageRoot, out _))
                return Enumerable.Empty<object>();

            if (!TryGetTemplatesDirectory(out var templatesDirectory))
            {
                return new[]
                {
                    new
                    {
                        name = "Blank Shader Graph",
                        path = BuiltinBlankTemplatePath,
                        group = "Builtin",
                        kind = "Graph",
                        source = "BuiltinFallback"
                    }
                };
            }

            return Directory.EnumerateFiles(templatesDirectory, "*.*", SearchOption.AllDirectories)
                .Where(fullPath =>
                    fullPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                    (includeSubGraphs && fullPath.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(fullPath => fullPath, StringComparer.OrdinalIgnoreCase)
                .Select(fullPath =>
                {
                    var relative = Path.GetRelativePath(packageRoot, fullPath).Replace('\\', '/');
                    var logicalPath = $"{PackageRoot}/{relative}";
                    var directory = Path.GetDirectoryName(relative)?.Replace('\\', '/');
                    var extension = Path.GetExtension(fullPath);
                    return new
                    {
                        name = Path.GetFileNameWithoutExtension(fullPath),
                        path = logicalPath,
                        group = string.IsNullOrWhiteSpace(directory) ? null : directory,
                        kind = string.Equals(extension, ".shadersubgraph", StringComparison.OrdinalIgnoreCase) ? "SubGraph" : "Graph",
                        source = "PackageTemplate"
                    };
                })
                .ToArray();
        }

        public static string ResolveTemplatePath(string templateNameOrPath, bool allowSubGraphs, out string error)
        {
            error = null;

            if (string.IsNullOrWhiteSpace(templateNameOrPath))
                return null;

            if (string.Equals(templateNameOrPath, BuiltinBlankTemplatePath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(templateNameOrPath, "Blank Shader Graph", StringComparison.OrdinalIgnoreCase))
                return BuiltinBlankTemplatePath;

            if (templateNameOrPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                templateNameOrPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                if (!TryResolveTemplateFilePath(templateNameOrPath, out var resolvedTemplateFilePath))
                {
                    error = $"Template not found: {templateNameOrPath}. Call shadergraph:inspect for valid names.";
                    return null;
                }

                var isAllowed = templateNameOrPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
                                (allowSubGraphs && templateNameOrPath.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase));
                if (!isAllowed)
                {
                    error = $"Unsupported template extension: {templateNameOrPath}";
                    return null;
                }

                return resolvedTemplateFilePath;
            }

            var templates = GetTemplateDescriptors(allowSubGraphs)
                .Cast<object>()
                .Select(x => JObject.FromObject(x))
                .Where(x => string.Equals(x["name"]?.ToString(), templateNameOrPath, StringComparison.OrdinalIgnoreCase))
                .ToArray();

            if (templates.Length == 0)
            {
                error = $"Template '{templateNameOrPath}' not found. Call shadergraph:inspect for valid names.";
                return null;
            }

            if (templates.Length > 1)
            {
                error = $"Template '{templateNameOrPath}' is ambiguous. Use templatePath instead.";
                return null;
            }

            var logicalPath = templates[0]["path"]?.ToString();
            if (!TryResolveTemplateFilePath(logicalPath, out var resolvedPath))
            {
                error = $"Template not found: {logicalPath}";
                return null;
            }

            return resolvedPath;
        }

        public static bool TryCreateBlankGraph(string assetPath, string graphPath, out string error)
        {
            error = null;
            if (!IsShaderGraphInstalled)
            {
                error = "Shader Graph package is not installed";
                return false;
            }

            try
            {
                var graphType = FindTypeInAssemblies("UnityEditor.ShaderGraph.GraphData");
                var categoryDataType = FindTypeInAssemblies("UnityEditor.ShaderGraph.CategoryData");
                if (graphType == null || categoryDataType == null)
                {
                    error = "Required Shader Graph graph creation types were not found";
                    return false;
                }

                var graph = Activator.CreateInstance(graphType, true);
                InvokeMethod(graph, "AddContexts");
                InvokeMethod(graph, "InitializeOutputs", null, null);

                var defaultCategoryMethod = categoryDataType.GetMethod("DefaultCategory", StaticFlags);
                if (defaultCategoryMethod == null)
                {
                    error = "CategoryData.DefaultCategory was not found";
                    return false;
                }

                var category = defaultCategoryMethod.Invoke(null, new object[] { null });
                InvokeMethod(graph, "AddCategory", category);
                SetMemberValue(graph, "path", string.IsNullOrWhiteSpace(graphPath) ? "Shader Graphs" : graphPath);

                return TrySaveGraphData(assetPath, graph, out error);
            }
            catch (Exception ex)
            {
                error = ex.InnerException?.Message ?? ex.Message;
                return false;
            }
        }

        public static bool TryCopyTemplate(string templatePath, string destinationPath, out string error)
        {
            error = null;

            try
            {
                var sourceFullPath = Path.GetFullPath(templatePath);
                if (!File.Exists(sourceFullPath))
                {
                    error = $"Template file missing at path: {templatePath}";
                    return false;
                }

                var text = File.ReadAllText(sourceFullPath, Encoding.UTF8);
                var destinationFullPath = Path.GetFullPath(destinationPath);
                var destinationDirectory = Path.GetDirectoryName(destinationFullPath);
                if (!string.IsNullOrWhiteSpace(destinationDirectory) && !Directory.Exists(destinationDirectory))
                    Directory.CreateDirectory(destinationDirectory);

                File.WriteAllText(destinationFullPath, text, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(destinationPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.SaveAssets();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool TryCreateBlankSubGraph(string assetPath, string outputTypeName, string graphPath, out string error)
        {
            error = null;
            if (!IsShaderGraphInstalled)
            {
                error = "Shader Graph package is not installed";
                return false;
            }

            try
            {
                var graphType = FindTypeInAssemblies("UnityEditor.ShaderGraph.GraphData");
                var subGraphOutputNodeType = FindTypeInAssemblies("UnityEditor.ShaderGraph.SubGraphOutputNode");
                var concreteSlotValueType = FindTypeInAssemblies("UnityEditor.ShaderGraph.ConcreteSlotValueType");
                if (graphType == null || subGraphOutputNodeType == null || concreteSlotValueType == null)
                {
                    error = "Required Shader Graph editor types were not found";
                    return false;
                }

                var graph = Activator.CreateInstance(graphType, true);
                SetMemberValue(graph, "isSubGraph", true);
                SetMemberValue(graph, "path", string.IsNullOrWhiteSpace(graphPath) ? "Sub Graphs" : graphPath);

                var outputNode = Activator.CreateInstance(subGraphOutputNodeType, true);
                InvokeMethod(graph, "AddNode", outputNode);
                SetMemberValue(graph, "outputNode", outputNode);

                if (!EnumTryParse(concreteSlotValueType, outputTypeName, out var slotTypeValue))
                {
                    error = $"Invalid outputType '{outputTypeName}'. Valid values: {string.Join(", ", Enum.GetNames(concreteSlotValueType))}";
                    return false;
                }

                InvokeMethod(outputNode, "AddSlot", slotTypeValue);
                return TrySaveGraphData(assetPath, graph, out error);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool TryLoadGraphData(string assetPath, out object graph, out string error)
        {
            if (!TryReadAssetText(assetPath, out var text, out error))
            {
                graph = null;
                return false;
            }

            return TryLoadGraphData(assetPath, text, out graph, out error);
        }

        public static bool TryLoadGraphData(string assetPath, string text, out object graph, out string error)
        {
            graph = null;
            error = null;

            if (!IsShaderGraphInstalled)
            {
                error = "Shader Graph package is not installed";
                return false;
            }

            try
            {
                var graphType = FindTypeInAssemblies("UnityEditor.ShaderGraph.GraphData");
                var messageManagerType = FindTypeInAssemblies("UnityEditor.Graphing.Util.MessageManager");
                var multiJsonType = FindTypeInAssemblies("UnityEditor.ShaderGraph.Serialization.MultiJson");
                if (graphType == null || multiJsonType == null)
                {
                    error = "Required Shader Graph serialization types were not found";
                    return false;
                }

                graph = Activator.CreateInstance(graphType, true);
                if (messageManagerType != null)
                    SetMemberValue(graph, "messageManager", Activator.CreateInstance(messageManagerType, true));
                SetMemberValue(graph, "assetGuid", AssetDatabase.AssetPathToGUID(assetPath));

                var deserializeMethod = multiJsonType.GetMethods(StaticFlags)
                    .FirstOrDefault(method => string.Equals(method.Name, "Deserialize", StringComparison.Ordinal));
                if (deserializeMethod == null)
                {
                    error = "MultiJson.Deserialize was not found";
                    return false;
                }

                deserializeMethod.MakeGenericMethod(graphType).Invoke(null, new object[] { graph, text, null, false });
                InvokeMethod(graph, "OnEnable");
                InvokeMethod(graph, "ValidateGraph");
                return true;
            }
            catch (Exception ex)
            {
                error = ex.InnerException?.Message ?? ex.Message;
                return false;
            }
        }

        public static bool TrySaveGraphData(string assetPath, object graph, out string error)
        {
            error = null;

            try
            {
                InvokeMethod(graph, "ValidateGraph");

                var fileUtilitiesType = FindTypeInAssemblies("UnityEditor.ShaderGraph.FileUtilities");
                if (fileUtilitiesType == null)
                {
                    error = "Shader Graph FileUtilities type was not found";
                    return false;
                }

                var writeMethod = fileUtilitiesType.GetMethod("WriteShaderGraphToDisk", StaticFlags);
                if (writeMethod == null)
                {
                    error = "WriteShaderGraphToDisk was not found";
                    return false;
                }

                var result = writeMethod.Invoke(null, new[] { assetPath, graph });
                if (result == null)
                {
                    error = $"Failed to save Shader Graph asset: {assetPath}";
                    return false;
                }

                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                AssetDatabase.SaveAssets();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.InnerException?.Message ?? ex.Message;
                return false;
            }
        }

        public static bool TryAddProperty(
            string assetPath,
            string propertyType,
            string displayName,
            string referenceName,
            object value,
            bool exposed,
            bool hidden,
            out object propertyInfo,
            out string error)
        {
            propertyInfo = null;
            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var property = CreatePropertyInstance(graph, propertyType, displayName, referenceName, value, exposed, hidden, out error);
            if (property == null)
                return false;

            InvokeMethod(graph, "AddGraphInput", property, -1);
            if (!TrySaveGraphData(assetPath, graph, out error))
                return false;

            propertyInfo = TryReadGraphDocument(assetPath, out var document, out error)
                ? FindProperty(document, displayName, referenceName)
                : null;
            return true;
        }

        public static bool TryUpdateProperty(
            string assetPath,
            string propertyName,
            string referenceName,
            string newDisplayName,
            string newReferenceName,
            object value,
            bool? exposed,
            bool? hidden,
            out object propertyInfo,
            out string error)
        {
            propertyInfo = null;
            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var property = FindGraphInput(graph, "properties", propertyName, referenceName);
            if (property == null)
            {
                error = $"Property not found: {propertyName ?? referenceName}";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(newDisplayName))
                InvokeMethod(property, "SetDisplayNameAndSanitizeForGraph", graph, newDisplayName);
            if (!string.IsNullOrWhiteSpace(newReferenceName))
                InvokeMethod(property, "SetReferenceNameAndSanitizeForGraph", graph, newReferenceName);
            if (value != null && !TryAssignPropertyValue(property, value, out error))
                return false;
            if (exposed.HasValue)
                SetMemberValue(property, "m_GeneratePropertyBlock", exposed.Value);
            if (hidden.HasValue)
                SetMemberValue(property, "hidden", hidden.Value);

            if (!TrySaveGraphData(assetPath, graph, out error))
                return false;

            if (!TryReadGraphDocument(assetPath, out var document, out error))
                return false;

            propertyInfo = FindProperty(
                document,
                string.IsNullOrWhiteSpace(newDisplayName) ? propertyName : newDisplayName,
                string.IsNullOrWhiteSpace(newReferenceName) ? referenceName : newReferenceName);
            return true;
        }

        public static bool TryRemoveProperty(string assetPath, string propertyName, string referenceName, out string error)
        {
            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var property = FindGraphInput(graph, "properties", propertyName, referenceName);
            if (property == null)
            {
                error = $"Property not found: {propertyName ?? referenceName}";
                return false;
            }

            InvokeMethod(graph, "RemoveGraphInput", property);
            return TrySaveGraphData(assetPath, graph, out error);
        }

        public static bool TryAddKeyword(
            string assetPath,
            string keywordType,
            string displayName,
            string referenceName,
            string definition,
            string scope,
            string entries,
            int value,
            out object keywordInfo,
            out string error)
        {
            keywordInfo = null;
            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var effectiveDisplayName = string.IsNullOrWhiteSpace(displayName) ? (string.IsNullOrWhiteSpace(keywordType) ? "Boolean" : keywordType) : displayName;
            var keyword = CreateKeywordInstance(graph, keywordType, displayName, referenceName, definition, scope, entries, value, out error);
            if (keyword == null)
                return false;

            InvokeMethod(graph, "AddGraphInput", keyword, -1);
            if (!TrySaveGraphData(assetPath, graph, out error))
                return false;

            keywordInfo = TryReadGraphDocument(assetPath, out var document, out error)
                ? FindKeyword(document, effectiveDisplayName, referenceName)
                : null;
            return true;
        }

        public static bool TryUpdateKeyword(
            string assetPath,
            string displayName,
            string referenceName,
            string newDisplayName,
            string newReferenceName,
            string definition,
            string scope,
            string entries,
            int? value,
            out object keywordInfo,
            out string error)
        {
            keywordInfo = null;
            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var keyword = FindGraphInput(graph, "keywords", displayName, referenceName);
            if (keyword == null)
            {
                error = $"Keyword not found: {displayName ?? referenceName}";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(newDisplayName))
                InvokeMethod(keyword, "SetDisplayNameAndSanitizeForGraph", graph, newDisplayName);
            if (!string.IsNullOrWhiteSpace(newReferenceName))
                InvokeMethod(keyword, "SetReferenceNameAndSanitizeForGraph", graph, newReferenceName);
            if (!string.IsNullOrWhiteSpace(definition) && !TrySetEnumMember(keyword, "keywordDefinition", definition, out error))
                return false;
            if (!string.IsNullOrWhiteSpace(scope) && !TrySetEnumMember(keyword, "keywordScope", scope, out error))
                return false;
            if (!string.IsNullOrWhiteSpace(entries) && !TryAssignKeywordEntries(keyword, entries, out error))
                return false;
            if (value.HasValue)
                SetMemberValue(keyword, "value", value.Value);

            if (!TrySaveGraphData(assetPath, graph, out error))
                return false;

            if (!TryReadGraphDocument(assetPath, out var document, out error))
                return false;

            keywordInfo = FindKeyword(
                document,
                string.IsNullOrWhiteSpace(newDisplayName) ? displayName : newDisplayName,
                string.IsNullOrWhiteSpace(newReferenceName) ? referenceName : newReferenceName);
            return true;
        }

        public static bool TryRemoveKeyword(string assetPath, string displayName, string referenceName, out string error)
        {
            if (!TryLoadGraphData(assetPath, out var graph, out error))
                return false;

            var keyword = FindGraphInput(graph, "keywords", displayName, referenceName);
            if (keyword == null)
            {
                error = $"Keyword not found: {displayName ?? referenceName}";
                return false;
            }

            InvokeMethod(graph, "RemoveGraphInput", keyword);
            return TrySaveGraphData(assetPath, graph, out error);
        }
    }
}

// Producer:Betsy
