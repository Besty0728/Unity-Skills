using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills.Tests.Core
{
    public class VisualCaptureTests
    {
        private readonly List<string> _filmstripJobs = new List<string>();
        private readonly List<string> _cleanupFiles = new List<string>();

        [TearDown]
        public void TearDown()
        {
            foreach (var id in _filmstripJobs)
            {
                AsyncJobService.Cancel(id);
                BatchPersistence.RemoveJob(id);
            }
            _filmstripJobs.Clear();

            FilmstripService.BackgroundForTests = null;
            FilmstripService.SetBackgroundForTests = null;
            FilmstripService.PlayingForTests = null;
            FilmstripService.PausedForTests = null;
            FilmstripService.FrameForTests = null;
            FilmstripService.TimeForTests = null;
            FilmstripService.ReadFrameForTests = null;
            FilmstripService.QueuePlayerLoopForTests = null;
            EditorBackgroundKeepAlive.EditorMinimizedForTests = null;

            foreach (var assetPath in _cleanupFiles)
            {
                AssetDatabase.DeleteAsset(assetPath);
                if (File.Exists(assetPath))
                    File.Delete(assetPath);
            }
            _cleanupFiles.Clear();
            BatchPersistence.FlushIfDirty();
        }

        [TestCase("game_view")]
        [TestCase("filmstrip")]
        public void MinimizedWindowCaptureError_ExplainsRestoreBoundary(string source)
        {
            EditorBackgroundKeepAlive.EditorMinimizedForTests = () => true;
            var response = VisualCaptureService.MinimizedWindowCaptureError(source) as JObject;

            Assert.That(response, Is.Not.Null);
            Assert.That(response.Value<string>("errorCode"), Is.EqualTo("SEMANTIC_INVALID"));
            Assert.That(response.Value<string>("error"), Does.Contain("minimized to the taskbar").And.Contain("Restore it"));
            Assert.That(response["details"]?.Value<bool>("editorMinimized"), Is.True);
            Assert.That(response["details"]?.Value<string>("source"), Is.EqualTo(source));
            if (source == "game_view")
                Assert.That(response["suggestedFixes"]?.ToString(), Does.Contain("camera"));
        }
        [Test]
        public void PixelRect_UsesTopLeftCoordinatesAndClipsInsideThePanel()
        {
            Assert.That(CaptureMarks.TryPixelRect(new Rect(-.5f, .25f, 1, .5f), new RectInt(20, 40, 60, 80),
                out var rect, out bool clipped), Is.True);
            Assert.That(rect, Is.EqualTo(new RectInt(20, 60, 30, 40)));
            Assert.That(clipped, Is.True);
            Assert.That(CaptureMarks.TryPixelRect(new Rect(2, 2, .5f, .5f), new RectInt(20, 40, 60, 80),
                out _, out _), Is.False);
        }

        [Test]
        public void Diff_ReportsExactThresholdAndCoordinatesAndEncodesAHighlight()
        {
            string stem = "Assets/VisualCaptureTest_" + Guid.NewGuid().ToString("N");
            string before = stem + "_before.png";
            string after = stem + "_after.png";
            try
            {
                var pixels = new CapturePixels(4, 4);
                WritePng(before, pixels);
                pixels.Colors[13] = new Color32(255, 0, 0, 0);
                pixels.Colors[3] = new Color32(0, 10, 0, 0);
                WritePng(after, pixels);
                var result = ToJson(CameraSkills.VisualCapture("diff", beforePath: before, afterPath: after,
                    threshold: 10, returnImage: true));

                Assert.That(result.Value<int>("changedPixels"), Is.EqualTo(1));
                Assert.That(result.Value<double>("differenceRate"), Is.EqualTo(1.0 / 16));
                Assert.That(result["changedBounds"].Values<int>(), Is.EqualTo(new[] { 1, 0, 1, 1 }));
                var decoded = new Texture2D(2, 2);
                try
                {
                    Assert.That(decoded.LoadImage(Convert.FromBase64String(result.Value<string>("imageBase64"))), Is.True);
                    Assert.That(decoded.GetPixels32()[13], Is.EqualTo(new Color32(255, 40, 124, 255)));
                }
                finally { Object.DestroyImmediate(decoded); }
                result = ToJson(CameraSkills.VisualCapture("diff", beforePath: before, afterPath: after, threshold: 255));
                Assert.That(result.Value<int>("changedPixels"), Is.Zero);
                Assert.That(result["changedBounds"]?.Type ?? JTokenType.Null, Is.EqualTo(JTokenType.Null));
            }
            finally
            {
                File.Delete(before);
                File.Delete(after);
            }
        }

        [Test]
        public void ContactSheet_FramesTargetAndReturnsNumberedMarksForAllPanels()
        {
            if (!VisualCaptureService.HasGraphics)
                Assert.Ignore("Rendering requires a Unity graphics device.");
            var target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.name = "VisualCaptureCube_" + Guid.NewGuid().ToString("N");
            string savePath = "Assets/" + target.name + ".png";
            var sentinel = new RenderTexture(8, 8, 0);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = sentinel;
                GameObjectFinder.InvalidateCache();
                var request = new JObject
                {
                    ["action"] = "contact_sheet", ["entityId"] = UnityObjectIdUtility.GetEntityId(target),
                    ["width"] = 200, ["height"] = 160, ["maxDimension"] = 300, ["savePath"] = savePath,
                    ["annotate"] = "bounds", ["returnImage"] = true
                };
                var mode = SkillsModeManager.CurrentMode;
                string raw;
                try
                {
                    SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
                    raw = SkillRouter.Execute("visual_capture", request.ToString());
                }
                finally { SkillsModeManager.CurrentMode = mode; }
                var envelope = JObject.Parse(raw);
                Assert.That(envelope.Value<string>("status"), Is.EqualTo("success"), raw);
                var result = (JObject)envelope["result"];
                Assert.That(result.Value<int>("width"), Is.EqualTo(300));
                Assert.That(result.Value<int>("height"), Is.EqualTo(240));
                Assert.That(result["panels"].Select(panel => panel.Value<string>("label")),
                    Is.EqualTo(new[] { "Front", "Side", "Top", "Iso" }));
                var targetMarks = result["marks"].Where(mark => mark.Value<string>("name") == target.name);
                Assert.That(targetMarks.Select(mark => mark.Value<int>("panel")), Is.EqualTo(new[] { 1, 2, 3, 4 }));
                Assert.That(File.Exists(savePath), Is.True);
                Assert.That(RenderTexture.active, Is.SameAs(sentinel));
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(sentinel);
                Object.DestroyImmediate(target);
                AssetDatabase.DeleteAsset(savePath);
                if (File.Exists(savePath)) File.Delete(savePath);
                GameObjectFinder.InvalidateCache();
            }
        }

        [Test]
        public void CameraScreenshotPreservesWidePngAndScalesOnlyTheInlineImage()
        {
            const int width = 4608;
            const int height = 64;
            if (!VisualCaptureService.HasGraphics || SystemInfo.maxTextureSize < width)
                Assert.Ignore("A graphics device supporting a render texture wider than 4096 pixels is required.");

            var target = new GameObject("VisualCaptureCamera_" + Guid.NewGuid().ToString("N"));
            var camera = target.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            string savePath = "Assets/" + target.name + ".png";
            var decoded = new Texture2D(2, 2);
            try
            {
                var result = ToJson(CameraSkills.VisualCapture("screenshot", source: "camera",
                    entityId: UnityObjectIdUtility.GetEntityId(target), savePath: savePath, width: width, height: height,
                    returnImage: true, maxDimension: 512));

                Assert.That(result.Value<bool>("success"), Is.True, result.ToString());
                Assert.That(result.Value<int>("width"), Is.EqualTo(width));
                Assert.That(result.Value<int>("imageWidth"), Is.EqualTo(512));
                Assert.That(decoded.LoadImage(File.ReadAllBytes(savePath)), Is.True);
                Assert.That(decoded.width, Is.EqualTo(width));
                Assert.That(decoded.height, Is.EqualTo(height));
            }
            finally
            {
                Object.DestroyImmediate(decoded);
                Object.DestroyImmediate(target);
                AssetDatabase.DeleteAsset(savePath);
                if (File.Exists(savePath)) File.Delete(savePath);
            }
        }

        [Test]
        public void GameViewPreviewUsesTheCompositedTextureAndNativeDisplayOrientation()
        {
            if (!VisualCaptureService.HasGraphics) Assert.Ignore("Requires a graphics device.");
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(32, 16, 0, RenderTextureFormat.ARGB32);
            var pattern = new Texture2D(1, 2) { filterMode = FilterMode.Point };
            var raw = new Texture2D(32, 16);
            Texture2D preview = null;
            try
            {
                pattern.SetPixels(new[] { Color.red, Color.blue });
                pattern.Apply();
                Graphics.Blit(pattern, target);
                RenderTexture.active = target;
                raw.ReadPixels(new Rect(0, 0, 32, 16), 0, 0, false);
                Color bottom = raw.GetPixel(16, 2);
                Color top = raw.GetPixel(16, 13);
                Assert.That(Mathf.Abs(bottom.r - top.r), Is.GreaterThan(0.9f));

                preview = VisualCaptureService.ReadGameViewFrame(target, superSize: 2, maxDimension: 256);
                Assert.That(RenderTexture.active, Is.SameAs(target));
                Assert.That(new Vector2Int(preview.width, preview.height), Is.EqualTo(new Vector2Int(64, 32)));
                Assert.That(preview.GetPixel(32, 4), Is.EqualTo(SystemInfo.graphicsUVStartsAtTop ? top : bottom));
                Assert.That(preview.GetPixel(32, 27), Is.EqualTo(SystemInfo.graphicsUVStartsAtTop ? bottom : top));
            }
            finally
            {
                RenderTexture.active = previous;
                if (preview != null) Object.DestroyImmediate(preview);
                Object.DestroyImmediate(raw);
                Object.DestroyImmediate(pattern);
                RenderTexture.ReleaseTemporary(target);
            }
        }

        [Test]
        public void InvalidTimeSchedule_IsRejectedBeforeAJobStarts()
        {
            var result = ToJson(CameraSkills.VisualCapture("filmstrip", timePoints: new[] { 0f, 1, 1, 2 }));
            Assert.That(result.Value<string>("parameter"), Is.EqualTo("timePoints"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Filmstrip_EnablesRunInBackgroundAndRestoresPriorValueOnCompletion(bool initialBackground)
        {
            bool background = initialBackground;
            bool playing = true;
            int frame = 1;
            double time = 0.0;
            int loopUpdates = 0;
            string savePath = "Assets/VisualCaptureFilmstrip_" + Guid.NewGuid().ToString("N") + ".png";
            _cleanupFiles.Add(savePath);

            FilmstripService.BackgroundForTests = () => background;
            FilmstripService.SetBackgroundForTests = value => background = value;
            FilmstripService.PlayingForTests = () => playing;
            FilmstripService.PausedForTests = () => false;
            FilmstripService.FrameForTests = () => frame;
            FilmstripService.TimeForTests = () => time;
            FilmstripService.QueuePlayerLoopForTests = () => loopUpdates++;
            FilmstripService.ReadFrameForTests = () => CreateSolidTexture(16, 16, Color.cyan);

            var start = ToJson(FilmstripService.Start(savePath, null, 4, 2, null, 256));
            Assert.That(start.Value<string>("status"), Is.EqualTo("accepted"), start.ToString());
            string jobId = start.Value<string>("jobId");
            _filmstripJobs.Add(jobId);

            Assert.That(background, Is.True, "runInBackground must be enabled while filmstrip is active.");
            Assert.That(loopUpdates, Is.GreaterThanOrEqualTo(1));

            // Frame hasn't advanced yet: waiting tick keeps background enabled and requests PlayerLoop advance.
            int updatesBeforeWait = loopUpdates;
            AsyncJobService.Pump(jobId);
            Assert.That(background, Is.True);
            Assert.That(loopUpdates, Is.GreaterThan(updatesBeforeWait));

            for (int i = 0; i < 4; i++)
            {
                frame += 2;
                time += 0.1;
                AsyncJobService.Pump(jobId);
            }

            var job = AsyncJobService.Get(jobId);
            Assert.That(job.status, Is.EqualTo("completed"), job.error);
            Assert.That(background, Is.EqualTo(initialBackground));
            Assert.That(File.Exists(savePath), Is.True);
        }

        [TestCase("play_stopped")]
        [TestCase("timeout")]
        [TestCase("cancelled")]
        [TestCase("missing_pixels")]
        public void Filmstrip_AlwaysRestoresRunInBackgroundOnExit(string exitKind)
        {
            bool background = false;
            bool playing = true;
            int frame = 1;
            double time = 0.0;
            bool returnNullFrame = false;
            string savePath = "Assets/VisualCaptureFilmstripExit_" + Guid.NewGuid().ToString("N") + ".png";
            _cleanupFiles.Add(savePath);

            FilmstripService.BackgroundForTests = () => background;
            FilmstripService.SetBackgroundForTests = value => background = value;
            FilmstripService.PlayingForTests = () => playing;
            FilmstripService.PausedForTests = () => false;
            FilmstripService.FrameForTests = () => frame;
            FilmstripService.TimeForTests = () => time;
            FilmstripService.QueuePlayerLoopForTests = () => { };
            FilmstripService.ReadFrameForTests = () => returnNullFrame ? null : CreateSolidTexture(16, 16, Color.magenta);

            var start = ToJson(FilmstripService.Start(savePath, null, 4, 2, null, 256));
            string jobId = start.Value<string>("jobId");
            _filmstripJobs.Add(jobId);
            Assert.That(background, Is.True);

            switch (exitKind)
            {
                case "play_stopped":
                    playing = false;
                    AsyncJobService.Pump(jobId);
                    Assert.That(AsyncJobService.Get(jobId).status, Is.EqualTo("failed"));
                    break;
                case "timeout":
                    time = 151.0;
                    AsyncJobService.Pump(jobId);
                    Assert.That(AsyncJobService.Get(jobId).status, Is.EqualTo("failed"));
                    break;
                case "cancelled":
                    AsyncJobService.Cancel(jobId);
                    Assert.That(AsyncJobService.Get(jobId).status, Is.EqualTo("cancelled"));
                    break;
                case "missing_pixels":
                    frame += 2;
                    returnNullFrame = true;
                    AsyncJobService.Pump(jobId);
                    Assert.That(AsyncJobService.Get(jobId).status, Is.EqualTo("failed"));
                    break;
            }

            Assert.That(background, Is.False, $"runInBackground must be restored on {exitKind}.");
        }

        [Test]
        public void NormalizeProjectPath_ConvertsProjectAbsolutePathToAssetsRelative()
        {
            string projectRoot = Path.GetDirectoryName(Application.dataPath).Replace('\\', '/');
            string absolute = projectRoot + "/Assets/Screenshots/test.png";
            Assert.That(VisualCaptureService.NormalizeProjectPath(absolute), Is.EqualTo("Assets/Screenshots/test.png"));
            Assert.That(VisualCaptureService.NormalizeProjectPath("Assets\\Screenshots\\test.png"), Is.EqualTo("Assets/Screenshots/test.png"));
        }

        [Test]
        public void GameViewScreenshot_SynchronouslyWritesVerifiedPngWithNormalizedPathAndActualDimensions()
        {
            if (!VisualCaptureService.HasGraphics)
                Assert.Ignore("Rendering requires a Unity graphics device.");

            var camGo = new GameObject("VisualCaptureGameViewCam_" + Guid.NewGuid().ToString("N"));
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.cullingMask = 0;
            cam.backgroundColor = new Color(0.15f, 0.75f, 0.25f, 1f);
            cam.depth = 1000f;
            string filename = "GameViewTest_" + Guid.NewGuid().ToString("N") + ".png";
            string expectedPath = "Assets/Screenshots/" + filename;
            _cleanupFiles.Add(expectedPath);
            var decoded = new Texture2D(2, 2);

            var mode = SkillsModeManager.CurrentMode;
            try
            {
                SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
                // Default annotate:"none" and synchronous:false must still write synchronously and return Assets/... path.
                var raw = SkillRouter.Execute("visual_capture", new JObject
                {
                    ["action"] = "screenshot",
                    ["source"] = "game_view",
                    ["filename"] = filename
                }.ToString());
                var envelope = JObject.Parse(raw);
                Assert.That(envelope.Value<string>("status"), Is.EqualTo("success"), raw);

                var result = (JObject)envelope["result"];
                string returnedPath = result.Value<string>("path");
                Assert.That(returnedPath, Is.EqualTo(expectedPath));
                Assert.That(Path.IsPathRooted(returnedPath), Is.False, "Returned path should be project-relative Assets/...");
                Assert.That(File.Exists(returnedPath), Is.True, "PNG must already exist on disk before status:success returns.");
                Assert.That(decoded.LoadImage(File.ReadAllBytes(returnedPath)), Is.True);
                Assert.That(result.Value<int>("width"), Is.EqualTo(decoded.width));
                Assert.That(result.Value<int>("height"), Is.EqualTo(decoded.height));

                // Rendered frame from the newly created camera must reflect fresh green render, not a stale/blank frame.
                Color center = decoded.GetPixel(decoded.width / 2, decoded.height / 2);
                Assert.That(center.g, Is.GreaterThan(0.55f), $"Expected fresh green Edit Mode camera frame, got {center}");
                Assert.That(center.r, Is.LessThan(0.35f), $"Expected green (low red) Edit Mode camera frame, got {center}");

                // Switch camera to red and re-capture immediately to prove PlayModeView re-renders outside OnGUI Repaint.
                cam.backgroundColor = new Color(0.85f, 0.12f, 0.12f, 1f);
                string filename2 = "GameViewTestRed_" + Guid.NewGuid().ToString("N") + ".png";
                string expectedPath2 = "Assets/Screenshots/" + filename2;
                _cleanupFiles.Add(expectedPath2);
                var raw2 = SkillRouter.Execute("visual_capture", new JObject
                {
                    ["action"] = "screenshot",
                    ["source"] = "game_view",
                    ["filename"] = filename2
                }.ToString());
                var envelope2 = JObject.Parse(raw2);
                Assert.That(envelope2.Value<string>("status"), Is.EqualTo("success"), raw2);
                string returnedPath2 = ((JObject)envelope2["result"]).Value<string>("path");
                Assert.That(returnedPath2, Is.EqualTo(expectedPath2));
                Assert.That(decoded.LoadImage(File.ReadAllBytes(returnedPath2)), Is.True);
                Color center2 = decoded.GetPixel(decoded.width / 2, decoded.height / 2);
                Assert.That(center2.r, Is.GreaterThan(0.65f), $"Expected updated red Edit Mode camera frame, got {center2}");
                Assert.That(center2.g, Is.LessThan(0.30f), $"Expected red (low green) Edit Mode camera frame, got {center2}");

                // Immediate visual_capture:diff must find the newly written PNG without TARGET_NOT_FOUND.
                var diffEnvelope = JObject.Parse(SkillRouter.Execute("visual_capture", new JObject
                {
                    ["action"] = "diff",
                    ["beforePath"] = returnedPath,
                    ["afterPath"] = returnedPath
                }.ToString()));
                Assert.That(diffEnvelope.Value<string>("status"), Is.EqualTo("success"), diffEnvelope.ToString());
                Assert.That(diffEnvelope["result"].Value<int>("changedPixels"), Is.Zero);
            }
            finally
            {
                SkillsModeManager.CurrentMode = mode;
                Object.DestroyImmediate(decoded);
                Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void OverlayCanvasRect_UsesCanvasPixelRectForViewportProjection()
        {
            var canvasGo = new GameObject("VisualCaptureOverlayCanvas_" + Guid.NewGuid().ToString("N"));
            try
            {
                var canvas = canvasGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var buttonGo = new GameObject("OverlayButton", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
                buttonGo.transform.SetParent(canvasGo.transform, false);
                var rectTransform = (RectTransform)buttonGo.transform;
                rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
                rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                rectTransform.sizeDelta = new Vector2(120f, 40f);
                rectTransform.anchoredPosition = Vector2.zero;
                Canvas.ForceUpdateCanvases();

                var rect = UiRuntimeSkills.CanvasRect(rectTransform, out var viewport, out var screenSize);
                if (canvas.pixelRect.width >= 1f && canvas.pixelRect.height >= 1f)
                {
                    Assert.That(screenSize, Is.EqualTo(canvas.pixelRect.size));
                    Assert.That(viewport, Is.EqualTo(canvas.pixelRect));
                    Assert.That(rect.width, Is.GreaterThan(0f));
                    Assert.That(rect.height, Is.GreaterThan(0f));
                    Assert.That(rect.center.x, Is.EqualTo(screenSize.x * 0.5f).Within(1f));
                    Assert.That(rect.center.y, Is.EqualTo(screenSize.y * 0.5f).Within(1f));

                    var captured = UiRuntimeSkills.CaptureRects().FirstOrDefault(item => item.target == buttonGo);
                    Assert.That(captured.target, Is.SameAs(buttonGo));
                    Assert.That(CaptureMarks.TryPixelRect(captured.viewportBounds, new RectInt(0, 0, 353, 362), out var pxRect, out _), Is.True);
                    Assert.That(pxRect.width, Is.GreaterThan(0));
                    Assert.That(pxRect.height, Is.GreaterThan(0));
                }
            }
            finally
            {
                Object.DestroyImmediate(canvasGo);
            }
        }

        private static Texture2D CreateSolidTexture(int width, int height, Color color)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            var pixels = Enumerable.Repeat(color, width * height).ToArray();
            texture.SetPixels(pixels);
            texture.Apply(false);
            return texture;
        }

        private static JObject ToJson(object result) => JObject.FromObject(result);

        private static void WritePng(string path, CapturePixels pixels)
        {
            var texture = pixels.ToTexture();
            try { File.WriteAllBytes(path, texture.EncodeToPNG()); }
            finally { Object.DestroyImmediate(texture); }
        }
    }
}

// Producer:Betsy
