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
    public static partial class TestSkills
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
    }
}

// Producer:Betsy
