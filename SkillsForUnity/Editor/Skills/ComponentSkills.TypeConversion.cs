using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    public static partial class ComponentSkills
    {
        #region Type Finding (Enhanced for Third-Party)

        /// <summary>
        /// Searches broadly across namespaces for a component type, so it can hit common plugins like Cinemachine and TextMeshPro.
        /// </summary>
        public static Type FindComponentType(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            if (_typeCache.TryGetValue(name, out var cached))
                return cached;

            Type result = null;

            // 1. First try it as-is as a fully-qualified name.
            result = Type.GetType(name);
            if (result != null && typeof(Component).IsAssignableFrom(result))
            {
                CacheType(name, result);
                return result;
            }

            // 2. Extract the simple class name.
            var simpleName = name.Contains(".") ? name.Substring(name.LastIndexOf('.') + 1) : name;

            // 3. Try prefixing common namespaces.
            foreach (var ns in ExtendedNamespaces)
            {
                result = TryGetTypeFromAssemblies(ns + simpleName);
                if (result != null && typeof(Component).IsAssignableFrom(result))
                {
                    CacheType(name, result);
                    return result;
                }
            }

            // 4. Fallback: scan all loaded assemblies by simple name (slowest, but broadest coverage).
            result = SkillsCommon.GetAllLoadedTypes()
                .FirstOrDefault(t =>
                    (t.Name.Equals(simpleName, StringComparison.OrdinalIgnoreCase) ||
                     t.FullName == name) &&
                    typeof(Component).IsAssignableFrom(t));

            if (result != null)
                CacheType(name, result);

            return result;
        }

        private static void CacheType(string name, Type type)
        {
            if (_typeCache.Count > 5000) _typeCache.Clear();
            _typeCache[name] = type;
        }

        private static Type TryGetTypeFromAssemblies(string fullName)
        {
            // Only search these common assemblies, to avoid a full scan.
            var assemblyNames = new[]
            {
                "UnityEngine",
                "UnityEngine.UI",
                "UnityEngine.CoreModule",
                "Unity.TextMeshPro",
                "Unity.Cinemachine",
                "Cinemachine",
                "Unity.InputSystem",
                "Unity.RenderPipelines.Universal.Runtime",
                "Unity.RenderPipelines.HighDefinition.Runtime"
            };

            foreach (var asmName in assemblyNames)
            {
                try
                {
                    var type = Type.GetType($"{fullName}, {asmName}");
                    if (type != null) return type;
                }
                catch { /* Type not in this assembly — expected during package detection */ }
            }
            return null;
        }

        internal static string[] GetSimilarTypes(string searchTerm)
        {
            var simpleName = searchTerm.Contains(".") ? searchTerm.Substring(searchTerm.LastIndexOf('.') + 1) : searchTerm;

            return SkillsCommon.GetAllLoadedTypes()
                .Where(t => typeof(Component).IsAssignableFrom(t) &&
                           t.Name.IndexOf(simpleName, StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(10)
                .Select(t => t.FullName)
                .ToArray();
        }

        /// <summary>
        /// SEMANTIC_INVALID for a component type name no loaded Component matches, in the shape gameobject:find uses
        /// for its component filter. A dotted parameter (queryJson.componentType) is a key inside a JSON argument, so
        /// its closest type goes into the reason rather than args.
        /// </summary>
        internal static object UnknownComponentTypeError(string componentType, string parameter)
        {
            var similarTypes = GetSimilarTypes(componentType);
            var fixes = new List<object>();
            if (similarTypes.Length > 0)
            {
                if (parameter.Contains("."))
                    fixes.Add(new { action = "fix_param", reason = $"Closest loaded component type: '{similarTypes[0]}'." });
                else
                    fixes.Add(new { action = "fix_param", args = new Dictionary<string, object> { [parameter] = similarTypes[0] }, reason = "Closest loaded component type." });
            }
            fixes.Add(new { action = "fix_param", skill = "script", args = new { action = "analyze" }, reason = "A script class can only be used as a filter after it compiles." });

            return new
            {
                error = $"Invalid value '{componentType}' for parameter '{parameter}': no loaded Component type has that name.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                parameter,
                similarTypes,
                suggestedFixes = fixes.ToArray()
            };
        }

        private static bool AllowMultiple(Type type)
        {
            try { return type.GetCustomAttributes(typeof(DisallowMultipleComponent), true).Length == 0; }
            catch { return true; }
        }

        /// <summary>
        /// Components on <paramref name="go"/> whose RequireComponent would be left unmet by removing
        /// <paramref name="toRemove"/>: a requirement is met by any remaining component assignable to it, so removing
        /// one of two BoxColliders is allowed, and a requirement on a base type (Collider) counts every subclass.
        /// <paramref name="alreadyRemoved"/> are treated as gone (earlier items of the same batch).
        /// </summary>
        internal static string[] FindBlockingDependents(GameObject go, IReadOnlyCollection<Component> toRemove,
            IEnumerable<Component> alreadyRemoved = null)
        {
            if (go == null || toRemove == null || toRemove.Count == 0)
                return new string[0];

            var removing = new HashSet<Component>(toRemove.Where(c => c != null));
            var gone = alreadyRemoved != null ? new HashSet<Component>(alreadyRemoved.Where(c => c != null)) : new HashSet<Component>();
            var remaining = go.GetComponents<Component>()
                .Where(c => c != null && !removing.Contains(c) && !gone.Contains(c))
                .ToArray();

            var blockers = new List<string>();
            foreach (var dependent in remaining)
            {
                RequireComponent[] requirements;
                try
                {
                    requirements = dependent.GetType().GetCustomAttributes(typeof(RequireComponent), true).OfType<RequireComponent>().ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (var requirement in requirements)
                {
                    foreach (var required in new[] { requirement.m_Type0, requirement.m_Type1, requirement.m_Type2 })
                    {
                        if (required == null ||
                            !removing.Any(c => required.IsAssignableFrom(c.GetType())) ||
                            remaining.Any(c => required.IsAssignableFrom(c.GetType())))
                            continue;
                        blockers.Add(dependent.GetType().Name);
                    }
                }
            }
            return blockers.Distinct().ToArray();
        }

        #endregion

        #region Value Conversion (Enhanced)

        /// <summary>
        /// Converts a string value to the target type, covering primitive types, common Unity structs, enums, and AnimationCurve.
        /// </summary>
        internal static object ConvertValue(string value, Type targetType)
        {
            if (value == null || value.Equals("null", StringComparison.OrdinalIgnoreCase))
                return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;

            if (targetType == typeof(string)) return value;
            if (targetType == typeof(int)) return int.Parse(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(float)) return float.Parse(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(double)) return double.Parse(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(bool)) return ParseBool(value);
            if (targetType == typeof(long)) return long.Parse(value, CultureInfo.InvariantCulture);

            if (targetType == typeof(Vector2)) return ParseVector2(value);
            if (targetType == typeof(Vector3)) return ParseVector3(value);
            if (targetType == typeof(Vector4)) return ParseVector4(value);
            if (targetType == typeof(Vector2Int)) return ParseVector2Int(value);
            if (targetType == typeof(Vector3Int)) return ParseVector3Int(value);

            if (targetType == typeof(Quaternion)) return ParseQuaternion(value);
            if (targetType == typeof(Color)) return ParseColor(value);
            if (targetType == typeof(Color32)) return ParseColor32(value);
            if (targetType == typeof(Rect)) return ParseRect(value);
            if (targetType == typeof(Bounds)) return ParseBounds(value);
            if (targetType == typeof(LayerMask)) return ParseLayerMask(value);

            if (targetType.IsEnum)
                return Enum.Parse(targetType, value, true);

            if (targetType == typeof(AnimationCurve))
                return ParseAnimationCurve(value);

            return Convert.ChangeType(value, targetType);
        }

        private static bool ParseBool(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;
            if (SkillParamUtil.TryParseBoolText(value, out var parsed))
                return parsed;
            throw new PropertyValueException($"Invalid value '{value}' for a Boolean member. Valid values: true, false, 1, 0, yes, no, on, off.");
        }

        private static Vector2 ParseVector2(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                var json = ParseJsonObjectFloats(value, new[] { "x", "y" }, new float[] { 0, 0 }, requiredKeyCount: 2);
                return new Vector2(json[0], json[1]);
            }
            var parts = ParseFloatArray(value, 2);
            return new Vector2(parts[0], parts[1]);
        }

        private static Vector3 ParseVector3(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                var json = ParseJsonObjectFloats(value, new[] { "x", "y", "z" }, new float[] { 0, 0, 0 }, requiredKeyCount: 3);
                return new Vector3(json[0], json[1], json[2]);
            }
            var parts = ParseFloatArray(value, 3);
            return new Vector3(parts[0], parts[1], parts[2]);
        }

        private static Vector4 ParseVector4(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                var json = ParseJsonObjectFloats(value, new[] { "x", "y", "z", "w" }, new float[] { 0, 0, 0, 0 }, requiredKeyCount: 4);
                return new Vector4(json[0], json[1], json[2], json[3]);
            }
            var parts = ParseFloatArray(value, 4);
            return new Vector4(parts[0], parts[1], parts[2], parts[3]);
        }

        private static Vector2Int ParseVector2Int(string value)
        {
            var parts = ParseIntArray(value, 2);
            return new Vector2Int(parts[0], parts[1]);
        }

        private static Vector3Int ParseVector3Int(string value)
        {
            var parts = ParseIntArray(value, 3);
            return new Vector3Int(parts[0], parts[1], parts[2]);
        }

        private static Quaternion ParseQuaternion(string value)
        {
            var parts = ParseFloatArray(value, -1);
            if (parts.Length == 3)
                return Quaternion.Euler(parts[0], parts[1], parts[2]);
            if (parts.Length == 4)
                return new Quaternion(parts[0], parts[1], parts[2], parts[3]);
            throw new ArgumentException("Quaternion requires 3 (euler) or 4 (xyzw) values");
        }

        private static Color ParseColor(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                var json = ParseJsonObjectFloats(value, new[] { "r", "g", "b", "a" }, new float[] { 0, 0, 0, 1 }, requiredKeyCount: 3);
                return new Color(json[0], json[1], json[2], json[3]);
            }

            if (value.StartsWith("#"))
            {
                if (ColorUtility.TryParseHtmlString(value, out var color))
                    return color;
            }

            var namedColor = GetNamedColor(value);
            if (namedColor.HasValue)
                return namedColor.Value;

            var parts = ParseFloatArray(value, -1);
            if (parts.Length == 3)
                return new Color(parts[0], parts[1], parts[2], 1);
            if (parts.Length == 4)
                return new Color(parts[0], parts[1], parts[2], parts[3]);
            throw new ArgumentException("Color requires 3-4 float values (0-1) or hex string (#RRGGBB)");
        }

        private static Color32 ParseColor32(string value)
        {
            var color = ParseColor(value);
            return color;
        }

        private static Color? GetNamedColor(string name)
        {
            switch (name.ToLower().Trim())
            {
                case "red": return Color.red;
                case "green": return Color.green;
                case "blue": return Color.blue;
                case "white": return Color.white;
                case "black": return Color.black;
                case "yellow": return Color.yellow;
                case "cyan": return Color.cyan;
                case "magenta": return Color.magenta;
                case "gray": case "grey": return Color.gray;
                case "clear": return Color.clear;
                default: return null;
            }
        }

        private static Rect ParseRect(string value)
        {
            var parts = ParseFloatArray(value, 4);
            return new Rect(parts[0], parts[1], parts[2], parts[3]);
        }

        private static Bounds ParseBounds(string value)
        {
            var parts = ParseFloatArray(value, 6);
            return new Bounds(
                new Vector3(parts[0], parts[1], parts[2]),
                new Vector3(parts[3], parts[4], parts[5]));
        }

        private static LayerMask ParseLayerMask(string value)
        {
            int layer = LayerMask.NameToLayer(value);
            if (layer != -1)
                return 1 << layer;
            if (int.TryParse(value, out var mask))
                return mask;
            throw new ArgumentException($"Invalid layer: {value}");
        }

        private static AnimationCurve ParseAnimationCurve(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                if (!SerializedPropertySkillUtility.TryParseAnimationCurveJson(value, out var curve, out var error))
                    throw new PropertyValueException($"Invalid value '{value}' for an AnimationCurve member: {error}");
                return curve;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "linear": return AnimationCurve.Linear(0, 0, 1, 1);
                case "easein": return new AnimationCurve(new Keyframe(0, 0, 0, 0), new Keyframe(1, 1, 2, 0));
                case "easeout": return new AnimationCurve(new Keyframe(0, 0, 0, 2), new Keyframe(1, 1, 0, 0));
                case "easeinout": return AnimationCurve.EaseInOut(0, 0, 1, 1);
                case "constant": return AnimationCurve.Constant(0, 1, 1);
                default:
                    throw new PropertyValueException($"Invalid value '{value}' for an AnimationCurve member. Valid values: linear, easeIn, easeOut, easeInOut, constant, or a JSON curve {{\"keys\":[{{\"time\":0,\"value\":0}},...]}}.");
            }
        }

        private sealed class PropertyValueException : Exception
        {
            public PropertyValueException(string message) : base(message) { }
        }

        private static float[] ParseJsonObjectFloats(string value, string[] keys, float[] defaults, int requiredKeyCount)
        {
            JObject obj;
            try
            {
                obj = JObject.Parse(value);
            }
            catch (JsonException ex)
            {
                throw new PropertyValueException(
                    $"Invalid JSON object '{value}': {ex.Message}. Expected {{{string.Join(", ", keys.Select(k => $"\"{k}\": <number>"))}}}.");
            }

            var result = (float[])defaults.Clone();
            var supplied = new bool[keys.Length];

            foreach (var property in obj.Properties())
            {
                int index = Array.FindIndex(keys,
                    k => string.Equals(k, property.Name, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                    throw new PropertyValueException(
                        $"Invalid key '{property.Name}'. Expected only: {string.Join(", ", keys)}.");

                if (property.Value == null || property.Value.Type == JTokenType.Null)
                    continue;

                try
                {
                    result[index] = property.Value.Value<float>();
                }
                catch (Exception ex)
                {
                    throw new PropertyValueException(
                        $"Invalid value for key '{property.Name}': " +
                        $"{property.Value.ToString(Formatting.None)} is not a number ({ex.Message}).");
                }
                supplied[index] = true;
            }

            var missing = new List<string>();
            for (int i = 0; i < requiredKeyCount && i < keys.Length; i++)
            {
                if (!supplied[i]) missing.Add(keys[i]);
            }

            if (missing.Count > 0)
            {
                var required = string.Join(", ", keys.Take(requiredKeyCount));
                var optional = requiredKeyCount < keys.Length
                    ? $" Optional: {string.Join(", ", keys.Skip(requiredKeyCount))}."
                    : string.Empty;
                throw new PropertyValueException(
                    $"Invalid value '{value}': missing required key(s) {string.Join(", ", missing)}. " +
                    $"All of these are required: {required}.{optional}");
            }

            return result;
        }

        private static float[] ParseFloatArray(string value, int expectedCount)
        {
            value = value.Trim('(', ')', '[', ']', '{', '}');
            var parts = value.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);

            if (expectedCount > 0 && parts.Length != expectedCount)
                throw new ArgumentException($"Expected {expectedCount} values, got {parts.Length}");

            return parts.Select(p => float.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
        }

        private static int[] ParseIntArray(string value, int expectedCount)
        {
            value = value.Trim('(', ')', '[', ']', '{', '}');
            var parts = value.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);

            if (expectedCount > 0 && parts.Length != expectedCount)
                throw new ArgumentException($"Expected {expectedCount} values, got {parts.Length}");

            return parts.Select(p => int.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
        }

        #endregion
    }
}

// Producer:Betsy
