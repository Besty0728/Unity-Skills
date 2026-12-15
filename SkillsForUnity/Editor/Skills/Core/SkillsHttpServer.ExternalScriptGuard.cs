using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace UnitySkills
{
    public static partial class SkillsHttpServer
    {
        private static bool HasPendingScriptWork =>
            ExternalScriptWatcherService.PendingScriptChanges || BatchPersistence.HasActiveCompileJobs;

        private static bool RejectForPendingExternalScripts(RequestJob job, string skillName)
        {
            ExternalScriptWatcherService.FlushSuppressedEvents();
            bool refreshRequested = false;
            string refreshError = null;
            BatchJobRecord startedJob = null;
            if (ExternalScriptWatcherService.PendingScriptChanges && !BatchPersistence.HasActiveCompileJobs)
            {
                try { refreshRequested = ScriptDomainRefreshDriver.RefreshExternalChanges(out startedJob); }
                catch (Exception ex)
                {
                    refreshError = ex.GetBaseException().Message;
                    SkillsLogger.LogWarning("External script preflight refresh failed: " + ex.GetBaseException().Message);
                }
            }

            string activeJobId = startedJob?.jobId ?? BatchPersistence.ActiveCompileJobId;
            bool pendingScriptChanges = ExternalScriptWatcherService.PendingScriptChanges;
            bool compileJobPending = BatchPersistence.HasActiveCompileJobs;
            if (!refreshRequested && !pendingScriptChanges && !compileJobPending && refreshError == null)
                return false;

            job.StatusCode = 503;
            job.ResponseJson = BuildPendingExternalScriptsError(
                skillName, pendingScriptChanges, refreshRequested, compileJobPending, refreshError, activeJobId);
            return true;
        }

        internal static string BuildPendingExternalScriptsError(
            string skillName,
            bool pendingScriptChanges,
            bool refreshRequested,
            bool compileJobPending,
            string refreshError,
            string activeJobId)
        {
            bool isPlaying = EditorSkills.IsPlaying;
            string waitUrl = !string.IsNullOrEmpty(activeJobId) ? AsyncJobService.BuildWaitUrl(activeJobId) : null;
            string suggestion = isPlaying
                ? "Script compilation may be deferred during Play Mode. Call POST /skill/editor with {\"action\":\"stop\"}, then retry after compilation and domain reload finish."
                : waitUrl != null
                    ? $"Poll GET {waitUrl} until compilation and domain reload finish, then retry the same request."
                    : "Wait for script compilation and domain reload to finish, then retry the same request.";

            var details = new Dictionary<string, object>
            {
                ["pendingScriptChanges"] = pendingScriptChanges,
                ["refreshRequested"] = refreshRequested,
                ["compileJobPending"] = compileJobPending,
                ["refreshError"] = refreshError,
                ["isCompiling"] = ServerAvailabilityHelper.CompilationInProgressOverrideForTests ?? EditorApplication.isCompiling,
                ["isUpdating"] = EditorApplication.isUpdating,
                ["isPlaying"] = isPlaying,
                ["assemblyReloadLocked"] = ScriptDomainRefreshDriver.AssemblyReloadLocked,
                ["suggestion"] = suggestion,
            };
            if (!string.IsNullOrEmpty(activeJobId))
            {
                details["jobId"] = activeJobId;
                details["waitUrl"] = waitUrl;
            }

            return SkillErrorResponse.Build(
                SkillErrorCode.Compiling,
                "This operation requires the updated script assemblies. Wait for compilation and domain reload to finish.",
                skill: skillName,
                details: details,
                retryStrategy: SkillErrorResponse.RetryWaitAndRetry,
                retryAfterSeconds: 5);
        }

        private static bool RequiresFreshScriptDomain(string skillName, string body) =>
            RequiresFreshScriptDomainArgs(skillName, TryParseArgsObject(body), batchParams: null);

        private static bool RequiresFreshScriptDomainArgs(string skillName, JObject args, JObject batchParams)
        {
            if (string.Equals(skillName, "component", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(skillName, "unity_event", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(skillName, "scriptable_object", StringComparison.OrdinalIgnoreCase))
                return true;

            string action = BatchAction(args, batchParams) ?? string.Empty;
            if (string.Equals(skillName, "play_scenario", StringComparison.OrdinalIgnoreCase))
                return string.Equals(action, "run", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(action, "play_capture", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(action, "input_simulate", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(skillName, "test", StringComparison.OrdinalIgnoreCase))
                return string.Equals(action, "run", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(action, "run_by_name", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(action, "list", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(action, "list_categories", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(action, "discover", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(skillName, "editor", StringComparison.OrdinalIgnoreCase))
                return string.Equals(action, "play", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(action, "execute_menu", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(skillName, "script", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(action, "info", StringComparison.OrdinalIgnoreCase))
                    return true;
                if (string.Equals(action, "analyze", StringComparison.OrdinalIgnoreCase))
                    return !HasNonEmptyPattern(args, batchParams);
            }
            return false;
        }

        private static bool HasNonEmptyPattern(JObject args, JObject batchParams)
        {
            var raw = args?.GetValue("pattern", StringComparison.OrdinalIgnoreCase);
            if (raw == null || raw.Type == JTokenType.Null)
                return false;
            if (raw is JObject rawObj && rawObj.Count == 1 && rawObj.Property("$ref") != null)
                return true;
            var resolved = StaticBatchValue(raw, batchParams);
            if (resolved is JObject resObj && resObj.Count == 1 && resObj.Property("$ref") != null)
                return true;
            return resolved != null &&
                   resolved.Type != JTokenType.Null &&
                   resolved.Type != JTokenType.Object &&
                   resolved.Type != JTokenType.Array &&
                   !string.IsNullOrEmpty(resolved.ToString());
        }

        private static JObject TryParseArgsObject(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;
            try { return SkillsCommon.ParseObjectKeepingStrings(body); }
            catch (JsonException) { return null; }
        }

        private static string RequestAction(string body)
        {
            var action = TryParseArgsObject(body)?.GetValue("action", StringComparison.OrdinalIgnoreCase);
            return action?.Type == JTokenType.String ? action.Value<string>()?.Trim() ?? string.Empty : string.Empty;
        }

        private static bool BatchNeedsFreshScriptDomain(JArray steps, JObject batchParams)
        {
            if (steps == null) return false;
            foreach (var step in steps)
            {
                string skill = GetBatchStepSkillName(step);
                var args = StaticBatchValue(GetBatchStepArgs(step), batchParams) as JObject;
                if (RequiresFreshScriptDomainArgs(skill, args, batchParams)) return true;
            }
            return false;
        }

        internal static bool RequiresFreshScriptDomainForTests(string skillName, string body) =>
            RequiresFreshScriptDomain(skillName, body);

        internal static bool BatchNeedsFreshScriptDomainForTests(JArray steps, JObject batchParams = null) =>
            BatchNeedsFreshScriptDomain(steps, batchParams);
    }
}

// Producer:Betsy
