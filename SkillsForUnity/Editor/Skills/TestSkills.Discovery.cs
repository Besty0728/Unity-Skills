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
    public static partial class TestSkills
    {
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
