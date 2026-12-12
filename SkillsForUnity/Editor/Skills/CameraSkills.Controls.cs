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
    public static partial class CameraSkills
    {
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
