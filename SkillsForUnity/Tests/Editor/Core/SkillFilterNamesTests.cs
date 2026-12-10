using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// GET /skills and /skills/schema: the exact-name filter (?names=a,b) and the selector-like unknown-key rejection.
    /// Cache-busting or telemetry keys (?nonce=) are still stripped silently -- see SkillRouterFilterCacheTests.
    /// </summary>
    [TestFixture]
    public class SkillFilterNamesTests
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
        public void Names_ReturnsExactlyTheRequestedSkills_OnSchemaAndManifest()
        {
            foreach (var query in new[] { "?names=component,light", "?names=component, light&wire=v2" })
            {
                var schema = JObject.Parse(SkillRouter.GetFilteredSchema(query, out var schemaError));
                Assert.That(schemaError, Is.False, query);
                var names = ((JArray)schema["skills"]).Select(s => s["name"].ToString()).OrderBy(n => n).ToArray();
                Assert.That(names, Is.EqualTo(new[] { "component", "light" }), query);
                Assert.That(schema["filtered"].Value<bool>(), Is.True, query);
                Assert.That(schema["filters"]["names"], Is.Not.Null, query);

                var manifest = JObject.Parse(SkillRouter.GetFilteredManifest(query, out var manifestError));
                Assert.That(manifestError, Is.False, query);
                Assert.That(((JArray)manifest["skills"]).Count, Is.EqualTo(2), query);
            }
        }

        [Test]
        public void Names_UnknownName_YieldsEmptyFilteredSet_NotAnError()
        {
            var schema = JObject.Parse(SkillRouter.GetFilteredSchema("?names=no_such_skill_xyz", out var isError));
            Assert.That(isError, Is.False);
            Assert.That(((JArray)schema["skills"]).Count, Is.EqualTo(0));
            Assert.That(schema["totalSkills"].Value<int>(), Is.EqualTo(0));
        }

        [TestCase("v1")]
        [TestCase("v2")]
        public void QualifiedNames_MergeTheExactSingleActionDescriptors(string wire)
        {
            var both = JObject.Parse(SkillRouter.GetFilteredSchema(
                $"?wire={wire}&names=component%3Aget,COMPONENT:set,component:get,scene:get_info,component:absent,absent:get"));
            var entries = ((JArray)both["skills"]).ToDictionary(e => (string)e["name"]);
            Assert.That(entries.Keys, Is.EquivalentTo(new[] { "component", "scene" }));
            Assert.That(((JObject)entries["component"]["actions"]).Count, Is.EqualTo(2));
            Assert.That(((JObject)entries["scene"]["actions"]).Count, Is.EqualTo(1));
            foreach (var key in new[] { "component:get", "component:set", "scene:get_info" })
            {
                var parts = key.Split(':');
                var single = JObject.Parse(SkillRouter.GetFilteredSchema(
                    $"?wire={wire}&names={parts[0]}&action={parts[1]}"))["skills"][0];
                var entry = entries[parts[0]];
                Assert.That(JToken.DeepEquals(single["actions"][parts[1]], entry["actions"][parts[1]]), Is.True, key);
                Assert.That(JToken.DeepEquals(single["sharedParams"], entry["sharedParams"]), Is.True, key);
            }
        }

        [TestCase("v1")]
        [TestCase("v2")]
        public void QualifiedNames_SummariesAndOtherFiltersRespectTheVisibleSelection(string wire)
        {
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;
            var query = $"?wire={wire}&summary=1&names=component:get,component:set,scene:save";
            var guide = JObject.Parse(SkillRouter.GetFilteredManifest(query));
            Assert.That((int)guide["totalSkills"], Is.EqualTo(1));
            Assert.That(guide["skills"][0]["actions"].Values<string>(), Is.EqualTo(new[] { "get" }));

            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            var full = JObject.Parse(SkillRouter.GetFilteredManifest(query + "&action=save"));
            Assert.That((int)full["totalSkills"], Is.EqualTo(1));
            Assert.That((string)full["skills"][0]["name"], Is.EqualTo("scene"));
            Assert.That(full["skills"][0]["actions"].Values<string>(), Is.EqualTo(new[] { "save" }));
            var plain = JObject.Parse(SkillRouter.GetFilteredSchema($"?wire={wire}&names=component"))["skills"];
            var mixed = JObject.Parse(SkillRouter.GetFilteredSchema(
                $"?wire={wire}&names=component:absent,component,scene:,scene:get:extra"))["skills"];
            Assert.That(JToken.DeepEquals(mixed, plain), Is.True);
        }

        [Test]
        public void Names_Blank_IsRejectedLikeOtherBlankFilters()
        {
            var body = JObject.Parse(SkillRouter.GetFilteredSchema("?names=", out var isError));
            Assert.That(isError, Is.True);
            Assert.That(body["errorCode"].ToString(), Is.EqualTo("SEMANTIC_INVALID"));
        }

        [TestCase("?skill=component")]
        [TestCase("?name=component&wire=v2")]
        [TestCase("?category=Component&skillName=component")]
        public void SelectorLikeUnknownKey_IsRejectedWithUnknownParam(string query)
        {
            var body = JObject.Parse(SkillRouter.GetFilteredSchema(query, out var isError));
            Assert.That(isError, Is.True, query);
            Assert.That(body["errorCode"].ToString(), Is.EqualTo("UNKNOWN_PARAM"), query);
            Assert.That(body["details"]["validKeys"], Is.Not.Null, query);
            Assert.That(body["error"].ToString(), Does.Contain("names="), query);
        }

        [Test]
        public void OtherUnknownKeys_AreStillStrippedSilently()
        {
            var withNonce = SkillRouter.GetFilteredSchema("?category=Light&nonce=abc", out var error1);
            var plain = SkillRouter.GetFilteredSchema("?category=Light", out var error2);
            Assert.That(error1, Is.False);
            Assert.That(error2, Is.False);
            Assert.That(withNonce, Is.EqualTo(plain));
        }

        [Test]
        public void SelectorLikeUnknownKey_BypassesTheFastPathCache()
        {
            // The HTTP-thread fast path must step aside so the 400 body is minted on the main thread, never a cached 200 catalog.
            var served = SkillRouter.TryGetCachedGetResponse("/skills/schema", "?skill=component", out var json, out _);
            Assert.That(served, Is.False);
            Assert.That(json, Is.Null);
        }
    }
}

// Producer:Betsy
