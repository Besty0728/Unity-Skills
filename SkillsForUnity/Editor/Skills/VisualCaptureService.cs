using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
        private static readonly FieldInfo GameViewTarget = PlayModeView?.GetField("m_TargetTexture",
            BindingFlags.Instance | BindingFlags.NonPublic);

        internal static Camera GameViewCamera() => Camera.allCameras
            .Where(camera => camera.targetTexture == null && camera.targetDisplay == 0)
            .OrderByDescending(camera => camera.depth).FirstOrDefault();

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

        internal static object GameViewImage(string savePath, string filename, CaptureAnnotation annotation, bool returnImage, int maxDimension)
        {
            if (GetOutputPath(savePath, filename, "screenshot", out string output) is object error)
                return error;
            if (!HasGraphics) return GraphicsUnavailable();
            var camera = GameViewCamera();
            if (camera == null && annotation != CaptureAnnotation.UiRects && annotation != CaptureAnnotation.None)
                return Invalid("annotate", "Game View annotations for scene geometry require a camera rendering to the main display.");
            Texture2D image = ReadGameViewFrame();
            try
            {
                if (image == null || image.width <= 0 || image.height <= 0)
                    return Invalid("source", "Game View has no pixels available. Open the Game View and capture a rendered frame.");
                var fields = new Dictionary<string, object> { ["isPlaying"] = EditorApplication.isPlaying };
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

        internal static RenderTexture CompositedGameView()
        {
            // The current backbuffer during an Editor update can belong to any editor window.
            // PlayModeView owns the composited Game View texture, including screen-space overlays.
            var view = MainPlayModeView?.Invoke(null, null) as EditorWindow;
            return view != null ? GameViewTarget?.GetValue(view) as RenderTexture : null;
        }

        internal static Texture2D ReadGameViewFrame() => ReadGameViewFrame(CompositedGameView());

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

        internal static object GetOutputPath(string savePath, string filename, string prefix, out string output)
        {
            if (!string.IsNullOrWhiteSpace(savePath))
            {
                output = savePath.Replace('\\', '/');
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
            resolved = input?.Replace('\\', '/');
            string projectRoot = Path.GetDirectoryName(Application.dataPath).Replace('\\', '/') + "/";
            if (resolved != null && resolved.StartsWith(projectRoot, StringComparison.Ordinal))
                resolved = resolved.Substring(projectRoot.Length);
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
            if (path != null)
            {
                Validate.EnsureDirectoryExists(path);
                File.WriteAllBytes(path, bytes);
                AssetDatabase.ImportAsset(path);
                fields["path"] = path;
            }

            fields["success"] = true;
            fields["width"] = image.width;
            fields["height"] = image.height;
            if (!returnImage) return fields;
            var encoded = ScreenshotImageEncoder.Encode(bytes, image.width, image.height, maxDimension, out var imageError);
            if (imageError != null) return imageError;
            foreach (var item in encoded)
                fields[item.Key] = item.Value;
            return fields;
        }

        private static object ValidSize(int width, int height, int dimensionLimit = MaxPngDimension) =>
            Validate.InRange(width, 1, dimensionLimit, "width") ??
            Validate.InRange(height, 1, dimensionLimit, "height");

        internal static bool HasGraphics => SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

        internal static object GraphicsUnavailable() =>
            Invalid("source", "Image capture requires a graphics device. Launch Unity with graphics enabled.");

        internal static object Invalid(string parameter, string error) =>
            new { error, errorCode = SkillParamUtil.SemanticInvalidCode, parameter };
    }
}

// Producer:Betsy
