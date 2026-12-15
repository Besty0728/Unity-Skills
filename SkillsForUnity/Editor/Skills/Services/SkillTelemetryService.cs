using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnitySkills.Internal;
using UnityEngine;

namespace UnitySkills
{
    /// <summary>
    /// Append-only JSONL log of skill "execution" telemetry — the data source for GET /analytics
    /// ("how many times was a skill called, how slow, how high a failure rate").
    ///
    /// Deliberately separate from <see cref="SkillsAuditLog"/>: that one records permission
    /// events (authorized/denied/allowlist); this one records the outcome of every skill call.
    /// The two land in different files (this one is <c>Library/UnitySkillsTelemetry.jsonl</c>),
    /// so the high-frequency execution stream doesn't dilute the permission audit trail.
    ///
    /// Structure mirrors SkillsAuditLog: writes are queued on the calling thread (main thread)
    /// and flushed to disk asynchronously; the file rotates at 1MB, keeping up to 3 historical
    /// copies. All disk I/O is best-effort — a telemetry failure must never affect the business response.
    ///
    /// One JSONL line per call:
    /// <code>{"ts":"2026-07-09T...Z","skill":"gameobject_create","agent":"ClaudeCode",
    /// "mode":"execute","ok":true,"ms":12}</code>
    /// (<c>errorCode</c> only appears when <c>ok</c> is false; so do the optional <c>err</c> and <c>target</c>
    /// fields, which carry a path-redacted error message and argument summary.)
    /// </summary>
    public static partial class SkillTelemetryService
    {
        private const string LogFileName = "UnitySkillsTelemetry.jsonl";
        private const long MaxFileBytes = 1024L * 1024L; // 1MB
        private const int MaxRotatedFiles = 3;
        private const string PrefEnabled = "UnitySkills_TelemetryEnabled";

        // Delaying the flush by this much lets ClientProcessResolver's background worker (8ms coalesce + a
        // ~30-60ms lsof/proc/syscall round) land its result before the agent field is finally decided at
        // flush time -- see PendingRecord/BuildLine below. Most skills finish in single-digit ms, so binding
        // the agent at *enqueue* time (the old behavior) almost always raced the resolver and lost.
        private const int FlushDelayMs = 200;

        private static readonly ConcurrentQueue<PendingRecord> _queue = new ConcurrentQueue<PendingRecord>();
        private static readonly object _writeLock = new object();
        private static int _flushScheduled; // Interlocked guard
        private static string _cachedDir;
        private static string _cachedPath;

        /// <summary>
        /// Everything needed to build a JSONL line, minus the final agent identity -- that's resolved from
        /// <see cref="ClientProcessResolver"/> at flush time (see <see cref="BuildLine"/>), not at enqueue
        /// time, since flush happens well after the resolver has had a chance to finish.
        /// </summary>
        internal sealed class PendingRecord
        {
            public string Ts;
            public string Skill;
            public string Action;
            public string FallbackAgentId;
            public int RemotePort;
            public bool AgentIdIsExplicit;
            public string Mode;
            public bool Ok;
            public string ErrorCode;
            public string Error;
            public string Target;
            public long DurationMs;
            public long? WorkflowMs;
        }

        private const int MaxErrorChars = 160;
        private const int MaxTargetChars = 120;

        // Aggregation cache: caches the serialized /analytics JSON per window for 30 seconds, so
        // continuous polling doesn't reread up to 4MB from disk on every request.
        // Read/written only on the main thread (endpoint handler), but locked conservatively anyway.
        private const long AnalyticsCacheTtlTicks = 30L * TimeSpan.TicksPerSecond;
        private static readonly object _analyticsCacheLock = new object();
        private static readonly Dictionary<string, CachedAnalytics> _analyticsCache =
            new Dictionary<string, CachedAnalytics>(StringComparer.Ordinal);

        private struct CachedAnalytics
        {
            public string Json;
            public long AtTicks;
        }

