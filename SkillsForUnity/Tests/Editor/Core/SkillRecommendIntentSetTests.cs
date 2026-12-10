using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Regression set for /skills/recommend ranking, distilled from 520 headless-agent transcripts (doc-bench rounds 1–3):
    /// each intent is one an agent actually typed, the targets are the skills it went on to call. Every case must rank one
    /// acceptable target in the top three. Like <see cref="SkillRecommendGoldenTests"/> this pins "this intent finds this
    /// skill", never the full ordering.
    /// </summary>
    [TestFixture]
    public class SkillRecommendIntentSetTests
    {
        private SurfaceProfileKind _savedProfile;
        private bool _savedTelemetry;

        [SetUp]
        public void SetUp()
        {
            _savedProfile = SkillsSurfaceProfile.Current;
            _savedTelemetry = SkillTelemetryService.Enabled;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            SkillTelemetryService.Enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            SkillsSurfaceProfile.Current = _savedProfile;
            SkillTelemetryService.Enabled = _savedTelemetry;
        }

        private static readonly (string intent, string[] targets)[] Cases =
        {
            ("set box collider center and size", new[] { "component:set" }),
            ("set box collider center size on gameobject", new[] { "component:set" }),
            ("box collider center size", new[] { "component:set", "component:get" }),
            ("set boxcollider properties center size", new[] { "component:set" }),
            ("get box collider properties", new[] { "component:get" }),
            ("read component properties of a gameobject", new[] { "component:get", "component:list" }),
            ("set rigidbody mass and use gravity", new[] { "component:set" }),
            ("add rigidbody component to gameobject", new[] { "component:add" }),
            ("add component to gameobject and set field value", new[] { "component:add", "component:set" }),
            ("set public field value on a component", new[] { "component:set" }),
            ("component set property", new[] { "component:set" }),
            ("set light color and intensity", new[] { "light:configure", "component:set" }),
            ("make point light warm orange intensity 3", new[] { "light:configure" }),
            ("get light color intensity", new[] { "light:get_info" }),
            ("assign material to renderer", new[] { "material:assign" }),
            ("assign existing material asset to gameobject", new[] { "material:assign" }),
            ("material color", new[] { "material:patch" }),
            ("create monobehaviour script", new[] { "script:create" }),
            ("create a new MonoBehaviour script file", new[] { "script:create" }),
            ("add public field to script", new[] { "script:replace", "script:append" }),
            ("create empty gameobject with parent and position", new[] { "gameobject:create" }),
            ("create cube under parent at position", new[] { "gameobject:create" }),
            ("set gameobject world position and scale", new[] { "gameobject:set_transform" }),
            ("set transform world position of gameobject", new[] { "gameobject:set_transform" }),
            ("rename gameobject", new[] { "gameobject:rename" }),
            ("set gameobject inactive", new[] { "gameobject:set_active" }),
            ("duplicate gameobject under parent", new[] { "gameobject:duplicate" }),
            ("find gameobject by name", new[] { "gameobject:find", "sample:find_objects", "scene_query:find" }),
            ("find child objects by name under parent", new[] { "gameobject:find", "sample:find_objects", "gameobject:get_info", "scene_query:find" }),
            ("get gameobject info transform and children", new[] { "gameobject:get_info" }),
            ("get scene hierarchy", new[] { "scene:get_hierarchy", "scene:get_info" }),
            ("create prefab", new[] { "prefab:create" }),
            ("run test", new[] { "test:run" }),
            ("list installed packages", new[] { "package:list" }),
            ("check if probuilder package is installed", new[] { "package:check", "package:list" }),
            ("set camera field of view", new[] { "camera:configure" }),
            ("read current camera properties inspect fov clear flags values", new[] { "camera:get_info" }),
            ("设置物体位置", new[] { "gameobject:set_transform" }),
            ("给物体添加组件", new[] { "component:add" }),
            ("修改材质颜色", new[] { "material:patch" }),
        };

        [Test]
        public void Recommend_TranscriptIntents_RankAnAcceptableSkillInTopThree()
        {
            var failures = new List<string>();
            foreach (var (intent, targets) in Cases)
            {
                var registered = targets.Where(SkillRouter.HasSkill).ToArray();
                if (registered.Length == 0)
                    continue; // optional-package skill absent on this machine; nothing to check
                var results = Recommend("?intent=" + System.Uri.EscapeDataString(intent) + "&topN=10");
                if (!results.Take(3).Any(entry => registered.Any(target => MatchesTarget(entry, target))))
                    failures.Add($"'{intent}' -> top-10 [{string.Join(", ", results.Select(entry => entry["name"].ToString()))}], wanted one of [{string.Join(", ", registered)}]");
            }
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        [Test]
        public void Recommend_UnknownFilterWordsDoNotInheritOperationsFromSubstrings()
        {
            // "asset" used to match the operation keyword "set" as a substring and turn every asset query into a Modify intent.
            var response = JObject.Parse(SkillRouter.GetRecommendations("?intent=find+asset+by+path&topN=5"));
            var markers = ((JArray)response["results"]).SelectMany(r => (JArray)r["matchedOn"]).Select(m => m.ToString()).ToArray();
            Assert.That(markers, Does.Not.Contain("operation:Modify"));
        }

        [TestCase("add a component to a scene object and set its field to a Transform reference")]
        [TestCase("set a Transform reference property on a scene component")]
        public void Recommend_SceneComponentFieldWrite_LeadsWithComponentSet(string intent)
        {
            var packages = new Dictionary<string, bool> { ["com.unity.netcode.gameobjects"] = false };
            var response = JObject.Parse(SkillRouter.GetRecommendationsWithPackageCacheForTests(
                "?intent=" + System.Uri.EscapeDataString(intent) + "&topN=2&includeSchema=true&wire=v2", packages));
            var result = response["results"]?.First;
            Assert.That((string)result?["name"], Is.EqualTo("component"));
            Assert.That((string)result?["matchedActions"]?.First, Is.EqualTo("set"));
            Assert.That(result?["schema"]?["actions"]?["set"]?["params"]?["referencePath"], Is.Not.Null);
        }

        private static bool MatchesTarget(JObject entry, string target)
        {
            var parts = target.Split(':');
            if ((string)entry["name"] != parts[0])
                return false;
            return parts.Length == 1 || ((JArray)entry["matchedActions"] ?? new JArray())
                .Any(action => (string)action == parts[1]);
        }

        private static JObject[] Recommend(string query)
        {
            var response = JObject.Parse(SkillRouter.GetRecommendations(query));
            Assert.That(response["errorCode"], Is.Null,
                $"recommend returned an error: {response.ToString(Newtonsoft.Json.Formatting.None)}");
            return ((JArray)response["results"]).Cast<JObject>().ToArray();
        }
    }
}

// Producer:Betsy
