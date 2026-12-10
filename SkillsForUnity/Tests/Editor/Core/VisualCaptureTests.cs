using System;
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