        internal sealed class RecommendationHealth
        {
            public int Calls;
            public int Errors;
            public long AvgMs;
            public double ErrorRate;
            public int Penalty;
            public string[] Warnings = Array.Empty<string>();
        }

        private static readonly HashSet<string> RecommendationIgnoredErrorCodes =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "UNKNOWN_SKILL", "UNKNOWN_PARAM", "MISSING_PARAM", "TYPE_MISMATCH",
                "INVALID_JSON", "SEMANTIC_INVALID", "INVALID_MODE", "MODE_RESTRICTED",
                "CONFIRMATION_REQUIRED", "DRYRUN_REQUIRED", "COMPILING",
                "TARGET_NOT_FOUND", "MISSING_PACKAGE",
            };
        private static Dictionary<string, RecommendationHealth> _recommendationHealthCache;
        private static long _recommendationHealthCacheAtTicks;

        public static event Action OnChanged;

        /// <summary>
        /// Master switch, per project (<see cref="ProjectPrefs"/>, on by default). When off, <see cref="Record"/> returns
        /// immediately. The getter reads the settings store (and possibly EditorPrefs for the pre-3.0 global value), so it
        /// must be called on the main thread — every Record call site satisfies this (skill execution already runs on the
        /// main thread).
        /// </summary>
        public static bool Enabled
        {
            get => ProjectPrefs.GetBool(PrefEnabled, true);
            set
            {
                if (ProjectPrefs.GetBool(PrefEnabled, true) == value) return;
                ProjectPrefs.SetBool(PrefEnabled, value);
                OnChanged?.Invoke();
            }
        }

        /// <summary>
        /// Appends one execution result. Non-blocking: the record is enqueued and flushed to disk (after a
        /// short delay -- see <see cref="FlushDelayMs"/>) by a thread-pool worker. Must be called on the main
        /// thread (this is where the Enabled EditorPref is read and the log path resolved, so the flush
        /// worker never touches Unity APIs).
        ///
        /// <paramref name="remotePort"/>/<paramref name="agentIdIsExplicit"/> mirror SkillsHttpServer's
        /// RequestJob fields: when the caller has an explicit X-Agent-Id header, <paramref name="agentId"/> is
        /// used as-is and no late resolution is attempted. Otherwise <paramref name="agentId"/> is only the
        /// *fallback* (whatever header/User-Agent guess was available at call time) -- BuildLine re-checks
        /// ClientProcessResolver's cache at flush time and prefers that if it has since resolved.
        ///
        /// <paramref name="error"/>/<paramref name="target"/> are written only for failed (<paramref name="ok"/>=false)
        /// lines. Callers pass them already path-redacted and truncated (see <see cref="SanitizeError"/>/<see cref="SanitizeTarget"/>).
        ///
        /// <paramref name="workflowMs"/> is the workflow history bookkeeping time of a tracked write (written as wfMs when present).
        /// </summary>
        public static void Record(string skill, string agentId, string mode, bool ok, string errorCode, long durationMs, int remotePort = -1, bool agentIdIsExplicit = false, string error = null, string target = null, long? workflowMs = null) =>
            RecordAction(skill, null, agentId, mode, ok, errorCode, durationMs, remotePort, agentIdIsExplicit, error, target, workflowMs);

        // Keep the public Record signature stable for existing callers.
        internal static void RecordAction(string skill, string action, string agentId, string mode, bool ok,
            string errorCode, long durationMs, int remotePort = -1, bool agentIdIsExplicit = false,
            string error = null, string target = null, long? workflowMs = null)
        {
            try
            {
                if (!Enabled) return;
                // Resolve and cache the path on the main thread, so FlushPending (a worker
                // thread) can reuse the cached value instead of reading Application.dataPath off the main thread.
                GetLogPath();
                _queue.Enqueue(new PendingRecord
                {
                    Ts = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
                    Skill = skill,
                    Action = action,
                    FallbackAgentId = agentId,
                    RemotePort = remotePort,
                    AgentIdIsExplicit = agentIdIsExplicit,
                    Mode = mode,
                    Ok = ok,
                    ErrorCode = errorCode,
                    Error = error,
                    Target = target,
                    DurationMs = durationMs,
                    WorkflowMs = workflowMs,
                });
                ScheduleFlush();
            }
            catch (Exception ex)
            {
                // Telemetry must never drag down or slow the caller; best-effort and swallow the exception.
                SkillsLogger.LogWarning($"Telemetry enqueue failed: {ex.Message}");
            }
        }

