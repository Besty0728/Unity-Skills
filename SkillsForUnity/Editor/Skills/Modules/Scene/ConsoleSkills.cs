using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using System.Linq;
using Newtonsoft.Json;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Skills related to the Console panel: log reading / capture / export and console toggles.
    /// </summary>
    public static class ConsoleSkills
    {
        // Console flag bitmasks; values match Unity's internal ConsoleWindow flags.
        private const int FlagClearOnPlay = 16;
        private const int FlagCollapse = 32;
        private const int FlagErrorPause = 256;

        /// <summary>
        /// Registers setting readers/writers so console flag changes can actually be rolled back via workflow undo/redo.
        /// Runs on domain load.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RegisterSettingRestorers()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            WorkflowSettingRestorerRegistry.Register("console.pauseOnError",
                () => JsonConvert.SerializeObject(GetConsoleFlagValue(FlagErrorPause, "DeveloperMode_ErrorPause")),
                json => { ConsoleSetPauseOnError(JsonConvert.DeserializeObject<bool>(json)); return true; });

            WorkflowSettingRestorerRegistry.Register("console.collapse",
                () => JsonConvert.SerializeObject(GetConsoleFlagValue(FlagCollapse, "UnitySkills_Console_Collapse")),
                json => { ConsoleSetCollapse(JsonConvert.DeserializeObject<bool>(json)); return true; });

            WorkflowSettingRestorerRegistry.Register("console.clearOnPlay",
                () => JsonConvert.SerializeObject(GetConsoleFlagValue(FlagClearOnPlay, "UnitySkills_Console_ClearOnPlay")),
                json => { ConsoleSetClearOnPlay(JsonConvert.DeserializeObject<bool>(json)); return true; });
        }

        /// <summary>
        /// Reads the current state of a console flag. The data source matches the write path
        /// (ConsoleWindow's s_ConsoleFlags field); falls back to EditorPrefs if unavailable.
        /// </summary>
        private static bool GetConsoleFlagValue(int flag, string prefFallbackKey)
        {
            var consoleType = System.Type.GetType("UnityEditor.ConsoleWindow, UnityEditor");
            var flagField = consoleType?.GetField("s_ConsoleFlags", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (flagField != null)
            {
                int flags = (int)flagField.GetValue(null);
                return (flags & flag) != 0;
            }
            return EditorPrefs.GetBool(prefFallbackKey, false);
        }

        [UnitySkill("console", "Read Console logs or statistics, control capture and Console flags, and export logs.",
            Category = SkillCategory.Console, Operation = SkillOperation.Query | SkillOperation.Execute | SkillOperation.Modify,
            Tags = new[] { "console", "logs", "errors", "capture", "flags" })]
        [SkillAction("get_logs", "Get continuously captured Unity Console logs. Filter type/content/time, use stable cursors for fixed snapshots, and collapse duplicate full type/message/stack groups by default. Follow nextCursor until hasMore is false; complete false means the result is incomplete evidence.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "type", "filter", "limit", "collapse", "fromUtc", "toUtc", "groupId", "cursor", "includeStackTrace" },
            Outputs = new[] { "count", "logs", "cursor", "nextCursor", "totalMatched", "hasMore", "complete", "dropped", "coverage", "suggestedDocs" })]
        [SkillAction("get_errors", "Get only errors and exceptions from Unity Console logs. Reads existing console history directly (no setup needed). For all log types use console:get_logs.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "limit" },
            Outputs = new[] { "count", "logs", "suggestedDocs" })]
        [SkillAction("get_stack_trace", "Get stack trace for a log entry by index",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "entryIndex" },
            RequiredParams = new[] { "entryIndex" }, Outputs = new[] { "index", "message", "stackTrace" })]
        [SkillAction("stats", "Get statistics for retained console log history, including bounded-retention completeness. Check truncated first: a zero error count is not evidence of a clean run when truncated is true.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "total", "logs", "warnings", "errors", "source", "complete", "dropped" })]
        [SkillAction("clear", "Clear the Unity console",
            Operation = SkillOperation.Execute, Outputs = new[] { "message" })]
        [SkillAction("export", "Export retained console log history to a file, including timestamps and stack traces when available. Reports whether bounded retention truncated the export.",
            Operation = SkillOperation.Execute, Params = new[] { "savePath" },
            Outputs = new[] { "path", "count", "source" })]
        [SkillAction("start_capture", "Start capturing console logs. Only records a cursor and never clears retained history; console:clear is the only skill that deletes history.",
            Operation = SkillOperation.Execute, Outputs = new[] { "message" })]
        [SkillAction("stop_capture", "Stop capturing console logs",
            Operation = SkillOperation.Execute, Outputs = new[] { "message", "capturedCount" })]
        [SkillAction("log", "Write a message to the console",
            Operation = SkillOperation.Execute, Params = new[] { "message", "type" },
            RequiredParams = new[] { "message" }, Outputs = new[] { "logged", "warning" })]
        [SkillAction("pause_on_error", "Enable or disable Error Pause in Play mode",
            Operation = SkillOperation.Modify, TracksWorkflow = true, Params = new[] { "enabled" },
            Outputs = new[] { "enabled" })]
        [SkillAction("collapse", "Set console log collapse mode",
            Operation = SkillOperation.Modify, TracksWorkflow = true, Params = new[] { "enabled" },
            RequiredParams = new[] { "enabled" }, Outputs = new[] { "setting", "enabled" })]
        [SkillAction("clear_on_play", "Set clear on play mode",
            Operation = SkillOperation.Modify, TracksWorkflow = true, Params = new[] { "enabled" },
            RequiredParams = new[] { "enabled" }, Outputs = new[] { "setting", "enabled" })]
        public static object ManageConsole(string action,
            [SkillParam("All (default), Error, Warning or Log, case-insensitive. Combine types with commas. Error includes exceptions and assertions.")]
            string type = null, string filter = null, int? limit = null, bool collapse = true,
            [SkillParam("Inclusive lower time bound in ISO-8601 UTC ending in Z, e.g. 2026-11-05T13:24:01Z. Entries without timestamps are excluded when either bound is set.")] string fromUtc = null,
            [SkillParam("Exclusive upper time bound in ISO-8601 UTC ending in Z, later than fromUtc.")] string toUtc = null,
            string groupId = null, string cursor = null, bool includeStackTrace = false,
            int? entryIndex = null, string savePath = "Assets/console_log.txt", string message = null,
            bool? enabled = null)
        {
            switch (action?.ToLowerInvariant())
            {
                case "get_logs":
                    return ConsoleGetLogs(
                        type ?? "All", filter, limit ?? 100, collapse, fromUtc, toUtc, groupId, cursor,
                        includeStackTrace);
                case "get_errors":
                    return ConsoleGetErrors(limit ?? 50);
                case "get_stack_trace":
                    return DebugSkills.DebugGetStackTrace(entryIndex.GetValueOrDefault());
                case "stats":
                    return ConsoleGetStats();
                case "clear":
                    return ConsoleClear();
                case "export":
                    return ConsoleExport(savePath);
                case "start_capture":
                    return ConsoleStartCapture();
                case "stop_capture":
                    return ConsoleStopCapture();
                case "log":
                    return ConsoleLog(message, type ?? "log");
                case "pause_on_error":
                    return ConsoleSetPauseOnError(enabled ?? true);
                case "collapse":
                    return ConsoleSetCollapse(enabled.GetValueOrDefault());
                case "clear_on_play":
                    return ConsoleSetClearOnPlay(enabled.GetValueOrDefault());
                default:
                    return new { error = $"Unknown console action: {action}." };
            }
        }

        public static object ConsoleStartCapture()
        {
            // Capture remains a compatibility marker for callers that bracket a Play run. Managed
            // history is always collected, so starting a session never discards background evidence.
            ConsoleLogHistoryService.StartCaptureSession();
            return new { success = true, message = "Console capture session started", cursor = ConsoleLogHistoryService.GetCurrentSeq() };
        }

        public static object ConsoleStopCapture()
        {
            int count = ConsoleLogHistoryService.StopCaptureSession();
            return new { success = true, message = "Console capture stopped", capturedCount = count };
        }

        public static object ConsoleGetLogs(
            string type = "All", string filter = null, int limit = 100,
            bool collapse = true,
            string fromUtc = null,
            string toUtc = null, string groupId = null,
            string cursor = null, bool includeStackTrace = false)
        {
            const int allTypes = DebugSkills.ErrorModeMask | DebugSkills.WarningModeMask | DebugSkills.LogModeMask;
            if (!DebugSkills.TryParseLogTypeMask(type, allTypes, out var targetMask))
                return SkillParamUtil.InvalidValueError(type, "type", DebugSkills.LogTypeNames);
            if (limit < 1 || limit > ConsoleLogHistoryService.MaxReadLimit)
                return SkillParamUtil.InvalidValueError(limit.ToString(), "limit", new[] { "1-1000" });
            if (!IsValidUtc(fromUtc))
                return SkillParamUtil.InvalidValueError(fromUtc, "fromUtc", new[] { "ISO-8601 UTC" });
            if (!IsValidUtc(toUtc))
                return SkillParamUtil.InvalidValueError(toUtc, "toUtc", new[] { "ISO-8601 UTC" });
            if (HasInvertedUtcRange(fromUtc, toUtc))
                return SkillParamUtil.InvalidValueError(toUtc, "toUtc", new[] { "later than fromUtc" });

            // Native entries predating this service do not expose timestamps or full stacks. Import
            // them once as explicitly unknown-time records, without fabricating a timestamp or duplicating managed callbacks.
            ConsoleLogHistoryService.ImportNativeEntries(DebugSkills.ReadLogEntries(allTypes, null, 10000));
            bool capturing = ConsoleLogHistoryService.IsCapturing;
            long captureStart = capturing ? ConsoleLogHistoryService.CaptureStartSeq : 0;
            var page = ConsoleLogHistoryService.ReadPage(targetMask, filter, limit, collapse, fromUtc, toUtc, groupId, cursor, includeStackTrace, captureStart);
            if (!string.IsNullOrEmpty(page.errorParameter))
                return SkillParamUtil.InvalidValueError(cursor, page.errorParameter, new[] { "a cursor returned by console:get_logs" });
            var suggestedDocs = SuggestDocsForLogs(page.logs);
            if (suggestedDocs.Count > 0)
            {
                return new
                {
                    page.count,
                    page.logs,
                    source = capturing ? "capture_session" : "history",
                    page.cursor,
                    page.nextCursor,
                    page.totalMatched,
                    page.hasMore,
                    page.complete,
                    page.dropped,
                    page.coverage,
                    suggestedDocs
                };
            }
            return new { page.count, page.logs, source = capturing ? "capture_session" : "history", page.cursor, page.nextCursor, page.totalMatched, page.hasMore, page.complete, page.dropped, page.coverage };
        }

        private static object ConsoleGetErrors(int limit)
        {
            var logs = DebugSkills.ReadLogEntries(DebugSkills.ErrorModeMask, null, limit);
            var suggestedDocs = SuggestDocsForLogs(logs);
            if (suggestedDocs.Count > 0)
                return new { count = logs.Count, logs, suggestedDocs };
            return new { count = logs.Count, logs };
        }

        internal static IReadOnlyList<AdvisoryRouter.RecommendedDoc> SuggestDocsForLogs(IEnumerable<object> logs)
        {
            if (logs == null)
                return Array.Empty<AdvisoryRouter.RecommendedDoc>();

            List<string> errorMessages = null;
            foreach (var entry in logs)
            {
                if (entry == null)
                    continue;

                string entryType;
                string message;
                if (entry is ConsoleLogHistoryService.ConsoleLogHistoryRecord rec)
                {
                    entryType = rec.type;
                    message = rec.message;
                }
                else if (entry is DebugSkills.LogEntryInfo native)
                {
                    entryType = native.type;
                    message = native.message;
                }
                else
                {
                    var t = entry.GetType();
                    entryType = t.GetProperty("type")?.GetValue(entry) as string;
                    message = t.GetProperty("message")?.GetValue(entry) as string;
                }

                if (string.IsNullOrEmpty(message))
                    continue;

                if (!string.IsNullOrEmpty(entryType) && !IsErrorLikeLogType(entryType))
                    continue;

                (errorMessages ??= new List<string>()).Add(message);
            }

            return errorMessages == null
                ? Array.Empty<AdvisoryRouter.RecommendedDoc>()
                : AdvisoryRouter.SuggestDocsForConsoleErrors(errorMessages);
        }

        private static bool IsErrorLikeLogType(string logType)
        {
            return string.Equals(logType, "Error", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(logType, "Exception", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(logType, "Assert", StringComparison.OrdinalIgnoreCase);
        }

        public static object ConsoleClear()
        {
            var assembly = System.Reflection.Assembly.GetAssembly(typeof(SceneView));
            var logEntries = assembly.GetType("UnityEditor.LogEntries");
            var clearMethod = logEntries.GetMethod("Clear");
            clearMethod.Invoke(null, null);

            ConsoleLogHistoryService.Clear();
            return new { success = true, message = "Console cleared" };
        }

        public static object ConsoleLog(string message, string type = "log")
        {
            string normalized = type?.ToLower() ?? "log";
            string warning = null;
            switch (normalized)
            {
                case "warning":
                    Debug.LogWarning(message);
                    break;
                case "error":
                    Debug.LogError(message);
                    break;
                case "log":
                    Debug.Log(message);
                    break;
                default:
                    // An unrecognized type (e.g. "Fatal") is still written out as Log on a best-effort basis, but must return a warning:
                    // silently downgrading would hide a misspelled or made-up value, letting the caller believe the type actually took effect.
                    warning = $"Unrecognized type '{type}'; valid values are Log, Warning, Error. Logged as Log.";
                    Debug.Log(message);
                    break;
            }
            return new { success = true, logged = message, warning };
        }


        public static object ConsoleSetPauseOnError(bool enabled = true)
        {
            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("console.pauseOnError",
                    JsonConvert.SerializeObject(GetConsoleFlagValue(FlagErrorPause, "DeveloperMode_ErrorPause")),
                    "Console: Error Pause");

            var consoleType = System.Type.GetType("UnityEditor.ConsoleWindow, UnityEditor");
            if (consoleType == null) return new { error = "ConsoleWindow not found" };
            var flagField = consoleType.GetField("s_ConsoleFlags", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (flagField == null) { EditorPrefs.SetBool("DeveloperMode_ErrorPause", enabled); return new { success = true, enabled, note = "Set via EditorPrefs" }; }
            int flags = (int)flagField.GetValue(null);
            flags = enabled ? flags | 256 : flags & ~256;
            flagField.SetValue(null, flags);
            return new { success = true, enabled };
        }

        public static object ConsoleExport(string savePath = "Assets/console_log.txt")
        {
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;
            var dir = System.IO.Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);

            bool capturing = ConsoleLogHistoryService.IsCapturing;
            long captureStart = capturing ? ConsoleLogHistoryService.CaptureStartSeq : 0;
            var logs = ConsoleLogHistoryService.SnapshotAll(includeStackTrace: true, out var dropped, out var complete, captureStart);
            var lines = logs.Select(log => string.Concat("[", log.utc ?? "unknown-time", "] [", log.type, "] ", log.message,
                string.IsNullOrEmpty(log.stackTrace) ? string.Empty : System.Environment.NewLine + log.stackTrace));
            System.IO.File.WriteAllLines(savePath, lines);
            return new { success = true, path = savePath, count = logs.Count, source = capturing ? "capture_session" : "history", complete, dropped, truncated = !complete };
        }

        public static object ConsoleGetStats()
        {
            bool capturing = ConsoleLogHistoryService.IsCapturing;
            long captureStart = capturing ? ConsoleLogHistoryService.CaptureStartSeq : 0;
            var entries = ConsoleLogHistoryService.SnapshotAll(includeStackTrace: false, out var dropped, out var complete, captureStart);
            int errors = entries.Count(entry => entry.type == "Error");
            int warnings = entries.Count(entry => entry.type == "Warning");
            int exceptions = entries.Count(entry => entry.type == "Exception");
            int asserts = entries.Count(entry => entry.type == "Assert");
            int logs = entries.Count - errors - warnings - exceptions - asserts;
            return new { success = true, total = entries.Count, source = capturing ? "capture_session" : "history", logs, warnings, errors, exceptions, asserts, complete, dropped, truncated = !complete };
        }

        private static bool IsValidUtc(string value)
        {
            return string.IsNullOrWhiteSpace(value) || TryParseUtc(value, out _);
        }

        private static bool HasInvertedUtcRange(string fromUtc, string toUtc)
        {
            if (string.IsNullOrWhiteSpace(fromUtc) || string.IsNullOrWhiteSpace(toUtc)) return false;
            TryParseUtc(fromUtc, out var from);
            TryParseUtc(toUtc, out var to);
            return from >= to;
        }

        private static bool TryParseUtc(string value, out System.DateTime utc)
        {
            utc = default(System.DateTime);
            string candidate = value?.Trim();
            if (string.IsNullOrEmpty(candidate) || candidate.IndexOf('T') < 0 ||
                !(candidate.EndsWith("Z", System.StringComparison.OrdinalIgnoreCase) || candidate.EndsWith("+00:00", System.StringComparison.Ordinal) || candidate.EndsWith("-00:00", System.StringComparison.Ordinal)))
                return false;
            if (!System.DateTimeOffset.TryParse(candidate, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var parsed) || parsed.Offset != System.TimeSpan.Zero)
                return false;
            utc = parsed.UtcDateTime;
            return true;
        }

        public static object ConsoleSetCollapse(bool enabled)
        {
            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("console.collapse",
                    JsonConvert.SerializeObject(GetConsoleFlagValue(FlagCollapse, "UnitySkills_Console_Collapse")),
                    "Console: Collapse");

            return SetConsoleFlag(FlagCollapse, enabled, "Collapse");
        }

        public static object ConsoleSetClearOnPlay(bool enabled)
        {
            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("console.clearOnPlay",
                    JsonConvert.SerializeObject(GetConsoleFlagValue(FlagClearOnPlay, "UnitySkills_Console_ClearOnPlay")),
                    "Console: Clear On Play");

            return SetConsoleFlag(FlagClearOnPlay, enabled, "ClearOnPlay");
        }

        private static object SetConsoleFlag(int flag, bool enabled, string name)
        {
            var consoleType = System.Type.GetType("UnityEditor.ConsoleWindow, UnityEditor");
            if (consoleType == null) return new { error = "ConsoleWindow not found" };

            // Unity 6+: prefer the ConsoleWindow.SetConsoleFlag method.
            var setFlagMethod = consoleType.GetMethod("SetConsoleFlag", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (setFlagMethod != null)
            {
                try { setFlagMethod.Invoke(null, new object[] { flag, enabled }); return new { success = true, setting = name, enabled }; }
                catch { /* fall through */ }
            }

            // Older versions: modify the s_ConsoleFlags field directly.
            var flagField = consoleType.GetField("s_ConsoleFlags", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            if (flagField != null)
            {
                int flags = (int)flagField.GetValue(null);
                flags = enabled ? flags | flag : flags & ~flag;
                flagField.SetValue(null, flags);
                return new { success = true, setting = name, enabled };
            }

            // Fall back further: the LogEntries API.
            var logEntriesType = System.Type.GetType("UnityEditor.LogEntries, UnityEditor");
            if (logEntriesType != null)
            {
                var setMethod = logEntriesType.GetMethod("SetConsoleFlag", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (setMethod != null)
                {
                    try { setMethod.Invoke(null, new object[] { flag, enabled }); return new { success = true, setting = name, enabled }; }
                    catch { /* fall through */ }
                }
            }

            // Last resort: write to EditorPrefs only.
            EditorPrefs.SetBool("UnitySkills_Console_" + name, enabled);
            return new { success = true, setting = name, enabled, note = "Set via EditorPrefs fallback" };
        }
    }
}

// Producer:Betsy
