using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal static partial class AsyncJobService
    {
        internal static bool TryStartTestJob(string testMode, string filter, out BatchJobRecord job, out string error)
        {
            return TryStartTestJob(testMode, filter, null, null, false, out job, out error);
        }

        internal static bool TryStartTestJob(
            string testMode,
            string filter,
            string[] assemblyNames,
            string[] categoryNames,
            bool excludeSelfTests,
            out BatchJobRecord job,
            out string error)
        {
            job = null;
            error = null;

            if (!TryValidateTestRunPreconditions(testMode, out error))
                return false;

            var activeJobs = BatchPersistence.ListJobs(100)
                .Where(existing => existing != null &&
                                   string.Equals(existing.kind, "test", StringComparison.OrdinalIgnoreCase) &&
                                   !IsTerminal(existing.status))
                .OrderByDescending(existing => existing.updatedAt)
                .ToArray();

            if (activeJobs.Length >= MaxConcurrentActiveTestJobs)
            {
                var activeJob = activeJobs[0];
                error = $"Another test run is already active: {activeJob.jobId} ({activeJob.currentStage ?? activeJob.status}). Wait for it to finish before starting a new run.";
                return false;
            }

            var mode = string.Equals(testMode, "PlayMode", StringComparison.OrdinalIgnoreCase)
                ? TestMode.PlayMode
                : TestMode.EditMode;
            var normalizedCategories = NormalizeCategoryNames(categoryNames);

            if (!ResolveEffectiveAssemblyNames(mode, assemblyNames, excludeSelfTests, null, out var effectiveAssemblies, out error))
                return false;

            var recordedAssemblies = effectiveAssemblies ?? Array.Empty<string>();
            var recordedCategories = normalizedCategories ?? Array.Empty<string>();

            var metadata = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["testMode"] = testMode ?? "EditMode",
                ["filter"] = filter ?? string.Empty,
                ["assemblyNames"] = recordedAssemblies,
                ["categoryNames"] = recordedCategories,
                ["excludeSelfTests"] = excludeSelfTests
            };

            job = CreateJob(
                "test",
                "queued",
                "Test run accepted and waiting to start.",
                canCancel: false,
                metadata: metadata,
                resultData: new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["testMode"] = testMode ?? "EditMode",
                    ["filter"] = filter ?? string.Empty,
                    ["assemblyNames"] = recordedAssemblies,
                    ["categoryNames"] = recordedCategories,
                    ["excludeSelfTests"] = excludeSelfTests,
                    ["totalTests"] = 0,
                    ["passedTests"] = 0,
                    ["failedTests"] = 0,
                    ["skippedTests"] = 0,
                    ["inconclusiveTests"] = 0,
                    ["otherTests"] = 0,
                    ["failedTestNames"] = new List<string>(),
                    ["failedTestDetails"] = new List<object>()
                });

            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            var callbacks = new TestCallbacks(job.jobId);
            api.RegisterCallbacks(callbacks);

            var filterObj = BuildTestFilter(testMode, filter, mode, effectiveAssemblies, normalizedCategories, job);

            TestRuntimeJobs[job.jobId] = new TestRuntimeContext
            {
                Api = api,
                Callbacks = callbacks,
                BackgroundScope = mode == TestMode.PlayMode
                    ? EditorBackgroundKeepAlive.AcquireExecutionScope("playmode_tests")
                    : null
            };

            job.status = "running";
            job.currentStage = "starting";
            job.progressStage = "starting";
            job.progress = 1;
            job.resultSummary = "Launching Unity Test Runner.";
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            AddLog(job, "info", "starting", $"Starting {testMode} tests.", "test_start");
            job.progressEvents.Add(new BatchJobProgressEvent
            {
                timestamp = job.updatedAt,
                progress = job.progress,
                stage = "starting",
                description = job.resultSummary
            });
            BatchPersistence.UpsertJob(job);

            string runnerJobId;
            try
            {
                runnerJobId = api.Execute(new ExecutionSettings
                {
                    filters = new[] { filterObj }
                });
            }
            catch
            {
                CleanupTestRuntime(job.jobId);
                throw;
            }
            if (!string.IsNullOrWhiteSpace(runnerJobId))
            {
                job.metadata["runnerJobId"] = runnerJobId;
                BatchPersistence.UpsertJob(job);
                BatchPersistence.FlushIfDirty();
            }
            return true;
        }

        private static bool TryValidateTestRunPreconditions(string testMode, out string error)
        {
            error = null;
            if (string.Equals(testMode, "PlayMode", StringComparison.OrdinalIgnoreCase))
                return true;

            var dirtyScenes = new List<string>();
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isDirty)
                    continue;

                var sceneName = !string.IsNullOrWhiteSpace(scene.path)
                    ? scene.path.Replace('\\', '/')
                    : $"<UnsavedScene:{(string.IsNullOrWhiteSpace(scene.name) ? i.ToString() : scene.name)}>";
                dirtyScenes.Add(sceneName);
            }

            if (dirtyScenes.Count == 0)
                return true;

            var sceneList = string.Join(", ", dirtyScenes.Take(3));
            if (dirtyScenes.Count > 3)
                sceneList += ", ...";

            error =
                "Cannot start EditMode tests while there are unsaved scene changes. " +
                $"Dirty scenes: {sceneList}. " +
                "Save or discard scene changes first; otherwise Unity may show a hidden Save Scene dialog and the test run will hang.";
            return false;
        }

        internal static Filter BuildTestFilter(
            string testMode,
            string filter,
            TestMode mode,
            string[] assemblyNames = null,
            string[] categoryNames = null,
            BatchJobRecord jobForWarnings = null)
        {
            var filterObj = new Filter { testMode = mode };
            if (assemblyNames != null && assemblyNames.Length > 0)
                filterObj.assemblyNames = assemblyNames;
            if (categoryNames != null && categoryNames.Length > 0)
                filterObj.categoryNames = categoryNames;

            if (string.IsNullOrEmpty(filter))
                return filterObj;

            var exactNames = TestSkills.ResolveExactTestNames(testMode, filter);
            if (exactNames.Length > 0)
            {
                filterObj.testNames = exactNames;
                return filterObj;
            }

            if (TestSkills.MatchesDiscoveredTestGroup(testMode, filter))
            {
                var groupedNames = TestSkills.ResolveGroupedTestNames(testMode, filter);
                if (groupedNames.Length > 0)
                    filterObj.testNames = groupedNames;
                return filterObj;
            }

            filterObj.groupNames = new[]
            {
                $@"(^|\.){System.Text.RegularExpressions.Regex.Escape(filter)}($|\.)"
            };
            jobForWarnings?.warnings.Add(
                $"Test filter '{filter}' did not match any cached Unity Test Runner discovery result. " +
                "Falling back to an escaped group-name filter. " +
                "Run test:discover first to ensure accurate filtering.");
            return filterObj;
        }

        internal static BatchJobRecord Get(string jobId)
        {
            return BatchPersistence.GetJob(jobId);
        }

        internal static BatchJobRecord[] List(int limit)
        {
            return BatchPersistence.ListJobs(limit);
        }

        /// <summary>
        /// The long-poll URL for a job: GET it and the server answers once the job reaches a
        /// terminal state, with the job's resultData. A domain reload drops the connection; retry
        /// the same URL. It is pinned to this Editor (expectInstance): sent to another Editor, e.g.
        /// after a port change, it answers 409 INSTANCE_MISMATCH naming the right port.
        /// </summary>
        internal static string BuildWaitUrl(string jobId)
        {
            var url = $"/jobs/{jobId}?wait=90";
            var instanceId = RegistryService.InstanceId;
            return string.IsNullOrEmpty(instanceId)
                ? url
                : $"{url}&{SkillsHttpServer.ExpectInstanceQueryKey}={Uri.EscapeDataString(instanceId)}";
        }

        /// <summary>
        /// Builds the standard progress snapshot shared by HTTP <c>GET /jobs/{id}/progress</c>
        /// and the <c>job_progress</c> skill. Returns null when <paramref name="record"/> is null,
        /// otherwise an anonymous object with <c>jobId/status/totalCount/offset/events/terminal</c>.
        /// </summary>
        internal static object BuildProgressSnapshot(BatchJobRecord record, int offset)
        {
            if (record == null)
                return null;

            offset = Math.Max(0, offset);
            var events = record.progressEvents ?? new List<BatchJobProgressEvent>();
            var sliced = events.Skip(offset)
                .Select(e => new { e.timestamp, e.progress, e.stage, e.description })
                .ToArray();

            return new
            {
                jobId = record.jobId,
                status = record.status,
                totalCount = events.Count,
                offset,
                events = sliced,
                terminal = IsTerminal(record.status),
            };
        }

        internal static BatchJobRecord StartSmokeJob(
            string[] skillKeys,
            string[] metadataIssues,
            bool executeReadOnly,
            int chunkSize,
            int failureItemLimit)
        {
            var skillNames = skillKeys ?? Array.Empty<string>();
            var metadata = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["executeReadOnly"] = executeReadOnly,
                ["skillNames"] = skillNames,
                ["failureItemLimit"] = Mathf.Clamp(failureItemLimit, 1, 200)
            };

            var resultData = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["totalSkills"] = skillNames.Length,
                ["completedSkills"] = 0,
                ["executedCount"] = 0,
                ["dryRunCount"] = 0,
                ["skippedCount"] = 0,
                ["failureCount"] = 0,
                ["failureItems"] = new List<object>(),
                ["metadataWarnings"] = metadataIssues ?? Array.Empty<string>()
            };

            var job = CreateJob(
                "test_smoke",
                "queued",
                $"Smoke test accepted for {skillNames.Length} skills.",
                canCancel: true,
                metadata: metadata,
                resultData: resultData);

            job.chunkSize = Mathf.Clamp(chunkSize, 1, 100);
            job.totalItems = skillNames.Length;
            job.status = "running";
            job.currentStage = "queued";
            job.progressStage = "queued";
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            SmokeRuntimeJobs[job.jobId] = new SmokeRuntimeContext
            {
                Job = job,
                Keys = skillNames,
                MetadataIssues = metadataIssues ?? Array.Empty<string>(),
                FailureItemLimit = Mathf.Clamp(failureItemLimit, 1, 200)
            };

            BatchPersistence.UpsertJob(job);
            return job;
        }

        internal static BatchJobRecord Cancel(string jobId)
        {
            var job = BatchPersistence.GetJob(jobId);
            if (job == null)
                return null;

            if (IsTerminal(job.status))
                return job;

            if (!job.canCancel)
            {
                job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                job.warnings.Add("This job cannot be cancelled once started.");
                job.resultSummary ??= "Cancellation is not supported for this job.";
                AddLog(job, "warn", job.currentStage ?? "running", "Cancellation is not supported for this job.", "cancel_unsupported");
                BatchPersistence.UpsertJob(job);
                return job;
            }

            PlayCaptureService.NotifyCancelled(job);
            ComponentInvocationService.NotifyCancelled(job);
            RuntimeScenarioService.NotifyCancelled(job);
            ParticleSkills.NotifySimulateJobCancelled(job);
            CleanupTransientJob(jobId);
            CleanupTestRuntime(jobId);

            job.status = "cancelled";
            job.currentStage = "cancelled";
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            job.resultSummary = "Job was cancelled.";
            AddLog(job, "warn", "cancelled", "Cancellation requested.", "cancel_requested");
            BatchPersistence.UpsertJob(job);
            BatchPersistence.FlushIfDirty();
            BatchJobService.NotifyCancelled(jobId);
            return job;
        }

        /// <summary>
        /// Blocks the calling (main) thread, pumping <paramref name="jobId"/> until the job
        /// reaches a terminal state or <paramref name="timeoutMs"/> (clamped to
        /// <see cref="MaxWaitTimeoutMs"/>) elapses. For kinds in <see cref="EngineDrivenJobKinds"/>,
        /// blocking does not help the job advance (it would only freeze the editor for the
        /// full timeout), so this pumps exactly once and returns the current snapshot
        /// immediately, setting <paramref name="waitNotSupported"/>.
        /// </summary>
        internal static BatchJobRecord Wait(string jobId, int timeoutMs, out bool waitNotSupported)
        {
            waitNotSupported = false;
            var job = BatchPersistence.GetJob(jobId);
            if (job == null)
                return null;

            if (EngineDrivenJobKinds.Contains(job.kind ?? string.Empty) || TransientJobs.ContainsKey(job.jobId))
            {
                waitNotSupported = true;
                Pump(jobId);
                BatchJobService.Pump(jobId);
                return BatchPersistence.GetJob(jobId);
            }

            var clampedTimeoutMs = Mathf.Clamp(timeoutMs, 0, MaxWaitTimeoutMs);
            var deadline = DateTime.UtcNow.AddMilliseconds(clampedTimeoutMs);
            do
            {
                Pump(jobId);
                BatchJobService.Pump(jobId);
                job = BatchPersistence.GetJob(jobId);
                if (job == null || IsTerminal(job.status))
                    return job;

                Thread.Sleep(25);
            }
            while (DateTime.UtcNow < deadline);

            return BatchPersistence.GetJob(jobId);
        }

        internal static void Pump(string jobId = null)
        {
            ProcessJobs(jobId);
        }

        internal static void FailJob(string jobId, string error, string stage = "failed", Dictionary<string, object> resultData = null)
        {
            var job = BatchPersistence.GetJob(jobId);
            if (job == null || IsTerminal(job.status))
                return;

            if (resultData != null)
                job.resultData = resultData;

            job.status = "failed";
            job.currentStage = stage;
            job.error = error;
            job.progress = 100;
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            job.resultSummary = error;
            job.progressStage = stage;
            job.progressEvents.Add(new BatchJobProgressEvent
            {
                timestamp = job.updatedAt,
                progress = 100,
                stage = stage,
                description = error
            });
            AddLog(job, "error", stage, error, "job_failed");
            BatchPersistence.UpsertJob(job);
            BatchPersistence.FlushIfDirty();
            EventChannelService.Publish("job_failed", new
            {
                jobId = job.jobId,
                kind = job.kind,
                status = job.status,
                error = job.error,
            });
        }

        internal static void CompleteJob(string jobId, string summary, Dictionary<string, object> resultData = null)
        {
            var job = BatchPersistence.GetJob(jobId);
            if (job == null || IsTerminal(job.status))
                return;

            if (resultData != null)
                job.resultData = resultData;

            job.status = "completed";
            job.currentStage = "completed";
            job.progress = 100;
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            job.resultSummary = summary;
            job.progressStage = "completed";
            job.progressEvents.Add(new BatchJobProgressEvent
            {
                timestamp = job.updatedAt,
                progress = 100,
                stage = "completed",
                description = summary
            });
            AddLog(job, "info", "completed", summary, "job_completed");
            BatchPersistence.UpsertJob(job);
            BatchPersistence.FlushIfDirty();
            EventChannelService.Publish("job_completed", new
            {
                jobId = job.jobId,
                kind = job.kind,
                status = job.status,
            });
        }

        private static void ProcessJobs()
        {
            SweepStaleRuntimes();
            ProcessJobs(null);
        }

        private static void SweepStaleRuntimes()
        {
            // Clears runtime context for jobs that have reached a terminal state, or that have
            // disappeared from persistence. The normal completion path calls
            // CleanupTestRuntime/CleanupSmokeRuntime; this catches entries leaked by an
            // interrupted test runner or a force-killed editor.
            if (TestRuntimeJobs.Count > 0)
            {
                List<string> stale = null;
                foreach (var id in TestRuntimeJobs.Keys)
                {
                    var j = BatchPersistence.GetJob(id);
                    if (j == null || IsTerminal(j.status))
                        (stale ??= new List<string>()).Add(id);
                }
                if (stale != null)
                    foreach (var id in stale) CleanupTestRuntime(id);
            }

            if (SmokeRuntimeJobs.Count > 0)
            {
                List<string> stale = null;
                foreach (var id in SmokeRuntimeJobs.Keys)
                {
                    var j = BatchPersistence.GetJob(id);
                    if (j == null || IsTerminal(j.status))
                        (stale ??= new List<string>()).Add(id);
                }
                if (stale != null)
                    foreach (var id in stale) CleanupSmokeRuntime(id);
            }
        }

        private static void ProcessJobs(string onlyJobId)
        {
            foreach (var job in BatchPersistence.ListJobs(int.MaxValue))
            {
                if (job == null || job.preview != null || IsTerminal(job.status))
                    continue;

                if (!string.IsNullOrEmpty(onlyJobId) &&
                    !string.Equals(job.jobId, onlyJobId, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (TransientJobs.TryGetValue(job.jobId, out var runtime))
                {
                    try { runtime.update(job); }
                    catch (Exception ex)
                    {
                        FailJob(job.jobId, ex.GetBaseException().Message);
                    }
                    if (IsTerminal(job.status))
                        CleanupTransientJob(job.jobId);
                    continue;
                }
                if (GetMetadataBool(job, "transient", false))
                {
                    FailJob(job.jobId, "The previous editor session ended before this job finished.", "interrupted");
                    continue;
                }

                switch (job.kind)
                {
                    case "component_invoke":
                        ComponentInvocationService.Process(job);
                        break;
                    case "run_scenario":
                        RuntimeScenarioService.Process(job);
                        break;
                    case "compile":
                        ProcessCompileJob(job);
                        break;
                    case "package":
                        ProcessPackageJob(job);
                        break;
                    case "test":
                        ProcessTestJob(job);
                        break;
                    case "test_smoke":
                        ProcessSmokeJob(job);
                        break;
                    case "build_player":
                        BuildPlayerService.Process(job);
                        break;
                    case "playmode":
                        PlayCaptureService.ProcessPlayModeJob(job);
                        break;
                    case "play_capture":
                        PlayCaptureService.Process(job);
                        break;
                    case ParticleSkills.SimulateJobKind:
                        ParticleSkills.ProcessSimulateJob(job);
                        break;
                }
            }
        }
    }
}

// Producer:Betsy
