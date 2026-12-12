using System;
using System.Collections.Generic;
using System.IO;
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
