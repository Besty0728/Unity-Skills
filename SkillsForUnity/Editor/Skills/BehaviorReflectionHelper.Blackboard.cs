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
    internal static partial class BehaviorReflectionHelper
    {
        // ==================================================================================
        // Description helpers
        // ==================================================================================

        /// <summary>Describes an authoring VariableModel (name / type / default value / flags).</summary>
        public static object DescribeAuthoringVariable(object variableModel)
        {
            if (variableModel == null) return null;

            var type = GetMemberOrNull(variableModel, "Type") as Type;
            return new
            {
                name = GetMemberOrNull(variableModel, "Name")?.ToString(),
                id = GetMemberOrNull(variableModel, "ID")?.ToString(),
                type = type?.Name,
                typeFullName = type?.FullName,
                value = RenderPipelineSkillsCommon.ToSerializableValue(GetMemberOrNull(variableModel, "ObjectValue")),
                isShared = GetMemberOrNull(variableModel, "IsShared") as bool?,
                isExposed = GetMemberOrNull(variableModel, "IsExposed") as bool?,
                source = "authoring"
            };
        }

        /// <summary>Describes a runtime BlackboardVariable (name / type / current value).</summary>
        public static object DescribeRuntimeVariable(object blackboardVariable, string source)
        {
            if (blackboardVariable == null) return null;

            var type = GetMemberOrNull(blackboardVariable, "Type") as Type;
            return new
            {
                name = GetMemberOrNull(blackboardVariable, "Name")?.ToString(),
                id = GetMemberOrNull(blackboardVariable, "GUID")?.ToString(),
                type = type?.Name,
                typeFullName = type?.FullName,
                value = RenderPipelineSkillsCommon.ToSerializableValue(GetMemberOrNull(blackboardVariable, "ObjectValue")),
                source
            };
        }

        /// <summary>Resolves the CLR type declared for a given variable name: checks the override first, then the graph's blackboard.</summary>
        public static Type FindVariableType(IEnumerable candidates, string variableName)
        {
            if (candidates == null || string.IsNullOrEmpty(variableName)) return null;

            foreach (var candidate in candidates)
            {
                if (candidate == null) continue;
                var name = GetMemberOrNull(candidate, "Name")?.ToString();
                if (!string.Equals(name, variableName, StringComparison.Ordinal)) continue;
                return GetMemberOrNull(candidate, "Type") as Type;
            }

            return null;
        }

        public static string[] ListVariableNames(IEnumerable candidates)
        {
            if (candidates == null) return Array.Empty<string>();

            return candidates
                .Cast<object>()
                .Where(candidate => candidate != null)
                .Select(candidate => GetMemberOrNull(candidate, "Name")?.ToString())
                .Where(name => !string.IsNullOrEmpty(name))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        // ==================================================================================
        // Value conversion — covers the blackboard types an agent actually drives at runtime
        // ==================================================================================

        public static bool TryConvertValue(object raw, Type targetType, out object converted, out string error)
        {
            converted = null;
            error = null;

            if (targetType == null)
            {
                error = "target variable type is unknown";
                return false;
            }

            if (raw is JToken nullToken && nullToken.Type == JTokenType.Null) raw = null;

            if (raw == null)
            {
                if (targetType.IsValueType)
                {
                    error = $"null cannot be assigned to value type {targetType.Name}";
                    return false;
                }
                converted = null;
                return true;
            }

            if (targetType.IsInstanceOfType(raw))
            {
                converted = raw;
                return true;
            }

            try
            {
                if (targetType == typeof(string))
                {
                    converted = raw is JToken stringToken ? stringToken.ToString() : raw.ToString();
                    return true;
                }

                if (targetType.IsEnum)
                    return TryConvertEnum(raw, targetType, out converted, out error);

                if (targetType == typeof(Vector2) || targetType == typeof(Vector3) ||
                    targetType == typeof(Vector4) || targetType == typeof(Color) ||
                    targetType == typeof(Quaternion) ||
                    targetType == typeof(Vector2Int) || targetType == typeof(Vector3Int))
                    return TryConvertVectorLike(raw, targetType, out converted, out error);

                if (typeof(UnityEngine.Object).IsAssignableFrom(targetType))
                    return TryConvertUnityObject(raw, targetType, out converted, out error);

                var plain = raw is JValue jsonValue ? jsonValue.Value : raw;
                if (plain == null)
                {
                    converted = null;
                    return !targetType.IsValueType;
                }

                if (targetType == typeof(bool) && plain is string boolText)
                {
                    if (!bool.TryParse(boolText.Trim(), out var parsedBool))
                    {
                        error = $"'{boolText}' is not a boolean";
                        return false;
                    }
                    converted = parsedBool;
                    return true;
                }

                converted = Convert.ChangeType(plain, targetType, CultureInfo.InvariantCulture);
                return true;
            }
            catch (Exception ex)
            {
                error = $"cannot convert value to {targetType.Name}: {ex.Message}";
                return false;
            }
        }

        private static bool TryConvertEnum(object raw, Type enumType, out object converted, out string error)
        {
            converted = null;
            error = null;

            var text = raw is JToken token ? token.ToString() : raw.ToString();
            try
            {
                converted = Enum.Parse(enumType, text, ignoreCase: true);
                return true;
            }
            catch
            {
                error = $"'{text}' is not a valid {enumType.Name}. Valid values: {string.Join(", ", Enum.GetNames(enumType))}";
                return false;
            }
        }

        private static bool TryConvertVectorLike(object raw, Type targetType, out object converted, out string error)
        {
            converted = null;

            if (!TryReadComponents(raw, out var parts, out error))
                return false;

            float At(int index, float fallback = 0f) => index < parts.Length ? parts[index] : fallback;

            if (targetType == typeof(Vector2)) { converted = new Vector2(At(0), At(1)); return true; }
            if (targetType == typeof(Vector3)) { converted = new Vector3(At(0), At(1), At(2)); return true; }
            if (targetType == typeof(Vector4)) { converted = new Vector4(At(0), At(1), At(2), At(3)); return true; }
            if (targetType == typeof(Quaternion)) { converted = new Quaternion(At(0), At(1), At(2), At(3, 1f)); return true; }
            if (targetType == typeof(Color)) { converted = new Color(At(0), At(1), At(2), At(3, 1f)); return true; }
            if (targetType == typeof(Vector2Int)) { converted = new Vector2Int((int)At(0), (int)At(1)); return true; }
            if (targetType == typeof(Vector3Int)) { converted = new Vector3Int((int)At(0), (int)At(1), (int)At(2)); return true; }

            error = $"unsupported vector-like target type {targetType.Name}";
            return false;
        }

        /// <summary>Accepts [1,2,3], {"x":1,"y":2}, {"r":1,"g":0}, "1,2,3", or a bare number.</summary>
        private static bool TryReadComponents(object raw, out float[] parts, out string error)
        {
            parts = Array.Empty<float>();
            error = null;

            if (raw is JArray array)
            {
                parts = array.Select(item => item.ToObject<float>()).ToArray();
                return true;
            }

            if (raw is JObject obj)
            {
                var keySets = new[] { new[] { "x", "y", "z", "w" }, new[] { "r", "g", "b", "a" } };
                foreach (var keys in keySets)
                {
                    var values = new List<float>();
                    foreach (var key in keys)
                    {
                        var token = obj[key];
                        if (token == null) break;
                        values.Add(token.ToObject<float>());
                    }
                    if (values.Count > 0)
                    {
                        parts = values.ToArray();
                        return true;
                    }
                }

                error = "object value needs x/y/z/w or r/g/b/a members";
                return false;
            }

            var text = raw is JValue jsonValue ? jsonValue.Value?.ToString() : raw?.ToString();
            if (string.IsNullOrWhiteSpace(text))
            {
                error = "value is empty";
                return false;
            }

            if (text.StartsWith("#", StringComparison.Ordinal))
            {
                if (!ColorUtility.TryParseHtmlString(text, out var htmlColor))
                {
                    error = $"'{text}' is not a valid html color";
                    return false;
                }
                parts = new[] { htmlColor.r, htmlColor.g, htmlColor.b, htmlColor.a };
                return true;
            }

            var tokens = text.Trim('(', ')', '[', ']')
                .Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var numbers = new List<float>();
            foreach (var candidate in tokens)
            {
                if (!float.TryParse(candidate, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                {
                    error = $"'{candidate}' is not a number";
                    return false;
                }
                numbers.Add(number);
            }

            if (numbers.Count == 0)
            {
                error = $"'{text}' contains no numbers";
                return false;
            }

            parts = numbers.ToArray();
            return true;
        }

        /// <summary>Resolves a UnityEngine.Object-typed variable by asset path, Hierarchy path, or scene object name.</summary>
        private static bool TryConvertUnityObject(object raw, Type targetType, out object converted, out string error)
        {
            converted = null;
            error = null;

            var text = raw is JToken token ? token.ToString() : raw.ToString();
            if (string.IsNullOrWhiteSpace(text))
            {
                converted = null;
                return true;
            }

            if (text.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                var asset = AssetDatabase.LoadAssetAtPath(text, targetType);
                if (asset != null)
                {
                    converted = asset;
                    return true;
                }

                if (typeof(Component).IsAssignableFrom(targetType))
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(text);
                    var component = prefab != null ? prefab.GetComponent(targetType) : null;
                    if (component != null)
                    {
                        converted = component;
                        return true;
                    }
                }

                error = $"no {targetType.Name} asset at path '{text}'";
                return false;
            }

            if (typeof(GameObject) == targetType || typeof(Component).IsAssignableFrom(targetType))
            {
                var go = GameObjectFinder.Find(text, 0, text);
                if (go == null)
                {
                    error = $"scene GameObject '{text}' was not found";
                    return false;
                }

                if (typeof(GameObject) == targetType)
                {
                    converted = go;
                    return true;
                }

                var component = go.GetComponent(targetType);
                if (component == null)
                {
                    error = $"GameObject '{go.name}' has no {targetType.Name} component";
                    return false;
                }

                converted = component;
                return true;
            }

            error = $"cannot resolve a {targetType.Name} from '{text}'. Pass an Assets/ path.";
            return false;
        }
    }
}

// Producer:Betsy
