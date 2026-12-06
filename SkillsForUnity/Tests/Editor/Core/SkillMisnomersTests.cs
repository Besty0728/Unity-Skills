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
            Assert.That((peSkill, peAction), Is.EqualTo(("prefab_edit", (string)null)));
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
