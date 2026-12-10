using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// SkillMisnomers table integrity, and that SKILL_NOT_FOUND puts the known right skill first for a known wrong name.
    /// </summary>
    [TestFixture]
    public class SkillMisnomersTests
    {
        private SurfaceProfileKind _savedProfile;

        [SetUp]
        public void SetUp()
        {
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
        }

        [TearDown]
        public void TearDown() => SkillsSurfaceProfile.Current = _savedProfile;

        [Test]
        public void Keys_AreNotRegisteredSkills()
        {
            var registered = RegisteredSkillNames();
            var clashes = SkillMisnomers.All.Select(entry => entry.Key).Where(registered.Contains).ToArray();

            Assert.That(clashes, Is.Empty, "SkillMisnomers 的键不能是已注册 skill: " + string.Join(", ", clashes));
        }

        [Test]
        public void Values_AreRegisteredSkills()
        {
            var registered = RegisteredSkillNames();
            var unknown = SkillMisnomers.All.Select(entry => entry.Value).Where(value => !registered.Contains(value)).ToArray();

            Assert.That(unknown, Is.Empty, "SkillMisnomers 的值必须是已注册 skill: " + string.Join(", ", unknown));
        }

        [Test]
        public void ActionHints_AreRegisteredActions()
        {
            var issues = new List<string>();
            foreach (var entry in SkillMisnomers.AllWithActions)
            {
                if (string.IsNullOrEmpty(entry.Action))
                    continue;
                if (!SkillRouter.TryGetSkill(entry.Skill, out var skill))
                {
                    issues.Add($"{entry.WrongName} -> {entry.Skill}:{entry.Action} (skill not registered)");
                    continue;
                }
                if (!skill.TryGetAction(entry.Action, out _))
                    issues.Add($"{entry.WrongName} -> {entry.Skill}:{entry.Action} (action not registered on {entry.Skill})");
            }

            Assert.That(issues, Is.Empty, "SkillMisnomers action hints must be registered [SkillAction] names: " + string.Join(", ", issues));
        }

        [Test]
        public void KnownWrongName_GetsTheRightSkillFirst()
        {
            var body = JObject.Parse(SkillRouter.ResolveSkillNotFound("gameobject_move"));

            Assert.That((string)body["suggestedFixes"][0]["skill"], Is.EqualTo("gameobject"));
            Assert.That(SkillMisnomers.TryGetCorrection("gameobject_move", out var skill, out var action), Is.True);
            Assert.That(skill, Is.EqualTo("gameobject"));
            Assert.That(action, Is.EqualTo("set_transform"));
        }

        [Test]
        public void RetiredLegacySkills_MapToConsolidatedSkillsWithActions()
        {
            Assert.That(SkillMisnomers.TryGetCorrection("gameobject_create", out var goSkill, out var goAction), Is.True);
            Assert.That((goSkill, goAction), Is.EqualTo(("gameobject", "create")));

            Assert.That(SkillMisnomers.TryGetCorrection("component_set_property", out var compSkill, out var compAction), Is.True);
            Assert.That((compSkill, compAction), Is.EqualTo(("component", "set")));

            Assert.That(SkillMisnomers.TryGetCorrection("material_set_color", out var matSkill, out var matAction), Is.True);
            Assert.That((matSkill, matAction), Is.EqualTo(("material", "patch")));

            Assert.That(SkillMisnomers.TryGetCorrection("prefab_instantiate", out var pfSkill, out var pfAction), Is.True);
            Assert.That((pfSkill, pfAction), Is.EqualTo(("prefab", "instantiate")));

            Assert.That(SkillMisnomers.TryGetCorrection("prefab_add_component", out var peSkill, out var peAction), Is.True);
            Assert.That((peSkill, peAction), Is.EqualTo(("prefab", "edit")));
        }

        [Test]
        public void EquivalentLegacyGrants_ResolveToRegisteredActionsWithoutOtherResourceAccess()
        {
            foreach (var entry in SkillMisnomers.EquivalentPermissionKeys)
            {
                Assert.That(SkillRouter.TryResolvePermissionKey(entry.Value, out _, out var action), Is.True, entry.Key);
                Assert.That(action, Is.Not.Null, entry.Key);
                if (string.Equals(entry.Key, "asset_import", StringComparison.Ordinal))
                {
                    Assert.That(entry.Value, Is.EqualTo("asset:import"));
                    continue;
                }

                Assert.That(SkillMisnomers.TryGetCorrection(entry.Key, out var skill, out var name), Is.True, entry.Key);
                Assert.That(entry.Value, Is.EqualTo($"{skill}:{name}"), entry.Key);
                if (entry.Value != "asset:import")
                    Assert.That(action.SupportsBatchItems, Is.False, entry.Key);
            }
        }

        [TestCase("scriptableobject_export_json", "scriptable_object", "get_json", "export_json")]
        [TestCase("scene_dependency_analyze", "scene", "dependencies", "export_dependencies")]
        public void RetiredMixedExports_SuggestActionForSuppliedArguments(string old, string resource, string read, string write)
        {
            var get = JObject.Parse(SkillRouter.Execute(old, "{}"));
            var export = JObject.Parse(SkillRouter.Execute(old, "{\"savePath\":\"Assets/tmp.txt\"}"));
            Assert.That((string)get["suggestedFixes"][0]["skill"], Is.EqualTo(resource));
            Assert.That((string)get["suggestedFixes"][0]["args"]["action"], Is.EqualTo(read));
            Assert.That((string)export["suggestedFixes"][0]["args"]["action"], Is.EqualTo(write));
        }

        [Test]
        public void OldAssetImportShape_SuggestsAssetImportActionInsteadOfImporterSettings()
        {
            const string body = "{\"sourcePath\":\"source.txt\",\"destinationPath\":\"Assets/destination.txt\"}";
            var response = JObject.Parse(SkillRouter.Execute("asset_import", body));
            Assert.That((string)response["errorCode"], Is.EqualTo("MISSING_PARAM"));
            Assert.That((string)response["suggestedFixes"][0]["skill"], Is.EqualTo("asset"));
            Assert.That((string)response["suggestedFixes"][0]["args"]["action"], Is.EqualTo("import"));
        }

        [TestCase(0, 0d)]
        [TestCase(1, 0.01d)]
        [TestCase(60, 0.6d)]
        [TestCase(100, 1d)]
        public void RetiredAudioImport_RetryKeepsPercentageUnits(int oldQuality, double normalized)
        {
            var request = new JObject { ["quality"] = oldQuality }.ToString();
            var fix = JObject.Parse(SkillRouter.Execute("audio_set_import_settings", request))["suggestedFixes"][0];
            Assert.That((string)fix["skill"], Is.EqualTo("asset_import"));
            Assert.That((string)fix["args"]["action"], Is.EqualTo("set_settings"));
            Assert.That(fix["args"].Value<double?>("quality"), Is.EqualTo(normalized).Within(1e-6));
            var other = JObject.Parse(SkillRouter.Execute("audio_set_settings", request))["suggestedFixes"][0];
            Assert.That((string)other["skill"], Is.EqualTo("audio"));
            Assert.That(other["args"]["quality"], Is.Null);
        }

        [TestCase("model_find_assets", "Model")]
        [TestCase("texture_find_assets", "Texture2D")]
        public void RetiredAssetSearch_RetryKeepsTypeAndFilter(string old, string type)
        {
            var fix = JObject.Parse(SkillRouter.Execute(old, "{\"filter\":\"l:ui Logo\"}"))["suggestedFixes"][0];
            Assert.That((string)fix["args"]["assetType"], Is.EqualTo(type));
            Assert.That((string)fix["args"]["searchFilter"], Is.EqualTo("l:ui Logo"));
        }

        [TestCase("texture_get_info", "assetType", "Texture2D")]
        [TestCase("graphics_get_shader_stripping", "section", "shader_stripping")]
        [TestCase("graphics_list_always_included_shaders", "section", "always_included_shaders")]
        [TestCase("postprocess_set_bloom", "effectType", "Bloom")]
        [TestCase("postprocess_set_depth_of_field", "effectType", "DepthOfField")]
        public void RetiredSpecializations_RetrySelectsTheOldBranch(string old, string parameter, string expected)
        {
            var args = JObject.Parse(SkillRouter.Execute(old, "{}"))["suggestedFixes"][0]["args"];
            Assert.That((string)args[parameter], Is.EqualTo(expected));
        }

        [TestCase("postprocess_set_parameter", "postProcessOnly", true)]
        [TestCase("postprocess_list_effects", "postProcessOnly", true)]
        [TestCase("ui_set_rect_transform_batch", "atomic", false)]
        public void RetiredSpecializations_RetryKeepsBehaviorFlags(string old, string parameter, bool expected)
        {
            var args = JObject.Parse(SkillRouter.Execute(old, "{}"))["suggestedFixes"][0]["args"];
            Assert.That(args.Value<bool?>(parameter), Is.EqualTo(expected));
        }

        [TestCase("animator_get_parameters", "animator", "get_parameters")]
        [TestCase("animator_list_states", "animator", "list_states")]
        [TestCase("audio_find_sources_in_scene", "audio", "find_sources")]
        [TestCase("audio_get_source_info", "audio", "get_source_info")]
        [TestCase("audio_get_settings", "asset_import", "get_settings")]
        [TestCase("model_get_animations_info", "asset_import", "get_animation_clips")]
        [TestCase("model_get_rig_info", "asset_import", "get_skeleton")]
        [TestCase("texture_get_platform_settings", "asset_import", "get_platform_settings")]
        [TestCase("graphics_get_quality_settings", "graphics", "get_quality")]
        [TestCase("graphics_get_render_pipeline_assets", "graphics", "list_srp_assets")]
        [TestCase("urp_get_info", "graphics", "get_urp_asset")]
        [TestCase("urp_list_renderer_features", "graphics", "list_urp_features")]
        public void LegacyReads_AreExposedWithoutApprovalWhenSceneAuthoringIsDisabled(string old, string resource, string name)
        {
            SkillsSurfaceProfile.Current = SurfaceProfileKind.NoSceneAuthoring;
            Assert.That(SkillMisnomers.TryGetCorrection(old, out var skillName, out var actionName), Is.True);
            Assert.That((skillName, actionName), Is.EqualTo((resource, name)));
            Assert.That(SkillRouter.TryResolvePermissionKey($"{resource}:{name}", out var skill, out var action), Is.True);
            Assert.That(action.ReadOnly, Is.True);
            Assert.That(SkillsModeManager.ApprovalBehaviorForAction(action), Is.EqualTo("allow"));
            Assert.That(SkillsSurfaceProfile.IsActionExcluded(skill, action), Is.False);
        }

        [TestCase("ui_create_button", "create", "type", "button")]
        [TestCase("UI_CREATE_INPUTFIELD", "create", "type", "inputfield")]
        [TestCase("shadergraph_list_templates", "inspect", "mode", "templates")]
        [TestCase("shadergraph_disconnect_nodes", "edge", "operation", "disconnect")]
        [TestCase("animator_set_parameter", "parameter", "mode", "set")]
        public void RetryIncludesDiscriminatorFromLegacyName(string name, string action, string parameter, string value)
        {
            var fix = JObject.Parse(SkillRouter.ResolveSkillNotFound(name))["suggestedFixes"][0];
            Assert.That((string)fix["args"]["action"], Is.EqualTo(action));
            Assert.That((string)fix["args"][parameter], Is.EqualTo(value));
        }

        [Test]
        public void UnknownName_StillGetsNearestNames()
        {
            var body = JObject.Parse(SkillRouter.ResolveSkillNotFound("scene_creat"));

            Assert.That((string)body["suggestedFixes"][0]["reason"], Is.EqualTo("Closest registered skill name"));
        }

        private static HashSet<string> RegisteredSkillNames()
        {
            var skills = (JArray)JObject.Parse(SkillRouter.GetFilteredManifest("?full=1"))["skills"];
            return new HashSet<string>(skills.Select(skill => (string)skill["name"]), StringComparer.OrdinalIgnoreCase);
        }
    }
}

// Producer:Betsy
