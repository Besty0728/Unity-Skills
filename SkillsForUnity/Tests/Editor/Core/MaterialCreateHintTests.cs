using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// material (action=create) without a savePath must never suggest nonexistent skills (e.g. asset_save or retired
    /// material_create); every skill named in the warning must exist, and material:create must accept savePath.
    /// </summary>
    [TestFixture]
    public class MaterialCreateHintTests
    {
        private static readonly Regex SnakeSkillName = new Regex(@"\b[a-z][a-z0-9]*(?:_[a-z0-9]+)+\b");

        private SkillsOperatingMode _savedMode;
        private SurfaceProfileKind _savedProfile;
        private Object _created;

        [SetUp]
        public void SetUp()
        {
            _savedMode = SkillsModeManager.CurrentMode;
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
        }

        [TearDown]
        public void TearDown()
        {
            if (_created != null)
                Object.DestroyImmediate(_created);
            SkillsModeManager.CurrentMode = _savedMode;
            SkillsSurfaceProfile.Current = _savedProfile;
        }

        [Test]
        public void InMemoryWarning_NamesOnlyValidMaterialSkillAndNoGhostSkill()
        {
            var json = JObject.Parse(JsonConvert.SerializeObject(MaterialSkills.ManageMaterial("create", name: "HintProbe")));
            _created = UnityObjectIdUtility.EntityIdToObject((string)json["entityId"]);

            Assert.That(json["success"]?.Value<bool>(), Is.True, json.ToString(Formatting.None));
            var warning = (string)json["warning"];
            Assert.That(warning, Is.Not.Null.And.Not.Empty);
            Assert.That(warning, Does.Not.Contain("asset_save"));
            Assert.That(warning, Does.Not.Contain("material_create"));
            Assert.That(warning, Does.Contain("material"));
            Assert.That(warning, Does.Contain("savePath"));

            var namedSnake = SnakeSkillName.Matches(warning).Cast<Match>().Select(m => m.Value).ToArray();
            foreach (var skill in namedSnake)
                Assert.That(SkillRouter.TryGetSkill(skill, out _), Is.True, $"The warning names '{skill}', which is not a registered skill: {warning}");
        }

        [Test]
        public void MaterialCreateAction_AcceptsSavePath()
        {
            Assert.That(SkillRouter.TryGetSkill("material", out var info), Is.True);
            Assert.That(info.TryGetAction("create", out var createAction), Is.True);

            Assert.That(info.ParameterNames, Does.Contain("savePath"));
            Assert.That(createAction.Params, Does.Contain("savePath"));
        }
    }
}

// Producer:Betsy
