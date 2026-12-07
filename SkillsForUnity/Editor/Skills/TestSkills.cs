using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace UnitySkills
{
    /// <summary>
    /// Test Runner related skills.
    /// </summary>
    public static class TestSkills
    {
        private const string TestDiscoveryMode = "unity_test_runner_async_cache";
        private const string TestDiscoveryJobKind = "test_discovery";

        internal sealed class SmokeOutcome
        {
            public bool ReadOnly;
            public string RiskLevel;
            public string Skill;
            public string Category;
            public string ProbeMode;
            public string Status;
            public bool? Valid;
            public string Error;
            public string[] MissingParams;
            public string[] SemanticWarnings;
            public string[] MetadataWarnings;
        }

        [UnitySkill("test", "Run or discover Unity tests, inspect test jobs, and generate editor or runtime test scripts.",
            Category = SkillCategory.Test, Operation = SkillOperation.Execute | SkillOperation.Query | SkillOperation.Analyze | SkillOperation.Create,
            Tags = new[] { "test", "nunit", "editmode", "playmode", "job" })]
        [SkillAction("run", "Run Unity tests asynchronously. Returns a platform jobId immediately. Poll with job:status/job:wait or test:result(jobId). Supports assemblyNames/categoryNames filtering and excludes UnitySkills self-tests by default unless assemblyNames is provided.",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, SupportsDryRun = false,
            Params = new[] { "testMode", "filter", "assemblyNames", "categoryNames", "excludeSelfTests" },
            Outputs = new[] { "jobId", "testMode", "assemblyNames", "categoryNames", "excludeSelfTests", "message" })]
        [SkillAction("run_by_name", "Run specific tests by class or method name. Returns a unified jobId.",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, SupportsDryRun = false,
            Params = new[] { "testName", "testMode" }, RequiredParams = new[] { "testName" },
            Outputs = new[] { "jobId", "testName", "testMode" })]
        [SkillAction("list", "List available tests via Unity Test Runner async discovery. Returns pendingDiscovery=true + discoveryJobId on first call (cache miss) — poll test:discovery_result(jobId) then retry test:list. limit caps how many tests are returned (default 100); count is the number returned, total is how many were discovered, and truncated=true means raise limit to see the rest.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "testMode", "limit" },
            Outputs = new[] { "testMode", "count", "total", "truncated", "tests", "pendingDiscovery", "discoveryJobId", "discoveryStatus" })]
        [SkillAction("summary", "Get aggregated test summary across all runs",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "totalRuns", "completedRuns", "totalPassed", "totalFailed", "totalSkipped", "totalInconclusive", "totalOther", "allFailedTests" })]
        [SkillAction("result", "Get the result of a test run. Compatible wrapper over the unified job model.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "jobId" },
            RequiredParams = new[] { "jobId" },
            Outputs = new[] { "jobId", "status", "totalTests", "passedTests", "failedTests", "skippedTests", "inconclusiveTests", "otherTests", "failedTestNames", "failedTestDetails" })]
        [SkillAction("last_result", "Get the most recent test run result",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "jobId", "status", "total", "passed", "failed", "skipped", "inconclusive", "other", "failedNames" })]
        [SkillAction("discover", "Start asynchronous Unity Test Runner discovery and return a discovery jobId.",
            Operation = SkillOperation.Execute, SupportsDryRun = false, Params = new[] { "testMode" },
            Outputs = new[] { "jobId", "testMode", "message" })]
        [SkillAction("discovery_result", "Get the result of an asynchronous Unity Test Runner discovery job. limit caps how many tests are returned (default 100); count is the total discovered, returned is how many are in this response, and truncated=true means raise limit to see the rest.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "jobId", "limit" }, RequiredParams = new[] { "jobId" },
            Outputs = new[] { "jobId", "status", "count", "returned", "truncated", "tests" })]
        [SkillAction("list_categories", "List test categories via Unity Test Runner async discovery. Returns pendingDiscovery=true + discoveryJobId on first call (cache miss) — poll test:discovery_result(jobId) then retry.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "testMode" },
            Outputs = new[] { "count", "categories", "pendingDiscovery", "discoveryJobId", "discoveryStatus" })]
        [SkillAction("cancel", "Cancel a running test job if supported. Unity TestRunner itself does not provide a hard cancel.",
            Operation = SkillOperation.Execute, Params = new[] { "jobId" }, RequiredParams = new[] { "jobId" },
            Outputs = new[] { "cancelled" })]
        [SkillAction("smoke", "Run a reusable smoke test across registered skills. Executes safe read-only skills and dry-runs the rest for broad regression coverage.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "category", "nameContains", "excludeNamesCsv", "executeReadOnly", "includeMutating", "limit", "runAsync", "chunkSize", "failureItemLimit" },
            Outputs = new[] { "totalSkills", "executedCount", "dryRunCount", "failureCount", "results" })]
        [SkillAction("create_template", "Create an EditMode test script template and return a compile-monitor job.",
            Operation = SkillOperation.Create, MutatesAssets = true, MayTriggerReload = true,
            Params = new[] { "testName", "folder" }, RequiredParams = new[] { "testName" },
            Outputs = new[] { "path", "testName", "jobId", "serverAvailability" })]
        [SkillAction("create_playmode_template", "Create a PlayMode test script template and return a compile-monitor job.",
            Operation = SkillOperation.Create, MutatesAssets = true, MayTriggerReload = true,
            Params = new[] { "testName", "folder" }, RequiredParams = new[] { "testName" },
            Outputs = new[] { "path", "testName", "jobId", "serverAvailability" })]
        public static object ManageTests(string action,
            string testMode = "EditMode", string filter = null, [SkillParam("Optional test assembly names (without .dll) passed to Unity Filter.assemblyNames.")] string[] assemblyNames = null,
            [SkillParam("Optional NUnit category names passed to Unity Filter.categoryNames.")] string[] categoryNames = null, [SkillParam("When true (default) and assemblyNames is omitted, excludes UnitySkills.Tests.* assemblies if loaded.")] bool excludeSelfTests = true, string testName = null, int? limit = null,
            string jobId = null, string category = null, string nameContains = null, string excludeNamesCsv = null,
            bool executeReadOnly = true, bool includeMutating = true, bool runAsync = true, int chunkSize = 25,
            int failureItemLimit = 50, string folder = null)
        {
            switch (action?.ToLowerInvariant())
            {
                case "run":
                    return TestRun(testMode, filter, assemblyNames, categoryNames, excludeSelfTests);
                case "run_by_name":
                    return TestRunByName(testName, testMode);
                case "list":
                    return TestList(testMode, limit ?? 100);
                case "summary":
                    return TestGetSummary();
                case "result":
                    return TestGetResult(jobId);
                case "last_result":
                    return TestGetLastResult();
                case "discover":
                    return TestDiscoverStart(testMode);
                case "discovery_result":
                    return TestDiscoverGetResult(jobId, limit ?? 100);
                case "list_categories":
                    return TestListCategories(testMode);
                case "cancel":
                    return TestCancel(jobId);
                case "smoke":
                    return TestSmokeSkills(
                        category, nameContains, excludeNamesCsv, executeReadOnly, includeMutating, limit ?? 0,
                        runAsync, chunkSize, failureItemLimit);
                case "create_template":
                    return TestCreateEditMode(testName, folder ?? "Assets/Tests/Editor");
                case "create_playmode_template":
                    return TestCreatePlayMode(testName, folder ?? "Assets/Tests/Runtime");
                default:
                    return new { error = $"Unknown test action: {action}." };
            }
        }

        public static object TestRun(
            string testMode = "EditMode",
            string filter = null,
            string[] assemblyNames = null,
            string[] categoryNames = null,
            bool excludeSelfTests = true)
        {
            if (!AsyncJobService.TryStartTestJob(testMode, filter, assemblyNames, categoryNames, excludeSelfTests, out var job, out var error))
                return new { success = false, error };

            var effectiveAssemblies = job.resultData != null && job.resultData.TryGetValue("assemblyNames", out var resolvedAssemblies)
                ? resolvedAssemblies
                : AsyncJobService.NormalizeAssemblyNames(assemblyNames);
            var effectiveCategories = job.resultData != null && job.resultData.TryGetValue("categoryNames", out var resolvedCategories)
                ? resolvedCategories
                : AsyncJobService.NormalizeCategoryNames(categoryNames);

            return new
            {
                success = true,
                status = "accepted",
                jobId = job.jobId,
                kind = job.kind,
                testMode,
                filter,
                assemblyNames = effectiveAssemblies,
                categoryNames = effectiveCategories,
                excludeSelfTests,
                message = "Tests started. Use job:status/job:wait or test:result(jobId) to monitor progress."
            };
        }

        public static object TestGetResult(string jobId)
        {
            if (Validate.Required(jobId, "jobId") is object err)
                return err;

            var job = AsyncJobService.Get(jobId);
            if (job == null || job.kind != "test")
                return new { error = $"Test job not found: {jobId}" };

            return new
            {
                success = true,
                jobId,
                status = job.status,
                totalTests = GetResultInt(job, "totalTests"),
                passedTests = GetResultInt(job, "passedTests"),
                failedTests = GetResultInt(job, "failedTests"),
                skippedTests = GetResultInt(job, "skippedTests"),
                inconclusiveTests = GetResultInt(job, "inconclusiveTests"),
                otherTests = GetResultInt(job, "otherTests"),
                failedTestNames = GetResultStringList(job, "failedTestNames").ToArray(),
                failedTestDetails = GetResultValue(job, "failedTestDetails") ?? Array.Empty<object>(),
                elapsedSeconds = System.Math.Max(0, System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - job.startedAt),
                resultSummary = job.resultSummary,
                error = job.error
            };
        }

        public static object TestList(string testMode = "EditMode", int limit = 100)
        {
            var discovery = GetLatestCompletedDiscovery(testMode);
            if (discovery == null)
            {
                var started = StartTestDiscovery(testMode);
                return new
                {
                    success = true,
                    pendingDiscovery = true,
                    testMode,
                    discoveryMode = TestDiscoveryMode,
                    discoveryJobId = started.jobId,
                    discoveryStatus = started.status,
                    message = "No cached Unity Test Runner discovery result is available yet. Discovery has been started asynchronously; poll test:discovery_result(jobId) and retry test:list after it completes."
                };
            }

            var discoveredTests = GetDiscoveredTests(discovery);
            var tests = discoveredTests
                .Take(Mathf.Max(1, limit))
                .Select(test => new
                {
                    name = test.Name,
                    fullName = test.FullName,
                    runState = test.RunState
                })
                .ToArray();

            return new
            {
                success = true,
                testMode,
                // count is still the returned item count (v1 contract); truncation is reflected via total/truncated.
                count = tests.Length,
                total = discoveredTests.Count,
                truncated = discoveredTests.Count > tests.Length,
                discoveryMode = TestDiscoveryMode,
                tests
            };
        }

        public static object TestDiscoverStart(string testMode = "EditMode")
        {
            var job = StartTestDiscovery(testMode);
            return new
            {
                success = true,
                status = job.status,
                jobId = job.jobId,
                kind = job.kind,
                testMode,
                message = "Unity Test Runner discovery started. Poll with test:discovery_result(jobId)."
            };
        }

        public static object TestDiscoverGetResult(string jobId, int limit = 100)
        {
            if (Validate.Required(jobId, "jobId") is object err)
                return err;

            var job = BatchPersistence.GetJob(jobId);
            if (job == null || !string.Equals(job.kind, TestDiscoveryJobKind, StringComparison.OrdinalIgnoreCase))
                return new { error = $"Test discovery job not found: {jobId}" };

            var discoveredTests = GetDiscoveredTests(job);
            var tests = discoveredTests
                .Take(Mathf.Max(1, limit))
                .Select(test => new
                {
                    name = test.Name,
                    fullName = test.FullName,
                    runState = test.RunState,
                    categories = test.Categories ?? Array.Empty<string>()
                })
                .ToArray();

            return new
            {
                success = true,
                jobId,
                status = job.status,
                testMode = GetMetadataString(job, "testMode"),
                discoveryMode = TestDiscoveryMode,
                // count is still the pre-truncation total (v1 contract); truncation is reflected via returned/truncated.
                count = discoveredTests.Count,
                returned = tests.Length,
                truncated = discoveredTests.Count > tests.Length,
                tests,
                error = job.error
            };
        }

        public static object TestCancel(string jobId = null)
        {
            if (Validate.Required(jobId, "jobId") is object err)
                return err;

            var job = AsyncJobService.Cancel(jobId);
            if (job == null || job.kind != "test")
                return new { error = $"Test job not found: {jobId}" };

            return new
            {
                success = true,
                jobId = job.jobId,
                status = job.status,
                cancelled = job.status == "cancelled",
                note = "Unity TestRunnerApi does not support direct cancellation. The unified job layer only reports supported cancellation states.",
                warnings = job.warnings
            };
        }

        public static object TestRunByName(string testName, string testMode = "EditMode")
        {
            if (Validate.Required(testName, "testName") is object err)
                return err;

            if (!AsyncJobService.TryStartTestJob(testMode, testName, out var job, out var error))
                return new { success = false, error };

            return new
            {
                success = true,
                status = "accepted",
                jobId = job.jobId,
                testName,
                testMode
            };
        }

        public static object TestGetLastResult()
        {
            var last = EnumerateRealTestRuns(100)
                .OrderByDescending(job => job.startedAt)
                .FirstOrDefault();
            if (last == null)
                return new { error = "No test runs found" };

            return new
            {
                success = true,
                jobId = last.jobId,
                status = last.status,
                total = GetResultInt(last, "totalTests"),
                passed = GetResultInt(last, "passedTests"),
                failed = GetResultInt(last, "failedTests"),
                skipped = GetResultInt(last, "skippedTests"),
                inconclusive = GetResultInt(last, "inconclusiveTests"),
                other = GetResultInt(last, "otherTests"),
                failedNames = GetResultStringList(last, "failedTestNames").ToArray()
            };
        }

        public static object TestListCategories(string testMode = "EditMode")
        {
            var discovery = GetLatestCompletedDiscovery(testMode);
            if (discovery == null)
            {
                var started = StartTestDiscovery(testMode);
                return new
                {
                    success = true,
                    pendingDiscovery = true,
                    testMode,
                    discoveryMode = TestDiscoveryMode,
                    discoveryJobId = started.jobId,
                    discoveryStatus = started.status,
                    message = "No cached Unity Test Runner discovery result is available yet. Discovery has been started asynchronously; poll test:discovery_result(jobId) and retry test:list_categories after it completes."
                };
            }

            var categories = GetDiscoveredTests(discovery)
                .SelectMany(test => test.Categories ?? Array.Empty<string>())
                .Where(category => !string.IsNullOrWhiteSpace(category))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(category => category, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            return new
            {
                success = true,
                count = categories.Length,
                categories,
                discoveryMode = TestDiscoveryMode,
                note = categories.Length == 0
                    ? "No [Category] attributes were found in discovered tests."
                    : null
            };
        }

        public static object TestSmokeSkills(
            string category = null,
            string nameContains = null,
            string excludeNamesCsv = null,
            bool executeReadOnly = true,
            bool includeMutating = true,
            int limit = 0,
            bool runAsync = true,
            int chunkSize = 25,
            int failureItemLimit = 50)
        {
            if (!SkillParamUtil.TryParseOptionalEnum<SkillCategory>(category, "category", out _, out var categoryError))
                return categoryError;

            var request = BuildSmokeRequest(category, nameContains, excludeNamesCsv, includeMutating, limit);

            if (runAsync)
            {
                var job = AsyncJobService.StartSmokeJob(request.SelectedKeys, request.MetadataIssues, executeReadOnly, chunkSize, failureItemLimit);
                return new
                {
                    success = true,
                    status = "accepted",
                    jobId = job.jobId,
                    kind = job.kind,
                    totalSkills = request.SelectedKeys.Length,
                    filters = new
                    {
                        category,
                        nameContains,
                        excludeNames = request.ExcludedNames.OrderBy(name => name).ToArray(),
                        executeReadOnly,
                        includeMutating,
                        limit,
                        chunkSize,
                        failureItemLimit
                    },
                    message = "Smoke test job created. Use job:status/job:wait to monitor progress."
                };
            }

            var results = new List<object>(request.SelectedKeys.Length);
            int executedCount = 0;
            int dryRunCount = 0;
            int skippedCount = 0;
            int failureCount = 0;

            foreach (var key in request.SelectedKeys)
            {
                var outcome = EvaluateSmokeSkill(key, request.MetadataIssues, executeReadOnly);
                if (string.Equals(outcome.ProbeMode, "execute", StringComparison.OrdinalIgnoreCase))
                    executedCount++;
                else if (string.Equals(outcome.ProbeMode, "dryRun", StringComparison.OrdinalIgnoreCase))
                    dryRunCount++;

                if (string.Equals(outcome.Status, "error", StringComparison.OrdinalIgnoreCase))
                    failureCount++;

                if (string.Equals(outcome.Status, "skipped", StringComparison.OrdinalIgnoreCase) ||
                    (string.Equals(outcome.Status, "dryRun", StringComparison.OrdinalIgnoreCase) && !outcome.Valid.GetValueOrDefault(true)))
                {
                    skippedCount++;
                }

                results.Add(new
                {
                    skill = outcome.Skill,
                    category = outcome.Category,
                    readOnly = outcome.ReadOnly,
                    riskLevel = outcome.RiskLevel,
                    probeMode = outcome.ProbeMode,
                    status = outcome.Status,
                    valid = outcome.Valid,
                    missingParams = outcome.MissingParams ?? Array.Empty<string>(),
                    semanticWarnings = outcome.SemanticWarnings ?? Array.Empty<string>(),
                    metadataWarnings = outcome.MetadataWarnings ?? Array.Empty<string>(),
                    error = outcome.Error
                });
            }

            return new
            {
                success = failureCount == 0,
                totalSkills = request.SelectedKeys.Length,
                executedCount,
                dryRunCount,
                skippedCount,
                failureCount,
                filters = new
                {
                    category,
                    nameContains,
                    excludeNames = request.ExcludedNames.OrderBy(name => name).ToArray(),
                    executeReadOnly,
                    includeMutating,
                    limit
                },
                note = "Read-only skills with no required inputs are executed directly; all other skills are smoke-tested via dryRun with empty arguments.",
                results
            };
        }

        internal static SmokeOutcome EvaluateSmokeSkill(string key, string[] metadataIssues, bool executeReadOnly)
        {
            var outcome = new SmokeOutcome
            {
                Skill = key,
                ProbeMode = "skipped",
                Status = "skipped",
                Valid = false,
                MetadataWarnings = FindMetadataWarnings(metadataIssues, key)
            };
            if (!SkillRouter.TryResolvePermissionKey(key, out var skill, out var action) || (skill.HasActions && action == null))
            {
                outcome.Error = "The probe's skill or action is no longer available.";
                return outcome;
            }

            var policy = skill.ResolvePolicy(action);
            outcome.Category = skill.Category != SkillCategory.Uncategorized ? skill.Category.ToString() : null;
            outcome.ReadOnly = policy.ReadOnly;
            outcome.RiskLevel = policy.RiskLevel;
            if (SkillsSurfaceProfile.IsExcluded(policy))
            {
                outcome.Error = "The current surface profile excludes this action.";
                return outcome;
            }
            if (policy.MayTriggerReload)
            {
                outcome.Error = "MayTriggerReload. A domain reload would interrupt the remaining probes.";
                return outcome;
            }

            if (PackageManagerHelper.InstalledPackages != null && policy.RequiresPackages?.Length > 0)
            {
                var missingPackages = policy.RequiresPackages
                    .Where(packageId => !PackageManagerHelper.IsPackageInstalled(packageId))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (missingPackages.Length > 0)
                {
                    outcome.Error = $"Missing required package(s): {string.Join(", ", missingPackages)}";
                    return outcome;
                }
            }

            string body = action == null ? "{}" : new JObject { ["action"] = action.Action }.ToString(Formatting.None);
            var validation = SkillRouter.ValidateParameters(skill, body);
            bool canExecuteReadOnly = executeReadOnly && policy.ReadOnly &&
                (policy.RequiresInput == null || policy.RequiresInput.Length == 0) &&
                validation.MissingParams.Count == 0 && validation.TypeErrors.Count == 0;

            outcome.ProbeMode = canExecuteReadOnly ? "execute" : "dryRun";
            try
            {
                var response = canExecuteReadOnly
                    ? ExecuteSmokeProbe(skill, validation)
                    : JObject.Parse(SkillRouter.DryRun(skill.Name, body));
                outcome.Status = response["status"]?.ToString() ?? "unknown";
                outcome.Valid = response["valid"]?.Value<bool?>();
                outcome.Error = response["error"]?.ToString();
                outcome.MissingParams = response["validation"]?["missingParams"]?.ToObject<string[]>() ?? Array.Empty<string>();
                outcome.SemanticWarnings = response["validation"]?["warnings"]?.ToObject<string[]>() ?? Array.Empty<string>();
            }
            catch (Exception ex)
            {
                outcome.Status = "error";
                outcome.Error = $"Smoke test produced non-JSON response: {ex.Message}";
            }
            return outcome;
        }

        public static object TestCreateEditMode(string testName, string folder = "Assets/Tests/Editor")
        {
            if (Validate.Required(testName, "testName") is object nameErr) return nameErr;
            if (testName.Contains("/") || testName.Contains("\\") || testName.Contains(".."))
                return new { error = "testName must not contain path separators" };
            if (Validate.SafePath(folder, "folder") is object folderErr) return folderErr;
            if (!System.IO.Directory.Exists(folder)) System.IO.Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, testName + ".cs");
            if (System.IO.File.Exists(path)) return new { error = $"File already exists: {path}" };
            var content = $@"using NUnit.Framework;
using UnityEngine;

[TestFixture]
public class {testName}
{{
    [Test]
    public void SampleTest()
    {{
        Assert.Pass();
    }}
}}
";
            System.IO.File.WriteAllText(path, content, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(path);
            var job = AsyncJobService.StartScriptMutationJob("test_create_editmode", path.Replace("\\", "/"), true, 20);
            return new
            {
                success = true,
                status = "accepted",
                path,
                testName,
                jobId = job.jobId,
                serverAvailability = ServerAvailabilityHelper.CreateTransientUnavailableNotice(
                    $"Test script created: {path}. Unity may briefly reload the script domain.",
                    alwaysInclude: true)
            };
        }

        public static object TestCreatePlayMode(string testName, string folder = "Assets/Tests/Runtime")
        {
            if (Validate.Required(testName, "testName") is object nameErr) return nameErr;
            if (testName.Contains("/") || testName.Contains("\\") || testName.Contains(".."))
                return new { error = "testName must not contain path separators" };
            if (Validate.SafePath(folder, "folder") is object folderErr) return folderErr;
            if (!System.IO.Directory.Exists(folder)) System.IO.Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, testName + ".cs");
            if (System.IO.File.Exists(path)) return new { error = $"File already exists: {path}" };
            var content = $@"using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public class {testName}
{{
    [UnityTest]
    public IEnumerator SamplePlayModeTest()
    {{
        yield return null;
        Assert.Pass();
    }}
}}
";
            System.IO.File.WriteAllText(path, content, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(path);
            var job = AsyncJobService.StartScriptMutationJob("test_create_playmode", path.Replace("\\", "/"), true, 20);
            return new
            {
                success = true,
                status = "accepted",
                path,
                testName,
                jobId = job.jobId,
                serverAvailability = ServerAvailabilityHelper.CreateTransientUnavailableNotice(
                    $"Test script created: {path}. Unity may briefly reload the script domain.",
                    alwaysInclude: true)
            };
        }

        public static object TestGetSummary()
        {
            var runs = EnumerateRealTestRuns(200).ToList();
            return new
            {
                success = true,
                totalRuns = runs.Count,
                completedRuns = runs.Count(r => r.status == "completed"),
                totalPassed = runs.Sum(r => GetResultInt(r, "passedTests")),
                totalFailed = runs.Sum(r => GetResultInt(r, "failedTests")),
                totalSkipped = runs.Sum(r => GetResultInt(r, "skippedTests")),
                totalInconclusive = runs.Sum(r => GetResultInt(r, "inconclusiveTests")),
                totalOther = runs.Sum(r => GetResultInt(r, "otherTests")),
                allFailedTests = runs
                    .SelectMany(r => GetResultStringList(r, "failedTestNames"))
                    .Distinct()
                    .ToArray()
            };
        }

        private static JObject ExecuteSmokeProbe(SkillRouter.SkillInfo skill, SkillRouter.ParameterValidationResult validation)
        {
            using (BatchPersistence.BeginTransientScope())
            {
                if (validation.UnknownParams.Count > 0)
                {
                    return JObject.FromObject(new
                    {
                        status = "error",
                        error = $"Unknown parameters: {validation.UnknownParams.Count}"
                    });
                }

                if (validation.MissingParams.Count > 0)
                {
                    return JObject.FromObject(new
                    {
                        status = "dryRun",
                        valid = false,
                        validation = new
                        {
                            missingParams = validation.MissingParams.ToArray(),
                            semanticErrors = validation.SemanticErrors.ToArray(),
                            warnings = validation.Warnings.ToArray()
                        }
                    });
                }

                if (validation.TypeErrors.Count > 0 || validation.SemanticErrors.Count > 0)
                {
                    return JObject.FromObject(new
                    {
                        status = "dryRun",
                        valid = false,
                        validation = new
                        {
                            missingParams = validation.MissingParams.ToArray(),
                            typeErrors = validation.TypeErrors.ToArray(),
                            semanticErrors = validation.SemanticErrors.ToArray(),
                            warnings = validation.Warnings.ToArray()
                        }
                    });
                }

                try
                {
                    var result = skill.Method.Invoke(null, validation.InvokeArgs);
                    if (SkillResultHelper.TryGetError(result, out var errorText))
                    {
                        if (IsExpectedMissingSceneFixture(validation.EffectivePolicy.PermissionKey, errorText))
                        {
                            return JObject.FromObject(new
                            {
                                status = "skipped",
                                error = $"Scene fixture unavailable: {errorText}"
                            });
                        }

                        if (IsUnsupportedPackageVersion(result))
                        {
                            return JObject.FromObject(new
                            {
                                status = "skipped",
                                error = $"Unsupported package version: {errorText}"
                            });
                        }

                        return JObject.FromObject(new
                        {
                            status = "error",
                            error = errorText
                        });
                    }

                    return JObject.FromObject(new
                    {
                        status = "success"
                    });
                }
                catch (Exception ex)
                {
                    var actual = ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null
                        ? tie.InnerException
                        : ex;

                    return JObject.FromObject(new
                    {
                        status = "error",
                        error = actual.Message
                    });
                }
            }
        }

        /// <summary>
        /// What these errors mean is "the thing this read-only skill is supposed to report doesn't exist in
        /// this project/scene/mode", not "the skill is broken". A clean project has no CinemachineBrain, no
        /// NetworkManager, and isn't in PlayMode — a skill like that can only decline to answer; counting that
        /// as a smoke-test failure would drown out the failures that actually matter.
        ///
        /// <para>Matched on skill + a specific error phrase together, never on skill name alone: an entry keyed
        /// only by name would swallow every future regression in that skill. Anything else the skill says —
        /// NullReferenceException, a changed error message, a different code path — still counts as a failure.
        /// This is also why the whitelist is only consulted when "an error object was returned", not inside the
        /// exception handler above: throwing an exception is never an expected environmental answer, it's the
        /// skill failing to produce an answer at all.</para>
        /// </summary>
        private static readonly Dictionary<string, string[]> _expectedMissingFixtureMarkers =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            // No Cinemachine rig in the scene.
            ["cinemachine_rig:brain"] = new[] { "No Main Camera", "No CinemachineBrain" },
            ["cinemachine:get_info"] = new[] { "GameObject not found" },
            // No NetworkManager in the scene (NGO is installed but not set up yet). netcode:status and
            // netcode:transport_info also report a missing manager first; transport_info's second gate
            // ("NetworkTransport not assigned") is the same kind of "missing", just one level down.
            ["netcode:get_info"] = new[] { "NetworkManager not found" },
            ["netcode:status"] = new[] { "NetworkManager not found" },
            ["netcode:transport_info"] = new[] { "NetworkManager not found", "NetworkTransport not assigned" },
            // Read-only skills that only work in PlayMode: EditMode isn't a broken environment, just the wrong
            // mode, and the smoke probe deliberately never enters PlayMode. The manager/started gates are also
            // listed here, because on a project that does have a NetworkManager but hasn't started it, they
            // give the same kind of "nothing to read yet" answer.
            ["netcode:spawn_manager"] = new[]
            {
                "SpawnManager only accessible in PlayMode", "NetworkManager not found",
                "NetworkManager is not started", "SpawnManager not initialized"
            },
            ["netcode:scene_manager"] = new[]
            {
                "SceneManager info only available in PlayMode", "NetworkManager not found",
                "NetworkManager is not started", "NetworkSceneManager not initialized"
            },
        };

        private static bool IsUnsupportedPackageVersion(object result)
        {
            try
            {
                return JObject.FromObject(result)["reason"]?.ToString() == SkillErrorResponse.UnsupportedPackageVersionReason;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool IsExpectedMissingSceneFixture(string skillName, string error)
        {
            if (string.IsNullOrEmpty(error) || string.IsNullOrEmpty(skillName)) return false;
            if (!_expectedMissingFixtureMarkers.TryGetValue(skillName, out var markers)) return false;

            foreach (var marker in markers)
            {
                if (error.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private static SmokeRequest BuildSmokeRequest(
            string category,
            string nameContains,
            string excludeNamesCsv,
            bool includeMutating,
            int limit)
        {
            SkillRouter.Initialize();

            var excludedNames = ParseCsv(excludeNamesCsv);
            var metadataIssues = SkillRouter.ValidateMetadata().ToArray();
            // Must use the filtered snapshot: the probe calls skill.Method directly (see Method.Invoke in
            // ExecuteSmokeProbe), so it goes through neither Execute nor the exposure-surface gate. Switching
            // to Unfiltered would turn this into a bypass channel that batch-executes exactly the write skills
            // this tier is supposed to hold back.
            IEnumerable<SkillRouter.SkillInfo> skills = SkillRouter.GetAllSkillsSnapshot();
            if (!string.IsNullOrWhiteSpace(category) && Enum.TryParse(category, true, out SkillCategory parsedCategory))
                skills = skills.Where(skill => skill.Category == parsedCategory);

            var policies = skills.SelectMany(skill => skill.HasActions
                ? SkillsSurfaceProfile.VisibleActions(skill).Select(action => skill.ResolvePolicy(action))
                : new[] { skill.ResolvePolicy() });
            policies = policies.Where(policy => policy.PermissionKey != "test:smoke"
                && (includeMutating || policy.ReadOnly)
                && !excludedNames.Contains(policy.SkillName)
                && !excludedNames.Contains(policy.PermissionKey)
                && (string.IsNullOrWhiteSpace(nameContains) ||
                    policy.PermissionKey.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0));

            var keys = policies.Select(policy => policy.PermissionKey);
            if (limit > 0)
                keys = keys.Take(limit);

            return new SmokeRequest
            {
                SelectedKeys = keys.ToArray(),
                MetadataIssues = metadataIssues,
                ExcludedNames = excludedNames
            };
        }

        private static IEnumerable<BatchJobRecord> EnumerateRealTestRuns(int limit)
        {
            return AsyncJobService.List(limit)
                .Where(IsRealTestRun)
                .ToArray();
        }

        private static bool IsRealTestRun(BatchJobRecord job)
        {
            if (job == null || !string.Equals(job.kind, "test", StringComparison.OrdinalIgnoreCase))
                return false;

            if (job.metadata != null &&
                job.metadata.TryGetValue("synthetic", out var syntheticValue) &&
                syntheticValue is bool synthetic &&
                synthetic)
            {
                return false;
            }

            return true;
        }

        private static string[] FindMetadataWarnings(IEnumerable<string> metadataIssues, string skillName)
        {
            var issueTag = $"] {skillName}: ";
            return metadataIssues?
                .Where(issue => issue.IndexOf(issueTag, StringComparison.Ordinal) >= 0)
                .ToArray() ?? Array.Empty<string>();
        }

        private static BatchJobRecord StartTestDiscovery(string testMode)
        {
            var mode = ParseTestMode(testMode);
            var normalizedMode = NormalizeTestMode(testMode);

            var inflight = FindInflightDiscovery(normalizedMode);
            if (inflight != null)
                return inflight;

            PruneOldDiscoveries(normalizedMode);

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var job = new BatchJobRecord
            {
                jobId = Guid.NewGuid().ToString("N").Substring(0, 8),
                kind = TestDiscoveryJobKind,
                status = "running",
                progress = 5,
                currentStage = "discovering",
                startedAt = now,
                updatedAt = now,
                canCancel = false,
                resultSummary = "Unity Test Runner discovery started.",
                metadata = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["testMode"] = normalizedMode
                },
                resultData = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["tests"] = new List<object>(),
                    ["count"] = 0
                }
            };
            BatchPersistence.UpsertJob(job);
            BatchPersistence.FlushIfDirty();

            try
            {
                var api = ScriptableObject.CreateInstance<TestRunnerApi>();
                api.RetrieveTestList(mode, root =>
                {
                    try
                    {
                        var storedJob = BatchPersistence.GetJob(job.jobId);
                        if (storedJob == null)
                            return;

                        var discovered = new List<DiscoveredTestCase>();
                        CollectDiscoveredTests(root, discovered);

                        storedJob.status = "completed";
                        storedJob.progress = 100;
                        storedJob.currentStage = "completed";
                        storedJob.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                        storedJob.resultSummary = $"Discovered {discovered.Count} tests via Unity Test Runner.";
                        storedJob.resultData["tests"] = discovered
                            .Select(test => new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["name"] = test.Name,
                                ["fullName"] = test.FullName,
                                ["runState"] = test.RunState,
                                ["categories"] = test.Categories ?? Array.Empty<string>()
                            })
                            .Cast<object>()
                            .ToList();
                        storedJob.resultData["count"] = discovered.Count;
                        BatchPersistence.UpsertJob(storedJob);
                        BatchPersistence.FlushIfDirty();
                    }
                    catch (Exception ex)
                    {
                        MarkDiscoveryFailed(job.jobId, ex.Message);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(api);
                    }
                });
            }
            catch (Exception ex)
            {
                MarkDiscoveryFailed(job.jobId, ex.Message);
            }

            return job;
        }

        private static BatchJobRecord FindInflightDiscovery(string normalizedMode)
        {
            return BatchPersistence.ListJobs(100)
                .FirstOrDefault(job =>
                    job != null &&
                    string.Equals(job.kind, TestDiscoveryJobKind, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(job.status, "running", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GetMetadataString(job, "testMode"), normalizedMode, StringComparison.OrdinalIgnoreCase));
        }

        private static void PruneOldDiscoveries(string normalizedMode)
        {
            var stale = BatchPersistence.ListJobs(100)
                .Where(job =>
                    job != null &&
                    string.Equals(job.kind, TestDiscoveryJobKind, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(job.status, "running", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GetMetadataString(job, "testMode"), normalizedMode, StringComparison.OrdinalIgnoreCase))
                .Select(job => job.jobId)
                .ToArray();

            if (stale.Length == 0)
                return;

            foreach (var id in stale)
                BatchPersistence.RemoveJob(id);
            BatchPersistence.FlushIfDirty();
        }

        internal static string[] ResolveExactTestNames(string testMode, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return Array.Empty<string>();

            return GetCachedDiscoveredTests(testMode)
                .Where(test =>
                    string.Equals(test.FullName, filter, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(test.Name, filter, StringComparison.OrdinalIgnoreCase))
                .Select(test => test.FullName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        internal static bool MatchesDiscoveredTestGroup(string testMode, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return false;

            return GetCachedDiscoveredTests(testMode).Any(test =>
                test.FullName.StartsWith(filter + ".", StringComparison.OrdinalIgnoreCase) ||
                test.FullName.IndexOf("." + filter + ".", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        internal static string[] ResolveGroupedTestNames(string testMode, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                return Array.Empty<string>();

            return GetCachedDiscoveredTests(testMode)
                .Where(test =>
                    test.FullName.StartsWith(filter + ".", StringComparison.OrdinalIgnoreCase) ||
                    test.FullName.IndexOf("." + filter + ".", StringComparison.OrdinalIgnoreCase) >= 0)
                .Select(test => test.FullName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static IReadOnlyList<DiscoveredTestCase> GetCachedDiscoveredTests(string testMode)
        {
            return GetDiscoveredTests(GetLatestCompletedDiscovery(testMode));
        }

        private static BatchJobRecord GetLatestCompletedDiscovery(string testMode)
        {
            var normalizedMode = NormalizeTestMode(testMode);
            return BatchPersistence.ListJobs(100)
                .Where(job =>
                    job != null &&
                    string.Equals(job.kind, TestDiscoveryJobKind, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(job.status, "completed", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(GetMetadataString(job, "testMode"), normalizedMode, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(job => job.updatedAt)
                .FirstOrDefault();
        }

        private static IReadOnlyList<DiscoveredTestCase> GetDiscoveredTests(BatchJobRecord job)
        {
            if (job?.resultData == null || !job.resultData.TryGetValue("tests", out var rawTests) || rawTests == null)
                return Array.Empty<DiscoveredTestCase>();

            if (rawTests is IEnumerable<object> objects)
            {
                return objects
                    .Select(ConvertDiscoveredTestCase)
                    .Where(test => test != null && !string.IsNullOrWhiteSpace(test.FullName))
                    .OrderBy(test => test.FullName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }

            return Array.Empty<DiscoveredTestCase>();
        }

        private static DiscoveredTestCase ConvertDiscoveredTestCase(object raw)
        {
            if (raw == null)
                return null;

            if (raw is JObject json)
            {
                return new DiscoveredTestCase
                {
                    Name = json["name"]?.ToString(),
                    FullName = json["fullName"]?.ToString(),
                    RunState = json["runState"]?.ToString(),
                    Categories = json["categories"]?.ToObject<string[]>() ?? Array.Empty<string>()
                };
            }

            if (raw is Dictionary<string, object> dict)
            {
                return new DiscoveredTestCase
                {
                    Name = dict.TryGetValue("name", out var name) ? name?.ToString() : null,
                    FullName = dict.TryGetValue("fullName", out var fullName) ? fullName?.ToString() : null,
                    RunState = dict.TryGetValue("runState", out var runState) ? runState?.ToString() : null,
                    Categories = ConvertToStringArray(dict.TryGetValue("categories", out var categories) ? categories : null)
                };
            }

            return null;
        }

        private static void CollectDiscoveredTests(ITestAdaptor test, List<DiscoveredTestCase> tests)
        {
            if (test == null || tests == null)
                return;

            if (!test.IsSuite)
            {
                tests.Add(new DiscoveredTestCase
                {
                    Name = test.Name,
                    FullName = test.FullName,
                    RunState = test.RunState.ToString(),
                    Categories = test.Categories?.Where(category => !string.IsNullOrWhiteSpace(category)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? Array.Empty<string>()
                });
                return;
            }

            foreach (var child in test.Children ?? Enumerable.Empty<ITestAdaptor>())
                CollectDiscoveredTests(child, tests);
        }

        private static void MarkDiscoveryFailed(string jobId, string error)
        {
            var job = BatchPersistence.GetJob(jobId);
            if (job == null)
                return;

            job.status = "failed";
            job.progress = 100;
            job.currentStage = "failed";
            job.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            job.error = error;
            job.resultSummary = $"Unity Test Runner discovery failed: {error}";
            BatchPersistence.UpsertJob(job);
            BatchPersistence.FlushIfDirty();
        }

        private static TestMode ParseTestMode(string testMode)
        {
            return string.Equals(testMode, "PlayMode", StringComparison.OrdinalIgnoreCase)
                ? TestMode.PlayMode
                : TestMode.EditMode;
        }

        private static string NormalizeTestMode(string testMode)
        {
            return ParseTestMode(testMode) == TestMode.PlayMode ? "PlayMode" : "EditMode";
        }

        private static string GetMetadataString(BatchJobRecord job, string key)
        {
            if (job?.metadata == null || !job.metadata.TryGetValue(key, out var value) || value == null)
                return null;

            return value.ToString();
        }

        private static string[] ConvertToStringArray(object value)
        {
            if (value == null)
                return Array.Empty<string>();

            if (value is JArray jsonArray)
                return jsonArray.ToObject<string[]>() ?? Array.Empty<string>();

            if (value is IEnumerable<string> strings)
                return strings.Where(item => !string.IsNullOrWhiteSpace(item)).ToArray();

            if (value is IEnumerable<object> objects)
            {
                return objects
                    .Select(item => item?.ToString())
                    .Where(item => !string.IsNullOrWhiteSpace(item))
                    .ToArray();
            }

            return Array.Empty<string>();
        }

        private static int GetResultInt(BatchJobRecord job, string key)
        {
            if (job?.resultData == null || !job.resultData.TryGetValue(key, out var value) || value == null)
                return 0;

            if (value is int intValue)
                return intValue;
            if (value is long longValue)
                return (int)longValue;
            return int.TryParse(value.ToString(), out var parsed) ? parsed : 0;
        }

        private static IEnumerable<string> GetResultStringList(BatchJobRecord job, string key)
        {
            if (job?.resultData == null || !job.resultData.TryGetValue(key, out var value) || value == null)
                return Enumerable.Empty<string>();

            if (value is IEnumerable<string> stringList)
                return stringList;

            if (value is IEnumerable<object> objectList)
                return objectList.Select(item => item?.ToString()).Where(item => !string.IsNullOrEmpty(item));

            return Enumerable.Empty<string>();
        }

        private static object GetResultValue(BatchJobRecord job, string key)
        {
            return job?.resultData != null && job.resultData.TryGetValue(key, out var value)
                ? value
                : null;
        }

        private static HashSet<string> ParseCsv(string csv)
        {
            if (string.IsNullOrWhiteSpace(csv))
                return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            return csv
                .Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(item => item.Trim())
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        private sealed class SmokeRequest
        {
            public string[] SelectedKeys;
            public string[] MetadataIssues;
            public HashSet<string> ExcludedNames;
        }

        private sealed class DiscoveredTestCase
        {
            public string Name;
            public string FullName;
            public string RunState;
            public string[] Categories;
        }
    }
}

// Producer:Betsy
