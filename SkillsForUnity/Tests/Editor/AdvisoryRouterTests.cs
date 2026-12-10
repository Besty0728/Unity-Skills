using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnitySkills.Internal;

namespace UnitySkills.Tests
{
    [TestFixture]
    public class AdvisoryRouterTests
    {
        private static readonly string[] ShippedDesignIds =
        {
            "yooasset-design",
            "addressables-design",
            "netcode-design",
            "dotween-design",
            "primetween-design",
            "pico-design",
            "unitask-design",
            "qframework-design",
            "shadergraph-design",
            "hybridclr-design",
            "cinemachine-design",
            "inputsystem-design",
            "uitoolkit-design",
            "luban-design",
            "spine-design",
            "r3-design",
            "vcontainer-design",
            "fmod-design"
        };

        // ---------- Registry & doc availability ----------

        [Test]
        public void Registry_CoversAll18DesignDocsAndExistingAdvisoryModules_WithoutDuplicates()
        {
            var registry = AdvisoryRouter.Registry;
            Assert.That(registry, Is.Not.Null);
            Assert.That(registry.Count, Is.EqualTo(39), "Expected 18 design docs and 21 general advisory docs.");

            var duplicateIds = registry
                .GroupBy(e => e.Id, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToArray();
            Assert.That(duplicateIds, Is.Empty, "Registry must not contain duplicate IDs.");

            foreach (var id in ShippedDesignIds)
            {
                Assert.That(AdvisoryRouter.TryGetEntry(id, out var entry), Is.True, $"Missing shipped design doc: {id}");
                Assert.That(entry.IsDesignDoc, Is.True);
                Assert.That(entry.IsPlanned, Is.False);
            }

            var templateRoot = ResolveTemplateRootForTest();
            Assert.That(Directory.Exists(templateRoot), Is.True, $"Template root not found: {templateRoot}");

            foreach (var entry in registry)
            {
                var docFile = Path.Combine(templateRoot, entry.DocPath.Replace('/', Path.DirectorySeparatorChar));
                Assert.That(File.Exists(docFile), Is.True, $"Shipped advisory doc missing on disk: {entry.DocPath}");
                foreach (var alt in entry.AltDocPaths.Values)
                {
                    var altFile = Path.Combine(templateRoot, alt.Replace('/', Path.DirectorySeparatorChar));
                    Assert.That(File.Exists(altFile), Is.True, $"Shipped alt doc missing on disk: {alt}");
                }
            }
        }

        [Test]
        public void AnalyzeProject_MissingDocsAreOmittedWhilePackagesRemainDetected()
        {
            const string manifest = @"{
                ""dependencies"": {
                    ""com.code-philosophy.hybridclr"": ""9.1.0"",
                    ""com.unity.cinemachine"": ""3.1.8"",
                    ""com.unity.netcode.gameobjects"": ""2.13.3""
                }
            }";

            // Simulate an incomplete installed template.
            var snapshot = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                ManifestJson = manifest,
                LoadedTypeFullNames = new[] { "Spine.Unity.SkeletonAnimation" },
                DocExistsPredicate = path => string.Equals(path, "skills/netcode-design/MODULE.md", StringComparison.OrdinalIgnoreCase)
            });

            Assert.That(snapshot.ActiveDesignDocs.Select(d => d.Id), Is.EqualTo(new[] { "netcode-design" }),
                "Docs missing on disk must never be emitted as activeDesignDocs.");

            var byId = snapshot.DetectedOptionalPackages.ToDictionary(p => p.Id, StringComparer.OrdinalIgnoreCase);
            Assert.That(byId.ContainsKey("hybridclr"), Is.True);
            Assert.That(byId["hybridclr"].Version, Is.EqualTo("9.1.0"));
            Assert.That(byId["hybridclr"].DesignDocAvailable, Is.False);
            Assert.That(byId["hybridclr"].DesignDoc, Is.Null);

