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
    [InitializeOnLoad]
    internal static class AsyncJobService
    {
        private const int TestStartTimeoutSeconds = 90;
        private const int MaxConcurrentActiveTestJobs = 1;
        internal const string SelfTestAssemblyPrefix = "UnitySkills.Tests.";

        private sealed class TestRuntimeContext
        {
            public TestRunnerApi Api;
            public TestCallbacks Callbacks;
            public IDisposable BackgroundScope;
        }

        private sealed class InternalTestRunnerState
        {
            public bool IsRunning;
            public int TaskIndex;
        }

        private sealed class SmokeRuntimeContext
        {
            public BatchJobRecord Job;
            public string[] Keys;
            public string[] MetadataIssues;
            public int FailureItemLimit;
        }

        private static readonly Dictionary<string, TestRuntimeContext> TestRuntimeJobs =
            new Dictionary<string, TestRuntimeContext>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, SmokeRuntimeContext> SmokeRuntimeJobs =
            new Dictionary<string, SmokeRuntimeContext>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, (Action<BatchJobRecord> update, Action cleanup)> TransientJobs =
            new Dictionary<string, (Action<BatchJobRecord>, Action)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Job kinds whose progress is driven by Unity's own main-thread event loop
        /// (compile guard + domain reload, PackageManager async Request polling, TestRunner
        /// callbacks, PlayMode state machine, BuildPipeline). <see cref="Wait"/> runs on that
        /// same main thread, so busy-waiting for these kinds only blocks the very loop they
        /// depend on to advance, and progress will never arrive.
        /// </summary>
        private static readonly HashSet<string> EngineDrivenJobKinds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "compile", "package", "test", "playmode", "play_capture", "build_player", "playmode_step", "component_invoke", "run_scenario"
        };

        /// <summary>Hard cap on the <see cref="Wait"/> blocking loop; callers needing to wait longer must switch to polling.</summary>
        internal const int MaxWaitTimeoutMs = 2000;

        private const int RefreshCompileGraceSeconds = 5;
        private const int MaxRefreshScriptPaths = 20;

        internal static bool? PlayModeOverrideForTests;

        static AsyncJobService()
        {
            try
            {
                // An asset import worker loads this assembly too, but the job table belongs to the main editor: a
                // worker that resumed jobs would drive them a second time and save its stale copy over batch_state.json.
                if (ImportWorkerGate.IsWorkerProcess)
                    return;

                BatchPersistence.EnsureLoaded();
                RecoverTestCallbacksAfterReload();
                EditorApplication.update += ProcessJobs;
                AssemblyReloadEvents.beforeAssemblyReload += StopTransientJobs;
                EditorApplication.quitting += StopTransientJobs;
            }
            catch (Exception ex)
            {
                Debug.LogError("[UnitySkills] AsyncJobService init failed: " + ex);
            }
        }

        private static void RecoverTestCallbacksAfterReload()
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var job in BatchPersistence.ListJobs(int.MaxValue))
            {
                if (job == null ||
                    !string.Equals(job.kind, "test", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(job.status, "reconnecting", StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrWhiteSpace(GetMetadataString(job, "runnerJobId")))
                {
                    continue;
                }

                try
                {
                    RegisterTestCallbacks(job);
                    job.metadata["reconnectStartedAt"] = now;
                    Transition(job, "running", "reconnected", 10,
                        $"Reconnected to {GetMetadataString(job, "testMode", "EditMode")} tests after domain reload.",
                        "test_recovery");
                    BatchPersistence.FlushIfDirty();
                }
                catch (Exception ex)
                {
                    FailJob(job.jobId, $"Failed to reconnect test callbacks: {ex.Message}", "failed_reconnect");
                }
            }
        }

        private static void RegisterTestCallbacks(BatchJobRecord job)
        {
            if (job == null || TestRuntimeJobs.ContainsKey(job.jobId))
                return;

            var api = ScriptableObject.CreateInstance<TestRunnerApi>();
            var callbacks = new TestCallbacks(job.jobId);
            api.RegisterCallbacks(callbacks);
            bool isPlayMode = string.Equals(GetMetadataString(job, "testMode", "EditMode"), "PlayMode", StringComparison.OrdinalIgnoreCase);
            TestRuntimeJobs[job.jobId] = new TestRuntimeContext
            {
                Api = api,
                Callbacks = callbacks,
                BackgroundScope = isPlayMode ? EditorBackgroundKeepAlive.AcquireExecutionScope("playmode_tests") : null
            };
        }

        internal static BatchJobRecord CreateJob(
            string kind,
            string currentStage,
            string resultSummary,
            bool canCancel,
            Dictionary<string, object> metadata = null,
            Dictionary<string, object> resultData = null)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var job = new BatchJobRecord
            {
                jobId = Guid.NewGuid().ToString("N").Substring(0, 8),
                kind = kind,
                status = "queued",
                progress = 0,
                currentStage = currentStage,
                progressStage = currentStage,
                startedAt = now,
                updatedAt = now,
                resultSummary = resultSummary,
                canCancel = canCancel,
                metadata = metadata ?? new Dictionary<string, object>(),
                resultData = resultData ?? new Dictionary<string, object>()
            };

            job.progressEvents.Add(new BatchJobProgressEvent
            {
                timestamp = now,
                progress = 0,
                stage = currentStage,
                description = resultSummary
            });
            AddLog(job, "info", currentStage, resultSummary, "job_created");
            BatchPersistence.UpsertJob(job);
            BatchPersistence.FlushIfDirty();
            return job;
        }

        internal static BatchJobRecord StartTransientJob(string kind, string summary,
            Action<BatchJobRecord> update, Action cleanup = null)
        {
            var job = CreateJob(kind, "queued", summary, true,
                metadata: new Dictionary<string, object> { ["transient"] = true });
            TransientJobs.Add(job.jobId, (update, cleanup));
            return job;
        }

        private static void CleanupTransientJob(string jobId)
        {
            if (!TransientJobs.TryGetValue(jobId, out var runtime))
                return;
            TransientJobs.Remove(jobId);
            try { runtime.cleanup?.Invoke(); }
            catch (Exception ex) { SkillsLogger.LogWarning($"Job {jobId} cleanup failed: {ex.GetBaseException().Message}"); }
        }

        private static void StopTransientJobs()
        {
            foreach (string id in TransientJobs.Keys.ToArray())
            {
                CleanupTransientJob(id);
                FailJob(id, "The editor reloaded or closed before this job finished.", "interrupted");
            }

            foreach (var runtime in TestRuntimeJobs.Values)
            {
                var scope = runtime?.BackgroundScope;
                if (runtime != null)
                    runtime.BackgroundScope = null;
                scope?.Dispose();
            }
        }

        internal static BatchJobRecord StartScriptMutationJob(
            string operation,
            string targetPath,
            bool checkCompile,
            int diagnosticLimit,
            bool supportsDiagnostics = true, long requestStartedUtcTicks = 0, int compilationStartsBefore = -1)
        {
            var metadata = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = operation ?? "script_mutation",
                ["scriptPath"] = targetPath ?? string.Empty,
                ["checkCompile"] = checkCompile,
                ["diagnosticLimit"] = diagnosticLimit,
                ["supportsDiagnostics"] = supportsDiagnostics,
                ["diagnosticsScope"] = "project",
                ["scriptPaths"] = new[] { targetPath ?? string.Empty },
                ["refreshStartedUtcTicks"] = requestStartedUtcTicks > 0 ? requestStartedUtcTicks : DateTime.UtcNow.Ticks,
                ["expectedCycleId"] = (compilationStartsBefore >= 0 ? compilationStartsBefore : CompilationResultService.CompilationStartCount) + 1
            };

            var job = CreateJob(
                "compile",
                ServerAvailabilityHelper.IsCompilationInProgress() ? "waiting_domain_reload" : "mutation_applied",
                $"Script operation '{operation}' accepted.",
                canCancel: false,
                metadata: metadata,
                resultData: new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["path"] = targetPath ?? string.Empty,
                    ["operation"] = operation ?? "script_mutation"
                });

            job.status = ServerAvailabilityHelper.IsCompilationInProgress() ? "waiting_domain_reload" : "running";
            job.progress = ServerAvailabilityHelper.IsCompilationInProgress() ? 35 : 10;
            job.progressStage = job.currentStage;
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            BatchPersistence.UpsertJob(job);
            return job;
        }

        /// <summary>
        /// The compile job asset_refresh returns when its refresh starts a script compilation. It settles on the first
        /// compilation that finishes after <paramref name="refreshStartedUtcTicks"/> (failed on errors, which are
        /// project-wide), or completes with compiled:false when none follows within the grace period.
        /// </summary>
        internal static BatchJobRecord StartRefreshCompileJob(IEnumerable<string> scriptPaths, long refreshStartedUtcTicks, int diagnosticLimit = 20, int compilationStartsBefore = -1,
            string operation = "asset_refresh", bool requireCompilation = false)
        {
            var metadata = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = operation,
                ["scriptPath"] = string.Empty,
                ["scriptPaths"] = (scriptPaths ?? Enumerable.Empty<string>()).Take(MaxRefreshScriptPaths).ToArray(),
                ["diagnosticsScope"] = "project",
                ["checkCompile"] = true,
                ["supportsDiagnostics"] = true,
                ["diagnosticLimit"] = diagnosticLimit,
                ["compileGraceSeconds"] = RefreshCompileGraceSeconds,
                ["refreshStartedUtcTicks"] = refreshStartedUtcTicks,
                ["expectedCycleId"] = (compilationStartsBefore >= 0 ? compilationStartsBefore : CompilationResultService.CompilationStartCount) + 1,
                ["requireCompilation"] = requireCompilation
            };

            bool compiling = ServerAvailabilityHelper.IsCompilationInProgress();
            var job = CreateJob(
                "compile",
                compiling ? "waiting_domain_reload" : "refresh_applied",
                "Asset refresh accepted; waiting for the script compilation it started.",
                canCancel: false,
                metadata: metadata,
                resultData: new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["operation"] = operation
                });

            job.status = compiling ? "waiting_domain_reload" : "running";
            job.progress = compiling ? 35 : 10;
            job.progressStage = job.currentStage;
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            BatchPersistence.UpsertJob(job);
            return job;
        }

        internal static BatchJobRecord StartPackageJob(string operation, string packageId, string version = null)
        {
            var metadata = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = operation ?? string.Empty,
                ["packageId"] = packageId ?? string.Empty,
                ["version"] = version ?? string.Empty,
                ["refreshRequested"] = false
            };

            var summary = operation == "refresh"
                ? "Package refresh accepted."
                : $"Package operation '{operation}' accepted for {packageId}" + (string.IsNullOrEmpty(version) ? "." : $"@{version}.");

            var job = CreateJob(
                "package",
                "waiting_external",
                summary,
                canCancel: false,
                metadata: metadata,
                resultData: new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["operation"] = operation ?? string.Empty,
                    ["packageId"] = packageId ?? string.Empty,
                    ["version"] = version ?? string.Empty
                });

            job.status = "waiting_external";
            job.progress = 5;
            job.progressStage = job.currentStage;
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            BatchPersistence.UpsertJob(job);
            return job;
        }

        internal static bool IsSelfTestAssemblyName(string assemblyName)
        {
            if (string.IsNullOrWhiteSpace(assemblyName))
                return false;

            var trimmed = StripDllExtension(assemblyName.Trim());
            if (string.IsNullOrWhiteSpace(trimmed))
                return false;

            return string.Equals(trimmed, "UnitySkills.Tests", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith(SelfTestAssemblyPrefix, StringComparison.OrdinalIgnoreCase);
        }

        internal static string[] NormalizeAssemblyNames(string[] assemblyNames)
        {
            if (assemblyNames == null || assemblyNames.Length == 0)
                return null;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var normalized = new List<string>(assemblyNames.Length);
            foreach (var raw in assemblyNames)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                var candidate = StripDllExtension(raw.Trim()).Trim();
                if (string.IsNullOrWhiteSpace(candidate))
                    continue;

                if (seen.Add(candidate))
                    normalized.Add(candidate);
            }

            return normalized.Count > 0 ? normalized.ToArray() : null;
        }

        internal static string[] NormalizeCategoryNames(string[] categoryNames)
        {
            if (categoryNames == null || categoryNames.Length == 0)
                return null;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var normalized = new List<string>(categoryNames.Length);
            foreach (var raw in categoryNames)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                var candidate = raw.Trim();
                if (seen.Add(candidate))
                    normalized.Add(candidate);
            }

            return normalized.Count > 0 ? normalized.ToArray() : null;
        }

        private static readonly string[] MethodTestAttributeFullNames =
        {
            "NUnit.Framework.TestAttribute",
            "NUnit.Framework.TestCaseAttribute",
            "NUnit.Framework.TestCaseSourceAttribute",
            "NUnit.Framework.TheoryAttribute",
            "UnityEngine.TestTools.UnityTestAttribute"
        };

        private const string TypeTestAttributeFullName = "NUnit.Framework.TestFixtureAttribute";

        internal static string[] DiscoverTestAssembliesForMode(TestMode mode)
        {
            var wantEditor = mode == TestMode.EditMode;
            var assemblies = UnityEditor.Compilation.CompilationPipeline.GetAssemblies(UnityEditor.Compilation.AssembliesType.Editor);
            if (assemblies == null || assemblies.Length == 0)
                return Array.Empty<string>();

            var modeAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var asm in assemblies)
            {
                if (asm == null || string.IsNullOrWhiteSpace(asm.name))
                    continue;

                var isEditor = (asm.flags & UnityEditor.Compilation.AssemblyFlags.EditorAssembly) != 0;
                if (isEditor == wantEditor)
                    modeAssemblies.Add(asm.name);
            }

            if (modeAssemblies.Count == 0)
                return Array.Empty<string>();

            // Checking only nunit.framework.dll or TestRunner references pulls in non-test assemblies
            // with autoReferenced: true (e.g. UnitySkills.Editor, Unity.Timeline.Editor), so filter via TypeCache.
            var assembliesWithTests = CollectAssembliesWithTests();
            if (assembliesWithTests.Count == 0)
                return Array.Empty<string>();

            var discovered = new List<string>();
            foreach (var name in modeAssemblies)
            {
                if (assembliesWithTests.Contains(name))
                    discovered.Add(name);
            }

            return discovered.ToArray();
        }

        private static HashSet<string> CollectAssembliesWithTests()
        {
            var assembliesWithTests = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
            if (loadedAssemblies == null || loadedAssemblies.Length == 0)
                return assembliesWithTests;

            foreach (var fullName in MethodTestAttributeFullNames)
            {
                var attrType = FindLoadedType(loadedAssemblies, fullName);
                if (attrType == null)
                    continue;

                foreach (var method in TypeCache.GetMethodsWithAttribute(attrType))
                {
                    var asmName = method?.DeclaringType?.Assembly?.GetName()?.Name;
                    if (!string.IsNullOrWhiteSpace(asmName))
                        assembliesWithTests.Add(asmName);
                }
            }

            var fixtureAttrType = FindLoadedType(loadedAssemblies, TypeTestAttributeFullName);
            if (fixtureAttrType != null)
            {
                foreach (var type in TypeCache.GetTypesWithAttribute(fixtureAttrType))
                {
                    var asmName = type?.Assembly?.GetName()?.Name;
                    if (!string.IsNullOrWhiteSpace(asmName))
                        assembliesWithTests.Add(asmName);
                }
            }

            return assembliesWithTests;
        }

        private static Type FindLoadedType(System.Reflection.Assembly[] loadedAssemblies, string fullName)
        {
            foreach (var asm in loadedAssemblies)
            {
                if (asm == null)
                    continue;

                var type = asm.GetType(fullName, throwOnError: false);
                if (type != null)
                    return type;
            }

            return null;
        }

        internal static bool ResolveEffectiveAssemblyNames(
            TestMode mode,
            string[] requestedAssemblyNames,
            bool excludeSelfTests,
            Func<TestMode, string[]> testAssemblyProvider,
            out string[] effectiveAssemblyNames,
            out string error)
        {
            error = null;
            var normalizedRequested = NormalizeAssemblyNames(requestedAssemblyNames);
            if (normalizedRequested != null && normalizedRequested.Length > 0)
            {
                effectiveAssemblyNames = normalizedRequested;
                return true;
            }

            if (!excludeSelfTests)
            {
                effectiveAssemblyNames = null;
                return true;
            }

            var loaded = (testAssemblyProvider ?? DiscoverTestAssembliesForMode)(mode) ?? Array.Empty<string>();
            if (!loaded.Any(IsSelfTestAssemblyName))
            {
                effectiveAssemblyNames = null;
                return true;
            }

            var hostAssemblies = loaded
                .Where(name => !string.IsNullOrWhiteSpace(name) && !IsSelfTestAssemblyName(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (hostAssemblies.Length > 0)
            {
                effectiveAssemblyNames = hostAssemblies;
                return true;
            }

            effectiveAssemblyNames = null;
            error = $"Only UnitySkills self-test assemblies are loaded for {mode} and excludeSelfTests=true excluded them. Add host tests, pass excludeSelfTests=false, or specify assemblyNames explicitly.";
            return false;
        }

        private static string StripDllExtension(string assemblyName)
        {
            return assemblyName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? assemblyName.Substring(0, assemblyName.Length - 4)
                : assemblyName;
        }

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

        private static void ProcessCompileJob(BatchJobRecord job)
        {
            if (ServerAvailabilityHelper.IsCompilationInProgress())
            {
                Transition(job, "waiting_domain_reload", "compiling", 40, "Waiting for Unity compilation or asset refresh to finish.", "compile_wait");
                return;
            }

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
            var outcome = CompilationResultService.GetOutcomeForRequest(expectedCycle,
                GetMetadataLong(job, "refreshStartedUtcTicks", 0));
            if (outcome != null)
            {
                // A successful assembly compilation is usable only after a subsequent domain load.
                // Waiting longer cannot prove a reload; retain the truthful pending phase until it occurs.
                if (!outcome.HasErrors && outcome.AssemblyCount > 0 &&
                    CompilationResultService.DomainLoadedUtcTicks < outcome.FinishedAtUtcTicks)
                {
                    Transition(job, "waiting_domain_reload", "reload_pending", 80,
                        "Compilation succeeded; waiting for proof that Unity loaded the new script domain.", "compile_reload_wait");
                    return;
                }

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
                Transition(job, "waiting_domain_reload", "waiting_play_mode_exit", 30, "Unity may defer script compilation until Play Mode exits.", "compile_play_mode_wait");
                return;
            }

            if (now - Math.Max(job.startedAt, GetMetadataLong(job, "graceAnchor", 0)) < graceSeconds)
            {
                Transition(job, "running", "stabilizing", 20, "Waiting for the refresh to start a script compilation.", "compile_stabilizing");
                return;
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
                    ["nextAction"] = "No script compilation ran after the refresh, so the loaded scripts are unchanged. If you edited a script, check it is saved under Assets/ (or a local package), then call asset with action=refresh again."
                }
            };
            if (GetMetadataBool(job, "requireCompilation", false))
                FailJob(job.jobId, "No script compilation was observed for the requested cycle.", "no_compilation", noCompileResult);
            else
                CompleteJob(job.jobId, $"'{operation}' completed; no script compilation ran.", noCompileResult);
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

        private static void AddLog(BatchJobRecord job, string level, string stage, string message, string code)
        {
            job.logs.Add(new BatchJobLogEntry
            {
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                level = level,
                stage = stage,
                message = message,
                code = code
            });
        }

        private static bool TryGetCompilationHasErrors(Dictionary<string, object> compilation)
        {
            if (compilation == null)
                return false;

            if (compilation.TryGetValue("hasErrors", out var value))
            {
                if (value is bool boolValue)
                    return boolValue;
                if (bool.TryParse(value?.ToString(), out var parsed))
                    return parsed;
            }

            return false;
        }

        private static bool TryGetInternalTestRunnerState(string runnerJobId, out InternalTestRunnerState state)
        {
            state = null;
            if (string.IsNullOrWhiteSpace(runnerJobId))
                return false;

            try
            {
                var assembly = typeof(TestRunnerApi).Assembly;
                var holderType = assembly.GetType("UnityEditor.TestTools.TestRunner.TestRun.TestJobDataHolder");
                if (holderType == null)
                    return false;

                var instanceProperty = holderType.GetProperty("instance", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                var holder = instanceProperty?.GetValue(null);
                if (holder == null)
                    return false;

                var testRunsField = holderType.GetField("TestRuns", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (!(testRunsField?.GetValue(holder) is System.Collections.IEnumerable testRuns))
                    return false;

                foreach (var testRun in testRuns)
                {
                    if (testRun == null)
                        continue;

                    var testRunType = testRun.GetType();
                    var guidField = testRunType.GetField("guid", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    var guid = guidField?.GetValue(testRun)?.ToString();
                    if (!string.Equals(guid, runnerJobId, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var isRunningField = testRunType.GetField("isRunning", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    var taskIndexField = testRunType.GetField("taskIndex", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

                    state = new InternalTestRunnerState
                    {
                        IsRunning = isRunningField != null && Convert.ToBoolean(isRunningField.GetValue(testRun)),
                        TaskIndex = taskIndexField != null ? Convert.ToInt32(taskIndexField.GetValue(testRun)) : 0
                    };
                    return true;
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        private static string MapInternalTestRunnerStage(int taskIndex)
        {
            switch (taskIndex)
            {
                case 0:
                    return "save_modified_scenes";
                case 1:
                    return "register_cleanup_verification";
                case 2:
                    return "save_undo_index";
                case 3:
                    return "build_test_tree";
                case 4:
                    return "prebuild_setup";
                case 5:
                    return "execute_tests";
                case 6:
                    return "perform_undo";
                case 7:
                    return "cleanup_verification";
                default:
                    return "starting";
            }
        }

        private static int MapInternalTestRunnerProgress(int taskIndex)
        {
            switch (taskIndex)
            {
                case 0:
                    return 2;
                case 1:
                    return 4;
                case 2:
                    return 6;
                case 3:
                    return 10;
                case 4:
                    return 20;
                case 5:
                    return 30;
                case 6:
                    return 92;
                case 7:
                    return 94;
                default:
                    return 1;
            }
        }

        private static string BuildInternalTestRunnerSummary(string stage, int taskIndex)
        {
            switch (taskIndex)
            {
                case 0:
                    return "Unity Test Runner is checking for unsaved scene changes.";
                case 1:
                    return "Unity Test Runner is preparing cleanup verification.";
                case 2:
                    return "Unity Test Runner is capturing the Undo baseline.";
                case 3:
                    return "Unity Test Runner is building the test tree.";
                case 4:
                    return "Unity Test Runner is running prebuild setup.";
                case 5:
                    return "Unity Test Runner has started executing tests.";
                case 6:
                    return "Unity Test Runner is reverting scene changes after the run.";
                case 7:
                    return "Unity Test Runner is finalizing cleanup verification.";
                default:
                    return $"Unity Test Runner is preparing the run ({stage}).";
            }
        }

        private static int GetResultInt(BatchJobRecord job, string key, int defaultValue)
        {
            if (job?.resultData == null || !job.resultData.TryGetValue(key, out var value) || value == null)
                return defaultValue;

            if (value is int intValue)
                return intValue;
            if (value is long longValue)
                return (int)longValue;
            return int.TryParse(value.ToString(), out var parsed) ? parsed : defaultValue;
        }

        private static string GetMetadataString(BatchJobRecord job, string key, string defaultValue = "")
        {
            if (job?.metadata == null || !job.metadata.TryGetValue(key, out var value) || value == null)
                return defaultValue;

            return value.ToString();
        }

        private static int GetMetadataInt(BatchJobRecord job, string key, int defaultValue)
        {
            if (job?.metadata == null || !job.metadata.TryGetValue(key, out var value) || value == null)
                return defaultValue;

            if (value is int intValue)
                return intValue;
            if (value is long longValue)
                return (int)longValue;
            return int.TryParse(value.ToString(), out var parsed) ? parsed : defaultValue;
        }

        private static long GetMetadataLong(BatchJobRecord job, string key, long defaultValue)
        {
            if (job?.metadata == null || !job.metadata.TryGetValue(key, out var value) || value == null)
                return defaultValue;

            if (value is long longValue)
                return longValue;
            if (value is int intValue)
                return intValue;
            return long.TryParse(value.ToString(), out var parsed) ? parsed : defaultValue;
        }

        private static bool GetMetadataBool(BatchJobRecord job, string key, bool defaultValue)
        {
            if (job?.metadata == null || !job.metadata.TryGetValue(key, out var value) || value == null)
                return defaultValue;

            if (value is bool boolValue)
                return boolValue;
            return bool.TryParse(value.ToString(), out var parsed) ? parsed : defaultValue;
        }

        private static bool IsTerminal(string status)
        {
            return status == "completed" || status == "failed" || status == "cancelled";
        }

        private static string[] GetMetadataStringArray(BatchJobRecord job, string key)
        {
            if (job?.metadata == null || !job.metadata.TryGetValue(key, out var value) || value == null)
                return Array.Empty<string>();

            if (value is string[] stringArray)
                return stringArray;

            if (value is IEnumerable<object> objectArray)
                return objectArray.Select(item => item?.ToString()).Where(item => !string.IsNullOrWhiteSpace(item)).ToArray();

            return Array.Empty<string>();
        }

        private static string BuildTestProgressSummary(int passedTests, int failedTests, int skippedTests, int inconclusiveTests, int otherTests)
        {
            var segments = new List<string>
            {
                $"{passedTests} passed"
            };

            if (failedTests > 0)
                segments.Add($"{failedTests} failed");
            if (skippedTests > 0)
                segments.Add($"{skippedTests} skipped");
            if (inconclusiveTests > 0)
                segments.Add($"{inconclusiveTests} inconclusive");
            if (otherTests > 0)
                segments.Add($"{otherTests} other");

            return string.Join(", ", segments) + ".";
        }

        private static string BuildCompletedTestSummary(int totalTests, int passedTests, int failedTests, int skippedTests, int inconclusiveTests, int otherTests)
        {
            var segments = new List<string> { $"{passedTests}/{totalTests} passed" };
            if (failedTests > 0)
                segments.Add($"{failedTests} failed");
            if (skippedTests > 0)
                segments.Add($"{skippedTests} skipped");
            if (inconclusiveTests > 0)
                segments.Add($"{inconclusiveTests} inconclusive");
            if (otherTests > 0)
                segments.Add($"{otherTests} other");
            return "Test run completed: " + string.Join(", ", segments) + ".";
        }

        private sealed class TestCallbacks : IErrorCallbacks
        {
            private readonly string _jobId;
            private bool _acceptedRun;
            private int _passedTests;
            private int _failedTests;
            private int _skippedTests;
            private int _inconclusiveTests;
            private int _otherTests;

            public TestCallbacks(string jobId)
            {
                _jobId = jobId;
            }

            public bool HasAcceptedRun => _acceptedRun;

            public void RunStarted(ITestAdaptor testsToRun)
            {
                if (!ShouldHandleCallback(testsToRun))
                    return;

                UpdateTestRunStarted(_jobId, CountTests(testsToRun));
            }

            public void RunFinished(ITestResultAdaptor result)
            {
                if (!ShouldHandleCallback(result?.Test))
                    return;

                var job = BatchPersistence.GetJob(_jobId);
                var noTestsMatched = false;
                if (job != null && !IsTerminal(job.status))
                {
                    CountResultOutcomes(result, out var totalTests, out var passedTests, out var failedTests, out var skippedTests, out var inconclusiveTests, out var otherTests);
                    var failedNames = new List<string>();
                    var failedDetails = new List<object>();
                    CollectFailedTestNames(result, failedNames);
                    CollectFailedTestDetails(result, failedDetails);

                    job.resultData["totalTests"] = totalTests;
                    job.resultData["passedTests"] = passedTests;
                    job.resultData["failedTests"] = failedTests;
                    job.resultData["skippedTests"] = skippedTests;
                    job.resultData["inconclusiveTests"] = inconclusiveTests;
                    job.resultData["otherTests"] = otherTests;
                    job.resultData["failedTestNames"] = failedNames;
                    job.resultData["failedTestDetails"] = failedDetails;
                    BatchPersistence.UpsertJob(job);
                    noTestsMatched = totalTests == 0 &&
                                     !string.IsNullOrWhiteSpace(GetMetadataString(job, "filter"));
                }

                if (noTestsMatched)
                {
                    FailJob(_jobId,
                        $"No tests matched filter '{GetMetadataString(job, "filter")}'.",
                        "failed_no_tests_matched");
                    CleanupTestRuntime(_jobId);
                    return;
                }

                CompleteTestRun(_jobId);
            }

            public void TestStarted(ITestAdaptor test)
            {
            }

            public void OnError(string message)
            {
                if (!ShouldHandleCallback())
                    return;

                FailJob(_jobId,
                    string.IsNullOrWhiteSpace(message) ? "Unity Test Runner failed to start." : message,
                    "failed_test_runner");
                CleanupTestRuntime(_jobId);
            }

            public void TestFinished(ITestResultAdaptor result)
            {
                if (!ShouldHandleCallback(result?.Test))
                    return;

                if (result?.Test == null || result.Test.IsSuite)
                    return;

                string failedTestName = null;
                switch (result.TestStatus.ToString())
                {
                    case "Passed":
                        _passedTests++;
                        break;
                    case "Failed":
                        _failedTests++;
                        failedTestName = result.Test.FullName;
                        break;
                    case "Skipped":
                        _skippedTests++;
                        break;
                    case "Inconclusive":
                        _inconclusiveTests++;
                        break;
                    default:
                        _otherTests++;
                        break;
                }

                UpdateTestFinished(
                    _jobId,
                    _passedTests,
                    _failedTests,
                    _skippedTests,
                    _inconclusiveTests,
                    _otherTests,
                    failedTestName);
            }

            private bool ShouldHandleCallback(ITestAdaptor test = null)
            {
                if (_acceptedRun)
                    return true;

                var job = BatchPersistence.GetJob(_jobId);
                if (job == null || IsTerminal(job.status))
                    return false;

                var reconnectStartedAt = GetMetadataLong(job, "reconnectStartedAt", 0);
                if (reconnectStartedAt > 0 &&
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds() - reconnectStartedAt > 30)
                    return false;

                var filter = GetMetadataString(job, "filter");
                if (test != null && !string.IsNullOrWhiteSpace(filter) && !TestTreeMatchesFilter(test, filter))
                    return false;

                _acceptedRun = true;
                if (job?.metadata != null && job.metadata.Remove("reconnectStartedAt"))
                    BatchPersistence.UpsertJob(job);
                return true;
            }

            private static bool TestTreeMatchesFilter(ITestAdaptor test, string filter)
            {
                if (test == null)
                    return false;

                if (!test.IsSuite)
                {
                    var pattern = $@"(^|\.){System.Text.RegularExpressions.Regex.Escape(filter)}($|\.)";
                    return System.Text.RegularExpressions.Regex.IsMatch(test.FullName ?? string.Empty, pattern);
                }

                return (test.Children ?? Enumerable.Empty<ITestAdaptor>())
                    .Any(child => TestTreeMatchesFilter(child, filter));
            }

            private static int CountTests(ITestAdaptor test)
            {
                if (test == null)
                    return 0;

                if (!test.IsSuite)
                    return 1;

                return (test.Children ?? Enumerable.Empty<ITestAdaptor>()).Sum(CountTests);
            }

            private static void CollectFailedTestNames(ITestResultAdaptor result, List<string> failedNames)
            {
                if (result?.Test == null || failedNames == null)
                    return;

                if (!result.Test.IsSuite)
                {
                    if (string.Equals(result.TestStatus.ToString(), "Failed", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(result.FullName) &&
                        !failedNames.Contains(result.FullName))
                    {
                        failedNames.Add(result.FullName);
                    }

                    return;
                }

                foreach (var child in result.Children ?? Enumerable.Empty<ITestResultAdaptor>())
                    CollectFailedTestNames(child, failedNames);
            }

            private static void CollectFailedTestDetails(ITestResultAdaptor result, List<object> failedDetails)
            {
                if (result?.Test == null || failedDetails == null)
                    return;

                if (!result.Test.IsSuite)
                {
                    if (string.Equals(result.TestStatus.ToString(), "Failed", StringComparison.OrdinalIgnoreCase))
                    {
                        failedDetails.Add(new Dictionary<string, object>
                        {
                            ["name"] = result.FullName ?? string.Empty,
                            ["resultState"] = result.ResultState ?? string.Empty,
                            ["message"] = result.Message ?? string.Empty,
                            ["stackTrace"] = result.StackTrace ?? string.Empty,
                            ["durationSeconds"] = result.Duration,
                            ["output"] = result.Output ?? string.Empty
                        });
                    }

                    return;
                }

                foreach (var child in result.Children ?? Enumerable.Empty<ITestResultAdaptor>())
                    CollectFailedTestDetails(child, failedDetails);
            }

            private static void CountResultOutcomes(
                ITestResultAdaptor result,
                out int totalTests,
                out int passedTests,
                out int failedTests,
                out int skippedTests,
                out int inconclusiveTests,
                out int otherTests)
            {
                totalTests = 0;
                passedTests = 0;
                failedTests = 0;
                skippedTests = 0;
                inconclusiveTests = 0;
                otherTests = 0;

                CountResultOutcomesRecursive(result, ref totalTests, ref passedTests, ref failedTests, ref skippedTests, ref inconclusiveTests, ref otherTests);
            }

            private static void CountResultOutcomesRecursive(
                ITestResultAdaptor result,
                ref int totalTests,
                ref int passedTests,
                ref int failedTests,
                ref int skippedTests,
                ref int inconclusiveTests,
                ref int otherTests)
            {
                if (result?.Test == null)
                    return;

                if (!result.Test.IsSuite)
                {
                    totalTests++;
                    switch (result.TestStatus.ToString())
                    {
                        case "Passed":
                            passedTests++;
                            break;
                        case "Failed":
                            failedTests++;
                            break;
                        case "Skipped":
                            skippedTests++;
                            break;
                        case "Inconclusive":
                            inconclusiveTests++;
                            break;
                        default:
                            otherTests++;
                            break;
                    }

                    return;
                }

                foreach (var child in result.Children ?? Enumerable.Empty<ITestResultAdaptor>())
                {
                    CountResultOutcomesRecursive(child, ref totalTests, ref passedTests, ref failedTests, ref skippedTests, ref inconclusiveTests, ref otherTests);
                }
            }
        }
    }
}

// Producer:Betsy
