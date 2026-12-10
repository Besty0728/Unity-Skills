using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Scene management skills: load, save, create, query info.
    /// </summary>
    public static class SceneSkills
    {
        private const string SceneNameNote = "Bare scene name, no '.unity' extension or folder path -- appending either breaks the match against loaded scenes.";

        private static readonly string[] ValidActions =
        {
            "create", "load", "unload", "save", "set_active",
            "get_info", "get_hierarchy", "list", "dependencies", "export_dependencies", "diff", "report"
        };

        internal static bool? PlayingOverrideForTests;
        private static bool IsPlaying => PlayingOverrideForTests ?? EditorApplication.isPlaying;

        [UnitySkill("scene",
            "Manage scenes via action (create, load, unload, save, set_active, get_info, get_hierarchy, list, dependencies, export_dependencies, diff, report). Read actions (get_info, get_hierarchy, list, dependencies, diff) are ReadOnly/SemiAuto; write/load actions carry per-action risk policies.",
            Category = SkillCategory.Scene,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Execute | SkillOperation.Analyze,
            Tags = new[] { "scene", "hierarchy", "load", "save", "multi-scene", "dependencies", "diff", "report" },
            Outputs = new[] { "sceneName", "scenePath" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a new empty scene and save it to scenePath.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "high",
            Params = new[] { "scenePath" },
            RequiredParams = new[] { "scenePath" },
            Outputs = new[] { "scenePath", "sceneName" })]
        [SkillAction("load",
            "Load an existing scene (additive=false replaces open scenes; additive=true keeps them open).",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, RiskLevel = "high",
            Params = new[] { "scenePath", "additive" },
            RequiredParams = new[] { "scenePath" },
            RequiresInput = new[] { "scenePath" },
            Outputs = new[] { "sceneName", "scenePath" })]
        [SkillAction("unload",
            "Unload a loaded scene in multi-scene editing (saves dirty scene first; refused in Play Mode or if it is the only loaded scene).",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "sceneName" },
            RequiredParams = new[] { "sceneName" },
            RequiresInput = new[] { "sceneName" },
            Outputs = new[] { "unloaded" })]
        [SkillAction("save",
            "Save the current scene. Undo restores the on-disk .unity file when the scene is closed; while it is open, undo marks it dirty until saved.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "high",
            Params = new[] { "scenePath" },
            Outputs = new[] { "scenePath" })]
        [SkillAction("set_active",
            "Set the active scene for multi-scene editing.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            MutatesScene = true, RiskLevel = "low",
            Params = new[] { "sceneName" },
            RequiredParams = new[] { "sceneName" },
            RequiresInput = new[] { "sceneName" },
            Outputs = new[] { "activeScene" })]
        [SkillAction("get_info",
            "Get active scene metadata (name, path, isDirty, rootObjectCount, rootObjects).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            Outputs = new[] { "sceneName", "scenePath", "isDirty", "rootObjectCount", "rootObjects" })]
        [SkillAction("get_hierarchy",
            "Get the active scene's hierarchy as a JSON tree (inactive and DontDestroyOnLoad objects included).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "maxDepth" },
            Outputs = new[] { "sceneName", "hierarchy" })]
        [SkillAction("list",
            "List all currently loaded scenes (including DontDestroyOnLoad pseudo-scene when populated).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            Outputs = new[] { "count", "scenes" })]
        [SkillAction("dependencies",
            "Analyze scene object dependencies or N-hop script dependency closure without writing a file.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "targetPath", "scriptName", "maxHops", "includeDetails" },
            Outputs = new[] { "sceneName", "target", "totalReferences", "objectsAnalyzed", "analysis", "markdown", "entryScript", "totalScriptsReached", "scripts", "edges", "suggestedReadOrder" })]
        [SkillAction("export_dependencies",
            "Analyze scene object dependencies and write a markdown report to savePath.",
            Operation = SkillOperation.Analyze | SkillOperation.Create, Mode = SkillMode.FullAuto,
            MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "targetPath", "savePath" }, RequiredParams = new[] { "savePath" },
            Outputs = new[] { "sceneName", "target", "totalReferences", "objectsAnalyzed", "analysis", "savedTo", "markdown" })]
        [SkillAction("diff",
            "Compare current active scene against a previous snapshot. Omit snapshotJson to capture a snapshot; pass snapshotJson to compute added/removed/modified objects.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "snapshotJson" },
            Outputs = new[] { "mode", "snapshot", "added", "removed", "modified", "summary" })]
        [SkillAction("report",
            "Export complete scene structure and script dependency report as a markdown asset (default Assets/Docs/SceneReport.md).",
            Operation = SkillOperation.Analyze | SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "savePath", "maxDepth", "maxObjects" },
            Outputs = new[] { "savedTo", "objectCount", "userScriptCount", "referenceCount" })]
        public static object Scene(
            [SkillParam("Action: create, load, unload, save, set_active, get_info, get_hierarchy, list, dependencies, export_dependencies, diff, or report.")]
            string action,
            [SkillParam("Asset path for create/load/save (e.g. Assets/Scenes/Main.unity). On save, omit to overwrite the active scene's own file.")]
            string scenePath = null,
            [SkillParam(SceneNameNote)]
            string sceneName = null,
            [SkillParam("true = OpenSceneMode.Additive, keeps other loaded scenes open; false = Single, closes them first.")]
            bool additive = false,
            [SkillParam("Levels of children expanded below roots (default 3 on get_hierarchy, 10 on report).")]
            int? maxDepth = null,
            [SkillParam("Max objects included in report export (default 500).")]
            int maxObjects = 500,
            [SkillParam("Optional GameObject hierarchy path to scope scene dependency analysis.")]
            string targetPath = null,
            [SkillParam("Output markdown asset path (required on export_dependencies; defaults to Assets/Docs/SceneReport.md on report).")]
            string savePath = null,
            [SkillParam("When provided on dependencies, runs N-hop script dependency closure instead of scene object dependency analysis.")]
            string scriptName = null,
            [SkillParam("Maximum hop depth for script dependency closure on dependencies (default 2).")]
            int maxHops = 2,
            [SkillParam("Include script member details in script dependency closure (default true).")]
            bool includeDetails = true,
            [SkillParam("Snapshot JSON returned by a prior diff call; omit to capture a fresh snapshot.")]
            string snapshotJson = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return SceneCreate(scenePath);
                case "load":
                    return SceneLoad(scenePath, additive);
                case "unload":
                    return SceneUnload(sceneName);
                case "save":
                    return SceneSave(scenePath);
                case "set_active":
                    return SceneSetActive(sceneName);
                case "get_info":
                    return SceneGetInfo();
                case "get_hierarchy":
                    return SceneGetHierarchy(maxDepth ?? 3);
                case "list":
                    return SceneGetLoaded();
                case "dependencies":
                    if (!string.IsNullOrEmpty(savePath))
                        return Newtonsoft.Json.Linq.JObject.Parse(SkillErrorResponse.Build(
                            SkillErrorCode.SemanticInvalid, "Use scene action 'export_dependencies' to write a dependency report.",
                            skill: "scene", suggestedFixes: new[]
                            {
                                new SuggestedFix { action = "retry", skill = "scene", args = new { action = "export_dependencies", targetPath, savePath }, reason = "Writing a report requires the write action's permission gate." }
                            }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));
                    return !string.IsNullOrEmpty(scriptName)
                        ? PerceptionSkills.ScriptDependencyGraph(scriptName, maxHops, includeDetails)
                        : PerceptionSkills.SceneDependencyAnalyze(targetPath, null);
                case "export_dependencies":
                    if (Validate.Required(savePath, "savePath") is object savePathErr) return savePathErr;
                    return PerceptionSkills.SceneDependencyAnalyze(targetPath, savePath);
                case "diff":
                    return PerceptionSkills.SceneDiff(snapshotJson);
                case "report":
                    return PerceptionSkills.SceneExportReport(
                        string.IsNullOrWhiteSpace(savePath) ? "Assets/Docs/SceneReport.md" : savePath,
                        maxDepth ?? 10,
                        maxObjects);
                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        // ============================================================
        // Action implementations (public static helpers for tests & sibling skills)
        // ============================================================

        public static object SceneCreate(string scenePath)
        {
            if (Validate.Required(scenePath, "scenePath") is object err) return err;
            if (Validate.SafePath(scenePath, "scenePath") is object pathErr) return pathErr;

            var dir = Path.GetDirectoryName(scenePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!EditorSceneManager.SaveScene(scene, scenePath))
                return SaveFailedError(scenePath, "scenePath");
            AssetDatabase.Refresh();

            // SaveScene has already written the new .unity to disk; record it as Created, so on undo moving it into the storage area is equivalent to deleting it
            // (redo-able). Cheap -- no need to back up the file bytes.
            var sceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
            if (sceneAsset != null) WorkflowManager.SnapshotCreatedAsset(sceneAsset);

            return new { success = true, scenePath, sceneName = scene.name };
        }

        public static object SceneLoad(string scenePath, bool additive = false)
        {
            if (Validate.Required(scenePath, "scenePath") is object reqErr) return reqErr;
            if (!File.Exists(scenePath))
                return new { error = $"Scene not found: {scenePath}" };

            var mode = additive ? OpenSceneMode.Additive : OpenSceneMode.Single;
            var scene = EditorSceneManager.OpenScene(scenePath, mode);

            return new { success = true, sceneName = scene.name, scenePath = scene.path };
        }

        public static object SceneSave(string scenePath = null)
        {
            if (!string.IsNullOrEmpty(scenePath) && Validate.SafePath(scenePath, "scenePath") is object pathErr) return pathErr;

            // EditorSceneManager.SaveScene throws during Play Mode, which the router would report as INTERNAL.
            if (IsPlaying)
                return new
                {
                    error = "Scenes cannot be saved in Play Mode.",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    suggestedFixes = new[]
                    {
                        new { action = "retry", skill = "editor", args = new { action = "stop" }, reason = "Exit Play Mode first, then save the scene." }
                    }
                };

            var scene = SceneManager.GetActiveScene();
            var path = scenePath ?? scene.path;

            if (string.IsNullOrEmpty(path))
                return new { error = "Scene has no path. Provide scenePath parameter." };

            // Makes the save reversible. Overwriting an existing .unity counts as Modified: the old bytes must be backed up into the
            // content-addressed store *before* SaveScene overwrites the file (written back to disk on undo). Saving to a brand-new path counts as Created: it must be
            // recorded *after* the file exists (undo moves the new file into the store, redo restores it).
            // Undo/redo operates on the on-disk file when the scene is closed; while it is open, undo marks the scene dirty and the next save applies it.
            bool existedBefore = File.Exists(path);
            if (existedBefore)
            {
                var oldAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
                if (oldAsset != null) WorkflowManager.SnapshotObject(oldAsset);
            }

            if (!EditorSceneManager.SaveScene(scene, path))
                return SaveFailedError(path, "scenePath");

            if (!existedBefore)
            {
                AssetDatabase.Refresh();
                var newAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
                if (newAsset != null) WorkflowManager.SnapshotCreatedAsset(newAsset);
            }

            return new { success = true, scenePath = path };
        }

        public static object SceneGetInfo()
        {
            var scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();

            return new
            {
                sceneName = scene.name,
                scenePath = scene.path,
                isDirty = scene.isDirty,
                rootObjectCount = roots.Length,
                rootObjects = roots.Select(go => new
                {
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    childCount = go.transform.childCount
                }).ToArray()
            };
        }

        public static object SceneGetHierarchy(int maxDepth = 3)
        {
            var scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            // SceneManager never lists the DontDestroyOnLoad pseudo-scene; append its roots (Play mode only).
            var ddolRoots = GameObjectFinder.GetDontDestroyOnLoadRoots();
            var hierarchy = new object[roots.Length + ddolRoots.Count];
            var componentBuffer = new List<Component>(8);

            for (int i = 0; i < roots.Length; i++)
                hierarchy[i] = GetHierarchyNode(roots[i], 0, maxDepth, componentBuffer);
            for (int i = 0; i < ddolRoots.Count; i++)
                hierarchy[roots.Length + i] = GetHierarchyNode(ddolRoots[i], 0, maxDepth, componentBuffer);

            return new
            {
                sceneName = scene.name,
                hierarchy
            };
        }

        private static object GetHierarchyNode(GameObject go, int depth, int maxDepth, List<Component> componentBuffer)
        {
            var childCount = go.transform.childCount;
            object[] children = null;
            if (depth < maxDepth && childCount > 0)
            {
                children = new object[childCount];
                for (int i = 0; i < childCount; i++)
                    children[i] = GetHierarchyNode(go.transform.GetChild(i).gameObject, depth + 1, maxDepth, componentBuffer);
            }

            // childCount is always the real child count, so children==null && childCount>0 means this node was
            // truncated by maxDepth -- distinguishable from a true leaf node (childCount of 0).
            var node = new
            {
                name = go.name,
                scene = go.scene.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                components = GetComponentTypeNames(go, componentBuffer),
                childCount,
                children
            };
            return node;
        }

        private static string[] GetComponentTypeNames(GameObject go, List<Component> componentBuffer)
        {
            componentBuffer.Clear();
            go.GetComponents(componentBuffer);

            var names = new List<string>(componentBuffer.Count);
            foreach (var component in componentBuffer)
            {
                if (component != null)
                    names.Add(component.GetType().Name);
            }

            return names.ToArray();
        }

        public static object SceneScreenshot(string filename = "screenshot.png", int width = 1920, int height = 1080, bool returnImage = false, int maxDimension = 1280)
        {
            // Strip all path components, to prevent writing outside Screenshots/
            filename = Path.GetFileName(filename);
            if (string.IsNullOrEmpty(filename)) filename = "screenshot";
            if (!Path.HasExtension(filename)) filename += ".png";
            var path = Path.Combine(Application.dataPath, "Screenshots", filename);
            var dir = Path.GetDirectoryName(path);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var gameView = VisualCaptureService.CompositedGameView();
            int viewWidth = gameView != null ? gameView.width : Mathf.RoundToInt(Handles.GetMainGameViewSize().x);
            int superSize = viewWidth > 0 ? Mathf.Max(1, width / viewWidth) : 1;
            // ScreenCapture.CaptureScreenshot captures the final composited Game View frame, and writes the PNG only on the *next frame*
            // (not synchronous). At this point the file isn't on disk yet, so an immediate Refresh would be a no-op; hence the asset import is deferred to
            // the next editor tick.
            ScreenCapture.CaptureScreenshot(path, superSize);
            EditorApplication.delayCall += () => AssetDatabase.Refresh();

            bool isPlaying = EditorApplication.isPlaying;
            string note = isPlaying
                ? "Game View captured (live runtime frame). The PNG is written ~1 frame later; if your immediate read fails, wait ~200ms and retry."
                : "Game View captured in Edit mode — this is the last rendered Game View frame and may be static or blank. Enter Play mode (editor action='play') for a live runtime frame. The PNG is written ~1 frame later; if your immediate read fails, wait ~200ms and retry.";

            var result = new Dictionary<string, object> { ["success"] = true, ["path"] = path, ["width"] = width, ["height"] = height, ["isPlaying"] = isPlaying, ["note"] = note };
            if (returnImage)
            {
                // The file is rendered at the requested supersize on the next frame. The immediate
                // preview samples the already composited Game View, bounded by the inline image limit.
                Texture2D liveTex = null;
                try
                {
                    liveTex = VisualCaptureService.ReadGameViewFrame(gameView, superSize, maxDimension);
                    if (liveTex == null || liveTex.width <= 0 || liveTex.height <= 0)
                    {
                        result["note"] = note + " returnImage capture unavailable (no Game View pixels to read); read the saved PNG at 'path' instead.";
                    }
                    else
                    {
                        var pngBytes = liveTex.EncodeToPNG();
                        var imageFields = ScreenshotImageEncoder.Encode(pngBytes, liveTex.width, liveTex.height, maxDimension, out var imageError);
                        if (imageError != null) return imageError;
                        foreach (var kv in imageFields) result[kv.Key] = kv.Value;
                        if (superSize > 1)
                            result["note"] = note + " The inline preview is scaled from the current Game View. The saved PNG uses native supersampling.";
                    }
                }
                finally
                {
                    if (liveTex != null) Object.DestroyImmediate(liveTex);
                }
            }

            return result;
        }

        public static object SceneGetLoaded()
        {
            var scenes = new System.Collections.Generic.List<object>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                scenes.Add(new
                {
                    name = scene.name,
                    path = scene.path,
                    isLoaded = scene.isLoaded,
                    isDirty = scene.isDirty,
                    isActive = scene == SceneManager.GetActiveScene(),
                    rootCount = scene.rootCount,
                    isPseudoScene = false
                });
            }

            // SceneManager never lists the DontDestroyOnLoad pseudo-scene; surface it when it has roots (Play mode only).
            var ddolRoots = GameObjectFinder.GetDontDestroyOnLoadRoots();
            if (ddolRoots.Count > 0)
            {
                scenes.Add(new
                {
                    name = GameObjectFinder.DontDestroyOnLoadSceneName,
                    path = string.Empty,
                    isLoaded = true,
                    isDirty = false,
                    isActive = false,
                    rootCount = ddolRoots.Count,
                    isPseudoScene = true
                });
            }

            return new { success = true, count = scenes.Count, scenes };
        }

        public static object SceneUnload(string sceneName)
        {
            if (Validate.Required(sceneName, "sceneName") is object reqErr) return reqErr;

            // Unloading saves a dirty scene first, and EditorSceneManager cannot save in Play Mode.
            if (IsPlaying)
                return new
                {
                    error = "Scenes cannot be unloaded in Play Mode.",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    suggestedFixes = new[]
                    {
                        new { action = "retry", skill = "editor", args = new { action = "stop" }, reason = "Exit Play Mode first, then unload the scene." }
                    }
                };

            Scene sceneToUnload = default;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.name == sceneName || scene.path.EndsWith(sceneName + ".unity"))
                {
                    sceneToUnload = scene;
                    break;
                }
            }

            if (!sceneToUnload.IsValid())
                return new { success = false, error = $"Scene '{sceneName}' not found in loaded scenes" };

            if (SceneManager.sceneCount <= 1)
                return new { success = false, error = "Cannot unload the only loaded scene" };

            // Closing a dirty scene whose save failed would silently drop its unsaved edits.
            if (sceneToUnload.isDirty && !EditorSceneManager.SaveScene(sceneToUnload))
                return SaveFailedError(sceneToUnload.path, "sceneName");

            if (!EditorSceneManager.CloseScene(sceneToUnload, true))
                return new { success = false, error = $"Unity refused to close scene '{sceneName}'." };
            return new { success = true, unloaded = sceneName };
        }

        public static object SceneSetActive(string sceneName)
        {
            if (Validate.Required(sceneName, "sceneName") is object reqErr) return reqErr;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.name == sceneName || scene.path.EndsWith(sceneName + ".unity"))
                {
                    if (!scene.isLoaded)
                        return new { success = false, error = $"Scene '{sceneName}' is not loaded" };

                    if (!SceneManager.SetActiveScene(scene))
                        return new { success = false, error = $"Unity refused to make scene '{sceneName}' active." };
                    return new { success = true, activeScene = scene.name };
                }
            }
            return new { success = false, error = $"Scene '{sceneName}' not found in loaded scenes" };
        }
        public static object SceneFindObjects(string namePattern = null, string tag = null, string componentType = null, int limit = 50)
        {
            IEnumerable<GameObject> objects = GameObjectFinder.GetSceneObjects();

            // An undefined tag makes CompareTag log an error and match nothing (the old try/catch around the lazy Where
            // never saw it), so it read as "no object has this tag"; check up front.
            if (!string.IsNullOrEmpty(tag))
            {
                if (!SkillsCommon.IsTagDefined(tag))
                    return SkillParamUtil.InvalidValueError(tag, "tag", UnityEditorInternal.InternalEditorUtility.tags);
                objects = objects.Where(go => go.CompareTag(tag));
            }

            if (!string.IsNullOrEmpty(namePattern))
                objects = objects.Where(go => go.name.IndexOf(namePattern, System.StringComparison.OrdinalIgnoreCase) >= 0);

            if (!string.IsNullOrEmpty(componentType))
            {
                var type = ComponentSkills.FindComponentType(componentType);
                if (type == null) return ComponentSkills.UnknownComponentTypeError(componentType, "componentType");
                objects = objects.Where(go => go.GetComponent(type) != null);
            }

            var results = GameObjectSkills.TakeWithTotal(objects, limit, out var total).Select(go => new {
                name = go.name, path = GameObjectFinder.GetCachedPath(go), entityId = UnityObjectIdUtility.GetEntityId(go), instanceId = UnityObjectIdUtility.GetObjectId(go),
                active = go.activeInHierarchy, tag = go.tag
            }).ToArray();

            return new { success = true, count = results.Length, totalMatched = total, truncated = total > results.Length, objects = results };
        }

        // SaveScene reports failure (read-only or locked file or folder) only through its bool; ignoring it
        // answered success for a scene that was never written.
        private static object SaveFailedError(string path, string parameter) => new
        {
            success = false,
            error = $"Unity could not save the scene to '{path}' (read-only or locked file or folder?); the Console has the reason.",
            parameter,
        };
    }
}

// Producer:Betsy
