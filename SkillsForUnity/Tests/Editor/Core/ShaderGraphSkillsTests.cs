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

        [TestCase("templates", "templates")]
        [TestCase("supported_nodes", "nodes")]
        public void ShaderGraphCatalogInspection_HonorsPagingKeys(string mode, string output)
        {
            var full = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: mode));
            if (full["error"]?.ToString().Contains("Shader Graph package") == true)
                Assert.Ignore("Shader Graph package is unavailable.");

            Assert.That(full["success"]?.Value<bool>(), Is.True, full.ToString());
            AssertPagedList(mode, null, output, (JArray)full[output]);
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

                AssertPagedList("properties", assetPath, "properties", (JArray)properties["properties"]);
                AssertPagedList("keywords", assetPath, "keywords", (JArray)keywords["keywords"]);
                var structure = InspectWithPaging("structure", assetPath);
                Assert.That(structure["pagingIgnored"]?.ToString(),
                    Does.Contain("nodes").And.Contain("edges").And.Contain("properties").And.Contain("keywords"));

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

        private static void AssertPagedList(string mode, string assetPath, string output, JArray full)
        {
            var page = InspectWithPaging(mode, assetPath);
            Assert.That(page["totalCount"]?.Value<int>(), Is.EqualTo(full.Count), page.ToString());
            Assert.That(JToken.DeepEquals(page[output], new JArray(full.Take(1))), Is.True, page.ToString());
        }

        private static JObject InspectWithPaging(string mode, string assetPath)
        {
            var args = new JObject { ["action"] = "inspect", ["mode"] = mode, ["pageLimit"] = 1 };
            if (assetPath != null)
                args["assetPath"] = assetPath;
            var response = JObject.Parse(SkillRouter.Execute("shadergraph", args.ToString(Formatting.None)));
            Assert.That(response["status"]?.ToString(), Is.EqualTo("success"), response.ToString());
            return (JObject)response["result"];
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