        /// <summary>Resolves the absolute telemetry log path (cached after the first call).</summary>
        public static string GetLogPath()
        {
            if (_cachedPath != null) return _cachedPath;
            _cachedDir = ResolveLibraryDir();
            _cachedPath = Path.Combine(_cachedDir, LogFileName);
            return _cachedPath;
        }

        /// <summary>
        /// Builds (or returns a cached) /analytics response for the given window. window is
        /// normalized to 1h|24h|7d|all (anything else falls back to 24h).
        /// Results are cached per window for 30 seconds. Returns a complete JSON string ready to
        /// write directly into the HTTP response.
        /// </summary>
        public static string BuildAnalyticsJson(string window, string agent = null)
        {
            window = NormalizeWindow(window);
            string agentFilter = NormalizeAgentFilter(agent);
            // Filtered and unfiltered reports must never share a cache entry.
            string cacheKey = agentFilter == null ? window : window + "\n" + agentFilter;
            long now = DateTime.UtcNow.Ticks;

            lock (_analyticsCacheLock)
            {
                if (_analyticsCache.TryGetValue(cacheKey, out var cached) && now - cached.AtTicks < AnalyticsCacheTtlTicks)
                    return cached.Json;
            }

            string json;
            try
            {
                json = BuildAnalyticsJsonUncached(window, agentFilter);
            }
            catch (Exception ex)
            {
                // Aggregation is best-effort: any failure returns a well-formed empty report
                // instead of a 500, so the endpoint stays available and isn't jammed by one bad line.
                SkillsLogger.LogWarning($"Telemetry analytics build failed: {ex.Message}");
                json = JsonConvert.SerializeObject(BuildEmptyAnalytics(window, SafeEnabled()), SkillsCommon.JsonSettings);
            }

            lock (_analyticsCacheLock)
            {
                _analyticsCache[cacheKey] = new CachedAnalytics { Json = json, AtTicks = now };
            }
            return json;
        }

        /// <summary>
        /// Canonical form of the <c>?agent=</c> filter: trimmed, then folded with ClientProcessResolver's alias map
        /// (<c>claude-code</c> becomes <c>ClaudeCode</c>). Returns null when no filter was given.
        /// </summary>
        internal static string NormalizeAgentFilter(string agent)
        {
            var trimmed = agent?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : ClientProcessResolver.CanonicalizeExplicitAgentId(trimmed);
        }

        /// <summary>Failure detail: the message of a failed envelope, or null when it has none.</summary>
        internal static string ErrorMessageOf(JToken failure)
        {
            var message = (failure as JObject)?["error"];
            return message?.Type == JTokenType.String ? message.ToString() : null;
        }

