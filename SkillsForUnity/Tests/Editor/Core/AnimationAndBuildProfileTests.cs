using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
#if UNITY_6000_0_OR_NEWER
using UnityEditor.Build.Profile;
#endif

namespace UnitySkills.Tests.Core
{
    public sealed class AnimationAndBuildProfileTests
    {
        private const string Folder = "Assets/UnitySkillsAnimationProfileProbe";
        private const string Clip = Folder + "/Motion.anim";
        private const string Controller = Folder + "/Motion.controller";

        [SetUp]
        public void CreateTestFolder() => AssetDatabase.CreateFolder("Assets", Path.GetFileName(Folder));

        [TearDown]
        public void DeleteTestFolder() => AssetDatabase.DeleteAsset(Folder);

        [Test]
        public void CurveAndEventsRoundTripThroughNativeAnimationUtility()
        {
            var result = JObject.FromObject(AnimatorSkills.ManageAnimator("clip_curve", mode: "set",
                clipPath: Clip, propertyName: "m_LocalPosition.x", keyframes: new[]
                {
                    new AnimatorSkills.ClipCurveKey { time = 0, value = 1 },
                    new AnimatorSkills.ClipCurveKey { time = 1, value = 2 }
                }));
            Assert.That(result["error"], Is.Null, result.ToString());
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(Clip);
            Assert.That(clip, Is.Not.Null);
            var curve = AnimationUtility.GetCurveBindings(clip).Single(binding => binding.propertyName == "m_LocalPosition.x");
            Assert.That(AnimationUtility.GetEditorCurve(clip, curve).keys.Select(key => key.value), Is.EqualTo(new[] { 1f, 2f }));

            AnimatorSkills.ManageAnimator("clip_event", mode: "set", clipPath: Clip, events: new[]
            {
                new AnimatorSkills.ClipEventItem { time = .3f, functionName = "OnImpact", intParameter = 7 }
            });
            var evt = AnimationUtility.GetAnimationEvents(clip).Single();
            Assert.That(evt.functionName, Is.EqualTo("OnImpact"));
            Assert.That(evt.intParameter, Is.EqualTo(7));
        }

        [Test]
        public void BlendTreeIsStoredInTheControllerWithTwoAxes()
        {
            AssetDatabase.CreateAsset(new AnimationClip(), Clip);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(Controller);
            var state = controller.layers[0].stateMachine.AddState("Locomotion");
            foreach (var parameter in new[] { "Horizontal", "Vertical" })
                controller.AddParameter(parameter, AnimatorControllerParameterType.Float);
            var result = JObject.FromObject(AnimatorSkills.ManageAnimator("blend_tree", mode: "set",
                controllerPath: Controller, stateName: state.name, blendType: "FreeformCartesian2D",
                blendParameter: "Horizontal", blendParameterY: "Vertical", children: new[]
                {
                    new AnimatorSkills.BlendTreeChild { clipPath = Clip, x = -1f },
                    new AnimatorSkills.BlendTreeChild { clipPath = Clip, y = 1f }
                }));
            Assert.That(result["error"], Is.Null, result.ToString());
            var tree = (BlendTree)state.motion;
            Assert.That(AssetDatabase.GetAssetPath(tree), Is.EqualTo(Controller));
            Assert.That(tree.blendParameterY, Is.EqualTo("Vertical"));
            Assert.That(tree.children.Select(child => child.position), Is.EqualTo(new[] { Vector2.left, Vector2.up }));
        }

        [Test]
        public void BuildProfileListsAssetsOrReportsTheVersionBoundary()
        {
#if UNITY_6000_0_OR_NEWER
            var profile = ScriptableObject.CreateInstance<BuildProfile>();
            string path = Folder + "/Probe.asset";
            AssetDatabase.CreateAsset(profile, path);
            var list = JObject.FromObject(ProjectSkills.ManageProject("build_profile"));
            var get = JObject.FromObject(ProjectSkills.ManageProject("build_profile", mode: "get", profilePath: path));
            Assert.That(list["profiles"].Any(row => (string)row["profilePath"] == path), Is.True, list.ToString());
            Assert.That((string)get["profile"]["profilePath"], Is.EqualTo(path));
#else
            var error = JObject.FromObject(ProjectSkills.ManageProject("build_profile"));
            Assert.That((string)error["errorCode"], Is.EqualTo("UNSUPPORTED_UNITY_VERSION"));
            Assert.That((string)error["suggestedFixes"][0]["args"]["action"], Is.EqualTo("build_settings"));
#endif
        }

        [TestCase(SkillsOperatingMode.Auto)]
        [TestCase(SkillsOperatingMode.Approval)]
        public void BuildProfileReadActionsRunWithoutAWriteGrant(SkillsOperatingMode mode)
        {
            string path = Folder + "/Probe.asset";
#if UNITY_6000_0_OR_NEWER
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<BuildProfile>(), path);
#endif
            var previousMode = SkillsModeManager.CurrentMode;
            try
            {
                SkillsModeManager.CurrentMode = mode;
                var list = JObject.Parse(SkillRouter.Execute("project", new JObject
                {
                    ["action"] = "build_profile_list"
                }.ToString()));
                var get = JObject.Parse(SkillRouter.Execute("project", new JObject
                {
                    ["action"] = "build_profile_get", ["profilePath"] = path
                }.ToString()));
#if UNITY_6000_0_OR_NEWER
                Assert.That(list.Value<string>("status"), Is.EqualTo("success"), list.ToString());
                Assert.That(get.Value<string>("status"), Is.EqualTo("success"), get.ToString());
                Assert.That(list["result"]["profiles"].Any(row => (string)row["profilePath"] == path), Is.True);
                Assert.That((string)get["result"]["profile"]["profilePath"], Is.EqualTo(path));
#else
                Assert.That(list.Value<string>("errorCode"), Is.EqualTo("UNSUPPORTED_UNITY_VERSION"), list.ToString());
                Assert.That(get.Value<string>("errorCode"), Is.EqualTo("UNSUPPORTED_UNITY_VERSION"), get.ToString());
#endif
            }
            finally { SkillsModeManager.CurrentMode = previousMode; }
        }
    }
}

// Producer:Betsy
