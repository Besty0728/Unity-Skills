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
        private static object CreatePropertyInstance(
            object graph,
            string propertyType,
            string displayName,
            string referenceName,
            object value,
            bool exposed,
            bool hidden,
            out string error)
        {
            error = null;

            if (!PropertyTypeMap.TryGetValue(propertyType ?? string.Empty, out var propertyTypeName))
            {
                error = $"Unsupported propertyType '{propertyType}'. Supported values: {string.Join(", ", PropertyTypeMap.Keys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase))}";
                return null;
            }

            var propertyRuntimeType = FindTypeInAssemblies(propertyTypeName);
            if (propertyRuntimeType == null)
            {
                error = $"Shader Graph property type not found: {propertyTypeName}";
                return null;
            }

            var property = Activator.CreateInstance(propertyRuntimeType, true);
            SetMemberValue(property, "displayName", displayName);
            SetMemberValue(property, "m_GeneratePropertyBlock", exposed);
            SetMemberValue(property, "hidden", hidden);

            if (!string.IsNullOrWhiteSpace(referenceName))
                SetMemberValue(property, "m_OverrideReferenceName", referenceName);

            if (value != null && !TryAssignPropertyValue(property, value, out error))
                return null;

            return property;
        }

        private static bool TryAssignPropertyValue(object property, object value, out string error)
        {
            error = null;
            var propertyTypeName = property.GetType().Name;

            try
            {
                switch (propertyTypeName)
                {
                    case "Vector1ShaderProperty":
                        SetMemberValue(property, "value", ConvertToFloat(value));
                        return true;
                    case "Vector2ShaderProperty":
                        SetMemberValue(property, "value", ConvertToVector2(value));
                        return true;
                    case "Vector3ShaderProperty":
                        SetMemberValue(property, "value", ConvertToVector3(value));
                        return true;
                    case "Vector4ShaderProperty":
                        SetMemberValue(property, "value", ConvertToVector4(value, 4));
                        return true;
                    case "ColorShaderProperty":
                        SetMemberValue(property, "value", ConvertToColor(value));
                        return true;
                    case "BooleanShaderProperty":
                        SetMemberValue(property, "value", ConvertToBool(value));
                        return true;
                    case "Texture2DShaderProperty":
                        return TryAssignTexturePropertyValue(property, value, out error);
                    default:
                        error = $"Unsupported property runtime type: {propertyTypeName}";
                        return false;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool TryAssignTexturePropertyValue(object property, object value, out string error)
        {
            error = null;

            if (value == null)
                return true;

            var assetPath = value.ToString();
            if (string.IsNullOrWhiteSpace(assetPath))
                return true;

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (texture == null)
            {
                error = $"Texture2D not found: {assetPath}";
                return false;
            }

            var serializableTextureType = FindTypeInAssemblies("UnityEditor.ShaderGraph.Internal.SerializableTexture");
            if (serializableTextureType == null)
            {
                error = "SerializableTexture type was not found";
                return false;
            }

            var serializableTexture = Activator.CreateInstance(serializableTextureType, true);
            SetMemberValue(serializableTexture, "texture", texture);
            SetMemberValue(property, "value", serializableTexture);
            return true;
        }

        private static object CreateKeywordInstance(
            object graph,
            string keywordTypeName,
            string displayName,
            string referenceName,
            string definition,
            string scope,
            string entries,
            int value,
            out string error)
        {
            error = null;

            var shaderKeywordType = FindTypeInAssemblies("UnityEditor.ShaderGraph.ShaderKeyword");
            var keywordTypeEnum = FindTypeInAssemblies("UnityEditor.ShaderGraph.KeywordType");
            if (shaderKeywordType == null || keywordTypeEnum == null)
            {
                error = "ShaderKeyword runtime types were not found";
                return null;
            }

            if (!EnumTryParse(keywordTypeEnum, string.IsNullOrWhiteSpace(keywordTypeName) ? "Boolean" : keywordTypeName, out var keywordTypeValue))
            {
                error = $"Invalid keywordType '{keywordTypeName}'. Valid values: {string.Join(", ", Enum.GetNames(keywordTypeEnum))}";
                return null;
            }

            var keyword = Activator.CreateInstance(shaderKeywordType, new[] { keywordTypeValue });
            SetMemberValue(keyword, "displayName", string.IsNullOrWhiteSpace(displayName) ? keywordTypeValue.ToString() : displayName);

            if (!string.IsNullOrWhiteSpace(referenceName))
                SetMemberValue(keyword, "m_OverrideReferenceName", referenceName);
            if (!string.IsNullOrWhiteSpace(definition) && !TrySetEnumMember(keyword, "keywordDefinition", definition, out error))
                return null;
            if (!string.IsNullOrWhiteSpace(scope) && !TrySetEnumMember(keyword, "keywordScope", scope, out error))
                return null;

            if (!string.IsNullOrWhiteSpace(entries) && !TryAssignKeywordEntries(keyword, entries, out error))
                return null;

            SetMemberValue(keyword, "value", value);
            return keyword;
        }

        private static bool TryAssignKeywordEntries(object keyword, string entries, out string error)
        {
            error = null;

            var parsedEntries = ParseKeywordEntries(entries);
            if (parsedEntries.Count == 0)
            {
                error = "Keyword entries are empty";
                return false;
            }

            var keywordEntryType = FindTypeInAssemblies("UnityEditor.ShaderGraph.KeywordEntry");
            if (keywordEntryType == null)
            {
                error = "KeywordEntry type was not found";
                return false;
            }

            var listType = typeof(List<>).MakeGenericType(keywordEntryType);
            var list = Activator.CreateInstance(listType);
            var addMethod = listType.GetMethod("Add");
            var constructor = keywordEntryType.GetConstructor(InstanceFlags, null, new[] { typeof(int), typeof(string), typeof(string) }, null);
            if (constructor == null || addMethod == null)
            {
                error = "KeywordEntry constructor was not found";
                return false;
            }

            for (var i = 0; i < parsedEntries.Count; i++)
            {
                var entry = constructor.Invoke(new object[] { i + 1, parsedEntries[i].displayName, parsedEntries[i].referenceName });
                addMethod.Invoke(list, new[] { entry });
            }

            SetMemberValue(keyword, "entries", list);
            SetMemberValue(keyword, "keywordType", Enum.Parse(FindTypeInAssemblies("UnityEditor.ShaderGraph.KeywordType"), "Enum"));
            return true;
        }

        private static List<(string displayName, string referenceName)> ParseKeywordEntries(string entries)
        {
            var result = new List<(string displayName, string referenceName)>();
            if (string.IsNullOrWhiteSpace(entries))
                return result;

            try
            {
                if (entries.TrimStart().StartsWith("[", StringComparison.Ordinal))
                {
                    var token = JToken.Parse(entries);
                    foreach (var item in token.Children())
                    {
                        if (item.Type == JTokenType.String)
                        {
                            var displayName = item.ToString();
                            result.Add((displayName, SanitizeKeywordReferenceName(displayName)));
                        }
                        else if (item.Type == JTokenType.Object)
                        {
                            var displayName = item["displayName"]?.ToString() ?? item["name"]?.ToString();
                            var referenceName = item["referenceName"]?.ToString();
                            if (!string.IsNullOrWhiteSpace(displayName))
                                result.Add((displayName, string.IsNullOrWhiteSpace(referenceName) ? SanitizeKeywordReferenceName(displayName) : referenceName));
                        }
                    }
                }
                else
                {
                    foreach (var item in entries.Split(','))
                    {
                        var displayName = item.Trim();
                        if (!string.IsNullOrWhiteSpace(displayName))
                            result.Add((displayName, SanitizeKeywordReferenceName(displayName)));
                    }
                }
            }
            catch
            {
                return new List<(string displayName, string referenceName)>();
            }

            return result;
        }

        private static string SanitizeKeywordReferenceName(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return "VALUE";

            var chars = input.Trim().Select(ch => char.IsLetterOrDigit(ch) ? char.ToUpperInvariant(ch) : '_').ToArray();
            return new string(chars);
        }

        private static object FindGraphInput(object graph, string memberName, string displayName, string referenceName)
        {
            var enumerable = GetMemberValue(graph, memberName) as IEnumerable;
            if (enumerable == null)
                return null;

            foreach (var item in enumerable)
            {
                var currentDisplayName = GetMemberValue(item, "displayName")?.ToString();
                var currentReferenceName = GetMemberValue(item, "referenceName")?.ToString();
                if ((!string.IsNullOrWhiteSpace(displayName) && string.Equals(currentDisplayName, displayName, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(referenceName) && string.Equals(currentReferenceName, referenceName, StringComparison.OrdinalIgnoreCase)))
                {
                    return item;
                }
            }

            return null;
        }

        private static List<JObject> ParseMultiJson(string text)
        {
            var result = new List<JObject>();
            var start = -1;
            var depth = 0;
            var inString = false;
            var escape = false;

            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (start < 0)
                {
                    if (char.IsWhiteSpace(ch))
                        continue;
                    if (ch == '{')
                    {
                        start = i;
                        depth = 1;
                        inString = false;
                        escape = false;
                    }
                    continue;
                }

                if (inString)
                {
                    if (escape)
                    {
                        escape = false;
                    }
                    else if (ch == '\\')
                    {
                        escape = true;
                    }
                    else if (ch == '"')
                    {
                        inString = false;
                    }
                    continue;
                }

                if (ch == '"')
                {
                    inString = true;
                    continue;
                }

                if (ch == '{')
                {
                    depth++;
                    continue;
                }

                if (ch != '}')
                    continue;

                depth--;
                if (depth != 0)
                    continue;

                var json = text.Substring(start, i - start + 1);
                result.Add(JObject.Parse(json));
                start = -1;
            }

            return result;
        }

        private static List<string> ExtractReferenceIds(JToken token)
        {
            if (!(token is JArray array))
                return new List<string>();

            return array
                .Select(item => item?["m_Id"]?.ToString())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToList();
        }
    }
}

// Producer:Betsy
