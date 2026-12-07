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
    /// Reflection bridge for the optional Unity Behavior package (com.unity.behavior).
    ///
    /// This package isn't a declared dependency of com.besty.unity-skills, so every type, member, and
    /// method here is resolved by name at runtime, with no compile-time reference to any Unity.Behavior
    /// type. Type lookups are cached; every member lookup does a null check, and reports a structured
    /// API-mismatch error rather than throwing when something is missing.
    ///
    /// The member names below were taken from the com.unity.behavior 1.0.16 source
    /// (needle-mirror/com.unity.behavior); the public parts were cross-checked against the published
    /// Scripting API:
    /// https://docs.unity3d.com/Packages/com.unity.behavior@1.0/api/Unity.Behavior.html
    /// For members that are internal (BehaviorAuthoringGraph, GraphAsset, BlackboardAsset), the source
    /// file they came from is noted in the comment at the candidate list.
    /// </summary>
    internal static class BehaviorReflectionHelper
    {
        public const string PackageId = "com.unity.behavior";
        public const string DocsUrl = "https://docs.unity3d.com/Packages/com.unity.behavior@1.0/manual/index.html";

        private const BindingFlags InstanceFlags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        // ==================================================================================
        // Type resolution (cached)
        // ==================================================================================

        /// <summary>
        /// Short name -> candidate fully-qualified names, probed in order. Multiple candidates are listed
        /// so resolution still works across a namespace migration within the 1.x line.
        /// </summary>
        private static readonly Dictionary<string, string[]> TypeCandidates =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                // Runtime part — public, documented in the Scripting API.
                ["BehaviorGraphAgent"] = new[] { "Unity.Behavior.BehaviorGraphAgent" },
                ["BehaviorGraph"] = new[] { "Unity.Behavior.BehaviorGraph" },
                ["BlackboardReference"] = new[] { "Unity.Behavior.BlackboardReference" },
                ["Blackboard"] = new[] { "Unity.Behavior.Blackboard" },
                ["BlackboardVariable"] = new[] { "Unity.Behavior.BlackboardVariable" },
                ["RuntimeBlackboardAsset"] = new[] { "Unity.Behavior.RuntimeBlackboardAsset" },

                // Editing (authoring) part — internal types, source located under Authoring/Asset/*.cs and
                // Tools/Graph/Asset/*.cs; Assembly.GetType resolves internal types just fine.
                ["BehaviorAuthoringGraph"] = new[] { "Unity.Behavior.BehaviorAuthoringGraph" },
                ["BehaviorBlackboardAuthoringAsset"] = new[] { "Unity.Behavior.BehaviorBlackboardAuthoringAsset" },
                ["GraphAsset"] = new[] { "Unity.Behavior.GraphFramework.GraphAsset" },
                ["BlackboardAsset"] = new[] { "Unity.Behavior.GraphFramework.BlackboardAsset" },

                // Public model types used by authoring assets.
                ["VariableModel"] = new[] { "Unity.Behavior.GraphFramework.VariableModel" },
                ["NodeModel"] = new[] { "Unity.Behavior.GraphFramework.NodeModel" }
            };

        private static readonly Dictionary<string, Type> ResolvedTypes =
            new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        public static Type Resolve(string shortName)
        {
            if (string.IsNullOrEmpty(shortName)) return null;
            if (ResolvedTypes.TryGetValue(shortName, out var cached)) return cached;

            Type found = null;
            if (TypeCandidates.TryGetValue(shortName, out var candidates))
            {
                foreach (var fullName in candidates)
                {
                    found = SkillsCommon.FindTypeByName(fullName);
                    if (found != null) break;
                }
            }

            ResolvedTypes[shortName] = found;
            return found;
        }

        public static Type AgentType => Resolve("BehaviorGraphAgent");
        public static Type GraphType => Resolve("BehaviorGraph");
        public static Type AuthoringGraphType => Resolve("BehaviorAuthoringGraph");
        public static Type BlackboardAssetType => Resolve("BlackboardAsset");
        public static Type BlackboardVariableType => Resolve("BlackboardVariable");
        public static Type VariableModelType => Resolve("VariableModel");

        /// <summary>The package is considered available once both the agent component and runtime graph types resolve.</summary>
        public static bool IsInstalled => AgentType != null && GraphType != null;

        /// <summary>The installed package version; returns null if the package manager has never seen this package.</summary>
        public static string InstalledVersion
        {
            get
            {
                try { return PackageManagerHelper.GetInstalledVersion(PackageId); }
                catch { return null; }
            }
        }

        /// <summary>The structured response every skill returns uniformly when the package is missing.</summary>
        public static object NotInstalled() => new
        {
            error = "Unity Behavior package (com.unity.behavior) is not installed. " +
                    "All behavior_* skills require it.",
            // A code the router does not know was dropped and the message reclassified; name the real one.
            errorCode = "MISSING_PACKAGE",
            package = PackageId,
            suggestedFixes = new object[]
            {
                SkillErrorResponse.AskUserBeforeInstall(),
                new SuggestedFix
                {
                    action = "install_package",
                    skill = "package",
                    args = new { action = "install", packageId = PackageId },
                    reason = "Install Unity Behavior after the user requests it."
                },
                "Or install manually: Window > Package Manager > Unity Registry > Behavior",
                "After installing, wait for the Domain Reload to finish, then call behavior:check to confirm"
            },
            retryStrategy = SkillErrorResponse.RetryInstallAndRetry,
            docs = DocsUrl
        };

        /// <summary>The structured response when the package resolves but its member layout no longer matches this integration.</summary>
        public static object ApiMismatch(string detail) => new
        {
            error = $"Unity Behavior API mismatch: {detail}",
            errorCode = "API_MISMATCH",
            package = PackageId,
            installedVersion = InstalledVersion,
            validatedVersion = "1.0.16",
            suggestedFixes = new[]
            {
                "The installed com.unity.behavior version exposes a different member layout than this integration expects.",
                "Edit the graph in the Behavior editor window instead, or edit the .asset text directly (see the yaml-editing advisory).",
                "Do not retry with different argument shapes — this is a version mismatch, not a bad argument."
            },
            retryStrategy = SkillErrorResponse.Abort,
            docs = DocsUrl
        };

        public static void ClearCache() => ResolvedTypes.Clear();

        // ==================================================================================
        // Member access — every failed lookup returns a structured error, never throws
        // ==================================================================================

        /// <summary>
        /// Looks up candidate names in order and reads the first matching member (properties first, then fields).
        /// Returns false with a descriptive error when none of the candidates exist.
        /// </summary>
        public static bool TryGetMember(object target, out object value, out string error, params string[] names)
        {
            value = null;
            error = null;

            if (target == null)
            {
                error = "target object is null";
                return false;
            }

            var type = target.GetType();
            foreach (var name in names)
            {
                var property = FindProperty(type, name);
                if (property != null && property.CanRead)
                {
                    try
                    {
                        value = property.GetValue(target);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        error = $"{type.Name}.{name} getter threw: {ex.InnerException?.Message ?? ex.Message}";
                        return false;
                    }
                }

                var field = FindField(type, name);
                if (field != null)
                {
                    try
                    {
                        value = field.GetValue(target);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        error = $"{type.Name}.{name} field read threw: {ex.InnerException?.Message ?? ex.Message}";
                        return false;
                    }
                }
            }

            error = $"{type.Name} exposes none of [{string.Join(", ", names)}]";
            return false;
        }

        /// <summary>Reads a member, returning null if it doesn't exist. Used only for descriptive output.</summary>
        public static object GetMemberOrNull(object target, params string[] names)
        {
            return TryGetMember(target, out var value, out _, names) ? value : null;
        }

        public static bool TrySetMember(object target, object value, out string error, params string[] names)
        {
            error = null;

            if (target == null)
            {
                error = "target object is null";
                return false;
            }

            var type = target.GetType();
            foreach (var name in names)
            {
                var property = FindProperty(type, name);
                if (property != null && property.CanWrite)
                {
                    try
                    {
                        property.SetValue(target, value);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        error = $"{type.Name}.{name} setter threw: {ex.InnerException?.Message ?? ex.Message}";
                        return false;
                    }
                }

                var field = FindField(type, name);
                if (field != null)
                {
                    try
                    {
                        field.SetValue(target, value);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        error = $"{type.Name}.{name} field write threw: {ex.InnerException?.Message ?? ex.Message}";
                        return false;
                    }
                }
            }

            error = $"{type.Name} exposes no writable member among [{string.Join(", ", names)}]";
            return false;
        }

        /// <summary>Calls a parameterless or simple-parameter instance method by name; no error if the method doesn't exist.</summary>
        public static bool TryInvoke(object target, string methodName, object[] args, out object result, out string error)
        {
            result = null;
            error = null;

            if (target == null)
            {
                error = "target object is null";
                return false;
            }

            var argCount = args?.Length ?? 0;
            var method = target.GetType()
                .GetMethods(InstanceFlags)
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, methodName, StringComparison.Ordinal) &&
                    !candidate.IsGenericMethodDefinition &&
                    candidate.GetParameters().Length == argCount);

            if (method == null)
            {
                error = $"{target.GetType().Name}.{methodName}({argCount} args) was not found";
                return false;
            }

            try
            {
                result = method.Invoke(target, args ?? Array.Empty<object>());
                return true;
            }
            catch (Exception ex)
            {
                error = $"{target.GetType().Name}.{methodName} threw: {ex.InnerException?.Message ?? ex.Message}";
                return false;
            }
        }

        private static PropertyInfo FindProperty(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var property = current.GetProperty(name, InstanceFlags | BindingFlags.DeclaredOnly);
                if (property != null) return property;
            }
            return null;
        }

        private static FieldInfo FindField(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var field = current.GetField(name, InstanceFlags | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }
            return null;
        }

        // ==================================================================================
        // Asset lookup
        // ==================================================================================

        /// <summary>
        /// Locates behavior graph assets. The primary filter uses the authoring asset type (the main asset
        /// of a "Behavior Graph" .asset file); falls back to the runtime type for cases where the type
        /// index only recognizes the baked sub-asset.
        /// </summary>
        public static string[] FindGraphAssetPaths(string folder)
        {
            var roots = string.IsNullOrWhiteSpace(folder)
                ? new[] { "Assets" }
                : new[] { folder.Replace('\\', '/').TrimEnd('/') };

            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var filter in new[] { "t:BehaviorAuthoringGraph", "t:BehaviorGraph" })
            {
                string[] guids;
                try { guids = AssetDatabase.FindAssets(filter, roots); }
                catch { continue; }

                foreach (var guid in guids)
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (string.IsNullOrEmpty(path) || !seen.Add(path)) continue;
                    paths.Add(path);
                }

                // Once the authoring filter has a hit, it takes priority.
                if (paths.Count > 0) break;
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths.ToArray();
        }

        /// <summary>Loads the authoring graph (main asset) at the given path; explains why if it isn't one.</summary>
        public static bool TryLoadAuthoringGraph(string assetPath, out UnityEngine.Object graph, out object error)
        {
            graph = null;
            error = null;

            var authoringType = AuthoringGraphType;
            if (authoringType == null)
            {
                error = ApiMismatch("type Unity.Behavior.BehaviorAuthoringGraph was not found");
                return false;
            }

            if (!SkillsCommon.PathExists(assetPath))
            {
                error = new { error = $"Asset not found: {assetPath}" };
                return false;
            }

            var main = AssetDatabase.LoadMainAssetAtPath(assetPath);
            if (main != null && authoringType.IsInstanceOfType(main))
            {
                graph = main;
                return true;
            }

            var nested = AssetDatabase.LoadAllAssetsAtPath(assetPath)
                .FirstOrDefault(asset => asset != null && authoringType.IsInstanceOfType(asset));
            if (nested != null)
            {
                graph = nested;
                return true;
            }

            error = new
            {
                error = $"Not a Behavior Graph asset: {assetPath}",
                suggestedFixes = new[] { "Call behavior:list_graphs to see the behavior graph assets in this project." }
            };
            return false;
        }

        /// <summary>
        /// Gets the baked runtime BehaviorGraph stored as a sub-asset inside the behavior graph file.
        /// BehaviorGraphAgent.Graph needs this type, not the authoring asset.
        /// </summary>
        public static bool TryLoadRuntimeGraph(string assetPath, out UnityEngine.Object runtimeGraph, out object error)
        {
            runtimeGraph = null;
            error = null;

            var graphType = GraphType;
            if (graphType == null)
            {
                error = ApiMismatch("type Unity.Behavior.BehaviorGraph was not found");
                return false;
            }

            var candidate = AssetDatabase.LoadAllAssetsAtPath(assetPath)
                .FirstOrDefault(asset => asset != null && graphType.IsInstanceOfType(asset));

            if (candidate == null)
            {
                error = new
                {
                    error = $"No baked BehaviorGraph sub-asset inside {assetPath}. " +
                            "The authoring graph has never been compiled.",
                    errorCode = "RUNTIME_GRAPH_MISSING",
                    suggestedFixes = new[]
                    {
                        "Open the graph once in the Behavior editor window so Unity bakes the runtime graph.",
                        "Or reimport the asset (asset_import:reimport) and retry."
                    }
                };
                return false;
            }

            runtimeGraph = candidate;
            return true;
        }

        /// <summary>Gets the authoring blackboard asset holding the design-time variable list.</summary>
        public static bool TryGetAuthoringBlackboard(UnityEngine.Object authoringGraph, out object blackboard, out object error)
        {
            blackboard = null;
            error = null;

            // GraphAsset.Blackboard is a public field (Tools/Graph/Asset/GraphAsset.cs);
            // MainBlackboardAuthoringAsset is the accessor at the BehaviorAuthoringGraph layer.
            if (!TryGetMember(authoringGraph, out var value, out var memberError, "Blackboard", "MainBlackboardAuthoringAsset"))
            {
                error = ApiMismatch(memberError);
                return false;
            }

            // Unity's overloaded == also recognizes destroyed / reference-lost assets.
            var isMissing = value == null || (value is UnityEngine.Object unityObject && unityObject == null);
            if (isMissing)
            {
                error = new
                {
                    error = $"Behavior graph '{authoringGraph.name}' has no blackboard asset yet.",
                    suggestedFixes = new[] { "Open the graph once in the Behavior editor window, then retry." }
                };
                return false;
            }

            blackboard = value;
            return true;
        }

        /// <summary>Enumerates the authoring VariableModel entries in a BlackboardAsset.</summary>
        public static bool TryGetAuthoringVariables(object blackboardAsset, out IList variables, out object error)
        {
            variables = null;
            error = null;

            // BlackboardAsset.Variables is typed List<VariableModel> (Tools/Graph/Asset/BlackboardAsset.cs).
            if (!TryGetMember(blackboardAsset, out var value, out var memberError, "Variables"))
            {
                error = ApiMismatch(memberError);
                return false;
            }

            variables = value as IList;
            if (variables == null)
            {
                error = ApiMismatch("BlackboardAsset.Variables is not an indexable list");
                return false;
            }

            return true;
        }

        /// <summary>Enumerates the runtime BlackboardVariable entries reachable from a BehaviorGraph.</summary>
        public static IList GetRuntimeVariables(object behaviorGraph)
        {
            if (behaviorGraph == null) return null;

            var reference = GetMemberOrNull(behaviorGraph, "BlackboardReference");
            if (reference == null) return null;

            var blackboard = GetMemberOrNull(reference, "Blackboard");
            if (blackboard == null) return null;

            return GetMemberOrNull(blackboard, "Variables") as IList;
        }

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
    public static class BehaviorSkills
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
