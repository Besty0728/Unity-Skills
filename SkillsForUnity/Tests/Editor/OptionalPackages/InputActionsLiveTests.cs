using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace UnitySkills.Tests.OptionalPackages
{
    public sealed class InputActionsLiveTests : OptionalPackageTestBase
    {
        protected override string ProbeSkill => "input_actions:check";
        private const string Asset = ProbeFolder + "/Controls.inputactions";

        private static JObject Edit(string action, JObject args)
        {
            args["assetPath"] = Asset;
            return Ok(Run("input_actions:" + action, args));
        }

        private static void CreateAsset(string actionType = "Button")
        {
            EnsureProbeFolder();
            Edit("action_map", new JObject { ["mapName"] = "Gameplay" });
            Edit("action", new JObject { ["mapName"] = "Gameplay", ["inputName"] = "Move", ["actionType"] = actionType });
        }

        [Test]
        public void RenamingAnActionPreservesBindingAndActionIdentifiers()
        {
            CreateAsset();
            var before = Edit("binding", new JObject
            {
                ["mapName"] = "Gameplay", ["inputName"] = "Move", ["controlPath"] = "<Keyboard>/space"
            })["asset"]["maps"][0];
            var after = Edit("action", new JObject
            {
                ["mode"] = "set", ["mapName"] = "Gameplay", ["inputName"] = "Move", ["newName"] = "Jump"
            })["asset"]["maps"][0];

            Assert.That((string)after["actions"][0]["name"], Is.EqualTo("Jump"));
            Assert.That((string)after["actions"][0]["id"], Is.EqualTo((string)before["actions"][0]["id"]));
            Assert.That((string)after["bindings"][0]["action"], Is.EqualTo("Jump"));
            Assert.That((string)after["bindings"][0]["id"], Is.EqualTo((string)before["bindings"][0]["id"]));
        }

        [Test]
        public void CompositePartsRoundTripThroughTheImporter()
        {
            CreateAsset("Value");
            var result = Edit("binding", new JObject
            {
                ["mapName"] = "Gameplay", ["inputName"] = "Move", ["composite"] = "2DVector",
                ["parts"] = new JArray(new[] { ("up", "w"), ("down", "s"), ("left", "a"), ("right", "d") }
                    .Select(x => new JObject { ["name"] = x.Item1, ["controlPath"] = "<Keyboard>/" + x.Item2 }))
            });
            var bindings = (JArray)result["asset"]["maps"][0]["bindings"];
            Assert.That(bindings.Count, Is.EqualTo(5));
            Assert.That((bool)bindings[0]["isComposite"], Is.True);
            Assert.That(bindings.Skip(1).All(row => (bool)row["isPartOfComposite"]), Is.True);
            var after = Edit("binding", new JObject
            {
                ["mode"] = "remove", ["mapName"] = "Gameplay", ["inputName"] = "Move", ["bindingId"] = bindings[0]["id"]
            });
            Assert.That((JArray)after["asset"]["maps"][0]["bindings"], Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PlayerInputDefaultMapSurvivesRename(bool migrateLegacyName)
        {
            CreateAsset();
            Edit("control_scheme", new JObject
            {
                ["schemeName"] = "Keyboard", ["devices"] = new JArray(new JObject { ["devicePath"] = "<Keyboard>" })
            });
            var go = new GameObject("Input Probe Player");
            var configured = Edit("player_input", new JObject { ["name"] = go.name, ["mapName"] = "Gameplay", ["schemeName"] = "Keyboard" });
            Assert.That(configured.Value<string>("mapName"), Is.EqualTo("Gameplay"));
            var component = ComponentNamed(go, "PlayerInput");
            Assert.That(component, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath((Object)Member(component, "actions")), Is.EqualTo(Asset));
            var mapId = (string)Edit("get_asset", new JObject())["asset"]["maps"][0]["id"];
            if (migrateLegacyName)
            {
                var serialized = new SerializedObject(component);
                serialized.FindProperty("m_DefaultActionMap").stringValue = "Gameplay";
                serialized.ApplyModifiedProperties();
                var migrated = Edit("player_input", new JObject { ["name"] = go.name });
                Assert.That(migrated.Value<string>("mapName"), Is.EqualTo("Gameplay"));
            }
            Assert.That(Member(component, "defaultActionMap"), Is.EqualTo(mapId));
            Assert.That(Member(component, "defaultControlScheme"), Is.EqualTo("Keyboard"));

            Edit("action_map", new JObject { ["mode"] = "set", ["mapName"] = "Gameplay", ["newName"] = "Movement" });
            var asset = (Object)Member(component, "actions");
            var current = asset.GetType().GetMethod("FindActionMap", new[] { typeof(string), typeof(bool) })
                .Invoke(asset, new[] { Member(component, "defaultActionMap"), (object)true });
            Assert.That(Member(current, "name"), Is.EqualTo("Movement"));
            Assert.That(Edit("player_input", new JObject { ["name"] = go.name }).Value<string>("mapName"), Is.EqualTo("Movement"));
        }
    }
}

// Producer:Betsy
