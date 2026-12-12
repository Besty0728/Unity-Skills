using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
#if UGUI
using UnityEngine.UI;
#endif

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class UISkillsAuthoringTests
    {
        private SkillsOperatingMode _savedMode;
        private SurfaceProfileKind _savedProfile;

        [SetUp]
        public void SetUp()
        {
            _savedMode = SkillsModeManager.CurrentMode;
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
        }

        [TearDown]
        public void TearDown()
        {
            GameObjectFinder.InvalidateCache();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SkillsSurfaceProfile.Current = _savedProfile;
            SkillsModeManager.CurrentMode = _savedMode;
        }

#if UGUI
        [Test]
        public void CreatePanel_WithAndWithoutDimensions_UsesCenteredOrFullStretchAnchors()
        {
            var canvasRes = Execute("ui:create", new { type = "canvas", name = "TestCanvas" });
            Assert.That(canvasRes.Value<string>("status"), Is.EqualTo("success"), canvasRes.ToString());

            var sizedRes = Execute("ui:create", new { type = "panel", name = "SizedPanel", parent = "TestCanvas", width = 400f, height = 300f });
            Assert.That(sizedRes.Value<string>("status"), Is.EqualTo("success"), sizedRes.ToString());
            var sizedRect = GameObject.Find("SizedPanel").GetComponent<RectTransform>();
            Assert.That(sizedRect.anchorMin, Is.EqualTo(new Vector2(0.5f, 0.5f)));
            Assert.That(sizedRect.anchorMax, Is.EqualTo(new Vector2(0.5f, 0.5f)));
            Assert.That(sizedRect.sizeDelta, Is.EqualTo(new Vector2(400f, 300f)));
            Assert.That(sizedRect.rect.width, Is.EqualTo(400f).Within(0.01f));
            Assert.That(sizedRect.rect.height, Is.EqualTo(300f).Within(0.01f));

            var stretchRes = Execute("ui:create", new { type = "panel", name = "StretchPanel", parent = "TestCanvas" });
            Assert.That(stretchRes.Value<string>("status"), Is.EqualTo("success"), stretchRes.ToString());
            var stretchRect = GameObject.Find("StretchPanel").GetComponent<RectTransform>();
            Assert.That(stretchRect.anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(stretchRect.anchorMax, Is.EqualTo(Vector2.one));
            Assert.That(stretchRect.sizeDelta, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void Configure_FontSize_UpdatesTmpLegacyTextAndButtonChildText()
        {
            var canvasRes = Execute("ui:create", new { type = "canvas", name = "TestCanvas" });
            Assert.That(canvasRes.Value<string>("status"), Is.EqualTo("success"), canvasRes.ToString());

            var textRes = Execute("ui:create", new { type = "text", name = "TitleText", parent = "TestCanvas", text = "Hello" });
            Assert.That(textRes.Value<string>("status"), Is.EqualTo("success"), textRes.ToString());
            var titleGo = GameObject.Find("TitleText");

            var cfgTitle = Execute("ui:configure", new { name = "TitleText", fontSize = 28f });
            Assert.That(cfgTitle.Value<string>("status"), Is.EqualTo("success"), cfgTitle.ToString());
            Assert.That(ReadTextContent(titleGo), Is.EqualTo("Hello"));
            Assert.That(ReadTextFontSize(titleGo), Is.EqualTo(28f).Within(0.01f));

            // Explicitly verify Legacy UnityEngine.UI.Text alongside TMP auto-detection.
            var legacyGo = new GameObject("LegacyText", typeof(RectTransform), typeof(Text));
            legacyGo.transform.SetParent(GameObject.Find("TestCanvas").transform, false);
            var legacyText = legacyGo.GetComponent<Text>();
            legacyText.text = "Legacy";
            legacyText.fontSize = 12;
            GameObjectFinder.InvalidateCache();

            var cfgLegacy = Execute("ui:configure", new { name = "LegacyText", fontSize = 22.4f });
            Assert.That(cfgLegacy.Value<string>("status"), Is.EqualTo("success"), cfgLegacy.ToString());
            Assert.That(legacyText.fontSize, Is.EqualTo(22));
            Assert.That(legacyText.text, Is.EqualTo("Legacy"));

            var btnRes = Execute("ui:create", new { type = "button", name = "ActionButton", parent = "TestCanvas", text = "Go" });
            Assert.That(btnRes.Value<string>("status"), Is.EqualTo("success"), btnRes.ToString());
            var btnGo = GameObject.Find("ActionButton");

            var cfgBtn = Execute("ui:configure", new { name = "ActionButton", text = "Run", fontSize = 19f });
            Assert.That(cfgBtn.Value<string>("status"), Is.EqualTo("success"), cfgBtn.ToString());
            Assert.That(ReadTextContent(btnGo), Is.EqualTo("Run"));
            Assert.That(ReadTextFontSize(btnGo), Is.EqualTo(19f).Within(0.01f));

            var invalidFontSize = Execute("ui:configure", new { name = "TitleText", fontSize = 0f });
            Assert.That(invalidFontSize.Value<string>("status"), Is.EqualTo("error"), invalidFontSize.ToString());
            Assert.That(invalidFontSize.Value<string>("errorCode"), Is.EqualTo("SEMANTIC_INVALID"));
            Assert.That(ReadTextFontSize(titleGo), Is.EqualTo(28f).Within(0.01f));
        }

        [Test]
        public void CreateBatch_ButtonWithLabel_SetsChildTextInsteadOfDefaultButton()
        {
            var items = new JArray(
                new JObject { ["type"] = "canvas", ["name"] = "BatchCanvas" },
                new JObject { ["type"] = "button", ["name"] = "StartButton", ["parent"] = "BatchCanvas", ["label"] = "Start Game" },
                new JObject { ["type"] = "button", ["name"] = "QuitButton", ["parent"] = "BatchCanvas", ["text"] = "Quit" }
            );

            var batchRes = Execute("ui:create", new { items = items.ToString(Formatting.None) });
            Assert.That(batchRes.Value<string>("status"), Is.EqualTo("success"), batchRes.ToString());

            var startGo = GameObject.Find("StartButton");
            var quitGo = GameObject.Find("QuitButton");
            Assert.That(startGo, Is.Not.Null);
            Assert.That(quitGo, Is.Not.Null);
            Assert.That(ReadTextContent(startGo), Is.EqualTo("Start Game"));
            Assert.That(ReadTextContent(quitGo), Is.EqualTo("Quit"));

            var singleRes = Execute("ui:create", new { type = "button", name = "SingleLabelBtn", parent = "BatchCanvas", label = "Play" });
            Assert.That(singleRes.Value<string>("status"), Is.EqualTo("success"), singleRes.ToString());
            Assert.That(ReadTextContent(GameObject.Find("SingleLabelBtn")), Is.EqualTo("Play"));
        }

        private static string ReadTextContent(GameObject go)
        {
            var tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            if (tmpType != null)
            {
                var tmp = go.GetComponentInChildren(tmpType, true);
                if (tmp != null)
                    return tmpType.GetProperty("text")?.GetValue(tmp) as string;
            }
            var legacy = go.GetComponentInChildren<Text>(true);
            return legacy != null ? legacy.text : null;
        }

        private static float ReadTextFontSize(GameObject go)
        {
            var tmpType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            if (tmpType != null)
            {
                var tmp = go.GetComponentInChildren(tmpType, true);
                if (tmp != null)
                    return Convert.ToSingle(tmpType.GetProperty("fontSize")?.GetValue(tmp));
            }
            var legacy = go.GetComponentInChildren<Text>(true);
            Assert.That(legacy, Is.Not.Null);
            return legacy.fontSize;
        }
#endif

        private static JObject Execute(string key, object args) =>
            JObject.Parse(SkillActionTestCall.Execute(key, JsonConvert.SerializeObject(args)));
    }
}

// Producer:Betsy
