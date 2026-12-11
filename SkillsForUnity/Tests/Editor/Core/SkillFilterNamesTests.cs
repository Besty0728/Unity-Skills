using System.Linq;
using System.Text;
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

        [Test]
        public void NotesZero_OmitsOnlyDescriptionsAndTagsFromNamedSignatures()
        {
            const string query = "?names=component:get,component:set,scene:save,prefab:instantiate,xr:setup_rig&wire=v2";
            var fullJson = SkillRouter.GetFilteredSchema(query);
            var shortJson = SkillRouter.GetFilteredSchema(query + "&notes=0");
            var full = JObject.Parse(fullJson);
            var shortSchema = JObject.Parse(shortJson);
            var entries = shortSchema["skills"].ToDictionary(skill => (string)skill["name"]);

            Assert.That(entries.Keys, Is.EquivalentTo(new[] { "component", "prefab", "scene", "xr" }));
            var component = entries["component"];
            Assert.That(((JObject)component["actions"]).Properties().Select(p => p.Name), Is.EquivalentTo(new[] { "get", "set" }));
            Assert.That((string)component["sharedParams"]["entityId"]["type"], Is.EqualTo("string"));
            var set = component["actions"]["set"];
            Assert.That((string)set["params"]["items"]["type"], Is.EqualTo("array"));
            Assert.That(set["required"].Values<string>(), Does.Contain("componentType"));
            Assert.That(set["outputs"].Values<string>(), Does.Contain("valueSet"));
            Assert.That(set["batchOutputs"].Values<string>(), Does.Contain("results"));
            Assert.That((string)entries["prefab"]["doc"], Is.EqualTo("skills/prefab/MODULE.md"));
            Assert.That((string)entries["scene"]["actions"]["save"]["approvalBehavior"], Is.EqualTo("forbid"));
            Assert.That(entries["xr"]["actions"]["setup_rig"]["requiresPackages"].Values<string>(),
                Is.EqualTo(new[] { "com.unity.xr.interaction.toolkit" }));

            foreach (var skill in full["skills"].OfType<JObject>())
            {
                Assert.That(skill.Remove("description"), Is.True);
                Assert.That(skill.Remove("tags"), Is.True);
                foreach (var parameter in skill["sharedParams"]?.Children<JProperty>() ?? Enumerable.Empty<JProperty>())
                    ((JObject)parameter.Value).Remove("desc");
                foreach (var action in ((JObject)skill["actions"]).PropertyValues().OfType<JObject>())
                {
                    Assert.That(action.Remove("desc"), Is.True);
                    foreach (var parameter in action["params"]?.Children<JProperty>() ?? Enumerable.Empty<JProperty>())
                        ((JObject)parameter.Value).Remove("desc");
                }
            }

            Assert.That(JToken.DeepEquals(shortSchema, full), Is.True, shortJson);
            Assert.That(Encoding.UTF8.GetByteCount(shortJson), Is.LessThan(Encoding.UTF8.GetByteCount(fullJson)));
        }

        [TestCase("?names=component&action=get")]
        [TestCase("?names=component&action=get&wire=v1")]
        [TestCase("?names=component&action=get&wire=other")]
        [TestCase("?wire=v2")]
        [TestCase("?category=Component&wire=v2")]
        [TestCase("?names=component&summary=true&wire=v2")]
        [TestCase("?names=component&includeSchema=false&wire=v2")]
        [TestCase("?names=component&brief=1&wire=v2")]
        public void NotesZero_OtherSchemaSurfacesKeepExistingBytes(string query)
        {
            Assert.That(SkillRouter.GetFilteredSchema(query + "&notes=0"), Is.EqualTo(SkillRouter.GetFilteredSchema(query)));
        }

        [TestCase("1")]
        [TestCase("")]
        [TestCase("abc")]
        public void OtherNotesValues_KeepExistingBytes(string notes)
        {
            const string query = "?names=component:get&wire=v2";
            Assert.That(SkillRouter.GetFilteredSchema(query + "&notes=" + notes), Is.EqualTo(SkillRouter.GetFilteredSchema(query)));
        }

        [Test]
        public void NotesZero_DoesNotChangeTheSkillsManifest()
        {
            const string query = "?names=component:get&wire=v2";
            Assert.That(SkillRouter.GetFilteredManifest(query + "&notes=0"), Is.EqualTo(SkillRouter.GetFilteredManifest(query)));
        }

        [Test]
        public void NotesZero_UsesSameVisibilityAndInvalidatesWhenTheProfileChanges()
        {
            const string path = "/skills/schema";
            const string query = "?names=component:get,component:set,no_such_skill_xyz&wire=v2&notes=0";
            var initial = JObject.Parse(SkillRouter.GetFilteredSchema(query));
            var initialEntry = initial["skills"].Single();
            Assert.That(initialEntry["actions"]["get"], Is.Not.Null);
            Assert.That(initialEntry["actions"]["set"], Is.Not.Null);
            Assert.That(SkillRouter.TryGetCachedGetResponse(path, query, out _, out var initialETag), Is.True);

            SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;
            Assert.That(SkillRouter.TryGetCachedGetResponse(path, query, out _, out _), Is.False);
            var visible = JObject.Parse(SkillRouter.GetFilteredSchema(query))["skills"].Single();
            Assert.That(visible["actions"]["get"], Is.Not.Null);
            Assert.That(visible["actions"]["set"], Is.Null);
            Assert.That(SkillRouter.TryGetCachedGetResponse(path, query, out _, out var guideETag), Is.True);
            Assert.That(guideETag, Is.Not.EqualTo(initialETag));
        }
    }
}

// Producer:Betsy
