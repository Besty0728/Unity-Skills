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
        private static object DescribeNode(JObject node)
        {
            return new
            {
                id = node["m_ObjectId"]?.ToString(),
                type = ShortTypeName(node["m_Type"]?.ToString()),
                name = node["m_Name"]?.ToString(),
                slotCount = (node["m_Slots"] as JArray)?.Count ?? 0
            };
        }

        private static object DescribeEdge(ShaderGraphDocument document, JObject edge)
        {
            if (edge == null)
                return null;

            var outputNodeId = edge["m_OutputSlot"]?["m_Node"]?["m_Id"]?.ToString();
            var inputNodeId = edge["m_InputSlot"]?["m_Node"]?["m_Id"]?.ToString();

            document.ObjectsById.TryGetValue(outputNodeId ?? string.Empty, out var outputNode);
            document.ObjectsById.TryGetValue(inputNodeId ?? string.Empty, out var inputNode);

            return new
            {
                outputNodeId,
                outputNode = outputNode?["m_Name"]?.ToString() ?? ShortTypeName(outputNode?["m_Type"]?.ToString()),
                outputSlotId = edge["m_OutputSlot"]?["m_SlotId"]?.ToObject<int?>(),
                inputNodeId,
                inputNode = inputNode?["m_Name"]?.ToString() ?? ShortTypeName(inputNode?["m_Type"]?.ToString()),
                inputSlotId = edge["m_InputSlot"]?["m_SlotId"]?.ToObject<int?>()
            };
        }

        private static object DescribeProperty(JObject property)
        {
            return new
            {
                id = property["m_ObjectId"]?.ToString(),
                type = NormalizePropertyTypeName(ShortTypeName(property["m_Type"]?.ToString())),
                fullType = property["m_Type"]?.ToString(),
                displayName = property["m_Name"]?.ToString(),
                referenceName = FirstNonEmpty(property["m_OverrideReferenceName"]?.ToString(), property["m_DefaultReferenceName"]?.ToString()),
                exposed = property["m_GeneratePropertyBlock"]?.ToObject<bool?>(),
                hidden = property["m_Hidden"]?.ToObject<bool?>(),
                guid = property["m_Guid"]?["m_GuidSerialized"]?.ToString(),
                value = ConvertTokenValue(property["m_Value"])
            };
        }

        private static object DescribeKeyword(JObject keyword)
        {
            var entries = (keyword["m_Entries"] as JArray)?.Select(entry => new
            {
                id = entry["id"]?.ToObject<int?>(),
                displayName = entry["displayName"]?.ToString(),
                referenceName = entry["referenceName"]?.ToString()
            }).ToArray() ?? Array.Empty<object>();

            var keywordType = keyword["m_KeywordType"]?.ToObject<int?>();
            var definition = keyword["m_KeywordDefinition"]?.ToObject<int?>();
            var scope = keyword["m_KeywordScope"]?.ToObject<int?>();

            return new
            {
                id = keyword["m_ObjectId"]?.ToString(),
                displayName = keyword["m_Name"]?.ToString(),
                referenceName = FirstNonEmpty(keyword["m_OverrideReferenceName"]?.ToString(), keyword["m_DefaultReferenceName"]?.ToString()),
                keywordType = keywordType.HasValue && KeywordTypeNames.TryGetValue(keywordType.Value, out var resolvedKeywordType) ? resolvedKeywordType : keywordType?.ToString(),
                definition = definition.HasValue && KeywordDefinitionNames.TryGetValue(definition.Value, out var resolvedDefinition) ? resolvedDefinition : definition?.ToString(),
                scope = scope.HasValue && KeywordScopeNames.TryGetValue(scope.Value, out var resolvedScope) ? resolvedScope : scope?.ToString(),
                value = keyword["m_Value"]?.ToObject<int?>(),
                entries
            };
        }

        private static object ConvertTokenValue(JToken token)
        {
            if (token == null)
                return null;

            if (token.Type == JTokenType.Object)
                return token.ToObject<Dictionary<string, object>>();
            if (token.Type == JTokenType.Array)
                return token.ToObject<object[]>();
            if (token.Type == JTokenType.Float || token.Type == JTokenType.Integer || token.Type == JTokenType.String || token.Type == JTokenType.Boolean)
                return ((JValue)token).Value;

            return token.ToString();
        }

        private static bool MatchesNamedItem(JObject item, string displayName, string referenceName)
        {
            return (!string.IsNullOrWhiteSpace(displayName) && string.Equals(item["displayName"]?.ToString(), displayName, StringComparison.OrdinalIgnoreCase)) ||
                   (!string.IsNullOrWhiteSpace(referenceName) && string.Equals(item["referenceName"]?.ToString(), referenceName, StringComparison.OrdinalIgnoreCase));
        }

        private static string NormalizePropertyTypeName(string typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
                return typeName;

            if (typeName.EndsWith("ShaderProperty", StringComparison.Ordinal))
                return typeName.Substring(0, typeName.Length - "ShaderProperty".Length);
            return typeName;
        }

        private static string ShortTypeName(string fullTypeName)
        {
            if (string.IsNullOrWhiteSpace(fullTypeName))
                return fullTypeName;

            var lastDot = fullTypeName.LastIndexOf('.');
            return lastDot >= 0 ? fullTypeName.Substring(lastDot + 1) : fullTypeName;
        }

        private static string FirstNonEmpty(string left, string right)
        {
            return !string.IsNullOrWhiteSpace(left) ? left : right;
        }

        private static object GetMemberValue(object instance, string memberName)
        {
            if (instance == null)
                return null;

            var type = instance.GetType();
            var property = GetPropertyRecursive(type, memberName);
            if (property != null)
                return property.GetValue(instance, null);

            var field = GetFieldRecursive(type, memberName);
            return field?.GetValue(instance);
        }

        private static void SetMemberValue(object instance, string memberName, object value)
        {
            var type = instance.GetType();
            var property = GetPropertyRecursive(type, memberName);
            if (property != null)
            {
                property.SetValue(instance, ChangeType(value, property.PropertyType), null);
                return;
            }

            var field = GetFieldRecursive(type, memberName);
            if (field != null)
            {
                field.SetValue(instance, ChangeType(value, field.FieldType));
                return;
            }

            throw new MissingMemberException(type.FullName, memberName);
        }

        private static object InvokeMethod(object instance, string methodName, params object[] arguments)
        {
            var type = instance.GetType();
            var methods = GetMethodsRecursive(type, methodName).ToArray();
            foreach (var method in methods)
            {
                var parameters = method.GetParameters();
                if (arguments.Length > parameters.Length)
                    continue;
                if (parameters.Skip(arguments.Length).Any(parameter => !parameter.IsOptional))
                    continue;

                try
                {
                    var invokeArguments = new object[parameters.Length];
                    for (var i = 0; i < parameters.Length; i++)
                    {
                        if (i < arguments.Length)
                        {
                            invokeArguments[i] = ChangeType(arguments[i], parameters[i].ParameterType);
                        }
                        else
                        {
                            invokeArguments[i] = parameters[i].DefaultValue == DBNull.Value
                                ? Type.Missing
                                : parameters[i].DefaultValue;
                        }
                    }

                    return method.Invoke(instance, invokeArguments);
                }
                catch
                {
                    // Try the next overload.
                }
            }

            throw new MissingMethodException(type.FullName, methodName);
        }

        private static bool TrySetEnumMember(object instance, string memberName, string enumName, out string error)
        {
            error = null;
            var type = instance.GetType();
            var property = GetPropertyRecursive(type, memberName);
            var targetType = property != null ? property.PropertyType : GetFieldRecursive(type, memberName)?.FieldType;
            if (targetType == null || !targetType.IsEnum)
            {
                error = $"Enum member '{memberName}' was not found";
                return false;
            }

            if (!EnumTryParse(targetType, enumName, out var parsed))
            {
                error = $"Invalid {memberName} '{enumName}'. Valid values: {string.Join(", ", Enum.GetNames(targetType))}";
                return false;
            }

            SetMemberValue(instance, memberName, parsed);
            return true;
        }

        private static bool EnumTryParse(Type enumType, string enumName, out object parsed)
        {
            parsed = null;
            if (enumType == null || !enumType.IsEnum || string.IsNullOrWhiteSpace(enumName))
                return false;

            foreach (var name in Enum.GetNames(enumType))
            {
                if (string.Equals(name, enumName, StringComparison.OrdinalIgnoreCase))
                {
                    parsed = Enum.Parse(enumType, name);
                    return true;
                }
            }

            return false;
        }

        private static object ChangeType(object value, Type targetType)
        {
            if (targetType == null)
                return value;

            if (value == null)
                return null;

            if (targetType.IsInstanceOfType(value))
                return value;

            if (targetType.IsEnum)
            {
                if (value is string enumName)
                    return Enum.Parse(targetType, enumName, true);
                return Enum.ToObject(targetType, value);
            }

            if (targetType == typeof(string))
                return value.ToString();

            if (targetType == typeof(int))
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(float))
                return Convert.ToSingle(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(bool))
                return Convert.ToBoolean(value, CultureInfo.InvariantCulture);

            return value;
        }

        private static bool AssetPathExists(string assetPath)
        {
            if (string.IsNullOrWhiteSpace(assetPath))
                return false;

            if (AssetDatabase.LoadMainAssetAtPath(assetPath) != null)
                return true;

            return File.Exists(Path.GetFullPath(assetPath));
        }

        private static bool TryResolveTemplateFilePath(string templatePath, out string resolvedPath)
        {
            resolvedPath = null;
            if (string.IsNullOrWhiteSpace(templatePath))
                return false;

            if (string.Equals(templatePath, BuiltinBlankTemplatePath, StringComparison.OrdinalIgnoreCase))
            {
                resolvedPath = BuiltinBlankTemplatePath;
                return true;
            }

            if (Path.IsPathRooted(templatePath))
            {
                resolvedPath = Path.GetFullPath(templatePath);
                return File.Exists(resolvedPath);
            }

            if (templatePath.StartsWith(PackageRoot, StringComparison.OrdinalIgnoreCase))
            {
                if (!TryGetPackageRoot(out var packageRoot, out _))
                    return false;

                var relative = templatePath.Substring(PackageRoot.Length).TrimStart('/', '\\');
                resolvedPath = Path.GetFullPath(Path.Combine(packageRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
                return File.Exists(resolvedPath);
            }

            resolvedPath = Path.GetFullPath(templatePath);
            return File.Exists(resolvedPath);
        }

        private static bool TryGetTemplatesDirectory(out string templatesDirectory)
        {
            templatesDirectory = null;
            if (!TryGetPackageRoot(out var packageRoot, out _))
                return false;

            templatesDirectory = Path.Combine(packageRoot, "GraphTemplates");
            return Directory.Exists(templatesDirectory);
        }

        private static bool TryGetPackageRoot(out string packageRoot, out string packageVersion)
        {
            packageRoot = null;
            packageVersion = null;

            var graphDataType = FindTypeInAssemblies("UnityEditor.ShaderGraph.GraphData");
            if (graphDataType == null)
                return false;

            try
            {
                var packageInfo = PkgInfo.FindForAssembly(graphDataType.Assembly);
                if (packageInfo != null && !string.IsNullOrWhiteSpace(packageInfo.resolvedPath))
                {
                    packageRoot = Path.GetFullPath(packageInfo.resolvedPath);
                    packageVersion = packageInfo.version;
                    return Directory.Exists(packageRoot);
                }
            }
            catch
            {
                // Fall through to heuristic path resolution.
            }

            try
            {
                var projectRoot = Path.GetDirectoryName(Application.dataPath);
                if (!string.IsNullOrWhiteSpace(projectRoot))
                {
                    var packageCacheRoot = Path.Combine(projectRoot, "Library", "PackageCache");
                    if (Directory.Exists(packageCacheRoot))
                    {
                        var candidates = Directory.GetDirectories(packageCacheRoot, "com.unity.shadergraph@*")
                            .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
                            .ToArray();
                        if (candidates.Length > 0)
                        {
                            packageRoot = Path.GetFullPath(candidates[0]);
                            var directoryName = Path.GetFileName(packageRoot);
                            var atIndex = directoryName.IndexOf('@');
                            if (atIndex >= 0 && atIndex < directoryName.Length - 1)
                                packageVersion = directoryName.Substring(atIndex + 1);
                            return true;
                        }
                    }
                }
            }
            catch
            {
                // Filesystem probing failure can be ignored.
            }

            return false;
        }

        private static PropertyInfo GetPropertyRecursive(Type type, string memberName)
        {
            while (type != null)
            {
                var property = type.GetProperty(memberName, InstanceFlags);
                if (property != null)
                    return property;
                type = type.BaseType;
            }

            return null;
        }

        private static FieldInfo GetFieldRecursive(Type type, string memberName)
        {
            while (type != null)
            {
                var field = type.GetField(memberName, InstanceFlags);
                if (field != null)
                    return field;
                type = type.BaseType;
            }

            return null;
        }

        private static IEnumerable<MethodInfo> GetMethodsRecursive(Type type, string methodName)
        {
            while (type != null)
            {
                foreach (var method in type.GetMethods(InstanceFlags).Where(method => string.Equals(method.Name, methodName, StringComparison.Ordinal)))
                    yield return method;
                type = type.BaseType;
            }
        }

        private static float ConvertToFloat(object value)
        {
            if (value is JToken token)
                value = ConvertTokenValue(token);
            return Convert.ToSingle(value, CultureInfo.InvariantCulture);
        }

        private static bool ConvertToBool(object value)
        {
            if (value is JToken token)
                value = ConvertTokenValue(token);

            if (value is bool boolValue)
                return boolValue;
            if (value is string stringValue)
            {
                if (bool.TryParse(stringValue, out var parsedBool))
                    return parsedBool;
                if (int.TryParse(stringValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedInt))
                    return parsedInt != 0;
            }

            return Convert.ToInt32(value, CultureInfo.InvariantCulture) != 0;
        }

        private static bool TryGetBoolValue(object value, bool fallback = false)
        {
            if (value == null)
                return fallback;

            try
            {
                return ConvertToBool(value);
            }
            catch
            {
                return fallback;
            }
        }

        private static Vector2 ConvertToVector2(object value)
        {
            var vector = (Vector4)ConvertToVector4(value, 2);
            return new Vector2(vector.x, vector.y);
        }

        private static Vector3 ConvertToVector3(object value)
        {
            var vector = (Vector4)ConvertToVector4(value, 3);
            return new Vector3(vector.x, vector.y, vector.z);
        }

        private static object ConvertToVector4(object value, int dimensions)
        {
            if (value is JToken token)
                value = token;

            var components = new float[4];
            if (value is JObject obj)
            {
                components[0] = obj["x"]?.ToObject<float?>() ?? obj["r"]?.ToObject<float?>() ?? 0f;
                components[1] = obj["y"]?.ToObject<float?>() ?? obj["g"]?.ToObject<float?>() ?? 0f;
                components[2] = obj["z"]?.ToObject<float?>() ?? obj["b"]?.ToObject<float?>() ?? 0f;
                components[3] = obj["w"]?.ToObject<float?>() ?? obj["a"]?.ToObject<float?>() ?? 0f;
            }
            else if (value is JArray array)
            {
                for (var i = 0; i < Math.Min(array.Count, 4); i++)
                    components[i] = array[i].ToObject<float>();
            }
            else if (value is string stringValue)
            {
                var parts = stringValue.Split(',')
                    .Select(part => part.Trim())
                    .Where(part => !string.IsNullOrWhiteSpace(part))
                    .ToArray();
                for (var i = 0; i < Math.Min(parts.Length, 4); i++)
                    components[i] = float.Parse(parts[i], CultureInfo.InvariantCulture);
            }
            else
            {
                components[0] = Convert.ToSingle(value, CultureInfo.InvariantCulture);
            }

            if (dimensions == 2)
                return new Vector4(components[0], components[1], 0f, 0f);
            if (dimensions == 3)
                return new Vector4(components[0], components[1], components[2], 0f);
            return new Vector4(components[0], components[1], components[2], components[3]);
        }

        private static Color ConvertToColor(object value)
        {
            if (value is JToken token)
                value = token;

            if (value is string html && ColorUtility.TryParseHtmlString(html, out var parsedColor))
                return parsedColor;

            if (value is JObject obj)
            {
                return new Color(
                    obj["r"]?.ToObject<float?>() ?? obj["x"]?.ToObject<float?>() ?? 0f,
                    obj["g"]?.ToObject<float?>() ?? obj["y"]?.ToObject<float?>() ?? 0f,
                    obj["b"]?.ToObject<float?>() ?? obj["z"]?.ToObject<float?>() ?? 0f,
                    obj["a"]?.ToObject<float?>() ?? obj["w"]?.ToObject<float?>() ?? 1f);
            }

            if (value is JArray array)
            {
                var components = array.Select(item => item.ToObject<float>()).ToArray();
                return new Color(
                    components.Length > 0 ? components[0] : 0f,
                    components.Length > 1 ? components[1] : 0f,
                    components.Length > 2 ? components[2] : 0f,
                    components.Length > 3 ? components[3] : 1f);
            }

            throw new InvalidOperationException("Color value must be an HTML string, object, or array");
        }
    }
}

// Producer:Betsy
