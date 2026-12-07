using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class ShaderGraphSkillsTests
    {
        private static JObject ToJObject(object result)
        {
            return JObject.Parse(JsonConvert.SerializeObject(result));
        }

        [Test]
        public void ShaderGraphSkills_AreRegistered()
        {
            Assert.IsTrue(SkillRouter.HasSkill("shadergraph"));

            var skill = SkillRouter.GetAllSkillsSnapshotUnfiltered()
                .FirstOrDefault(s => string.Equals(s.Name, "shadergraph", System.StringComparison.OrdinalIgnoreCase));
            Assert.IsNotNull(skill, "Consolidated shadergraph skill should exist in SkillRouter.");
            Assert.IsTrue(skill.TryGetAction("create", out _));
            Assert.IsTrue(skill.TryGetAction("inspect", out _));
            Assert.IsTrue(skill.TryGetAction("blackboard", out _));
            Assert.IsTrue(skill.TryGetAction("node", out _));
            Assert.IsTrue(skill.TryGetAction("edge", out _));
            Assert.IsTrue(skill.TryGetAction("validate", out _));
            Assert.IsTrue(skill.TryGetAction("target_settings", out _));

            Assert.IsFalse(SkillRouter.HasSkill("shadergraph_list_templates"));
            Assert.IsFalse(SkillRouter.HasSkill("shadergraph_create_graph"));
            Assert.IsFalse(SkillRouter.HasSkill("shadergraph_add_node"));
        }

        [Test]
        public void ShaderGraphListTemplates_ReturnsTemplatesOrFallback()
        {
            var result = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "templates"));

            if (result["success"]?.Value<bool>() == true)
            {
                Assert.That(result["count"]?.Value<int>() ?? 0, Is.GreaterThanOrEqualTo(0));
                Assert.IsNotNull(result["templates"]);
            }
            else
            {
                StringAssert.Contains("Shader Graph package", result["error"]?.ToString());
            }
        }

        [Test]
        public void ShaderGraphConstrainedEditing_WorksWhenPackageInstalled()
        {
            var templateProbe = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "templates"));
            if (templateProbe["success"]?.Value<bool>() != true)
            {
                Assert.Pass("Current test host does not have Shader Graph installed.");
                return;
            }

            const string assetPath = "Assets/Temp/ShaderGraphSkillTests/SkillTestSubGraph.shadersubgraph";
            try
            {
                AssetDatabase.DeleteAsset(assetPath);

                var created = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                    "create",
                    savePath: assetPath,
                    kind: "subgraph"));
                Assert.IsTrue(created["success"]?.Value<bool>() ?? false);

                var addedProperty = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                    "blackboard",
                    assetPath: assetPath,
                    operation: "add_property",
                    propertyType: "float",
                    displayName: "Amplitude",
                    referenceName: "_Amplitude",
                    value: 1.5f));
                Assert.IsTrue(addedProperty["success"]?.Value<bool>() ?? false);

                var addedKeyword = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                    "blackboard",
                    assetPath: assetPath,
                    operation: "add_keyword",
                    keywordType: "Boolean",
                    displayName: "Use Detail",
                    referenceName: "_USE_DETAIL_ON"));
                Assert.IsTrue(addedKeyword["success"]?.Value<bool>() ?? false);

                var properties = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                    "inspect",
                    mode: "properties",
                    assetPath: assetPath));
                Assert.IsTrue(properties["success"]?.Value<bool>() ?? false);
                Assert.That(properties["count"]?.Value<int>() ?? 0, Is.GreaterThanOrEqualTo(1));

                var keywords = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                    "inspect",
                    mode: "keywords",
                    assetPath: assetPath));
                Assert.IsTrue(keywords["success"]?.Value<bool>() ?? false);
                Assert.That(keywords["count"]?.Value<int>() ?? 0, Is.GreaterThanOrEqualTo(1));

                var info = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                    "inspect",
                    mode: "info",
                    assetPath: assetPath));
                Assert.IsTrue(info["success"]?.Value<bool>() ?? false);
                Assert.That(info["kind"]?.ToString(), Is.EqualTo("SubGraph"));
            }
            finally
            {
                var directory = "Assets/Temp/ShaderGraphSkillTests";
                if (AssetDatabase.IsValidFolder(directory))
                    AssetDatabase.DeleteAsset(directory);
            }
        }

        [Test]
        public void ShaderGraphCreateGraph_WorksWithTemplateOrBlankFallback()
        {
            var templateProbe = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "templates"));
            if (templateProbe["success"]?.Value<bool>() != true)
            {
                Assert.Pass("Current test host does not have Shader Graph installed.");
                return;
            }

            const string assetPath = "Assets/Temp/ShaderGraphSkillTests/SkillTestGraph.shadergraph";
            try
            {
                AssetDatabase.DeleteAsset(assetPath);

                var created = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                    "create",
                    savePath: assetPath,
                    kind: "graph"));
                Assert.IsTrue(created["success"]?.Value<bool>() ?? false);

                var info = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                    "inspect",
                    mode: "info",
                    assetPath: assetPath));
                Assert.IsTrue(info["success"]?.Value<bool>() ?? false);
                Assert.That(info["kind"]?.ToString(), Is.EqualTo("Graph"));
            }
            finally
            {
                var directory = "Assets/Temp/ShaderGraphSkillTests";
                if (AssetDatabase.IsValidFolder(directory))
                    AssetDatabase.DeleteAsset(directory);
            }
        }
    }
}

// Producer:Betsy
