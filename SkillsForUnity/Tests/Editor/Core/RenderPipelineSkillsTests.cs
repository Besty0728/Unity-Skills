using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class RenderPipelineSkillsTests
    {
        private static JObject ToJObject(object result)
        {
            return JObject.Parse(JsonConvert.SerializeObject(result));
        }

        [Test]
        public void GraphicsGetOverview_ReturnsSuccess()
        {
            var result = ToJObject(GraphicsSkills.ManageGraphics("get_settings", section: "overview"));

            Assert.IsTrue(result["success"]?.Value<bool>() ?? false);
            Assert.IsNotNull(result["currentQuality"]);
            Assert.IsNotNull(result["shaderStripping"]);
        }

        [Test]
        public void NewRenderingSkills_AreRegistered()
        {
            var all = SkillRouter.GetAllSkillsSnapshotUnfiltered()
                .ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);

            Assert.IsTrue(all.TryGetValue("graphics", out var graphics));
            Assert.IsTrue(graphics.TryGetAction("get_settings", out _));
            Assert.IsTrue(graphics.TryGetAction("urp_asset", out _));
            Assert.IsTrue(graphics.TryGetAction("urp_feature", out _));

            Assert.IsTrue(all.TryGetValue("volume", out var volume));
            Assert.IsTrue(volume.TryGetAction("create_profile", out _));
            Assert.IsTrue(volume.TryGetAction("patch", out _));
            Assert.IsTrue(volume.TryGetAction("list", out _));

            Assert.IsTrue(all.TryGetValue("decal", out var decal));
            Assert.IsTrue(decal.TryGetAction("create", out _));
            Assert.IsTrue(decal.TryGetAction("configure", out _));

            Assert.IsTrue(all.TryGetValue("shader", out var shader));
            Assert.IsTrue(shader.TryGetAction("compile_check", out _));

            Assert.IsTrue(all.TryGetValue("shadergraph", out var shadergraph));
            Assert.IsTrue(shadergraph.TryGetAction("inspect", out _));
        }

        [Test]
        public void LegacyProjectQualitySkills_AreRemoved()
        {
            Assert.IsFalse(SkillRouter.HasSkill("project_get_quality_settings"));
            Assert.IsFalse(SkillRouter.HasSkill("project_set_quality_level"));
            Assert.IsFalse(SkillRouter.HasSkill("graphics_get_overview"));
            Assert.IsFalse(SkillRouter.HasSkill("volume_profile_create"));
            Assert.IsFalse(SkillRouter.HasSkill("postprocess_list_effects"));
            Assert.IsFalse(SkillRouter.HasSkill("urp_get_info"));
            Assert.IsFalse(SkillRouter.HasSkill("decal_create"));
            Assert.IsFalse(SkillRouter.HasSkill("shadergraph_get_info"));
        }
    }
}

// Producer:Betsy
