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
