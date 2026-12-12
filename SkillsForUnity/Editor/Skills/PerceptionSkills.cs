using UnityEngine;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditorInternal;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Scene Query &amp; Perception skill (<c>scene_query</c>): 16 read-only query, inspection,
    /// health, contract, stack detection (with AdvisoryRouter), spatial, SQL-style component property,
    /// material, and script API analysis actions. Also hosts static scene report/dependency/diff helpers
    /// delegated by <c>scene</c>.
    /// </summary>
    public static partial class PerceptionSkills
    {
        private static readonly string[] ValidQueryActions =
        {
            "find", "spatial", "sql", "analyze", "summarize", "context",
            "health_check", "hotspots", "performance_hints", "tag_layer_stats",
            "stack_detect", "describe_hierarchy", "component_stats",
            "contract_validate", "materials", "script_analyze"
        };

        [UnitySkill("scene_query",
            "Read-only scene perception, search, diagnostics, and project stack detection via action (find, spatial, sql, analyze, summarize, context, health_check, hotspots, performance_hints, tag_layer_stats, stack_detect, describe_hierarchy, component_stats, contract_validate, materials, script_analyze).",
            Category = SkillCategory.Perception,
            Operation = SkillOperation.Query | SkillOperation.Analyze,
            Tags = new[] { "scene", "query", "perception", "analyze", "health", "spatial", "stack", "advisory", "hierarchy", "diagnostics" },
            Outputs = new[] { "sceneName" },
            ReadOnly = true,
            Mode = SkillMode.SemiAuto,
            RiskLevel = "low")]
        [SkillAction("find",
            "Search scene GameObjects by case-insensitive name substring, tag, or component type.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "namePattern", "tag", "componentType", "limit" },
            Outputs = new[] { "count", "totalMatched", "truncated", "objects" })]
        [SkillAction("spatial",
            "Find scene objects within a radius of (x, y, z) or near another object, optionally filtered by component (set usePhysics=true for Physics.OverlapSphere collider query).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "x", "y", "z", "radius", "nearObject", "componentFilter", "maxResults", "limit", "usePhysics" },
            Outputs = new[] { "center", "radius", "totalFound", "count", "results" })]
        [SkillAction("sql",
            "Query active scene objects by component property comparison (componentName, propertyName, op: ==/!=/>/</>=/<=/contains, value).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "componentName", "propertyName", "op", "value", "limit", "query" },
            RequiredParams = new[] { "componentName", "propertyName" },
            RequiresInput = new[] { "componentName", "propertyName" },
            Outputs = new[] { "count", "query", "results" })]
        [SkillAction("analyze",
            "Analyze the active scene and project context in one pass (summary, component stats, health findings, contract validation, stack detection, recommendations, suggestedNextSkills).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "topComponentsLimit", "issueLimit", "deepHierarchyThreshold", "largeChildCountThreshold" },
            Outputs = new[] { "summary", "stats", "findings", "recommendations", "suggestedNextSkills" })]
        [SkillAction("summarize",
            "Get a structured summary of the active scene (object counts, component stats, hierarchy depth).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "includeComponentStats", "topComponentsLimit" },
            Outputs = new[] { "sceneName", "scenePath", "stats", "topComponents" })]
        [SkillAction("context",
            "Generate a comprehensive scene snapshot for AI coding assistance (hierarchy, components, script fields, references, UI layout, optional code dependencies).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "maxDepth", "maxObjects", "rootPath", "includeValues", "includeReferences", "includeCodeDeps" },
            Outputs = new[] { "sceneName", "totalObjects", "exportedObjects", "objects", "references", "codeDependencies" })]
        [SkillAction("health_check",
            "Run a read-only scene health report: missing scripts, missing references, duplicate names, empty nodes, deep hierarchy, and missing infrastructure.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "issueLimit", "deepHierarchyThreshold", "largeChildCountThreshold" },
            Outputs = new[] { "sceneName", "summary", "findings", "hotspots", "suggestedNextSkills" })]
        [SkillAction("hotspots",
            "Find deep hierarchies, large child groups, duplicate-name clusters, and empty-node hotspots in the current scene.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "deepHierarchyThreshold", "largeChildCountThreshold", "maxResults" },
            Outputs = new[] { "sceneName", "hotspotCount", "hotspots" })]
        [SkillAction("performance_hints",
            "Diagnose scene performance issues (shadow lights, non-static renderers, high-poly meshes without LOD, duplicate materials, particle counts) with prioritized suggestions.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            Outputs = new[] { "hintCount", "hints" })]
        [SkillAction("tag_layer_stats",
            "Get Tag and Layer usage statistics and highlight untagged objects or unused defined layers.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            Outputs = new[] { "totalObjects", "untaggedCount", "tags", "layers", "emptyDefinedLayers" })]
        [SkillAction("stack_detect",
            "Detect render pipeline, UI route, input system, installed optional packages, active design docs (AdvisoryRouter), and project folder conventions.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            Outputs = new[] { "unityVersion", "renderPipeline", "ui", "input", "packages", "installedOptionalPackages", "activeDesignDocs", "projectProfile" })]
        [SkillAction("describe_hierarchy",
            "Get a compact human-readable text tree of the active scene hierarchy.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "maxDepth", "includeInactive", "maxItemsPerLevel" },
            Outputs = new[] { "sceneName", "hierarchy", "totalObjectsShown" })]
        [SkillAction("component_stats",
            "Get detailed scene component statistics and key infrastructure counts.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "topComponentsLimit" },
            Outputs = new[] { "sceneName", "stats", "keyFacilities", "topComponents" })]
        [SkillAction("contract_validate",
            "Validate default or custom scene conventions (required root GameObjects, UI EventSystem, tags, and layers).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "requiredRootsJson", "requiredTagsJson", "requiredLayersJson", "requireEventSystemForUi" },
            Outputs = new[] { "sceneName", "summary", "findings", "checkedRoots" })]
        [SkillAction("materials",
            "Get an overview of all materials and shaders used in the current scene.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "includeProperties" },
            Outputs = new[] { "totalMaterials", "totalShaders", "shaders" })]
        [SkillAction("script_analyze",
            "Analyze a loaded C# script type's public/private fields, properties, methods, and Unity lifecycle callbacks.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "scriptName", "includePrivate" },
            RequiredParams = new[] { "scriptName" },
            RequiresInput = new[] { "scriptName" },
            Outputs = new[] { "script", "fullName", "kind", "fields", "properties", "methods", "unityCallbacks" })]
        public static object SceneQuery(
            [SkillParam("Action: find, spatial, sql, analyze, summarize, context, health_check, hotspots, performance_hints, tag_layer_stats, stack_detect, describe_hierarchy, component_stats, contract_validate, materials, or script_analyze.")]
            string action,
            // find params
            [SkillParam("Case-insensitive substring match for find (not regex; for regex use gameobject action='find').")]
            string namePattern = null,
            string tag = null,
            string componentType = null,
            [SkillParam("Max objects returned (default 50 on find/sql/spatial).")]
            int? limit = null,
            // spatial params
            float x = 0, float y = 0, float z = 0,
            float radius = 10f,
            string nearObject = null,
            string componentFilter = null,
            [SkillParam("Max results returned (default 50 on spatial, 20 on hotspots).")]
            int? maxResults = null,
            [SkillParam("When true on spatial, uses Physics.OverlapSphere collider query instead of Transform distance.")]
            bool usePhysics = false,
            // sql params
            string componentName = null,
            string propertyName = null,
            [SkillParam("Comparison operator for sql: ==, !=, >, <, >=, <=, or contains.")]
            string op = "==",
            string value = null,
            string query = null,
            // analyze / summarize / component_stats / health_check / hotspots params
            [SkillParam("Max top components reported (default 15 on component_stats, 10 on analyze/summarize).")]
            int? topComponentsLimit = null,
            int issueLimit = 100,
            int deepHierarchyThreshold = 8,
            int largeChildCountThreshold = 25,
            bool includeComponentStats = true,
            // context / describe_hierarchy params
            [SkillParam("Max hierarchy depth (default 10 on context, 5 on describe_hierarchy).")]
            int? maxDepth = null,
            int maxObjects = 200,
            string rootPath = null,
            bool includeValues = false,
            bool includeReferences = true,
            bool includeCodeDeps = false,
            [SkillParam("Include inactive roots and children in the hierarchy description.")] bool includeInactive = false,
            [SkillParam("Maximum number of sibling objects shown per level, including scene roots.")] int maxItemsPerLevel = 20,
            // contract_validate params
            string requiredRootsJson = null,
            string requiredTagsJson = null,
            string requiredLayersJson = null,
            bool requireEventSystemForUi = true,
            // materials / script_analyze params
            bool includeProperties = false,
            string scriptName = null,
            bool includePrivate = false)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "find":
                    return SceneSkills.SceneFindObjects(namePattern, tag, componentType, limit ?? 50);
                case "spatial":
                    return usePhysics
                        ? SmartSkills.SmartSceneQuerySpatial(x, y, z, radius, componentFilter, limit ?? maxResults ?? 50)
                        : SceneSpatialQuery(x, y, z, radius, nearObject, componentFilter, maxResults ?? limit ?? 50);
                case "sql":
                    return SmartSkills.SmartSceneQuery(componentName, propertyName, op, value, limit ?? 50, query);
                case "analyze":
                    return SceneAnalyze(topComponentsLimit ?? 10, issueLimit, deepHierarchyThreshold, largeChildCountThreshold);
                case "summarize":
                    return SceneSummarize(includeComponentStats, topComponentsLimit ?? 10);
                case "context":
                    return SceneContext(maxDepth ?? 10, maxObjects, rootPath, includeValues, includeReferences, includeCodeDeps);
                case "health_check":
                    return SceneHealthCheck(issueLimit, deepHierarchyThreshold, largeChildCountThreshold);
                case "hotspots":
                    return SceneFindHotspots(deepHierarchyThreshold, largeChildCountThreshold, maxResults ?? 20);
                case "performance_hints":
                    return ScenePerformanceHints();
                case "tag_layer_stats":
                    return SceneTagLayerStats();
                case "stack_detect":
                    return ProjectStackDetect();
                case "describe_hierarchy":
                    return HierarchyDescribe(maxDepth ?? 5, includeInactive, maxItemsPerLevel);
                case "component_stats":
                    return SceneComponentStats(topComponentsLimit ?? 15);
                case "contract_validate":
                    return SceneContractValidate(requiredRootsJson, requiredTagsJson, requiredLayersJson, requireEventSystemForUi);
                case "materials":
                    return SceneMaterials(includeProperties);
                case "script_analyze":
                    return ScriptAnalyze(scriptName, includePrivate);
                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidQueryActions);
            }
        }

        private sealed class CodeDependencyScriptInfo
        {
            public string Path;
            public string ClassName;
        }

        private sealed class CodeDependencyCache
        {
            public readonly HashSet<string> UserClassNames = new HashSet<string>();
            public readonly List<CodeDependencyScriptInfo> Scripts = new List<CodeDependencyScriptInfo>();
            public List<DependencyEdge> AllEdges;
        }

        private static CodeDependencyCache _codeDependencyCache;
        private static bool _codeDependencyCacheDirty = true;

        private static readonly HashSet<string> UnityCallbacks = new HashSet<string>
        {
            "Awake", "Start", "Update", "FixedUpdate", "LateUpdate",
            "OnEnable", "OnDisable", "OnDestroy",
            "OnCollisionEnter", "OnCollisionExit", "OnCollisionStay",
            "OnCollisionEnter2D", "OnCollisionExit2D", "OnCollisionStay2D",
            "OnTriggerEnter", "OnTriggerExit", "OnTriggerStay",
            "OnTriggerEnter2D", "OnTriggerExit2D", "OnTriggerStay2D",
            "OnMouseDown", "OnMouseUp", "OnMouseEnter", "OnMouseExit",
            "OnGUI", "OnDrawGizmos", "OnValidate",
            "OnBecameVisible", "OnBecameInvisible",
            "OnApplicationPause", "OnApplicationQuit", "OnApplicationFocus",
            "OnAnimatorIK", "OnAnimatorMove",
            "OnParticleCollision", "OnParticleTrigger",
            "OnRenderObject", "OnPreRender", "OnPostRender",
            "OnWillRenderObject", "OnRenderImage"
        };

        static PerceptionSkills()
        {
            EditorApplication.projectChanged += InvalidateCodeDependencyCache;
            CompilationPipeline.compilationFinished += _ => InvalidateCodeDependencyCache();
        }

        private static void InvalidateCodeDependencyCache()
        {
            _codeDependencyCache = null;
            _codeDependencyCacheDirty = true;
        }

        private sealed class SceneMetricsSnapshot
        {
            public Scene Scene;
            public IReadOnlyList<GameObject> Objects;
            public Dictionary<string, int> ComponentCounts = new Dictionary<string, int>();
            public int TotalObjects;
            public int ActiveObjects;
            public int DisabledObjects;
            public int RootObjects;
            public int MaxHierarchyDepth;
            public int Cameras;
            public int MainCameraCount;
            public int Lights;
            public int Canvases;
            public int EventSystems;
            public int AudioListeners;
            public int PrefabInstances;
            public bool HasUiGraphic;
            public bool HasUiToolkitDocument;
            public int EmptyLeafCount;
        }

        private sealed class SceneHotspot
        {
            public string Type;
            public string Severity;
            public string Name;
            public string Path;
            public int Count;
            public int Depth;
            public string Message;
        }

        private static readonly string[] DefaultContractRoots = { "Systems", "Managers", "Gameplay", "UIRoot" };

        private static SceneMetricsSnapshot CollectSceneMetrics(bool includeComponentStats = true)
        {
            var scene = SceneManager.GetActiveScene();
            var allObjects = GameObjectFinder.GetSceneObjects();
            var snapshot = new SceneMetricsSnapshot
            {
                Scene = scene,
                Objects = allObjects,
                TotalObjects = allObjects.Count,
                RootObjects = scene.rootCount
            };

            var componentBuffer = new List<Component>(8);
            var uiDocumentType = FindTypeInAssemblies("UnityEngine.UIElements.UIDocument");

            foreach (var go in allObjects)
            {
                if (go.activeInHierarchy) snapshot.ActiveObjects++;
                else snapshot.DisabledObjects++;

                var depth = GameObjectFinder.GetDepth(go);
                if (depth > snapshot.MaxHierarchyDepth)
                    snapshot.MaxHierarchyDepth = depth;

                if (PrefabUtility.IsPartOfPrefabInstance(go) && !PrefabUtility.IsPartOfPrefabAsset(go))
                    snapshot.PrefabInstances++;

                componentBuffer.Clear();
                go.GetComponents(componentBuffer);

                if (componentBuffer.Count == 1 && go.transform.childCount == 0)
                    snapshot.EmptyLeafCount++;

                foreach (var component in componentBuffer)
                {
                    if (component == null)
                        continue;

                    var typeName = component.GetType().Name;
                    if (includeComponentStats)
                    {
                        snapshot.ComponentCounts[typeName] = snapshot.ComponentCounts.TryGetValue(typeName, out var count)
                            ? count + 1
                            : 1;
                    }

                    if (component is Camera)
                    {
                        snapshot.Cameras++;
                        if (go.CompareTag("MainCamera"))
                            snapshot.MainCameraCount++;
                    }
                    else if (component is Light)
                    {
                        snapshot.Lights++;
                    }
                    else if (component is Canvas)
                    {
                        snapshot.Canvases++;
                    }
                    else if (component is EventSystem)
                    {
                        snapshot.EventSystems++;
                    }
                    else if (component is AudioListener)
                    {
                        snapshot.AudioListeners++;
                    }
                    else if (component is Graphic)
                    {
                        snapshot.HasUiGraphic = true;
                    }
                }

                if (uiDocumentType != null && go.GetComponent(uiDocumentType) != null)
                    snapshot.HasUiToolkitDocument = true;
            }

            return snapshot;
        }

        private static Type FindTypeInAssemblies(string fullName) => SkillsCommon.FindTypeByName(fullName);

        private static object GetPropertyValue(object target, string name)
        {
            if (target == null)
                return null;

            if (target is JObject jObject)
                return jObject.TryGetValue(name, StringComparison.OrdinalIgnoreCase, out var token) ? UnwrapJToken(token) : null;

            if (target is JToken jToken)
            {
                var child = jToken[name];
                return child != null ? UnwrapJToken(child) : null;
            }

            if (target is IDictionary<string, object> dict &&
                dict.TryGetValue(name, out var directValue))
            {
                return directValue;
            }

            if (target is IDictionary legacyDict && legacyDict.Contains(name))
                return legacyDict[name];

            var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (property != null)
                return property.GetValue(target);

            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public);
            return field?.GetValue(target);
        }

        private static T GetPropertyValue<T>(object target, string name, T fallback = default)
        {
            var value = GetPropertyValue(target, name);
            if (value == null)
                return fallback;

            if (value is T typed)
                return typed;

            try
            {
                return (T)Convert.ChangeType(value, typeof(T));
            }
            catch
            {
                return fallback;
            }
        }

        private static IEnumerable<object> GetEnumerableProperty(object target, string name)
        {
            var value = GetPropertyValue(target, name);
            if (value is IEnumerable enumerable && !(value is string))
                return enumerable.Cast<object>();

            return Enumerable.Empty<object>();
        }

        private static object UnwrapJToken(JToken token)
        {
            if (token == null)
                return null;

            return token.Type switch
            {
                JTokenType.Object => token as JObject,
                JTokenType.Array => token as JArray,
                JTokenType.Integer => token.Value<long>(),
                JTokenType.Float => token.Value<double>(),
                JTokenType.Boolean => token.Value<bool>(),
                JTokenType.String => token.Value<string>(),
                JTokenType.Null => null,
                _ => ((JValue)token).Value
            };
        }

        private static object[] BuildTopComponents(SceneMetricsSnapshot snapshot, int topComponentsLimit)
        {
            return snapshot.ComponentCounts
                .Where(kv => kv.Key != "Transform")
                .OrderByDescending(kv => kv.Value)
                .Take(topComponentsLimit)
                .Select(kv => (object)new { component = kv.Key, count = kv.Value })
                .ToArray();
        }

        private static string[] ParseOptionalStringArray(string rawJson, string[] defaults)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
                return defaults?.ToArray() ?? Array.Empty<string>();

            return JArray.Parse(rawJson)
                .Values<string>()
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static List<SceneHotspot> CollectHotspots(IReadOnlyList<GameObject> allObjects, int deepHierarchyThreshold, int largeChildCountThreshold, int maxResults)
        {
            var hotspots = new List<SceneHotspot>();

            foreach (var go in allObjects)
            {
                var depth = GameObjectFinder.GetDepth(go);
                if (depth >= deepHierarchyThreshold)
                {
                    hotspots.Add(new SceneHotspot
                    {
                        Type = "DeepHierarchy",
                        Severity = depth >= deepHierarchyThreshold + 3 ? "Warning" : "Info",
                        Name = go.name,
                        Path = GameObjectFinder.GetCachedPath(go),
                        Depth = depth,
                        Count = depth,
                        Message = $"Hierarchy depth {depth} exceeds threshold {deepHierarchyThreshold}."
                    });
                }

                if (go.transform.childCount >= largeChildCountThreshold)
                {
                    hotspots.Add(new SceneHotspot
                    {
                        Type = "LargeChildSet",
                        Severity = go.transform.childCount >= largeChildCountThreshold * 2 ? "Warning" : "Info",
                        Name = go.name,
                        Path = GameObjectFinder.GetCachedPath(go),
                        Count = go.transform.childCount,
                        Message = $"{go.transform.childCount} direct children under one node."
                    });
                }
            }

            foreach (var group in allObjects.GroupBy(go => go.name).Where(g => g.Count() > 1))
            {
                hotspots.Add(new SceneHotspot
                {
                    Type = "DuplicateNameCluster",
                    Severity = group.Count() >= 5 ? "Warning" : "Info",
                    Name = group.Key,
                    Count = group.Count(),
                    Message = $"{group.Count()} objects share the name '{group.Key}'."
                });
            }

            var emptyLeafGroups = allObjects
                .Where(go => go.transform.childCount == 0 && go.GetComponents<Component>().Length == 1)
                .GroupBy(go => go.transform.parent != null ? GameObjectFinder.GetCachedPath(go.transform.parent.gameObject) : "<root>")
                .Where(g => g.Count() >= 3);

            foreach (var group in emptyLeafGroups)
            {
                hotspots.Add(new SceneHotspot
                {
                    Type = "EmptyLeafCluster",
                    Severity = "Info",
                    Path = group.Key,
                    Count = group.Count(),
                    Message = $"{group.Count()} empty leaf objects are grouped under '{group.Key}'."
                });
            }

            return hotspots
                .OrderBy(h => GetSeverityRank(h.Severity))
                .ThenByDescending(h => h.Count)
                .ThenByDescending(h => h.Depth)
                .Take(maxResults)
                .ToList();
        }

        private static int GetSeverityRank(string severity)
        {
            switch (severity)
            {
                case "Error":
                    return 0;
                case "Warning":
                    return 1;
                default:
                    return 2;
            }
        }

        private static HashSet<string> ReadInstalledPackageIds()
        {
            var packageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var manifestPath = Path.Combine("Packages", "manifest.json");
            if (!File.Exists(manifestPath))
                return packageIds;

            try
            {
                var manifest = JObject.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
                if (manifest["dependencies"] is JObject dependencies)
                {
                    foreach (var dependency in dependencies.Properties())
                        packageIds.Add(dependency.Name);
                }
            }
            catch
            {
                // Ignore malformed manifest; degrade to detecting zero packages.
            }

            return packageIds;
        }

        private static string DetectInputHandling(HashSet<string> packageIds)
        {
            var property = typeof(PlayerSettings).GetProperty("activeInputHandler", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                ?? typeof(PlayerSettings).GetProperty("activeInputHandling", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);

            if (property != null)
            {
                try
                {
                    var value = property.GetValue(null);
                    if (value != null)
                        return value.ToString();
                }
                catch
                {
                    // Ignore reflection failure; fall back to inferring from installed packages.
                }
            }

            return packageIds.Contains("com.unity.inputsystem")
                ? "InputSystemPackageInstalled"
                : "LegacyInputManager";
        }

        private static string DetermineUiRoute(SceneMetricsSnapshot metrics, bool hasUiToolkitAssets)
        {
            var usesUgui = metrics.Canvases > 0 || metrics.HasUiGraphic;
            var usesUiToolkit = metrics.HasUiToolkitDocument || hasUiToolkitAssets;

            if (usesUgui && usesUiToolkit) return "Both";
            if (usesUiToolkit) return "UIToolkit";
            if (usesUgui) return "UGUI";
            return "Unknown";
        }

        private static string DetermineProjectProfile(SceneMetricsSnapshot metrics, bool xrDetected, string uiRoute)
        {
            if (xrDetected)
                return "XR";

            var spriteRendererCount = metrics.ComponentCounts.TryGetValue(nameof(SpriteRenderer), out var spriteCount) ? spriteCount : 0;
            var meshRendererCount = metrics.ComponentCounts.TryGetValue(nameof(MeshRenderer), out var meshCount) ? meshCount : 0;

            if (uiRoute != "Unknown" && metrics.Canvases >= Math.Max(1, metrics.Cameras))
                return "UI";

            if (spriteRendererCount > meshRendererCount && spriteRendererCount > 0)
                return "2D";

            return "3D";
        }

        private static List<object> BuildSuggestedNextSkills(IEnumerable<object> findings)
        {
            var findingTypes = findings
                .Select(f => GetPropertyValue<string>(f, "type", string.Empty))
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var suggestions = new List<object>
            {
                new { skill = "scene_query", action = "context", reason = "Export a deeper scene snapshot for follow-up coding or review.", priority = 3 }
            };

            if (findingTypes.Contains("MissingScript") || findingTypes.Contains("MissingReference"))
                suggestions.Add(new { skill = "project_validate", action = "fix_missing_scripts", reason = "Use the validation output as input to preview missing-script cleanup.", priority = 1 });

            if (findingTypes.Contains("DuplicateName") || findingTypes.Contains("DuplicateNameCluster"))
                suggestions.Add(new { skill = "project_validate", action = "standardize_naming", reason = "Normalize duplicate or inconsistent object names before more automation.", priority = 2 });

            if (findingTypes.Contains("EmptyGameObject") || findingTypes.Contains("EmptyLeafCluster"))
                suggestions.Add(new { skill = "project_validate", action = "cleanup_temp", reason = "Preview cleanup for empty or temporary helper objects.", priority = 2 });

            if (findingTypes.Contains("MissingEventSystem") || findingTypes.Contains("MissingCanvas"))
                suggestions.Add(new { skill = "ui", action = "create", reason = "Repair missing UI infrastructure before adding more UI automation.", priority = 1 });

            if (findingTypes.Contains("MissingRoot") || findingTypes.Contains("MissingTagDefinition") || findingTypes.Contains("MissingLayerDefinition"))
                suggestions.Add(new { skill = "scene_query", action = "contract_validate", reason = "Re-run contract validation after aligning scene conventions.", priority = 2 });

            return suggestions
                .GroupBy(s => $"{GetPropertyValue<string>(s, "skill", string.Empty)}:{GetPropertyValue<string>(s, "action", string.Empty)}", StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderBy(s => GetPropertyValue<int>(s, "priority", 99)).First())
                .Where(s => SkillRouter.HasSkill(GetPropertyValue<string>(s, "skill", string.Empty)))
                .OrderBy(s => GetPropertyValue<int>(s, "priority", 99))
                .Cast<object>()
                .ToList();
        }

        private static List<object> DeduplicateFindings(IEnumerable<object> findings)
        {
            var result = new List<object>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var finding in findings)
            {
                var key = string.Join("|",
                    GetPropertyValue<string>(finding, "type", string.Empty),
                    GetPropertyValue<string>(finding, "path", string.Empty),
                    GetPropertyValue<string>(finding, "message", string.Empty));

                if (seen.Add(key))
                    result.Add(finding);
            }

            return result;
        }
    }
}

// Producer:Betsy
