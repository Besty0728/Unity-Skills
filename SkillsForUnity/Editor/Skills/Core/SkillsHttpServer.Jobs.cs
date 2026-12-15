using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    public static partial class SkillsHttpServer
    {
        private sealed class JobsSnapshotState
        {
            public HttpListenerContext Context;
            public string Path;
            public string RawQuery;
            public string RequestId;
            public string AgentId;
        }

        private static bool IsJobsEndpointPath(string path) =>
            !string.IsNullOrEmpty(path) &&
            (string.Equals(path, "/jobs", StringComparison.OrdinalIgnoreCase) ||
             path.StartsWith("/jobs/", StringComparison.OrdinalIgnoreCase));

        private static string WithReloadLock(string json)
        {
            var snapshot = SkillsCommon.ParseObjectKeepingStrings(json);
            snapshot["assemblyReloadLocked"] = true;
            return snapshot.ToString(Formatting.None);
        }

        private static JObject WithJobDetails(JObject summary, string jobId, string kind)
        {
            string instance = _snapInstanceId;
            summary["detailsUrl"] = $"/jobs/{Uri.EscapeDataString(jobId)}?summary=0" +
                (string.IsNullOrEmpty(instance) ? string.Empty : $"&expectInstance={Uri.EscapeDataString(instance)}");
            if (kind == "test_discovery")
                summary["detailsHint"] = "Use test:discovery_result with jobId and limit for a page of tests.";
            return summary;
        }

        // Only an explicit scenario request can omit ordinary informational logs. The full
        // response remains authoritative for errors, unknown formats and incomplete evidence.
        internal static string ProjectScenarioEvidence(string json, Dictionary<string, string> query, string kind, string status)
        {
            if (kind != "run_scenario" || status != "completed" ||
                !query.TryGetValue("summary", out var mode) || !string.Equals(mode, "scenario", StringComparison.OrdinalIgnoreCase))
                return json;

            JObject snapshot;
            try { snapshot = SkillsCommon.ParseObjectKeepingStrings(json); }
            catch (JsonException) { return json; }

            if (!(snapshot["resultData"] is JObject data) ||
                data["passed"]?.Type != JTokenType.Boolean || !data.Value<bool>("passed") ||
                HasDiagnostic(snapshot["error"]) || HasDiagnostic(snapshot["warnings"]) ||
                HasDiagnostic(data["error"]) || HasDiagnostic(data["errors"]) ||
                HasDiagnostic(data["warnings"]) || HasDiagnostic(data["cleanupError"]) ||
                !IsClearScenarioFlag(data["interrupted"]) || !IsClearScenarioFlag(data["executionUncertain"]) ||
                !IsClearScenarioFlag(data["cancelled"]) ||
                !(data["steps"] is JArray steps) || steps.Count == 0 ||
                !(data["logWindow"] is JObject window) || !(data["failureLogWindow"] is JObject failures))
                return json;

            foreach (var step in steps)
                if (!(step is JObject row) || HasDiagnostic(row["error"]) ||
                    row["passed"]?.Type != JTokenType.Boolean || !row.Value<bool>("passed"))
                    return json;

            if (!CompleteScenarioWindow(window) || !CompleteScenarioWindow(failures) ||
                !(failures["logs"] is JArray errors) || errors.Count != 0 ||
                !(window["logs"] is JArray logs) || logs.Count == 0 ||
                logs.Any(log => !(log is JObject entry) || entry["type"]?.Type != JTokenType.String || (string)entry["type"] != "Log"))
                return json;

            window.Remove("logs");
            window["omittedLogCount"] = logs.Count;
            data["summaryOnly"] = true;
            WithJobDetails(data, (string)snapshot["jobId"], kind);
            return snapshot.ToString(Formatting.None);
        }

        private static bool HasDiagnostic(JToken value) =>
            value != null && value.Type != JTokenType.Null && !(value is JArray array && array.Count == 0);

        private static bool IsClearScenarioFlag(JToken flag) =>
            flag == null || flag.Type == JTokenType.Boolean && !(bool)flag;

        private static bool CompleteScenarioWindow(JObject window) =>
            window["complete"]?.Type == JTokenType.Boolean && window.Value<bool>("complete") &&
            window["hasMore"]?.Type == JTokenType.Boolean && !window.Value<bool>("hasMore") &&
            window["dropped"]?.Type == JTokenType.Integer && window["dropped"].ToString() == "0";

        private static void JobsSnapshotCallback(object state)
        {
            if (!(state is JobsSnapshotState req))
                return;

            try
            {
                if (!TryBuildJobsSnapshotResponse(req.Path, req.RawQuery, out int statusCode, out string json) &&
                    string.IsNullOrEmpty(json))
                {
                    json = BuildNotExecutedResponse(_domainReloadPending);
                }
                WriteRawJsonResponse(req.Context, req.RequestId, req.AgentId, statusCode, json);
                Interlocked.Increment(ref _totalRequestsProcessed);
            }
            catch
            {
                CloseContextSafely(req.Context);
            }
            finally
            {
                ReleasePendingSlot();
            }
        }

        /// <summary>
        /// Thread-safe, lock-free handler for GET /jobs, GET /jobs/{id}, GET /jobs/{id}/logs, and GET /jobs/{id}/progress
        /// reading solely from <see cref="BatchPersistence"/>'s immutable snapshots (zero Unity API, zero main-thread queue).
        /// </summary>
        internal static bool TryBuildJobsSnapshotResponse(string path, string rawQuery, out int statusCode, out string responseJson)
        {
            if (!BatchPersistence.HasSnapshot)
            {
                statusCode = 503;
                responseJson = null;
                return false;
            }

            string normalizedPath = path ?? string.Empty;
            var qs = SkillRouter.ParseQueryString(rawQuery);

            if (string.Equals(normalizedPath, "/jobs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalizedPath, "/jobs/", StringComparison.OrdinalIgnoreCase))
            {
                int limit = 50;
                if (qs.TryGetValue("limit", out var l) && int.TryParse(l, out var lp))
                    limit = Math.Max(1, Math.Min(100, lp));

                var jobs = BatchPersistence.ListJobSnapshots(limit);
                var projected = new List<object>(jobs.Length);
                foreach (var r in jobs)
                {
                    projected.Add(new
                    {
                        jobId = r.jobId,
                        kind = r.kind,
                        status = r.status,
                        progress = r.progress,
                        currentStage = r.currentStage,
                        startedAt = r.startedAt,
                        updatedAt = r.updatedAt,
                        resultSummary = r.resultSummary,
                        error = r.error,
                    });
                }

                statusCode = 200;
                responseJson = JsonConvert.SerializeObject(new
                {
                    count = projected.Count,
                    jobs = projected,
                }, _jsonSettings);
                return true;
            }

            const string prefix = "/jobs/";
            string remainder = normalizedPath.Substring(prefix.Length).TrimEnd('/');
            string jobId;
            string subResource = null;
            int slashIdx = remainder.IndexOf('/');
            if (slashIdx >= 0)
            {
                jobId = remainder.Substring(0, slashIdx);
                subResource = remainder.Substring(slashIdx + 1);
            }
            else
            {
                jobId = remainder;
            }

            if (string.IsNullOrEmpty(jobId))
            {
                statusCode = 400;
                responseJson = SkillErrorResponse.Build(
                    SkillErrorCode.MissingParam,
                    "Missing job id in path",
                    details: new { example = "/jobs/{id}" },
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                return true;
            }

            var record = BatchPersistence.GetJobSnapshot(jobId);
            if (record == null)
            {
                statusCode = 404;
                responseJson = SkillErrorResponse.Build(
                    SkillErrorCode.NotFound,
                    $"Job not found: {jobId}",
                    details: new { jobId },
                    retryStrategy: SkillErrorResponse.Abort);
                return true;
            }

            if (string.Equals(subResource, "progress", StringComparison.OrdinalIgnoreCase))
            {
                int offset = 0;
                if (qs.TryGetValue("offset", out var off) && int.TryParse(off, out var offp))
                    offset = Math.Max(0, offp);

                var events = record.progressEvents ?? Array.Empty<ImmutableJobProgressEvent>();
                var sliced = events.Skip(offset)
                    .Select(e => new { e.timestamp, e.progress, e.stage, e.description })
                    .ToArray();

                statusCode = 200;
                responseJson = JsonConvert.SerializeObject(new
                {
                    jobId = record.jobId,
                    status = record.status,
                    totalCount = events.Length,
                    offset,
                    events = sliced,
                    terminal = record.terminal,
                }, _jsonSettings);
                return true;
            }

            if (string.Equals(subResource, "logs", StringComparison.OrdinalIgnoreCase))
            {
                int limit = 100;
                if (qs.TryGetValue("limit", out var l) && int.TryParse(l, out var lp))
                    limit = Math.Max(1, Math.Min(500, lp));

                var logs = record.logs ?? Array.Empty<ImmutableJobLogEntry>();
                int skip = Math.Max(0, logs.Length - limit);
                var sliced = logs.Skip(skip)
                    .Select(e => new
                    {
                        timestamp = e.timestamp,
                        level = e.level,
                        stage = e.stage,
                        message = e.message,
                        code = e.code,
                    })
                    .ToArray();

                statusCode = 200;
                responseJson = JsonConvert.SerializeObject(new
                {
                    jobId = record.jobId,
                    count = sliced.Length,
                    totalCount = logs.Length,
                    logs = sliced,
                }, _jsonSettings);
                return true;
            }

            bool summaryOnly = WantsResponseSummary(qs);
            int recentCount = summaryOnly ? 1 : 10;
            if (qs.TryGetValue("recentCount", out var rc) && int.TryParse(rc, out var rcp))
                recentCount = Math.Max(1, Math.Min(200, rcp));
            var progressEvents = record.progressEvents ?? Array.Empty<ImmutableJobProgressEvent>();
            var recentEvents = progressEvents
                .Skip(Math.Max(0, progressEvents.Length - recentCount))
                .Select(e => new
                {
                    timestamp = e.timestamp,
                    progress = e.progress,
                    stage = e.stage,
                    description = e.description,
                }).ToArray();

            statusCode = 200;
            if (record.terminal)
            {
                responseJson = JsonConvert.SerializeObject(new
                {
                    jobId = record.jobId,
                    kind = record.kind,
                    status = record.status,
                    progress = record.progress,
                    currentStage = record.currentStage,
                    progressStage = record.progressStage,
                    startedAt = record.startedAt,
                    updatedAt = record.updatedAt,
                    processedItems = record.processedItems,
                    totalItems = record.totalItems,
                    resultSummary = record.resultSummary,
                    error = record.error,
                    warnings = record.warnings,
                    reportId = record.reportId,
                    relatedWorkflowId = record.relatedWorkflowId,
                    canCancel = record.canCancel,
                    recentProgress = recentEvents,
                    terminal = true,
                    resultData = summaryOnly
                        ? WithJobDetails(SkillsCommon.ParseObjectKeepingStrings(record.summaryDataJson), record.jobId, record.kind)
                        : record.resultDataJson == null ? (object)null : new JRaw(record.resultDataJson),
                }, _jsonSettings);
                responseJson = ProjectScenarioEvidence(responseJson, qs, record.kind, record.status);
            }
            else
            {
                responseJson = JsonConvert.SerializeObject(new
                {
                    jobId = record.jobId,
                    kind = record.kind,
                    status = record.status,
                    progress = record.progress,
                    currentStage = record.currentStage,
                    progressStage = record.progressStage,
                    startedAt = record.startedAt,
                    updatedAt = record.updatedAt,
                    processedItems = record.processedItems,
                    totalItems = record.totalItems,
                    resultSummary = record.resultSummary,
                    error = record.error,
                    warnings = record.warnings,
                    reportId = record.reportId,
                    relatedWorkflowId = record.relatedWorkflowId,
                    canCancel = record.canCancel,
                    recentProgress = recentEvents,
                    terminal = false,
                }, _jsonSettings);
                if (record.AssemblyReloadLocked) responseJson = WithReloadLock(responseJson);
            }
            return true;
        }

        /// <summary>
        /// Routes GET /jobs and GET /jobs/{id}[/logs] directly to BatchPersistence, bypassing the skill router.
        /// Designed for high-frequency progress polling: a caller pings GET /jobs/{id} every 200-500ms to get the latest snapshot.
        /// </summary>
        private static void HandleJobsRequest(RequestJob job)
        {
            string path = job.Path ?? string.Empty;
            var qs = SkillRouter.ParseQueryString(job.QueryString);

            // GET /jobs  → list
            if (string.Equals(path, "/jobs", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, "/jobs/", StringComparison.OrdinalIgnoreCase))
            {
                int limit = 50;
                if (qs.TryGetValue("limit", out var l) && int.TryParse(l, out var lp))
                    limit = Mathf.Clamp(lp, 1, 100);

                var jobs = BatchPersistence.ListJobs(limit);
                var projected = new System.Collections.Generic.List<object>(jobs.Length);
                foreach (var r in jobs)
                {
                    projected.Add(new
                    {
                        jobId = r.jobId,
                        kind = r.kind,
                        status = r.status,
                        progress = r.progress,
                        currentStage = r.currentStage,
                        startedAt = r.startedAt,
                        updatedAt = r.updatedAt,
                        resultSummary = r.resultSummary,
                        error = r.error,
                    });
                }

                job.StatusCode = 200;
                job.ResponseJson = JsonConvert.SerializeObject(new
                {
                    count = projected.Count,
                    jobs = projected,
                }, _jsonSettings);
                return;
            }

            // GET /jobs/{id}[/logs]
            const string prefix = "/jobs/";
            string remainder = path.Substring(prefix.Length).TrimEnd('/');
            string jobId;
            string subResource = null;
            int slashIdx = remainder.IndexOf('/');
            if (slashIdx >= 0)
            {
                jobId = remainder.Substring(0, slashIdx);
                subResource = remainder.Substring(slashIdx + 1);
            }
            else
            {
                jobId = remainder;
            }

            if (string.IsNullOrEmpty(jobId))
            {
                job.StatusCode = 400;
                job.ResponseJson = SkillErrorResponse.Build(
                    SkillErrorCode.MissingParam,
                    "Missing job id in path",
                    details: new { example = "/jobs/{id}" },
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                return;
            }

            var record = BatchPersistence.GetJob(jobId);
            if (record == null)
            {
                job.StatusCode = 404;
                job.ResponseJson = SkillErrorResponse.Build(
                    SkillErrorCode.NotFound,
                    $"Job not found: {jobId}",
                    details: new { jobId },
                    retryStrategy: SkillErrorResponse.Abort);
                return;
            }

            if (string.Equals(subResource, "progress", StringComparison.OrdinalIgnoreCase))
            {
                int offset = 0;
                if (qs.TryGetValue("offset", out var off) && int.TryParse(off, out var offp))
                    offset = Math.Max(0, offp);

                job.StatusCode = 200;
                job.ResponseJson = JsonConvert.SerializeObject(
                    AsyncJobService.BuildProgressSnapshot(record, offset),
                    _jsonSettings);
                return;
            }

            if (string.Equals(subResource, "logs", StringComparison.OrdinalIgnoreCase))
            {
                int limit = 100;
                if (qs.TryGetValue("limit", out var l) && int.TryParse(l, out var lp))
                    limit = Mathf.Clamp(lp, 1, 500);

                var logs = record.logs ?? new System.Collections.Generic.List<BatchJobLogEntry>();
                int skip = Math.Max(0, logs.Count - limit);
                var sliced = logs.Skip(skip)
                    .Select(e => new
                    {
                        timestamp = e.timestamp,
                        level = e.level,
                        stage = e.stage,
                        message = e.message,
                        code = e.code,
                    })
                    .ToArray();

                job.StatusCode = 200;
                job.ResponseJson = JsonConvert.SerializeObject(new
                {
                    jobId = record.jobId,
                    count = sliced.Length,
                    totalCount = logs.Count,
                    logs = sliced,
                }, _jsonSettings);
                return;
            }

            // GET /jobs/{id} (default — full status snapshot)
            bool summaryOnly = WantsResponseSummary(qs);
            int recentCount = summaryOnly ? 1 : 10;
            if (qs.TryGetValue("recentCount", out var rc) && int.TryParse(rc, out var rcp))
                recentCount = Mathf.Clamp(rcp, 1, 200);
            var recentEvents = record.progressEvents == null
                ? Array.Empty<object>()
                : record.progressEvents
                    .Skip(Math.Max(0, record.progressEvents.Count - recentCount))
                    .Select(e => new
                    {
                        timestamp = e.timestamp,
                        progress = e.progress,
                        stage = e.stage,
                        description = e.description,
                    }).ToArray();

            bool terminal = IsTerminalStatus(record.status);
            job.StatusCode = 200;
            job.ResponseJson = JsonConvert.SerializeObject(new
            {
                jobId = record.jobId,
                kind = record.kind,
                status = record.status,
                progress = record.progress,
                currentStage = record.currentStage,
                progressStage = record.progressStage,
                startedAt = record.startedAt,
                updatedAt = record.updatedAt,
                processedItems = record.processedItems,
                totalItems = record.totalItems,
                resultSummary = record.resultSummary,
                error = record.error,
                warnings = record.warnings,
                reportId = record.reportId,
                relatedWorkflowId = record.relatedWorkflowId,
                canCancel = record.canCancel,
                recentProgress = recentEvents,
                terminal,
            }, _jsonSettings);

            if (!terminal && ImmutableJobSnapshot.IsReloadLocked(record))
                job.ResponseJson = WithReloadLock(job.ResponseJson);

            // Every terminal snapshot includes the result: Python polls ordinary GETs across reloads,
            // and needs the same compilation/runtime proof as the long-poll responder.
            if (terminal)
            {
                var snapshot = SkillsCommon.ParseObjectKeepingStrings(job.ResponseJson);
                snapshot["resultData"] = summaryOnly
                    ? WithJobDetails(JobResultSummary.Capture(record), record.jobId, record.kind)
                    : record.resultData == null ? JValue.CreateNull()
                    : JToken.FromObject(record.resultData, JsonSerializer.Create(_jsonSettings));
                job.ResponseJson = ProjectScenarioEvidence(snapshot.ToString(Formatting.None), qs, record.kind, record.status);
            }
        }
    }
}

// Producer:Betsy
