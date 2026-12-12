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
    public static partial class PerceptionSkills
    {
        public static object SceneComponentStats(int topComponentsLimit = 15)
        {
            var metrics = CollectSceneMetrics(includeComponentStats: true);
            var totalObjects = Math.Max(metrics.TotalObjects, 1);

            return new
            {
                success = true,
                sceneName = metrics.Scene.name,
                stats = new
                {
                    totalObjects = metrics.TotalObjects,
                    activeObjects = metrics.ActiveObjects,
                    inactiveObjects = metrics.TotalObjects - metrics.ActiveObjects,
                    rootObjects = metrics.RootObjects,
                    maxHierarchyDepth = metrics.MaxHierarchyDepth,
                    prefabInstances = metrics.PrefabInstances,
                    disabledObjects = metrics.DisabledObjects,
                    disabledRatio = (float)Math.Round(metrics.DisabledObjects / (double)totalObjects, 3),
                    emptyLeafObjects = metrics.EmptyLeafCount,
                    cameras = metrics.Cameras,
                    mainCameras = metrics.MainCameraCount,
                    lights = metrics.Lights,
                    canvases = metrics.Canvases,
                    eventSystems = metrics.EventSystems,
                    audioListeners = metrics.AudioListeners
                },
                keyFacilities = new
                {
                    hasMainCamera = metrics.MainCameraCount > 0,
                    hasLight = metrics.Lights > 0,
                    hasCanvas = metrics.Canvases > 0,
                    hasEventSystem = metrics.EventSystems > 0,
                    hasAudioListener = metrics.AudioListeners > 0,
                    hasUgui = metrics.Canvases > 0 || metrics.HasUiGraphic,
                    hasUiToolkit = metrics.HasUiToolkitDocument
                },
                topComponents = BuildTopComponents(metrics, topComponentsLimit)
            };
        }

        public static object SceneFindHotspots(int deepHierarchyThreshold = 8, int largeChildCountThreshold = 25, int maxResults = 20)
        {
            var metrics = CollectSceneMetrics(includeComponentStats: false);
            var hotspots = CollectHotspots(metrics.Objects, deepHierarchyThreshold, largeChildCountThreshold, maxResults);

            return new
            {
                success = true,
                sceneName = metrics.Scene.name,
                thresholds = new
                {
                    deepHierarchyThreshold,
                    largeChildCountThreshold
                },
                hotspotCount = hotspots.Count,
                hotspots = hotspots.Select(h => new
                {
                    type = h.Type,
                    severity = h.Severity,
                    name = h.Name,
                    path = h.Path,
                    count = h.Count,
                    depth = h.Depth,
                    message = h.Message
                }).ToArray()
            };
        }

        public static object SceneHealthCheck(int issueLimit = 100, int deepHierarchyThreshold = 8, int largeChildCountThreshold = 25)
        {
            var metrics = CollectSceneMetrics(includeComponentStats: false);
            var findings = new List<object>();

            var sceneValidation = ValidationSkills.ValidateScene(checkEmptyGameObjects: true);
            foreach (var issue in GetEnumerableProperty(sceneValidation, "issues"))
            {
                findings.Add(new
                {
                    type = GetPropertyValue<string>(issue, "type", "Unknown"),
                    severity = GetPropertyValue<string>(issue, "severity", "Info"),
                    gameObject = GetPropertyValue<string>(issue, "gameObject", null),
                    path = GetPropertyValue<string>(issue, "path", null),
                    message = GetPropertyValue<string>(issue, "message", null),
                    count = GetPropertyValue<int>(issue, "count", 0),
                    source = "validate_scene"
                });
            }

            var missingReferences = ValidationSkills.ValidateMissingReferences(issueLimit);
            foreach (var issue in GetEnumerableProperty(missingReferences, "issues"))
            {
                findings.Add(new
                {
                    type = "MissingReference",
                    severity = "Error",
                    gameObject = GetPropertyValue<string>(issue, "gameObject", null),
                    path = GetPropertyValue<string>(issue, "path", null),
                    message = $"{GetPropertyValue<string>(issue, "component", "Component")}.{GetPropertyValue<string>(issue, "property", "property")} is missing a reference.",
                    source = "validate_missing_references"
                });
            }

            if (metrics.MainCameraCount == 0)
            {
                findings.Add(new
                {
                    type = "MissingMainCamera",
                    severity = "Error",
                    message = "No MainCamera-tagged camera was found in the active scene.",
                    source = "scene_health"
                });
            }

            if (metrics.Lights == 0)
            {
                findings.Add(new
                {
                    type = "MissingLight",
                    severity = "Warning",
                    message = "No Light component was found in the active scene.",
                    source = "scene_health"
                });
            }

            if ((metrics.Canvases > 0 || metrics.HasUiGraphic) && metrics.EventSystems == 0)
            {
                findings.Add(new
                {
                    type = "MissingEventSystem",
                    severity = "Error",
                    message = "UGUI objects exist but no EventSystem was found.",
                    source = "scene_health"
                });
            }

            if (metrics.HasUiGraphic && metrics.Canvases == 0)
            {
                findings.Add(new
                {
                    type = "MissingCanvas",
                    severity = "Error",
                    message = "UI graphics exist but no Canvas was found.",
                    source = "scene_health"
                });
            }

            if (metrics.Cameras > 0 && metrics.AudioListeners == 0)
            {
                findings.Add(new
                {
                    type = "MissingAudioListener",
                    severity = "Warning",
                    message = "Scene contains cameras but no AudioListener component was found.",
                    source = "scene_health"
                });
            }

            var hotspots = CollectHotspots(metrics.Objects, deepHierarchyThreshold, largeChildCountThreshold, issueLimit);
            foreach (var hotspot in hotspots.Where(h => h.Type != "DuplicateNameCluster"))
            {
                findings.Add(new
                {
                    type = hotspot.Type,
                    severity = hotspot.Severity,
                    path = hotspot.Path,
                    message = hotspot.Message,
                    count = hotspot.Count,
                    depth = hotspot.Depth,
                    source = "scene_hotspots"
                });
            }

            var uniqueFindings = DeduplicateFindings(findings);
            var visibleFindings = uniqueFindings.Take(issueLimit).ToArray();
            var suggestedNextSkills = BuildSuggestedNextSkills(visibleFindings);

            return new
            {
                success = true,
                sceneName = metrics.Scene.name,
                summary = new
                {
                    totalFindings = uniqueFindings.Count,
                    shownFindings = visibleFindings.Length,
                    errors = visibleFindings.Count(f => GetPropertyValue<string>(f, "severity", "Info") == "Error"),
                    warnings = visibleFindings.Count(f => GetPropertyValue<string>(f, "severity", "Info") == "Warning"),
                    info = visibleFindings.Count(f => GetPropertyValue<string>(f, "severity", "Info") == "Info"),
                    truncated = uniqueFindings.Count > visibleFindings.Length
                },
                findings = visibleFindings,
                hotspots = hotspots.Select(h => new
                {
                    type = h.Type,
                    severity = h.Severity,
                    name = h.Name,
                    path = h.Path,
                    count = h.Count,
                    depth = h.Depth,
                    message = h.Message
                }).ToArray(),
                suggestedNextSkills = suggestedNextSkills.ToArray()
            };
        }

        public static object SceneContractValidate(
            string requiredRootsJson = null,
            string requiredTagsJson = null,
            string requiredLayersJson = null,
            bool requireEventSystemForUi = true)
        {
            string[] requiredRoots;
            string[] requiredTags;
            string[] requiredLayers;

            try
            {
                requiredRoots = ParseOptionalStringArray(requiredRootsJson, DefaultContractRoots);
                requiredTags = ParseOptionalStringArray(requiredTagsJson, Array.Empty<string>());
                requiredLayers = ParseOptionalStringArray(requiredLayersJson, Array.Empty<string>());
            }
            catch (Exception ex)
            {
                return new { success = false, error = $"Invalid contract JSON array: {ex.Message}" };
            }

            var metrics = CollectSceneMetrics(includeComponentStats: false);
            var findings = new List<object>();
            var rootNames = metrics.Scene.GetRootGameObjects()
                .Select(go => go.name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var requiredRoot in requiredRoots)
            {
                if (!rootNames.Contains(requiredRoot))
                {
                    findings.Add(new
                    {
                        type = "MissingRoot",
                        severity = "Warning",
                        name = requiredRoot,
                        message = $"Required root '{requiredRoot}' is missing."
                    });
                }
            }

            if (metrics.MainCameraCount == 0)
            {
                findings.Add(new
                {
                    type = "MissingMainCamera",
                    severity = "Error",
                    message = "Convention requires a MainCamera-tagged camera."
                });
            }

            if (metrics.Lights == 0)
            {
                findings.Add(new
                {
                    type = "MissingLight",
                    severity = "Warning",
                    message = "Convention expects at least one Light in the scene."
                });
            }

            if (metrics.HasUiGraphic && metrics.Canvases == 0)
            {
                findings.Add(new
                {
                    type = "MissingCanvas",
                    severity = "Error",
                    message = "UGUI graphics were found but no Canvas exists."
                });
            }

            if (requireEventSystemForUi && (metrics.Canvases > 0 || metrics.HasUiGraphic) && metrics.EventSystems == 0)
            {
                findings.Add(new
                {
                    type = "MissingEventSystem",
                    severity = "Error",
                    message = "UGUI infrastructure exists but EventSystem is missing."
                });
            }

            var definedTags = new HashSet<string>(InternalEditorUtility.tags, StringComparer.OrdinalIgnoreCase);
            foreach (var requiredTag in requiredTags)
            {
                if (!definedTags.Contains(requiredTag))
                {
                    findings.Add(new
                    {
                        type = "MissingTagDefinition",
                        severity = "Warning",
                        name = requiredTag,
                        message = $"Required tag '{requiredTag}' is not defined in TagManager."
                    });
                }
            }

            var definedLayers = new HashSet<string>(InternalEditorUtility.layers, StringComparer.OrdinalIgnoreCase);
            foreach (var requiredLayer in requiredLayers)
            {
                if (!definedLayers.Contains(requiredLayer))
                {
                    findings.Add(new
                    {
                        type = "MissingLayerDefinition",
                        severity = "Warning",
                        name = requiredLayer,
                        message = $"Required layer '{requiredLayer}' is not defined in TagManager."
                    });
                }
            }

            var uniqueFindings = DeduplicateFindings(findings);
            return new
            {
                success = true,
                sceneName = metrics.Scene.name,
                checkedRoots = requiredRoots,
                checkedTags = requiredTags,
                checkedLayers = requiredLayers,
                summary = new
                {
                    passed = uniqueFindings.Count == 0,
                    errors = uniqueFindings.Count(f => GetPropertyValue<string>(f, "severity", "Info") == "Error"),
                    warnings = uniqueFindings.Count(f => GetPropertyValue<string>(f, "severity", "Info") == "Warning"),
                    info = uniqueFindings.Count(f => GetPropertyValue<string>(f, "severity", "Info") == "Info")
                },
                findings = uniqueFindings.ToArray()
            };
        }

        public static object ProjectStackDetect()
        {
            var metrics = CollectSceneMetrics(includeComponentStats: true);
            var packageIds = ReadInstalledPackageIds();
            var detectedOptionalPackages = AdvisoryRouter.GetDetectedOptionalPackages();
            var activeDesignDocs = AdvisoryRouter.GetActiveDesignDocs();
            var detectedIds = new HashSet<string>(
                detectedOptionalPackages.Select(p => p.Id).Where(id => !string.IsNullOrEmpty(id)),
                StringComparer.OrdinalIgnoreCase);
            var hasUiToolkitAssets = AssetDatabase.FindAssets("t:VisualTreeAsset", new[] { "Assets" }).Length > 0
                || AssetDatabase.FindAssets("t:PanelSettings", new[] { "Assets" }).Length > 0;

            var cinemachineDetected = detectedIds.Contains("cinemachine")
                || packageIds.Contains("com.unity.cinemachine")
                || FindTypeInAssemblies("Cinemachine.CinemachineBrain") != null
                || FindTypeInAssemblies("Unity.Cinemachine.CinemachineBrain") != null;
            var timelineDetected = detectedIds.Contains("timeline")
                || packageIds.Contains("com.unity.timeline")
                || AssetDatabase.FindAssets("t:TimelineAsset", new[] { "Assets" }).Length > 0;
            var navMeshDetected = detectedIds.Contains("ai-navigation")
                || packageIds.Contains("com.unity.ai.navigation")
                || FindTypeInAssemblies("Unity.AI.Navigation.NavMeshSurface") != null;
            var xrDetected = detectedIds.Contains("xr-interaction-toolkit")
                || detectedIds.Contains("xr-management")
                || detectedIds.Contains("pico")
                || packageIds.Contains("com.unity.xr.interaction.toolkit")
                || packageIds.Contains("com.unity.xr.management")
                || FindTypeInAssemblies("UnityEngine.XR.Interaction.Toolkit.XRInteractionManager") != null;
            var proBuilderDetected = detectedIds.Contains("probuilder")
                || packageIds.Contains("com.unity.probuilder")
                || FindTypeInAssemblies("UnityEngine.ProBuilder.ProBuilderMesh") != null;
            var inputSystemDetected = detectedIds.Contains("inputsystem")
                || packageIds.Contains("com.unity.inputsystem");
            var uiRoute = DetermineUiRoute(metrics, hasUiToolkitAssets);
            var inputHandling = DetectInputHandling(packageIds);
            var testAsmdefs = AssetDatabase.FindAssets("t:AssemblyDefinitionAsset", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => !string.IsNullOrEmpty(path))
                .ToArray();
            var hasTestsFolder = Directory.Exists("Assets/Tests");

            return new
            {
                success = true,
                unityVersion = Application.unityVersion,
                renderPipeline = new
                {
                    type = ProjectSkills.DetectRenderPipeline().ToString(),
                    defaultShader = ProjectSkills.GetDefaultShaderName(),
                    unlitShader = ProjectSkills.GetUnlitShaderName()
                },
                input = new
                {
                    mode = inputHandling,
                    inputSystemInstalled = inputSystemDetected,
                    legacyInputManagerAvailable = !inputSystemDetected || inputHandling.IndexOf("Both", StringComparison.OrdinalIgnoreCase) >= 0
                },
                ui = new
                {
                    route = uiRoute,
                    uguiDetected = metrics.Canvases > 0 || metrics.HasUiGraphic || packageIds.Contains("com.unity.ugui"),
                    uiToolkitDetected = metrics.HasUiToolkitDocument || hasUiToolkitAssets
                },
                packages = new
                {
                    cinemachine = cinemachineDetected,
                    timeline = timelineDetected,
                    navMesh = navMeshDetected,
                    xr = xrDetected,
                    proBuilder = proBuilderDetected,
                    inputSystem = inputSystemDetected,
                    yooAsset = detectedIds.Contains("yooasset"),
                    addressables = detectedIds.Contains("addressables"),
                    netcode = detectedIds.Contains("netcode"),
                    dotween = detectedIds.Contains("dotween"),
                    primeTween = detectedIds.Contains("primetween"),
                    pico = detectedIds.Contains("pico"),
                    uniTask = detectedIds.Contains("unitask"),
                    qFramework = detectedIds.Contains("qframework"),
                    shaderGraph = detectedIds.Contains("shadergraph"),
                    hybridClr = detectedIds.Contains("hybridclr"),
                    behavior = detectedIds.Contains("behavior"),
                    splines = detectedIds.Contains("splines"),
                    localization = detectedIds.Contains("localization"),
                    luban = detectedIds.Contains("luban"),
                    spine = detectedIds.Contains("spine"),
                    r3 = detectedIds.Contains("r3"),
                    vContainer = detectedIds.Contains("vcontainer"),
                    fmod = detectedIds.Contains("fmod")
                },
                installedOptionalPackages = detectedOptionalPackages,
                activeDesignDocs,
                tests = new
                {
                    detected = hasTestsFolder || testAsmdefs.Any(path => Path.GetFileNameWithoutExtension(path).IndexOf("Test", StringComparison.OrdinalIgnoreCase) >= 0),
                    nunitLoaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name.IndexOf("nunit", StringComparison.OrdinalIgnoreCase) >= 0)
                },
                projectFolders = new
                {
                    scripts = Directory.Exists("Assets/Scripts"),
                    scenes = Directory.Exists("Assets/Scenes"),
                    prefabs = Directory.Exists("Assets/Prefabs"),
                    materials = Directory.Exists("Assets/Materials"),
                    tests = hasTestsFolder
                },
                projectProfile = DetermineProjectProfile(metrics, xrDetected, uiRoute)
            };
        }

        public static object SceneAnalyze(int topComponentsLimit = 10, int issueLimit = 100, int deepHierarchyThreshold = 8, int largeChildCountThreshold = 25)
        {
            var metrics = CollectSceneMetrics(includeComponentStats: true);
            var componentStats = SceneComponentStats(topComponentsLimit);
            var health = SceneHealthCheck(issueLimit, deepHierarchyThreshold, largeChildCountThreshold);
            var contract = SceneContractValidate();
            var stack = ProjectStackDetect();

            var allFindings = new List<object>();
            allFindings.AddRange(GetEnumerableProperty(health, "findings"));
            allFindings.AddRange(GetEnumerableProperty(contract, "findings"));
            var dedupedFindings = DeduplicateFindings(allFindings);
            var warnings = dedupedFindings
                .Where(f => GetPropertyValue<string>(f, "severity", "Info") != "Error")
                .Take(Math.Min(20, dedupedFindings.Count))
                .ToArray();

            var recommendations = BuildSuggestedNextSkills(dedupedFindings);
            var projectProfile = GetPropertyValue<string>(stack, "projectProfile", "Unknown");
            var errorCount = dedupedFindings.Count(f => GetPropertyValue<string>(f, "severity", "Info") == "Error");
            var warningCount = dedupedFindings.Count(f => GetPropertyValue<string>(f, "severity", "Info") == "Warning");

            return new
            {
                success = true,
                sceneName = metrics.Scene.name,
                summary = new
                {
                    headline = $"{projectProfile} scene with {metrics.TotalObjects} objects, {errorCount} errors, and {warningCount} warnings detected.",
                    projectProfile,
                    totalObjects = metrics.TotalObjects,
                    activeObjects = metrics.ActiveObjects,
                    errors = errorCount,
                    warnings = warningCount
                },
                stats = GetPropertyValue(componentStats, "stats"),
                findings = dedupedFindings.ToArray(),
                warnings,
                recommendations = recommendations.ToArray(),
                suggestedNextSkills = recommendations.Select(r => new
                {
                    skill = GetPropertyValue<string>(r, "skill", null),
                    reason = GetPropertyValue<string>(r, "reason", null)
                }).ToArray(),
                componentStats,
                health,
                contract,
                stack
            };
        }

        public static object SceneSummarize(bool includeComponentStats = true, int topComponentsLimit = 10)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var allObjects = GameObjectFinder.GetSceneObjects();
            // Count pseudo-scene roots too: allObjects already includes them via GameObjectFinder.
            var rootObjects = scene.GetRootGameObjects();
            int rootObjectCount = rootObjects.Length + GameObjectFinder.GetDontDestroyOnLoadRoots().Count;
            var componentBuffer = new List<Component>(8);

            int totalObjects = allObjects.Count;
            int activeObjects = 0;
            int maxDepth = 0;
            int lightCount = 0, cameraCount = 0, canvasCount = 0;
            var componentCounts = new Dictionary<string, int>();

            foreach (var go in allObjects)
            {
                if (go.activeInHierarchy) activeObjects++;

                // Depth comes from the per-request hierarchy-level cache.
                int depth = GameObjectFinder.GetDepth(go);
                if (depth > maxDepth) maxDepth = depth;

                componentBuffer.Clear();
                go.GetComponents(componentBuffer);
                foreach (var comp in componentBuffer)
                {
                    if (comp == null) continue;
                    var typeName = comp.GetType().Name;

                    if (comp is Light) lightCount++;
                    else if (comp is Camera) cameraCount++;
                    else if (comp is Canvas) canvasCount++;

                    if (includeComponentStats)
                    {
                        if (!componentCounts.ContainsKey(typeName))
                            componentCounts[typeName] = 0;
                        componentCounts[typeName]++;
                    }
                }
            }

            componentCounts.Remove("Transform");
            var topComponents = componentCounts
                .OrderByDescending(kv => kv.Value)
                .Take(topComponentsLimit)
                .Select(kv => (object)new { component = kv.Key, count = kv.Value })
                .ToArray();

            return new
            {
                success = true,
                sceneName = scene.name,
                scenePath = scene.path,
                isDirty = scene.isDirty,
                stats = new
                {
                    totalObjects,
                    activeObjects,
                    inactiveObjects = totalObjects - activeObjects,
                    rootObjects = rootObjectCount,
                    maxHierarchyDepth = maxDepth,
                    lights = lightCount,
                    cameras = cameraCount,
                    canvases = canvasCount
                },
                topComponents
            };
        }

        public static object HierarchyDescribe(
            int maxDepth = 5,
            bool includeInactive = false,
            int maxItemsPerLevel = 20)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var rootObjects = scene.GetRootGameObjects()
                .Where(g => includeInactive || g.activeInHierarchy)
                .OrderBy(g => g.transform.GetSiblingIndex())
                .Take(maxItemsPerLevel)
                .ToArray();

            var sb = new StringBuilder();
            sb.AppendLine($"Scene: {scene.name}");
            sb.AppendLine("─".PadRight(40, '─'));

            int totalShown = 0;
            var componentBuffer = new List<Component>(8);
            foreach (var root in rootObjects)
            {
                BuildHierarchyTree(sb, root.transform, 0, maxDepth, includeInactive, maxItemsPerLevel, ref totalShown, componentBuffer);
            }

            var allRoots = scene.GetRootGameObjects();
            if (allRoots.Length > maxItemsPerLevel)
            {
                sb.AppendLine($"... and {allRoots.Length - maxItemsPerLevel} more root objects");
            }

            // SceneManager never lists the DontDestroyOnLoad pseudo-scene; render it as its own section.
            var ddolRoots = GameObjectFinder.GetDontDestroyOnLoadRoots()
                .Where(g => includeInactive || g.activeInHierarchy)
                .OrderBy(g => g.transform.GetSiblingIndex())
                .Take(maxItemsPerLevel)
                .ToArray();
            if (ddolRoots.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"Scene: {GameObjectFinder.DontDestroyOnLoadSceneName} (pseudo-scene)");
                sb.AppendLine("─".PadRight(40, '─'));
                foreach (var root in ddolRoots)
                {
                    BuildHierarchyTree(sb, root.transform, 0, maxDepth, includeInactive, maxItemsPerLevel, ref totalShown, componentBuffer);
                }
            }

            return new
            {
                success = true,
                sceneName = scene.name,
                hierarchy = sb.ToString(),
                totalObjectsShown = totalShown
            };
        }
    }
}

// Producer:Betsy
