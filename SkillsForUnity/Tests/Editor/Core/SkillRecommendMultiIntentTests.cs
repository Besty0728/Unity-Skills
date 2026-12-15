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

        [TestCase("查看脚本内容", "script", "read")]
        [TestCase("创建可点击的UI按钮", "ui", "create")]
        [TestCase("检查 UI 按钮是否被遮挡", "ui_runtime", "inspect_live")]
        [TestCase("读取脚本内容", "script", "read")]
        [TestCase("请创建一个点光源", "light", "create")]
        [TestCase("创建UI按钮", "ui", "create")]
        [TestCase("物理射线检测", "physics", "raycast")]
        [TestCase("获取重力", "physics", "get_gravity")]
        [TestCase("对比两张截图", "visual_capture", "diff")]
        [TestCase("compare two screenshots", "visual_capture", "diff")]
        [TestCase("连续帧截图", "visual_capture", "filmstrip")]
        [TestCase("截取编辑器窗口", "visual_capture", "editor_window")]
        [TestCase("检查运行时UI", "ui_runtime", "inspect_live")]
        [TestCase("点击运行时按钮", "ui_runtime", "interact")]
        [TestCase("采集CPU和GC分配", "profiler", "capture_window")]
        [TestCase("capture CPU and GC allocations", "profiler", "capture_window")]
        [TestCase("查询瓦片地图", "unity_2d", "tilemap_query")]
        [TestCase("列出构建配置", "project", "build_profile_list")]
        public void TopSchema_FirstActionMatchesIntent(string intent, string resource, string action)
        {
            var response = JObject.Parse(SkillRouter.GetRecommendations("?intent=" + Uri.EscapeDataString(intent)
                + "&wire=v2&topN=3&includeSchema=true&schemaScope=top"));
            var first = response["results"]?.First;
            Assert.That((string)first?["name"], Is.EqualTo(resource), intent);
            Assert.That((string)first["matchedActions"]?.First, Is.EqualTo(action), intent);
            Assert.That(response["schemas"]?[(string)first["schemaRef"]]?["actions"]?[action], Is.Not.Null);
        }

        [Test]
        public void RecommendationHealth_SeparatesActionsAndKeepsLegacyKeys()
        {
            var records = Enumerable.Range(0, 7).Select(i => new SkillTelemetryService.TelemetryRecord
            {
                Ts = DateTime.UtcNow.ToString("O"), Skill = "component", Mode = i == 5 ? "batch_step" : "execute",
                Action = i < 5 ? "set" : i == 5 ? "get" : null, Ok = i >= 5
            });
            var health = SkillTelemetryService.BuildRecommendationHealth(records, DateTime.UtcNow.AddDays(-1));
            Assert.That(health["component:set"].Penalty, Is.GreaterThan(0));
            Assert.That(health["component:get"].Penalty, Is.Zero);
            Assert.That(health["component"].Calls, Is.EqualTo(1));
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
            Assert.That(intents.Select(i => (string)i["intent"]), Is.EqualTo(new[] { "create cube", "set material color" }));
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
            Assert.That(SkillRouter.GetRecommendationsMulti(new[] { "create cube" }, query), Is.EqualTo(viaQuery));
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

        [TestCase("")]
        [TestCase("&schemaScope=matched")]
        [TestCase("&schemaScope=full")]
        [TestCase("&schemaScope=shared")]
        [TestCase("&schemaScope=top")]
        public void RecommendationNotes_AreOptInAndOnlyChangeDescriptions(string scope)
        {
            const string query = "?wire=v2&intent=gameobject+create+cube&intent=gameobject+create+primitive+cube" +
                "&intent=change+rigidbody+mass&intent=prefab+edit+transaction+atomically&includeSchema=true&topN=3";
            string original = SkillRouter.GetRecommendations(query + scope);
            var expected = JObject.Parse(original);
            var compact = JObject.Parse(SkillRouter.GetRecommendations(query + scope + "&notes=0"));
            Assert.That(SkillRouter.GetRecommendations(query + scope + "&notes=1"), Is.EqualTo(original));
            Assert.That(SkillRouter.GetRecommendations(query + scope), Is.EqualTo(original));
            var notes = expected.Descendants().OfType<JProperty>()
                .Where(p => p.Name == "desc" || (p.Name == "description" && p.Parent["type"] != null))
                .ToArray();
            Assert.That(notes.Length, Is.GreaterThan(0));
            foreach (var note in notes) note.Remove();
            Assert.That(JToken.DeepEquals(compact, expected), Is.True,
                "Ranking, action order, required fields, types, policies and outputs must not change.");
        }

        [TestCase("?wire=v1&includeSchema=true")]
        [TestCase("?wire=v2&includeSchema=false")]
        public void RecommendationNotes_DoNotChangeLegacyOrRankingOnlyResponses(string options)
        {
            string query = options + "&intent=create+cube&intent=change+rigidbody+mass";
            Assert.That(SkillRouter.GetRecommendations(query + "&notes=0"), Is.EqualTo(SkillRouter.GetRecommendations(query)));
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
        public void TopScope_SingleIntentReturnsOnlyTheFirstMatchedSignature()
        {
            const string query = "?intent=gameobject+create+cube&topN=3&includeSchema=true&wire=v2";
            var matched = JObject.Parse(SkillRouter.GetRecommendations(query));
            var top = JObject.Parse(SkillRouter.GetRecommendations(query + "&schemaScope=top"));
            Assert.That(top["intents"], Is.Null);
            Assert.That((string)top["schemaScope"], Is.EqualTo("top"));
            Assert.That(JToken.DeepEquals(top["recommendedDocs"], matched["recommendedDocs"]), Is.True);
            AssertTopRankingMatches(matched["results"], top["results"]);

            var entries = (JArray)top["results"];
            Assert.That(entries.Count, Is.EqualTo(3));
            Assert.That((string)entries[0]["schemaRef"], Is.EqualTo("gameobject"));
            Assert.That(entries.Skip(1).All(entry => entry["schemaRef"] == null), Is.True);

            var schemas = (JObject)top["schemas"];
            Assert.That(schemas.Properties().Select(p => p.Name), Is.EqualTo(new[] { "gameobject" }));
            var actions = (JObject)schemas["gameobject"]["actions"];
            Assert.That(actions.Properties().Select(p => p.Name), Is.EqualTo(new[] { "create" }));
            var expected = matched["results"][0]["schema"];
            Assert.That(JToken.DeepEquals(actions["create"], expected["actions"]["create"]), Is.True);
            Assert.That(JToken.DeepEquals(schemas["gameobject"]["sharedParams"], expected["sharedParams"]), Is.True);
        }

        [Test]
        public void TopScope_MultipleIntentsShareTheDistinctLeadingActions()
        {
            const string query = "?intent=gameobject+create+cube&intent=gameobject+create+primitive+cube" +
                "&intent=gameobject+get+info&topN=3&includeSchema=true&wire=v2";
            var matched = JObject.Parse(SkillRouter.GetRecommendations(query));
            var top = JObject.Parse(SkillRouter.GetRecommendations(query + "&schemaScope=top"));
            Assert.That((string)top["schemaScope"], Is.EqualTo("top"));
            var intents = (JArray)top["intents"];
            Assert.That(intents.Count, Is.EqualTo(3));

            var expectedActions = new[] { "create", "create", "get_info" };
            var schemas = (JObject)top["schemas"];
            Assert.That(schemas.Properties().Select(p => p.Name), Is.EqualTo(new[] { "gameobject" }));
            var actions = (JObject)schemas["gameobject"]["actions"];
            Assert.That(actions.Properties().Select(p => p.Name), Is.EqualTo(expectedActions.Distinct()));
            for (int i = 0; i < intents.Count; i++)
            {
                var expected = matched["intents"][i];
                var entries = (JArray)intents[i]["results"];
                AssertTopRankingMatches(expected["results"], entries);
                Assert.That((string)entries[0]["schemaRef"], Is.EqualTo("gameobject"));
                Assert.That(entries.Skip(1).All(entry => entry["schemaRef"] == null), Is.True);
                var action = expectedActions[i];
                Assert.That((string)entries[0]["matchedActions"].First, Is.EqualTo(action));
                Assert.That(JToken.DeepEquals(actions[action], expected["results"][0]["schema"]["actions"][action]), Is.True);
            }
        }

        [Test]
        public void TopScope_KeepsTheSignatureOfAStandaloneSkill()
        {
            const string query = "?intent=prefab+edit+transaction+atomically&topN=3&includeSchema=true&wire=v2";
            var matched = JObject.Parse(SkillRouter.GetRecommendations(query));
            var top = JObject.Parse(SkillRouter.GetRecommendations(query + "&schemaScope=top"));
            var result = top["results"][0];
            Assert.That((string)result["name"], Is.EqualTo("prefab_edit"));
            Assert.That(result["matchedActions"], Is.Null);
            Assert.That((string)result["schemaRef"], Is.EqualTo("prefab_edit"));
            var schema = top["schemas"]["prefab_edit"];
            Assert.That(schema["parameters"].Select(parameter => (string)parameter["name"]), Does.Contain("ops"));
            Assert.That(JToken.DeepEquals(schema, matched["results"][0]["schema"]), Is.True);
        }

        [Test]
        public void TopScope_LeavesAnUnmatchedGroupWithoutASchema()
        {
            var top = JObject.Parse(SkillRouter.GetRecommendations(
                "?intent=profiling&topN=3&includeSchema=true&wire=v2&schemaScope=top"));
            var result = top["results"][0];
            Assert.That((string)result["name"], Is.EqualTo("profiler"));
            Assert.That(result["matchedActions"], Is.Null);
            Assert.That(result["schemaRef"], Is.Null);
            Assert.That((JObject)top["schemas"], Is.Empty);
        }

        [Test]
        public void TopScope_OnlyReferencesActionsVisibleInTheCurrentProfile()
        {
            const string query = "?intent=gameobject+create+cube&intent=gameobject+get+info" +
                "&topN=3&includeSchema=true&wire=v2&schemaScope=top";
            var full = JObject.Parse(SkillRouter.GetRecommendations(query));
            Assert.That(full["schemas"]["gameobject"]["actions"]["create"], Is.Not.Null);

            SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;
            var guide = JObject.Parse(SkillRouter.GetRecommendations(query));
            Assert.That((string)guide["surfaceProfile"], Is.EqualTo("guide"));
            Assert.That(guide["surfaceProfileHint"], Is.Not.Null);
            var actions = (JObject)guide["schemas"]["gameobject"]["actions"];
            Assert.That(actions["create"], Is.Null);
            Assert.That(actions["get_info"], Is.Not.Null);
            foreach (var entry in guide["intents"].SelectMany(intent => intent["results"]))
                if ((string)entry["name"] == "gameobject" && entry["matchedActions"] != null)
                    Assert.That(entry["matchedActions"].Values<string>(), Does.Not.Contain("create"));
        }

        [TestCase("&includeSchema=true")]
        [TestCase("&wire=v2")]
        public void TopScope_IsOptInForV2Schemas(string options)
        {
            var query = "?intent=gameobject+create+cube&topN=3" + options;
            Assert.That(SkillRouter.GetRecommendations(query + "&schemaScope=top"),
                Is.EqualTo(SkillRouter.GetRecommendations(query)));
        }

        private static void AssertTopRankingMatches(JToken matched, JToken top)
        {
            var matchedEntries = matched.DeepClone();
            var topEntries = top.DeepClone();
            foreach (var entry in matchedEntries.Cast<JObject>())
                entry.Remove("schema");
            foreach (var entry in topEntries.Cast<JObject>())
                entry.Remove("schemaRef");
            Assert.That(JToken.DeepEquals(matchedEntries, topEntries), Is.True,
                "Top scope changes signatures while preserving the ranking and result metadata.");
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
