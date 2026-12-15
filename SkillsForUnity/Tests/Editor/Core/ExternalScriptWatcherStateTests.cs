using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class ExternalScriptWatcherStateTests
    {
        [TestCase("component", "add", true)]
        [TestCase("unity_event", "add_listener", true)]
        [TestCase("scriptable_object", "create", true)]
        [TestCase("scriptable_object", "get", true)]
        [TestCase("scriptable_object", "set", true)]
        [TestCase("scriptable_object", "find", true)]
        [TestCase("editor", "PLAY", true)]
        [TestCase("editor", "execute_menu", true)]
        [TestCase("play_scenario", "run", true)]
        [TestCase("play_scenario", "play_capture", true)]
        [TestCase("play_scenario", "input_simulate", true)]
        [TestCase("test", "run", true)]
        [TestCase("test", "run_by_name", true)]
        [TestCase("test", "list", true)]
        [TestCase("test", "list_categories", true)]
        [TestCase("test", "discover", true)]
        [TestCase("script", "info", true)]
        [TestCase("editor", "stop", false)]
        [TestCase("editor", "pause", false)]
        [TestCase("editor", "step", false)]
        [TestCase("editor", "get_state", false)]
        [TestCase("test", "result", false)]
        [TestCase("script", "create", false)]
        [TestCase("script", "replace", false)]
        [TestCase("script", "append", false)]
        [TestCase("script", "rename", false)]
        [TestCase("script", "move", false)]
        [TestCase("script", "delete", false)]
        [TestCase("script", "read", false)]
        [TestCase("script", "list", false)]
        [TestCase("asset", "refresh", false)]
        [TestCase("workflow", "list", false)]
        [TestCase("console", "get_logs", false)]
        public void Preflight_BlocksDependentOperationsAndAllowsRecovery(string skill, string action, bool required)
        {
            string body = new JObject { ["action"] = action }.ToString();
            Assert.That(SkillsHttpServer.RequiresFreshScriptDomainForTests(skill, body), Is.EqualTo(required));
        }

        [Test]
        public void Preflight_ScriptAnalyze_BlocksCompileFeedbackAndAllowsTextPatternSearch()
        {
            string diagnosticsOnly = new JObject { ["action"] = "analyze", ["scriptPath"] = "Assets/Foo.cs" }.ToString();
            string emptyPattern = new JObject { ["action"] = "analyze", ["scriptPath"] = "Assets/Foo.cs", ["pattern"] = "" }.ToString();
            string nullPattern = new JObject { ["action"] = "analyze", ["scriptPath"] = "Assets/Foo.cs", ["pattern"] = JValue.CreateNull() }.ToString();
            string grepSearch = new JObject { ["action"] = "analyze", ["pattern"] = "MonoBehaviour" }.ToString();

            Assert.That(SkillsHttpServer.RequiresFreshScriptDomainForTests("script", diagnosticsOnly), Is.True);
            Assert.That(SkillsHttpServer.RequiresFreshScriptDomainForTests("script", emptyPattern), Is.True);
            Assert.That(SkillsHttpServer.RequiresFreshScriptDomainForTests("script", nullPattern), Is.True);
            Assert.That(SkillsHttpServer.RequiresFreshScriptDomainForTests("script", grepSearch), Is.False);

            var allowedBatch = JArray.Parse("[{\"skill\":\"script\",\"args\":{\"action\":\"analyze\",\"pattern\":\"MonoBehaviour\"}},{\"skill\":\"asset\",\"args\":{\"action\":\"refresh\"}}]");
            Assert.That(SkillsHttpServer.BatchNeedsFreshScriptDomainForTests(allowedBatch), Is.False);

            var blockedBatch = JArray.Parse("[{\"skill\":\"script\",\"args\":{\"action\":\"analyze\",\"scriptPath\":\"Assets/Foo.cs\"}}]");
            Assert.That(SkillsHttpServer.BatchNeedsFreshScriptDomainForTests(blockedBatch), Is.True);

            var paramBatch = JArray.Parse("[{\"skill\":\"script\",\"args\":{\"action\":\"analyze\",\"scriptPath\":\"Assets/Foo.cs\",\"pattern\":{\"$param\":\"q\"}}}]");
            Assert.That(SkillsHttpServer.BatchNeedsFreshScriptDomainForTests(paramBatch, JObject.Parse("{\"q\":\"Needle\"}")), Is.False);
            Assert.That(SkillsHttpServer.BatchNeedsFreshScriptDomainForTests(paramBatch, JObject.Parse("{\"q\":\"\"}")), Is.True);

            var refBatch = JArray.Parse("[{\"skill\":\"script\",\"args\":{\"action\":\"analyze\",\"pattern\":{\"$ref\":\"$0.className\"}}}]");
            Assert.That(SkillsHttpServer.BatchNeedsFreshScriptDomainForTests(refBatch), Is.False);

            var soBatch = JArray.Parse("[{\"skill\":\"scriptable_object\",\"args\":{\"action\":\"create\",\"typeName\":\"MyConfig\"}}]");
            Assert.That(SkillsHttpServer.BatchNeedsFreshScriptDomainForTests(soBatch), Is.True);

            var menuBatch = JArray.Parse("[{\"skill\":\"editor\",\"args\":{\"action\":\"execute_menu\",\"menuPath\":\"Tools/Run\"}}]");
            Assert.That(SkillsHttpServer.BatchNeedsFreshScriptDomainForTests(menuBatch), Is.True);
        }

        [Test]
        public void Preflight_CompilingErrorEnvelope_IncludesJobIdAndWaitUrlWhenCompileJobExists()
        {
            string withJobJson = SkillsHttpServer.BuildPendingExternalScriptsError(
                "component", pendingScriptChanges: false, refreshRequested: true, compileJobPending: true, refreshError: null, activeJobId: "ext_job_42");
            var withJob = JObject.Parse(withJobJson);
            Assert.That((string)withJob["errorCode"], Is.EqualTo("COMPILING"));
            Assert.That((string)withJob["retryStrategy"], Is.EqualTo("wait_and_retry"));
            Assert.That((string)withJob["details"]?["jobId"], Is.EqualTo("ext_job_42"));
            Assert.That((string)withJob["details"]?["waitUrl"], Is.EqualTo(AsyncJobService.BuildWaitUrl("ext_job_42")));
            Assert.That((string)withJob["details"]?["suggestion"], Does.Contain("/jobs/ext_job_42"));

            string withoutJobJson = SkillsHttpServer.BuildPendingExternalScriptsError(
                "component", pendingScriptChanges: true, refreshRequested: false, compileJobPending: false, refreshError: "refresh failed", activeJobId: null);
            var withoutJob = JObject.Parse(withoutJobJson);
            Assert.That((withoutJob["details"] as JObject)?.Property("jobId"), Is.Null);
            Assert.That((withoutJob["details"] as JObject)?.Property("waitUrl"), Is.Null);
        }

        [Test]
        public void PendingSequence_OnlyClearsThroughTheCapturedBatch()
        {
            var state = new ExternalScriptWatcherState(8);
            long first = state.Record("Assets/A.cs", 10);

            Assert.That(first, Is.EqualTo(1));
            Assert.That(state.Pending, Is.True);
            Assert.That(state.TryRead(first, out var path), Is.True);
            Assert.That(path, Is.EqualTo("Assets/A.cs"));

            long second = state.Record("Packages/B.asmdef", 20);
            state.ConsumeThrough(first);

            Assert.That(state.Pending, Is.True, "A file event arriving during refresh must stay pending.");
            Assert.That(state.ConsumedSequence, Is.EqualTo(first));
            Assert.That(state.LastDirtyUtcTicks, Is.EqualTo(20));

            state.ConsumeThrough(second);
            Assert.That(state.Pending, Is.False);
        }

        [Test]
        public void EventRing_ReportsOverwrittenEntriesInsteadOfReturningAStalePath()
        {
            var state = new ExternalScriptWatcherState(2);
            state.Record("Assets/One.cs", 1);
            state.Record("Assets/Two.cs", 2);
            state.Record("Assets/Three.cs", 3);

            Assert.That(state.TryRead(1, out _), Is.False);
            Assert.That(state.TryRead(2, out var second), Is.True);
            Assert.That(second, Is.EqualTo("Assets/Two.cs"));
            Assert.That(state.Pending, Is.True);
        }

        [Test]
        public void ConcurrentCallbacks_KeepEverySequenceAndBoundedPaths()
        {
            const int count = 64;
            var state = new ExternalScriptWatcherState(count);
            Parallel.For(0, count, i => state.Record($"Assets/Script{i}.cs", i + 1));

            Assert.That(state.Sequence, Is.EqualTo(count));
            Assert.That(state.Pending, Is.True);
            for (long sequence = 1; sequence <= count; sequence++)
            {
                Assert.That(state.TryRead(sequence, out var path), Is.True);
                Assert.That(path, Does.StartWith("Assets/Script"));
            }
        }

        [TestCase("Assets/Foo.cs", true)]
        [TestCase("Assets/Temp/Foo.cs", true)]
        [TestCase("Packages/com.example/Runtime.asmdef", true)]
        [TestCase("Packages/com.example/Runtime.asmref", true)]
        [TestCase("Assets/Plugins/csc.rsp", true)]
        [TestCase("Assets/Foo.CS", true)]
        [TestCase("Assets/Foo.cs.meta", false)]
        [TestCase("Assets/Readme.txt", false)]
        [TestCase("Packages/manifest.json", false)]
        [TestCase("Assets/.ExplicitPaging/Probe.cs", false)]
        [TestCase("Assets/.git/hooks/Sample.cs", false)]
        [TestCase("Assets/.vs/Project/Scratch.cs", false)]
        [TestCase("Assets/.idea/Scratch.cs", false)]
        [TestCase("Assets/._AppleDouble.cs", false)]
        [TestCase("Packages/com.besty.unity-skills/unity-skills~/Sample.cs", false)]
        [TestCase("Packages/com.besty.unity-skills/unity-skills-eval~/Eval.cs", false)]
        [TestCase("Packages/com.besty.unity-skills/Evaluation~/Probe.cs", false)]
        [TestCase("Packages/com.example/Samples~/Demo/Demo.cs", false)]
        [TestCase("Packages/com.example/Documentation~/Snippet.cs", false)]
        [TestCase("Packages/com.example/obj/Debug/Generated.cs", false)]
        [TestCase("Assets/Plugins/bin/Release/Helper.cs", false)]
        [TestCase("Assets\\Samples~\\Demo\\WinPath.cs", false)]
        public void PathFilter_OnlyAcceptsImportedScriptDomainPaths(string path, bool expected)
        {
            Assert.That(ExternalScriptWatcherState.IsScriptDomainPath(path), Is.EqualTo(expected));
        }

        [Test]
        public void PathFilter_EvaluatesIgnoredSegmentsRelativeToWatchRoot()
        {
            const string root = "/Users/dev/.worktrees/Project/Assets";
            Assert.That(
                ExternalScriptWatcherState.IsScriptDomainPath("/Users/dev/.worktrees/Project/Assets/Temp/Valid.cs", root),
                Is.True);
            Assert.That(
                ExternalScriptWatcherState.IsScriptDomainPath("/Users/dev/.worktrees/Project/Assets/.hidden/Probe.cs", root),
                Is.False);
            Assert.That(
                ExternalScriptWatcherState.IsScriptDomainPath("/Users/dev/.worktrees/Project/Assets/Samples~/Demo.cs", root),
                Is.False);
        }

        [Test]
        public void SilentAccounting_StaysPendingAcrossMultiFileEditsUntilConsumed()
        {
            var state = new ExternalScriptWatcherState(8);
            long startTicks = DateTime.UtcNow.Ticks;
            long first = state.Record("Assets/StagedConsumer.cs", startTicks);
            long second = state.Record("Assets/StagedDep.cs", startTicks + TimeSpan.FromSeconds(5).Ticks);

            Assert.That(state.Pending, Is.True);
            Assert.That(state.Sequence, Is.EqualTo(second));
            Assert.That(state.ConsumedSequence, Is.Zero);

            state.ConsumeThrough(first);
            Assert.That(state.Pending, Is.True);

            state.ConsumeThrough(second);
            Assert.That(state.Pending, Is.False);
        }
    }
}

// Producer:Betsy
