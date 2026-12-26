using UnityEngine;
using UnityEditor;
using UnityEditorInternal;
using System;
using System.Collections.Generic;
using System.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Editor control skills: play mode, selection, tools.
    /// </summary>
    [InitializeOnLoad]
    public static class EditorSkills
    {
        internal static Func<bool> PlayingForTests;
        internal static Action<bool> SetPlayingForTests;
        internal static bool IsPlaying => PlayingForTests?.Invoke() ?? EditorApplication.isPlaying;

        private static void SetPlaying(bool value)
        {
            if (SetPlayingForTests != null) SetPlayingForTests(value);
            else EditorApplication.isPlaying = value;
        }

        static EditorSkills()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            RecoverStalePlaymodeStepJobs();
        }

        [UnitySkill("editor", "Inspect editor state or selection, control Play Mode, and read the persistent change journal.",
            Category = SkillCategory.Editor, Operation = SkillOperation.Query | SkillOperation.Execute,
            Tags = new[] { "editor", "selection", "playmode", "undo", "journal" })]
        [SkillAction("get_state", "Get current editor state, including domainReload timing (restartRecommended: reloads have slowed down and only restarting Unity resets them).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "isPlaying", "isPaused", "isCompiling", "unityVersion", "domainReload" })]
        [SkillAction("play", "Enter play mode. Warning: any unsaved scene changes made during Play mode will be lost when exiting.",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, SupportsDryRun = false, RiskLevel = "medium",
            Outputs = new[] { "mode", "jobId" })]
        [SkillAction("stop", "Exit play mode. Warning: any scene changes made during Play mode will be lost.",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, SupportsDryRun = false,
            Outputs = new[] { "mode" })]
        [SkillAction("pause", "Pause/unpause play mode",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, SupportsDryRun = false,
            Outputs = new[] { "paused" })]
        [SkillAction("step", "Advance Play Mode forward by N frames (1-100, default 1) using EditorApplication.Step; Unity automatically enters paused state as part of stepping. Requires Play Mode to already be active (call editor:play or play_scenario:play_capture first). Runs as an async job because each Step() call is only confirmed on a later Editor tick (verified via Time.frameCount before issuing the next one) rather than synchronously - poll job:status/job:wait with the returned jobId. The completed job's result contains framesCompleted, frameCount and isPaused.",
            Operation = SkillOperation.Execute, SupportsDryRun = false, RiskLevel = "low", Params = new[] { "frames" },
            Outputs = new[] { "jobId", "framesRequested" })]
        [SkillAction("inspect_playmode", "Inspect a GameObject's live runtime state: transform (position/rotation/scale), activeSelf/activeInHierarchy, and optionally one component's public fields and properties. Works during Play Mode (including while paused) and also in Edit Mode, where it returns editor-time values - check the isPlaying/isPaused flags in the response to know which. Combine with editor:step to assert state changes frame by frame.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "instanceId", "path", "componentType", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "transform", "activeSelf", "isPlaying", "isPaused", "component" })]
        [SkillAction("selection", "Get currently selected objects",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "count", "objects", "instanceId" })]
        [SkillAction("select", "Select a GameObject",
            Operation = SkillOperation.Execute, Params = new[] { "name", "instanceId", "path", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "selected" })]
        [SkillAction("undo", "Undo the last action (single step). For multiple undo steps use workflow:history_undo(steps=N). For workflow-level undo use workflow:undo_task.",
            Operation = SkillOperation.Execute, MutatesScene = true, Outputs = new[] { "message" })]
        [SkillAction("redo", "Redo the last undone action (single step). For multiple redo steps use workflow:history_redo(steps=N).",
            Operation = SkillOperation.Execute, MutatesScene = true, Outputs = new[] { "message" })]
        [SkillAction("context", "Get full editor context - selected GameObjects, selected assets, active scene, focused window. Use this to get current selection without searching.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "includeComponents", "includeChildren" },
            Outputs = new[] { "selectedGameObjects", "selectedAssets", "activeScene", "focusedWindow" })]
        [SkillAction("change_journal", "Read the persistent editor-change journal instead of parsing .unity YAML. Use after the user edited the project while the AI was away, after external file changes, or after asking the user to make manual Editor changes. Returns scene structure/property summaries and imported/deleted/moved asset paths newer than 'since'. Omit since (or pass 0) for retained history, then pass the returned cursor on the next call. types: all/scene/file/undo/lifecycle (comma-separated). source: all/editor/manual/rest. dropped is true when since is older than the retained window (500 entries); rebuild context with scene_query:context or scene:diff.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "since", "types", "source", "limit" },
            Outputs = new[] { "hasChanges", "cursor", "oldestSeq", "dropped", "truncated", "changes" })]
        [SkillAction("execute_menu", "Execute a Unity menu item",
            Operation = SkillOperation.Execute, MutatesScene = true, MayTriggerReload = true,
            Params = new[] { "menuPath" }, RequiredParams = new[] { "menuPath" }, Outputs = new[] { "executed" })]
        [SkillAction("tags", "Get all available tags",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Outputs = new[] { "tags" })]
        [SkillAction("layers", "Get all available layers",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Outputs = new[] { "layers" })]
        public static object ManageEditor(string action,
            int frames = 1, string name = null, int instanceId = 0, string path = null, string componentType = null,
            string entityId = null, bool includeComponents = false, bool includeChildren = false, long since = 0,
            string types = null, string source = "all", int limit = 100, string menuPath = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "get_state":
                    return EditorGetState();
                case "play":
                    return EditorPlay();
                case "stop":
                    return EditorStop();
                case "pause":
                    return EditorPause();
                case "step":
                    return EditorPlaymodeStep(frames);
                case "inspect_playmode":
                    return EditorPlaymodeInspect(name, instanceId, path, componentType, entityId);
                case "selection":
                    return EditorGetSelection();
                case "select":
                    return EditorSelect(name, instanceId, path, entityId);
                case "undo":
                    return EditorUndo();
                case "redo":
                    return EditorRedo();
                case "context":
                    return EditorGetContext(includeComponents, includeChildren);
                case "change_journal":
                    return EditorGetChanges(since, types, source, limit);
                case "execute_menu":
                    return EditorExecuteMenu(menuPath);
                case "tags":
                    return EditorGetTags();
                case "layers":
                    return EditorGetLayers();
                default:
                    return new { error = $"Unknown editor action: {action}." };
            }
        }

        [UnitySkill("play_scenario", "Run a runtime scenario with assertions or capture a fixed Play Mode observation window as an async job.",
            Category = SkillCategory.Editor, Operation = SkillOperation.Execute | SkillOperation.Analyze,
            Tags = new[] { "play", "runtime", "assert", "capture", "job" })]
        [SkillAction("run", "Run persisted assertions, waits, reads, invocations, UI interactions, inputs and frame captures. Optional filmstripPath composes capture_frame steps into one PNG.",
            Operation = SkillOperation.Execute | SkillOperation.Analyze, MutatesScene = true, MutatesAssets = true,
            MayTriggerReload = true, MayEnterPlayMode = true, RiskLevel = "high",
            Params = new[] { "steps", "executionMode", "timeoutSeconds", "filmstripPath", "captureOnFailure" }, RequiredParams = new[] { "steps" },
            Outputs = new[] { "jobId", "kind", "waitUrl" })]
        [SkillAction("play_capture", "Enter Play Mode, observe runtime errors for a fixed duration, optionally capture the Game View, then exit and return a job report.",
            Operation = SkillOperation.Execute | SkillOperation.Analyze, MayEnterPlayMode = true, SupportsDryRun = false,
            RiskLevel = "medium",
            Params = new[] { "durationSeconds", "captureScreenshot", "screenshotFilename", "maxErrors" },
            Outputs = new[] { "jobId", "kind", "durationSeconds", "captureScreenshot" })]
        [SkillAction("input_simulate", "In Play Mode, queue input on a virtual Keyboard, Mouse or Gamepad and remove the device after releasing it. Requires the Input System.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto, MutatesScene = true, LongRunning = true,
            Params = new[] { "device", "control", "value", "x", "y", "holdFrames", "holdMs" },
            RequiredParams = new[] { "device", "control" }, Outputs = new[] { "jobId", "kind", "waitUrl", "status" })]
        public static object ManagePlayScenario(string action,
            string steps = null, string executionMode = "play", int timeoutSeconds = 60, int durationSeconds = 10,
            bool captureScreenshot = false, string screenshotFilename = null, int maxErrors = 50,
            string filmstripPath = null, bool captureOnFailure = true, string device = null,
            [SkillParam("Input control on the device, such as space, leftButton, scroll, leftStick or leftTrigger.")]
            string control = null,
            [SkillParam("Scalar input value, default 1 (pressed). Use x and y for a Vector2 input.")]
            float? value = null, float? x = null, float? y = null, int? holdFrames = null, int? holdMs = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "run":
                    return RuntimeScenarioService.Start(steps, executionMode, timeoutSeconds, filmstripPath, captureOnFailure);
                case "play_capture":
                    return EditorPlayCapture(durationSeconds, captureScreenshot, screenshotFilename, maxErrors);
                case "input_simulate":
                    return InputSimulationService.Start(device, control, value, x, y, holdFrames, holdMs);
                default:
                    return new { error = $"Unknown play_scenario action: {action}." };
            }
        }

        public static object EditorRunScenario(string steps, string executionMode = "play", int timeoutSeconds = 60)
        {
            return RuntimeScenarioService.Start(steps, executionMode, timeoutSeconds);
        }

        public static object EditorPlay()
        {
            if (EditorApplication.isPlaying)
                return new { error = "Already in play mode: call editor:stop first, or continue with the running session." };

            var job = AsyncJobService.CreateJob(
                "playmode", "entering_play_mode", "Entering Play Mode.", false);
            EditorApplication.isPlaying = true;
            return new { success = true, mode = "playing", jobId = job.jobId };
        }

        public static object EditorPlayCapture(int durationSeconds = 10, bool captureScreenshot = false,
            string screenshotFilename = null, int maxErrors = 50)
        {
            return PlayCaptureService.Start(durationSeconds, captureScreenshot, screenshotFilename, maxErrors);
        }

        public static object EditorStop()
        {
            if (!IsPlaying)
                return new { error = "Not in play mode: nothing to stop. Call editor:play to enter Play Mode." };

            SetPlaying(false);
            return new { success = true, mode = "stopped" };
        }

        public static object EditorPause()
        {
            EditorApplication.isPaused = !EditorApplication.isPaused;
            return new { success = true, paused = EditorApplication.isPaused };
        }

        private const string PlaymodeStepJobKind = "playmode_step";
        private const int PlaymodeStepTimeoutSeconds = 10;

        public static object EditorPlaymodeStep(int frames = 1)
        {
            if (!EditorApplication.isPlaying)
                return new
                {
                    error = "Not in Play Mode. Frame stepping only works while Play Mode is already active.",
                    hint = "Call editor:play or play_scenario:play_capture first, then retry editor:step.",
                    suggestedSkills = new[] { "editor:play", "play_scenario:play_capture" }
                };

            var activeJob = BatchPersistence.ListJobs(100).FirstOrDefault(job =>
                job != null && string.Equals(job.kind, PlaymodeStepJobKind, StringComparison.OrdinalIgnoreCase) &&
                job.status != "completed" && job.status != "failed" && job.status != "cancelled");
            if (activeJob != null)
                return new { error = $"Another frame-step job is already active: {activeJob.jobId} ({activeJob.currentStage ?? activeJob.status}). Poll job:status with that jobId and wait for it to finish before stepping again." };

            var clampedFrames = Mathf.Clamp(frames, 1, 100);
            var startFrame = Time.frameCount;

            var job = AsyncJobService.CreateJob(
                PlaymodeStepJobKind, "stepping", $"Stepping Play Mode forward by {clampedFrames} frame(s).", true,
                metadata: new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["framesRequested"] = clampedFrames,
                    ["framesIssued"] = 0,
                    ["lastFrameCountAtIssue"] = (long)startFrame,
                    ["issuedAtUtcTicks"] = 0L,
                },
                resultData: new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["framesRequested"] = clampedFrames,
                    ["framesCompleted"] = 0,
                    ["frameCount"] = startFrame,
                    ["isPaused"] = EditorApplication.isPaused,
                });
            job.status = "running";
            BatchPersistence.UpsertJob(job);

            EditorApplication.CallbackFunction handler = null;
            handler = () => ProcessPlaymodeStepJob(job.jobId, handler);
            EditorApplication.update += handler;

            return new { success = true, status = "accepted", jobId = job.jobId, framesRequested = clampedFrames };
        }

        /// <summary>
        /// Advances one <see cref="PlaymodeStepJobKind"/> job per editor tick. Each call to
        /// <see cref="EditorApplication.Step"/> must first observe <see cref="Time.frameCount"/>
        /// pass the value recorded when it was issued, confirming the step actually landed, before
        /// issuing the next one — calling Step() repeatedly within the same tick is not guaranteed
        /// to take effect every time.
        /// </summary>
        private static void ProcessPlaymodeStepJob(string jobId, EditorApplication.CallbackFunction handler)
        {
            var job = BatchPersistence.GetJob(jobId);
            if (job == null || job.status == "completed" || job.status == "failed" || job.status == "cancelled")
            {
                EditorApplication.update -= handler;
                return;
            }

            if (!EditorApplication.isPlaying)
            {
                AsyncJobService.FailJob(jobId, "Play Mode was exited before frame stepping completed.", "failed_exited_play_mode", job.resultData);
                EditorApplication.update -= handler;
                return;
            }

            var framesRequested = GetMetaInt(job, "framesRequested", 1);
            var framesIssued = GetMetaInt(job, "framesIssued", 0);
            var lastFrameCountAtIssue = GetMetaLong(job, "lastFrameCountAtIssue", Time.frameCount);
            var currentFrame = Time.frameCount;

            if (framesIssued == 0)
            {
                EditorApplication.Step();
                job.metadata["framesIssued"] = 1;
                job.metadata["lastFrameCountAtIssue"] = (long)currentFrame;
                job.metadata["issuedAtUtcTicks"] = DateTime.UtcNow.Ticks;
                BatchPersistence.UpsertJob(job);
                return;
            }

            if (currentFrame <= lastFrameCountAtIssue)
            {
                var issuedAt = GetMetaLong(job, "issuedAtUtcTicks", DateTime.UtcNow.Ticks);
                if (DateTime.UtcNow.Ticks - issuedAt > PlaymodeStepTimeoutSeconds * TimeSpan.TicksPerSecond)
                {
                    AsyncJobService.FailJob(jobId, $"Unity did not advance the frame within {PlaymodeStepTimeoutSeconds}s.", "failed_step_timeout", job.resultData);
                    EditorApplication.update -= handler;
                }
                return;
            }

            // The frame count has passed the value recorded when issued, meaning the last Step() call took effect.
            if (framesIssued >= framesRequested)
            {
                job.resultData["framesCompleted"] = framesIssued;
                job.resultData["frameCount"] = currentFrame;
                job.resultData["isPaused"] = EditorApplication.isPaused;
                AsyncJobService.CompleteJob(jobId, $"Advanced Play Mode by {framesIssued} frame(s).", job.resultData);
                EditorApplication.update -= handler;
                return;
            }

            EditorApplication.Step();
            job.metadata["framesIssued"] = framesIssued + 1;
            job.metadata["lastFrameCountAtIssue"] = (long)currentFrame;
            job.metadata["issuedAtUtcTicks"] = DateTime.UtcNow.Ticks;
            job.resultData["framesCompleted"] = framesIssued;
            job.resultData["frameCount"] = currentFrame;
            BatchPersistence.UpsertJob(job);
        }

        private static int GetMetaInt(BatchJobRecord job, string key, int fallback)
        {
            if (job?.metadata == null || !job.metadata.TryGetValue(key, out var value) || value == null) return fallback;
            if (value is int i) return i;
            if (value is long l) return (int)l;
            return int.TryParse(value.ToString(), out var parsed) ? parsed : fallback;
        }

        private static long GetMetaLong(BatchJobRecord job, string key, long fallback)
        {
            if (job?.metadata == null || !job.metadata.TryGetValue(key, out var value) || value == null) return fallback;
            if (value is long l) return l;
            if (value is int i) return i;
            return long.TryParse(value.ToString(), out var parsed) ? parsed : fallback;
        }

        /// <summary>
        /// <summary>
        /// Step jobs are advanced by a dynamically subscribed <see cref="EditorApplication.update"/> handler
        /// (see <see cref="EditorPlaymodeStep"/>), and that subscription doesn't survive a domain reload. So any
        /// job left running before the reload is unconditionally marked as failed, giving callers polling
        /// job:status a terminal state instead of an indefinite hang.
        /// </summary>
        private static void RecoverStalePlaymodeStepJobs()
        {
            try
            {
                foreach (var job in BatchPersistence.ListJobs(100))
                {
                    if (job != null && string.Equals(job.kind, PlaymodeStepJobKind, StringComparison.OrdinalIgnoreCase) &&
                        job.status == "running")
                    {
                        AsyncJobService.FailJob(job.jobId,
                            "Frame stepping was interrupted by a domain reload or Editor restart before it finished.",
                            "failed_interrupted", job.resultData);
                    }
                }
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("[UnitySkills] EditorSkills stale playmode_step job recovery failed: " + ex);
            }
        }

        public static object EditorPlaymodeInspect(string name = null, int instanceId = 0, string path = null, string componentType = null, string entityId = null)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            var t = go.transform;
            object componentInfo = string.IsNullOrEmpty(componentType)
                ? null
                : ComponentSkills.ComponentGetProperties(name, instanceId, path, componentType);

            return new
            {
                success = true,
                gameObject = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go),
                activeSelf = go.activeSelf,
                activeInHierarchy = go.activeInHierarchy,
                transform = new
                {
                    position = new { x = t.position.x, y = t.position.y, z = t.position.z },
                    localPosition = new { x = t.localPosition.x, y = t.localPosition.y, z = t.localPosition.z },
                    rotation = new { x = t.eulerAngles.x, y = t.eulerAngles.y, z = t.eulerAngles.z },
                    localScale = new { x = t.localScale.x, y = t.localScale.y, z = t.localScale.z }
                },
                isPlaying = EditorApplication.isPlaying,
                isPaused = EditorApplication.isPaused,
                component = componentInfo
            };
        }

        public static object EditorSelect(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);

            return new { success = true, selected = go.name };
        }

        public static object EditorGetSelection()
        {
            var selected = Selection.gameObjects.Select(go => new
            {
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go)
            }).ToArray();

            return new { count = selected.Length, objects = selected };
        }

        public static object EditorUndo()
        {
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            Undo.FlushUndoRecordObjects();
            return new { success = true, message = "Undo performed" };
        }

        public static object EditorRedo()
        {
            Undo.FlushUndoRecordObjects();
            Undo.IncrementCurrentGroup();
            Undo.PerformRedo();
            Undo.FlushUndoRecordObjects();
            return new { success = true, message = "Redo performed" };
        }

        public static object EditorGetState()
        {
            return new
            {
                isPlaying = EditorApplication.isPlaying,
                isPaused = EditorApplication.isPaused,
                isCompiling = EditorApplication.isCompiling,
                timeSinceStartup = EditorApplication.timeSinceStartup,
                unityVersion = Application.unityVersion,
                platform = Application.platform.ToString(),
                domainReload = DomainReloadStats.Current
            };
        }

        public static object EditorGetChanges(long since = 0, string types = null, string source = "all", int limit = 100)
        {
            return EditorChangeTrackerService.ReadChanges(since, types, source, limit);
        }

        public static object EditorExecuteMenu(string menuPath)
        {
            var result = EditorApplication.ExecuteMenuItem(menuPath);
            if (!result)
                return new { error = $"Menu item not found or failed: {menuPath}. Use the full menu path as shown in the Editor menu bar, e.g. 'File/Save'." };

            return new { success = true, executed = menuPath };
        }

        public static object EditorGetTags()
        {
            return new { tags = InternalEditorUtility.tags };
        }

        public static object EditorGetLayers()
        {
            var layers = Enumerable.Range(0, 32)
                .Select(i => new { index = i, name = LayerMask.LayerToName(i) })
                .Where(l => !string.IsNullOrEmpty(l.name))
                .ToArray();

            return new { layers };
        }

        public static object EditorGetContext(bool includeComponents = false, bool includeChildren = false)
        {
            // 1. GameObjects selected in the Hierarchy
            var selectedGameObjects = Selection.gameObjects.Select(go =>
            {
                var info = new System.Collections.Generic.Dictionary<string, object>
                {
                    ["name"] = go.name,
                    ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                    ["instanceId"] = UnityObjectIdUtility.GetObjectId(go),
                    ["path"] = GameObjectFinder.GetPath(go),
                    ["tag"] = go.tag,
                    ["layer"] = LayerMask.LayerToName(go.layer),
                    ["isActive"] = go.activeSelf
                };

                if (includeComponents)
                {
                    info["components"] = go.GetComponents<Component>()
                        .Where(c => c != null)
                        .Select(c => c.GetType().Name)
                        .ToArray();
                }

                if (includeChildren && go.transform.childCount > 0)
                {
                    var children = new System.Collections.Generic.List<object>();
                    foreach (Transform child in go.transform)
                    {
                        children.Add(new { name = child.name, entityId = UnityObjectIdUtility.GetEntityId(child.gameObject), instanceId = UnityObjectIdUtility.GetObjectId(child.gameObject) });
                    }
                    info["children"] = children;
                }

                return info;
            }).ToArray();

            // 2. Assets selected in the Project window (via GUID)
            var selectedAssets = Selection.assetGUIDs.Select(guid =>
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var assetType = AssetDatabase.GetMainAssetTypeAtPath(path);
                return new
                {
                    guid,
                    path,
                    type = assetType?.Name ?? "Unknown",
                    isFolder = AssetDatabase.IsValidFolder(path)
                };
            }).ToArray();

            // 3. The current active scene
            var activeScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();

            // 4. The focused window
            var focusedWindow = EditorWindow.focusedWindow;

            return new
            {
                success = true,
                selectedGameObjects = new
                {
                    count = selectedGameObjects.Length,
                    objects = selectedGameObjects
                },
                selectedAssets = new
                {
                    count = selectedAssets.Length,
                    assets = selectedAssets
                },
                activeScene = new
                {
                    name = activeScene.name,
                    path = activeScene.path,
                    isDirty = activeScene.isDirty
                },
                focusedWindow = focusedWindow?.GetType().Name ?? "None",
                isPlaying = EditorApplication.isPlaying,
                isCompiling = EditorApplication.isCompiling
            };
        }

    }
}

// Producer:Betsy
