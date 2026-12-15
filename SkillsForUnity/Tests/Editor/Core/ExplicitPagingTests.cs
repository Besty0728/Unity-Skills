using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Explicit paging keys used to take effect only with verbose=false, while a body without verbose (the router's
    /// default, true) silently got every item back. They now page whatever verbose says, as
    /// references/protocol-operating-mode.md promises; verbose still governs the automatic truncation alone.
    /// sample:find_objects declares no offset/limit/verbose, so every one of those keys reaches the envelope.
    /// A list under another name is paged when it is the only one the skill declares in its Outputs (prefab:find_instances
    /// instances); with several, the result says why nothing was paged instead of quietly returning everything.
    /// </summary>
    [TestFixture]
    public class ExplicitPagingTests
    {
        private const string Probe = "ExplicitPagingProbe";
        private const int ProbeCount = 5;

        private SurfaceProfileKind _savedProfile;
        private bool _savedAutoTruncate;
        private int _savedPageSize;

        [SetUp]
        public void SetUp()
        {
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            _savedAutoTruncate = SkillRouter.SummaryAutoTruncate;
            _savedPageSize = SkillRouter.SummaryPageSize;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            for (var i = 0; i < ProbeCount; i++)
                new GameObject($"{Probe}_{i}");
            GameObjectFinder.InvalidateCache();
        }

        [TearDown]
        public void TearDown()
        {
            SkillRouter.SummaryAutoTruncate = _savedAutoTruncate;
            SkillRouter.SummaryPageSize = _savedPageSize;
            SkillsSurfaceProfile.Current = _savedProfile;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
        }

        [TestCase(null)]
        [TestCase(true)]
        [TestCase(false)]
        public void PagingKeys_PageTheResponseWhateverVerboseSays(bool? verbose)
        {
            SkillRouter.SummaryAutoTruncate = false;
            var everything = Names(FindProbes(new JObject { ["verbose"] = true })["objects"]);
            Assert.That(everything, Has.Length.EqualTo(ProbeCount));

            var args = new JObject { ["pageOffset"] = 1, ["pageLimit"] = 2 };
            if (verbose.HasValue)
                args["verbose"] = verbose.Value;
            var page = FindProbes(args);

            Assert.That(page["isTruncated"]?.Value<bool>(), Is.True, page.ToString(Formatting.None));
            Assert.That(page["totalCount"]?.Value<int>(), Is.EqualTo(ProbeCount));
            Assert.That(page["offset"]?.Value<int>(), Is.EqualTo(1));
            Assert.That(page["limit"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(page["showing"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(page["nextOffset"]?.Value<int>(), Is.EqualTo(3));
            Assert.That(page["count"]?.Value<int>(), Is.EqualTo(ProbeCount), "The skill's own fields are kept beside the page.");
            Assert.That(Names(page["objects"]), Is.EqualTo(everything.Skip(1).Take(2)));
            // verbose=true with the same paging keys returns this same page, so the hint must not offer it alone.
            Assert.That(page["hint"]?.ToString(), Does.Contain("pageOffset=3").And.Contain("drop the paging keys"));
        }

        [Test]
        public void OffsetAndLimit_PageWhenTheSkillDeclaresNoSuchParameter()
        {
            var page = FindProbes(new JObject { ["offset"] = 3, ["limit"] = 2 });

            Assert.That(page["isTruncated"]?.Value<bool>(), Is.True, page.ToString(Formatting.None));
            Assert.That(page["offset"]?.Value<int>(), Is.EqualTo(3));
            Assert.That(page["showing"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(page["nextOffset"], Is.Null);
            Assert.That(page["hint"]?.ToString(), Does.Contain("(last page)"));
        }

        [Test]
        public void PageOffsetPastTheEnd_ReturnsAnEmptyPageWithVerboseOmitted()
        {
            var page = FindProbes(new JObject { ["pageOffset"] = ProbeCount });

            Assert.That(page["isTruncated"]?.Value<bool>(), Is.True, page.ToString(Formatting.None));
            Assert.That(page["showing"]?.Value<int>(), Is.EqualTo(0));
            Assert.That(page["objects"], Has.Count.Zero);
        }

        [Test]
        public void VerboseTrueWithoutPagingKeys_StillReturnsEverything()
        {
            SkillRouter.SummaryAutoTruncate = true;
            SkillRouter.SummaryPageSize = 2;

            var result = FindProbes(new JObject { ["verbose"] = true });

            Assert.That(result["objects"], Has.Count.EqualTo(ProbeCount));
            Assert.That(result["isTruncated"], Is.Null);
        }

        [Test]
        public void AutomaticTruncation_KeepsItsHint()
        {
            SkillRouter.SummaryAutoTruncate = true;
            SkillRouter.SummaryPageSize = 2;

            var page = FindProbes(new JObject { ["verbose"] = false });

            Assert.That(page["isTruncated"]?.Value<bool>(), Is.True, page.ToString(Formatting.None));
            Assert.That(page["showing"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(page["hint"]?.ToString(), Does.Contain("pageOffset=2' (or 'verbose=true' for all items)"));
        }

        [Test]
        public void SkillDeclaredLimit_StaysTheSkillsOwnParameter()
        {
            var response = JObject.Parse(SkillRouter.Execute("asset", "{\"action\":\"find\",\"searchFilter\":\"\",\"limit\":3}"));

            Assert.That(response["status"]?.ToString(), Is.EqualTo("success"), response.ToString(Formatting.None));
            Assert.That(response["result"]?["assets"], Has.Count.EqualTo(3));
            Assert.That(response["result"]?["isTruncated"], Is.Null);
        }

        [Test]
        public void PagingKeys_PageTheOnlyListTheSkillDeclares()
        {
            var holder = new GameObject("PagedHolder", typeof(BoxCollider), typeof(Rigidbody));
            GameObjectFinder.InvalidateCache();

            var page = Run("component", new JObject { ["action"] = "list", ["name"] = holder.name, ["pageLimit"] = 1 });

            Assert.That(page["components"], Has.Count.EqualTo(1), page.ToString(Formatting.None));
            Assert.That(page["totalCount"]?.Value<int>(), Is.EqualTo(3));
            Assert.That(page["nextOffset"]?.Value<int>(), Is.EqualTo(1));
            Assert.That(page["componentCount"]?.Value<int>(), Is.EqualTo(3), "The skill's own fields are kept beside the page.");
        }

        [Test]
        public void PagingKeys_PagePrefabInstances()
        {
            const string folder = "Assets/Temp/ExplicitPagingTests";
            var createdTemp = !AssetDatabase.IsValidFolder("Assets/Temp");
            if (createdTemp)
                AssetDatabase.CreateFolder("Assets", "Temp");
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder("Assets/Temp", "ExplicitPagingTests");
            try
            {
                var source = new GameObject("PagedCrate");
                var prefabPath = folder + "/PagedCrate.prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(source, prefabPath);
                Object.DestroyImmediate(source);
                for (var i = 0; i < 3; i++)
                    PrefabUtility.InstantiatePrefab(prefab);
                GameObjectFinder.InvalidateCache();

                var page = Run("prefab", new JObject { ["action"] = "find_instances", ["prefabPath"] = prefabPath, ["pageOffset"] = 1, ["pageLimit"] = 1 });

                Assert.That(page["instances"], Has.Count.EqualTo(1), page.ToString(Formatting.None));
                Assert.That(page["totalCount"]?.Value<int>(), Is.EqualTo(3));
                Assert.That(page["offset"]?.Value<int>(), Is.EqualTo(1));
                Assert.That(page["nextOffset"]?.Value<int>(), Is.EqualTo(2));
                Assert.That(page["totalMatched"]?.Value<int>(), Is.EqualTo(3));

                // The skill's own limit applies before response paging. Its truncated flag must survive even when
                // the wrapper has reached the last page of the limited result set.
                var limitedPage = Run("prefab", new JObject
                {
                    ["action"] = "find_instances", ["prefabPath"] = prefabPath,
                    ["limit"] = 2, ["pageOffset"] = 1, ["pageLimit"] = 1
                });
                Assert.That(limitedPage["totalMatched"]?.Value<int>(), Is.EqualTo(3));
                Assert.That(limitedPage["truncated"]?.Value<bool>(), Is.True, limitedPage.ToString(Formatting.None));
                Assert.That(limitedPage["isTruncated"]?.Value<bool>(), Is.True, limitedPage.ToString(Formatting.None));
                Assert.That(limitedPage["showing"]?.Value<int>(), Is.EqualTo(1));
                Assert.That(limitedPage["nextOffset"], Is.Null,
                    "There is no next page in the skill-limited array, although the skill reports more matches.");
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(folder);
                if (createdTemp)
                    AssetDatabase.DeleteAsset("Assets/Temp");
            }
        }

        [Test]
        public void ExplicitPages_UseNextOffsetAndTraverseEveryResultOnce()
        {
            SkillRouter.SummaryAutoTruncate = false;
            var found = new System.Collections.Generic.List<string>();
            int? offset = 0;

            while (offset.HasValue)
            {
                Assert.That(offset.Value, Is.LessThan(ProbeCount));
                var page = FindProbes(new JObject
                {
                    ["pageOffset"] = offset.Value,
                    ["pageLimit"] = 2,
                    ["verbose"] = true
                });
                Assert.That(page["isTruncated"]?.Value<bool>(), Is.True, page.ToString(Formatting.None));
                Assert.That(page["totalCount"]?.Value<int>(), Is.EqualTo(ProbeCount));
                Assert.That(page["showing"]?.Value<int>(), Is.EqualTo(Names(page["objects"]).Length));
                Assert.That(page["showing"].Value<int>(), Is.Positive);
                found.AddRange(Names(page["objects"]));
                offset = page["nextOffset"]?.Value<int>();
                if (offset.HasValue)
                    Assert.That(offset.Value, Is.EqualTo(page["offset"].Value<int>() + page["showing"].Value<int>()));
            }

            Assert.That(found, Has.Count.EqualTo(ProbeCount));
            Assert.That(found.Distinct().Count(), Is.EqualTo(ProbeCount), "Pages must not repeat results.");
            Assert.That(found.OrderBy(name => name), Is.EqualTo(Enumerable.Range(0, ProbeCount)
                .Select(index => $"{Probe}_{index}").OrderBy(name => name)), "Pages must not skip results.");
        }

        [Test]
        public void PagingKeys_OnAResultWithSeveralLists_SayWhyNothingWasPaged()
        {
            var parent = new GameObject("PagedParent", typeof(BoxCollider));
            new GameObject("PagedChild").transform.SetParent(parent.transform, false);
            GameObjectFinder.InvalidateCache();

            var result = Run("gameobject", new JObject { ["action"] = "get_info", ["name"] = "PagedParent", ["pageLimit"] = 1 });

            Assert.That(result["pagingIgnored"]?.ToString(), Does.Contain("children").And.Contain("components"), result.ToString(Formatting.None));
            Assert.That(result["isTruncated"], Is.Null);
            Assert.That(result["components"], Has.Count.EqualTo(2));
        }

        [Test]
        public void AutomaticTruncation_KeepsToTheConventionalListNames()
        {
            SkillRouter.SummaryAutoTruncate = true;
            SkillRouter.SummaryPageSize = 1;
            var holder = new GameObject("AutoHolder", typeof(BoxCollider), typeof(Rigidbody));
            GameObjectFinder.InvalidateCache();

            var result = Run("component", new JObject { ["action"] = "list", ["name"] = holder.name, ["verbose"] = false });

            Assert.That(result["isTruncated"], Is.Null, result.ToString(Formatting.None));
            Assert.That(result["components"], Has.Count.EqualTo(3));
        }

        [Test]
        public void PagingKeys_PageAudioClipSearchButNotSingleClipMetadata()
        {
            var name = "ExplicitPagingAudio" + System.Guid.NewGuid().ToString("N");
            var paths = new[] { $"Assets/{name}A.wav", $"Assets/{name}B.wav" };
            try
            {
                foreach (var path in paths)
                {
                    WriteSilentWave(path);
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                }

                SkillRouter.SummaryAutoTruncate = true;
                SkillRouter.SummaryPageSize = 1;
                var args = new JObject { ["action"] = "clip_info", ["filter"] = name, ["verbose"] = false };
                var full = Run("audio", args);
                Assert.That(full["clips"], Has.Count.EqualTo(2));
                Assert.That(full["isTruncated"], Is.Null);

                args["pageOffset"] = 1;
                args["pageLimit"] = 1;
                var page = Run("audio", args);
                Assert.That(page["totalFound"]?.Value<int>(), Is.EqualTo(2));
                Assert.That(page["totalCount"]?.Value<int>(), Is.EqualTo(2));
                Assert.That(JToken.DeepEquals(page["clips"], new JArray(full["clips"][1])), Is.True, page.ToString());

                var single = Run("audio", new JObject { ["action"] = "clip_info", ["assetPath"] = paths[0], ["pageLimit"] = 1 });
                Assert.That(single["length"]?.Value<float>(), Is.GreaterThan(0));
                Assert.That(single["pagingIgnored"]?.ToString(), Does.Contain("no list"));
            }
            finally
            {
                foreach (var path in paths)
                {
                    if (!AssetDatabase.DeleteAsset(path))
                        File.Delete(path);
                }
            }
        }

        [Test]
        public void PagingKeys_SelectTheScriptAnalysisBranch()
        {
            // Unity ignores dot-directories, so the probe can be read as a C# file without importing it.
            var probeName = "ExplicitPaging" + System.Guid.NewGuid().ToString("N");
            var folder = "Assets/." + probeName;
            Directory.CreateDirectory(folder);
            try
            {
                var path = $"{folder}/{probeName}.cs";
                File.WriteAllLines(path, new[] { "// PagingMarker first", "// PagingMarker second" });
                var args = new JObject
                {
                    ["action"] = "analyze", ["pattern"] = "PagingMarker", ["scriptPath"] = path,
                    ["pageOffset"] = 1, ["pageLimit"] = 1
                };
                var search = Run("script", args);
                Assert.That(search["matchCount"]?.Value<int>(), Is.EqualTo(2));
                Assert.That(search["matches"], Has.Count.EqualTo(1));
                Assert.That(search["matches"]?[0]?["line"]?.Value<int>(), Is.EqualTo(2));

                args.Remove("pattern");
                var diagnostics = Run("script", args);
                Assert.That(diagnostics["mode"]?.ToString(), Is.EqualTo("compile_feedback"));
                Assert.That(diagnostics["errors"], Has.Count.Zero);
                Assert.That(diagnostics["totalCount"]?.Value<int>(), Is.Zero);
                Assert.That(diagnostics["pagingIgnored"], Is.Null);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PagingKeys_UseTheBatchOutputsForItems(bool useJsonString)
        {
            var items = new JArray(
                new JObject { ["componentType"] = "UnityEngine.Rigidbody", ["methodName"] = "Sleep" },
                new JObject { ["componentType"] = "UnityEngine.Rigidbody", ["methodName"] = "WakeUp" });
            var args = new JObject
            {
                ["action"] = "get_methods", ["items"] = useJsonString ? (JToken)new JValue(items.ToString(Formatting.None)) : items,
                ["pageOffset"] = 1, ["pageLimit"] = 1
            };
            var page = Run("component", args);

            Assert.That(page["totalItems"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(page["successCount"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(page["totalCount"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(page["results"], Has.Count.EqualTo(1));
            Assert.That(page.SelectTokens("$..methods[*].name").Values<string>(), Is.EqualTo(new[] { "WakeUp" }));
        }

        [TestCase("audio", "clip_info", "clips")]
        [TestCase("decal", "get_info", "decals")]
        [TestCase("graphics", "get_settings", "shaders")]
        [TestCase("script", "analyze", "matches")]
        [TestCase("script", "analyze", "errors")]
        [TestCase("scriptable_object", "find", "types")]
        [TestCase("shader", "info", "properties")]
        [TestCase("shadergraph", "inspect", "templates")]
        [TestCase("shadergraph", "inspect", "nodes")]
        [TestCase("shadergraph", "inspect", "properties")]
        [TestCase("shadergraph", "inspect", "keywords")]
        [TestCase("volume", "list", "effects")]
        [TestCase("volume", "list", "components")]
        [TestCase("volume", "list", "volumes")]
        public void WireV2Schema_PublishesThePageableOutput(string skill, string action, string output)
        {
            var schema = JObject.Parse(SkillRouter.GetFilteredSchema($"?names={skill}&action={action}&wire=v2"));
            Assert.That(schema["skills"]?[0]?["actions"]?[action]?["outputs"]?.Values<string>(), Does.Contain(output), schema.ToString());
        }

        private static void WriteSilentWave(string path)
        {
            const int sampleRate = 44100;
            const int dataSize = sampleRate / 10 * sizeof(short);
            using var file = new BinaryWriter(File.Create(path));
            file.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            file.Write(36 + dataSize);
            file.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            file.Write(16); // PCM format chunk size
            file.Write((short)1); // PCM format
            file.Write((short)1); // mono
            file.Write(sampleRate);
            file.Write(sampleRate * sizeof(short));
            file.Write((short)sizeof(short)); // block align
            file.Write((short)16); // bits per sample
            file.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            file.Write(dataSize);
            file.Write(new byte[dataSize]);
        }

        private static JToken Run(string skill, JObject args)
        {
            var response = JObject.Parse(SkillRouter.Execute(skill, args.ToString(Formatting.None)));
            Assert.That(response["status"]?.ToString(), Is.EqualTo("success"), response.ToString(Formatting.None));
            return response["result"];
        }

        private static JToken FindProbes(JObject extraArgs)
        {
            var args = new JObject { ["action"] = "find_objects", ["nameContains"] = Probe };
            args.Merge(extraArgs);
            var response = JObject.Parse(SkillRouter.Execute("sample", args.ToString(Formatting.None)));
            Assert.That(response["status"]?.ToString(), Is.EqualTo("success"), response.ToString(Formatting.None));
            return response["result"];
        }

        private static string[] Names(JToken objects) =>
            objects?.Select(item => item["name"]?.ToString()).ToArray();
    }
}

// Producer:Betsy
