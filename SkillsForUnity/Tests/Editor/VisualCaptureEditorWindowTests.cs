using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class VisualCaptureEditorWindowTests
    {
        private readonly List<string> _cleanupFiles = new List<string>();
        private readonly List<EditorWindow> _cleanupWindows = new List<EditorWindow>();

        private sealed class ProbeEditorWindow : EditorWindow
        {
            private void OnGUI()
            {
                EditorGUI.DrawRect(new Rect(0, 0, position.width, position.height), new Color(0.18f, 0.55f, 0.85f, 1f));
                GUILayout.Label("VisualCapture Probe Window");
            }
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var window in _cleanupWindows)
            {
                if (window != null)
                {
                    try { window.Close(); }
                    catch { Object.DestroyImmediate(window); }
                }
            }
            _cleanupWindows.Clear();

            foreach (var assetPath in _cleanupFiles)
            {
                AssetDatabase.DeleteAsset(assetPath);
                if (File.Exists(assetPath))
                    File.Delete(assetPath);
            }
            _cleanupFiles.Clear();
        }

        [Test]
        public void ListWindows_ReturnsStructuredListWithoutCrashing()
        {
            var probe = ScriptableObject.CreateInstance<ProbeEditorWindow>();
            probe.titleContent = new GUIContent("Probe List Window");
            _cleanupWindows.Add(probe);

            var explicitList = JObject.FromObject(
                CameraSkills.VisualCapture("editor_window", listWindows: true));

            Assert.That(explicitList.Value<bool>("success"), Is.True, explicitList.ToString());
            Assert.That(explicitList.Value<string>("action"), Is.EqualTo("editor_window"));
            Assert.That(explicitList["count"]?.Type, Is.EqualTo(JTokenType.Integer));
            Assert.That(explicitList.Value<int>("count"), Is.GreaterThanOrEqualTo(1));

            var windows = explicitList["windows"] as JArray;
            Assert.That(windows, Is.Not.Null);
            Assert.That(windows.Count, Is.EqualTo(explicitList.Value<int>("count")));

            var probeEntry = FindEntry(windows, "Probe List Window");
            Assert.That(probeEntry, Is.Not.Null, "Newly created EditorWindow should appear in listWindows output.");
            Assert.That(probeEntry["type"]?.Value<string>(), Is.EqualTo(nameof(ProbeEditorWindow)));
            Assert.That(probeEntry["fullType"]?.Value<string>(), Does.Contain(nameof(ProbeEditorWindow)));
            Assert.That(probeEntry["width"], Is.Not.Null);
            Assert.That(probeEntry["height"], Is.Not.Null);
            Assert.That(probeEntry["x"], Is.Not.Null);
            Assert.That(probeEntry["y"], Is.Not.Null);
            Assert.That(probeEntry["hasFocus"], Is.Not.Null);
            Assert.That(probeEntry["docked"], Is.Not.Null);
            Assert.That(probeEntry["isSelectedTab"], Is.Not.Null);

            // Omitting both windowTitle and windowType also defaults to window discovery.
            var implicitList = JObject.FromObject(CameraSkills.VisualCapture("editor_window"));
            Assert.That(implicitList.Value<bool>("success"), Is.True, implicitList.ToString());
            Assert.That(implicitList["windows"] as JArray, Is.Not.Null);
        }

        [Test]
        public void UnknownWindow_ReturnsNotFoundWithAvailableWindowsListed()
        {
            var probe = ScriptableObject.CreateInstance<ProbeEditorWindow>();
            probe.titleContent = new GUIContent("Available Probe Window");
            _cleanupWindows.Add(probe);

            var direct = JObject.FromObject(CameraSkills.VisualCapture(
                "editor_window",
                windowTitle: "__MissingWindowTitle_XYZ__",
                windowType: "__MissingWindowType_XYZ__"));

            Assert.That(direct.Value<string>("errorCode"), Is.EqualTo("NOT_FOUND"), direct.ToString());
            var details = direct["details"] as JObject;
            Assert.That(details, Is.Not.Null);
            var available = details["availableWindows"] as JArray;
            Assert.That(available, Is.Not.Null.And.Not.Empty);
            Assert.That(FindEntry(available, "Available Probe Window"), Is.Not.Null);

            var fixes = direct["suggestedFixes"] as JArray;
            Assert.That(fixes, Is.Not.Null.And.Not.Empty);

            var mode = SkillsModeManager.CurrentMode;
            try
            {
                SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
                var raw = SkillRouter.Execute("visual_capture", new JObject
                {
                    ["action"] = "editor_window",
                    ["windowTitle"] = "__MissingWindowTitle_XYZ__"
                }.ToString());
                var envelope = JObject.Parse(raw);
                Assert.That(envelope.Value<string>("status"), Is.EqualTo("error"), raw);
                Assert.That(envelope.Value<string>("errorCode"), Is.EqualTo("NOT_FOUND"), raw);
                Assert.That(envelope["availableWindows"] as JArray, Is.Not.Null.And.Not.Empty, raw);
                Assert.That(envelope["suggestedFixes"] as JArray, Is.Not.Null.And.Not.Empty, raw);
            }
            finally
            {
                SkillsModeManager.CurrentMode = mode;
            }
        }

        [Test]
        public void EditorWindowCapture_ReturnsStructuredErrorInBatchmode_OrCapturesPngInGui()
        {
            string savePath = "Assets/VisualCaptureEditorWindowTest_" + Guid.NewGuid().ToString("N") + ".png";
            _cleanupFiles.Add(savePath);

            if (Application.isBatchMode || !VisualCaptureService.HasGraphics)
            {
                var probe = ScriptableObject.CreateInstance<ProbeEditorWindow>();
                probe.titleContent = new GUIContent("Batchmode Probe Window");
                _cleanupWindows.Add(probe);

                var result = JObject.FromObject(CameraSkills.VisualCapture(
                    "editor_window",
                    windowTitle: "Batchmode Probe Window",
                    savePath: savePath));

                Assert.That(result.Value<string>("error"), Is.Not.Null.And.Not.Empty, result.ToString());
                Assert.That(result.Value<string>("errorCode"), Is.Not.Null.And.Not.Empty, result.ToString());
                Assert.That(result.Value<bool?>("success") ?? false, Is.False);
                return;
            }

            var window = EditorWindow.GetWindow<ProbeEditorWindow>(utility: false, title: "VisualCapture Gui Probe", focus: false);
            _cleanupWindows.Add(window);
            window.minSize = new Vector2(160, 120);
            window.position = new Rect(120, 120, 320, 240);
            window.Show();

            var capture = JObject.FromObject(CameraSkills.VisualCapture(
                "editor_window",
                windowTitle: "VisualCapture Gui Probe",
                savePath: savePath,
                returnImage: true,
                maxDimension: 512));

            Assert.That(capture.Value<bool>("success"), Is.True, capture.ToString());
            Assert.That(capture.Value<string>("action"), Is.EqualTo("editor_window"));
            Assert.That(capture.Value<string>("path"), Is.EqualTo(savePath));
            Assert.That(File.Exists(savePath), Is.True);

            var decoded = new Texture2D(2, 2);
            try
            {
                Assert.That(decoded.LoadImage(File.ReadAllBytes(savePath)), Is.True);
                Assert.That(decoded.width, Is.GreaterThan(0));
                Assert.That(decoded.height, Is.GreaterThan(0));
                Assert.That(capture.Value<int>("width"), Is.EqualTo(decoded.width));
                Assert.That(capture.Value<int>("height"), Is.EqualTo(decoded.height));
                Assert.That(capture.Value<float>("scale"), Is.GreaterThanOrEqualTo(1f));
                Assert.That(capture.Value<string>("imageBase64"), Is.Not.Null.And.Not.Empty);
            }
            finally
            {
                Object.DestroyImmediate(decoded);
            }
        }

        [Test]
        public void WindowMatchingPriority_PrefersExactTypeThenExactTitleThenSubstring()
        {
            int exactFullType = VisualCaptureService.ScoreEditorWindowMatch(
                "Console", "ConsoleWindow", "UnityEditor.ConsoleWindow",
                windowTitle: null, windowType: "UnityEditor.ConsoleWindow");
            int exactShortType = VisualCaptureService.ScoreEditorWindowMatch(
                "Console", "ConsoleWindow", "UnityEditor.ConsoleWindow",
                windowTitle: null, windowType: "ConsoleWindow");
            int substringType = VisualCaptureService.ScoreEditorWindowMatch(
                "Console", "ConsoleWindow", "UnityEditor.ConsoleWindow",
                windowTitle: null, windowType: "Console");
            int noTypeMatch = VisualCaptureService.ScoreEditorWindowMatch(
                "Console", "ConsoleWindow", "UnityEditor.ConsoleWindow",
                windowTitle: null, windowType: "Inspector");

            Assert.That(exactFullType, Is.GreaterThanOrEqualTo(0));
            Assert.That(exactFullType, Is.LessThan(exactShortType));
            Assert.That(exactShortType, Is.LessThan(substringType));
            Assert.That(noTypeMatch, Is.EqualTo(-1));

            int exactTitle = VisualCaptureService.ScoreEditorWindowMatch(
                "Inspector", "InspectorWindow", "UnityEditor.InspectorWindow",
                windowTitle: "Inspector", windowType: null);
            int substringTitle = VisualCaptureService.ScoreEditorWindowMatch(
                "Inspector Debug", "InspectorWindow", "UnityEditor.InspectorWindow",
                windowTitle: "Inspector", windowType: null);
            int noTitleMatch = VisualCaptureService.ScoreEditorWindowMatch(
                "Hierarchy", "SceneHierarchyWindow", "UnityEditor.SceneHierarchyWindow",
                windowTitle: "Inspector", windowType: null);

            Assert.That(exactTitle, Is.GreaterThanOrEqualTo(0));
            Assert.That(exactTitle, Is.LessThan(substringTitle));
            Assert.That(noTitleMatch, Is.EqualTo(-1));
        }

        [Test]
        public void BlankSurfaceGuard_DetectsAllZeroBufferAndAllowsOpaquePixels()
        {
            var blank = new Color32[64];
            Assert.That(VisualCaptureService.IsAllZeroPixels(blank), Is.True);

            var opaqueBlack = new Color32[64];
            opaqueBlack[0] = new Color32(0, 0, 0, 255);
            Assert.That(VisualCaptureService.IsAllZeroPixels(opaqueBlack), Is.False);

            var coloredTail = new Color32[64];
            coloredTail[63] = new Color32(12, 34, 56, 0);
            Assert.That(VisualCaptureService.IsAllZeroPixels(coloredTail), Is.False);
        }

        [Test]
        public void NormalizeEditorWindowPixels_FlipsRowsAndForcesOpaqueAlpha()
        {
            var pixels = new[]
            {
                new Color32(10, 20, 30, 0), new Color32(11, 21, 31, 128),
                new Color32(40, 50, 60, 64), new Color32(41, 51, 61, 200),
                new Color32(70, 80, 90, 12), new Color32(71, 81, 91, 255),
            };

            VisualCaptureService.NormalizeEditorWindowPixels(pixels, width: 2, height: 3, flipVertical: true);

            Assert.That(pixels[0], Is.EqualTo(new Color32(70, 80, 90, 255)));
            Assert.That(pixels[1], Is.EqualTo(new Color32(71, 81, 91, 255)));
            Assert.That(pixels[2], Is.EqualTo(new Color32(40, 50, 60, 255)));
            Assert.That(pixels[3], Is.EqualTo(new Color32(41, 51, 61, 255)));
            Assert.That(pixels[4], Is.EqualTo(new Color32(10, 20, 30, 255)));
            Assert.That(pixels[5], Is.EqualTo(new Color32(11, 21, 31, 255)));
        }

        private static JObject FindEntry(JArray windows, string title)
        {
            if (windows == null) return null;
            foreach (var item in windows)
            {
                if (item is JObject obj && string.Equals(obj.Value<string>("title"), title, StringComparison.Ordinal))
                    return obj;
            }
            return null;
        }
    }
}

// Producer:Betsy
