using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal sealed class ImmutableJobLogEntry
    {
        public long timestamp { get; }
        public string level { get; }
        public string stage { get; }
        public string message { get; }
        public string code { get; }

        internal ImmutableJobLogEntry(long timestamp, string level, string stage, string message, string code)
        {
            this.timestamp = timestamp;
            this.level = level;
            this.stage = stage;
            this.message = message;
            this.code = code;
        }
    }

    internal sealed class ImmutableJobProgressEvent
    {
        public long timestamp { get; }
        public int progress { get; }
        public string stage { get; }
        public string description { get; }

        internal ImmutableJobProgressEvent(long timestamp, int progress, string stage, string description)
        {
            this.timestamp = timestamp;
            this.progress = progress;
            this.stage = stage;
            this.description = description;
        }
    }

    /// <summary>
    /// Deep-copied, thread-safe snapshot of a <see cref="BatchJobRecord"/> for lock-free HTTP reads.
    /// Background HTTP threads must only read this immutable type and never touch mutable job lists/dictionaries.
    /// </summary>
    internal sealed class ImmutableJobSnapshot
    {
        public string jobId { get; }
        public string kind { get; }
        public string status { get; }
        public int progress { get; }
        public string currentStage { get; }
        public string progressStage { get; }
        public long startedAt { get; }
        public long updatedAt { get; }
        public int processedItems { get; }
        public int totalItems { get; }
        public string resultSummary { get; }
        public string error { get; }
        public string[] warnings { get; }
        public string reportId { get; }
        public string relatedWorkflowId { get; }
        public bool canCancel { get; }
        public bool terminal { get; }
        public ImmutableJobLogEntry[] logs { get; }
        public ImmutableJobProgressEvent[] progressEvents { get; }
        public string metadataJson { get; }
        public string resultDataJson { get; }
        internal string summaryDataJson { get; }
        internal bool AssemblyReloadLocked { get; }

        internal static bool IsReloadLocked(BatchJobRecord record) =>
            record.kind == "compile" && record.metadata != null &&
            record.metadata.TryGetValue("assemblyReloadLocked", out var locked) && locked is true;

        private ImmutableJobSnapshot(
            string jobId,
            string kind,
            string status,
            int progress,
            string currentStage,
            string progressStage,
            long startedAt,
            long updatedAt,
            int processedItems,
            int totalItems,
            string resultSummary,
            string error,
            string[] warnings,
            string reportId,
            string relatedWorkflowId,
            bool canCancel,
            bool terminal,
            ImmutableJobLogEntry[] logs,
            ImmutableJobProgressEvent[] progressEvents,
            string metadataJson,
            string resultDataJson,
            string summaryDataJson,
            bool assemblyReloadLocked)
        {
            this.jobId = jobId;
            this.kind = kind;
            this.status = status;
            this.progress = progress;
            this.currentStage = currentStage;
            this.progressStage = progressStage;
            this.startedAt = startedAt;
            this.updatedAt = updatedAt;
            this.processedItems = processedItems;
            this.totalItems = totalItems;
            this.resultSummary = resultSummary;
            this.error = error;
            this.warnings = warnings;
            this.reportId = reportId;
            this.relatedWorkflowId = relatedWorkflowId;
            this.canCancel = canCancel;
            this.terminal = terminal;
            this.logs = logs;
            this.progressEvents = progressEvents;
            this.metadataJson = metadataJson;
            this.resultDataJson = resultDataJson;
            this.summaryDataJson = summaryDataJson;
            AssemblyReloadLocked = assemblyReloadLocked;
        }

        internal static ImmutableJobSnapshot FromRecord(BatchJobRecord record)
        {
            if (record == null)
                return null;

            string[] warningsCopy = record.warnings == null || record.warnings.Count == 0
                ? Array.Empty<string>()
                : record.warnings.ToArray();

            ImmutableJobLogEntry[] logsCopy;
            if (record.logs == null || record.logs.Count == 0)
            {
                logsCopy = Array.Empty<ImmutableJobLogEntry>();
            }
            else
            {
                var list = new List<ImmutableJobLogEntry>(record.logs.Count);
                foreach (var entry in record.logs)
                {
                    if (entry != null)
                        list.Add(new ImmutableJobLogEntry(entry.timestamp, entry.level, entry.stage, entry.message, entry.code));
                }
                logsCopy = list.ToArray();
            }

            ImmutableJobProgressEvent[] eventsCopy;
            if (record.progressEvents == null || record.progressEvents.Count == 0)
            {
                eventsCopy = Array.Empty<ImmutableJobProgressEvent>();
            }
            else
            {
                var list = new List<ImmutableJobProgressEvent>(record.progressEvents.Count);
                foreach (var evt in record.progressEvents)
                {
                    if (evt != null)
                        list.Add(new ImmutableJobProgressEvent(evt.timestamp, evt.progress, evt.stage, evt.description));
                }
                eventsCopy = list.ToArray();
            }

            string metadataJson = null;
            if (record.metadata != null)
            {
                try { metadataJson = JsonConvert.SerializeObject(record.metadata, SkillsCommon.JsonSettings); }
                catch { metadataJson = "{}"; }
            }

            string resultDataJson = null;
            if (record.resultData != null)
            {
                try { resultDataJson = JsonConvert.SerializeObject(record.resultData, SkillsCommon.JsonSettings); }
                catch { resultDataJson = "null"; }
            }

            bool terminal = string.Equals(record.status, "completed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(record.status, "failed", StringComparison.OrdinalIgnoreCase)
                || string.Equals(record.status, "cancelled", StringComparison.OrdinalIgnoreCase);

            return new ImmutableJobSnapshot(
                record.jobId,
                record.kind,
                record.status,
                record.progress,
                record.currentStage,
                record.progressStage,
                record.startedAt,
                record.updatedAt,
                record.processedItems,
                record.totalItems,
                record.resultSummary,
                record.error,
                warningsCopy,
                record.reportId,
                record.relatedWorkflowId,
                record.canCancel,
                terminal,
                logsCopy,
                eventsCopy,
                metadataJson,
                resultDataJson,
                terminal ? JobResultSummary.Capture(record).ToString(Formatting.None) : null,
                !terminal && IsReloadLocked(record));
        }
    }

    // Project directly from the record on the main thread. Snapshot reads never traverse test lists or
    // mutable job data. Live reads use the same projection against the current record.
    internal static class JobResultSummary
    {
        private static readonly string[] ScalarEvidenceFields =
        {
            "passed", "success", "compiled", "domainLoaded", "healthy", "cancelled", "executionUncertain",
            "interrupted", "failureCount", "totalCount", "count", "returned", "passedCount", "failedCount",
            "completedCount", "operation", "path",
            "totalTests", "passedTests", "failedTests", "skippedTests", "inconclusiveTests", "otherTests",
            "lastActual", "errorCount", "uniqueErrorCount", "errorsTruncated", "observedSeconds", "observedFrames",
            "stoppedEarly", "screenshotPath", "healthReason",
            "packageId", "requestedVersion", "installed", "installedVersion", "retainedTransitively", "note",
            "platform", "outputPath", "result", "totalErrors", "totalWarnings", "totalSize",
            "totalTimeSeconds", "buildGuid", "exceptionType",
            "eventCount", "drawCalls", "drawCallCountIsLowerBound", "renderPasses", "renderPassCountSource",
            "subpasses", "drawEvents", "detailedDrawEvents", "detailsTruncated",
            "doneSteps", "totalSteps", "framesCompleted", "frameCount", "isPaused"
        };

        private static readonly string[] PriorityObjectFields =
        {
            "error", "cleanupError", "exception", "lastConditionActual",
            "returnValue", "refOut", "signature", "retainedByPackages"
        };

        private static readonly string[] DiagnosticListFields =
        {
            "failedTestNames", "failedTestDetails", "failureItems",
            "errors", "compileErrors", "diagnostics", "topDrawCalls", "batchBreaks", "filmstrip"
        };

        internal static JObject Capture(BatchJobRecord record)
        {
            var result = new JObject { ["summaryOnly"] = true };
            var data = record.resultData;
            if (data == null) return result;
            try
            {
                var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                bool truncated = false;

                // Priority 1: compact scalars/verdicts and log coverage must never be starved by large lists.
                foreach (string key in ScalarEvidenceFields)
                {
                    if (!data.TryGetValue(key, out var value) || value == null) continue;
                    handled.Add(key);
                    var scalarBudget = new EvidenceBudget(12);
                    result[key] = scalarBudget.Copy(value);
                    truncated |= scalarBudget.Truncated;
                }

                // Priority 2: compilation verdict and top-level failure/invocation evidence get dedicated budgets.
                if (data.TryGetValue("compilation", out var compilation) && compilation != null)
                {
                    handled.Add("compilation");
                    var verdict = new JObject();
                    var fields = compilation as JObject ?? JToken.FromObject(compilation) as JObject;
                    if (fields != null)
                    {
                        var compileBudget = new EvidenceBudget(48);
                        // Copy verdicts before diagnostics. Large compiler output must never obscure a failure.
                        foreach (string key in new[] { "scope", "compiled", "success", "domainLoaded", "isCompiling",
                            "hasErrors", "errorCount", "assemblyCount", "scriptPaths", "errors", "warnings" })
                            if (fields[key] != null) verdict[key] = compileBudget.Copy(fields[key]);
                        if (fields["nextAction"] != null && !(fields.Value<bool?>("success") ?? false))
                            verdict["nextAction"] = compileBudget.Copy(fields["nextAction"]);
                        truncated |= compileBudget.Truncated;
                        result["compilation"] = verdict;
                    }
                }

                foreach (string key in PriorityObjectFields)
                {
                    if (!data.TryGetValue(key, out var value) || value == null) continue;
                    handled.Add(key);
                    var itemBudget = new EvidenceBudget(24);
                    result[key] = itemBudget.Copy(value);
                    truncated |= itemBudget.Truncated;
                }

                // Priority 3: failed steps/assertions, log coverage, and bounded diagnostic lists.
                var listBudget = new EvidenceBudget(96);
                foreach (string key in new[] { "steps", "assertions" })
                {
                    if (!data.TryGetValue(key, out var value) || !(value is System.Collections.IEnumerable items)) continue;
                    handled.Add(key);
                    var failures = new JArray();
                    result["stepEvidenceMode"] = "failed_only";
                    foreach (object raw in items)
                    {
                        if (raw == null) continue;
                        var step = raw as JObject ?? JObject.FromObject(raw);
                        if (!(step["passed"]?.Type == JTokenType.Boolean && !step.Value<bool>("passed")) &&
                            (step["error"] == null || step["error"].Type == JTokenType.Null)) continue;
                        if (failures.Count >= 5) { listBudget.Truncated = true; break; }
                        failures.Add(listBudget.Copy(step));
                    }
                    if (failures.Count > 0) result[key] = failures;
                }

                foreach (string key in new[] { "logWindow", "failureLogWindow" })
                {
                    if (!data.TryGetValue(key, out var value) || value == null) continue;
                    handled.Add(key);
                    // Log coverage is part of the verdict. Omit routine logs, keeping only failure evidence.
                    var window = value as JObject ?? JObject.FromObject(value);
                    var coverage = new JObject();
                    foreach (string field in new[] { "complete", "totalMatched", "hasMore", "dropped", "cursor" })
                        if (window[field] is JValue scalar) coverage[field] = scalar;
                    if (key == "failureLogWindow" && window["logs"] is JArray logs && logs.Count > 0)
                        coverage["logs"] = listBudget.Copy(logs);
                    result[key] = coverage;
                }

                foreach (string key in DiagnosticListFields)
                {
                    if (!data.TryGetValue(key, out var diagnostic) || diagnostic == null) continue;
                    handled.Add(key);
                    var diagBudget = new EvidenceBudget(36);
                    result[key] = diagBudget.Copy(diagnostic);
                    truncated |= diagBudget.Truncated;
                }

                // Never silently drop unknown non-null result keys; surface omitted field names and mark truncated.
                var omitted = new JArray();
                foreach (var kv in data)
                {
                    if (kv.Value == null || handled.Contains(kv.Key)) continue;
                    if (omitted.Count < 10) omitted.Add(kv.Key);
                    else if (omitted.Count == 10) omitted.Add("...");
                }
                if (omitted.Count > 0)
                {
                    result["omittedFields"] = omitted;
                    truncated = true;
                }

                if (truncated || listBudget.Truncated) result["truncated"] = true;
            }
            catch (Exception)
            {
                // An unrecognized evidence type must never prevent publication of the complete job.
                result["evidenceUnavailable"] = true;
            }
            return result;
        }

        private sealed class EvidenceBudget
        {
            private int _remaining;
            internal bool Truncated;

            internal EvidenceBudget(int remaining = 120) => _remaining = remaining;

            internal JToken Copy(object value, int depth = 0)
            {
                if (_remaining-- <= 0 || depth > 6)
                {
                    Truncated = true;
                    return JValue.CreateNull();
                }
                if (value is JValue scalar) value = scalar.Value;
                if (value == null) return JValue.CreateNull();
                if (value is string text)
                {
                    if (text.Length <= 512) return new JValue(text);
                    Truncated = true;
                    return new JValue(text.Substring(0, char.IsHighSurrogate(text[511]) ? 511 : 512) + "...");
                }
                if (value is JObject obj)
                {
                    var copy = new JObject();
                    foreach (var field in obj.Properties())
                    {
                        if (_remaining <= 0) { Truncated = true; break; }
                        copy[field.Name] = Copy(field.Value, depth + 1);
                    }
                    return copy;
                }
                if (value is System.Collections.IEnumerable items && !(value is System.Collections.IDictionary))
                {
                    var copy = new JArray();
                    foreach (var item in items)
                    {
                        if (copy.Count >= 5 || _remaining <= 0) { Truncated = true; break; }
                        copy.Add(Copy(item, depth + 1));
                    }
                    return copy;
                }
                var token = JToken.FromObject(value, JsonSerializer.Create(SkillsCommon.JsonSettings));
                return token is JContainer ? Copy(token, depth + 1) : token;
            }
        }
    }
}

// Producer:Betsy