        /// <summary>
        /// Reads the top-level <c>errorCode</c> and <c>error</c> of a failed response. Nested fields (for
        /// example an errorCode inside <c>details</c>) are never read. Unparseable input yields nulls.
        /// </summary>
        internal static void ReadFailureEnvelope(string json, out string errorCode, out string message)
        {
            errorCode = null;
            message = null;
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                var envelope = JObject.Parse(json);
                var code = envelope["errorCode"];
                errorCode = code?.Type == JTokenType.String ? code.ToString() : null;
                message = ErrorMessageOf(envelope);
            }
            catch (JsonException)
            {
                // Not a JSON object: there is no structured failure detail to record.
            }
        }

        /// <summary>Path-redacted error message for a failure line, cut to the telemetry limit. Main thread only.</summary>
        internal static string SanitizeError(string message) =>
            SanitizeError(message, RegistryService.ProjectPath, UserHomeFolder());

        internal static string SanitizeError(string message, string projectRoot, string homeRoot) =>
            RedactAndCut(message, MaxErrorChars, projectRoot, homeRoot);

        /// <summary>
        /// Path-redacted, short argument summary for a failure line. Main thread only.
        /// </summary>
        internal static string SanitizeTarget(string argsJson) =>
            SanitizeTarget(argsJson, RegistryService.ProjectPath, UserHomeFolder());

        /// <summary>
        /// Redacts before SummarizeArgs truncates: a long home path cut at 32 characters would otherwise leave
        /// a fragment of the user name that no longer matches the root. String values are redacted in the parsed
        /// tree, the summary is taken from that, and the summary gets one more pass for SummarizeArgs' raw-text fallback.
        /// </summary>
        internal static string SanitizeTarget(string argsJson, string projectRoot, string homeRoot)
        {
            if (string.IsNullOrWhiteSpace(argsJson)) return null;

            string summarySource;
            try
            {
                var token = JToken.Parse(argsJson);
                RedactStringValues(token, projectRoot, homeRoot);
                summarySource = token.ToString(Formatting.None);
            }
            catch (JsonException)
            {
                summarySource = argsJson;
            }

            var summary = RedactPaths(SkillsModeManager.SummarizeArgs(summarySource), projectRoot, homeRoot);
            return CutToLimit(summary, MaxTargetChars);
        }

        private static string UserHomeFolder() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        private static string RedactAndCut(string text, int maxChars, string projectRoot, string homeRoot)
        {
            if (string.IsNullOrEmpty(text)) return null;
            return CutToLimit(RedactPaths(text, projectRoot, homeRoot), maxChars);
        }

        private static string CutToLimit(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text)) return null;
            return text.Length > maxChars ? text.Substring(0, maxChars) : text;
        }

        private static void RedactStringValues(JToken token, string projectRoot, string homeRoot)
        {
            switch (token)
            {
                case JObject obj:
                    foreach (var prop in obj.Properties())
                        RedactStringValues(prop.Value, projectRoot, homeRoot);
                    break;
                case JArray array:
                    foreach (var item in array)
                        RedactStringValues(item, projectRoot, homeRoot);
                    break;
                case JValue value when value.Type == JTokenType.String:
                    value.Value = RedactPaths((string)value.Value, projectRoot, homeRoot);
                    break;
            }
        }

        /// <summary>
        /// Replaces <paramref name="projectRoot"/> with <c>&lt;project&gt;</c>, then <paramref name="homeRoot"/> with <c>~</c>.
        /// Both separator spellings are matched. The project root goes first, since it normally sits inside home.
        /// </summary>
        internal static string RedactPaths(string text, string projectRoot, string homeRoot)
        {
            if (string.IsNullOrEmpty(text)) return text;
            text = ReplacePathRoot(text, projectRoot, "<project>");
            return ReplacePathRoot(text, homeRoot, "~");
        }

        private static string ReplacePathRoot(string text, string root, string replacement)
        {
            root = root?.TrimEnd('/', '\\');
            if (string.IsNullOrEmpty(root)) return text;
            text = ReplaceAtPathBoundary(text, root.Replace('\\', '/'), replacement);
            return ReplaceAtPathBoundary(text, root.Replace('/', '\\'), replacement);
        }

        /// <summary>Replaces occurrences that are not followed by more name characters, so <c>/Users/bet</c> never eats <c>/Users/betsy</c>.</summary>
        private static string ReplaceAtPathBoundary(string text, string root, string replacement)
        {
            var sb = new StringBuilder(text.Length);
            int pos = 0;
            while (true)
            {
                int hit = text.IndexOf(root, pos, StringComparison.OrdinalIgnoreCase);
                if (hit < 0) break;
                int end = hit + root.Length;
                bool continuesName = end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_' || text[end] == '-' || text[end] == '.');
                sb.Append(text, pos, (continuesName ? end : hit) - pos);
                if (!continuesName) sb.Append(replacement);
                pos = end;
            }
            sb.Append(text, pos, text.Length - pos);
            return sb.ToString();
        }

        internal static IReadOnlyDictionary<string, RecommendationHealth> GetRecommendationHealth()
        {
            if (!SafeEnabled())
                return new Dictionary<string, RecommendationHealth>(StringComparer.OrdinalIgnoreCase);

            var now = DateTime.UtcNow.Ticks;
            lock (_analyticsCacheLock)
            {
                if (_recommendationHealthCache != null &&
                    now - _recommendationHealthCacheAtTicks < AnalyticsCacheTtlTicks)
                    return _recommendationHealthCache;
            }

            Dictionary<string, RecommendationHealth> result;
            try { result = BuildRecommendationHealth(ReadAll(), DateTime.UtcNow.AddDays(-7)); }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"Telemetry recommendation health failed: {ex.Message}");
                result = new Dictionary<string, RecommendationHealth>(StringComparer.OrdinalIgnoreCase);
            }

            lock (_analyticsCacheLock)
            {
                _recommendationHealthCache = result;
                _recommendationHealthCacheAtTicks = now;
            }
            return result;
        }

        /// <summary>Internal: synchronously drains the queue on the calling thread, to guarantee read consistency.</summary>
        internal static void FlushSync() => FlushPending();

        /// <summary>
        /// The delayed flush (see <see cref="FlushDelayMs"/>) is a thread-pool task that does not survive its domain, so
        /// whatever is still queued when a domain reload starts or the editor quits is written out here. Logs nothing.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RegisterLifecycleFlush()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            AssemblyReloadEvents.beforeAssemblyReload += FlushSync;
            EditorApplication.quitting += FlushSync;
        }

        /// <summary>
        /// Deletes telemetry records within a statistics window, using the same window values as
        /// <see cref="BuildAnalyticsJson"/>: <c>1h</c> / <c>24h</c> / <c>7d</c> / <c>all</c>.
        /// <c>all</c> wipes every retained file; other windows only delete records with
        /// <c>ts &gt;= cutoff</c> (i.e. falling within the window), and rewrite the primary log
        /// from the survivors. Always clears the analytics and recommendation caches, so the next
        /// read is fresh. Best-effort — never throws to the caller.
        /// </summary>
        /// <returns>
        /// <c>{ success, window, removed, remaining }</c>; on a hard failure returns <c>{ success:false, error }</c>.
        /// </returns>
        public static object DeleteWindow(string window)
        {
            try
            {
                window = NormalizeWindow(window);
                // Resolve the log path on the main thread before taking the write lock, so the
                // flush worker afterward never touches Application.dataPath off the main thread.
                GetLogPath();

                int removed;
                int remaining;
                lock (_writeLock)
                {
                    // Drain the in-flight queue inside the same lock, so a concurrent
                    // Record/flush can't re-append lines we're about to delete.
                    FlushPendingUnlocked();
                    var all = ReadAllUnlocked();
                    if (string.Equals(window, "all", StringComparison.Ordinal))
                    {
                        removed = all.Count;
                        remaining = 0;
                        WipeAllFilesUnlocked();
                    }
                    else
                    {
                        DateTime cutoff = WindowCutoffUtc(window);
                        var keep = new List<TelemetryRecord>(all.Count);
                        removed = 0;
                        foreach (var r in all)
                        {
                            // Timestamps that can't be parsed are always kept — only records
                            // confidently within the window get deleted (consistent with
                            // BuildAnalyticsJsonUncached, which also excludes unparseable lines from the window aggregation).
                            if (DateTime.TryParse(r.Ts, CultureInfo.InvariantCulture,
                                    DateTimeStyles.RoundtripKind, out var dt) && dt >= cutoff)
                            {
                                removed++;
                                continue;
                            }
                            keep.Add(r);
                        }
                        remaining = keep.Count;
                        RewritePrimaryUnlocked(keep);
                    }
                }

                InvalidateCaches();
                return new { success = true, window, removed, remaining };
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"Telemetry DeleteWindow failed: {ex.Message}");
                return new { success = false, error = ex.Message };
            }
        }

        /// <summary>Internal: clears the on-disk telemetry log and its rotated copies; for test use only.</summary>
        internal static void ResetForTests()
        {
            FlushPending();
            try
            {
                WipeAllFilesUnlocked();
            }
            catch { /* ignore */ }
            InvalidateCaches();
        }

        private static void InvalidateCaches()
        {
            lock (_analyticsCacheLock)
            {
                _analyticsCache.Clear();
                _recommendationHealthCache = null;
                _recommendationHealthCacheAtTicks = 0;
            }
        }

        /// <summary>
        /// Deletes the primary telemetry file and its rotated copies. The caller must hold
        /// <see cref="_writeLock"/> (or be single-threaded, as in tests).
        /// </summary>
        private static void WipeAllFilesUnlocked()
        {
            var dir = _cachedDir ?? ResolveLibraryDir();
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.EnumerateFiles(dir, "UnitySkillsTelemetry*.jsonl"))
            {
                try { File.Delete(f); } catch { /* ignore */ }
            }
        }

        /// <summary>
        /// Rewrites the primary log from <paramref name="records"/> (in time order) and deletes
        /// all rotated copies, so the retained set is exactly the surviving records.
        /// The caller must hold <see cref="_writeLock"/>.
        /// </summary>
        private static void RewritePrimaryUnlocked(List<TelemetryRecord> records)
        {
            var dir = _cachedDir ?? ResolveLibraryDir();
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var path = _cachedPath ?? Path.Combine(dir, LogFileName);

            // Delete the rotated files first, so a crash mid-write leaves at most a new primary
            // file — never a mixed state of "old rotations + a half-written primary file" that
            // would double-count records.
            for (int n = 1; n <= MaxRotatedFiles; n++)
            {
                var rotated = RotatedPath(n);
                if (File.Exists(rotated))
                {
                    try { File.Delete(rotated); } catch { /* ignore */ }
                }
            }

            if (records == null || records.Count == 0)
            {
                if (File.Exists(path))
                {
                    try { File.Delete(path); } catch { /* ignore */ }
                }
                return;
            }

            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(fs, SkillsCommon.Utf8NoBom))
            {
                foreach (var r in records)
                {
                    // Rebuild the JSONL line from the parsed record, instead of re-emitting a raw
                    // line that only barely managed to deserialize despite being corrupted.
                    var payload = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["ts"] = r.Ts,
                        ["skill"] = r.Skill,
                        ["agent"] = r.Agent,
                        ["mode"] = r.Mode,
                        ["ok"] = r.Ok,
                    };
                    if (!string.IsNullOrEmpty(r.Action)) payload["action"] = r.Action;
                    if (!r.Ok)
                    {
                        payload["errorCode"] = r.ErrorCode;
                        if (!string.IsNullOrEmpty(r.Err)) payload["err"] = r.Err;
                        if (!string.IsNullOrEmpty(r.Target)) payload["target"] = r.Target;
                    }
                    payload["ms"] = r.Ms;
                    if (r.WfMs.HasValue) payload["wfMs"] = r.WfMs.Value;
                    writer.WriteLine(JsonConvert.SerializeObject(payload, Formatting.None, SkillsCommon.JsonSettings));
                }
            }
        }

        /// <summary>
        /// Reads all telemetry lines without triggering a flush (the caller must already have
        /// flushed and must hold <see cref="_writeLock"/>).
        /// Time order matches <see cref="ReadAll"/>.
        /// </summary>
        private static List<TelemetryRecord> ReadAllUnlocked()
        {
            var records = new List<TelemetryRecord>();
            for (int n = MaxRotatedFiles; n >= 1; n--)
                ReadFileInto(RotatedPath(n), records);
            ReadFileInto(GetLogPath(), records);
            return records;
        }
    }
}

// Producer:Betsy
