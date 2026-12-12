using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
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
            string resultDataJson)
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
                resultDataJson);
        }
    }
}

// Producer:Betsy
