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
        /// <summary>A $param name aggregated across the whole step sequence (for macro-library introspection).</summary>
        internal sealed class BatchParamDeclaration
        {
            public string Name;
            public bool HasDefault;      // every node referencing this name carries an inline default
            public JToken DefaultValue;  // the first inline default seen (for display only)
        }

        /// <summary>
        /// Aggregates the $param slots declared across the whole step sequence, keyed by name, in first-seen order.
        /// A name only counts as having a default if every node that references it carries an inline "default" —
        /// even a single bare {"$param":"x"} slot makes that value required.
        /// A malformed slot ($param name isn't a string) is skipped here, and reported per-step at execution time.
        /// Consistent with the execution stage, doesn't scan string-typed args.
        /// </summary>
        internal static List<BatchParamDeclaration> CollectBatchParamDeclarations(JArray steps)
        {
            var byName = new Dictionary<string, BatchParamDeclaration>(StringComparer.Ordinal);
            var ordered = new List<BatchParamDeclaration>();
            if (steps == null)
                return ordered;

            foreach (var step in steps)
            {
                if (!(step is JObject stepObj)
                    || !stepObj.TryGetValue("args", StringComparison.OrdinalIgnoreCase, out var args)
                    || !(args is JContainer))
                    continue;

                foreach (var node in FindBatchParamNodes(args, out _))
                {
                    if (node.ParamName == null)
                        continue;
                    if (!byName.TryGetValue(node.ParamName, out var decl))
                    {
                        decl = new BatchParamDeclaration
                        {
                            Name = node.ParamName,
                            HasDefault = node.HasDefault,
                            DefaultValue = node.DefaultValue,
                        };
                        byName[node.ParamName] = decl;
                        ordered.Add(decl);
                    }
                    else if (!node.HasDefault)
                    {
                        decl.HasDefault = false;
                    }
                    else if (decl.DefaultValue == null)
                    {
                        decl.DefaultValue = node.DefaultValue;
                    }
                }
            }
            return ordered;
        }

        private static string GetBatchStepSkillName(JToken stepToken)
        {
            if (stepToken is JObject step &&
                step.TryGetValue("skill", StringComparison.OrdinalIgnoreCase, out var skillToken) &&
                skillToken != null && skillToken.Type != JTokenType.Null)
            {
                return skillToken.ToString();
            }
            return null;
        }

        /// <summary>
        /// Parses ?mode= / ?dryRun= for /skills/batch. Batch accepts dryRun/transactional
        /// (a single-skill request accepts dryRun/plan — see TryResolveRequestMode, which keeps rejecting
        /// 'transactional' so its INVALID_MODE validValues stays accurate).
        /// Any unrecognized value returns false (and writes an error response).
        /// </summary>
        private static bool TryResolveBatchRequestMode(RequestJob job, Dictionary<string, string> qs, out bool dryRun, out bool transactional)
        {
            dryRun = false;
            transactional = false;

            if (qs.TryGetValue("mode", out var modeValue) && !string.IsNullOrWhiteSpace(modeValue))
            {
                if (modeValue.Equals("dryRun", StringComparison.OrdinalIgnoreCase))
                {
                    dryRun = true;
                    return true;
                }
                if (modeValue.Equals("transactional", StringComparison.OrdinalIgnoreCase))
                {
                    transactional = true;
                    return true;
                }

                bool isPlan = modeValue.Equals("plan", StringComparison.OrdinalIgnoreCase);
                job.StatusCode = 400;
                job.ResponseJson = SkillErrorResponse.Build(
                    SkillErrorCode.InvalidMode,
                    isPlan
                        ? "Batch supports '?mode=dryRun' (validates every step without executing) and '?mode=transactional' (all-or-nothing with rollback); 'plan' is not available for /skills/batch."
                        : $"Unknown mode '{modeValue}' — request was NOT executed.",
                    skill: "skills_batch",
                    details: new
                    {
                        received = modeValue,
                        validValues = new[] { "dryRun", "transactional" },
                        hint = "Use '?mode=dryRun' to validate without executing, '?mode=transactional' for all-or-nothing execution with rollback, or omit '?mode=' entirely to execute fail-fast.",
                    },
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                return false;
            }

            return TryReadDryRunFlag(job, qs, "skills_batch", out dryRun);
        }

        private static bool IsKnownBatchParam(string[] allowed, string name)
        {
            foreach (var candidate in allowed)
            {
                if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Rejects an unrecognized query parameter on /skills/batch (400 UNKNOWN_PARAM). Returns true if rejected.
        /// </summary>
        private static bool RejectUnknownBatchQueryParams(RequestJob job, Dictionary<string, string> qs)
        {
            var unknown = new List<object>();
            foreach (var key in qs.Keys)
            {
                if (IsKnownBatchParam(RequestLevelQueryKeys, key))
                    continue;

                var entry = new Dictionary<string, object> { ["parameter"] = key };
                var hint = BatchParamHint(key);
                if (hint != null)
                    entry["hint"] = hint;
                unknown.Add(entry);
            }

            if (unknown.Count == 0)
                return false;

            job.StatusCode = 400;
            job.ResponseJson = SkillErrorResponse.Build(
                SkillErrorCode.UnknownParam,
                "Unknown query parameter(s) on POST /skills/batch — the batch was NOT executed.",
                skill: "skills_batch",
                details: new
                {
                    unknownParams = unknown,
                    allowedParams = RequestLevelQueryKeys,
                    location = "queryString",
                },
                retryStrategy: SkillErrorResponse.RetryFixAndRetry);
            return true;
        }

        /// <summary>
        /// Rejects an unrecognized top-level request-body key on /skills/batch (400 UNKNOWN_PARAM), consistent
        /// with what CollectUnknownParameters does for single-skill args.
        /// This runs before the 'steps' check, so a typo like "step" is reported as an "unknown key" itself,
        /// rather than as a missing 'steps'. Returns true if the request was rejected.
        /// </summary>
        private static bool RejectUnknownBatchBodyKeys(RequestJob job, JObject body)
        {
            var unknown = new List<object>();
            foreach (var property in body.Properties())
            {
                if (IsKnownBatchParam(BatchBodyParams, property.Name))
                    continue;

                var entry = new Dictionary<string, object> { ["parameter"] = property.Name };
                var hint = BatchParamHint(property.Name);
                if (hint != null)
                    entry["hint"] = hint;
                unknown.Add(entry);
            }

            if (unknown.Count == 0)
                return false;

            job.StatusCode = 400;
            job.ResponseJson = SkillErrorResponse.Build(
                SkillErrorCode.UnknownParam,
                "Unknown top-level field(s) in the /skills/batch body — the batch was NOT executed.",
                skill: "skills_batch",
                details: new
                {
                    unknownParams = unknown,
                    allowedParams = BatchBodyParams,
                    location = "body",
                    hint = "Per-step fields ('skill', 'args') live inside each element of 'steps', not at the top level.",
                },
                retryStrategy: SkillErrorResponse.RetryFixAndRetry);
            return true;
        }

        /// <summary>
        /// Gives targeted hints for the handful of /skills/batch keys agents actually get wrong: the singular "step",
        /// promoting a step's own fields to the top level, treating transactional as a boolean, and runAsync — this
        /// endpoint never had that parameter, since it runs every step in the same main-thread job.
        /// Returns null when there's nothing specific to say.
        /// </summary>
        private static string BatchParamHint(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "step":
                    return "Did you mean 'steps'? It takes an array of {skill, args} objects.";
                case "skill":
                case "args":
                    return "'skill' and 'args' belong to an element of 'steps', not to the top level: {\"steps\":[{\"skill\":\"...\",\"args\":{...}}]}.";
                case "transactional":
                    return "All-or-nothing execution is a mode, not a flag: use '?mode=transactional' (or body \"mode\":\"transactional\").";
                case "runasync":
                case "async":
                    return "POST /skills/batch is always synchronous — it runs every step in one main-thread job and returns all results. For a long-running background batch use the batch_job:execute skill's 'runAsync' parameter (POST /skill/batch_job:execute) and poll job:status / GET /jobs/{id}.";
                case "continueonfailure":
                case "ignoreerrors":
                    return "Did you mean 'continueOnError'?";
                case "diff":
                    return "'diff' is a query parameter, not a body field: POST /skills/batch?diff=1.";
                case "wire":
                    return "'wire' is a query parameter, not a body field: POST /skills/batch?mode=dryRun&wire=v2 returns each step's dryRun in the v2 shape.";
                case "expectinstance":
                case "expectproject":
                    return "The expected instance is a query parameter (?expectInstance=<instanceId> / ?expectProject=<name>) or an X-Expect-Instance / X-Expect-Project header, not a body field.";
                default:
                    return null;
            }
        }

        /// <summary>
        /// Reads a boolean that the client may have quoted. JSON true/false is accepted as-is, and the strings
        /// "true"/"false" are also parsed; anything else fails, so the caller can report TYPE_MISMATCH instead of
        /// silently falling back to a default.
        /// </summary>
        private static bool TryReadBatchBool(JToken token, out bool value)
        {
            value = false;
            if (token == null)
                return false;
            if (token.Type == JTokenType.Boolean)
            {
                value = token.ToObject<bool>();
                return true;
            }
            if (token.Type == JTokenType.String)
                return bool.TryParse(token.ToString().Trim(), out value);
            return false;
        }

        private static void WriteBatchTypeMismatch(RequestJob job, string parameter, JToken token, string hint)
        {
            string receivedType = token.Type.ToString().ToLowerInvariant();
            job.StatusCode = 400;
            job.ResponseJson = SkillErrorResponse.Build(
                SkillErrorCode.TypeMismatch,
                $"'{parameter}' must be a boolean — received {receivedType}. The batch was NOT executed.",
                skill: "skills_batch",
                details: new
                {
                    parameter,
                    expectedType = "boolean",
                    receivedType,
                    received = token is JContainer ? token.ToString(Formatting.None) : token.ToString(),
                    hint,
                },
                retryStrategy: SkillErrorResponse.RetryFixAndRetry);
        }

        /// <summary>
        /// Applies the request-body-level "mode"/"dryRun" on top of what the query string already resolved.
        ///
        /// <para>"mode" and "dryRun" are two independent keys, each parsed independently, query string wins on
        /// conflict. In the past one "has the query already decided" flag gated both, so a URL's
        /// <c>?mode=transactional</c> would silently drop a body <c>{"dryRun":true}</c>, actually executing a batch
        /// the caller meant to preview — the worst possible failure for a preview, invisible in the response.</para>
        ///
        /// <para>Priority order: for the same key, the URL wins over the payload; within the same slot, "mode"
        /// wins over "dryRun" (on the query-string side, this is what TryResolveBatchRequestMode's early return
        /// already implements). Across the two keys, dryRun is monotonic — any surviving explicit <c>dryRun:true</c>
        /// makes the request a preview, and <c>dryRun:false</c> never cancels <c>mode:"dryRun"</c>, because "don't
        /// decide preview from this key" and "execute for real" aren't the same statement.
        /// Biasing toward preview is the only direction where the worst case is just a wasted call.</para>
        ///
        /// <para>Even a value that loses the priority contest is still validated, so a typo is never swallowed.
        /// Returns false (and writes a 400) on an invalid value or type.</para>
        /// </summary>
        private static bool TryApplyBatchBodyMode(RequestJob job, JObject body, Dictionary<string, string> qs,
            ref bool dryRun, ref bool transactional)
        {
            bool queryOwnsMode = HasQueryValue(qs, "mode");
            bool queryOwnsDryRun = HasQueryValue(qs, "dryRun");
            bool bodyModeApplied = false;

            if (body.TryGetValue("mode", StringComparison.OrdinalIgnoreCase, out var modeToken)
                && modeToken != null && modeToken.Type != JTokenType.Null)
            {
                if (modeToken.Type != JTokenType.String)
                {
                    string receivedType = modeToken.Type.ToString().ToLowerInvariant();
                    job.StatusCode = 400;
                    job.ResponseJson = SkillErrorResponse.Build(
                        SkillErrorCode.TypeMismatch,
                        $"Body 'mode' must be a string — received {receivedType}. The batch was NOT executed.",
                        skill: "skills_batch",
                        details: new
                        {
                            parameter = "mode",
                            expectedType = "string",
                            receivedType,
                            validValues = new[] { "dryRun", "transactional" },
                        },
                        retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                    return false;
                }

                string modeValue = modeToken.ToString().Trim();
                bool bodyDryRunMode = modeValue.Equals("dryRun", StringComparison.OrdinalIgnoreCase);
                bool bodyTransactional = modeValue.Equals("transactional", StringComparison.OrdinalIgnoreCase);
                if (!bodyDryRunMode && !bodyTransactional)
                {
                    bool isPlan = modeValue.Equals("plan", StringComparison.OrdinalIgnoreCase);
                    job.StatusCode = 400;
                    job.ResponseJson = SkillErrorResponse.Build(
                        SkillErrorCode.InvalidMode,
                        isPlan
                            ? "Batch supports mode 'dryRun' (validates every step without executing) and 'transactional' (all-or-nothing with rollback); 'plan' is not available for /skills/batch."
                            : $"Unknown mode '{modeValue}' — the batch was NOT executed.",
                        skill: "skills_batch",
                        details: new
                        {
                            received = modeValue,
                            validValues = new[] { "dryRun", "transactional" },
                            location = "body",
                            hint = "Set body \"mode\":\"dryRun\" to validate without executing, \"transactional\" for all-or-nothing execution with rollback, or omit it to execute fail-fast.",
                        },
                        retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                    return false;
                }

                // This key only belongs to the request body when the URL didn't write 'mode'.
                if (!queryOwnsMode)
                {
                    bodyModeApplied = true;
                    transactional = bodyTransactional;
                    dryRun = dryRun || bodyDryRunMode;
                }
            }

            if (body.TryGetValue("dryRun", StringComparison.OrdinalIgnoreCase, out var dryRunToken)
                && dryRunToken != null && dryRunToken.Type != JTokenType.Null)
            {
                if (!TryReadBatchBool(dryRunToken, out bool bodyDryRun))
                {
                    WriteBatchTypeMismatch(job, "dryRun", dryRunToken,
                        "Use JSON true/false (or the strings \"true\"/\"false\") in the body, or '?dryRun=true' / '?mode=dryRun' in the query string.");
                    return false;
                }

                // Skip if a request-body-level 'mode' already spoke for this slot; that's priority within the
                // same slot, not a reason to ignore the URL's own dryRun key.
                if (!queryOwnsDryRun && !bodyModeApplied)
                    dryRun = dryRun || bodyDryRun;
            }

            return true;
        }

        /// <summary>
        /// Whether the query string carries a usable value for this key — the same "present and non-blank" test
        /// the ?mode= / ?dryRun= parsers use, so "?dryRun=" counts as "the caller didn't decide" in both places.
        /// </summary>
        private static bool HasQueryValue(Dictionary<string, string> qs, string key) =>
            qs.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);

        /// <summary>
        /// A transactional batch relies on the editor's undo stack to promise "all or nothing", so anything that
        /// would break that promise is rejected up front (400 SEMANTIC_INVALID) rather than failing mid-execution:
        /// unknown/malformed steps, a skill that might trigger a domain reload (wipes the undo stack), a runtime call or
        /// particle playback (effects the undo stack never records), and continueOnError=true (a transaction is
        /// fail-fast by definition). Returns true if the batch was rejected.
        /// </summary>
        internal static bool IsRuntimeInvocationSkill(string name, string action = null)
        {
            var key = string.IsNullOrWhiteSpace(action) ? name : name + ":" + action.Trim();
            switch (key?.ToLowerInvariant())
            {
                case "component_invoke_method":
                case "component_invoke_method_batch":
                case "component:invoke":
                case "play_scenario:run":
                case "play_scenario:input_simulate":
                case "play_scenario:play_capture":
                case "ui_runtime:interact":
                    return true;
                default:
                    return false;
            }
        }

        private static bool RejectTransactionalPrecheck(RequestJob job, JArray steps, JObject batchParams, bool continueOnError)
        {
            if (continueOnError)
            {
                job.StatusCode = 400;
                job.ResponseJson = SkillErrorResponse.Build(
                    SkillErrorCode.SemanticInvalid,
                    "'continueOnError=true' conflicts with '?mode=transactional': a transaction is all-or-nothing, so execution can never continue past a failed step. Remove one of the two.",
                    skill: "skills_batch",
                    details: new { mode = "transactional", continueOnError = true },
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                return true;
            }

            var violations = new List<(int step, string skill, string reason)>();
            for (int i = 0; i < steps.Count; i++)
            {
                string name = GetBatchStepSkillName(steps[i]);
                string reason = null;
                if (string.IsNullOrWhiteSpace(name))
                    reason = "step is not an object with a non-empty 'skill' field";
                else if (!SkillRouter.TryGetSkill(name, out var info))
                    reason = "unknown skill";
                else
                {
                    var policy = ResolveBatchStepPolicy(info, steps[i], batchParams);
                    if (IsRuntimeInvocationSkill(name, policy.Action) || (info.HasActions && policy.Action == null &&
                        info.Actions.Values.Any(a => IsRuntimeInvocationSkill(name, a.Action))))
                        reason = "runtime calls have side effects the undo stack cannot roll back; specify a transactional action or run this step outside the transaction";
                    else if (ParticleSkills.IsPlaybackSkill(name))
                        reason = "particle playback (play, pause, stop, simulate, emit) is runtime state the undo stack does not record, so a rollback could not undo it; run it outside the transaction";
                    else if (policy.MayTriggerReload)
                        reason = "the skill declares MayTriggerReload — a domain reload wipes the editor undo stack, so the transactional rollback promise cannot be kept";
                }

                if (reason != null)
                    violations.Add((i, name, reason));
            }

            if (violations.Count == 0)
                return false;

            var first = violations[0];
            job.StatusCode = 400;
            job.ResponseJson = SkillErrorResponse.Build(
                SkillErrorCode.SemanticInvalid,
                $"Transactional batch rejected before execution: steps[{first.step}] ('{first.skill ?? "?"}') — {first.reason}." +
                (violations.Count > 1 ? $" {violations.Count - 1} more violation(s) listed in details." : string.Empty),
                skill: "skills_batch",
                details: new
                {
                    mode = "transactional",
                    violations = violations.Select(v => new { v.step, v.skill, v.reason }).ToArray(),
                },
                retryStrategy: SkillErrorResponse.RetryFixAndRetry);
            return true;
        }
    }
}

// Producer:Betsy
