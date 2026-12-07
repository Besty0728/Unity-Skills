using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class ShaderGraphNodeEditingTests
    {
        private const string TestDirectory = "Assets/Temp/ShaderGraphNodeEditingTests";

        private static JObject ToJObject(object result)
        {
            return JObject.Parse(JsonConvert.SerializeObject(result));
        }

        private static JObject GetNode(JObject structure, string nodeId)
        {
            return (structure["nodes"] as JArray)?.Children<JObject>()
                .FirstOrDefault(node => node["nodeId"]?.ToString() == nodeId);
        }

        private static int GetSlotId(JObject node, string direction, int index)
        {
            var slot = (node["slots"] as JArray)?.Children<JObject>()
                .Where(item => item["direction"]?.ToString() == direction)
                .Skip(index)
                .FirstOrDefault();

            Assert.IsNotNull(slot, $"Missing {direction} slot at index {index} on node {node?["nodeId"]}");
            return slot["slotId"].Value<int>();
        }

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(TestDirectory);
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(TestDirectory);
        }

        [Test]
        public void ShaderGraphListSupportedNodes_ReturnsWhitelistedSubset()
        {
            var templates = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "templates"));
            if (templates["success"]?.Value<bool>() != true)
            {
                Assert.Pass("Current test host does not have Shader Graph installed.");
                return;
            }

            var result = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "supported_nodes"));
            Assert.IsTrue(result["success"]?.Value<bool>() ?? false);
            Assert.That(result["count"]?.Value<int>() ?? 0, Is.GreaterThanOrEqualTo(28));

            var vector1 = (result["nodes"] as JArray)?.Children<JObject>()
                .FirstOrDefault(node => node["nodeType"]?.ToString() == "Vector1Node");
            Assert.IsNotNull(vector1);
            Assert.IsNotNull(vector1["slots"]);
            Assert.IsNotNull(vector1["settings"]);
        }

        [Test]
        public void ShaderGraphNodeEditing_WorksOnGraph()
        {
            var templates = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "templates"));
            if (templates["success"]?.Value<bool>() != true)
            {
                Assert.Pass("Current test host does not have Shader Graph installed.");
                return;
            }

            var assetPath = $"{TestDirectory}/GraphNodeEditing.shadergraph";
            RenderPipelineSkillsCommon.EnsureAssetFolderExists(assetPath);

            var created = ToJObject(ShaderGraphSkills.ManageShaderGraph("create", savePath: assetPath, kind: "graph"));
            Assert.IsTrue(created["success"]?.Value<bool>() ?? false);

            var added = ToJObject(ShaderGraphSkills.ManageShaderGraph("node", assetPath: assetPath, operation: "add", nodeType: "Vector1Node", x: 10f, y: 20f, settings: new { value = 0.5f }));
            Assert.IsTrue(added["success"]?.Value<bool>() ?? false);
            var nodeId = added["node"]?["nodeId"]?.ToString();
            Assert.IsNotNull(nodeId);

            var moved = ToJObject(ShaderGraphSkills.ManageShaderGraph("node", assetPath: assetPath, operation: "move", nodeId: nodeId, x: 64f, y: 96f));
            Assert.IsTrue(moved["success"]?.Value<bool>() ?? false);

            var structure = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "structure", assetPath: assetPath));
            var node = GetNode(structure, nodeId);
            Assert.IsNotNull(node);
            Assert.AreEqual("Vector1Node", node["type"]?.ToString());
            Assert.IsNotNull(node["slots"]);
            Assert.AreEqual(64f, node["position"]?["x"]?.Value<float>() ?? -1f);
            Assert.AreEqual(96f, node["position"]?["y"]?.Value<float>() ?? -1f);

            var removed = ToJObject(ShaderGraphSkills.ManageShaderGraph("node_remove", assetPath: assetPath, nodeId: nodeId));
            Assert.IsTrue(removed["success"]?.Value<bool>() ?? false);
        }

        [Test]
        public void ShaderGraphNodeEditing_WorksOnSubGraph_AndRejectsInvalidOperations()
        {
            var templates = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "templates"));
            if (templates["success"]?.Value<bool>() != true)
            {
                Assert.Pass("Current test host does not have Shader Graph installed.");
                return;
            }

            var assetPath = $"{TestDirectory}/SubGraphNodeEditing.shadersubgraph";
            RenderPipelineSkillsCommon.EnsureAssetFolderExists(assetPath);

            var created = ToJObject(ShaderGraphSkills.ManageShaderGraph("create", savePath: assetPath, kind: "subgraph"));
            Assert.IsTrue(created["success"]?.Value<bool>() ?? false);

            var addProperty = ToJObject(ShaderGraphSkills.ManageShaderGraph("blackboard", assetPath: assetPath, operation: "add_property", propertyType: "float", displayName: "Strength", referenceName: "_Strength", value: 1f));
            Assert.IsTrue(addProperty["success"]?.Value<bool>() ?? false);

            var propertyNode = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                "node",
                assetPath: assetPath,
                operation: "add",
                nodeType: "PropertyNode",
                x: 0f,
                y: 0f,
                settings: new { propertyReferenceName = "_Strength" }));
            Assert.IsTrue(propertyNode["success"]?.Value<bool>() ?? false);

            var vector1Node = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                "node",
                assetPath: assetPath,
                operation: "add",
                nodeType: "Vector1Node",
                x: 180f,
                y: 0f,
                settings: new { value = 0.25f }));
            Assert.IsTrue(vector1Node["success"]?.Value<bool>() ?? false);

            var addNode = ToJObject(ShaderGraphSkills.ManageShaderGraph("node", assetPath: assetPath, operation: "add", nodeType: "AddNode", x: 360f, y: 0f));
            Assert.IsTrue(addNode["success"]?.Value<bool>() ?? false);

            var propertyNodeId = propertyNode["node"]?["nodeId"]?.ToString();
            var vector1NodeId = vector1Node["node"]?["nodeId"]?.ToString();
            var addNodeId = addNode["node"]?["nodeId"]?.ToString();

            var structure = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "structure", assetPath: assetPath));
            var propertyNodeStruct = GetNode(structure, propertyNodeId);
            var vector1NodeStruct = GetNode(structure, vector1NodeId);
            var addNodeStruct = GetNode(structure, addNodeId);

            Assert.IsNotNull(propertyNodeStruct);
            Assert.IsNotNull(vector1NodeStruct);
            Assert.IsNotNull(addNodeStruct);
            Assert.That((vector1NodeStruct["slots"] as JArray)?.Children<JObject>().Any(slot => slot["defaultValue"] != null) ?? false, Is.True);

            var propertyOutputSlot = GetSlotId(propertyNodeStruct, "output", 0);
            var vectorInputSlot = GetSlotId(vector1NodeStruct, "input", 0);
            var vectorOutputSlot = GetSlotId(vector1NodeStruct, "output", 0);
            var addInputSlot0 = GetSlotId(addNodeStruct, "input", 0);
            var addInputSlot1 = GetSlotId(addNodeStruct, "input", 1);

            var setDefault = ToJObject(ShaderGraphSkills.ManageShaderGraph("node", assetPath: assetPath, operation: "set_defaults", nodeId: vector1NodeId, slotId: vectorInputSlot, value: 0.75f));
            Assert.IsTrue(setDefault["success"]?.Value<bool>() ?? false);

            var connectA = ToJObject(ShaderGraphSkills.ManageShaderGraph("edge", assetPath: assetPath, operation: "connect", fromNodeId: propertyNodeId, fromSlotId: propertyOutputSlot, toNodeId: addNodeId, toSlotId: addInputSlot0));
            Assert.IsTrue(connectA["success"]?.Value<bool>() ?? false);

            var connectB = ToJObject(ShaderGraphSkills.ManageShaderGraph("edge", assetPath: assetPath, operation: "connect", fromNodeId: vector1NodeId, fromSlotId: vectorOutputSlot, toNodeId: addNodeId, toSlotId: addInputSlot1));
            Assert.IsTrue(connectB["success"]?.Value<bool>() ?? false);

            var connectedDefault = ToJObject(ShaderGraphSkills.ManageShaderGraph("node", assetPath: assetPath, operation: "set_defaults", nodeId: addNodeId, slotId: addInputSlot1, value: 1f));
            StringAssert.Contains("connected", connectedDefault["error"]?.ToString());

            var disconnect = ToJObject(ShaderGraphSkills.ManageShaderGraph("edge", assetPath: assetPath, operation: "disconnect", fromNodeId: vector1NodeId, fromSlotId: vectorOutputSlot, toNodeId: addNodeId, toSlotId: addInputSlot1));
            Assert.IsTrue(disconnect["success"]?.Value<bool>() ?? false);

            var setSettings = ToJObject(ShaderGraphSkills.ManageShaderGraph("node", assetPath: assetPath, operation: "set_settings", nodeId: vector1NodeId, settings: new { value = 1.25f }));
            Assert.IsTrue(setSettings["success"]?.Value<bool>() ?? false);

            var invalidField = ToJObject(ShaderGraphSkills.ManageShaderGraph("node", assetPath: assetPath, operation: "set_settings", nodeId: vector1NodeId, settings: new { invalid = 1f }));
            StringAssert.Contains("Unsupported setting", invalidField["error"]?.ToString());

            var missingProperty = ToJObject(ShaderGraphSkills.ManageShaderGraph(
                "node",
                assetPath: assetPath,
                operation: "add",
                nodeType: "PropertyNode",
                x: 0f,
                y: 180f,
                settings: new { propertyReferenceName = "_Missing" }));
            StringAssert.Contains("was not found", missingProperty["error"]?.ToString());

            var unsupportedNode = ToJObject(ShaderGraphSkills.ManageShaderGraph("node", assetPath: assetPath, operation: "add", nodeType: "TimeNode"));
            StringAssert.Contains("Unsupported nodeType", unsupportedNode["error"]?.ToString());

            structure = ToJObject(ShaderGraphSkills.ManageShaderGraph("inspect", mode: "structure", assetPath: assetPath));
            vector1NodeStruct = GetNode(structure, vector1NodeId);
            Assert.AreEqual(1.25f, vector1NodeStruct["settings"]?["value"]?.Value<float>() ?? -1f);

            var removed = ToJObject(ShaderGraphSkills.ManageShaderGraph("node_remove", assetPath: assetPath, nodeId: addNodeId));
            Assert.IsTrue(removed["success"]?.Value<bool>() ?? false);
            Assert.That(removed["node"]?["removedEdgeCount"]?.Value<int>() ?? 0, Is.GreaterThanOrEqualTo(1));
        }
    }
}

// Producer:Betsy
