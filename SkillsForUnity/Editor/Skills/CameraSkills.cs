using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills.Internal
{
    /// <summary>
    /// PNG downsampling + base64 encoding shared by the screenshot skills that support
    /// <c>returnImage=true</c> (camera_screenshot, camera_sceneview_screenshot, scene_screenshot):
    /// lets AI clients without filesystem access pull pixels directly from the
    /// REST response instead of having to read the file saved at <c>path</c>.
    /// </summary>
    internal static class ScreenshotImageEncoder
    {
        internal const int MinMaxDimension = 256;
        internal const int MaxMaxDimension = 4096;

        // PNG to base64 inflates size by roughly 1.33x; this cap keeps the response well below
        // SkillsHttpServer's own 10MB request body cap (MaxBodySizeBytes).
        internal const int MaxBase64Bytes = 8 * 1024 * 1024;

        internal static int ClampMaxDimension(int maxDimension) =>
            Mathf.Clamp(maxDimension, MinMaxDimension, MaxMaxDimension);

        /// <summary>
        /// Encodes an already-captured PNG as base64; downsamples first if either dimension
        /// exceeds <paramref name="maxDimension"/>. Reuses <paramref name="pngBytes"/> directly
        /// when no scaling is needed, avoiding a decode-then-encode round trip.
        /// On success returns fields to merge into the caller's response (imageBase64/imageWidth/
        /// imageHeight/imageBytes); on failure returns null and sets <paramref name="error"/> to a
        /// response-shaped error object — the caller's saved file is unaffected; only the
        /// returnImage portion of the payload fails.
        /// </summary>
        internal static Dictionary<string, object> Encode(byte[] pngBytes, int width, int height, int maxDimension, out object error)
        {
            error = null;
            if (pngBytes == null || pngBytes.Length == 0 || width <= 0 || height <= 0)
            {
                error = new { error = "No captured pixels available to encode for returnImage." };
                return null;
            }

            var clamp = ClampMaxDimension(maxDimension);
            var outBytes = pngBytes;
            int outW = width, outH = height;

            if (width > clamp || height > clamp)
            {
                Texture2D src = null, scaled = null;
                try
                {
                    src = new Texture2D(2, 2);
                    src.LoadImage(pngBytes); // This resizes src to the PNG's own dimensions

                    float scale = (float)clamp / Mathf.Max(src.width, src.height);
                    int dstW = Mathf.Max(1, Mathf.RoundToInt(src.width * scale));
                    int dstH = Mathf.Max(1, Mathf.RoundToInt(src.height * scale));

                    scaled = Downscale(src, dstW, dstH);
                    outBytes = scaled.EncodeToPNG();
                    outW = scaled.width;
                    outH = scaled.height;
                }
                finally
                {
                    if (src != null) Object.DestroyImmediate(src);
                    if (scaled != null) Object.DestroyImmediate(scaled);
                }
            }

            var base64 = System.Convert.ToBase64String(outBytes);
            if (base64.Length > MaxBase64Bytes)
            {
                error = new
                {
                    error = $"Encoded image too large ({base64.Length} base64 bytes > {MaxBase64Bytes}). The screenshot file was already saved to disk; retry returnImage with a smaller maxDimension, or omit returnImage and read the file instead.",
                    errorCode = "IMAGE_TOO_LARGE"
                };
                return null;
            }

            return new Dictionary<string, object>
            {
                ["imageBase64"] = base64,
                ["imageWidth"] = outW,
                ["imageHeight"] = outH,
                ["imageBytes"] = outBytes.Length
            };
        }

        private static Texture2D Downscale(Texture2D src, int dstW, int dstH)
        {
            var rt = RenderTexture.GetTemporary(dstW, dstH, 0, RenderTextureFormat.ARGB32);
            var prevActive = RenderTexture.active;
            try
            {
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var dst = new Texture2D(dstW, dstH, TextureFormat.RGB24, false);
                dst.ReadPixels(new Rect(0, 0, dstW, dstH), 0, 0);
                dst.Apply();
                return dst;
            }
            finally
            {
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Camera &amp; Visual Capture skills (<c>camera</c>, <c>visual_capture</c>):
    /// manage Game Cameras, Scene View navigation/shading, EditorPrefs-persisted bookmarks,
    /// and Game View / Camera / Scene View screenshots.
    /// </summary>
    public static class CameraSkills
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

        public static object CameraConfigure(
            string name = null, int instanceId = 0, string path = null, string entityId = null,
            float? fieldOfView = null, float? nearClipPlane = null, float? farClipPlane = null,
            float? depth = null, string clearFlags = null,
            float? bgR = null, float? bgG = null, float? bgB = null, float? bgA = null,
            string layerNames = null, bool? orthographic = null, float? orthographicSize = null)
        {
            var (cam, err) = GameObjectFinder.FindComponentOrError<Camera>(name, instanceId, path, entityId: entityId);
            if (err != null) return err;

            if (!SkillParamUtil.TryParseOptionalEnum<CameraClearFlags>(clearFlags, "clearFlags", out var cf, out var cfError))
                return cfError;

            int? parsedMask = null;
            if (layerNames != null)
            {
                if (Validate.Required(layerNames, "layerNames") is object layerNamesErr) return layerNamesErr;
                int mask = 0;
                foreach (var ln in layerNames.Split(','))
                {
                    var trimmed = ln.Trim();
                    var layer = LayerMask.NameToLayer(trimmed);
                    if (layer < 0)
                        return SkillParamUtil.InvalidValueError(trimmed, "layerNames", SkillsCommon.DefinedLayerNames());
                    mask |= 1 << layer;
                }
                parsedMask = mask;
            }

            WorkflowManager.SnapshotObject(cam);
            Undo.RecordObject(cam, "Configure Camera");

            var applied = new List<string>();
            if (fieldOfView.HasValue) { cam.fieldOfView = fieldOfView.Value; applied.Add("fieldOfView"); }
            if (nearClipPlane.HasValue) { cam.nearClipPlane = nearClipPlane.Value; applied.Add("nearClipPlane"); }
            if (farClipPlane.HasValue) { cam.farClipPlane = farClipPlane.Value; applied.Add("farClipPlane"); }
            if (depth.HasValue) { cam.depth = depth.Value; applied.Add("depth"); }
            if (cf.HasValue) { cam.clearFlags = cf.Value; applied.Add("clearFlags"); }
            if (bgR.HasValue || bgG.HasValue || bgB.HasValue || bgA.HasValue)
            {
                var c = cam.backgroundColor;
                cam.backgroundColor = new Color(bgR ?? c.r, bgG ?? c.g, bgB ?? c.b, bgA ?? c.a);
                if (bgR.HasValue) applied.Add("bgR");
                if (bgG.HasValue) applied.Add("bgG");
                if (bgB.HasValue) applied.Add("bgB");
                if (bgA.HasValue) applied.Add("bgA");
            }
            if (parsedMask.HasValue)
            {
                cam.cullingMask = parsedMask.Value;
                applied.Add("layerNames");
            }
            if (orthographic.HasValue) { cam.orthographic = orthographic.Value; applied.Add("orthographic"); }
            if (orthographicSize.HasValue) { cam.orthographicSize = orthographicSize.Value; applied.Add("orthographicSize"); }

            var layers = SkillsCommon.DefinedLayerNames()
                .Where(n => (cam.cullingMask & (1 << LayerMask.NameToLayer(n))) != 0)
                .ToArray();

            return new
            {
                success = true,
                name = cam.gameObject.name,
                applied = applied.ToArray(),
                fieldOfView = cam.fieldOfView,
                nearClipPlane = cam.nearClipPlane,
                farClipPlane = cam.farClipPlane,
                orthographic = cam.orthographic,
                orthographicSize = cam.orthographicSize,
                depth = cam.depth,
                cullingMask = cam.cullingMask,
                layers,
                clearFlags = cam.clearFlags.ToString(),
                backgroundColor = new { r = cam.backgroundColor.r, g = cam.backgroundColor.g, b = cam.backgroundColor.b, a = cam.backgroundColor.a },
                rect = new { x = cam.rect.x, y = cam.rect.y, w = cam.rect.width, h = cam.rect.height }
            };
        }

        public static object CameraDelete(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (cam, err) = GameObjectFinder.FindComponentOrError<Camera>(name, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var go = cam.gameObject;
            var deletedName = go.name;
            WorkflowManager.SnapshotObject(go, SnapshotType.Deleted);
            Undo.DestroyObjectImmediate(go);
            GameObjectFinder.InvalidateCache();
            return new { success = true, deleted = deletedName };
        }

        public static object CameraAlignViewToObject(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.AlignViewToObject(go.transform);
                return new { success = true, message = $"Aligned view to {go.name}" };
            }
            
            return new { error = "No active Scene View found" };
        }

        public static object CameraGetInfo()
        {
            if (SceneView.lastActiveSceneView != null)
            {
                var cam = SceneView.lastActiveSceneView.camera;
                return new
                {
                    position = new { x = cam.transform.position.x, y = cam.transform.position.y, z = cam.transform.position.z },
                    rotation = new { x = cam.transform.eulerAngles.x, y = cam.transform.eulerAngles.y, z = cam.transform.eulerAngles.z },
                    pivot = new { x = SceneView.lastActiveSceneView.pivot.x, y = SceneView.lastActiveSceneView.pivot.y, z = SceneView.lastActiveSceneView.pivot.z },
                    size = SceneView.lastActiveSceneView.size,
                    orthographic = SceneView.lastActiveSceneView.orthographic
                };
            }
            return new { error = "No active Scene View found" };
        }

        public static object CameraSetTransform(
            float posX, float posY, float posZ,
            float rotX, float rotY, float rotZ,
            float size = 5f,
            bool instant = true)
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null)
                return new { error = "No active Scene View found" };

            var pivot = new Vector3(posX, posY, posZ);
            var rotation = Quaternion.Euler(rotX, rotY, rotZ);

            // 5-arg overload (bugs.md B12): the 3-arg one this used to call is an *animated* move,
            // so instant=true never actually applied instantly and camera_get_info right after could
            // read a mid-animation value.
            sv.LookAt(pivot, rotation, size, sv.orthographic, instant);
            sv.Repaint();

            if (instant)
            {
                // Not camera.transform.position: that's a Camera component render artifact that only
                // updates on the next repaint, not immediately after LookAt returns.
                var eye = sv.pivot - sv.rotation * Vector3.forward * sv.cameraDistance;
                return new
                {
                    success = true,
                    message = "Scene View camera updated",
                    pivot = new { x = sv.pivot.x, y = sv.pivot.y, z = sv.pivot.z },
                    rotation = new { x = sv.rotation.eulerAngles.x, y = sv.rotation.eulerAngles.y, z = sv.rotation.eulerAngles.z },
                    size = sv.size,
                    orthographic = sv.orthographic,
                    instant = true,
                    cameraPosition = new { x = eye.x, y = eye.y, z = eye.z },
                };
            }

            var requestedRotation = rotation.eulerAngles;
            return new
            {
                success = true,
                message = "Scene View camera updated",
                pivot = new { x = pivot.x, y = pivot.y, z = pivot.z },
                rotation = new { x = requestedRotation.x, y = requestedRotation.y, z = requestedRotation.z },
                size = Mathf.Abs(size),
                orthographic = sv.orthographic,
                instant = false,
                animating = true,
            };
        }

        public static object CameraLookAt(float x, float y, float z)
        {
             var sv = SceneView.lastActiveSceneView;
             if (sv == null)
                return new { error = "No active Scene View found" };

             // Same 5-arg fix as camera_set_transform, so an immediately-following read is consistent.
             sv.LookAt(new Vector3(x, y, z), sv.rotation, sv.size, sv.orthographic, true);
             sv.Repaint();

             return new
             {
                success = true,
                pivot = new { x = sv.pivot.x, y = sv.pivot.y, z = sv.pivot.z },
                rotation = new { x = sv.rotation.eulerAngles.x, y = sv.rotation.eulerAngles.y, z = sv.rotation.eulerAngles.z },
                size = sv.size,
             };
        }

        public static object CameraCreate(string name = "New Camera", float x = 0, float y = 1, float z = -10, bool addAudioListener = false)
        {
            var go = new GameObject(name);
            var cam = go.AddComponent<Camera>();
            if (addAudioListener) go.AddComponent<AudioListener>();
            go.transform.position = new Vector3(x, y, z);
            Undo.RegisterCreatedObjectUndo(go, "Create Camera");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            return new { success = true, name = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), instanceId = UnityObjectIdUtility.GetObjectId(go) };
        }

        public static object CameraGetProperties(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (cam, err) = GameObjectFinder.FindComponentOrError<Camera>(name, instanceId, path, entityId: entityId);
            if (err != null) return err;
            return new
            {
                success = true, name = cam.gameObject.name,
                fieldOfView = cam.fieldOfView, nearClipPlane = cam.nearClipPlane, farClipPlane = cam.farClipPlane,
                orthographic = cam.orthographic, orthographicSize = cam.orthographicSize,
                depth = cam.depth, cullingMask = cam.cullingMask,
                clearFlags = cam.clearFlags.ToString(),
                backgroundColor = new { r = cam.backgroundColor.r, g = cam.backgroundColor.g, b = cam.backgroundColor.b, a = cam.backgroundColor.a },
                rect = new { x = cam.rect.x, y = cam.rect.y, w = cam.rect.width, h = cam.rect.height }
            };
        }

        public static object CameraSetProperties(
            string name = null, int instanceId = 0, string path = null,
            float? fieldOfView = null,
            float? nearClipPlane = null, float? farClipPlane = null,
            float? depth = null,
            string clearFlags = null,
            float? bgR = null, float? bgG = null, float? bgB = null, float? bgA = null, string entityId = null)
        {
            var (cam, err) = GameObjectFinder.FindComponentOrError<Camera>(name, instanceId, path, entityId: entityId);
            if (err != null) return err;

            // All values must be parsed before touching the camera: otherwise an invalid
            // clearFlags would be silently dropped while the numeric parameters in the same
            // call still get written.
            if (!SkillParamUtil.TryParseOptionalEnum<CameraClearFlags>(clearFlags, "clearFlags", out var cf, out var cfError))
                return cfError;

            WorkflowManager.SnapshotObject(cam);
            Undo.RecordObject(cam, "Set Camera Properties");

            var applied = new List<string>();
            if (fieldOfView.HasValue) { cam.fieldOfView = fieldOfView.Value; applied.Add("fieldOfView"); }
            if (nearClipPlane.HasValue) { cam.nearClipPlane = nearClipPlane.Value; applied.Add("nearClipPlane"); }
            if (farClipPlane.HasValue) { cam.farClipPlane = farClipPlane.Value; applied.Add("farClipPlane"); }
            if (depth.HasValue) { cam.depth = depth.Value; applied.Add("depth"); }
            if (cf.HasValue) { cam.clearFlags = cf.Value; applied.Add("clearFlags"); }
            if (bgR.HasValue || bgG.HasValue || bgB.HasValue || bgA.HasValue)
            {
                var c = cam.backgroundColor;
                cam.backgroundColor = new Color(bgR ?? c.r, bgG ?? c.g, bgB ?? c.b, bgA ?? c.a);
                // "applied" lists the parameter names, and the parameter names are these four
                // channels, not the aggregated "backgroundColor"; reporting the aggregate name
                // would leave callers checking "did what I sent come back unchanged" unable to match it up.
                if (bgR.HasValue) applied.Add("bgR");
                if (bgG.HasValue) applied.Add("bgG");
                if (bgB.HasValue) applied.Add("bgB");
                if (bgA.HasValue) applied.Add("bgA");
            }

            return new
            {
                success = true,
                name = cam.gameObject.name,
                applied = applied.ToArray(),
                fieldOfView = cam.fieldOfView,
                nearClipPlane = cam.nearClipPlane,
                farClipPlane = cam.farClipPlane,
                orthographic = cam.orthographic,
                orthographicSize = cam.orthographicSize,
                depth = cam.depth,
                cullingMask = cam.cullingMask,
                clearFlags = cam.clearFlags.ToString(),
                backgroundColor = new { r = cam.backgroundColor.r, g = cam.backgroundColor.g, b = cam.backgroundColor.b, a = cam.backgroundColor.a },
                rect = new { x = cam.rect.x, y = cam.rect.y, w = cam.rect.width, h = cam.rect.height }
            };
        }

        public static object CameraSetCullingMask(string layerNames, string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            if (Validate.Required(layerNames, "layerNames") is object layerNamesErr) return layerNamesErr;
            var (cam, err) = GameObjectFinder.FindComponentOrError<Camera>(name, instanceId, path, entityId: entityId);
            if (err != null) return err;

            // All layer names must be resolved before touching the mask. For a name that isn't
            // defined in the Tags & Layers window, LayerMask.NameToLayer returns -1; silently
            // skipping it would let a typo produce success:true with cullingMask 0 (or missing
            // exactly one bit), with no way to see that the name never took effect.
            int mask = 0;
            foreach (var ln in layerNames.Split(','))
            {
                var trimmed = ln.Trim();
                var layer = LayerMask.NameToLayer(trimmed);
                if (layer < 0)
                    return SkillParamUtil.InvalidValueError(trimmed, "layerNames", SkillsCommon.DefinedLayerNames());
                mask |= 1 << layer;
            }

            WorkflowManager.SnapshotObject(cam);
            Undo.RecordObject(cam, "Set Culling Mask");
            cam.cullingMask = mask;

            var layers = SkillsCommon.DefinedLayerNames().Where(n => (cam.cullingMask & (1 << LayerMask.NameToLayer(n))) != 0).ToArray();
            return new { success = true, cullingMask = cam.cullingMask, layers };
        }

        public static object CameraScreenshot(string savePath = "Assets/screenshot.png", int width = 1920, int height = 1080, string name = null, int instanceId = 0, string path = null, bool returnImage = false, int maxDimension = 1280, string entityId = null)
            => CaptureCameraScreenshot(savePath, width, height, name, instanceId, path, returnImage, maxDimension,
                entityId, CaptureAnnotation.None);

        private static object CaptureCameraScreenshot(string savePath, int width, int height, string name,
            int instanceId, string path, bool returnImage, int maxDimension, string entityId, CaptureAnnotation annotation)
        {
            var (camera, error) = GameObjectFinder.FindComponentOrError<Camera>(name, instanceId, path, entityId: entityId);
            if (error != null) return error;
            savePath = VisualCaptureService.NormalizeProjectPath(savePath);
            if (Validate.SafePath(savePath, "savePath") is object pathError) return pathError;
            if (!savePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) savePath += ".png";
            return VisualCaptureService.CameraImage(camera, savePath, width, height, annotation, returnImage, maxDimension);
        }

        public static object CameraSceneViewScreenshot(string filename = "sceneview.png", bool includeOverlays = true, bool returnImage = false, int maxDimension = 1280)
            => CaptureSceneViewScreenshot(filename, includeOverlays, returnImage, maxDimension, CaptureAnnotation.None);

        private static object CaptureSceneViewScreenshot(string filename, bool includeOverlays, bool returnImage,
            int maxDimension, CaptureAnnotation annotation)
        {
            var sv = SceneView.lastActiveSceneView;
            if (sv == null || sv.camera == null)
                return new { error = "No active Scene View found. Open a Scene View window (Window > General > Scene)." };

            if (annotation != CaptureAnnotation.None)
            {
                if (VisualCaptureService.GetOutputPath(null, filename, "sceneview", out var outputPath) is object pathError)
                    return pathError;
                var fields = new Dictionary<string, object>
                {
                    ["mode"] = "offscreen_clean",
                    ["note"] = "Annotations use the Scene View camera viewport."
                };
                return VisualCaptureService.CameraImage(sv.camera, outputPath, Mathf.Max(1, sv.camera.pixelWidth),
                    Mathf.Max(1, sv.camera.pixelHeight), annotation, returnImage, maxDimension, fields);
            }

            // Same safety handling as scene_screenshot: strip all path components, force .png,
            // always save under Assets/Screenshots/.
            filename = System.IO.Path.GetFileName(filename);
            if (string.IsNullOrEmpty(filename)) filename = "sceneview";
            if (!System.IO.Path.HasExtension(filename)) filename += ".png";
            var path = System.IO.Path.Combine(Application.dataPath, "Screenshots", filename);
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);

            string mode = null;
            string note = null;
            int outW = 0, outH = 0;

            // Path 2 (default): reflect into the internal ReadScreenPixel to capture the full
            // Scene View, including grid / gizmos.
            if (includeOverlays)
            {
                var (ok, w, h, err) = TryCaptureSceneViewScreen(sv, path);
                if (ok)
                {
                    mode = "screen_with_overlays";
                    outW = w; outH = h;
                    note = "Full editor Scene View (grid, gizmos, selection highlight). Reads the on-screen window, so the Scene View must be visible and unobscured.";
                }
                else
                {
                    note = $"Overlay capture unavailable ({err}); fell back to a clean offscreen render.";
                }
            }

            // Path 1 (fallback / includeOverlays=false): do a clean offscreen render with the
            // Scene View camera.
            if (mode == null)
            {
                var (w, h) = CaptureSceneViewCameraOffscreen(sv, path);
                mode = "offscreen_clean";
                outW = w; outH = h;
                if (note == null)
                    note = "Clean scene render from the Scene View camera angle (no grid/gizmos).";
            }

            // The write above is synchronous to disk; refresh AssetDatabase on the next tick so
            // the file shows up in the Project window.
            EditorApplication.delayCall += () => AssetDatabase.Refresh();

            var normalizedPath = VisualCaptureService.NormalizeProjectPath(path);
            var result = new Dictionary<string, object> { ["success"] = true, ["path"] = normalizedPath, ["width"] = outW, ["height"] = outH, ["mode"] = mode, ["note"] = note };
            if (returnImage)
            {
                byte[] pngBytes;
                try { pngBytes = System.IO.File.ReadAllBytes(path); }
                catch (System.Exception e) { return new { error = $"Scene View screenshot was saved but could not be read back for returnImage: {e.Message}" }; }

                var imageFields = ScreenshotImageEncoder.Encode(pngBytes, outW, outH, maxDimension, out var imageError);
                if (imageError != null) return imageError;
                foreach (var kv in imageFields) result[kv.Key] = kv.Value;
            }
            return result;
        }

        // Path 2: read the Scene View window's actual on-screen pixels directly (includes grid /
        // gizmos / selection highlight). Reflects into the internal API
        // UnityEditorInternal.InternalEditorUtility.ReadScreenPixel, so the assembly still
        // compiles on Unity versions lacking that internal API (graceful runtime degradation).
        private static (bool ok, int width, int height, string error) TryCaptureSceneViewScreen(SceneView sv, string path)
        {
            Texture2D tex = null;
            try
            {
                var ieuType = System.Type.GetType("UnityEditorInternal.InternalEditorUtility, UnityEditor");
                var method = ieuType?.GetMethod("ReadScreenPixel",
                    new[] { typeof(Vector2), typeof(int), typeof(int) });
                if (method == null)
                    return (false, 0, 0, "ReadScreenPixel not available in this Unity version");

                // ReadScreenPixel wants logical (point) coordinates, not physical pixels — never
                // scale the window rect with EditorGUIUtility.pixelsPerPoint.
                var ew = (EditorWindow)sv;
                var pos = ew.position;
                int w = (int)pos.width;
                int h = (int)pos.height;
                if (w <= 0 || h <= 0)
                    return (false, 0, 0, "invalid window size");

                var pixels = method.Invoke(null, new object[] { new Vector2(pos.x, pos.y), w, h }) as Color[];
                if (pixels == null || pixels.Length < w * h)
                    return (false, 0, 0, "empty or short pixel buffer (window may be hidden)");

                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.SetPixels(pixels);
                tex.Apply();
                System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
                return (true, w, h, null);
            }
            catch (System.Exception e)
            {
                return (false, 0, 0, e.GetType().Name + ": " + e.Message);
            }
            finally
            {
                if (tex != null) Object.DestroyImmediate(tex);
            }
        }

        // Path 1: render the Scene View camera to an offscreen RenderTexture (clean image, no
        // editor overlays), the same approach used by camera_screenshot's offscreen render.
        private static (int width, int height) CaptureSceneViewCameraOffscreen(SceneView sv, string path)
        {
            var cam = sv.camera;
            // The camera's pixel size is the actual viewport size (excludes the toolbar);
            // offscreen rendering with it keeps the correct aspect ratio.
            int w = Mathf.Max(1, cam.pixelWidth);
            int h = Mathf.Max(1, cam.pixelHeight);

            var texture = VisualCaptureService.RenderCamera(cam, w, h);
            try { System.IO.File.WriteAllBytes(path, texture.EncodeToPNG()); }
            finally { Object.DestroyImmediate(texture); }
            return (w, h);
        }

        public static object CameraSetOrthographic(bool orthographic, float? orthographicSize = null, string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (cam, err) = GameObjectFinder.FindComponentOrError<Camera>(name, instanceId, path, entityId: entityId);
            if (err != null) return err;
            WorkflowManager.SnapshotObject(cam);
            Undo.RecordObject(cam, "Set Orthographic");
            cam.orthographic = orthographic;
            if (orthographicSize.HasValue) cam.orthographicSize = orthographicSize.Value;
            return new { success = true, orthographic, orthographicSize = cam.orthographicSize };
        }

        public static object CameraList()
        {
            var cameras = FindHelper.FindAll<Camera>();
            var list = cameras.Select(c => new
            {
                name = c.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(c.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(c.gameObject),
                path = GameObjectFinder.GetPath(c.gameObject),
                depth = c.depth, orthographic = c.orthographic, enabled = c.enabled
            }).OrderBy(c => c.depth).ToArray();
            return new { count = list.Length, cameras = list };
        }
    }
}

// Producer:Betsy