            Assert.That(byId.ContainsKey("cinemachine"), Is.True);
            Assert.That(byId["cinemachine"].DesignDocAvailable, Is.False);

            Assert.That(byId.ContainsKey("spine"), Is.True);
            Assert.That(byId["spine"].Source, Is.EqualTo("anchor_type"));
            Assert.That(byId["spine"].DesignDocAvailable, Is.False);
        }

        [Test]
        public void AnalyzeProject_DetectsPackagesWithNewlyShippedDocs()
        {
            const string manifest = @"{
                ""dependencies"": {
                    ""com.code-philosophy.hybridclr"": ""9.1.0"",
                    ""com.cysharp.r3"": ""1.3.1"",
                    ""jp.hadashikick.vcontainer"": ""1.19.0"",
                    ""com.fmod.unity"": ""2.03.0""
                }
            }";

            var snapshot = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                ManifestJson = manifest,
                DocExistsPredicate = _ => true
            });

            var active = snapshot.ActiveDesignDocs.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
            Assert.That(active.Keys, Is.EquivalentTo(new[] { "hybridclr-design", "r3-design", "vcontainer-design", "fmod-design" }));
            Assert.That(active["hybridclr-design"].Drift, Is.False);
            Assert.That(active["r3-design"].Drift, Is.False);
            Assert.That(active["vcontainer-design"].Drift, Is.False);
            Assert.That(active["fmod-design"].Drift, Is.False);
        }

        // ---------- Manifest / Lockfile / Non-UPM Detection ----------

        [Test]
        public void AnalyzeProject_ParsesManifestAndLock_LockTakesPrecedenceAndDetectsTransitivePackages()
        {
            const string manifest = @"{
                ""dependencies"": {
                    ""com.unity.addressables"": ""1.22.3"",
                    ""com.unity.netcode.gameobjects"": ""2.13.3""
                }
            }";
            const string lockJson = @"{
                ""dependencies"": {
                    ""com.unity.addressables"": { ""version"": ""2.9.1"", ""depth"": 0, ""source"": ""registry"" },
                    ""com.unity.netcode.gameobjects"": { ""version"": ""2.13.3"", ""depth"": 0, ""source"": ""registry"" },
                    ""com.unity.shadergraph"": { ""version"": ""14.0.12"", ""depth"": 1, ""source"": ""registry"" }
                }
            }";

            var snapshot = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                ManifestJson = manifest,
                PackagesLockJson = lockJson,
                DocExistsPredicate = _ => true
            });

            var active = snapshot.ActiveDesignDocs.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
            Assert.That(active["addressables-design"].InstalledVersion, Is.EqualTo("2.9.1"), "Lockfile resolved version must take precedence.");
            Assert.That(active["addressables-design"].Drift, Is.False);
            Assert.That(active["netcode-design"].InstalledVersion, Is.EqualTo("2.13.3"));
            Assert.That(active["netcode-design"].Drift, Is.False);
            Assert.That(active["shadergraph-design"].InstalledVersion, Is.EqualTo("14.0.12"), "Transitive lockfile dependencies must be detected.");
            Assert.That(active["shadergraph-design"].Drift, Is.False);
        }

        [Test]
        public void AnalyzeProject_GitUrlAndAltDocPaths_SelectsYooAssetV3DeltaDoc()
        {
            const string manifestV3 = @"{
                ""dependencies"": {
                    ""com.tuyoogame.yooasset"": ""https://github.com/tuyoogame/YooAsset.git?path=Assets/YooAsset#v3.0.7""
                }
            }";

            var snapV3 = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                ManifestJson = manifestV3,
                DocExistsPredicate = _ => true
            });

            Assert.That(snapV3.ActiveDesignDocs.Count, Is.EqualTo(1));
            var yoo3 = snapV3.ActiveDesignDocs[0];
            Assert.That(yoo3.Id, Is.EqualTo("yooasset-design"));
            Assert.That(yoo3.Doc, Is.EqualTo("skills/yooasset-design/V3.md"));
            Assert.That(yoo3.InstalledVersion, Is.EqualTo("3.0.7"));
            Assert.That(yoo3.AnchoredVersion, Is.EqualTo("3.0.7"));
            Assert.That(yoo3.Drift, Is.False);
            Assert.That(yoo3.DriftNote, Is.Null);

            // Commit-hash git URL resolved via PackageInfo version to 2.3.18 -> selects 2.x MODULE.md.
            const string manifestV2 = @"{
                ""dependencies"": {
                    ""com.tuyoogame.yooasset"": ""https://github.com/tuyoogame/YooAsset.git?path=Assets/YooAsset#abcdef12""
                }
            }";
            var snapV2 = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                ManifestJson = manifestV2,
                ResolvedPackageVersions = new Dictionary<string, string> { { "com.tuyoogame.yooasset", "2.3.18" } },
                DocExistsPredicate = _ => true
            });

            var yoo2 = snapV2.ActiveDesignDocs[0];
            Assert.That(yoo2.Doc, Is.EqualTo("skills/yooasset-design/MODULE.md"));
            Assert.That(yoo2.InstalledVersion, Is.EqualTo("2.3.18"));
            Assert.That(yoo2.AnchoredVersion, Is.EqualTo("2.3.19"));
            Assert.That(yoo2.Drift, Is.False);
        }

        [Test]
        public void AnalyzeProject_NonUpmPackages_DetectedByAssembliesAndAnchorTypes()
        {
            var snapshot = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                LoadedAssemblyNames = new[] { "DOTween", "FMODUnity" },
                LoadedTypeFullNames = new[]
                {
                    "QFramework.IArchitecture",
                    "Luban.ByteBuf",
                    "Spine.Unity.SkeletonAnimation"
                },
                DocExistsPredicate = _ => true
            });

            var active = snapshot.ActiveDesignDocs.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
            Assert.That(active.ContainsKey("dotween-design"), Is.True);
            Assert.That(active.ContainsKey("qframework-design"), Is.True);
            Assert.That(active.ContainsKey("fmod-design"), Is.True);
            Assert.That(active.ContainsKey("luban-design"), Is.True);
            Assert.That(active.ContainsKey("spine-design"), Is.True);

            // Unknown version on non-UPM installs must not falsely flag drift.
            Assert.That(active["qframework-design"].InstalledVersion, Is.Null);
            Assert.That(active["qframework-design"].Drift, Is.False);
            Assert.That(active["qframework-design"].DriftNote, Is.Null);
        }

        [Test]
        public void AnalyzeProject_MalformedJson_DegradesGracefullyWithoutThrowing()
        {
            var snapshot = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                ManifestJson = "{ not valid json",
                PackagesLockJson = "[ broken",
                DocExistsPredicate = _ => true
            });

            Assert.That(snapshot.ActiveDesignDocs, Is.Empty);
            Assert.That(snapshot.DetectedOptionalPackages, Is.Empty);
        }

        // ---------- SemVer Range & Drift Detection ----------

        [TestCase("2.3.15", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", true)]
        [TestCase("2.3.18", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", true)]
        [TestCase("2.4.0-beta.1", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", false)]
        [TestCase("3.0.3", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", false)]
        [TestCase("3.0.4-beta.1", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", false)]
        [TestCase("3.0.4", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", true)]
        [TestCase("3.0.7", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", true)]
        [TestCase("3.1.0-beta.1", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", false)]
        [TestCase("3.1.0", "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)", false)]
        [TestCase("v2.13.3", "[2.0.0,3.0.0-0)", true)]
        [TestCase("3.0.0", "[2.0.0,3.0.0-0)", false)]
        [TestCase("not-a-version", "[2.0.0,3.0.0-0)", false)]
        public void IsVersionInRange_HandlesIntervalsUnionsAndPrereleases(string version, string range, bool expected)
        {
            Assert.That(AdvisoryRouter.IsVersionInRange(version, range), Is.EqualTo(expected));
        }

        [Test]
        public void AnalyzeProject_VersionOutsideRange_FlagsDriftAndKeepsClosestAltDoc()
        {
            const string lockJson = @"{
                ""dependencies"": {
                    ""com.tuyoogame.yooasset"": { ""version"": ""3.2.0"", ""source"": ""registry"" },
                    ""com.unity.netcode.gameobjects"": { ""version"": ""3.0.0"", ""source"": ""registry"" },
                    ""com.unity.addressables"": { ""version"": ""6.0.0"", ""source"": ""registry"" }
                }
            }";

            var snapshot = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                PackagesLockJson = lockJson,
                DocExistsPredicate = _ => true
            });

            var active = snapshot.ActiveDesignDocs.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);

            Assert.That(active["yooasset-design"].Doc, Is.EqualTo("skills/yooasset-design/V3.md"),
                "YooAsset 3.2.0 should still select the 3.x delta doc while flagging drift.");
            Assert.That(active["yooasset-design"].Drift, Is.True);
            StringAssert.Contains("3.2.0", active["yooasset-design"].DriftNote);

            Assert.That(active["netcode-design"].Drift, Is.True);
            StringAssert.Contains("3.0.0", active["netcode-design"].DriftNote);

            Assert.That(active["addressables-design"].Drift, Is.True);
            StringAssert.Contains("6.0.0", active["addressables-design"].DriftNote);
        }

        [TestCase("com.unity.addressables", "addressables-design", "1.29.0", "5.0.0")]
        [TestCase("com.unity.addressables", "addressables-design", "5.0.0", "5.0.0")]
        [TestCase("com.code-philosophy.hybridclr", "hybridclr-design", "8.12.0", "9.2.0")]
        [TestCase("com.code-philosophy.hybridclr", "hybridclr-design", "9.1.0", "9.2.0")]
        [TestCase("com.code-philosophy.hybridclr", "hybridclr-design", "9.2.0", "9.2.0")]
        [TestCase("com.focus-creative-games.luban", "luban-design", "5.1.0", "5.1.0")]
        public void AnalyzeProject_RefreshedVersionRangesAcceptDocumentedVersions(
            string packageId, string docId, string version, string anchor)
        {
            var snapshot = AdvisoryRouter.AnalyzeProject(new AdvisoryRouter.ProjectDetectionInput
            {
                ManifestJson = JsonConvert.SerializeObject(new
                {
                    dependencies = new Dictionary<string, string> { { packageId, version } }
                }),
                DocExistsPredicate = _ => true
            });

            var doc = snapshot.ActiveDesignDocs.Single(d => d.Id == docId);
            Assert.That(doc.AnchoredVersion, Is.EqualTo(anchor));
            Assert.That(doc.Drift, Is.False);
        }

        // ---------- RecommendDocs (Trigger Point 2) ----------

        [Test]
        public void RecommendDocs_BoostsActiveProjectDocOverInactiveAlternative()
        {
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                PackagesLockJson = @"{ ""dependencies"": { ""com.kyrylokuzyk.primetween"": { ""version"": ""1.4.6"" } } }",
                DocExistsPredicate = _ => true
            }))
            {
                var docs = AdvisoryRouter.RecommendDocs("tween animation sequence", topN: 2);
                Assert.That(docs.Count, Is.EqualTo(2));
                Assert.That(docs[0].Id, Is.EqualTo("primetween-design"));
                Assert.That(docs[0].ActiveInProject, Is.True);
                Assert.That(docs[0].InstalledVersion, Is.EqualTo("1.4.6"));
                Assert.That(docs[1].Id, Is.EqualTo("dotween-design"));
                Assert.That(docs[1].ActiveInProject, Is.False);
            }

            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                LoadedTypeFullNames = new[] { "DG.Tweening.DOTween" },
                DocExistsPredicate = _ => true
            }))
            {
                var docs = AdvisoryRouter.RecommendDocs("tween animation sequence", topN: 2);
                Assert.That(docs.Count, Is.EqualTo(2));
                Assert.That(docs[0].Id, Is.EqualTo("dotween-design"));
                Assert.That(docs[0].ActiveInProject, Is.True);
            }
        }

        [Test]
        public void RecommendDocs_ReturnsGeneralAdvisoryDocs_AndZeroNoiseForUnrelatedSceneIntents()
        {
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                DocExistsPredicate = _ => true
            }))
            {
                var patternDocs = AdvisoryRouter.RecommendDocs("choose state machine vs object pool design pattern", topN: 2);
                Assert.That(patternDocs, Is.Not.Empty);
                Assert.That(patternDocs[0].Id, Is.EqualTo("patterns"));
                Assert.That(patternDocs[0].Doc, Is.EqualTo("skills/patterns/MODULE.md"));
                Assert.That(patternDocs[0].Reason, Is.Not.Null.And.Not.Empty);

                var unrelated = AdvisoryRouter.RecommendDocs("create cube move position", topN: 2);
                Assert.That(unrelated, Is.Empty, "Ordinary scene commands must not return unrelated advisory docs.");

                Assert.That(AdvisoryRouter.RecommendDocs("", topN: 2), Is.Empty);
                Assert.That(AdvisoryRouter.RecommendDocs("patterns", topN: 0), Is.Empty);
            }
        }

        // ---------- Script Scanning (Trigger Point 3A) ----------

        [Test]
        public void SuggestDocsForScript_ScansUsingDirectivesAndQualifiedRefs_IgnoringComments()
        {
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                PackagesLockJson = @"{ ""dependencies"": { ""com.tuyoogame.yooasset"": { ""version"": ""3.0.7"" } } }",
                DocExistsPredicate = _ => true
            }))
            {
                const string script = @"
using UnityEngine;
using YooAsset;
using Cysharp.Threading.Tasks;

public class Loader : MonoBehaviour
{
    private void Run()
    {
        DG.Tweening.DOTween.Init();
    }
}
";
                var docs = AdvisoryRouter.SuggestDocsForScript(script);
                var byId = docs.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);

                Assert.That(byId.ContainsKey("yooasset-design"), Is.True);
                Assert.That(byId["yooasset-design"].Doc, Is.EqualTo("skills/yooasset-design/V3.md"),
                    "Active YooAsset 3.x project must resolve V3.md in script suggestions.");
                Assert.That(byId["yooasset-design"].ActiveInProject, Is.True);
                Assert.That(byId.ContainsKey("unitask-design"), Is.True);
                Assert.That(byId.ContainsKey("dotween-design"), Is.True);

                const string commentedOnly = @"
using UnityEngine;
// using YooAsset;
// DG.Tweening.DOTween.Init();
public class Plain : MonoBehaviour { }
";
                Assert.That(AdvisoryRouter.SuggestDocsForScript(commentedOnly), Is.Empty,
                    "Commented-out namespaces must not trigger doc suggestions.");
            }
        }

        [Test]
        public void ScriptSkills_AttachSuggestedDocs_AttachesWhenMatchedAndOmitsForPlainScript()
        {
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                PackagesLockJson = @"{ ""dependencies"": { ""com.unity.netcode.gameobjects"": { ""version"": ""2.13.3"" } } }",
                DocExistsPredicate = _ => true
            }))
            {
                var matchedResult = new Dictionary<string, object>();
                ScriptSkills.AttachSuggestedDocs(matchedResult, "using Unity.Netcode;\npublic class Player : NetworkBehaviour {}");
                Assert.That(matchedResult.ContainsKey("suggestedDocs"), Is.True);
                Assert.That(matchedResult.ContainsKey("designReminder"), Is.False);
                var docs = matchedResult["suggestedDocs"] as IReadOnlyList<AdvisoryRouter.RecommendedDoc>;
                Assert.That(docs, Is.Not.Null);
                Assert.That(docs.Any(d => d.Id == "netcode-design"), Is.True);

                var plainResult = new Dictionary<string, object>();
                ScriptSkills.AttachSuggestedDocs(plainResult, "using UnityEngine;\npublic class Simple : MonoBehaviour {}");
                Assert.That(plainResult.ContainsKey("suggestedDocs"), Is.False);
            }
        }

        // ---------- Console Compile Error Matching (Trigger Point 3B) ----------

        [Test]
        public void SuggestDocsForConsoleErrors_MatchesCS0246_CS0117_CS1061_AndIgnoresNonCompilerLogs()
        {
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                PackagesLockJson = @"{ ""dependencies"": { ""com.tuyoogame.yooasset"": { ""version"": ""3.0.7"" } } }",
                DocExistsPredicate = _ => true
            }))
            {
                var messages = new[]
                {
                    "Assets/Scripts/NetPlayer.cs(5,12): error CS0246: The type or namespace name 'NetworkBehaviour' could not be found",
                    "Assets/Scripts/Loader.cs(18,22): error CS0117: 'YooAssets' does not contain a definition for 'SetDefaultPackage'",
                    "Assets/Scripts/Anim.cs(14,18): error CS1061: 'Transform' does not contain a definition for 'DOMove'",
                    "Assets/Scripts/Custom.cs(4,5): error CS0246: The type or namespace name 'UnknownGameThing' could not be found"
                };

                var docs = AdvisoryRouter.SuggestDocsForConsoleErrors(messages);
                var byId = docs.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);

                Assert.That(byId.Keys, Is.EquivalentTo(new[] { "yooasset-design", "netcode-design", "dotween-design" }));
                Assert.That(byId["yooasset-design"].Doc, Is.EqualTo("skills/yooasset-design/V3.md"));
                StringAssert.Contains("CS0117", byId["yooasset-design"].Reason);
                StringAssert.Contains("CS0246", byId["netcode-design"].Reason);
                StringAssert.Contains("CS1061", byId["dotween-design"].Reason);

                var nonCompilerLogs = new[]
                {
                    "Loaded YooAsset bundle successfully",
                    "Initialized Unity.Netcode NetworkManager"
                };
                Assert.That(AdvisoryRouter.SuggestDocsForConsoleErrors(nonCompilerLogs), Is.Empty,
                    "Plain runtime logs without a CSxxxx error code must not trigger compiler error suggestions.");
            }
        }

        [Test]
        public void ConsoleSkills_SuggestDocsForLogs_FiltersOutInfoLogsAndMatchesErrorEntries()
        {
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                DocExistsPredicate = _ => true
            }))
            {
                var entries = new object[]
                {
                    new { type = "Log", message = "Docs example: error CS0246 NetworkBehaviour" },
                    new { type = "Error", message = "Assets/A.cs(9,9): error CS0117: 'Addressables' does not contain a definition for 'LoadAsset'" }
                };

                var suggested = ConsoleSkills.SuggestDocsForLogs(entries);
                Assert.That(suggested.Select(d => d.Id), Is.EqualTo(new[] { "addressables-design" }));
            }
        }

        [Test]
        public void ConsoleGetErrors_SuggestsDocsOnlyForMatchingNativeEntries()
        {
            const string run = "{\"action\":\"get_errors\",\"limit\":1}";
            const string diagnostic = "Assets/Test.cs(1,1): error CS0246: The type or namespace name 'NetworkBehaviour' could not be found";
            const string runtimeError = "UnitySkills advisory test runtime error";
            var previousLogLevel = SkillsLogger.Level;
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                DocExistsPredicate = _ => true
            }))
            {
                try
                {
                    if (previousLogLevel == LogLevel.Off)
                        SkillsLogger.Level = LogLevel.Error;
                    LogAssert.Expect(LogType.Error, $"[UnitySkills] {diagnostic}");
                    SkillsLogger.LogError(diagnostic);

                    var matched = (JObject)JObject.Parse(SkillRouter.Execute("console", run))["result"];
                    Assert.That(matched, Is.Not.Null);
                    Assert.That(matched.Value<int>("count"), Is.EqualTo(1));
                    Assert.That(matched["logs"]?[0]?.Value<string>("message"), Does.Contain(diagnostic));
                    Assert.That(matched["suggestedDocs"]?.Select(doc => doc.Value<string>("id")), Is.EqualTo(new[] { "netcode-design" }));

                    LogAssert.Expect(LogType.Error, $"[UnitySkills] {runtimeError}");
                    SkillsLogger.LogError(runtimeError);

                    var ordinary = (JObject)JObject.Parse(SkillRouter.Execute("console", run))["result"];
                    Assert.That(ordinary, Is.Not.Null);
                    Assert.That(ordinary.Value<int>("count"), Is.EqualTo(1));
                    Assert.That(ordinary["logs"]?[0]?.Value<string>("message"), Does.Contain(runtimeError));
                    Assert.That(ordinary.ContainsKey("suggestedDocs"), Is.False);
                }
                finally
                {
                    if (previousLogLevel == LogLevel.Off)
                        SkillsLogger.Level = previousLogLevel;
                }
            }
        }

        // ---------- Trigger Point 1 (/health) & project_stack_detect ----------

        [Test]
        public void Health_EmitsActiveDesignDocsOnlyWhenCountGreaterThanZero()
        {
            var server = typeof(SkillsHttpServer);
            var vitalsType = server.GetNestedType("HealthVitals", BindingFlags.NonPublic);
            var fromLive = vitalsType.GetMethod("FromLive", BindingFlags.Public | BindingFlags.Static);
            var fromSnapshot = vitalsType.GetMethod("FromSnapshot", BindingFlags.Public | BindingFlags.Static);
            var buildHealth = server.GetMethod("BuildHealthJson", BindingFlags.NonPublic | BindingFlags.Static);

            Assert.That(vitalsType, Is.Not.Null);
            Assert.That(buildHealth, Is.Not.Null);

            // Empty project: activeDesignDocs key must be omitted completely.
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                DocExistsPredicate = _ => true
            }))
            {
                var liveJson = JObject.Parse((string)buildHealth.Invoke(null, new[] { fromLive.Invoke(null, null), true }));
                var snapJson = JObject.Parse((string)buildHealth.Invoke(null, new[] { fromSnapshot.Invoke(null, null), false }));

                Assert.That(liveJson.ContainsKey("activeDesignDocs"), Is.False, "Empty activeDesignDocs must be omitted from /health.");
                Assert.That(snapJson.ContainsKey("activeDesignDocs"), Is.False, "Empty activeDesignDocs must be omitted from snapshot /health.");
            }

            // Populated project: compact top-level activeDesignDocs present on both live and snapshot paths.
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                PackagesLockJson = @"{
                    ""dependencies"": {
                        ""com.tuyoogame.yooasset"": { ""version"": ""3.0.7"" },
                        ""com.unity.netcode.gameobjects"": { ""version"": ""2.13.3"" }
                    }
                }",
                DocExistsPredicate = _ => true
            }))
            {
                var liveJson = JObject.Parse((string)buildHealth.Invoke(null, new[] { fromLive.Invoke(null, null), true }));
                var snapJson = JObject.Parse((string)buildHealth.Invoke(null, new[] { fromSnapshot.Invoke(null, null), false }));

                foreach (var health in new[] { liveJson, snapJson })
                {
                    var docs = health["activeDesignDocs"] as JArray;
                    Assert.That(docs, Is.Not.Null);
                    Assert.That(docs.Count, Is.EqualTo(2));
                    var yoo = docs.FirstOrDefault(d => (string)d["id"] == "yooasset-design") as JObject;
                    Assert.That(yoo, Is.Not.Null);
                    Assert.That((string)yoo["doc"], Is.EqualTo("skills/yooasset-design/V3.md"));
                    Assert.That((string)yoo["installedVersion"], Is.EqualTo("3.0.7"));
                    Assert.That((bool)yoo["drift"], Is.False);
                    Assert.That(yoo.ContainsKey("driftNote"), Is.False, "Compact /health entry should omit null driftNote.");
                }
            }
        }

        [Test]
        public void ProjectStackDetect_IncludesInstalledOptionalPackagesAndActiveDesignDocs()
        {
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                PackagesLockJson = @"{
                    ""dependencies"": {
                        ""com.unity.netcode.gameobjects"": { ""version"": ""2.13.3"" },
                        ""com.code-philosophy.hybridclr"": { ""version"": ""9.1.0"" },
                        ""com.unity.probuilder"": { ""version"": ""6.0.4"" }
                    }
                }",
                DocExistsPredicate = path => string.Equals(path, "skills/netcode-design/MODULE.md", StringComparison.OrdinalIgnoreCase)
            }))
            {
                var json = JObject.Parse(JsonConvert.SerializeObject(PerceptionSkills.ProjectStackDetect(), SkillsCommon.JsonSettings));

                Assert.That(json["success"]?.Value<bool>(), Is.True);
                Assert.That(json["packages"]?["netcode"]?.Value<bool>(), Is.True);
                Assert.That(json["packages"]?["hybridClr"]?.Value<bool>(), Is.True);
                Assert.That(json["packages"]?["proBuilder"]?.Value<bool>(), Is.True);

                var installed = json["installedOptionalPackages"] as JArray;
                Assert.That(installed, Is.Not.Null);
                var installedIds = installed.Select(x => (string)x["id"]).ToArray();
                Assert.That(installedIds, Has.Member("netcode"));
                Assert.That(installedIds, Has.Member("hybridclr"));
                Assert.That(installedIds, Has.Member("probuilder"));

                var activeDocs = json["activeDesignDocs"] as JArray;
                Assert.That(activeDocs, Is.Not.Null);
                Assert.That(activeDocs.Select(x => (string)x["id"]), Is.EqualTo(new[] { "netcode-design" }));
            }
        }

        // ---------- ImportWorkerGate Compliance ----------

        [Test]
        public void AdvisoryRouter_IsGatedByImportWorkerGate()
        {
            Assert.That(typeof(AdvisoryRouter).IsDefined(typeof(InitializeOnLoadAttribute), inherit: false), Is.True,
                "AdvisoryRouter must use [InitializeOnLoad] for domain-load caching.");

            var savedOverride = ImportWorkerGate.OverrideForTests;
            try
            {
                ImportWorkerGate.OverrideForTests = true;
                Assert.DoesNotThrow(AdvisoryRouter.RefreshProjectSnapshot,
                    "RefreshProjectSnapshot must silently no-op in AssetImportWorker processes.");
            }
            finally
            {
                ImportWorkerGate.OverrideForTests = savedOverride;
            }
        }

        private static string ResolveTemplateRootForTest()
        {
            if (PackageRootLocator.TryGet(out var pkgRoot))
            {
                var inPkg = Path.Combine(pkgRoot, "unity-skills~");
                if (Directory.Exists(inPkg))
                    return inPkg;
            }

            var projectRoot = Directory.GetParent(UnityEngine.Application.dataPath)?.FullName;
            return Path.Combine(projectRoot ?? string.Empty, "SkillsForUnity", "unity-skills~");
        }
    }
}

// Producer:Betsy
