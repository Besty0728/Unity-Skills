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
    /// (needle-mirror/com.unity.behavior); the public parts were cross-checked against the published
    /// Scripting API:
    /// https://docs.unity3d.com/Packages/com.unity.behavior@1.0/api/Unity.Behavior.html
    /// For members that are internal (BehaviorAuthoringGraph, GraphAsset, BlackboardAsset), the source
    /// file they came from is noted in the comment at the candidate list.
    /// </summary>
    internal static partial class BehaviorReflectionHelper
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

    }
}

// Producer:Betsy
