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
    internal static partial class AsyncJobService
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
                ["expectedCycleId"] = (compilationStartsBefore >= 0 ? compilationStartsBefore : CompilationResultService.CompilationStartCount) + 1,
                ["requireCompilation"] = ServerAvailabilityHelper.AffectsScriptDomain(targetPath),
                ["forcedCompilationRequested"] = false,
                ["compileDeferredByPlayMode"] = ScriptDomainRefreshDriver.CompileDeferredByPlayMode,
                ["autoRefreshMode"] = ScriptDomainRefreshDriver.AutoRefreshMode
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
            BatchPersistence.FlushIfDirty();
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
                ["requireCompilation"] = requireCompilation,
                ["forcedCompilationRequested"] = false,
                ["compileDeferredByPlayMode"] = ScriptDomainRefreshDriver.CompileDeferredByPlayMode,
                ["autoRefreshMode"] = ScriptDomainRefreshDriver.AutoRefreshMode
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
            BatchPersistence.FlushIfDirty();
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
    }
}

// Producer:Betsy
