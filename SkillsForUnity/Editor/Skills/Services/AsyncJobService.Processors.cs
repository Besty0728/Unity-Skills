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
        private const long ForcedCompileStartDelayTicks = TimeSpan.TicksPerMillisecond * 1500L;

        private static void ProcessCompileJob(BatchJobRecord job)
        {
            if (ServerAvailabilityHelper.IsCompilationInProgress())
            {
                bool reloadLocked = UpdateAssemblyReloadLockState(job);
                EditorBackgroundKeepAlive.PulseMainThread();
                string summary = reloadLocked
                    ? "Unity is compiling, but script assembly reload is locked. Find the code holding EditorApplication.LockReloadAssemblies() and release it."
                    : "Waiting for Unity compilation or asset refresh to finish.";
                Transition(job, "waiting_domain_reload", "compiling", 40, summary,
                    reloadLocked ? "compile_wait_locked" : "compile_wait");
                return;
            }

            UpdateAssemblyReloadLockState(job);

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (now - job.startedAt < 1)
            {
                Transition(job, "running", "stabilizing", 20, "Waiting briefly for post-mutation compilation signals.", "compile_stabilizing");
                return;
            }

            if (string.Equals(GetMetadataString(job, "diagnosticsScope"), "project", StringComparison.OrdinalIgnoreCase))
            {
                ProcessProjectCompileJob(job, now);
                return;
            }

            var checkCompile = GetMetadataBool(job, "checkCompile", true);
            var supportsDiagnostics = GetMetadataBool(job, "supportsDiagnostics", true);
            var diagnosticLimit = GetMetadataInt(job, "diagnosticLimit", 20);
            var scriptPath = GetMetadataString(job, "scriptPath");
            var operation = GetMetadataString(job, "operation", "script_mutation");

            Dictionary<string, object> resultData = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["path"] = scriptPath ?? string.Empty,
                ["operation"] = operation
            };

            if (checkCompile && supportsDiagnostics && !string.IsNullOrEmpty(scriptPath))
            {
                Transition(job, "running", "verifying", 90, "Collecting compilation diagnostics.", "compile_verifying");
                var compilation = ScriptSkills.GetCompilationFeedbackSnapshot(scriptPath, diagnosticLimit);
                resultData["compilation"] = compilation;
                if (TryGetCompilationHasErrors(compilation))
                {
                    FailJob(job.jobId, "Script compilation completed with errors.", "failed_compile", resultData);
                    return;
                }
            }

            CompleteJob(job.jobId, $"Script operation '{operation}' completed.", resultData);
        }

        private static void ProcessProjectCompileJob(BatchJobRecord job, long now)
        {
            var operation = GetMetadataString(job, "operation", "asset_refresh");
            var scriptPaths = GetMetadataStringArray(job, "scriptPaths");
            var graceSeconds = GetMetadataInt(job, "compileGraceSeconds", RefreshCompileGraceSeconds);
            int expectedCycle = GetMetadataInt(job, "expectedCycleId", -1);
            long nowTicks = ScriptDomainRefreshDriver.UtcNowTicks;
            var outcome = CompilationResultService.GetOutcomeForRequest(expectedCycle,
                GetMetadataLong(job, "refreshStartedUtcTicks", 0));
            if (outcome != null)
            {
                // A successful assembly compilation is usable only after a subsequent domain load.
                // Waiting longer cannot prove a reload; retain the truthful pending phase until it occurs.
                if (!outcome.HasErrors && outcome.AssemblyCount > 0 &&
                    CompilationResultService.DomainLoadedUtcTicks < outcome.FinishedAtUtcTicks)
                {
                    bool reloadLocked = UpdateAssemblyReloadLockState(job);

                    EditorBackgroundKeepAlive.PulseMainThread();
                    if (!reloadLocked && !GetMetadataBool(job, "scriptReloadRequested", false) &&
                        nowTicks - outcome.FinishedAtUtcTicks >= TimeSpan.TicksPerMillisecond * 500L)
                    {
                        // Persist before the request: it can start a domain reload immediately.
                        job.metadata["scriptReloadRequested"] = true;
                        job.metadata["scriptReloadRequestedAtUtcTicks"] = nowTicks;
                        BatchPersistence.UpsertJob(job);
                        BatchPersistence.FlushIfDirty();
                        job.metadata["scriptReloadRequestSucceeded"] = ScriptDomainRefreshDriver.RequestScriptReloadOnce(outcome.CycleId);
                        BatchPersistence.UpsertJob(job);
                        BatchPersistence.FlushIfDirty();
                    }

                    long waitTicks = nowTicks - outcome.FinishedAtUtcTicks;
                    string summary = reloadLocked
                        ? waitTicks >= TimeSpan.TicksPerSecond * 2L
                            ? "Compilation succeeded, but assembly reload is locked. Find the code holding EditorApplication.LockReloadAssemblies() and release it."
                            : "Compilation succeeded; waiting for the assembly reload lock to be released."
                        : GetMetadataBool(job, "scriptReloadRequested", false)
                            ? "Compilation succeeded; requested Unity to reload the script domain and waiting for it to load."
                            : "Compilation succeeded; waiting for Unity to reload the new script domain.";
                    Transition(job, "waiting_domain_reload", "reload_pending", 80,
                        summary, reloadLocked ? "compile_reload_locked" : "compile_reload_wait");
                    return;
                }

                UpdateAssemblyReloadLockState(job);

                Transition(job, "running", "verifying", 90, "Collecting compilation diagnostics.", "compile_verifying");
                var resultData = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["operation"] = operation,
                    ["compilation"] = BuildProjectCompilation(scriptPaths, outcome, GetMetadataInt(job, "diagnosticLimit", 20))
                };
                if (outcome.AssemblyCount == 0 && GetMetadataBool(job, "requireCompilation", false))
                    FailJob(job.jobId, "Unity finished the requested cycle without compiling any assembly.", "no_compilation", resultData);
                else if (outcome.HasErrors)
                    FailJob(job.jobId, "Script compilation completed with errors.", "failed_compile", resultData);
                else
                    CompleteJob(job.jobId, $"Script compilation after '{operation}' completed.", resultData);
                return;
            }

            // Depending on "Script Changes While Playing", Unity defers compilation until Play Mode exits, so the grace
            // period only starts counting once it has.
            if (IsPlayModeActive())
            {
                job.metadata["graceAnchor"] = now;
                job.metadata["compileGraceAnchorUtcTicks"] = nowTicks;
                job.metadata["compileDeferredByPlayMode"] = ScriptDomainRefreshDriver.CompileDeferredByPlayMode;
                Transition(job, "waiting_domain_reload", "waiting_play_mode_exit", 30, "Unity may defer script compilation until Play Mode exits.", "compile_play_mode_wait");
                return;
            }

            long graceAnchorTicks = GetMetadataLong(job, "compileGraceAnchorUtcTicks", 0);
            bool requireCompilation = GetMetadataBool(job, "requireCompilation", false);
            bool forcedCompilationRequested = GetMetadataBool(job, "forcedCompilationRequested", false);
            long forcedCompilationAtTicks = GetMetadataLong(job, "forcedCompilationRequestedAtUtcTicks", 0);

            if (!requireCompilation)
            {
                if (now - Math.Max(job.startedAt, GetMetadataLong(job, "graceAnchor", 0)) < graceSeconds)
                {
                    Transition(job, "running", "stabilizing", 20, "Waiting for the refresh to start a script compilation.", "compile_stabilizing");
                    PulseCompileJob();
                    return;
                }
            }
            else
            {
                if (graceAnchorTicks <= 0)
                    graceAnchorTicks = GetMetadataLong(job, "refreshStartedUtcTicks", 0);
                if (graceAnchorTicks <= 0)
                    graceAnchorTicks = DateTimeOffset.FromUnixTimeSeconds(job.startedAt).UtcDateTime.Ticks;

                if (!forcedCompilationRequested && ScriptDomainRefreshDriver.CompilationStartCount < expectedCycle &&
                    nowTicks - graceAnchorTicks >= ForcedCompileStartDelayTicks)
                {
                    // Mark before requesting because RequestScriptCompilation can synchronously pump editor callbacks.
                    job.metadata["forcedCompilationRequested"] = true;
                    job.metadata["forcedCompilationRequestedAtUtcTicks"] = nowTicks;
                    job.metadata["forcedCompilationRequestCycleId"] = ScriptDomainRefreshDriver.CompilationStartCount + 1;
                    BatchPersistence.UpsertJob(job);
                    BatchPersistence.FlushIfDirty();
                    bool requested = ScriptDomainRefreshDriver.RequestCompilationIfNeeded(
                        ScriptDomainRefreshDriver.CompilationStartCount, scriptChanges: true);
                    job.metadata["forcedCompilationRequestSucceeded"] = requested;
                    BatchPersistence.UpsertJob(job);
                    BatchPersistence.FlushIfDirty();
                    forcedCompilationAtTicks = nowTicks;
                    forcedCompilationRequested = true;
                    PulseCompileJob();
                }

                long noCompileElapsedTicks = forcedCompilationRequested
                    ? Math.Max(0L, nowTicks - (forcedCompilationAtTicks > 0 ? forcedCompilationAtTicks : nowTicks))
                    : Math.Max(0L, nowTicks - graceAnchorTicks);
                if (noCompileElapsedTicks < TimeSpan.TicksPerSecond * graceSeconds)
                {
                    string summary = forcedCompilationRequested
                        ? "Requested an incremental script compilation; waiting for Unity to report the compilation cycle."
                        : "Waiting for the refresh to start a script compilation.";
                    Transition(job, "running", "stabilizing", 20, summary, "compile_stabilizing");
                    PulseCompileJob();
                    return;
                }
            }

            var noCompileResult = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = operation,
                ["compilation"] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["scope"] = "project",
                    ["compiled"] = false,
                    ["success"] = false,
                    ["domainLoaded"] = false,
                    ["expectedCycleId"] = expectedCycle,
                    ["scriptPaths"] = scriptPaths,
                    ["isCompiling"] = false,
                    ["hasErrors"] = false,
                    ["errorCount"] = 0,
                    ["errors"] = Array.Empty<object>(),
                    ["forcedCompilationRequested"] = forcedCompilationRequested,
                    ["forcedCompilationRequestSucceeded"] = GetMetadataBool(job, "forcedCompilationRequestSucceeded", false),
                    ["compileDeferredByPlayMode"] = GetMetadataBool(job, "compileDeferredByPlayMode", false),
                    ["autoRefreshMode"] = GetMetadataInt(job, "autoRefreshMode", 1),
                    ["nextAction"] = forcedCompilationRequested
                        ? "Unity did not report an assembly compilation after the incremental request. Check the Editor console and project compilation settings, then retry asset with action=refresh."
                        : "No script compilation started after the script change. If the Editor is not in Play Mode, check the Editor console and project compilation settings before retrying."
                }
            };
            if (requireCompilation)
                FailJob(job.jobId, "No script compilation was observed for the requested cycle.", "no_compilation", noCompileResult);
            else
                CompleteJob(job.jobId, $"'{operation}' completed; no script compilation ran.", noCompileResult);
        }

        private static void PulseCompileJob() => EditorBackgroundKeepAlive.PulseMainThread();

        private static bool UpdateAssemblyReloadLockState(BatchJobRecord job)
        {
            bool locked = ScriptDomainRefreshDriver.AssemblyReloadLocked;
            if (GetMetadataBool(job, "assemblyReloadLocked", false) != locked)
            {
                job.metadata["assemblyReloadLocked"] = locked;
                BatchPersistence.UpsertJob(job);
                BatchPersistence.FlushIfDirty();
            }
            return locked;
        }

        private static Dictionary<string, object> BuildProjectCompilation(string[] scriptPaths, CompilationResultService.CompilationOutcome outcome, int diagnosticLimit)
        {
            var errors = outcome.Errors
                .Take(Math.Max(1, diagnosticLimit))
                .Select(error => new
                {
                    type = "Error",
                    message = error.Message != null && error.Message.Length > 500 ? error.Message.Substring(0, 500) + "..." : error.Message,
                    file = error.File?.Replace('\\', '/'),
                    line = error.Line
                })
                .ToArray();

            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["scope"] = "project",
                ["compiled"] = outcome.AssemblyCount > 0,
                ["cycleId"] = outcome.CycleId,
                ["startedAtUtcTicks"] = outcome.StartedAtUtcTicks,
                ["assemblyCount"] = outcome.AssemblyCount,
                ["success"] = !outcome.HasErrors && outcome.AssemblyCount > 0,
                ["domainLoaded"] = CompilationResultService.DomainLoadedUtcTicks >= outcome.FinishedAtUtcTicks,
                ["domainLoadedAtUtcTicks"] = CompilationResultService.DomainLoadedUtcTicks,
                ["scriptPaths"] = scriptPaths,
                ["isCompiling"] = false,
                ["hasErrors"] = outcome.HasErrors,
                ["errorCount"] = Math.Max(outcome.ErrorCount, outcome.Errors.Count),
                ["errors"] = errors,
                ["finishedAtUtc"] = outcome.FinishedAtUtc,
                ["nextAction"] = outcome.HasErrors
                    ? "Fix the reported compile errors (they are project-wide), save, then call asset with action=refresh again and GET its new waitUrl."
                    : outcome.AssemblyCount > 0 ? "Compilation succeeded and the new script domain is loaded."
                    : "The cycle finished without compiling assemblies; loaded scripts are unchanged."
            };
        }

        private static bool IsPlayModeActive() =>
            PlayModeOverrideForTests ?? (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode);

        private static void ProcessPackageJob(BatchJobRecord job)
        {
            var operation = GetMetadataString(job, "operation");
            var packageId = GetMetadataString(job, "packageId");
            var version = GetMetadataString(job, "version");

            if (ServerAvailabilityHelper.IsCompilationInProgress())
            {
                Transition(job, "waiting_domain_reload", "package_domain_reload", 40, "Waiting for package import and domain reload to finish.", "package_reload");
                return;
            }

            if (PackageManagerHelper.HasPendingOperation || PackageManagerHelper.IsRefreshing)
            {
                var stage = string.IsNullOrEmpty(PackageManagerHelper.CurrentOperation)
                    ? "waiting_external"
                    : PackageManagerHelper.CurrentOperation;
                var packageName = string.IsNullOrEmpty(PackageManagerHelper.CurrentPackageId)
                    ? packageId
                    : PackageManagerHelper.CurrentPackageId;
                Transition(job, "waiting_external", stage, 60, $"Package Manager is processing {packageName}.", "package_wait");
                return;
            }

            if (PackageManagerHelper.InstalledPackages == null)
            {
                if (!GetMetadataBool(job, "refreshRequested", false))
                {
                    PackageManagerHelper.RefreshPackageList(_ => { });
                    job.metadata["refreshRequested"] = true;
                    BatchPersistence.UpsertJob(job);
                }

                Transition(job, "waiting_external", "refreshing_package_list", 70, "Refreshing installed package list before finalizing the job.", "package_refresh");
                return;
            }

            var installed = PackageManagerHelper.IsPackageInstalled(packageId);
            var installedVersion = PackageManagerHelper.GetInstalledVersion(packageId);
            var resultData = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = operation ?? string.Empty,
                ["packageId"] = packageId ?? string.Empty,
                ["requestedVersion"] = version ?? string.Empty,
                ["installed"] = installed,
                ["installedVersion"] = installedVersion ?? string.Empty
            };

            switch (operation)
            {
                case "install":
                    if (installed && (string.IsNullOrEmpty(version) || string.Equals(installedVersion, version, StringComparison.OrdinalIgnoreCase)))
                    {
                        CompleteJob(job.jobId, $"Installed {packageId}" + (string.IsNullOrEmpty(installedVersion) ? "." : $"@{installedVersion}."), resultData);
                        return;
                    }

                    break;
                case "remove":
                    if (!installed)
                    {
                        CompleteJob(job.jobId, $"Removed {packageId}.", resultData);
                        return;
                    }

                    // Client.Remove only removes the direct dependency entry in manifest.json;
                    // if some other installed package still depends on packageId, Unity's
                    // resolver keeps it around, while the Remove request itself still reports
                    // StatusCode.Success (see PackageManagerHelper.OnRemoveProgress) — that layer
                    // carries no failure signal. So installed still being true does not mean the
                    // removal failed: isDirectDependency is needed to tell apart "the manifest
                    // entry was never removed at all" (a real failure) from "it was removed from
                    // the manifest but retained as a transitive dependency" (expected; just tell
                    // the caller why).
                    if (PackageManagerHelper.InstalledPackages != null &&
                        PackageManagerHelper.InstalledPackages.TryGetValue(packageId, out var retainedInfo) &&
                        !retainedInfo.isDirectDependency)
                    {
                        var retainedBy = PackageManagerHelper.InstalledPackages.Values
                            .Where(p => p.dependencies != null &&
                                        p.dependencies.Any(d => string.Equals(d.name, packageId, StringComparison.OrdinalIgnoreCase)))
                            .Select(p => p.name)
                            .ToArray();
                        var note = retainedBy.Length > 0
                            ? $"Removed from manifest direct dependencies, but retained as a transitive dependency of {string.Join(", ", retainedBy)}."
                            : "Removed from manifest direct dependencies, but retained as a transitive dependency of another installed package.";
                        resultData["retainedTransitively"] = true;
                        resultData["retainedByPackages"] = retainedBy;
                        resultData["note"] = note;
                        CompleteJob(job.jobId, $"Removed {packageId} from direct dependencies. {note}", resultData);
                        return;
                    }

                    break;
                case "refresh":
                    CompleteJob(job.jobId, "Package list refreshed.", resultData);
                    return;
            }

            FailJob(job.jobId, $"Package operation '{operation}' did not reach the expected final state.", "failed_package", resultData);
        }

        private static void ProcessTestJob(BatchJobRecord job)
        {
            if (TestRuntimeJobs.ContainsKey(job.jobId))
            {
                var runtime = TestRuntimeJobs[job.jobId];
                var reconnectStartedAt = GetMetadataLong(job, "reconnectStartedAt", 0);
                var runnerJobId = GetMetadataString(job, "runnerJobId");
                if (TryGetInternalTestRunnerState(runnerJobId, out var runnerState) && runnerState.IsRunning)
                {
                    var stage = MapInternalTestRunnerStage(runnerState.TaskIndex);
                    var summary = BuildInternalTestRunnerSummary(stage, runnerState.TaskIndex);
                    var progress = MapInternalTestRunnerProgress(runnerState.TaskIndex);

                    if (!string.Equals(job.currentStage, stage, StringComparison.OrdinalIgnoreCase))
                    {
                        Transition(job, "running", stage, progress, summary, "test_runner_internal_progress");
                    }
                    else if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - job.updatedAt >= 5)
                    {
                        job.progress = Math.Max(job.progress, progress);
                        job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        job.resultSummary = summary;
                        job.progressStage = stage;
                        BatchPersistence.UpsertJob(job);
                    }

                    return;
                }

                if (!runtime.Callbacks.HasAcceptedRun &&
                    reconnectStartedAt > 0 &&
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds() - reconnectStartedAt > 30)
                {
                    FailJob(job.jobId,
                        $"The original Unity Test Runner job '{runnerJobId}' was not restored after domain reload.",
                        "failed_runner_not_restored");
                    CleanupTestRuntime(job.jobId);
                }

                if (job.status == "running" &&
                    string.Equals(job.currentStage, "starting", StringComparison.OrdinalIgnoreCase) &&
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds() - job.updatedAt > TestStartTimeoutSeconds)
                {
                    FailJob(job.jobId, $"Unity Test Runner did not leave 'starting' within {TestStartTimeoutSeconds} seconds.", "failed_start_timeout");
                    CleanupTestRuntime(job.jobId);
                }
                return;
            }

            if (job.status == "reconnecting")
            {
                var testMode = GetMetadataString(job, "testMode", "EditMode");
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var reconnectStartedAt = GetMetadataLong(job, "reconnectStartedAt", 0);
                if (reconnectStartedAt <= 0)
                {
                    reconnectStartedAt = now;
                    job.metadata["reconnectStartedAt"] = reconnectStartedAt;
                    BatchPersistence.UpsertJob(job);
                    BatchPersistence.FlushIfDirty();
                }

                var runnerJobId = GetMetadataString(job, "runnerJobId");
                if (!TryGetInternalTestRunnerState(runnerJobId, out var runnerState) || !runnerState.IsRunning)
                {
                    if (now - reconnectStartedAt <= 30)
                    {
                        Transition(job, "reconnecting", "waiting_test_runner", 10,
                            "Waiting for Unity Test Framework to resume the original test run.", "test_recovery_wait");
                        return;
                    }

                    FailJob(job.jobId,
                        $"The original Unity Test Runner job '{runnerJobId}' was not restored after domain reload. " +
                        $"The {testMode} run was not restarted to avoid executing tests twice.",
                        "failed_runner_not_restored");
                    return;
                }

                try
                {
                    RegisterTestCallbacks(job);

                    // The Test Framework restores its persisted TestJobData on its own, but its
                    // global callbacks do not survive a domain reload, so we must rebind a fresh
                    // set of callbacks to the same still-running runner.
                    Transition(job, "running", "reconnected", 10,
                        $"Reconnected to {testMode} tests after domain reload.", "test_recovery");
                    BatchPersistence.FlushIfDirty();
                }
                catch (Exception ex)
                {
                    FailJob(job.jobId, $"Failed to restart tests: {ex.Message}", "failed_reconnect");
                }
            }
        }

        private static void ProcessSmokeJob(BatchJobRecord job)
        {
            if (job == null)
                return;

            if (job.status == "cancelled")
            {
                CleanupSmokeRuntime(job.jobId);
                return;
            }

            if (!SmokeRuntimeJobs.TryGetValue(job.jobId, out var runtime))
            {
                runtime = TryRebuildSmokeRuntime(job);
                if (runtime == null)
                {
                    FailJob(job.jobId, "Smoke runtime context was lost and could not be rebuilt.", "failed_reconnect");
                    return;
                }

                SmokeRuntimeJobs[job.jobId] = runtime;
            }

            var start = Mathf.Clamp(job.processedItems, 0, runtime.Keys.Length);
            if (start >= runtime.Keys.Length)
            {
                CompleteSmokeJob(runtime);
                return;
            }

            var endExclusive = Math.Min(runtime.Keys.Length, start + Math.Max(1, job.chunkSize));
            Transition(job, "running", $"chunk_{(start / Math.Max(1, job.chunkSize)) + 1}", job.progress, $"Smoke probe {start + 1}-{endExclusive}/{runtime.Keys.Length}.", "smoke_chunk");

            for (var i = start; i < endExclusive; i++)
            {
                var outcome = TestSkills.EvaluateSmokeSkill(runtime.Keys[i], runtime.MetadataIssues, GetMetadataBool(job, "executeReadOnly", true));
                RecordSmokeOutcome(job, outcome, runtime.FailureItemLimit);
            }

            job.processedItems = endExclusive;
            job.progress = runtime.Keys.Length == 0
                ? 100
                : (int)Math.Round(job.processedItems * 100.0 / runtime.Keys.Length);
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            job.resultSummary = BuildSmokeSummary(job);

            if (job.processedItems >= runtime.Keys.Length)
            {
                CompleteSmokeJob(runtime);
                return;
            }

            BatchPersistence.UpsertJob(job);
        }

        private static void Transition(BatchJobRecord job, string status, string stage, int progress, string summary, string code)
        {
            if (job == null || IsTerminal(job.status))
                return;

            var shouldLog = !string.Equals(job.status, status, StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(job.currentStage, stage, StringComparison.OrdinalIgnoreCase);

            job.status = status;
            job.currentStage = stage;
            job.progress = Math.Max(job.progress, progress);
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            job.resultSummary = summary;
            job.progressStage = stage;
            if (shouldLog)
            {
                AddLog(job, "info", stage, summary, code);
                job.progressEvents.Add(new BatchJobProgressEvent
                {
                    timestamp = job.updatedAt,
                    progress = job.progress,
                    stage = stage,
                    description = summary
                });
            }
            BatchPersistence.UpsertJob(job);
        }

        private static void UpdateTestRunStarted(string jobId, int totalTests)
        {
            var job = BatchPersistence.GetJob(jobId);
            if (job == null || IsTerminal(job.status))
                return;

            job.resultData["totalTests"] = totalTests;
            Transition(job, "running", "running", 5, $"Running {totalTests} tests.", "test_running");
        }

        private static void UpdateTestFinished(
            string jobId,
            int passedTests,
            int failedTests,
            int skippedTests,
            int inconclusiveTests,
            int otherTests,
            string failedTestName)
        {
            var job = BatchPersistence.GetJob(jobId);
            if (job == null || IsTerminal(job.status))
                return;

            job.resultData["passedTests"] = passedTests;
            job.resultData["failedTests"] = failedTests;
            job.resultData["skippedTests"] = skippedTests;
            job.resultData["inconclusiveTests"] = inconclusiveTests;
            job.resultData["otherTests"] = otherTests;
            var totalTests = GetResultInt(job, "totalTests", 0);
            if (!job.resultData.TryGetValue("failedTestNames", out var value) || !(value is List<string> failedNames))
            {
                failedNames = new List<string>();
                job.resultData["failedTestNames"] = failedNames;
            }

            if (!string.IsNullOrEmpty(failedTestName) && !failedNames.Contains(failedTestName))
                failedNames.Add(failedTestName);

            var completedTests = passedTests + failedTests + skippedTests + inconclusiveTests + otherTests;
            if (totalTests > 0)
                job.progress = Math.Min(95, (int)Math.Round(completedTests * 100.0 / totalTests));

            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            job.progressStage = "running";
            job.resultSummary = BuildTestProgressSummary(passedTests, failedTests, skippedTests, inconclusiveTests, otherTests);
            BatchPersistence.UpsertJob(job);
        }

        private static void CompleteTestRun(string jobId)
        {
            var job = BatchPersistence.GetJob(jobId);
            if (job == null)
                return;

            var passedTests = GetResultInt(job, "passedTests", 0);
            var failedTests = GetResultInt(job, "failedTests", 0);
            var skippedTests = GetResultInt(job, "skippedTests", 0);
            var inconclusiveTests = GetResultInt(job, "inconclusiveTests", 0);
            var otherTests = GetResultInt(job, "otherTests", 0);
            var totalTests = GetResultInt(job, "totalTests", 0);
            Transition(job, "running", "collecting_results", 95, "Collecting final Unity Test Runner results.", "test_collecting");
            var summary = BuildCompletedTestSummary(totalTests, passedTests, failedTests, skippedTests, inconclusiveTests, otherTests);
            CompleteJob(jobId, summary, job.resultData);
            CleanupTestRuntime(jobId);
        }

        private static void FinalizeTestRunFromAggregate(ITestResultAdaptor result)
        {
            if (result == null)
                return;
        }

        private static void CleanupTestRuntime(string jobId)
        {
            if (!TestRuntimeJobs.TryGetValue(jobId, out var runtime))
                return;

            try { runtime.Api?.UnregisterCallbacks(runtime.Callbacks); }
            finally
            {
                try
                {
                    if (runtime.Api != null)
                        UnityEngine.Object.DestroyImmediate(runtime.Api);
                }
                finally
                {
                    var scope = runtime.BackgroundScope;
                    runtime.BackgroundScope = null;
                    try { scope?.Dispose(); }
                    finally { TestRuntimeJobs.Remove(jobId); }
                }
            }
        }

        private static void CleanupSmokeRuntime(string jobId)
        {
            if (string.IsNullOrEmpty(jobId))
                return;

            SmokeRuntimeJobs.Remove(jobId);
        }

        private static SmokeRuntimeContext TryRebuildSmokeRuntime(BatchJobRecord job)
        {
            if (job?.metadata == null)
                return null;

            var skillNames = GetMetadataStringArray(job, "skillNames");
            if (skillNames.Length == 0)
                return null;

            return new SmokeRuntimeContext
            {
                Job = job,
                Keys = skillNames,
                MetadataIssues = (job.resultData != null && job.resultData.TryGetValue("metadataWarnings", out var warningsValue) && warningsValue is IEnumerable<object> warningsObjects)
                    ? warningsObjects.Select(item => item?.ToString()).Where(item => !string.IsNullOrWhiteSpace(item)).ToArray()
                    : Array.Empty<string>(),
                FailureItemLimit = Mathf.Clamp(GetMetadataInt(job, "failureItemLimit", 50), 1, 200)
            };
        }

        private static void RecordSmokeOutcome(BatchJobRecord job, TestSkills.SmokeOutcome outcome, int failureItemLimit)
        {
            IncrementResultCounter(job, "completedSkills");
            if (string.Equals(outcome.ProbeMode, "execute", StringComparison.OrdinalIgnoreCase))
                IncrementResultCounter(job, "executedCount");
            else if (string.Equals(outcome.ProbeMode, "dryRun", StringComparison.OrdinalIgnoreCase))
                IncrementResultCounter(job, "dryRunCount");

            if (string.Equals(outcome.Status, "skipped", StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(outcome.Status, "dryRun", StringComparison.OrdinalIgnoreCase) && !outcome.Valid.GetValueOrDefault(true)))
            {
                IncrementResultCounter(job, "skippedCount");
            }

            if (!string.Equals(outcome.Status, "error", StringComparison.OrdinalIgnoreCase))
                return;

            IncrementResultCounter(job, "failureCount");
            if (!job.resultData.TryGetValue("failureItems", out var failureItemsValue) || !(failureItemsValue is List<object> failureItems))
            {
                failureItems = new List<object>();
                job.resultData["failureItems"] = failureItems;
            }

            if (failureItems.Count >= failureItemLimit)
                return;

            failureItems.Add(new
            {
                skill = outcome.Skill,
                category = outcome.Category,
                probeMode = outcome.ProbeMode,
                error = outcome.Error,
                missingParams = outcome.MissingParams ?? Array.Empty<string>(),
                semanticWarnings = outcome.SemanticWarnings ?? Array.Empty<string>(),
                metadataWarnings = outcome.MetadataWarnings ?? Array.Empty<string>()
            });
        }

        private static void CompleteSmokeJob(SmokeRuntimeContext runtime)
        {
            var job = runtime?.Job;
            if (job == null)
                return;

            job.progress = 100;
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            job.currentStage = "completed";
            job.progressStage = "completed";
            job.resultSummary = BuildSmokeSummary(job);
            CompleteJob(job.jobId, job.resultSummary, job.resultData);
            CleanupSmokeRuntime(job.jobId);
        }

        private static string BuildSmokeSummary(BatchJobRecord job)
        {
            var total = GetResultInt(job, "totalSkills", 0);
            var completed = GetResultInt(job, "completedSkills", 0);
            var failures = GetResultInt(job, "failureCount", 0);
            var skipped = GetResultInt(job, "skippedCount", 0);
            var executed = GetResultInt(job, "executedCount", 0);
            var dryRun = GetResultInt(job, "dryRunCount", 0);
            return $"Smoke {completed}/{total} complete. {executed} executed, {dryRun} dry-run, {skipped} skipped, {failures} failed.";
        }

        private static void IncrementResultCounter(BatchJobRecord job, string key)
        {
            var current = GetResultInt(job, key, 0);
            job.resultData[key] = current + 1;
        }
    }
}

// Producer:Betsy
