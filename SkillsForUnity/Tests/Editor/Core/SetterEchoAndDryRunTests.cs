using System;
using System.Linq;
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
    /// <summary>
    /// The camera / light / selectable setters: what they actually write, what they claim to have written, and
    /// what the dryRun layer says before any of that happens.
    ///
    /// <para>Covers two opposite failure modes. A setter can write less than it claims — a silently dropped
    /// alpha, an enum value that fell through a switch; or it can claim less than it writes, which is exactly
    /// why the <c>applied</c>/<c>skipped</c> report exists: a caller sets <c>range</c> on a Directional light,
    /// and that light type has no range — without a <c>skipped</c> entry in the response, it's completely
    /// indistinguishable from a response saying "set successfully".</para>
    ///
    /// <para>Every write is verified against the live object, never inferred back from the response. The
    /// response is the thing under test, so trusting it would turn the assertion into circular reasoning.</para>
    /// </summary>
    [TestFixture]
    public class SetterEchoAndDryRunTests
    {
        private SkillsOperatingMode _savedMode;
        private SurfaceProfileKind _savedProfile;

        [SetUp]
        public void SetUp()
        {
            _savedMode = SkillsModeManager.CurrentMode;
            _savedProfile = SkillsSurfaceProfile.Current;
            // Camera/Light/UI writes get retracted by a non-full profile, and blocked in any mode other than
            // Bypass. Both are global EditorPrefs state shared across projects, so pin them explicitly here and
            // restore in teardown — never assume.
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
        }

        [TearDown]
        public void TearDown()
        {
            SkillsModeManager.CurrentMode = _savedMode;
            SkillsSurfaceProfile.Current = _savedProfile;
            GameObjectFinder.InvalidateCache();
        }

        /// <summary>In the success envelope, the skill payload lives under <c>result</c>, not at the top level.</summary>
        private static JObject Payload(string skill, string body)
        {
            var response = JObject.Parse(SkillRouter.Execute(skill, body));
            Assert.That(response["errorCode"], Is.Null,
                $"{skill} failed: {response.ToString(Formatting.None)}");

            var result = response["result"] as JObject;
            Assert.That(result, Is.Not.Null,
                "Success envelope shape changed — expected the skill payload under 'result'. Top-level keys: " +
                string.Join(", ", response.Properties().Select(p => p.Name)));
            return result;
        }

        private static string[] StringArray(JToken token) =>
            (token as JArray)?.Select(t => t.ToString()).ToArray() ?? Array.Empty<string>();

        // ---------- camera_set_properties ----------

        /// <summary>
        /// The alpha channel originally had no corresponding parameter at all, so background transparency was
        /// completely unsettable through this skill — and because the other three channels are writable, a
        /// caller setting bgR/bgG/bgB would get back a color whose alpha silently kept its previous value.
        /// </summary>
        [Test]
        public void CameraSetProperties_BgA_WritesTheAlphaChannel()
        {
            var go = new GameObject("__cam_bga__", typeof(Camera));
            try
            {
                GameObjectFinder.InvalidateCache();
                var cam = go.GetComponent<Camera>();
                cam.backgroundColor = new Color(0.1f, 0.2f, 0.3f, 1f);

                var payload = Payload("camera",
                    "{\"action\":\"configure\",\"name\":\"__cam_bga__\",\"bgA\":0.25}");

                Assert.That(cam.backgroundColor.a, Is.EqualTo(0.25f).Within(0.001f),
                    "bgA must reach the camera — an alpha-less setter cannot express a transparent clear colour.");
                Assert.That(cam.backgroundColor.r, Is.EqualTo(0.1f).Within(0.001f),
                    "Channels the caller did not name must keep their current value.");
                Assert.That(cam.backgroundColor.g, Is.EqualTo(0.2f).Within(0.001f));
                Assert.That(cam.backgroundColor.b, Is.EqualTo(0.3f).Within(0.001f));

                // `applied` names the parameter, not the property: "backgroundColor" is a Camera property and
                // was never a valid input parameter, so echoing it back gives the caller nothing actionable.
                // What must appear is the actual parameter name that was sent.
                Assert.That(StringArray(payload["applied"]), Does.Contain("bgA"),
                    "An alpha-only call still writes the colour, so it must be reported as applied.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        [Test]
        public void CameraSetProperties_EchoesEveryPropertyAndOnlyTheAppliedOnes()
        {
            var go = new GameObject("__cam_echo__", typeof(Camera));
            try
            {
                GameObjectFinder.InvalidateCache();

                var payload = Payload("camera",
                    "{\"action\":\"configure\",\"name\":\"__cam_echo__\",\"fieldOfView\":42,\"clearFlags\":\"Depth\"}");

                // The declared Outputs are the contract an agent plans against; if the response is missing any
                // of them, the caller gets pushed into calling a second skill just to get a value it should
                // have already had.
                Assert.That(SkillRouter.TryGetSkill("camera", out var info), Is.True);
                Assert.That(info.TryGetAction("configure", out var actionInfo), Is.True);
                var missing = actionInfo.Outputs.Where(key => payload[key] == null).ToArray();
                Assert.That(missing, Is.Empty,
                    $"Response is missing declared outputs: {string.Join(", ", missing)}");

                var applied = StringArray(payload["applied"]);
                Assert.That(applied, Is.EquivalentTo(new[] { "fieldOfView", "clearFlags" }),
                    "'applied' must name exactly the parameters written — listing an untouched " +
                    "property is how a caller comes to believe a write happened.");
                // Verify using a color parameter this call didn't send: "backgroundColor" is no longer a name
                // that could appear in `applied`, so asserting its absence wouldn't prove anything.
                Assert.That(applied, Does.Not.Contain("bgA"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        [Test]
        public void CameraSetProperties_NoParameters_AppliesNothingAndStillEchoes()
        {
            var go = new GameObject("__cam_noop__", typeof(Camera));
            try
            {
                GameObjectFinder.InvalidateCache();

                var payload = Payload("camera", "{\"action\":\"configure\",\"name\":\"__cam_noop__\"}");

                Assert.That(StringArray(payload["applied"]), Is.Empty,
                    "A call naming no properties applied none of them.");
                Assert.That(payload["fieldOfView"], Is.Not.Null,
                    "The echo is unconditional — it is how a caller reads current state after a no-op.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        // ---------- light_set_properties ----------

        [Test]
        public void LightSetProperties_A_WritesTheAlphaChannel()
        {
            var go = new GameObject("__light_a__", typeof(Light));
            try
            {
                GameObjectFinder.InvalidateCache();
                var light = go.GetComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, 1f, 1f, 1f);

                var payload = Payload("light",
                    "{\"action\":\"configure\",\"name\":\"__light_a__\",\"a\":0.5}");

                Assert.That(light.color.a, Is.EqualTo(0.5f).Within(0.001f));
                Assert.That(light.color.r, Is.EqualTo(1f).Within(0.001f),
                    "Each channel defaults to the light's current value, so an alpha-only call " +
                    "must not reset r/g/b to zero.");
                // Same parameter-name contract as camera_set_properties: the caller sends `a`, so what comes
                // back must be `a` — "color" is a Light property, not an input parameter it can send again.
                Assert.That(StringArray(payload["applied"]), Does.Contain("a"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        /// <summary>
        /// The <c>skipped</c> half of the story. A Directional light has no range, so a value the caller sent
        /// has nowhere to go — and a response that doesn't say so is indistinguishable from a "write succeeded"
        /// response, so the caller ends up calling a light that ignored its own setting.
        /// </summary>
        [Test]
        public void LightSetProperties_RangeOnDirectionalLight_IsReportedSkipped_NotSilentlyDropped()
        {
            var go = new GameObject("__light_dir__", typeof(Light));
            try
            {
                GameObjectFinder.InvalidateCache();
                var light = go.GetComponent<Light>();
                light.type = LightType.Directional;

                var payload = Payload("light",
                    "{\"action\":\"configure\",\"name\":\"__light_dir__\",\"range\":50,\"intensity\":2}");

                var applied = StringArray(payload["applied"]);
                var skipped = StringArray(payload["skipped"]);

                Assert.That(applied, Does.Contain("intensity"),
                    "The parameters the light does carry must still be applied.");
                Assert.That(applied, Does.Not.Contain("range"));
                Assert.That(skipped.Any(s => s.StartsWith("range", StringComparison.Ordinal)), Is.True,
                    $"A range sent to a Directional light must be reported as skipped. skipped=[{string.Join(" | ", skipped)}]");
                Assert.That(light.intensity, Is.EqualTo(2f).Within(0.001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        [Test]
        public void LightSetProperties_RangeOnPointLight_IsApplied_NotSkipped()
        {
            // The above skipped report is only meaningful if the same parameter is actually applied on a light
            // type that genuinely has that property.
            var go = new GameObject("__light_point__", typeof(Light));
            try
            {
                GameObjectFinder.InvalidateCache();
                var light = go.GetComponent<Light>();
                light.type = LightType.Point;

                var payload = Payload("light",
                    "{\"action\":\"configure\",\"name\":\"__light_point__\",\"range\":50}");

                Assert.That(StringArray(payload["applied"]), Does.Contain("range"));
                Assert.That(StringArray(payload["skipped"]), Is.Empty);
                Assert.That(light.range, Is.EqualTo(50f).Within(0.001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        [Test]
        public void LightSetProperties_SpotAngleOnPointLight_IsReportedSkipped()
        {
            var go = new GameObject("__light_spotless__", typeof(Light));
            try
            {
                GameObjectFinder.InvalidateCache();
                go.GetComponent<Light>().type = LightType.Point;

                var payload = Payload("light",
                    "{\"action\":\"configure\",\"name\":\"__light_spotless__\",\"spotAngle\":45}");

                Assert.That(StringArray(payload["skipped"]).Any(s => s.StartsWith("spotAngle", StringComparison.Ordinal)),
                    Is.True, "Only Spot lights have a cone angle; sending one elsewhere must be reported.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        // ---------- light:get_info ----------

        [Test]
        public void LightGetInfo_ReturnsAllDeclaredOutputs()
        {
            Assert.That(SkillRouter.TryGetSkill("light", out var info), Is.True);
            Assert.That(info.TryGetAction("get_info", out var getInfoAction), Is.True);
            Assert.That(getInfoAction.ReadOnly, Is.True);
            Assert.That(info.Category, Is.EqualTo(SkillCategory.Light));

            var go = new GameObject("__light_info__", typeof(Light));
            try
            {
                GameObjectFinder.InvalidateCache();
                go.GetComponent<Light>().intensity = 3.5f;

                var viaInfo = Payload("light", "{\"action\":\"get_info\",\"name\":\"__light_info__\"}");
                var missing = getInfoAction.Outputs.Where(key => viaInfo[key] == null).ToArray();
                Assert.That(missing, Is.Empty,
                    $"Response is missing declared outputs: {string.Join(", ", missing)}");
                Assert.That(viaInfo["intensity"]?.Value<float>(), Is.EqualTo(3.5f).Within(0.001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        // ---------- dryRun: target group ----------

        /// <summary>
        /// A skill that declares RequiresInput "gameObject" but accepts several differently-named locator
        /// parameters (name / path / instanceId / entityId) has no single "this one parameter is required" rule
        /// that can enforce it — each locator parameter is individually optional, so an empty request body
        /// passes validation and the agent is told this call is ready to go. The whole point of group
        /// validation is to make "you didn't name a target" sayable.
        /// </summary>
        [Test]
        public void DryRun_EmptyBodyOnGameObjectTargetSkill_ReportsSemanticErrorOnTarget()
        {
            var dry = JObject.Parse(SkillRouter.DryRun("camera", "{\"action\":\"configure\"}"));

            Assert.That(dry["valid"]?.Value<bool>(), Is.False,
                "An empty body names no camera; saying valid:true sends the agent into an execute that cannot work.");

            var semantic = dry["validation"]?["semanticErrors"] as JArray;
            Assert.That(semantic, Is.Not.Null.And.Not.Empty,
                $"Expected a semantic error for the missing target: {dry.ToString(Formatting.None)}");

            var targetError = semantic.FirstOrDefault(e => e["field"]?.ToString() == "target");
            Assert.That(targetError, Is.Not.Null,
                "The error belongs to no single parameter — the caller named none of them — so it is " +
                $"reported under field 'target'. Got: {semantic.ToString(Formatting.None)}");
            Assert.That(targetError["error"]?.ToString(), Does.Contain("name"),
                "The message must enumerate the locators that would satisfy the group.");
        }

        [Test]
        public void DryRun_BodyNamingATarget_IsValid()
        {
            // Without this, the assertion above could easily be satisfied by an implementation that just rejects every request body.
            var dry = JObject.Parse(SkillRouter.DryRun("camera",
                "{\"action\":\"configure\",\"name\":\"__anything__\",\"fieldOfView\":42}"));

            Assert.That(dry["valid"]?.Value<bool>(), Is.True,
                $"A body naming a target must validate — the group check is about absence, not existence: " +
                $"{dry.ToString(Formatting.None)}");
            Assert.That(dry["validation"]?["semanticErrors"]?.Type ?? JTokenType.Null,
                Is.EqualTo(JTokenType.Null));
        }

        [Test]
        public void DryRun_InstanceIdZero_CountsAsNoTarget()
        {
            // Agents often send {"instanceId": 0} verbatim from a template. The locator layer treats 0 as "not
            // supplied", and group validation must do the same, or this defense gets bypassed by exactly the
            // most common placeholder value.
            var dry = JObject.Parse(SkillRouter.DryRun("camera", "{\"action\":\"configure\",\"instanceId\":0}"));

            var semantic = dry["validation"]?["semanticErrors"] as JArray;
            Assert.That(semantic?.Any(e => e["field"]?.ToString() == "target"), Is.True,
                $"instanceId 0 is the locator layer's 'not supplied' value: {dry.ToString(Formatting.None)}");
        }

        [Test]
        public void DryRun_BlankName_CountsAsNoTarget()
        {
            var dry = JObject.Parse(SkillRouter.DryRun("camera", "{\"action\":\"configure\",\"name\":\"\"}"));

            var semantic = dry["validation"]?["semanticErrors"] as JArray;
            Assert.That(semantic?.Any(e => e["field"]?.ToString() == "target"), Is.True,
                $"An empty string is not a target: {dry.ToString(Formatting.None)}");
        }

        /// <summary>
        /// Every skill that declares a gameObject-shaped target token must give the same answer for an empty
        /// request body. The candidate set is derived from the registry rather than a hand-written list, so a
        /// skill added later is already covered without touching this test — and if a given skill's locator
        /// parameters ever stop intersecting the token word list, that surfaces here instead of silently losing coverage.
        /// </summary>
        [Test]
        public void DryRun_EveryGameObjectTargetSkill_RejectsAnEmptyBodyUnderSomeField()
        {
            var candidates = new System.Collections.Generic.List<(string Skill, string Action)>();
            foreach (var s in SkillRouter.GetAllSkillsSnapshotUnfiltered())
            {
                if (!s.SupportsDryRun) continue;
                if (s.HasActions)
                {
                    foreach (var a in s.ActionList)
                    {
                        if (a.RequiresInput != null &&
                            a.RequiresInput.Any(t => string.Equals(t, "gameObject", StringComparison.OrdinalIgnoreCase)) &&
                            a.AllowedParameterSet != null &&
                            new[] { "name", "path", "instanceId", "entityId" }.Any(p => a.AllowedParameterSet.Contains(p)))
                        {
                            candidates.Add((s.Name, a.Action));
                        }
                    }
                }
                else if (s.RequiresInput != null &&
                         s.RequiresInput.Any(t => string.Equals(t, "gameObject", StringComparison.OrdinalIgnoreCase)) &&
                         s.AllowedParameterSet != null &&
                         new[] { "name", "path", "instanceId", "entityId" }.Any(p => s.AllowedParameterSet.Contains(p)))
                {
                    candidates.Add((s.Name, null));
                }
            }

            Assert.That(candidates.Count, Is.GreaterThanOrEqualTo(20),
                $"Only {candidates.Count} skill/action targets qualified for the sweep.");

            var permissive = candidates.Where(c =>
            {
                var body = c.Action == null ? "{}" : $"{{\"action\":\"{c.Action}\"}}";
                var dry = JObject.Parse(SkillRouter.DryRun(c.Skill, body));
                return dry["valid"]?.Value<bool>() == true;
            }).Select(c => c.Action == null ? c.Skill : $"{c.Skill}:{c.Action}")
              .OrderBy(n => n, StringComparer.Ordinal).ToArray();

            Assert.That(permissive, Is.Empty,
                "These skills need a target but call an empty body valid, so an agent is told to " +
                $"execute a call that cannot resolve anything: {string.Join(", ", permissive.Take(20))}");
        }

        // ---------- dryRun: enum analyzers ----------

        [TestCase("camera", "configure", "clearFlags", "NoSuchFlag")]
        [TestCase("camera", "configure", "clearFlags", "99")]
        [TestCase("light", "configure", "shadows", "NoSuchShadow")]
        [TestCase("light", "configure", "shadows", "99")]
        public void DryRun_IllegalEnumValue_IsInvalidBeforeExecution(string skill, string action, string parameter, string value)
        {
            Assert.That(SkillRouter.HasSkill(skill), Is.True);

            var dry = JObject.Parse(SkillRouter.DryRun(skill,
                "{\"action\":\"" + action + "\",\"name\":\"__probe__\",\"" + parameter + "\":\"" + value + "\"}"));

            Assert.That(dry["valid"]?.Value<bool>(), Is.False,
                $"dryRun is where an agent looks before committing; {parameter}='{value}' must fail there too, " +
                $"not only in the executed call: {dry.ToString(Formatting.None)}");

            var semantic = dry["validation"]?["semanticErrors"] as JArray;
            Assert.That(semantic?.Any(e => e["field"]?.ToString() == parameter), Is.True,
                $"The error must be attributed to '{parameter}': {dry.ToString(Formatting.None)}");
        }

        [TestCase("camera", "configure", "clearFlags", "Depth")]
        [TestCase("camera", "configure", "clearFlags", "skybox")]
        [TestCase("light", "configure", "shadows", "Soft")]
        public void DryRun_LegalEnumValue_IsValid(string skill, string action, string parameter, string value)
        {
            Assert.That(SkillRouter.HasSkill(skill), Is.True);

            var dry = JObject.Parse(SkillRouter.DryRun(skill,
                "{\"action\":\"" + action + "\",\"name\":\"__probe__\",\"" + parameter + "\":\"" + value + "\"}"));

            Assert.That(dry["valid"]?.Value<bool>(), Is.True,
                $"{parameter}='{value}' is a legal value (case-insensitively): {dry.ToString(Formatting.None)}");
        }

        /// <summary>
        /// For a request body that was already correct, this analyzer must be completely invisible. It's
        /// deliberately not supposed to alter the plan: attaching steps/changes to every dryRun for these
        /// skills would change the answer callers get for calls that did nothing wrong — a check that's only
        /// meant to validate ends up altering a legal response, which is a breaking change wearing a bugfix's clothes.
        /// </summary>
        [Test]
        public void DryRun_AddingALegalEnum_LeavesValidationAndPlanBlocksUnchanged()
        {
            var withoutEnum = JObject.Parse(SkillRouter.DryRun("camera",
                "{\"action\":\"configure\",\"name\":\"__probe__\",\"fieldOfView\":42}"));
            var withLegalEnum = JObject.Parse(SkillRouter.DryRun("camera",
                "{\"action\":\"configure\",\"name\":\"__probe__\",\"fieldOfView\":42,\"clearFlags\":\"Depth\"}"));

            foreach (var block in new[] { "validation", "steps", "changes" })
            {
                Assert.That(JToken.DeepEquals(withLegalEnum[block] ?? JValue.CreateNull(),
                        withoutEnum[block] ?? JValue.CreateNull()),
                    Is.True,
                    $"The '{block}' block changed when a legal enum was added. The analyzer must only " +
                    $"stop saying valid:true to bad values, not alter the answer for good ones.\n" +
                    $"without={(withoutEnum[block] ?? JValue.CreateNull()).ToString(Formatting.None)}\n" +
                    $"with   ={(withLegalEnum[block] ?? JValue.CreateNull()).ToString(Formatting.None)}");
            }
        }

        [Test]
        public void DryRun_IsDeterministic_ForTheSameBody()
        {
            const string body = "{\"action\":\"configure\",\"name\":\"__probe__\",\"clearFlags\":\"Depth\",\"fieldOfView\":42}";
            Assert.That(SkillRouter.DryRun("camera", body),
                Is.EqualTo(SkillRouter.DryRun("camera", body)),
                "Two identical previews must be byte-identical, or the agent cannot cache one.");
        }

        // ---------- ui_configure_selectable ----------
        //
        // Selectable/Button comes from com.unity.ugui, not a hard dependency of this package. When the package
        // is missing, this whole block of test cases compiles out, instead of dragging down the entire test
        // assembly — including every camera/light/dryRun case above — just because a type can't be resolved.
        // Uses the same versionDefines + #if pattern as the Cinemachine test cases.
#if UGUI

        /// <summary>
        /// The earlier write guard only checked the four R channels, so a call passing only <c>normalG</c>
        /// would drop the entire color block, yet still report success.
        /// </summary>
        [TestCase("normalG")]
        [TestCase("normalB")]
        [TestCase("normalA")]
        public void UIConfigureSelectable_SingleNonRedChannel_StillWritesTheColorBlock(string parameter)
        {
            var go = NewButton("__sel_channel__");
            try
            {
                var button = go.GetComponent<Button>();
                var colors = button.colors;
                colors.normalColor = new Color(0.5f, 0.5f, 0.5f, 1f);
                button.colors = colors;

                var response = JObject.Parse(SkillRouter.Execute("ui",
                    "{\"action\":\"configure\",\"name\":\"__sel_channel__\",\"" + parameter + "\":0.25}"));
                Assert.That(response["errorCode"], Is.Null, response.ToString(Formatting.None));

                var after = button.colors.normalColor;
                float written = parameter == "normalG" ? after.g : parameter == "normalB" ? after.b : after.a;
                Assert.That(written, Is.EqualTo(0.25f).Within(0.001f),
                    $"{parameter} alone did not reach the colour block — the guard is still red-only.");
                Assert.That(after.r, Is.EqualTo(0.5f).Within(0.001f),
                    "Channels the caller did not name keep their current value.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        [TestCase("normalA")]
        [TestCase("highlightedA")]
        [TestCase("pressedA")]
        [TestCase("disabledA")]
        public void UIConfigureSelectable_EveryAlphaParameter_Exists_AndWrites(string parameter)
        {
            var go = NewButton("__sel_alpha__");
            try
            {
                var button = go.GetComponent<Button>();

                var response = JObject.Parse(SkillRouter.Execute("ui",
                    "{\"action\":\"configure\",\"name\":\"__sel_alpha__\",\"" + parameter + "\":0.4}"));

                Assert.That(response["errorCode"], Is.Null,
                    $"{parameter} must be an accepted parameter — a ColorBlock with three writable " +
                    $"channels cannot express a fade: {response.ToString(Formatting.None)}");

                var colors = button.colors;
                float alpha =
                    parameter == "normalA" ? colors.normalColor.a :
                    parameter == "highlightedA" ? colors.highlightedColor.a :
                    parameter == "pressedA" ? colors.pressedColor.a : colors.disabledColor.a;
                Assert.That(alpha, Is.EqualTo(0.4f).Within(0.001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        [Test]
        public void UIConfigureSelectable_UnnamedBlocks_AreLeftAlone()
        {
            var go = NewButton("__sel_preserve__");
            try
            {
                var button = go.GetComponent<Button>();
                var colors = button.colors;
                colors.pressedColor = new Color(0.1f, 0.2f, 0.3f, 0.4f);
                button.colors = colors;
                var pressedBefore = button.colors.pressedColor;

                var response = JObject.Parse(SkillRouter.Execute("ui",
                    "{\"action\":\"configure\",\"name\":\"__sel_preserve__\",\"normalA\":0.9}"));
                Assert.That(response["errorCode"], Is.Null, response.ToString(Formatting.None));

                Assert.That(button.colors.pressedColor, Is.EqualTo(pressedBefore),
                    "Naming one block must not rewrite the other three.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        [Test]
        public void UIConfigureSelectable_BadTransitionEnum_WritesNothing()
        {
            var go = NewButton("__sel_reject__");
            try
            {
                var button = go.GetComponent<Button>();
                var colors = button.colors;
                colors.normalColor = new Color(0.5f, 0.5f, 0.5f, 1f);
                button.colors = colors;
                bool interactableBefore = button.interactable;

                var response = JObject.Parse(SkillRouter.Execute("ui",
                    "{\"action\":\"configure\",\"name\":\"__sel_reject__\",\"transition\":\"NoSuchTransition\"," +
                    "\"interactable\":false,\"normalA\":0.1}"));

                Assert.That(response["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"),
                    response.ToString(Formatting.None));
                Assert.That(button.interactable, Is.EqualTo(interactableBefore),
                    "The interactable flag from the same call was committed despite the rejection.");
                Assert.That(button.colors.normalColor.a, Is.EqualTo(1f).Within(0.001f),
                    "The colour block from the same call was committed despite the rejection.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                GameObjectFinder.InvalidateCache();
            }
        }

        private static GameObject NewButton(string name)
        {
            Assert.That(SkillRouter.TryGetSkill("ui", out var uiSkill) && uiSkill.TryGetAction("configure", out _), Is.True);

            // Selectable needs a RectTransform, and Button itself provides Selectable. Nothing is rendered
            // here, so no Canvas parent is needed.
            var go = new GameObject(name, typeof(RectTransform), typeof(Button));
            GameObjectFinder.InvalidateCache();
            return go;
        }

        [Test]
        public void UIConfigureBatch_AtomicFalse_KeepsSuccessfulWritesAndTheirReadback()
        {
            var first = new GameObject("FirstRect", typeof(RectTransform));
            var last = new GameObject("LastRect", typeof(RectTransform));
            try
            {
                var firstRect = first.GetComponent<RectTransform>();
                var lastRect = last.GetComponent<RectTransform>();
                firstRect.anchoredPosition = new Vector2(2, 5);
                lastRect.anchoredPosition = new Vector2(3, 6);
                var payload = Payload("ui", "{\"action\":\"configure\",\"atomic\":false,\"items\":[" +
                    "{\"name\":\"FirstRect\",\"anchoredPosX\":12},{\"name\":\"MissingRect\",\"anchoredPosX\":20}," +
                    "{\"name\":\"LastRect\",\"anchoredPosX\":30}]}");

                Assert.That(firstRect.anchoredPosition, Is.EqualTo(new Vector2(12, 5)));
                Assert.That(lastRect.anchoredPosition, Is.EqualTo(new Vector2(30, 6)));
                Assert.That(payload.Value<bool>("completed"), Is.True);
                Assert.That(payload.Value<bool?>("success"), Is.False);
                Assert.That(payload.Value<int>("totalItems"), Is.EqualTo(3));
                Assert.That(payload.Value<int>("successCount"), Is.EqualTo(2));
                Assert.That(payload.Value<int>("failCount"), Is.EqualTo(1));
                var results = (JArray)payload["results"];
                Assert.That(results[0]["anchoredPosition3D"].Value<float>("x"), Is.EqualTo(firstRect.anchoredPosition.x));
                Assert.That(results[1].Value<string>("errorCode"), Is.EqualTo("TARGET_NOT_FOUND"));
                Assert.That(results[1].Value<string>("error"), Does.Contain("MissingRect"));
                Assert.That(results[2]["anchoredPosition3D"].Value<float>("x"), Is.EqualTo(lastRect.anchoredPosition.x));

                UnityEditor.Undo.PerformUndo();
                Assert.That(firstRect.anchoredPosition, Is.EqualTo(new Vector2(2, 5)));
                Assert.That(lastRect.anchoredPosition, Is.EqualTo(new Vector2(3, 6)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(last);
                UnityEngine.Object.DestroyImmediate(first);
            }
        }

        [Test]
        public void UIConfigureBatch_Default_RollsBackAWriteOnItemFailure()
        {
            var element = new GameObject("ValidRect", typeof(RectTransform));
            var nonUi = new GameObject("NoRect");
            try
            {
                var rect = element.GetComponent<RectTransform>();
                rect.anchoredPosition = new Vector2(2, 5);
                var response = JObject.Parse(SkillRouter.Execute("ui", "{\"action\":\"configure\",\"items\":[" +
                    "{\"name\":\"ValidRect\",\"anchoredPosX\":12},{\"name\":\"NoRect\",\"anchoredPosX\":20}]}"));

                Assert.That(response.Value<string>("errorCode"), Is.EqualTo("SEMANTIC_INVALID"), response.ToString());
                Assert.That(response.Value<bool>("rolledBack"), Is.True);
                Assert.That(response.Value<int>("revertedCount"), Is.EqualTo(1));
                Assert.That(response["results"][0].Value<bool>("reverted"), Is.True);
                Assert.That(rect.anchoredPosition, Is.EqualTo(new Vector2(2, 5)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(nonUi);
                UnityEngine.Object.DestroyImmediate(element);
            }
        }

        [Test]
        public void UIConfigureBatch_AtomicFalse_AllItemsFailedReturnsStructuredError()
        {
            var response = JObject.Parse(SkillRouter.Execute("ui", "{\"action\":\"configure\",\"atomic\":false," +
                "\"items\":[{\"name\":\"MissingRect\",\"anchoredPosX\":12}]}"));

            Assert.That(response.Value<string>("errorCode"), Is.EqualTo("SEMANTIC_INVALID"), response.ToString());
            Assert.That(response.Value<int>("successCount"), Is.Zero);
            Assert.That(response.Value<int>("failCount"), Is.EqualTo(1));
            Assert.That(response["results"][0].Value<string>("errorCode"), Is.EqualTo("TARGET_NOT_FOUND"));
        }

        [Test]
        public void UIConfigureBatch_AtomicFalse_PreviewsFailedItemsWithoutMutatingTheScene()
        {
            var element = new GameObject("ValidRect", typeof(RectTransform));
            try
            {
                var rect = element.GetComponent<RectTransform>();
                rect.anchoredPosition = new Vector2(2, 5);
                const string body = "{\"action\":\"configure\",\"atomic\":false,\"items\":[" +
                    "{\"name\":\"ValidRect\",\"anchoredPosX\":12},{\"name\":\"MissingRect\",\"anchoredPosX\":20}]}";

                var dryRun = JObject.Parse(SkillRouter.DryRun("ui", body));
                Assert.That(dryRun.Value<bool>("valid"), Is.True, dryRun.ToString());
                Assert.That(dryRun["validation"]["warnings"][0].Value<string>(), Does.Contain("items[1]").And.Contain("MissingRect"));

                var plan = JObject.Parse(SkillRouter.Plan("ui", body));
                Assert.That(plan.Value<bool>("valid"), Is.True, plan.ToString());
                var preview = plan["batchPreview"];
                Assert.That(preview.Value<bool?>("atomic"), Is.False);
                Assert.That(preview["items"][0].Value<bool>("valid"), Is.True);
                Assert.That(preview["items"][1].Value<bool?>("valid"), Is.False);
                Assert.That(preview["items"][1]["errors"][0].Value<string>(), Does.Contain("MissingRect"));
                Assert.That(rect.anchoredPosition, Is.EqualTo(new Vector2(2, 5)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(element);
            }
        }

        [Test]
        public void UIConfigureBatch_AtomicInsideAnItem_IsRejectedBeforeWriting()
        {
            var element = new GameObject("ValidRect", typeof(RectTransform));
            try
            {
                var rect = element.GetComponent<RectTransform>();
                rect.anchoredPosition = new Vector2(2, 5);
                var response = JObject.Parse(SkillRouter.Execute("ui", "{\"action\":\"configure\",\"items\":[" +
                    "{\"name\":\"ValidRect\",\"anchoredPosX\":12,\"atomic\":false}]}"));

                Assert.That(response.Value<string>("errorCode"), Is.EqualTo("SEMANTIC_INVALID"), response.ToString());
                Assert.That(response.Value<string>("error"), Does.Contain("top level"));
                Assert.That(rect.anchoredPosition, Is.EqualTo(new Vector2(2, 5)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(element);
            }
        }
#endif
    }
}

// Producer:Betsy
