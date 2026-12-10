using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Several intents in one /skills/recommend call (a repeated <c>intent=</c>): each ranked exactly as it would be alone,
    /// with the single-intent response untouched. Also pins the <c>unavailable</c> mark on candidates that cannot run here.
    /// Telemetry is off for the same reason as in <see cref="SkillRecommendGoldenTests"/>: its penalty would make rankings machine-dependent.
    /// </summary>
    [TestFixture]
    public class SkillRecommendMultiIntentTests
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

        [TestCase("")]
        [TestCase("&includeSchema=true")]
        [TestCase("&includeSchema=true&wire=v2")]
        public void EachIntent_IsRankedAsIfAlone(string options)
        {
            var multi = JObject.Parse(SkillRouter.GetRecommendations(
                "?intent=create+cube&intent=set+material+color&topN=3" + options));

            var intents = multi["intents"] as JArray;
            Assert.That(intents, Is.Not.Null, multi.ToString(Formatting.None));
            Assert.That(intents.Select(i => (string)i["intent"]), Is.EqualTo(new[] { "create+cube", "set+material+color" }));
            Assert.That(multi["topN"]?.Value<int>(), Is.EqualTo(3));

            foreach (var entry in intents)
            {
                var single = JObject.Parse(SkillRouter.GetRecommendations("?intent=" + (string)entry["intent"] + "&topN=3" + options));
                Assert.That(JToken.DeepEquals(entry["results"], single["results"]), Is.True,
                    $"'{entry["intent"]}' ranked differently inside a multi-intent call.");
                Assert.That(entry["totalMatches"]?.Value<int>(), Is.EqualTo(single["totalMatches"]?.Value<int>()));
            }

            if (options.Contains("wire=v2"))
                Assert.That((string)multi["wire"], Is.EqualTo("v2"), "A v2 answer must say so, multi-intent or not.");
        }

        [Test]
        public void SingleIntent_BytesAreUnchanged_ThroughEitherEntryPoint()
        {
            const string query = "?intent=create+cube&topN=5&includeSchema=true";
            var viaQuery = SkillRouter.GetRecommendations(query);

            Assert.That(JObject.Parse(viaQuery)["intents"], Is.Null, "One intent keeps the single-intent shape.");
            Assert.That(SkillRouter.GetRecommendationsMulti(new[] { "create+cube" }, query), Is.EqualTo(viaQuery));
        }

        [Test]
        public void RepeatedOrBlankIntents_CollapseToOne()
        {
            var single = SkillRouter.GetRecommendations("?intent=create+cube&topN=3");

            Assert.That(SkillRouter.GetRecommendations("?intent=create+cube&intent=CREATE+CUBE&topN=3"), Is.EqualTo(single));
            Assert.That(SkillRouter.GetRecommendations("?intent=&intent=create+cube&topN=3"), Is.EqualTo(single));

            var none = JObject.Parse(SkillRouter.GetRecommendations("?intent=&intent=%20&topN=3"));
            Assert.That(none["errorCode"]?.ToString(), Is.EqualTo("MISSING_PARAM"));
        }

        [Test]
        public void V2Recommend_ContainsOnlyTheMatchedSignatures_AndFullScopeRemainsAvailable()
        {
            const string query = "?intent=gameobject+create+cube&topN=1&includeSchema=true&wire=v2";
            var compact = JObject.Parse(SkillRouter.GetRecommendations(query));
            var result = (JObject)compact["results"][0];
            Assert.That((string)compact["schemaScope"], Is.EqualTo("matched"));
            Assert.That((string)result["name"], Is.EqualTo("gameobject"));
            var matched = result["matchedActions"].Values<string>().ToArray();
            var compactActions = (JObject)result["schema"]["actions"];
            Assert.That(matched.First(), Is.EqualTo("create"));
            Assert.That(compactActions.Properties().Select(p => p.Name), Is.EqualTo(matched));

            var manifest = JObject.Parse(SkillRouter.GetFilteredSchema("?names=gameobject&action=create&wire=v2"));
            var actionSignature = manifest["skills"][0]["actions"]["create"];
            Assert.That(JToken.DeepEquals(compactActions["create"], actionSignature), Is.True);

            var full = JObject.Parse(SkillRouter.GetRecommendations(query + "&schemaScope=full"));
            Assert.That((string)full["schemaScope"], Is.EqualTo("full"));
            var fullActions = (JObject)full["results"][0]["schema"]["actions"];
            Assert.That(fullActions.Properties().Select(p => p.Name), Does.Contain("set_transform"));
            Assert.That(fullActions.Count, Is.GreaterThan(compactActions.Count));
        }

        [Test]
        public void SharedScope_WritesEachMatchedActionOnceAcrossIntents()
        {
            const string query = "?intent=gameobject+create+cube&intent=gameobject+get+info&topN=1&includeSchema=true&wire=v2";
            var inline = JObject.Parse(SkillRouter.GetRecommendations(query));
            var shared = JObject.Parse(SkillRouter.GetRecommendations(query + "&schemaScope=shared"));
            Assert.That((string)shared["schemaScope"], Is.EqualTo("shared"));
            var schemas = (JObject)shared["schemas"];
            Assert.That(schemas.Properties().Select(p => p.Name), Is.EqualTo(new[] { "gameobject" }));

            var union = (JObject)schemas["gameobject"]["actions"];
            var matchedAcrossIntents = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 2; i++)
            {
                var reference = shared["intents"][i]["results"][0];
                var entry = inline["intents"][i]["results"][0];
                Assert.That(reference["schema"], Is.Null);
                Assert.That((string)reference["schemaRef"], Is.EqualTo("gameobject"));
                var matched = reference["matchedActions"].Values<string>().ToArray();
                Assert.That(matched, Is.EqualTo(entry["matchedActions"].Values<string>()));
                matchedAcrossIntents.UnionWith(matched);
                foreach (var action in matched)
                    Assert.That(JToken.DeepEquals(union[action], entry["schema"]["actions"][action]), Is.True);
            }
            Assert.That(matchedAcrossIntents, Does.Contain("create").And.Contain("get_info"));
            Assert.That(union.Properties().Select(p => p.Name), Is.EquivalentTo(matchedAcrossIntents));

            var one = JObject.Parse(SkillRouter.GetRecommendations(
                "?intent=gameobject+create+cube&topN=1&includeSchema=true&wire=v2&schemaScope=shared"));
            Assert.That(one["schemas"], Is.Null);
            Assert.That(one["results"][0]["schema"]["actions"]["create"], Is.Not.Null);
        }

        [Test]
        public void V2Recommend_RendererAuditReturnsASmallerSchemaThanFullScope()
        {
            const string query = "?intent=query+all+MeshRenderer+descendants+including+inactive" +
                "&intent=inspect+renderer+material+slot+serialized+referenceState" +
                "&intent=replace+renderer+material+slots+by+index&includeSchema=true&topN=3&wire=v2";
            var matched = SkillRouter.GetRecommendations(query);
            var full = SkillRouter.GetRecommendations(query + "&schemaScope=full");
            Assert.That(matched.Length, Is.LessThan(full.Length * 0.8));
        }

        [Test]
        public void CandidateWithAMissingPackage_IsMarkedUnavailable()
        {
            // Ignore rather than Assume: an inconclusive test makes Unity -runTests exit 2, and a project with every
            // optional package installed (opt6000, the optional-packages workflow) has nothing to probe here.
            if (PackageManagerHelper.InstalledPackages == null)
                Assert.Ignore("The package list is still loading; nothing is known to be missing.");
            var candidate = SkillRouter.GetAllSkillsSnapshot()
                .Where(s => s.RequiresPackages != null && s.RequiresPackages.Any(id => !PackageManagerHelper.IsPackageInstalled(id)))
                .OrderBy(s => s.Name, StringComparer.Ordinal)
                .FirstOrDefault();
            if (candidate == null)
                Assert.Ignore("Every declared package is installed here.");

            var response = JObject.Parse(SkillRouter.GetRecommendations("?intent=" + candidate.Name.Replace('_', '+') + "&topN=50"));
            var entry = ((JArray)response["results"]).FirstOrDefault(r => (string)r["name"] == candidate.Name);
            Assert.That(entry, Is.Not.Null, $"{candidate.Name} did not rank for its own name.");

            Assert.That((string)entry["unavailable"], Is.EqualTo("missing_package"), entry.ToString(Formatting.None));
            var missing = ((JArray)entry["missingPackages"]).Select(t => t.ToString()).ToArray();
            Assert.That(missing, Is.Not.Empty);
            Assert.That(missing.All(id => candidate.RequiresPackages.Contains(id)), Is.True);
        }

        [Test]
        public void RunnableCandidates_CarryNoAvailabilityKeys()
        {
            var response = JObject.Parse(SkillRouter.GetRecommendations("?intent=create+cube&topN=10"));
            foreach (var entry in ((JArray)response["results"]).Cast<JObject>())
            {
                if (!SkillRouter.TryGetSkill((string)entry["name"], out var skill) ||
                    skill.ResolvePolicy(entry["matchedActions"]?.First?.ToString()).RequiresPackages?.Length > 0)
                    continue;

                Assert.That(entry.Property("unavailable"), Is.Null, $"{entry["name"]}: the v1 entry shape must stay as it was.");
                Assert.That(entry.Property("missingPackages"), Is.Null);
            }
        }
    }
}

// Producer:Betsy
