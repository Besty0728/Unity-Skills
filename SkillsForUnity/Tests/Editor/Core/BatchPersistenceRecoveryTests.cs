using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnitySkills.Internal;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// batch_state.json is swapped in whole, keeps its previous generation as .bak, and a load of an unreadable file falls
    /// back to that generation instead of silently starting with no jobs. Every test runs on a scratch directory through
    /// BatchPersistence.BeginTestScope, so the editor's real job table is never touched.
    /// </summary>
    [TestFixture]
    public class BatchPersistenceRecoveryTests
    {
        private string _dir;
        private IDisposable _scope;

        private string StatePath => Path.Combine(_dir, "batch_state.json");

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "UnitySkillsBatchState_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _scope = BatchPersistence.BeginTestScope(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            ImportWorkerGate.OverrideForTests = null;
            _scope?.Dispose();
            try { Directory.Delete(_dir, true); } catch { /* best effort */ }
        }

        private static BatchJobRecord Job(string id, string status) => new BatchJobRecord
        {
            jobId = id,
            kind = "recovery_probe",
            status = status,
            currentStage = status,
            startedAt = 1,
            updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };

        [Test]
        public void Save_SwapsTheWholeDocumentAndKeepsThePreviousGeneration()
        {
            BatchPersistence.UpsertJob(Job("first", "completed"));
            BatchPersistence.Save();
            BatchPersistence.UpsertJob(Job("second", "completed"));
            BatchPersistence.Save();

            Assert.IsFalse(File.Exists(StatePath + LibraryStateFile.TempSuffix));
            Assert.AreEqual(2, JObject.Parse(File.ReadAllText(StatePath))["jobs"].Count());
            Assert.AreEqual(1, JObject.Parse(File.ReadAllText(StatePath + ".bak"))["jobs"].Count());
        }

        [Test]
        public void Load_TruncatedState_RestoresThePreviousGenerationAndFailsItsUnfinishedJobs()
        {
            BatchPersistence.UpsertJob(Job("done", "completed"));
            BatchPersistence.UpsertJob(Job("unfinished", "running"));
            BatchPersistence.Save();
            BatchPersistence.UpsertJob(Job("newest", "completed"));
            BatchPersistence.Save();
            string current = File.ReadAllText(StatePath);
            string damaged = current.Substring(0, current.Length / 2);
            File.WriteAllText(StatePath, damaged);

            BatchPersistence.ReloadForTests();

            Assert.AreEqual("completed", BatchPersistence.GetJob("done")?.status, "Finished jobs keep their results.");
            var unfinished = BatchPersistence.GetJob("unfinished");
            Assert.AreEqual("failed", unfinished?.status, "A job restored from an older generation is not resumed.");
            StringAssert.Contains("previous generation", unfinished.error);
            Assert.IsNull(BatchPersistence.GetJob("newest"), "Only the previous generation was readable.");
            Assert.AreEqual(damaged, File.ReadAllText(StatePath + ".corrupt"), "The unreadable bytes are kept for diagnosis.");
            Assert.AreEqual(2, JObject.Parse(File.ReadAllText(StatePath))["jobs"].Count(), "The restored generation is written back at once.");
            Assert.AreEqual(2, JObject.Parse(File.ReadAllText(StatePath + ".bak"))["jobs"].Count(),
                "The damaged file must not be rotated into the backup slot.");
        }

        [Test]
        public void Load_EmptyState_IsDamageNotAnEmptyJobTable()
        {
            BatchPersistence.UpsertJob(Job("kept", "completed"));
            BatchPersistence.Save();
            BatchPersistence.Save();
            File.WriteAllText(StatePath, string.Empty);

            BatchPersistence.ReloadForTests();

            Assert.AreEqual("completed", BatchPersistence.GetJob("kept")?.status);
        }

        [Test]
        public void Load_UnreadableStateWithoutBackup_StartsEmptyAndKeepsTheBytes()
        {
            const string damaged = "{\"jobs\":[{\"jobId\":\"x\",";
            File.WriteAllText(StatePath, damaged);

            BatchPersistence.ReloadForTests();

            Assert.AreEqual(0, BatchPersistence.ListJobs(10).Length);
            Assert.AreEqual(damaged, File.ReadAllText(StatePath + ".corrupt"));
        }

        [Test]
        public void Load_KillBetweenTheSwapRenames_UsesTheCompleteTempGeneration()
        {
            BatchPersistence.UpsertJob(Job("in-flight", "completed"));
            BatchPersistence.Save();
            // The current name is gone and the next generation sits, complete, under the temp name.
            File.Move(StatePath, StatePath + LibraryStateFile.TempSuffix);

            BatchPersistence.ReloadForTests();

            Assert.AreEqual("completed", BatchPersistence.GetJob("in-flight")?.status);
        }

        [Test]
        public void ImportWorker_NeverReadsOrWritesTheEditorsJobTable()
        {
            BatchPersistence.UpsertJob(Job("editor-job", "completed"));
            BatchPersistence.Save();
            string before = File.ReadAllText(StatePath);

            ImportWorkerGate.OverrideForTests = true;
            BatchPersistence.ReloadForTests();
            Assert.IsFalse(BatchPersistence.HasUnflushedChangesForTests);
            Assert.IsNull(BatchPersistence.GetJob("editor-job"), "A worker starts with an empty table instead of parsing the editor's file.");
            BatchPersistence.UpsertJob(Job("worker-job", "completed"));
            BatchPersistence.Save();

            Assert.AreEqual(before, File.ReadAllText(StatePath));
            Assert.IsFalse(File.Exists(StatePath + LibraryStateFile.TempSuffix));
        }

        private static JObject BuildLogWindow(int count, string type, int messageLen, int stackLen)
        {
            var logs = new JArray();
            for (int i = 0; i < count; i++)
            {
                logs.Add(new JObject
                {
                    ["seq"] = i + 1,
                    ["type"] = type,
                    ["message"] = new string('m', messageLen),
                    ["stackTrace"] = new string('s', stackLen),
                });
            }
            return new JObject
            {
                ["complete"] = true,
                ["hasMore"] = false,
                ["dropped"] = 0,
                ["logs"] = logs,
                ["snapshotSeq"] = 999L,
            };
        }

        [Test]
        public void Save_StreamsIndentedJson_PreservesLiveSnapshot_AndBoundsPersistedLogWindows()
        {
            int fullCount = BatchPersistence.MaxPersistedLogWindowEntries + 15;
            int fullMsgLen = BatchPersistence.MaxPersistedLogMessageChars + 200;
            int fullStackLen = BatchPersistence.MaxPersistedLogStackTraceChars + 400;

            var job = Job("log-heavy", "completed");
            job.kind = "run_scenario";
            job.resultData["passed"] = true;
            job.resultData["steps"] = new JArray { new JObject { ["passed"] = true } };
            job.resultData["logWindow"] = BuildLogWindow(fullCount, "Log", fullMsgLen, fullStackLen);
            job.resultData["failureLogWindow"] = BuildLogWindow(fullCount, "Error", fullMsgLen, fullStackLen);
            BatchPersistence.UpsertJob(job);
            BatchPersistence.Save();

            string persistedText = File.ReadAllText(StatePath);
            Assert.IsTrue(persistedText.Contains("\n  "), "Persisted batch state should remain human-readable indented JSON.");

            // Live snapshot and in-memory record remain 100% untruncated after UpsertJob and Save.
            var liveSnap = BatchPersistence.GetJobSnapshot("log-heavy");
            Assert.IsNotNull(liveSnap);
            var liveData = JObject.Parse(liveSnap.resultDataJson);
            foreach (string key in new[] { "logWindow", "failureLogWindow" })
            {
                var liveWindow = (JObject)liveData[key];
                Assert.IsNull(liveWindow["persistedTruncated"], $"Live snapshot {key} must not be marked truncated.");
                var liveLogs = (JArray)liveWindow["logs"];
                Assert.AreEqual(fullCount, liveLogs.Count, $"Live snapshot {key} must keep all entries.");
                Assert.AreEqual(1, liveLogs[0].Value<int>("seq"));
                Assert.AreEqual(fullMsgLen, liveLogs[0].Value<string>("message").Length);
                Assert.AreEqual(fullStackLen, liveLogs[0].Value<string>("stackTrace").Length);
            }

            // Persisted file on disk and reloaded state bound both logWindow and failureLogWindow.
            var diskJob = JObject.Parse(persistedText)["jobs"][0];
            foreach (string key in new[] { "logWindow", "failureLogWindow" })
            {
                var diskWindow = (JObject)diskJob["resultData"][key];
                Assert.IsTrue(diskWindow.Value<bool>("persistedTruncated"), $"Persisted {key} should record truncation.");
                var kept = (JArray)diskWindow["logs"];
                Assert.AreEqual(BatchPersistence.MaxPersistedLogWindowEntries, kept.Count);
                Assert.AreEqual(fullCount, kept[kept.Count - 1].Value<int>("seq"));
                Assert.AreEqual(BatchPersistence.MaxPersistedLogMessageChars, kept[0].Value<string>("message").Length);
                Assert.AreEqual(BatchPersistence.MaxPersistedLogStackTraceChars, kept[0].Value<string>("stackTrace").Length);
            }

            BatchPersistence.ReloadForTests();
            Assert.IsFalse(BatchPersistence.HasUnflushedChangesForTests, "Clean load of already-bounded state must not mark dirty.");
            var reloaded = BatchPersistence.GetJob("log-heavy");
            Assert.IsNotNull(reloaded);
            foreach (string key in new[] { "logWindow", "failureLogWindow" })
            {
                var window = (JObject)reloaded.resultData[key];
                Assert.IsTrue(window.Value<bool>("persistedTruncated"));
                var kept = (JArray)window["logs"];
                Assert.AreEqual(BatchPersistence.MaxPersistedLogWindowEntries, kept.Count);
                Assert.AreEqual(fullCount, kept[kept.Count - 1].Value<int>("seq"));
                Assert.AreEqual(BatchPersistence.MaxPersistedLogMessageChars, kept[0].Value<string>("message").Length);
                Assert.AreEqual(BatchPersistence.MaxPersistedLogStackTraceChars, kept[0].Value<string>("stackTrace").Length);
            }
        }

        [Test]
        public void ProjectScenarioEvidence_UsesFullUntruncatedLiveSnapshotCount()
        {
            int fullCount = BatchPersistence.MaxPersistedLogWindowEntries + 12;
            var job = Job("scenario-live", "completed");
            job.kind = "run_scenario";
            job.resultData["passed"] = true;
            job.resultData["steps"] = new JArray { new JObject { ["passed"] = true } };
            job.resultData["logWindow"] = BuildLogWindow(fullCount, "Log", 32, 0);
            job.resultData["failureLogWindow"] = BuildLogWindow(0, "Error", 0, 0);
            BatchPersistence.UpsertJob(job);
            BatchPersistence.Save();

            Assert.IsTrue(SkillsHttpServer.TryBuildJobsSnapshotResponse(
                "/jobs/scenario-live", "summary=scenario", out int statusCode, out string json));
            Assert.AreEqual(200, statusCode);
            var payload = JObject.Parse(json);
            Assert.AreEqual(fullCount, payload["resultData"]["logWindow"].Value<int>("omittedLogCount"));
        }

        [Test]
        public void Load_OversizedLegacyState_CompactsAndMarksDirtyOnlyWhenModified()
        {
            int fullCount = BatchPersistence.MaxPersistedLogWindowEntries + 10;
            var legacy = new JObject
            {
                ["previews"] = new JArray(),
                ["reports"] = new JArray(),
                ["jobs"] = new JArray
                {
                    new JObject
                    {
                        ["jobId"] = "legacy-1",
                        ["kind"] = "run_scenario",
                        ["status"] = "completed",
                        ["currentStage"] = "completed",
                        ["startedAt"] = 1,
                        ["updatedAt"] = 2,
                        ["resultData"] = new JObject
                        {
                            ["logWindow"] = BuildLogWindow(fullCount, "Log", BatchPersistence.MaxPersistedLogMessageChars + 50, 16),
                            ["failureLogWindow"] = BuildLogWindow(fullCount, "Error", 16, BatchPersistence.MaxPersistedLogStackTraceChars + 50),
                        }
                    }
                }
            };
            File.WriteAllText(StatePath, legacy.ToString());

            BatchPersistence.ReloadForTests();
            Assert.IsTrue(BatchPersistence.HasUnflushedChangesForTests, "Compacting an oversized legacy file must mark state dirty.");

            var loaded = BatchPersistence.GetJob("legacy-1");
            Assert.AreEqual(BatchPersistence.MaxPersistedLogWindowEntries, ((JArray)((JObject)loaded.resultData["logWindow"])["logs"]).Count);
            Assert.AreEqual(BatchPersistence.MaxPersistedLogWindowEntries, ((JArray)((JObject)loaded.resultData["failureLogWindow"])["logs"]).Count);

            BatchPersistence.FlushIfDirty();
            Assert.IsFalse(BatchPersistence.HasUnflushedChangesForTests);

            BatchPersistence.ReloadForTests();
            Assert.IsFalse(BatchPersistence.HasUnflushedChangesForTests, "Reloading the compacted file must stay clean.");
        }

        [Test]
        public void Save_TruncatesLogFieldsWithoutSplittingUtf16SurrogatePairs()
        {
            const string emoji = "\uD83D\uDE00"; // UTF-16 surrogate pair (2 chars)
            string msgStraddling = new string('a', BatchPersistence.MaxPersistedLogMessageChars - 1) + emoji + "tail";
            string stackStraddling = new string('b', BatchPersistence.MaxPersistedLogStackTraceChars - 1) + emoji + "tail";

            var job = Job("surrogate-job", "completed");
            job.resultData["logWindow"] = new JObject
            {
                ["logs"] = new JArray
                {
                    new JObject
                    {
                        ["seq"] = 1,
                        ["type"] = "Error",
                        ["message"] = msgStraddling,
                        ["stackTrace"] = stackStraddling,
                    }
                }
            };
            BatchPersistence.UpsertJob(job);
            BatchPersistence.Save();

            var liveMsg = JObject.Parse(BatchPersistence.GetJobSnapshot("surrogate-job").resultDataJson)["logWindow"]["logs"][0].Value<string>("message");
            Assert.AreEqual(msgStraddling, liveMsg, "Live snapshot must remain untruncated.");

            BatchPersistence.ReloadForTests();
            var persistedEntry = (JObject)((JArray)((JObject)BatchPersistence.GetJob("surrogate-job").resultData["logWindow"])["logs"])[0];
            string persistedMsg = persistedEntry.Value<string>("message");
            string persistedStack = persistedEntry.Value<string>("stackTrace");

            Assert.AreEqual(BatchPersistence.MaxPersistedLogMessageChars - 1, persistedMsg.Length);
            Assert.IsFalse(char.IsHighSurrogate(persistedMsg[persistedMsg.Length - 1]));
            Assert.AreEqual(BatchPersistence.MaxPersistedLogStackTraceChars - 1, persistedStack.Length);
            Assert.IsFalse(char.IsHighSurrogate(persistedStack[persistedStack.Length - 1]));
        }

        [Test]
        public void Load_TrailingGarbageAfterJsonObject_FallsBackToPreviousGeneration()
        {
            BatchPersistence.UpsertJob(Job("good", "completed"));
            BatchPersistence.Save();
            BatchPersistence.UpsertJob(Job("corrupted-next", "completed"));
            BatchPersistence.Save();
            File.AppendAllText(StatePath, " trailing-garbage");

            BatchPersistence.ReloadForTests();

            Assert.AreEqual("completed", BatchPersistence.GetJob("good")?.status);
            Assert.IsNull(BatchPersistence.GetJob("corrupted-next"));
        }

        [Test]
        public void HasActiveJobs_ColdLoadsOnceAndTracksActiveToTerminalTransitions()
        {
            BatchPersistence.UpsertJob(Job("active-cold", "running"));
            BatchPersistence.Save();

            // Cold start against the same directory: snapshot is absent until HasActiveJobs triggers EnsureLoaded.
            using (BatchPersistence.BeginTestScope(_dir))
            {
                Assert.IsFalse(BatchPersistence.HasSnapshot);
                Assert.IsTrue(BatchPersistence.HasActiveJobs());
                Assert.IsTrue(BatchPersistence.HasSnapshot);

                BatchPersistence.UpsertJob(Job("active-cold", "completed"));
                Assert.IsFalse(BatchPersistence.HasActiveJobs());

                BatchPersistence.UpsertJob(Job("active-2", "queued"));
                Assert.IsTrue(BatchPersistence.HasActiveJobs());

                BatchPersistence.UpsertJob(Job("active-2", "failed"));
                Assert.IsFalse(BatchPersistence.HasActiveJobs());

                BatchPersistence.UpsertJob(Job("active-3", "running"));
                Assert.IsTrue(BatchPersistence.HasActiveJobs());

                BatchPersistence.UpsertJob(Job("active-3", "cancelled"));
                Assert.IsFalse(BatchPersistence.HasActiveJobs());

                BatchPersistence.Save();
            }

            // Cold start with only terminal jobs on disk.
            using (BatchPersistence.BeginTestScope(_dir))
            {
                Assert.IsFalse(BatchPersistence.HasSnapshot);
                Assert.IsFalse(BatchPersistence.HasActiveJobs());
                Assert.IsTrue(BatchPersistence.HasSnapshot);
            }
        }
    }
}

// Producer:Betsy
