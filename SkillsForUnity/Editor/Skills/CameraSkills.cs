using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Camera &amp; Visual Capture skills (<c>camera</c>, <c>visual_capture</c>):
    /// manage Game Cameras, Scene View navigation/shading, EditorPrefs-persisted bookmarks,
    /// and Game View / Camera / Scene View screenshots.
    /// </summary>
    public static partial class CameraSkills
    {
        public sealed class ContactCamera
        {
            public string name { get; set; }
            public string path { get; set; }
            public int instanceId { get; set; }
            public string entityId { get; set; }
            public string label { get; set; }
        }

        private const string BookmarksPrefsKey = "UnitySkills_Bookmarks";
        private static readonly string[] ValidCameraActions =
        {
            "create", "get_info", "list", "configure", "delete",
            "sceneview_control", "sceneview_shading", "bookmark", "bookmark_set", "bookmark_goto", "bookmark_list", "bookmark_delete"
        };
        private static readonly string[] ValidVisualCaptureActions =
            { "screenshot", "sceneview_screenshot", "contact_sheet", "diff", "filmstrip", "editor_window" };
        private static readonly string[] ValidSceneViewModes = { "get_info", "set_transform", "look_at", "align_to_object" };
        private static readonly string[] ValidBookmarkOps = { "set", "goto", "list" };
        private static readonly string[] ValidScreenshotSources = { "camera", "game_view" };

        private static readonly Dictionary<string, DrawCameraMode> ShadingModeMap =
            new Dictionary<string, DrawCameraMode>(StringComparer.OrdinalIgnoreCase)
            {
                ["Shaded"] = DrawCameraMode.Textured,
                ["Textured"] = DrawCameraMode.Textured,
                ["Wireframe"] = DrawCameraMode.Wireframe,
                ["ShadedWireframe"] = DrawCameraMode.TexturedWire,
                ["TexturedWire"] = DrawCameraMode.TexturedWire,
                ["ShadowCascades"] = DrawCameraMode.ShadowCascades,
                ["RenderPaths"] = DrawCameraMode.RenderPaths,
                ["AlphaChannel"] = DrawCameraMode.AlphaChannel,
                ["Overdraw"] = DrawCameraMode.Overdraw,
                ["Mipmaps"] = DrawCameraMode.Mipmaps,
                ["DeferredDiffuse"] = DrawCameraMode.DeferredDiffuse,
                ["DeferredSpecular"] = DrawCameraMode.DeferredSpecular,
                ["DeferredSmoothness"] = DrawCameraMode.DeferredSmoothness,
                ["DeferredNormal"] = DrawCameraMode.DeferredNormal,
                ["ValidateAlbedo"] = DrawCameraMode.ValidateAlbedo,
                ["ValidateMetalSpecular"] = DrawCameraMode.ValidateMetalSpecular,
                ["BakedLightmap"] = DrawCameraMode.BakedLightmap,
                ["Normal"] = DrawCameraMode.Normal,
                ["Systems"] = DrawCameraMode.Systems,
                ["Clustering"] = DrawCameraMode.Clustering,
                ["LitClustering"] = DrawCameraMode.LitClustering,
            };

        private class PersistedBookmark
        {
            public string[] selectedEntityIds;
            public int[] selectedInstanceIds;
            public bool hasSceneView;
            public float pivotX;
            public float pivotY;
            public float pivotZ;
            public float rotX;
            public float rotY;
            public float rotZ;
            public float rotW = 1f;
            public float size = 5f;
            public string note;
            public string createdAt;
        }

        [UnitySkill("camera",
            "Manage Game Cameras, Scene View navigation/shading, and Scene View bookmarks via action (create, get_info, list, configure, delete, sceneview_control, sceneview_shading, bookmark_set, bookmark_goto, bookmark_list, bookmark_delete). Locates Game Cameras by entityId > instanceId > path > name.",
            Category = SkillCategory.Camera,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Execute,
            Tags = new[] { "camera", "scene-view", "fov", "projection", "culling-mask", "shading", "bookmark" },
            Outputs = new[] { "name" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a new Game Camera GameObject at world position (x, y, z), optionally adding an AudioListener.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "x", "y", "z", "addAudioListener" },
            Outputs = new[] { "name", "entityId", "instanceId" })]
        [SkillAction("get_info",
            "Get Game Camera properties (when target name/entityId/instanceId/path is supplied) or Scene View viewport camera info (when sceneView=true or no target locator is supplied).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "sceneView" },
            Outputs = new[] { "name", "fieldOfView", "nearClipPlane", "farClipPlane", "orthographic", "orthographicSize", "depth", "cullingMask", "clearFlags", "backgroundColor", "rect", "position", "rotation", "pivot", "size" })]
        [SkillAction("list",
            "List all Game Cameras in the scene ordered by depth.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            Outputs = new[] { "count", "cameras" })]
        [SkillAction("configure",
            "Configure Game Camera properties in one call: fieldOfView, clip planes, depth, clearFlags, backgroundColor (bgR/G/B/A), cullingMask (layerNames), and orthographic/orthographicSize. Validates clearFlags and layerNames before writing and echoes all camera properties plus applied.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "fieldOfView", "nearClipPlane", "farClipPlane", "depth", "clearFlags", "bgR", "bgG", "bgB", "bgA", "layerNames", "orthographic", "orthographicSize" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "applied", "fieldOfView", "nearClipPlane", "farClipPlane", "orthographic", "orthographicSize", "depth", "cullingMask", "layers", "clearFlags", "backgroundColor", "rect" })]
        [SkillAction("delete",
            "Delete a Game Camera GameObject from the scene (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true, RiskLevel = "medium",
            Params = new string[0],
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "deleted" })]
        [SkillAction("sceneview_control",
            "Control the editor Scene View camera (mode: set_transform, look_at, align_to_object, or get_info; auto-inferred from parameters when omitted).",
            Operation = SkillOperation.Modify | SkillOperation.Execute, Mode = SkillMode.FullAuto, RiskLevel = "low",
            Params = new[] { "mode", "posX", "posY", "posZ", "rotX", "rotY", "rotZ", "size", "instant", "x", "y", "z" },
            Outputs = new[] { "message", "pivot", "rotation", "size", "orthographic", "position" })]
        [SkillAction("sceneview_shading",
            "Get or set the editor Scene View shading/draw mode (e.g. Shaded, Wireframe, ShadedWireframe, Overdraw, Mipmaps, BakedLightmap, ShadowCascades). Omit drawMode to read current mode.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto, RiskLevel = "low",
            Params = new[] { "drawMode" },
            Outputs = new[] { "drawMode", "section", "validModes" })]
        [SkillAction("bookmark",
            "Manage persistent Scene View + selection bookmarks stored in EditorPrefs (operation: set, goto, list [default]).",
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Execute,
            Mode = SkillMode.FullAuto, RiskLevel = "low",
            Params = new[] { "operation", "bookmarkName", "note" },
            Outputs = new[] { "bookmark", "selectedCount", "hasSceneView", "restoredSelection", "count", "bookmarks" })]
        [SkillAction("bookmark_set", "Save the current Scene View and selection as a persistent bookmark.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            Params = new[] { "bookmarkName", "note" }, RequiredParams = new[] { "bookmarkName" },
            Outputs = new[] { "bookmark", "selectedCount", "hasSceneView", "note" })]
        [SkillAction("bookmark_goto", "Restore the Scene View and selection recorded in a persistent bookmark.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            RequiredParams = new[] { "bookmarkName" }, Outputs = new[] { "bookmark", "restoredSelection", "note" })]
        [SkillAction("bookmark_delete",
            "Delete a persistent Scene View bookmark (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto, RiskLevel = "low",
            Params = new[] { "bookmarkName" },
            RequiredParams = new[] { "bookmarkName" },
            Outputs = new[] { "deleted" })]
        [SkillAction("bookmark_list", "List persistent Scene View and selection bookmarks.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "count", "bookmarks" })]
        public static object ManageCamera(
            [SkillParam("Action: create, get_info, list, configure, delete, sceneview_control, sceneview_shading, bookmark_set, bookmark_goto, bookmark_list, bookmark_delete, or bookmark.")]
            string action,
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            // create / sceneview_control look_at coords
            float? x = null, float? y = null, float? z = null,
            bool addAudioListener = false,
            // get_info option
            [SkillParam("When true on get_info, returns the editor Scene View viewport camera instead of a Game Camera.")]
            bool sceneView = false,
            // configure params
            [SkillParam("Vertical field of view in degrees; ignored by orthographic cameras.")]
            float? fieldOfView = null,
            float? nearClipPlane = null, float? farClipPlane = null,
            float? depth = null,
            [SkillParam("Skybox, SolidColor (or Color), Depth or Nothing (case-insensitive).")]
            string clearFlags = null,
            [SkillParam("bgR/bgG/bgB/bgA: background colour as 0-1 floats; omitted channels keep their value.")]
            float? bgR = null, float? bgG = null, float? bgB = null, float? bgA = null,
            [SkillParam("Comma-separated defined layer names for cullingMask (configure).")]
            string layerNames = null,
            bool? orthographic = null,
            float? orthographicSize = null,
            // sceneview_control params
            [SkillParam("Scene View control mode: set_transform, look_at, align_to_object, or get_info (auto-inferred when omitted).")]
            string mode = null,
            [SkillParam("Scene View pivot world point (posX/posY/posZ, not the eye position).")]
            float? posX = null, float? posY = null, float? posZ = null,
            [SkillParam("Scene View direction as Euler angles in degrees.")]
            float? rotX = null, float? rotY = null, float? rotZ = null,
            [SkillParam("Scene View size/zoom (default 5 on set_transform).")]
            float? size = null,
            [SkillParam("true: applied immediately and read back; false: animated.")]
            bool instant = true,
            // sceneview_shading param
            [SkillParam("Scene View shading mode: Shaded, Wireframe, ShadedWireframe, Overdraw, Mipmaps, BakedLightmap, ShadowCascades, etc. Omit to read current mode.")]
            string drawMode = null,
            // bookmark params
            [SkillParam("Bookmark operation: set, goto, list (default), or delete.")]
            string operation = null,
            string bookmarkName = null,
            string note = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return CameraCreate(
                        string.IsNullOrWhiteSpace(name) ? "New Camera" : name,
                        x ?? 0f, y ?? 1f, z ?? -10f,
                        addAudioListener);

                case "get_info":
                {
                    bool hasTarget = !string.IsNullOrWhiteSpace(name) || instanceId != 0 ||
                                     !string.IsNullOrWhiteSpace(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);
                    if (sceneView || !hasTarget)
                        return CameraGetInfo();
                    return CameraGetProperties(name, instanceId, path, entityId);
                }

                case "list":
                    return CameraList();

                case "configure":
                    return CameraConfigure(name, instanceId, path, entityId,
                        fieldOfView, nearClipPlane, farClipPlane, depth, clearFlags,
                        bgR, bgG, bgB, bgA, layerNames, orthographic, orthographicSize);

                case "delete":
                    return CameraDelete(name, instanceId, path, entityId);

                case "sceneview_control":
                    return SceneViewControl(mode, name, instanceId, path, entityId,
                        posX, posY, posZ, rotX, rotY, rotZ, size, instant, x, y, z);

                case "sceneview_shading":
                    return SceneViewShading(drawMode);

                case "bookmark":
                    if (string.Equals(operation?.Trim(), "delete", StringComparison.OrdinalIgnoreCase))
                        return Newtonsoft.Json.Linq.JObject.Parse(SkillErrorResponse.Build(
                            SkillErrorCode.SemanticInvalid, "Use camera action 'bookmark_delete' to delete a bookmark.",
                            skill: "camera", suggestedFixes: new[]
                            {
                                new SuggestedFix { action = "retry", skill = "camera", args = new { action = "bookmark_delete" }, reason = "Bookmark deletion requires the delete action's permission gate." }
                            }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));
                    return ManageBookmark(operation, bookmarkName, note);

                case "bookmark_set":
                    return ManageBookmark("set", bookmarkName, note);

                case "bookmark_goto":
                    return ManageBookmark("goto", bookmarkName, null);

                case "bookmark_delete":
                    return ManageBookmark("delete", bookmarkName, null);

                case "bookmark_list":
                    return ManageBookmark("list", null, null);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidCameraActions);
            }
        }

        [UnitySkill("visual_capture",
            "Capture and compare Unity views. Render camera screenshots, Scene View, Game View, and EditorWindow panels, annotate visible objects, compose a multi-angle contact sheet or Play Mode filmstrip, and diff PNG pixels.",
            Category = SkillCategory.Camera,
            Operation = SkillOperation.Execute,
            Tags = new[] { "screenshot", "capture", "render", "png", "gameview", "scene-view", "editor-window", "visual" },
            Outputs = new[] { "path", "width", "height" },
            MutatesAssets = true,
            RiskLevel = "low")]
        [SkillAction("screenshot",
            "Capture a screenshot from a Game Camera (source='camera', or whenever name/entityId/instanceId/path is supplied) or the composited Game View (source='game_view', default when no camera locator is supplied). Set returnImage=true for base64 PNG output.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "source", "name", "entityId", "instanceId", "path", "savePath", "filename", "width", "height", "returnImage", "maxDimension", "annotate", "synchronous" },
            Outputs = new[] { "path", "width", "height", "isPlaying", "note", "imageBase64", "imageWidth", "imageHeight", "imageBytes", "marks", "marksTruncated" })]
        [SkillAction("sceneview_screenshot",
            "Capture the Editor Scene View (with grid/gizmos/selection overlays when includeOverlays=true, auto-falling back to a clean offscreen render). Saved under Assets/Screenshots/. Set returnImage=true for base64 PNG output.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "filename", "includeOverlays", "returnImage", "maxDimension", "annotate" },
            Outputs = new[] { "path", "width", "height", "mode", "note", "imageBase64", "imageWidth", "imageHeight", "imageBytes", "marks", "marksTruncated" })]
        [SkillAction("contact_sheet",
            "Render four to six labeled camera angles into one PNG. Frame a target's bounds or the scene (preset 4-view or 6-view), or pass a cameras array. Supports numbered annotations.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto, MutatesAssets = true,
            Params = new[] { "preset", "cameras", "name", "entityId", "instanceId", "path", "width", "height", "filename", "savePath", "annotate", "returnImage", "maxDimension" },
            Outputs = new[] { "path", "width", "height", "panels", "marks", "marksTruncated", "imageBase64", "imageWidth", "imageHeight" })]
        [SkillAction("diff",
            "Compare two equal-size PNGs. Return the fraction of changed pixels and the change bounds. Supply savePath or returnImage for a highlighted diff.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.FullAuto, MutatesAssets = true,
            Params = new[] { "beforePath", "afterPath", "threshold", "savePath", "returnImage", "maxDimension" },
            RequiredParams = new[] { "beforePath", "afterPath" },
            Outputs = new[] { "changedPixels", "totalPixels", "differenceRate", "changedBounds", "width", "height", "path", "imageBase64", "imageWidth", "imageHeight" })]
        [SkillAction("filmstrip",
            "Sample four to eight rendered Game View frames in Play Mode and save a labeled filmstrip PNG. Poll the returned jobId.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto, MutatesAssets = true, LongRunning = true,
            Params = new[] { "frameCount", "frameInterval", "timePoints", "filename", "savePath", "maxDimension" },
            Outputs = new[] { "status", "jobId", "kind", "waitUrl" })]
        [SkillAction("editor_window",
            "Capture an EditorWindow (Console, Inspector, Profiler, custom windows, etc.) via GUIView.GrabPixels, or list open windows when listWindows=true or windowTitle/windowType are omitted. Works unfocused without OS screen-recording permission.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "windowTitle", "windowType", "listWindows", "activateTab", "restoreTab", "savePath", "filename", "returnImage", "maxDimension" },
            Outputs = new[] { "action", "windowTitle", "windowType", "width", "height", "scale", "path", "imageBase64", "imageWidth", "imageHeight", "imageBytes", "count", "windows" })]
        public static object VisualCapture(
            [SkillParam("Action: screenshot, sceneview_screenshot, contact_sheet, diff, filmstrip, or editor_window.")]
            string action,
            [SkillParam("Capture source for screenshot: 'camera' (offscreen RenderTexture from a Game Camera) or 'game_view' (composited Game View). Defaults to 'camera' if a camera locator is supplied, otherwise 'game_view'.")]
            string source = null,
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string of a Game Camera (preferred when known).")]
            string entityId = null,
            [SkillParam("Project asset path for source='camera' screenshots (default Assets/screenshot.png).")]
            string savePath = null,
            [SkillParam("Bare filename under Assets/Screenshots/ for game_view or sceneview_screenshot.")]
            string filename = null,
            int width = 1920,
            int height = 1080,
            bool includeOverlays = true,
            [SkillParam("When true, include base64-encoded PNG pixels (imageBase64/imageWidth/imageHeight/imageBytes) in the response.")]
            bool returnImage = false,
            [SkillParam("Longest side limit (256-4096) for inline PNGs, contact sheets, and filmstrips.")]
            int maxDimension = 1280,
            [SkillParam("Numbered marks: none, bounds, ui_rects, colliders, or navmesh.")]
            string annotate = "none",
            [SkillParam("Contact sheet preset: 4-view (front, side, top, iso) or 6-view.")]
            string preset = "4-view",
            [SkillParam("Custom contact sheet: array of 4-6 camera objects with name/path/entityId and optional label.")]
            ContactCamera[] cameras = null,
            string beforePath = null,
            string afterPath = null,
            [SkillParam("Maximum tolerated difference per RGBA channel (0-255).")]
            int threshold = 0,
            int frameCount = 4,
            [SkillParam("Number of rendered frames between filmstrip samples when timePoints is omitted.")]
            int frameInterval = 10,
            [SkillParam("Four to eight increasing elapsed times in seconds, overriding frameCount and frameInterval.")]
            float[] timePoints = null,
            [SkillParam("Capture the Game View PNG synchronously from the current composited frame.")]
            bool synchronous = false,
            [SkillParam("Target EditorWindow title text (case-insensitive exact then substring match) for action='editor_window'.")]
            string windowTitle = null,
            [SkillParam("Target EditorWindow C# type name (short or full, case-insensitive exact then substring match) for action='editor_window'.")]
            string windowType = null,
            [SkillParam("When true on action='editor_window' (or when both windowTitle and windowType are omitted), list open EditorWindows instead of capturing.")]
            bool listWindows = false,
            [SkillParam("When true (default), temporarily select an inactive docked tab before capturing action='editor_window'.")]
            bool activateTab = true,
            [SkillParam("When true (default), restore the previously selected DockArea tab after capturing an inactive tab.")]
            bool restoreTab = true)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;
            if (!CaptureMarks.TryParse(annotate, out var annotation, out var annotationError))
                return annotationError;

            switch (action.Trim().ToLowerInvariant())
            {
                case "screenshot":
                {
                    bool hasLocator = !string.IsNullOrWhiteSpace(name) || instanceId != 0 ||
                                      !string.IsNullOrWhiteSpace(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);
                    string resolvedSource;
                    if (string.IsNullOrWhiteSpace(source))
                    {
                        resolvedSource = hasLocator ? "camera" : "game_view";
                    }
                    else
                    {
                        var norm = source.Trim().ToLowerInvariant();
                        if (norm == "gameview") norm = "game_view";
                        if (norm != "camera" && norm != "game_view")
                            return SkillParamUtil.InvalidValueError(source, "source", ValidScreenshotSources);
                        resolvedSource = norm;
                    }

                    if (resolvedSource == "camera")
                    {
                        if (!hasLocator)
                        {
                            var mainCam = Camera.main;
                            if (mainCam == null)
                                return new { error = "No camera locator provided and no MainCamera found in the scene." };
                            entityId = UnityObjectIdUtility.GetEntityId(mainCam.gameObject);
                        }
                        var targetSavePath = !string.IsNullOrWhiteSpace(savePath)
                            ? savePath
                            : (!string.IsNullOrWhiteSpace(filename) ? "Assets/Screenshots/" + System.IO.Path.GetFileName(filename) : "Assets/screenshot.png");
                        return CaptureCameraScreenshot(targetSavePath, width, height, name, instanceId, path,
                            returnImage, maxDimension, entityId, annotation);
                    }

                    var targetFilename = !string.IsNullOrWhiteSpace(filename)
                        ? filename
                        : (string.IsNullOrWhiteSpace(savePath) ? "screenshot.png" : null);
                    return VisualCaptureService.GameViewImage(savePath, targetFilename, annotation, returnImage,
                        maxDimension, width, height);
                }

                case "sceneview_screenshot":
                    return CaptureSceneViewScreenshot(
                        string.IsNullOrWhiteSpace(filename) ? "sceneview.png" : filename,
                        includeOverlays,
                        returnImage,
                        maxDimension,
                        annotation);
                case "contact_sheet":
                    return VisualCaptureService.ContactSheet(preset, cameras, name, path, instanceId, entityId,
                        savePath, filename, width, height, annotation, returnImage, maxDimension);
                case "diff":
                    return VisualCaptureService.Diff(beforePath, afterPath, threshold, savePath, returnImage, maxDimension);
                case "filmstrip":
                    return FilmstripService.Start(savePath, filename, frameCount, frameInterval, timePoints, maxDimension);
                case "editor_window":
                    return VisualCaptureService.EditorWindowImage(
                        windowTitle, windowType, listWindows, activateTab, restoreTab,
                        savePath, filename, returnImage, maxDimension);
                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidVisualCaptureActions);
            }
        }

        // ============================================================
        // Action implementations (public static helpers for tests & sibling skills)
        // ============================================================

        private static object SceneViewControl(string mode, string name, int instanceId, string path, string entityId,
            float? posX, float? posY, float? posZ, float? rotX, float? rotY, float? rotZ,
            float? size, bool instant, float? x, float? y, float? z)
        {
            string resolvedMode;
            if (string.IsNullOrWhiteSpace(mode))
            {
                bool hasTarget = !string.IsNullOrWhiteSpace(name) || instanceId != 0 ||
                                 !string.IsNullOrWhiteSpace(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);
                bool hasTransform = posX.HasValue || posY.HasValue || posZ.HasValue ||
                                    rotX.HasValue || rotY.HasValue || rotZ.HasValue || size.HasValue;
                bool hasLookAt = x.HasValue || y.HasValue || z.HasValue;

                if (hasTarget) resolvedMode = "align_to_object";
                else if (hasTransform) resolvedMode = "set_transform";
                else if (hasLookAt) resolvedMode = "look_at";
                else resolvedMode = "get_info";
            }
            else
            {
                resolvedMode = mode.Trim().ToLowerInvariant();
            }

            switch (resolvedMode)
            {
                case "get_info":
                    return CameraGetInfo();
                case "align_to_object":
                    return CameraAlignViewToObject(name, instanceId, path, entityId);
                case "look_at":
                    return CameraLookAt(x ?? 0f, y ?? 0f, z ?? 0f);
                case "set_transform":
                {
                    var sv = SceneView.lastActiveSceneView;
                    if (sv == null)
                        return new { error = "No active Scene View found" };
                    var curPivot = sv.pivot;
                    var curRot = sv.rotation.eulerAngles;
                    return CameraSetTransform(
                        posX ?? curPivot.x, posY ?? curPivot.y, posZ ?? curPivot.z,
                        rotX ?? curRot.x, rotY ?? curRot.y, rotZ ?? curRot.z,
                        size ?? 5f,
                        instant);
                }
                default:
                    return SkillParamUtil.InvalidValueError(mode, "mode", ValidSceneViewModes);
            }
        }

        private static object SceneViewShading(string drawMode)
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null)
                return new { error = "No active Scene View found" };

            var validModes = ShadingModeMap.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
            if (string.IsNullOrWhiteSpace(drawMode))
            {
                return new
                {
                    success = true,
                    drawMode = sv.cameraMode.drawMode.ToString(),
                    section = sv.cameraMode.section,
                    validModes
                };
            }

            if (!ShadingModeMap.TryGetValue(drawMode.Trim(), out var parsedMode) &&
                !Enum.TryParse<DrawCameraMode>(drawMode.Trim(), true, out parsedMode))
            {
                return SkillParamUtil.InvalidValueError(drawMode, "drawMode", validModes);
            }

            sv.cameraMode = SceneView.GetBuiltinCameraMode(parsedMode);
            sv.Repaint();
            return new
            {
                success = true,
                drawMode = sv.cameraMode.drawMode.ToString(),
                section = sv.cameraMode.section,
                validModes
            };
        }

        private static Dictionary<string, PersistedBookmark> LoadBookmarks()
        {
            var raw = EditorPrefs.GetString(BookmarksPrefsKey, string.Empty);
            if (string.IsNullOrWhiteSpace(raw))
                return new Dictionary<string, PersistedBookmark>(StringComparer.Ordinal);
            try
            {
                return JsonConvert.DeserializeObject<Dictionary<string, PersistedBookmark>>(raw, SkillsCommon.JsonSettings)
                    ?? new Dictionary<string, PersistedBookmark>(StringComparer.Ordinal);
            }
            catch (Exception)
            {
                return new Dictionary<string, PersistedBookmark>(StringComparer.Ordinal);
            }
        }

        private static void SaveBookmarks(Dictionary<string, PersistedBookmark> bookmarks)
        {
            var json = JsonConvert.SerializeObject(bookmarks, Formatting.None, SkillsCommon.JsonSettings);
            EditorPrefs.SetString(BookmarksPrefsKey, json);
        }

        private static object ManageBookmark(string operation, string bookmarkName, string note)
        {
            var op = string.IsNullOrWhiteSpace(operation)
                ? (string.IsNullOrWhiteSpace(bookmarkName) ? "list" : "goto")
                : operation.Trim().ToLowerInvariant();

            switch (op)
            {
                case "set":
                {
                    if (string.IsNullOrEmpty(bookmarkName))
                        return new { success = false, error = "bookmarkName is required" };

                    var bookmarks = LoadBookmarks();
                    var entry = new PersistedBookmark
                    {
                        selectedEntityIds = UnityObjectIdUtility.GetSelectionEntityIds(),
                        selectedInstanceIds = UnityObjectIdUtility.GetSelectionObjectIds(),
                        note = note,
                        createdAt = DateTime.Now.ToString("HH:mm:ss")
                    };

                    var sv = SceneView.lastActiveSceneView;
                    if (sv != null)
                    {
                        entry.hasSceneView = true;
                        entry.pivotX = sv.pivot.x;
                        entry.pivotY = sv.pivot.y;
                        entry.pivotZ = sv.pivot.z;
                        entry.rotX = sv.rotation.x;
                        entry.rotY = sv.rotation.y;
                        entry.rotZ = sv.rotation.z;
                        entry.rotW = sv.rotation.w;
                        entry.size = sv.size;
                    }

                    bookmarks[bookmarkName] = entry;
                    SaveBookmarks(bookmarks);

                    return new
                    {
                        success = true,
                        bookmark = bookmarkName,
                        selectedCount = (entry.selectedEntityIds ?? Array.Empty<string>()).Length,
                        hasSceneView = entry.hasSceneView,
                        note
                    };
                }

                case "goto":
                {
                    if (string.IsNullOrEmpty(bookmarkName))
                        return new { success = false, error = "bookmarkName is required" };

                    var bookmarks = LoadBookmarks();
                    if (!bookmarks.TryGetValue(bookmarkName, out var entry))
                        return new { success = false, error = $"Bookmark '{bookmarkName}' not found" };

                    var validEntityIds = (entry.selectedEntityIds ?? Array.Empty<string>())
                        .Where(id => UnityObjectIdUtility.EntityIdToObject(id) != null)
                        .ToArray();
                    int restoredCount;
                    if (validEntityIds.Length > 0 || entry.selectedEntityIds != null)
                    {
                        UnityObjectIdUtility.SetSelectionEntityIds(validEntityIds);
                        restoredCount = validEntityIds.Length;
                    }
                    else
                    {
                        var validIds = (entry.selectedInstanceIds ?? Array.Empty<int>())
                            .Where(id => UnityObjectIdUtility.ObjectIdToObject(id) != null)
                            .ToArray();
                        UnityObjectIdUtility.SetSelectionObjectIds(validIds);
                        restoredCount = validIds.Length;
                    }

                    if (entry.hasSceneView)
                    {
                        var sv = SceneView.lastActiveSceneView;
                        if (sv != null)
                        {
                            sv.pivot = new Vector3(entry.pivotX, entry.pivotY, entry.pivotZ);
                            sv.rotation = new Quaternion(entry.rotX, entry.rotY, entry.rotZ, entry.rotW);
                            sv.size = entry.size;
                            sv.Repaint();
                        }
                    }

                    return new
                    {
                        success = true,
                        bookmark = bookmarkName,
                        restoredSelection = restoredCount,
                        note = entry.note
                    };
                }

                case "list":
                {
                    var bookmarks = LoadBookmarks();
                    var list = bookmarks.Select(kv => new
                    {
                        name = kv.Key,
                        selectedCount = (kv.Value.selectedEntityIds ?? Array.Empty<string>()).Length > 0
                            ? kv.Value.selectedEntityIds.Length
                            : (kv.Value.selectedInstanceIds ?? Array.Empty<int>()).Length,
                        hasSceneView = kv.Value.hasSceneView,
                        note = kv.Value.note,
                        createdAt = kv.Value.createdAt
                    }).ToList();
                    return new { success = true, count = list.Count, bookmarks = list };
                }

                case "delete":
                {
                    if (string.IsNullOrEmpty(bookmarkName))
                        return new { success = false, error = "bookmarkName is required" };
                    var bookmarks = LoadBookmarks();
                    if (bookmarks.Remove(bookmarkName))
                    {
                        SaveBookmarks(bookmarks);
                        return new { success = true, deleted = bookmarkName };
                    }
                    return new { success = false, error = $"Bookmark '{bookmarkName}' not found" };
                }

                default:
                    return SkillParamUtil.InvalidValueError(operation, "operation", ValidBookmarkOps);
            }
        }

    }
}

// Producer:Betsy
