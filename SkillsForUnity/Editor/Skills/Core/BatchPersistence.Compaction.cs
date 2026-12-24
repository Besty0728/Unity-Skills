using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    internal static partial class BatchPersistence
    {
        private static bool CompactReport(BatchReportRecord report)
        {
            if (report == null)
                return false;

            report.items ??= new List<BatchReportItemRecord>();
            report.failureGroups ??= new List<BatchFailureGroup>();

            bool modified = false;
            if (report.items.Count > 200)
            {
                report.items = report.items.Take(200).ToList();
                modified = true;
            }

            if (report.failureGroups.Count > 50)
            {
                report.failureGroups = report.failureGroups.Take(50).ToList();
                modified = true;
            }

            return modified;
        }

        private static bool CompactJob(BatchJobRecord job)
        {
            if (job == null)
                return false;

            job.items ??= new List<BatchReportItemRecord>();
            job.logs ??= new List<BatchJobLogEntry>();
            job.progressEvents ??= new List<BatchJobProgressEvent>();
            job.warnings ??= new List<string>();
            job.resultData ??= new Dictionary<string, object>();

            bool modified = false;
            if (job.items.Count > 100)
            {
                job.items = job.items.Take(100).ToList();
                modified = true;
            }

            if (job.logs.Count > 100)
            {
                job.logs = job.logs.Skip(job.logs.Count - 100).ToList();
                modified = true;
            }

            if (job.progressEvents.Count > 100)
            {
                job.progressEvents = job.progressEvents.Skip(job.progressEvents.Count - 100).ToList();
                modified = true;
            }

            if (job.warnings.Count > 20)
            {
                job.warnings = job.warnings.Take(20).ToList();
                modified = true;
            }

            return modified;
        }

        private static bool CompactLoadedStateLocked()
        {
            if (_state == null)
                return false;

            bool modified = false;
            if (_state.reports != null)
            {
                if (_state.reports.Count > 100)
                {
                    _state.reports = _state.reports.OrderByDescending(r => r?.createdAt ?? 0).Take(100).ToList();
                    modified = true;
                }

                foreach (var report in _state.reports)
                    modified |= CompactReport(report);
            }

            if (_state.jobs != null)
            {
                if (_state.jobs.Count > 100)
                {
                    _state.jobs = _state.jobs.OrderByDescending(j => j?.updatedAt ?? 0).Take(100).ToList();
                    modified = true;
                }

                foreach (var job in _state.jobs)
                {
                    if (job == null)
                        continue;

                    modified |= CompactJob(job);
                    modified |= CompactPersistedLogWindows(job.resultData);
                }
            }

            return modified;
        }

        private static bool CompactPersistedLogWindows(Dictionary<string, object> resultData)
        {
            if (resultData == null || resultData.Count == 0)
                return false;

            List<KeyValuePair<string, JObject>> replacements = null;
            foreach (var kv in resultData)
            {
                if (IsPersistedLogWindowKey(kv.Key) && TryBuildBoundedLogWindow(kv.Value, out var bounded))
                {
                    replacements ??= new List<KeyValuePair<string, JObject>>(2);
                    replacements.Add(new KeyValuePair<string, JObject>(kv.Key, bounded));
                }
            }

            if (replacements == null)
                return false;

            foreach (var pair in replacements)
                resultData[pair.Key] = pair.Value;

            return true;
        }

        private static bool IsPersistedLogWindowKey(string key) =>
            string.Equals(key, "logWindow", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(key, "failureLogWindow", StringComparison.OrdinalIgnoreCase);

        private static bool TryBuildBoundedLogWindow(object rawWindow, out JObject bounded)
        {
            bounded = null;
            if (rawWindow == null)
                return false;

            JObject logWindow = rawWindow as JObject;
            if (logWindow == null && !(rawWindow is JToken))
            {
                try { logWindow = JToken.FromObject(rawWindow, ReadSerializer) as JObject; }
                catch { return false; }
            }

            if (logWindow == null || !(logWindow["logs"] is JArray logs) || !NeedsLogWindowCompaction(logs))
                return false;

            // Build a bounded copy so live in-memory job records and snapshots keep full log evidence.
            bounded = new JObject();
            foreach (var prop in logWindow.Properties())
            {
                if (!string.Equals(prop.Name, "logs", StringComparison.Ordinal))
                    bounded[prop.Name] = prop.Value?.DeepClone();
            }

            int start = Math.Max(0, logs.Count - MaxPersistedLogWindowEntries);
            var trimmed = new JArray();
            for (int i = start; i < logs.Count; i++)
            {
                if (logs[i] is JObject entry)
                {
                    var cloned = (JObject)entry.DeepClone();
                    TruncateStringField(cloned, "message", MaxPersistedLogMessageChars);
                    TruncateStringField(cloned, "stackTrace", MaxPersistedLogStackTraceChars);
                    trimmed.Add(cloned);
                }
                else
                {
                    trimmed.Add(logs[i]?.DeepClone() ?? JValue.CreateNull());
                }
            }

            bounded["logs"] = trimmed;
            bounded["persistedTruncated"] = true;
            return true;
        }

        private static bool NeedsLogWindowCompaction(JArray logs)
        {
            if (logs.Count > MaxPersistedLogWindowEntries)
                return true;

            for (int i = 0; i < logs.Count; i++)
            {
                if (logs[i] is JObject entry &&
                    (ExceedsStringLimit(entry, "message", MaxPersistedLogMessageChars) ||
                     ExceedsStringLimit(entry, "stackTrace", MaxPersistedLogStackTraceChars)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ExceedsStringLimit(JObject entry, string fieldName, int maxChars) =>
            entry[fieldName] is JValue val && val.Type == JTokenType.String &&
            val.Value is string text && text.Length > maxChars;

        private static void TruncateStringField(JObject entry, string fieldName, int maxChars)
        {
            if (!(entry[fieldName] is JValue val) || val.Type != JTokenType.String ||
                !(val.Value is string value) || value.Length <= maxChars)
            {
                return;
            }

            int length = maxChars > 0 && char.IsHighSurrogate(value[maxChars - 1]) ? maxChars - 1 : maxChars;
            entry[fieldName] = value.Substring(0, length);
        }

        private static JsonSerializer CreatePersistedSerializer()
        {
            var serializer = JsonSerializer.Create(JsonSettings);
            serializer.Converters.Add(new PersistedResultDataConverter());
            return serializer;
        }

        private sealed class PersistedResultDataConverter : JsonConverter
        {
            public override bool CanRead => false;
            public override bool CanConvert(Type objectType) => objectType == typeof(Dictionary<string, object>);

            public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer) =>
                throw new NotSupportedException();

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                if (!(value is Dictionary<string, object> dict))
                {
                    writer.WriteNull();
                    return;
                }

                writer.WriteStartObject();
                foreach (var kv in dict)
                {
                    writer.WritePropertyName(kv.Key);
                    object entryValue = IsPersistedLogWindowKey(kv.Key) && TryBuildBoundedLogWindow(kv.Value, out var bounded)
                        ? bounded
                        : kv.Value;
                    serializer.Serialize(writer, entryValue);
                }
                writer.WriteEndObject();
            }
        }
    }
}

// Producer:Betsy
