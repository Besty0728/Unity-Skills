using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests
{
    [TestFixture]
    public class BackgroundKeepAliveAndSnapshotTests
    {
        [SetUp]
        public void SetUp()
        {
            EditorBackgroundKeepAlive.ResetForTests();
            EditorBackgroundKeepAlive.SuppressOsCallsForTests = true;
        }

        [TearDown]
        public void TearDown()
        {
            EditorBackgroundKeepAlive.ResetForTests();
        }

        [Test]
        public void AcquireExecutionScope_NestedReferenceCounting_AndRestoresRunInBackground()
        {
            bool runInBackground = false;
            EditorBackgroundKeepAlive.GetRunInBackgroundForTests = () => runInBackground;
            EditorBackgroundKeepAlive.SetRunInBackgroundForTests = v => runInBackground = v;
            EditorBackgroundKeepAlive.Enabled = true;

            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(0));
            Assert.That(EditorBackgroundKeepAlive.IsActiveScope, Is.False);
            Assert.That(runInBackground, Is.False);

            var scope1 = EditorBackgroundKeepAlive.AcquireExecutionScope("job_1");
            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(1));
            Assert.That(EditorBackgroundKeepAlive.IsActiveScope, Is.True);
            Assert.That(runInBackground, Is.True);

            var scope2 = EditorBackgroundKeepAlive.AcquireExecutionScope("job_2");
            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(2));
            Assert.That(runInBackground, Is.True);

            // Double dispose on inner scope must be idempotent and leave outer scope active.
            scope2.Dispose();
            scope2.Dispose();
            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(1));
            Assert.That(EditorBackgroundKeepAlive.IsActiveScope, Is.True);
            Assert.That(runInBackground, Is.True);

            // Disposing outer scope restores runInBackground to false; double dispose is a no-op.
            scope1.Dispose();
            scope1.Dispose();
            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(0));
            Assert.That(EditorBackgroundKeepAlive.IsActiveScope, Is.False);
            Assert.That(runInBackground, Is.False);
        }

        [Test]
        public void AcquireExecutionScope_PreservesPreExistingTrueRunInBackground()
        {
            bool runInBackground = true;
            EditorBackgroundKeepAlive.GetRunInBackgroundForTests = () => runInBackground;
            EditorBackgroundKeepAlive.SetRunInBackgroundForTests = v => runInBackground = v;
            EditorBackgroundKeepAlive.Enabled = true;

            using (EditorBackgroundKeepAlive.AcquireExecutionScope("job_true"))
            {
                Assert.That(runInBackground, Is.True);
                Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(1));
            }

            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(0));
            Assert.That(runInBackground, Is.True);
        }

        [Test]
        public void EnabledToggle_GatesRunInBackgroundOverrideMidScope()
        {
            bool runInBackground = false;
            EditorBackgroundKeepAlive.GetRunInBackgroundForTests = () => runInBackground;
            EditorBackgroundKeepAlive.SetRunInBackgroundForTests = v => runInBackground = v;
            EditorBackgroundKeepAlive.Enabled = false;

            using (EditorBackgroundKeepAlive.AcquireExecutionScope("disabled_scope"))
            {
                Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(1));
                Assert.That(runInBackground, Is.False, "Disabled keep-alive must not override runInBackground.");

                EditorBackgroundKeepAlive.Enabled = true;
                Assert.That(runInBackground, Is.True, "Enabling keep-alive mid-scope must immediately apply override.");

                EditorBackgroundKeepAlive.Enabled = false;
                Assert.That(runInBackground, Is.False, "Disabling keep-alive mid-scope must immediately restore original value.");
            }

            Assert.That(EditorBackgroundKeepAlive.ActiveScopeCount, Is.EqualTo(0));
            Assert.That(runInBackground, Is.False);
        }

        [Test]
        public void EditorMinimized_UsesInjectedValueAndDefaultsToPlatformProbe()
        {
            EditorBackgroundKeepAlive.EditorMinimizedForTests = () => true;
            Assert.That(EditorBackgroundKeepAlive.EditorMinimized, Is.True);
            EditorBackgroundKeepAlive.EditorMinimizedForTests = () => false;
            Assert.That(EditorBackgroundKeepAlive.EditorMinimized, Is.False);
            EditorBackgroundKeepAlive.EditorMinimizedForTests = null;
            Assert.DoesNotThrow(() => { _ = EditorBackgroundKeepAlive.EditorMinimized; });
        }

        [Test]
        public void GetSnapshot_ReusesCachedInstanceWhenStateUnchanged_AndRefreshesOnChange()
        {
            bool runInBackground = false;
            EditorBackgroundKeepAlive.GetRunInBackgroundForTests = () => runInBackground;
            EditorBackgroundKeepAlive.SetRunInBackgroundForTests = v => runInBackground = v;
            EditorBackgroundKeepAlive.Enabled = true;

            var first = EditorBackgroundKeepAlive.GetSnapshot();
            var second = EditorBackgroundKeepAlive.GetSnapshot();
            Assert.That(second, Is.SameAs(first), "Steady-state GetSnapshot should reuse the cached immutable instance.");

            using (EditorBackgroundKeepAlive.AcquireExecutionScope("snapshot_cache_test"))
            {
                var during = EditorBackgroundKeepAlive.GetSnapshot();
                Assert.That(during, Is.Not.SameAs(first));
                Assert.That(during.ActiveScopes, Is.EqualTo(1));
                Assert.That(during.RunInBackground, Is.True);
                Assert.That(EditorBackgroundKeepAlive.GetSnapshot(), Is.SameAs(during));
            }

            var after = EditorBackgroundKeepAlive.GetSnapshot();
            Assert.That(after.ActiveScopes, Is.EqualTo(0));
            Assert.That(after.RunInBackground, Is.False);
            Assert.That(EditorBackgroundKeepAlive.GetSnapshot(), Is.SameAs(after));
        }

        [Test]
        public void GetSnapshot_BackgroundThreadStaleRead_DoesNotOverwriteNewerMainThreadSnapshot()
        {
            int runInBackground = 0;
            int mainThreadId = Thread.CurrentThread.ManagedThreadId;
            int bgEntered = 0;
            using (var bgReading = new ManualResetEventSlim(false))
            using (var releaseBg = new ManualResetEventSlim(false))
            {
                EditorBackgroundKeepAlive.GetRunInBackgroundForTests = () =>
                {
                    if (Thread.CurrentThread.ManagedThreadId != mainThreadId &&
                        Interlocked.Exchange(ref bgEntered, 1) == 0)
                    {
                        bool stale = Volatile.Read(ref runInBackground) != 0;
                        bgReading.Set();
                        releaseBg.Wait(5000);
                        return stale;
                    }
                    return Volatile.Read(ref runInBackground) != 0;
                };
                EditorBackgroundKeepAlive.SetRunInBackgroundForTests = v => Volatile.Write(ref runInBackground, v ? 1 : 0);
                EditorBackgroundKeepAlive.Enabled = true;

                var initial = EditorBackgroundKeepAlive.GetSnapshot();
                Assert.That(initial.ActiveScopes, Is.EqualTo(0));
                Assert.That(initial.RunInBackground, Is.False);

                Task<BackgroundKeepAliveSnapshot> bgTask = Task.Run(() => EditorBackgroundKeepAlive.GetSnapshot());
                try
                {
                    Assert.That(bgReading.Wait(5000), Is.True, "Background snapshot read should have entered the test probe.");

                    using (EditorBackgroundKeepAlive.AcquireExecutionScope("snapshot_race_test"))
                    {
                        var mainFresh = EditorBackgroundKeepAlive.GetSnapshot();
                        Assert.That(mainFresh.ActiveScopes, Is.EqualTo(1));
                        Assert.That(mainFresh.RunInBackground, Is.True);

                        releaseBg.Set();
                        var bgResult = bgTask.GetAwaiter().GetResult();
                        Assert.That(bgResult.RunInBackground, Is.False, "Background task should have observed the pre-scope value.");
                        Assert.That(bgResult, Is.Not.SameAs(mainFresh));

                        var afterRace = EditorBackgroundKeepAlive.GetSnapshot();
                        Assert.That(afterRace, Is.SameAs(mainFresh),
                            "Stale background GetSnapshot read must not overwrite the newer main-thread cached snapshot.");
                    }
                }
                finally
                {
                    releaseBg.Set();
                    bgTask.Wait(5000);
                }
            }
        }

        [Test]
        public void WindowsMainWindowHandleCache_ReusesValidWindowAndRediscoversInvalidHandle()
        {
            var cache = new WindowsMainWindowHandleCache();
            bool firstValid = true;
            int discoveries = 0;
            IntPtr first = new IntPtr(101);
            IntPtr second = new IntPtr(202);
            Func<IntPtr, bool> isValid = handle => handle == second || (handle == first && firstValid);
            Func<IntPtr> discover = () => ++discoveries == 1 ? first : second;

            Assert.That(cache.Resolve(isValid, discover), Is.EqualTo(first));
            Assert.That(cache.Resolve(isValid, discover), Is.EqualTo(first));
            Assert.That(discoveries, Is.EqualTo(1));

            firstValid = false;
            Assert.That(cache.Resolve(isValid, discover), Is.EqualTo(second));
            Assert.That(discoveries, Is.EqualTo(2));
        }

        [Test]
        public void WindowsWakeMessage_PostsOnlyWmNullToResolvedHandle()
        {
            IntPtr postedHandle = IntPtr.Zero;
            uint postedMessage = uint.MaxValue;
            Assert.That(WindowsNullWakeMessage.TryPost(new IntPtr(42), (handle, message) =>
            {
                postedHandle = handle;
                postedMessage = message;
                return true;
            }), Is.True);
            Assert.That(postedHandle, Is.EqualTo(new IntPtr(42)));
            Assert.That(postedMessage, Is.EqualTo(WindowsNullWakeMessage.WmNull));

            bool called = false;
            Assert.That(WindowsNullWakeMessage.TryPost(IntPtr.Zero, (_, __) => { called = true; return true; }), Is.False);
            Assert.That(called, Is.False);
            Assert.That(WindowsNullWakeMessage.TryPost(new IntPtr(42), (_, __) => throw new InvalidOperationException()), Is.False);
        }

        [Test]
        public void WindowsPowerThrottleMaskState_UsesWin11MaskThenWin10FallbackAndReleasesOnlyActivePolicy()
        {
            var win11 = new WindowsPowerThrottleMaskState();
            var win11Attempts = new List<uint>();
            uint win11ReleaseMask = 0;
            uint win11ReleaseControlMask = uint.MaxValue;
            uint win11ReleaseStateMask = uint.MaxValue;
            Assert.That(win11.TryEnable(mask => { win11Attempts.Add(mask); return true; }), Is.True);
            win11.Release((activeMask, controlMask, stateMask) =>
            {
                win11ReleaseMask = activeMask;
                win11ReleaseControlMask = controlMask;
                win11ReleaseStateMask = stateMask;
            });
            Assert.That(win11Attempts, Is.EqualTo(new[] { 0x5u }));
            Assert.That(win11ReleaseMask, Is.EqualTo(0x5u));
            Assert.That(win11ReleaseControlMask, Is.Zero);
            Assert.That(win11ReleaseStateMask, Is.Zero);
            Assert.That(win11.ActiveControlMask, Is.Zero);

            var win10 = new WindowsPowerThrottleMaskState();
            var win10Attempts = new List<uint>();
            uint win10ReleaseMask = 0;
            uint win10ReleaseControlMask = uint.MaxValue;
            Assert.That(win10.TryEnable(mask => { win10Attempts.Add(mask); return mask == 0x1u; }), Is.True);
            win10.Release((activeMask, controlMask, _) =>
            {
                win10ReleaseMask = activeMask;
                win10ReleaseControlMask = controlMask;
            });
            Assert.That(win10Attempts, Is.EqualTo(new[] { 0x5u, 0x1u }));
            Assert.That(win10ReleaseMask, Is.EqualTo(0x1u));
            Assert.That(win10ReleaseControlMask, Is.Zero);

            var unsupported = new WindowsPowerThrottleMaskState();
            var unsupportedAttempts = new List<uint>();
            int unsupportedReleaseCount = 0;
            Func<uint, bool> reject = mask => { unsupportedAttempts.Add(mask); return false; };
            Assert.That(unsupported.TryEnable(reject), Is.False);
            Assert.That(unsupported.TryEnable(reject), Is.False);
            unsupported.Release((_, __, ___) => unsupportedReleaseCount++);
            Assert.That(unsupportedAttempts, Is.EqualTo(new[] { 0x5u, 0x1u }));
            Assert.That(unsupportedReleaseCount, Is.Zero);
            Assert.That(unsupported.ActiveControlMask, Is.Zero);

            var releaseFailure = new WindowsPowerThrottleMaskState();
            Assert.That(releaseFailure.TryEnable(_ => true), Is.True);
            Assert.Throws<InvalidOperationException>(() => releaseFailure.Release((_, __, ___) => throw new InvalidOperationException()));
            Assert.That(releaseFailure.ActiveControlMask, Is.Zero);
        }

        [Test]
        public void HealthSnapshot_SerializesOffMainThread_WithKeepAliveAndLivenessFields()
        {
            bool runInBackground = false;
            EditorBackgroundKeepAlive.GetRunInBackgroundForTests = () => runInBackground;
            EditorBackgroundKeepAlive.SetRunInBackgroundForTests = v => runInBackground = v;
            EditorBackgroundKeepAlive.Enabled = true;

            using (EditorBackgroundKeepAlive.AcquireExecutionScope("health_test"))
            {
                SkillsHttpServer.RefreshHealthSnapshotForTests(full: true);
                var snapshot = SkillsHttpServer.CurrentHealthSnapshotForTests;
                Assert.That(snapshot, Is.Not.Null);

                string json = Task.Run(() => SkillsHttpServer.BuildHealthJsonFromSnapshot(snapshot, live: false)).GetAwaiter().GetResult();
                var body = JObject.Parse(json);

                Assert.That(body["live"]?.Value<bool>(), Is.False);
                Assert.That(body["busy"], Is.Not.Null);
                Assert.That(body["activeJobCount"]?.Type, Is.EqualTo(JTokenType.Integer));
                Assert.That(body["editorFocused"]?.Type, Is.EqualTo(JTokenType.Boolean));

                var ka = body["backgroundKeepAlive"] as JObject;
                Assert.That(ka, Is.Not.Null);
                Assert.That(ka["enabled"]?.Value<bool>(), Is.True);
                Assert.That(ka["osBackend"]?.Value<string>(), Is.EqualTo(EditorBackgroundKeepAlive.OsBackend));
                Assert.That(ka["activeScopes"]?.Value<int>(), Is.EqualTo(1));
                Assert.That(ka["runInBackground"]?.Value<bool>(), Is.True);
                Assert.That(ka["editorFocused"]?.Type, Is.EqualTo(JTokenType.Boolean));
            }
        }

        // Serialization runs inside the writer lock. A reader at exactly that point must see the prior
        // generation, never a temporarily empty dictionary or an index from which the job disappeared.
        private sealed class SnapshotPublicationProbe
        {
            internal bool Observed;
            internal bool Missed;

            public bool Value
            {
                get
                {
                    var read = Task.Run(() => BatchPersistence.GetJobSnapshot("known") != null &&
                        BatchPersistence.ListJobSnapshots(1).Length == 1 && BatchPersistence.ActiveJobCount == 1);
                    Observed = true;
                    Missed |= !read.Wait(2000) || !read.Result;
                    return true;
                }
            }
        }

        [Test]
        public void SavingPublishedJob_NeverExposesPartiallyRebuiltIndex()
        {
            var dir = Path.Combine(Path.GetTempPath(), "UnitySkills_publish_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (BatchPersistence.BeginTestScope(dir))
                {
                    var job = new BatchJobRecord { jobId = "known", status = "running", kind = "test_discovery" };
                    BatchPersistence.UpsertJob(job);
                    var probe = new SnapshotPublicationProbe();
                    job.resultData = new Dictionary<string, object> { ["payload"] = probe };
                    BatchPersistence.Save();
                    Assert.That(probe.Observed, Is.True);
                    Assert.That(probe.Missed, Is.False);
                    BatchPersistence.UpsertJob(new BatchJobRecord { jobId = "KNOWN", status = "completed" });
                    Assert.That(BatchPersistence.GetJobSnapshot(job.jobId).terminal, Is.True);
                    Assert.That(BatchPersistence.ListJobSnapshots(10).Length, Is.EqualTo(1));
                    Assert.That(BatchPersistence.ActiveJobCount, Is.Zero);
                    BatchPersistence.RemoveJob(job.jobId);
                    Assert.That(BatchPersistence.GetJobSnapshot(job.jobId), Is.Null);
                    Assert.That(BatchPersistence.ActiveJobCount, Is.Zero);
                }
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [TestCase("completed")]
        [TestCase("failed")]
        [TestCase("cancelled")]
        public void JobSummary_IsImmutableAndKeepsTerminalEvidence(string status)
        {
            var dir = Path.Combine(Path.GetTempPath(), "UnitySkills_job_summary_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (BatchPersistence.BeginTestScope(dir))
                {
                    var job = new BatchJobRecord { jobId = "proof", status = status, kind = "future_job" };
                    job.resultData["count"] = 3260;
                    job.resultData["tests"] = new[] { "UNBOUNDED_TEST_LIST" };
                    job.resultData["passed"] = false;
                    job.resultData["steps"] = JArray.Parse("[{passed:true},{index:1,passed:false,actual:40,expected:39}]");
                    job.resultData["logWindow"] = JObject.Parse("{complete:false,logs:['UNBOUNDED_LOGS']}");
                    job.resultData["compilation"] = JObject.Parse("{compiled:true,success:false,errors:['err']}");
                    BatchPersistence.UpsertJob(job);
                    job.resultData["count"] = 0;
                    Assert.That(SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs/proof", "?summary=1", out int code, out string json), Is.True);
                    Assert.That(code, Is.EqualTo(200));
                    var snapshot = JObject.Parse(json);
                    var data = snapshot["resultData"];
                    Assert.That((string)snapshot["status"], Is.EqualTo(status));
                    Assert.That((bool)snapshot["terminal"], Is.True);
                    Assert.That((bool)data["summaryOnly"], Is.True);
                    Assert.That((int)data["count"], Is.EqualTo(3260));
                    Assert.That((string)data["detailsUrl"], Does.StartWith("/jobs/proof?summary=0"));
                    Assert.That((bool)data["passed"], Is.False);
                    Assert.That((bool)data["logWindow"]["complete"], Is.False);
                    Assert.That((string)data["compilation"]["errors"][0], Is.EqualTo("err"));
                    Assert.That((int)data["steps"][0]["actual"], Is.EqualTo(40));
                    Assert.That((int)data["steps"][0]["expected"], Is.EqualTo(39));
                    Assert.That(json, Does.Not.Contain("UNBOUNDED"));
                    Assert.That(SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs/proof", null, out _, out var full), Is.True);
                    Assert.That(full, Does.Contain("UNBOUNDED_TEST_LIST").And.Contain("UNBOUNDED_LOGS"));
                }
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [TestCase("pendingScriptChanges", (int)SkillsHttpServer.EditorSignals.PendingScriptChanges)]
        [TestCase("assemblyReloadLocked", (int)SkillsHttpServer.EditorSignals.AssemblyReloadLocked)]
        [TestCase("editorMinimized", (int)SkillsHttpServer.EditorSignals.EditorMinimized)]
        public void HealthSignals_ChangeOnFastRefreshAndOnlyAppearWhenActiveInSummary(string name, int mask)
        {
            var initial = new SkillsHttpServer.HealthSnapshot(new SkillsHttpServer.HealthVitals(), "/tmp/test");
            var signal = (SkillsHttpServer.EditorSignals)mask;
            Assert.That(initial.FastEquals(false, false, 0, false, signal, null), Is.False);
            var active = initial.WithFastVitals(false, false, 0, false, signal, null);
            Assert.That(active.FastEquals(false, false, 0, false, signal, null), Is.True);
            var idle = active.WithFastVitals(false, false, 0, false, SkillsHttpServer.EditorSignals.None, null);
            foreach (var snap in new[] { active, idle })
            {
                var full = JObject.Parse(Task.Run(() =>
                    SkillsHttpServer.BuildHealthJsonFromSnapshot(snap, false)).GetAwaiter().GetResult());
                var compact = JObject.Parse(Task.Run(() =>
                    SkillsHttpServer.BuildHealthSummaryFromSnapshot(snap, false)).GetAwaiter().GetResult());
                foreach (var key in new[] { "pendingScriptChanges", "assemblyReloadLocked", "editorMinimized" })
                {
                    bool expected = snap == active && key == name;
                    Assert.That(full[key]?.Value<bool>(), Is.EqualTo(expected), key);
                    Assert.That(compact[key]?.Value<bool>(), Is.EqualTo(expected ? true : (bool?)null), key);
                }
            }
        }

        [Test]
        public void CompileWake_TracksOnlyUnfinishedCompileJobsAcrossSnapshotUpdates()
        {
            var dir = Path.Combine(Path.GetTempPath(), "UnitySkills_compile_wake_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (BatchPersistence.BeginTestScope(dir))
                {
                    BatchPersistence.UpsertJob(new BatchJobRecord { jobId = "other", status = "running", kind = "test" });
                    Assert.That(BatchPersistence.HasActiveCompileJobs, Is.False);
                    Assert.That(BatchPersistence.ActiveCompileJobId, Is.Null);
                    var compile = new BatchJobRecord { jobId = "c", status = "waiting_domain_reload", kind = "compile", updatedAt = 10 };
                    compile.metadata["assemblyReloadLocked"] = true;
                    BatchPersistence.UpsertJob(compile);
                    Assert.That(BatchPersistence.ActiveCompileJobId, Is.EqualTo("c"));
                    compile.metadata["assemblyReloadLocked"] = false;
                    Assert.That(SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs/c", "?summary=1", out _, out var locked), Is.True);
                    Assert.That((bool)JObject.Parse(locked)["assemblyReloadLocked"], Is.True);
                    BatchPersistence.UpsertJob(compile);
                    Assert.That(SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs/c", null, out _, out var unlocked), Is.True);
                    Assert.That(JObject.Parse(unlocked)["assemblyReloadLocked"], Is.Null);
                    Assert.That(Task.Run(() => BatchPersistence.HasActiveCompileJobs).GetAwaiter().GetResult(), Is.True);
                    BatchPersistence.UpsertJob(new BatchJobRecord { jobId = "c2", status = "running", kind = "compile", updatedAt = 20 });
                    compile.status = "failed";
                    BatchPersistence.UpsertJob(compile);
                    Assert.That(BatchPersistence.HasActiveCompileJobs, Is.True);
                    Assert.That(BatchPersistence.ActiveCompileJobId, Is.EqualTo("c2"));
                    BatchPersistence.RemoveJob("c2");
                    Assert.That(BatchPersistence.HasActiveCompileJobs, Is.False);
                    Assert.That(BatchPersistence.ActiveCompileJobId, Is.Null);
                    Assert.That(BatchPersistence.ActiveJobCount, Is.EqualTo(1));
                }
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void CompactHealth_PreservesIdentityPolicyAndLivenessOffThread()
        {
            SkillsHttpServer.RefreshHealthSnapshotForTests(full: true);
            var snapshot = SkillsHttpServer.CurrentHealthSnapshotForTests;
            var baseline = JObject.Parse(SkillsHttpServer.BuildHealthJsonFromSnapshot(snapshot, live: false));
            var compact = JObject.Parse(Task.Run(() =>
                SkillsHttpServer.BuildHealthSummaryFromSnapshot(snapshot, live: false)).GetAwaiter().GetResult());
            foreach (var key in new[] { "status", "service", "version", "unityVersion", "instanceId", "projectName",
                "port", "serverRunning", "currentMode", "panelApprovalRequired", "dryRunPolicy", "surfaceProfile",
                "surfaceProfileHint", "tokenLevel", "summaryAutoTruncate", "summaryPageSize", "compilation",
                "workflowRecoveryMode", "busy", "activeJobCount", "editorFocused", "live" })
            {
                Assert.That(compact.Property(key), Is.Not.Null, key);
                Assert.That(JToken.DeepEquals(compact[key], baseline[key]), Is.True, key);
            }
            Assert.That(compact.Property("activeDesignDocs") != null, Is.EqualTo(baseline.Property("activeDesignDocs") != null),
                "Compact health must match full health's omission contract for empty activeDesignDocs.");
            if (baseline["activeDesignDocs"] != null)
                Assert.That(JToken.DeepEquals(compact["activeDesignDocs"], baseline["activeDesignDocs"]), Is.True);
            Assert.That((bool)compact["summaryOnly"], Is.True);
            Assert.That(compact["packageRoot"], Is.Null);
            Assert.That(compact["mainThreadIdleMs"], Is.Not.Null);
            Assert.That(baseline["summaryOnly"], Is.Null);
            Assert.That(baseline["unityCli"], Is.Not.Null);
            bool cliBound = baseline["unityCli"]?["bound"]?.Value<bool>() == true;
            Assert.That(compact.Property("unityCli") != null, Is.EqualTo(cliBound));
        }

        [Test]
        public void CompactHealth_SurfacesBoundCliPendingAllowlistAndActiveDesignDocsConditionally()
        {
            var vitals = new SkillsHttpServer.HealthVitals
            {
                UnityVersion = "6000.3.9f1",
                InstanceId = "Test_1234",
                ProjectName = "TestProj",
                CurrentMode = "approval",
                PanelApprovalRequired = true,
                DryRunPolicy = "highRisk",
                SurfaceProfile = "full",
                PendingCount = 2,
                AllowlistCount = 3,
                TokenLevel = "maximum",
                SummaryPageSize = 20,
                EditorFocused = false,
                ActiveDesignDocs = new[]
                {
                    new AdvisoryRouter.ActiveDesignDoc { Id = "input-system", Doc = "skills/inputsystem-design/MODULE.md" }
                },
                UnityCli = new UnityCliService.CliHealthSummary
                {
                    bound = true,
                    cliVersion = "1.0.0",
                    pipelineInstalled = true,
                    features = new UnityCliService.CliFeatures { assetsInspect = true }
                }
            };
            var snap = new SkillsHttpServer.HealthSnapshot(vitals, "/tmp/test");
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                PackagesLockJson = @"{ ""dependencies"": { ""com.unity.netcode.gameobjects"": { ""version"": ""2.13.3"" } } }",
                DocExistsPredicate = _ => true
            }))
            {
                var compact = JObject.Parse(SkillsHttpServer.BuildHealthSummaryFromSnapshot(snap, live: false));
                Assert.That((int)compact["pendingCount"], Is.EqualTo(2));
                Assert.That((int)compact["allowlistCount"], Is.EqualTo(3));
                Assert.That((bool)compact["editorFocused"], Is.False);
                Assert.That((string)compact["activeDesignDocs"]?[0]?["id"], Is.EqualTo("netcode-design"));
                Assert.That((bool)compact["unityCli"]?["bound"], Is.True);
                Assert.That((bool)compact["unityCli"]?["features"]?["assetsInspect"], Is.True);
            }

            vitals.PendingCount = 0;
            vitals.AllowlistCount = 0;
            vitals.UnityCli = new UnityCliService.CliHealthSummary { bound = false };
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput { DocExistsPredicate = _ => true }))
            {
                var idle = JObject.Parse(SkillsHttpServer.BuildHealthSummaryFromSnapshot(
                    new SkillsHttpServer.HealthSnapshot(vitals, "/tmp/test"), live: false));
                Assert.That(idle.Property("pendingCount"), Is.Null);
                Assert.That(idle.Property("allowlistCount"), Is.Null);
                Assert.That(idle.Property("activeDesignDocs"), Is.Null);
                Assert.That(idle.Property("unityCli"), Is.Null);
            }
        }

        [TestCase(0, false)]
        [TestCase(43, true)]
        public void PlayCaptureSummary_PreservesObservedFrameCount(int frames, bool healthy)
        {
            var job = new BatchJobRecord { jobId = "capture", kind = "play_capture", status = "completed" };
            job.resultData["observedFrames"] = frames;
            job.resultData["healthy"] = healthy;
            if (!healthy) job.resultData["healthReason"] = "No frames advanced.";
            var summary = JObject.Parse(ImmutableJobSnapshot.FromRecord(job).summaryDataJson);
            Assert.That((int)summary["observedFrames"], Is.EqualTo(frames));
            Assert.That((bool)summary["healthy"], Is.EqualTo(healthy));
            Assert.That((string)summary["healthReason"], Is.EqualTo(healthy ? null : "No frames advanced."));
        }

        [Test]
        public void JobSummary_PreservesAllAsyncJobKindsAndNeverStarvesTopLevelErrors()
        {
            // 1. Test runner job (status="completed" even with failing tests)
            var testJob = new BatchJobRecord { jobId = "t1", kind = "test", status = "completed" };
            testJob.resultData["totalTests"] = 10;
            testJob.resultData["passedTests"] = 8;
            testJob.resultData["failedTests"] = 2;
            testJob.resultData["skippedTests"] = 0;
            testJob.resultData["failedTestNames"] = new[] { "Suite.FailA", "Suite.FailB" };
            testJob.resultData["failedTestDetails"] = new[] { new { name = "Suite.FailA", message = "Expected 1" } };
            var testSum = JobResultSummary.Capture(testJob);
            Assert.That((int)testSum["totalTests"], Is.EqualTo(10));
            Assert.That((int)testSum["failedTests"], Is.EqualTo(2));
            Assert.That((string)testSum["failedTestNames"]?[0], Is.EqualTo("Suite.FailA"));
            Assert.That((string)testSum["failedTestDetails"]?[0]?["message"], Is.EqualTo("Expected 1"));

            // 2. Scenario wait_condition timeout + filmstrip + starvation guard
            var scenJob = new BatchJobRecord { jobId = "s1", kind = "run_scenario", status = "failed" };
            scenJob.resultData["passed"] = false;
            scenJob.resultData["error"] = "Timed out waiting for condition";
            scenJob.resultData["cleanupError"] = "Scene restore warning";
            scenJob.resultData["lastConditionActual"] = new JObject { ["hp"] = 5 };
            scenJob.resultData["filmstrip"] = new JArray(new JObject { ["frame"] = 1, ["path"] = "f1.png" });
            var bigSteps = new JArray();
            for (int i = 0; i < 6; i++)
            {
                var step = new JObject { ["index"] = i, ["passed"] = false };
                for (int k = 0; k < 30; k++) step["k" + k] = k;
                bigSteps.Add(step);
            }
            scenJob.resultData["steps"] = bigSteps;
            var scenSum = JobResultSummary.Capture(scenJob);
            Assert.That((string)scenSum["error"], Is.EqualTo("Timed out waiting for condition"));
            Assert.That((string)scenSum["cleanupError"], Is.EqualTo("Scene restore warning"));
            Assert.That((int)scenSum["lastConditionActual"]?["hp"], Is.EqualTo(5));
            Assert.That((string)scenSum["filmstrip"]?[0]?["path"], Is.EqualTo("f1.png"));
            Assert.That((bool)scenSum["truncated"], Is.True);

            // 3. Component invoke returnValue + exception + unknown field tracking
            var invJob = new BatchJobRecord { jobId = "c1", kind = "component_invoke", status = "failed" };
            invJob.resultData["returnValue"] = 42;
            invJob.resultData["signature"] = "Int32 Foo()";
            invJob.resultData["exception"] = new JObject { ["type"] = "InvalidOperationException", ["message"] = "boom" };
            invJob.resultData["customFuturePayload"] = new[] { 1, 2, 3 };
            var invSum = JobResultSummary.Capture(invJob);
            Assert.That((int)invSum["returnValue"], Is.EqualTo(42));
            Assert.That((string)invSum["signature"], Is.EqualTo("Int32 Foo()"));
            Assert.That((string)invSum["exception"]?["type"], Is.EqualTo("InvalidOperationException"));
            Assert.That((bool)invSum["truncated"], Is.True);
            Assert.That(invSum["omittedFields"]?.Values<string>(), Contains.Item("customFuturePayload"));
        }

        [Test]
        public void ScenarioSummary_PreservesStepsAndFullEvidenceAndNeverHidesFailures()
        {
            var dir = Path.Combine(Path.GetTempPath(), "UnitySkills_scenario_summary_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (BatchPersistence.BeginTestScope(dir))
                {
                    var job = new BatchJobRecord { jobId = "proof", kind = "run_scenario", status = "completed" };
                    job.resultData["passed"] = true;
                    job.resultData["steps"] = JArray.Parse("[{index:0,kind:'assert',passed:true,actual:40,expected:40,tolerance:0}]");
                    job.resultData["logWindow"] = JObject.Parse("{complete:true,dropped:0,hasMore:false,logs:[{type:'Log',message:'info'}]}");
                    job.resultData["failureLogWindow"] = JObject.Parse("{complete:true,dropped:0,hasMore:false,logs:[]}");
                    BatchPersistence.UpsertJob(job);
                    Assert.That(SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs/proof", null, out _, out var full), Is.True);
                    Assert.That(SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs/proof", "?summary=scenario", out _, out var raw), Is.True);
                    var data = JObject.Parse(raw)["resultData"];
                    var expected = JObject.Parse(full)["resultData"];
                    Assert.That(JToken.DeepEquals(data["steps"], expected["steps"]), Is.True);
                    Assert.That((bool)data["logWindow"]["complete"], Is.True);
                    Assert.That((int)data["logWindow"]["omittedLogCount"], Is.EqualTo(1));
                    Assert.That(data["logWindow"]["logs"], Is.Null);
                    Assert.That((string)data["detailsUrl"], Does.StartWith("/jobs/proof?summary=0"));
                    Assert.That(SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs/proof", "?summary=0", out _, out var again), Is.True);
                    Assert.That(again, Is.EqualTo(full));

                    var query = new Dictionary<string, string> { ["summary"] = "scenario" };
                    foreach (var path in new[] { "logWindow.complete", "logWindow.hasMore", "logWindow.dropped",
                        "logWindow.logs[0].type", "failureLogWindow.complete", "steps[0].passed", "passed" })
                    {
                        var snapshot = JObject.Parse(full);
                        var token = snapshot["resultData"].SelectToken(path);
                        if (token.Type == JTokenType.Boolean) token.Replace(!(bool)token);
                        else if (token.Type == JTokenType.Integer) token.Replace(1);
                        else token.Replace("Warning");
                        string changed = snapshot.ToString();
                        Assert.That(SkillsHttpServer.ProjectScenarioEvidence(changed, query, "run_scenario", "completed"),
                            Is.EqualTo(changed), path);
                    }
                    foreach (string key in new[] { "interrupted", "executionUncertain", "cancelled", "cleanupError", "warnings" })
                    {
                        var snapshot = JObject.Parse(full);
                        snapshot["resultData"][key] = true;
                        string changed = snapshot.ToString();
                        Assert.That(SkillsHttpServer.ProjectScenarioEvidence(changed, query, "run_scenario", "completed"),
                            Is.EqualTo(changed), key);
                    }
                    Assert.That(SkillsHttpServer.ProjectScenarioEvidence(full, query, "run_scenario", "failed"), Is.EqualTo(full));
                    Assert.That(SkillsHttpServer.ProjectScenarioEvidence(full, query, "test_discovery", "completed"), Is.EqualTo(full));
                }
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void JobSummary_LimitsDiagnosticsAndRetainsFailedVerdict()
        {
            var job = new BatchJobRecord { jobId = "bounded", kind = "script", status = "failed" };
            job.resultData["compilation"] = new JObject
            {
                ["errors"] = new JArray(new string('x', 10000), "2", "3", "4", "5", "6"),
                ["success"] = false
            };
            var summary = JobResultSummary.Capture(job);
            Assert.That((bool)summary["truncated"], Is.True);
            Assert.That((bool)summary["compilation"]["success"], Is.False);
            Assert.That(summary.ToString().Length, Is.LessThan(1024));
        }

        [Test]
        public void JobSummary_NoiseCannotHideFailedStepOrCoverage()
        {
            var job = new BatchJobRecord { jobId = "failed_step", status = "failed" };
            var noise = new JObject();
            for (int i = 0; i < 200; i++) noise["n" + i] = i;
            job.resultData["diagnostics"] = noise;
            job.resultData["failureLogWindow"] = new JObject { ["logs"] = new JArray(noise), ["complete"] = false };
            job.resultData["steps"] = JArray.Parse("[{index:2,passed:false,actual:12,expected:3}]");
            var summary = JobResultSummary.Capture(job);
            Assert.That((bool)summary["truncated"], Is.True);
            Assert.That((bool)summary["failureLogWindow"]["complete"], Is.False);
            Assert.That((int)summary["steps"][0]["actual"], Is.EqualTo(12));
            Assert.That((int)summary["steps"][0]["expected"], Is.EqualTo(3));
        }

        [Test]
        public void EvictedJob_IsAbsentFromBothSnapshotViews()
        {
            var dir = Path.Combine(Path.GetTempPath(), "UnitySkills_evicted_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (BatchPersistence.BeginTestScope(dir))
                {
                    for (int i = 0; i <= 100; i++)
                        BatchPersistence.UpsertJob(new BatchJobRecord
                        {
                            jobId = "job_" + i, updatedAt = i, status = i == 0 ? "running" : "completed"
                        });
                    Assert.That(BatchPersistence.GetJobSnapshot("job_0"), Is.Null);
                    Assert.That(BatchPersistence.GetJobSnapshot("JOB_100").terminal, Is.True);
                    Assert.That(BatchPersistence.ListJobSnapshots(101).Length, Is.EqualTo(100));
                    Assert.That(BatchPersistence.ActiveJobCount, Is.Zero);
                }
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void BatchPersistence_ImmutableSnapshot_SupportsConcurrentReadsAndWaitWakeup()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "UnitySkills_BgTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                using (BatchPersistence.BeginTestScope(tempDir))
                {
                    BatchPersistence.EnsureLoaded();
                    Assert.That(BatchPersistence.HasSnapshot, Is.True);

                    string jobId = "snap_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    var record = new BatchJobRecord
                    {
                        jobId = jobId,
                        kind = "compile",
                        status = "running",
                        progress = 25,
                        currentStage = "compiling",
                        progressStage = "compiling",
                        startedAt = now,
                        updatedAt = now,
                        warnings = new List<string> { "w1" },
                        logs = new List<BatchJobLogEntry>
                        {
                            new BatchJobLogEntry { timestamp = now, level = "info", stage = "compiling", message = "step1", code = "c1" }
                        },
                        progressEvents = new List<BatchJobProgressEvent>
                        {
                            new BatchJobProgressEvent { timestamp = now, progress = 25, stage = "compiling", description = "running" }
                        },
                        resultData = new Dictionary<string, object> { ["ok"] = false }
                    };

                    BatchPersistence.UpsertJob(record);

                    long versionBefore = BatchPersistence.SnapshotVersion;
                    var bgSnapshot = Task.Run(() => BatchPersistence.GetJobSnapshot(jobId)).GetAwaiter().GetResult();
                    Assert.That(bgSnapshot, Is.Not.Null);
                    Assert.That(bgSnapshot.terminal, Is.False);
                    Assert.That(bgSnapshot.logs.Length, Is.EqualTo(1));
                    Assert.That(bgSnapshot.warnings.Length, Is.EqualTo(1));
                    Assert.That(BatchPersistence.ActiveJobCount, Is.EqualTo(1));

                    // Mutating the source mutable collections without UpsertJob must not mutate the published snapshot.
                    record.logs.Add(new BatchJobLogEntry { timestamp = now + 1, level = "info", stage = "done", message = "mutated", code = "c2" });
                    record.warnings.Add("w2");
                    Assert.That(bgSnapshot.logs.Length, Is.EqualTo(1));
                    Assert.That(bgSnapshot.warnings.Length, Is.EqualTo(1));

                    // Background waiter must wake promptly when UpsertJob publishes a terminal update.
                    var waitTask = Task.Run(() => BatchPersistence.WaitSnapshotChange(versionBefore, 5000));

                    record.status = "completed";
                    record.progress = 100;
                    record.updatedAt = now + 2;
                    record.resultData = new Dictionary<string, object> { ["ok"] = true };
                    BatchPersistence.UpsertJob(record);

                    bool woke = waitTask.GetAwaiter().GetResult();
                    Assert.That(woke, Is.True, "WaitSnapshotChange should wake immediately when a job snapshot updates.");
                    Assert.That(BatchPersistence.ActiveJobCount, Is.EqualTo(0));

                    var terminalReads = Task.Run(() =>
                    {
                        bool listOk = SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs", "?limit=10", out int listCode, out string listJson);
                        bool detailOk = SkillsHttpServer.TryBuildJobsSnapshotResponse($"/jobs/{jobId}", null, out int detailCode, out string detailJson);
                        bool logsOk = SkillsHttpServer.TryBuildJobsSnapshotResponse($"/jobs/{jobId}/logs", "?limit=10", out int logsCode, out string logsJson);
                        bool progOk = SkillsHttpServer.TryBuildJobsSnapshotResponse($"/jobs/{jobId}/progress", "?offset=0", out int progCode, out string progJson);
                        bool missingOk = SkillsHttpServer.TryBuildJobsSnapshotResponse("/jobs/nonexistent", null, out int missingCode, out _);
                        return (listOk, listCode, listJson, detailOk, detailCode, detailJson, logsOk, logsCode, logsJson, progOk, progCode, progJson, missingOk, missingCode);
                    }).GetAwaiter().GetResult();

                    Assert.That(terminalReads.listOk, Is.True);
                    Assert.That(terminalReads.listCode, Is.EqualTo(200));
                    Assert.That(JObject.Parse(terminalReads.listJson)["count"]?.Value<int>(), Is.EqualTo(1));

                    Assert.That(terminalReads.detailOk, Is.True);
                    Assert.That(terminalReads.detailCode, Is.EqualTo(200));
                    var detail = JObject.Parse(terminalReads.detailJson);
                    Assert.That(detail["terminal"]?.Value<bool>(), Is.True);
                    Assert.That(detail["resultData"]?["ok"]?.Value<bool>(), Is.True);

                    Assert.That(terminalReads.logsOk, Is.True);
                    Assert.That(terminalReads.logsCode, Is.EqualTo(200));
                    Assert.That(JObject.Parse(terminalReads.logsJson)["totalCount"]?.Value<int>(), Is.EqualTo(2));

                    Assert.That(terminalReads.progOk, Is.True);
                    Assert.That(terminalReads.progCode, Is.EqualTo(200));
                    Assert.That(JObject.Parse(terminalReads.progJson)["terminal"]?.Value<bool>(), Is.True);

                    Assert.That(terminalReads.missingOk, Is.True);
                    Assert.That(terminalReads.missingCode, Is.EqualTo(404));
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}

// Producer:Betsy
