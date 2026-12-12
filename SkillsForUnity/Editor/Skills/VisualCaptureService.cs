using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    internal static class VisualCaptureService
    {
        private const int MaxPngDimension = ScreenshotImageEncoder.MaxMaxDimension;
        private const int MaxPngBytes = 80 * 1024 * 1024;
        private static readonly byte[] PngSignature = { 137, 80, 78, 71, 13, 10, 26, 10 };
        private static readonly Type PlayModeView = typeof(EditorWindow).Assembly.GetType("UnityEditor.PlayModeView");
        private static readonly MethodInfo MainPlayModeView = PlayModeView?.GetMethod("GetMainPlayModeView",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo RenderPlayModeView = PlayModeView?.GetMethod("RenderView",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(Vector2), typeof(bool) }, null);
        private static readonly PropertyInfo PlayModeViewTargetSize = PlayModeView?.GetProperty("targetSize",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly MethodInfo MainPlayModeViewTargetSize = PlayModeView?.GetMethod("GetMainPlayModeViewTargetSize",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo GameViewTarget = PlayModeView?.GetField("m_TargetTexture",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo EditorWindowParentField = typeof(EditorWindow).GetField("m_Parent",
            BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly Type ViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.View");
        private static readonly PropertyInfo ViewScreenPositionProp = ViewType?.GetProperty("screenPosition",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly Type GuiViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GUIView");
        private static readonly MethodInfo GuiViewRepaintImmediatelyMethod = GuiViewType?.GetMethod("RepaintImmediately",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        private static readonly MethodInfo GuiViewGrabPixelsMethod = GuiViewType?.GetMethod("GrabPixels",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(RenderTexture), typeof(Rect) }, null);
        private static readonly Type HostViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.HostView");
        private static readonly PropertyInfo HostViewActualViewProp = HostViewType?.GetProperty("actualView",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly Type DockAreaType = typeof(EditorWindow).Assembly.GetType("UnityEditor.DockArea");
        private static readonly FieldInfo DockAreaPanesField = DockAreaType?.GetField("m_Panes",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly PropertyInfo DockAreaSelectedProp = DockAreaType?.GetProperty("selected",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        internal static Camera GameViewCamera() => Camera.allCameras
            .Where(camera => camera.targetTexture == null && camera.targetDisplay == 0)
            .OrderByDescending(camera => camera.depth).FirstOrDefault();

        private static Camera[] GameViewCamerasAscending() => Camera.allCameras
            .Where(camera => camera != null && camera.isActiveAndEnabled && camera.targetTexture == null && camera.targetDisplay == 0)
            .OrderBy(camera => camera.depth)
            .ToArray();

        internal static object ContactSheet(string preset, CameraSkills.ContactCamera[] cameras, string name, string path, int instanceId,
            string entityId, string savePath, string filename, int width, int height,
            CaptureAnnotation annotate, bool returnImage, int maxDimension)
        {
            if (GetOutputPath(savePath, filename, "contact-sheet", out string outputPath) is object error)
                return error;
            if (ValidSize(width, height) is object sizeError)
                return sizeError;

            var resolved = new List<(Camera camera, string label)>();
            Bounds bounds = default;
            bool custom = cameras != null;
            if (custom)
            {
                if (cameras.Length < 4 || cameras.Length > 6)
                    return Invalid("cameras", "Supply four to six cameras for a contact sheet.");
                foreach (var input in cameras)
                {
                    if (input == null || (string.IsNullOrWhiteSpace(input.name) && string.IsNullOrWhiteSpace(input.path) &&
                        input.instanceId == 0 && !UnityObjectIdUtility.IsGivenEntityId(input.entityId)))
                        return Invalid("cameras", "Supply a name, path, or entityId for every camera.");
                    var (camera, cameraError) = GameObjectFinder.FindComponentOrError<Camera>(
                        input.name, input.instanceId, input.path, entityId: input.entityId);
                    if (cameraError != null) return cameraError;
                    resolved.Add((camera, string.IsNullOrWhiteSpace(input.label) ? camera.name : input.label));
                }
            }
            else
            {
                string normalized = preset?.Trim().ToLowerInvariant() ?? "4-view";
                if (normalized != "4-view" && normalized != "6-view")
                    return SkillParamUtil.InvalidValueError(preset, "preset", new[] { "4-view", "6-view" });
                if (TargetBounds(name, path, instanceId, entityId, out bounds) is object boundsError)
                    return boundsError;
                foreach (var label in normalized == "6-view"
                    ? new[] { "Front", "Side", "Top", "Iso", "Back", "Other Side" }
                    : new[] { "Front", "Side", "Top", "Iso" })
                    resolved.Add((null, label));
            }

            if (!HasGraphics)
                return GraphicsUnavailable();

            int columns = resolved.Count == 4 ? 2 : 3;
            const int rows = 2;
            var tile = PanelSize(width, height, columns, rows, maxDimension);
            var sheet = new CapturePixels(tile.x * columns, tile.y * rows);
            var marks = new List<CaptureMark>();
            var panels = new List<object>();
            bool truncated = false;
            GameObject temporary = null;
            try
            {
                Camera temporaryCamera = null;
                if (!custom)
                {
                    temporary = new GameObject("UnitySkills Contact Sheet Camera") { hideFlags = HideFlags.HideAndDontSave };
                    temporaryCamera = temporary.AddComponent<Camera>();
                    temporaryCamera.enabled = false;
                    temporaryCamera.clearFlags = CameraClearFlags.SolidColor;
                    temporaryCamera.backgroundColor = new Color(.18f, .20f, .24f);
                }
                for (int index = 0; index < resolved.Count; index++)
                {
                    var (camera, label) = resolved[index];
                    if (camera == null)
                    {
                        camera = temporaryCamera;
                        Frame(camera, bounds, index, (float)tile.x / tile.y);
                    }

                    var rect = TileRect(index, columns, tile);
                    var texture = RenderCamera(camera, tile.x, tile.y, image =>
                    {
                        sheet.Blit(CapturePixels.FromTexture(image), rect);
                        truncated |= CaptureMarks.Draw(sheet, rect, camera, false, annotate, marks, index + 1);
                    });
                    Object.DestroyImmediate(texture);
                    sheet.Label(label, rect.x + 4, rect.y + 4, rect);
                    panels.Add(new { panel = index + 1, label, rect = new[] { rect.x, rect.y, rect.width, rect.height } });
                }
            }
            finally
            {
                if (temporary != null) Object.DestroyImmediate(temporary);
            }

            var fields = new Dictionary<string, object> { ["panels"] = panels };
            if (annotate != CaptureAnnotation.None)
            {
                fields["marks"] = marks;
                fields["marksTruncated"] = truncated;
            }
            return WritePixels(sheet, outputPath, returnImage, maxDimension, fields);
        }

        private static object TargetBounds(string name, string path, int instanceId, string entityId, out Bounds bounds)
        {
            bounds = new Bounds(Vector3.zero, Vector3.one * 2);
            GameObject target = null;
            if (!string.IsNullOrWhiteSpace(name) || !string.IsNullOrWhiteSpace(path) || instanceId != 0 ||
                UnityObjectIdUtility.IsGivenEntityId(entityId))
            {
                var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
                if (error != null) return error;
                target = go;
                bounds.center = target.transform.position;
            }
            bool found = false;
            var renderers = target != null ? target.GetComponentsInChildren<Renderer>() : FindHelper.FindAll<Renderer>();
            foreach (var renderer in renderers)
            {
                if (!renderer.enabled || renderer.forceRenderingOff)
                    continue;
                if (found)
                    bounds.Encapsulate(renderer.bounds);
                else
                    bounds = renderer.bounds;
                found = true;
            }
            return null;
        }

        private static void Frame(Camera camera, Bounds bounds, int index, float aspect)
        {
            var forward = new[]
            {
                Vector3.forward, Vector3.left, Vector3.down, new Vector3(-1, -.8f, 1).normalized,
                Vector3.back, Vector3.right
            }[index];
            Vector3 up = index == 2 ? Vector3.forward : Vector3.up;
            Quaternion rotation = Quaternion.LookRotation(forward, up);
            var extents = bounds.extents;
            float radius = Mathf.Max(.25f, extents.magnitude);
            Vector3 right = rotation * Vector3.right;
            Vector3 vertical = rotation * Vector3.up;
            float halfWidth = Vector3.Dot(Abs(right), extents);
            float halfHeight = Vector3.Dot(Abs(vertical), extents);
            float distance = radius * 2 + 1;
            camera.transform.SetPositionAndRotation(bounds.center - forward * distance, rotation);
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(.125f, Mathf.Max(halfHeight, halfWidth / aspect) * 1.18f);
            camera.nearClipPlane = .01f;
            camera.farClipPlane = distance + radius * 2 + 1;
            camera.aspect = aspect;
        }

        private static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        internal static Texture2D RenderCamera(Camera camera, int width, int height, Action<Texture2D> inspect = null)
        {
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            Texture2D texture = null;
            try
            {
                if (target == null || target.width != width || target.height != height ||
                    (!target.IsCreated() && !target.Create()))
                    throw new InvalidOperationException($"Unity could not allocate a {width}x{height} camera render texture.");
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false);
                inspect?.Invoke(texture);
                return texture;
            }
            catch
            {
                if (texture != null) Object.DestroyImmediate(texture);
                throw;
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                if (target != null) RenderTexture.ReleaseTemporary(target);
            }
        }

        internal static object CameraImage(Camera camera, string savePath, int width, int height,
            CaptureAnnotation annotation, bool returnImage, int maxDimension, Dictionary<string, object> fields = null)
        {
            if (!HasGraphics) return GraphicsUnavailable();
            if (ValidSize(width, height, SystemInfo.maxTextureSize) is object sizeError) return sizeError;

            Texture2D image = null;
            CapturePixels pixels = null;
            try
            {
                if (annotation == CaptureAnnotation.None)
                {
                    image = RenderCamera(camera, width, height);
                    return WriteImage(image, savePath, returnImage, maxDimension, fields);
                }

                fields ??= new Dictionary<string, object>();
                image = RenderCamera(camera, width, height, captured =>
                    pixels = Annotate(captured, camera, false, annotation, fields));
                return WritePixels(pixels, savePath, returnImage, maxDimension, fields);
            }
            finally
            {
                if (image != null) Object.DestroyImmediate(image);
            }
        }

        internal static object GameViewImage(string savePath, string filename, CaptureAnnotation annotation, bool returnImage,
            int maxDimension, int width = 0, int height = 0)
        {
            if (GetOutputPath(savePath, filename, "screenshot", out string output) is object error)
                return error;
            if (!HasGraphics) return GraphicsUnavailable();
            var camera = GameViewCamera();
            if (camera == null && annotation != CaptureAnnotation.UiRects && annotation != CaptureAnnotation.None)
                return Invalid("annotate", "Game View annotations for scene geometry require a camera rendering to the main display.");

            Texture2D image = ReadGameViewFrame(forceRender: true);
            if ((image == null || image.width <= 0 || image.height <= 0) && !EditorApplication.isPlaying)
            {
                if (image != null)
                {
                    Object.DestroyImmediate(image);
                    image = null;
                }
                image = RenderEditModeGameViewFallback(width, height);
            }

            try
            {
                if (image == null || image.width <= 0 || image.height <= 0)
                    return Invalid("source", "Game View has no pixels available. Open the Game View and capture a rendered frame.");
                var fields = new Dictionary<string, object>
                {
                    ["isPlaying"] = EditorApplication.isPlaying,
                    ["note"] = EditorApplication.isPlaying
                        ? "Game View captured synchronously (live runtime frame)."
                        : "Game View captured synchronously in Edit Mode."
                };
                if (annotation == CaptureAnnotation.None)
                    return WriteImage(image, output, returnImage, maxDimension, fields);
                return WritePixels(Annotate(image, camera, true, annotation, fields),
                    output, returnImage, maxDimension, fields);
            }
            finally
            {
                if (image != null) Object.DestroyImmediate(image);
            }
        }

        internal static RenderTexture CompositedGameView(bool forceRender = false)
        {
            // The current backbuffer during an Editor update can belong to any editor window.
            // PlayModeView owns the composited Game View texture, including screen-space overlays.
            var view = MainPlayModeView?.Invoke(null, null) as EditorWindow;
            if (view == null)
                return null;
            if (forceRender)
            {
                var rendered = ForceRenderPlayModeView(view);
                if (rendered != null && rendered.IsCreated())
                    return rendered;
            }
            return GameViewTarget?.GetValue(view) as RenderTexture;
        }

        private static RenderTexture ForceRenderPlayModeView(EditorWindow view)
        {
            if (view == null || RenderPlayModeView == null)
                return null;
            Vector2 targetSize = ResolvePlayModeViewSize(view);
            if (targetSize.x < 1f || targetSize.y < 1f)
                return null;
            var previous = RenderTexture.active;
            try
            {
                return RenderPlayModeView.Invoke(view, new object[] { targetSize, false }) as RenderTexture;
            }
            catch
            {
                return null;
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        private static Vector2 ResolvePlayModeViewSize(EditorWindow view)
        {
            if (PlayModeViewTargetSize?.GetValue(view) is Vector2 viewSize && viewSize.x >= 1f && viewSize.y >= 1f)
                return viewSize;
            if (MainPlayModeViewTargetSize?.Invoke(null, null) is Vector2 mainSize && mainSize.x >= 1f && mainSize.y >= 1f)
                return mainSize;
            var gameViewSize = Handles.GetMainGameViewSize();
            if (gameViewSize.x >= 1f && gameViewSize.y >= 1f)
                return gameViewSize;
            return new Vector2(Mathf.Max(1f, view.position.width), Mathf.Max(1f, view.position.height));
        }

        private static Texture2D RenderEditModeGameViewFallback(int requestedWidth, int requestedHeight)
        {
            var cameras = GameViewCamerasAscending();
            if (cameras.Length == 0)
                return null;

            var viewSize = Handles.GetMainGameViewSize();
            int width = viewSize.x >= 1f && viewSize.y >= 1f
                ? Mathf.RoundToInt(viewSize.x)
                : (requestedWidth > 0 ? requestedWidth : 1280);
            int height = viewSize.x >= 1f && viewSize.y >= 1f
                ? Mathf.RoundToInt(viewSize.y)
                : (requestedHeight > 0 ? requestedHeight : 720);
            int limit = Mathf.Max(1, Mathf.Min(MaxPngDimension, SystemInfo.maxTextureSize));
            width = Mathf.Clamp(width, 1, limit);
            height = Mathf.Clamp(height, 1, limit);

            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var oldTargets = new RenderTexture[cameras.Length];
            var oldActive = RenderTexture.active;
            Texture2D texture = null;
            try
            {
                if (target == null || target.width != width || target.height != height ||
                    (!target.IsCreated() && !target.Create()))
                    return null;
                for (int i = 0; i < cameras.Length; i++)
                {
                    oldTargets[i] = cameras[i].targetTexture;
                    cameras[i].targetTexture = target;
                    cameras[i].Render();
                }
                RenderTexture.active = target;
                texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false);
                return texture;
            }
            catch
            {
                if (texture != null) Object.DestroyImmediate(texture);
                throw;
            }
            finally
            {
                for (int i = 0; i < cameras.Length; i++)
                {
                    if (cameras[i] != null)
                        cameras[i].targetTexture = oldTargets[i];
                }
                RenderTexture.active = oldActive;
                if (target != null) RenderTexture.ReleaseTemporary(target);
            }
        }

        internal static Texture2D ReadGameViewFrame(bool forceRender = false) =>
            ReadGameViewFrame(CompositedGameView(forceRender));

        internal static Texture2D ReadGameViewFrame(RenderTexture source, int superSize = 1, int? maxDimension = null)
        {
            if (source == null || !source.IsCreated())
                return null;

            float scale = superSize;
            if (maxDimension.HasValue)
                scale = Mathf.Min(scale, (float)ScreenshotImageEncoder.ClampMaxDimension(maxDimension.Value) /
                    Mathf.Max(source.width, source.height));
            int width = Mathf.Max(1, Mathf.RoundToInt(source.width * scale));
            int height = Mathf.Max(1, Mathf.RoundToInt(source.height * scale));
            var previous = RenderTexture.active;
            var copy = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D image = null;
            try
            {
                // GameView flips its target when displaying it on top-origin graphics devices.
                if (SystemInfo.graphicsUVStartsAtTop)
                    Graphics.Blit(source, copy, new Vector2(1, -1), Vector2.up);
                else
                    Graphics.Blit(source, copy);
                RenderTexture.active = copy;
                image = new Texture2D(copy.width, copy.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, copy.width, copy.height), 0, 0, false);
                image.Apply(false);
                return image;
            }
            catch
            {
                if (image != null) Object.DestroyImmediate(image);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(copy);
            }
        }

        private static CapturePixels Annotate(Texture2D image, Camera camera, bool gameView,
            CaptureAnnotation annotation, Dictionary<string, object> fields)
        {
            var pixels = CapturePixels.FromTexture(image);
            var marks = new List<CaptureMark>();
            fields["marksTruncated"] = CaptureMarks.Draw(pixels, new RectInt(0, 0, image.width, image.height),
                camera, gameView, annotation, marks);
            fields["marks"] = marks;
            return pixels;
        }

        internal static object Diff(string beforePath, string afterPath, int threshold,
            string savePath, bool returnImage, int maxDimension)
        {
            if (Validate.InRange(threshold, 0, 255, "threshold") is object rangeError) return rangeError;
            string output = null;
            if (savePath != null && GetOutputPath(savePath, null, "diff", out output) is object outputError)
                return outputError;
            if (ResolveInput(beforePath, "beforePath", out string first) is object firstError) return firstError;
            if (ResolveInput(afterPath, "afterPath", out string second) is object secondError) return secondError;
            if (output != null && (Path.GetFullPath(output) == Path.GetFullPath(first) ||
                Path.GetFullPath(output) == Path.GetFullPath(second)))
                return Invalid("savePath", "Save the highlight to a separate PNG.");

            Texture2D before = null, after = null;
            try
            {
                if (LoadPng(first, "beforePath", out before) is object beforeError) return beforeError;
                if (LoadPng(second, "afterPath", out after) is object afterError) return afterError;
                if (before.width != after.width || before.height != after.height)
                    return Invalid("afterPath", "The two PNG files must have the same dimensions.");

                return Compare(CapturePixels.FromTexture(before), CapturePixels.FromTexture(after), threshold,
                    output, returnImage, maxDimension);
            }
            finally
            {
                if (before != null) Object.DestroyImmediate(before);
                if (after != null) Object.DestroyImmediate(after);
            }
        }

        private static object Compare(CapturePixels before, CapturePixels after, int threshold,
            string output, bool returnImage, int maxDimension)
        {
            bool highlight = output != null || returnImage;
            int width = before.Width, height = before.Height;
            int left = width, top = height, right = -1, bottom = -1, changed = 0;
            for (int y = 0; y < height; y++)
            {
                int row = (height - y - 1) * width;
                for (int x = 0; x < width; x++)
                {
                    var a = before.Colors[row + x];
                    var b = after.Colors[row + x];
                    bool differs = Math.Abs(a.r - b.r) > threshold || Math.Abs(a.g - b.g) > threshold ||
                        Math.Abs(a.b - b.b) > threshold || Math.Abs(a.a - b.a) > threshold;
                    if (differs)
                    {
                        changed++;
                        left = Math.Min(left, x);
                        right = Math.Max(right, x);
                        top = Math.Min(top, y);
                        bottom = Math.Max(bottom, y);
                    }

                    if (highlight)
                        after.Colors[row + x] = differs ? new Color32(255, 40, 124, 255) :
                            new Color32((byte)(b.r / 3), (byte)(b.g / 3), (byte)(b.b / 3), 255);
                }
            }

            var fields = new Dictionary<string, object>
            {
                ["success"] = true,
                ["width"] = width,
                ["height"] = height,
                ["threshold"] = threshold,
                ["changedPixels"] = changed,
                ["totalPixels"] = width * height,
                ["differenceRate"] = (double)changed / (width * height),
                ["changedBounds"] = changed > 0 ? new[] { left, top, right - left + 1, bottom - top + 1 } : null
            };
            return highlight ? WritePixels(after, output, returnImage, maxDimension, fields) : fields;
        }

        internal static object LoadPng(string path, string parameter, out Texture2D texture)
        {
            texture = null;
            byte[] bytes;
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists)
                    return new { error = $"PNG does not exist: {path}", errorCode = "TARGET_NOT_FOUND", parameter };
                if (file.Length > MaxPngBytes)
                    return Invalid(parameter, "PNG exceeds the supported file size.");
                bytes = File.ReadAllBytes(path);
            }
            catch (IOException ex) { return Invalid(parameter, $"Could not read PNG: {ex.Message}"); }
            catch (UnauthorizedAccessException ex) { return Invalid(parameter, $"Could not read PNG: {ex.Message}"); }

            if (bytes.Length < 33 || !bytes.Take(8).SequenceEqual(PngSignature) ||
                bytes[12] != 'I' || bytes[13] != 'H' || bytes[14] != 'D' || bytes[15] != 'R')
                return Invalid(parameter, "Expected a PNG file.");
            int width = ReadBigEndian(bytes, 16), height = ReadBigEndian(bytes, 20);
            if (width < 1 || height < 1 || width > MaxPngDimension || height > MaxPngDimension)
                return Invalid(parameter, $"PNG dimensions must be between 1 and {MaxPngDimension} pixels per side.");

            var decoded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!decoded.LoadImage(bytes))
                    return Invalid(parameter, "Could not decode PNG pixels.");
                texture = decoded;
                return null;
            }
            finally
            {
                if (texture == null) Object.DestroyImmediate(decoded);
            }
        }

        private static int ReadBigEndian(byte[] bytes, int index) =>
            (bytes[index] << 24) | (bytes[index + 1] << 16) | (bytes[index + 2] << 8) | bytes[index + 3];

        internal static string NormalizeProjectPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return path;
            string normalized = path.Replace('\\', '/');
            string projectRoot = Path.GetDirectoryName(Application.dataPath)?.Replace('\\', '/').TrimEnd('/');
            if (!string.IsNullOrEmpty(projectRoot))
            {
                string prefix = projectRoot + "/";
                if (normalized.StartsWith(prefix, StringComparison.Ordinal))
                    return normalized.Substring(prefix.Length);
                try
                {
                    string fullPath = Path.GetFullPath(path).Replace('\\', '/');
                    string fullRoot = Path.GetFullPath(projectRoot).Replace('\\', '/').TrimEnd('/') + "/";
                    if (fullPath.StartsWith(fullRoot, StringComparison.Ordinal))
                        return fullPath.Substring(fullRoot.Length);
                }
                catch { }
            }
            return normalized;
        }

        internal static object GetOutputPath(string savePath, string filename, string prefix, out string output)
        {
            if (!string.IsNullOrWhiteSpace(savePath))
            {
                output = NormalizeProjectPath(savePath);
                if (Validate.SafePath(output, "savePath") is object error) return error;
                if (!output.StartsWith("Assets/", StringComparison.Ordinal) || output.EndsWith("/", StringComparison.Ordinal))
                    return Invalid("savePath", "Use a PNG file path under Assets/.");
                if (!Path.HasExtension(output))
                    output += ".png";
                if (!string.Equals(Path.GetExtension(output), ".png", StringComparison.OrdinalIgnoreCase))
                    return Invalid("savePath", "Use a .png extension.");
                return null;
            }

            string stem = Path.GetFileNameWithoutExtension(filename?.Replace('\\', '/'));
            if (string.IsNullOrWhiteSpace(stem))
                stem = prefix + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            output = "Assets/Screenshots/" + stem + ".png";
            return Validate.SafePath(output, "filename");
        }

        internal static object ResolveInput(string input, string parameter, out string resolved)
        {
            resolved = NormalizeProjectPath(input);
            if (Validate.SafePath(resolved, parameter) is object error) return error;
            if (!string.Equals(Path.GetExtension(resolved), ".png", StringComparison.OrdinalIgnoreCase))
                return Invalid(parameter, "Use a .png file.");
            return null;
        }

        internal static Vector2Int PanelSize(int width, int height, int columns, int rows, int maxDimension)
        {
            int max = ScreenshotImageEncoder.ClampMaxDimension(maxDimension);
            float scale = Mathf.Min(1, (float)max / (width * columns), (float)max / (height * rows));
            return new Vector2Int(Mathf.Max(1, Mathf.FloorToInt(width * scale)), Mathf.Max(1, Mathf.FloorToInt(height * scale)));
        }

        internal static RectInt TileRect(int index, int columns, Vector2Int size) =>
            new RectInt(index % columns * size.x, index / columns * size.y, size.x, size.y);

        internal static object WritePixels(CapturePixels pixels, string path, bool returnImage, int maxDimension,
            Dictionary<string, object> fields)
        {
            var texture = pixels.ToTexture();
            try { return WriteImage(texture, path, returnImage, maxDimension, fields); }
            finally { Object.DestroyImmediate(texture); }
        }

        private static object WriteImage(Texture2D image, string path, bool returnImage, int maxDimension,
            Dictionary<string, object> fields)
        {
            fields ??= new Dictionary<string, object>();
            byte[] bytes = image.EncodeToPNG();
            int actualWidth = image.width;
            int actualHeight = image.height;
            if (path != null)
            {
                string normalizedPath = NormalizeProjectPath(path);
                string projectRoot = Path.GetDirectoryName(Application.dataPath);
                string diskPath = !Path.IsPathRooted(normalizedPath) && !string.IsNullOrEmpty(projectRoot)
                    ? Path.Combine(projectRoot, normalizedPath)
                    : normalizedPath;
                Validate.EnsureDirectoryExists(diskPath);
                File.WriteAllBytes(diskPath, bytes);
                var info = new FileInfo(diskPath);
                if (!info.Exists || info.Length == 0 || info.Length != bytes.Length)
                    return Invalid("savePath", $"PNG failed to write to disk: {normalizedPath}");
                if (TryReadPngDimensions(File.ReadAllBytes(diskPath), out int pngWidth, out int pngHeight))
                {
                    actualWidth = pngWidth;
                    actualHeight = pngHeight;
                }
                if (normalizedPath.StartsWith("Assets/", StringComparison.Ordinal))
                    AssetDatabase.ImportAsset(normalizedPath);
                fields["path"] = normalizedPath;
            }

            fields["success"] = true;
            fields["width"] = actualWidth;
            fields["height"] = actualHeight;
            if (!returnImage) return fields;
            var encoded = ScreenshotImageEncoder.Encode(bytes, actualWidth, actualHeight, maxDimension, out var imageError);
            if (imageError != null) return imageError;
            foreach (var item in encoded)
                fields[item.Key] = item.Value;
            return fields;
        }

        private static bool TryReadPngDimensions(byte[] bytes, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (bytes == null || bytes.Length < 24 || !bytes.Take(8).SequenceEqual(PngSignature) ||
                bytes[12] != 'I' || bytes[13] != 'H' || bytes[14] != 'D' || bytes[15] != 'R')
                return false;
            width = ReadBigEndian(bytes, 16);
            height = ReadBigEndian(bytes, 20);
            return width > 0 && height > 0;
        }

        private static object ValidSize(int width, int height, int dimensionLimit = MaxPngDimension) =>
            Validate.InRange(width, 1, dimensionLimit, "width") ??
            Validate.InRange(height, 1, dimensionLimit, "height");

        internal static object ListOpenEditorWindows()
        {
            var windows = CollectOpenEditorWindows();
            return new
            {
                success = true,
                action = "editor_window",
                count = windows.Length,
                windows
            };
        }

        internal static object EditorWindowImage(string windowTitle, string windowType, bool listWindows,
            bool activateTab, bool restoreTab, string savePath, string filename, bool returnImage, int maxDimension)
        {
            if (listWindows || (string.IsNullOrWhiteSpace(windowTitle) && string.IsNullOrWhiteSpace(windowType)))
                return ListOpenEditorWindows();

            if (GetOutputPath(savePath, filename, "editor-window", out string outputPath) is object pathError)
                return pathError;

            var allWindows = Resources.FindObjectsOfTypeAll<EditorWindow>();
            var target = FindEditorWindow(allWindows, windowTitle, windowType);
            if (target == null)
                return BuildWindowNotFoundError(windowTitle, windowType);

            string targetTitle = GetWindowTitle(target);
            var targetTypeObj = target.GetType();
            string targetType = targetTypeObj.Name;
            string targetFullType = targetTypeObj.FullName ?? targetType;

            if (Application.isBatchMode || !HasGraphics)
            {
                return BuildStructuredError(
                    SkillErrorCode.SemanticInvalid,
                    "visual_capture:editor_window requires a graphical Unity Editor session and cannot capture live EditorWindow surfaces in -batchmode or without a graphics device.",
                    details: new { windowTitle = targetTitle, windowType = targetType, isBatchMode = Application.isBatchMode, hasGraphics = HasGraphics },
                    suggestedFixes: new[]
                    {
                        new SuggestedFix
                        {
                            action = "retry",
                            skill = "visual_capture",
                            args = new { action = "screenshot", source = "camera" },
                            reason = "Use offscreen camera rendering or contact_sheet when running in a graphical session without an EditorWindow host."
                        }
                    });
            }

            object parent = EditorWindowParentField?.GetValue(target);
            if (parent == null)
            {
                return BuildStructuredError(
                    SkillErrorCode.SemanticInvalid,
                    $"EditorWindow '{targetTitle}' ({targetType}) has no visible host view (m_Parent is null); it may be closed or unattached.",
                    details: new { windowTitle = targetTitle, windowType = targetType },
                    retryStrategy: SkillErrorResponse.RetryFindAndRetry);
            }

            if (GuiViewType == null || !GuiViewType.IsInstanceOfType(parent) ||
                GuiViewGrabPixelsMethod == null || GuiViewRepaintImmediatelyMethod == null)
            {
                return BuildStructuredError(
                    SkillErrorCode.UnsupportedUnityVersion,
                    "GUIView.GrabPixels or GUIView.RepaintImmediately is not available in this Unity Editor version.",
                    retryStrategy: SkillErrorResponse.Abort);
            }

            bool switchedTab = false;
            int previousSelected = -1;
            IList dockPanes = null;

            try
            {
                object actualView = HostViewActualViewProp?.GetValue(parent);
                if (actualView != null && !ReferenceEquals(actualView, target))
                {
                    if (!activateTab)
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SemanticInvalid,
                            $"EditorWindow '{targetTitle}' ({targetType}) is an inactive tab inside a DockArea. Set activateTab=true to switch to it temporarily for capture.",
                            details: new { windowTitle = targetTitle, windowType = targetType, isSelectedTab = false },
                            suggestedFixes: new[]
                            {
                                new SuggestedFix
                                {
                                    action = "retry",
                                    skill = "visual_capture",
                                    args = new { action = "editor_window", windowTitle = targetTitle, windowType = targetType, activateTab = true, restoreTab },
                                    reason = "Temporarily activate the docked tab before capturing."
                                }
                            });
                    }

                    if (DockAreaType == null || !DockAreaType.IsInstanceOfType(parent) ||
                        DockAreaPanesField == null || DockAreaSelectedProp == null)
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SemanticInvalid,
                            $"EditorWindow '{targetTitle}' ({targetType}) is not the active view in its HostView and its DockArea tabs cannot be switched.",
                            retryStrategy: SkillErrorResponse.Abort);
                    }

                    dockPanes = DockAreaPanesField.GetValue(parent) as IList;
                    int targetIndex = dockPanes != null ? dockPanes.IndexOf(target) : -1;
                    if (targetIndex < 0)
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SemanticInvalid,
                            $"EditorWindow '{targetTitle}' ({targetType}) was not found in its DockArea tab list.",
                            retryStrategy: SkillErrorResponse.RetryFindAndRetry);
                    }

                    previousSelected = (int)DockAreaSelectedProp.GetValue(parent);
                    DockAreaSelectedProp.SetValue(parent, targetIndex);
                    switchedTab = true;
                }

                target.Repaint();
                GuiViewRepaintImmediatelyMethod.Invoke(parent, null);

                Rect winPos = target.position;
                if (winPos.width <= 1f || winPos.height <= 1f)
                {
                    return BuildStructuredError(
                        SkillErrorCode.SemanticInvalid,
                        $"EditorWindow '{targetTitle}' ({targetType}) is minimized or collapsed (size {winPos.width}x{winPos.height}).",
                        details: new { windowTitle = targetTitle, windowType = targetType, width = winPos.width, height = winPos.height });
                }

                float scale = Mathf.Max(1f, EditorGUIUtility.pixelsPerPoint);
                int pixelW = Mathf.RoundToInt(winPos.width * scale);
                int pixelH = Mathf.RoundToInt(winPos.height * scale);
                int maxTex = Mathf.Max(1, SystemInfo.maxTextureSize);
                if (pixelW > maxTex || pixelH > maxTex)
                {
                    float clampScale = Mathf.Min((float)maxTex / pixelW, (float)maxTex / pixelH);
                    pixelW = Mathf.Max(1, Mathf.FloorToInt(pixelW * clampScale));
                    pixelH = Mathf.Max(1, Mathf.FloorToInt(pixelH * clampScale));
                }

                if (pixelW <= 0 || pixelH <= 0)
                {
                    return BuildStructuredError(
                        SkillErrorCode.SemanticInvalid,
                        $"EditorWindow '{targetTitle}' ({targetType}) resolved to empty pixel dimensions ({pixelW}x{pixelH}).");
                }

                // GUIView.GrabPixels takes pixel coordinates relative to the GUIView (origin at bottom-left,
                // excluding the top DockArea tab bar when winPos is offset below parentScreenPos).
                float offsetX = 0f;
                float offsetY = 0f;
                if (ViewScreenPositionProp != null && ViewScreenPositionProp.GetValue(parent) is Rect parentScreenPos &&
                    parentScreenPos.width > 0f && parentScreenPos.height > 0f)
                {
                    float candidateX = Mathf.Max(0f, (winPos.x - parentScreenPos.x) * scale);
                    float candidateY = Mathf.Max(0f, (parentScreenPos.yMax - winPos.yMax) * scale);
                    float parentPixelW = parentScreenPos.width * scale;
                    float parentPixelH = parentScreenPos.height * scale;
                    if (candidateX + pixelW <= parentPixelW + 2f)
                        offsetX = Mathf.Round(candidateX);
                    if (candidateY + pixelH <= parentPixelH + 2f)
                        offsetY = Mathf.Round(candidateY);
                }

                Rect grabRect = new Rect(offsetX, offsetY, pixelW, pixelH);
                var rt = RenderTexture.GetTemporary(pixelW, pixelH, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prevActive = RenderTexture.active;
                Texture2D tex = null;
                try
                {
                    if (rt == null || rt.width != pixelW || rt.height != pixelH || (!rt.IsCreated() && !rt.Create()))
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SkillError,
                            $"Unity could not allocate a {pixelW}x{pixelH} render texture for EditorWindow capture.",
                            retryStrategy: SkillErrorResponse.Abort);
                    }

                    GuiViewGrabPixelsMethod.Invoke(parent, new object[] { rt, grabRect });

                    RenderTexture.active = rt;
                    tex = new Texture2D(pixelW, pixelH, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, pixelW, pixelH), 0, 0, false);
                    tex.Apply(false);

                    Color32[] pixels = tex.GetPixels32();
                    if (IsAllZeroPixels(pixels))
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SemanticInvalid,
                            $"Captured surface for EditorWindow '{targetTitle}' ({targetType}) is completely blank (all zero RGBA). The window or Editor may be minimized, suspended, or offscreen.",
                            details: new { windowTitle = targetTitle, windowType = targetType, width = pixelW, height = pixelH, scale });
                    }

                    // On top-origin graphics APIs (Metal, D3D11/D3D12, Vulkan), GUIView.GrabPixels copies
                    // top-origin backing pixels into RenderTexture row 0, and Texture2D.ReadPixels flips Y on
                    // readback, leaving the texture vertically inverted unless flipped back here.
                    // Also normalize alpha to opaque so partial GUI shader alpha never leaves holes in PNG output.
                    NormalizeEditorWindowPixels(pixels, pixelW, pixelH, flipVertical: SystemInfo.graphicsUVStartsAtTop);
                    tex.SetPixels32(pixels);
                    tex.Apply(false);

                    var fields = new Dictionary<string, object>
                    {
                        ["action"] = "editor_window",
                        ["windowTitle"] = targetTitle,
                        ["windowType"] = targetType,
                        ["fullType"] = targetFullType,
                        ["scale"] = scale,
                        ["docked"] = target.docked,
                        ["hasFocus"] = target.hasFocus
                    };
                    return WriteImage(tex, outputPath, returnImage, maxDimension, fields);
                }
                finally
                {
                    RenderTexture.active = prevActive;
                    if (rt != null) RenderTexture.ReleaseTemporary(rt);
                    if (tex != null) Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                if (switchedTab && restoreTab && dockPanes != null &&
                    previousSelected >= 0 && previousSelected < dockPanes.Count)
                {
                    try
                    {
                        DockAreaSelectedProp.SetValue(parent, previousSelected);
                        GuiViewRepaintImmediatelyMethod?.Invoke(parent, null);
                    }
                    catch { }
                }
            }
        }

        internal static bool IsAllZeroPixels(Color32[] pixels)
        {
            if (pixels == null || pixels.Length == 0)
                return true;

            int step = Math.Max(1, pixels.Length / 1024);
            for (int i = 0; i < pixels.Length; i += step)
            {
                Color32 p = pixels[i];
                if (p.r != 0 || p.g != 0 || p.b != 0 || p.a != 0)
                    return false;
            }

            Color32 last = pixels[pixels.Length - 1];
            return last.r == 0 && last.g == 0 && last.b == 0 && last.a == 0;
        }

        internal static EditorWindow FindEditorWindow(IEnumerable<EditorWindow> windows, string windowTitle, string windowType)
        {
            if (windows == null)
                return null;

            EditorWindow best = null;
            int bestScore = int.MaxValue;
            bool bestFocused = false;
            bool bestSelected = false;
            bool bestVisible = false;

            foreach (var window in windows)
            {
                if (window == null)
                    continue;

                var type = window.GetType();
                string title = GetWindowTitle(window);
                int score = ScoreEditorWindowMatch(title, type.Name, type.FullName ?? type.Name, windowTitle, windowType);
                if (score < 0)
                    continue;

                object parent = EditorWindowParentField?.GetValue(window);
                bool focused = window.hasFocus;
                bool selected = IsWindowSelectedTab(window, parent);
                bool visible = parent != null && window.position.width > 1f && window.position.height > 1f;

                if (best == null ||
                    score < bestScore ||
                    (score == bestScore && IsBetterCandidate(focused, selected, visible, bestFocused, bestSelected, bestVisible)))
                {
                    best = window;
                    bestScore = score;
                    bestFocused = focused;
                    bestSelected = selected;
                    bestVisible = visible;
                }
            }

            return best;
        }

        private static bool IsBetterCandidate(bool focused, bool selected, bool visible,
            bool bestFocused, bool bestSelected, bool bestVisible)
        {
            if (visible != bestVisible) return visible;
            if (selected != bestSelected) return selected;
            if (focused != bestFocused) return focused;
            return false;
        }

        /// <summary>
        /// Scores an EditorWindow candidate against optional <paramref name="windowTitle"/> and
        /// <paramref name="windowType"/> filters (lower is better; -1 means no match).
        /// Priority: exact full type &gt; exact short type &gt; type substring; exact title &gt; title substring.
        /// </summary>
        internal static int ScoreEditorWindowMatch(string title, string shortType, string fullType,
            string windowTitle, string windowType)
        {
            bool hasTitle = !string.IsNullOrWhiteSpace(windowTitle);
            bool hasType = !string.IsNullOrWhiteSpace(windowType);
            if (!hasTitle && !hasType)
                return -1;

            int typeScore = 0;
            if (hasType)
            {
                string query = windowType.Trim();
                if (string.Equals(fullType, query, StringComparison.OrdinalIgnoreCase))
                    typeScore = 0;
                else if (string.Equals(shortType, query, StringComparison.OrdinalIgnoreCase))
                    typeScore = 1;
                else if ((!string.IsNullOrEmpty(fullType) && fullType.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                         (!string.IsNullOrEmpty(shortType) && shortType.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                    typeScore = 2;
                else
                    return -1;
            }

            int titleScore = 0;
            if (hasTitle)
            {
                string query = windowTitle.Trim();
                if (string.Equals(title, query, StringComparison.OrdinalIgnoreCase))
                    titleScore = 0;
                else if (!string.IsNullOrEmpty(title) && title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    titleScore = 1;
                else
                    return -1;
            }

            return typeScore * 10 + titleScore;
        }

        private sealed class EditorWindowSummary
        {
            public string title;
            public string type;
            public string fullType;
            public float width;
            public float height;
            public float x;
            public float y;
            public bool hasFocus;
            public bool docked;
            public bool isSelectedTab;
        }

        private static EditorWindowSummary[] CollectOpenEditorWindows()
        {
            var all = Resources.FindObjectsOfTypeAll<EditorWindow>();
            if (all == null || all.Length == 0)
                return Array.Empty<EditorWindowSummary>();

            return all
                .Where(w => w != null)
                .Select(w =>
                {
                    var t = w.GetType();
                    string title = GetWindowTitle(w);
                    Rect pos = w.position;
                    object parent = EditorWindowParentField?.GetValue(w);
                    return new EditorWindowSummary
                    {
                        title = title,
                        type = t.Name,
                        fullType = t.FullName ?? t.Name,
                        width = pos.width,
                        height = pos.height,
                        x = pos.x,
                        y = pos.y,
                        hasFocus = w.hasFocus,
                        docked = w.docked,
                        isSelectedTab = IsWindowSelectedTab(w, parent)
                    };
                })
                .OrderBy(w => w.title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(w => w.type, StringComparer.OrdinalIgnoreCase)
                .ThenBy(w => w.fullType, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string GetWindowTitle(EditorWindow window) =>
            window != null && window.titleContent != null ? (window.titleContent.text ?? string.Empty) : string.Empty;

        private static bool IsWindowSelectedTab(EditorWindow window, object parent)
        {
            if (window == null || parent == null)
                return false;

            if (DockAreaType != null && DockAreaType.IsInstanceOfType(parent) &&
                DockAreaPanesField != null && DockAreaSelectedProp != null)
            {
                if (DockAreaPanesField.GetValue(parent) is IList panes)
                {
                    int selected = (int)DockAreaSelectedProp.GetValue(parent);
                    if (selected >= 0 && selected < panes.Count)
                        return ReferenceEquals(panes[selected], window);
                }
            }

            object actualView = HostViewActualViewProp?.GetValue(parent);
            return actualView == null || ReferenceEquals(actualView, window);
        }

        private static object BuildWindowNotFoundError(string windowTitle, string windowType)
        {
            var available = CollectOpenEditorWindows();
            var fixes = new List<SuggestedFix>
            {
                new SuggestedFix
                {
                    action = "retry",
                    skill = "visual_capture",
                    args = new { action = "editor_window", listWindows = true },
                    reason = "List all currently open EditorWindow titles and types."
                }
            };

            foreach (var entry in available.Take(5))
            {
                fixes.Add(new SuggestedFix
                {
                    action = "retry",
                    skill = "visual_capture",
                    args = new { action = "editor_window", windowTitle = entry.title, windowType = entry.type },
                    reason = $"Capture open EditorWindow '{entry.title}' ({entry.type})."
                });
            }

            return BuildStructuredError(
                SkillErrorCode.NotFound,
                $"No matching open EditorWindow found for windowTitle='{windowTitle ?? string.Empty}', windowType='{windowType ?? string.Empty}'.",
                details: new { windowTitle, windowType, availableWindows = available },
                suggestedFixes: fixes,
                retryStrategy: SkillErrorResponse.RetryFindAndRetry,
                extra: new Dictionary<string, object> { ["availableWindows"] = available });
        }

        private static JObject BuildStructuredError(SkillErrorCode code, string message, object details = null,
            IList<SuggestedFix> suggestedFixes = null, string retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            IDictionary<string, object> extra = null)
        {
            return JObject.Parse(SkillErrorResponse.Build(
                code,
                message,
                skill: "visual_capture",
                details: details,
                suggestedFixes: suggestedFixes,
                retryStrategy: retryStrategy,
                extra: extra));
        }

        internal static void NormalizeEditorWindowPixels(Color32[] pixels, int width, int height, bool flipVertical)
        {
            if (pixels == null || pixels.Length == 0 || width <= 0 || height <= 0)
                return;

            if (!flipVertical || height <= 1 || pixels.Length < width * height)
            {
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i].a = 255;
                return;
            }

            int halfRows = height / 2;
            for (int y = 0; y < halfRows; y++)
            {
                int topStart = y * width;
                int bottomStart = (height - 1 - y) * width;
                for (int x = 0; x < width; x++)
                {
                    Color32 top = pixels[topStart + x];
                    Color32 bottom = pixels[bottomStart + x];
                    top.a = 255;
                    bottom.a = 255;
                    pixels[topStart + x] = bottom;
                    pixels[bottomStart + x] = top;
                }
            }

            if ((height & 1) != 0)
            {
                int midStart = halfRows * width;
                for (int x = 0; x < width; x++)
                    pixels[midStart + x].a = 255;
            }
        }

        internal static bool HasGraphics => SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

        internal static object GraphicsUnavailable() =>
            Invalid("source", "Image capture requires a graphics device. Launch Unity with graphics enabled.");

        internal static object Invalid(string parameter, string error) =>
            new { error, errorCode = SkillParamUtil.SemanticInvalidCode, parameter };
    }
}

// Producer:Betsy
