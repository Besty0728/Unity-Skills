using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    public static partial class SkillRouter
    {
        public static string Execute(string name, string json)
        {
            return Execute(name, json, captureDiff: false);
        }

        /// <summary>
        /// Executes a skill. When <paramref name="captureDiff"/> is true (POST /skill/{name}?diff=1),
        /// captures a semantic scene diff as a pure side-channel observer, attached to a successful response as a top-level "sceneDiff" field --
        /// telling the caller what this operation actually changed. The diff never affects execution: the undo/workflow/error branches are left entirely untouched,
        /// and any diff failure only degrades sceneDiff to {error:...}, without affecting the skill's result.
        /// When captureDiff is false, output is byte-for-byte identical to before.
        /// </summary>
        public static string Execute(string name, string json, bool captureDiff) => Execute(name, json, captureDiff, null);

        /// <summary>
        /// <paramref name="dryRunGate"/> is non-null only for POST /skill/{name}: that is the one caller the dryRun policy
        /// gates. The panel, tests, /skills/batch steps and approval replays pass null and are never gated here.
        /// </summary>
        internal static string Execute(string name, string json, bool captureDiff, DryRunGateContext dryRunGate)
        {
            // Cleared before any return, so an early one (SKILL_NOT_FOUND) never hands the previous call's time to telemetry.
            _lastWorkflowEndMs = null;
            Initialize();
            if (!_skills.TryGetValue(name, out var skill))
            {
                return ResolveSkillNotFound(name, json);
            }

            bool autoStartedWorkflow = false;
            var wrapWithUndoTransaction = false;
            int undoGroup = -1;
            int workflowSnapshotCountBefore = WorkflowManager.CurrentTask?.snapshots?.Count ?? 0;
            // Name-resolution notes the finder records while this call runs (e.g. a substring match); attached to the response.
            List<string> resolutionNotes = null;
            // In the persisted editor change log, attributes the changes this call caused (including the
            // end-of-frame ObjectChangeEvent) to REST.
            EditorChangeTrackerService.BeginRestExecution();
            try
            {
                // Discards notes a previous call left behind, so everything drained below belongs to this call.
                GameObjectFinder.DrainResolutionNotes();
                var validation = ValidateParameters(skill, json);
                var legacyImport = ResolveLegacyAssetImportRequest(name, validation);
                if (legacyImport != null) return legacyImport;
                resolutionNotes = MergeResolutionNotes(resolutionNotes);
                var resolvedAction = validation.ResolvedAction;
                var policy = validation.EffectivePolicy ?? skill.ResolvePolicy();

                // A failed validation answers with the full correction report: the first failing bucket still picks the
                // errorCode and message (same order as always), while details carries every bucket and the parameter list,
                // so one response is enough to fix everything. Nothing has been touched yet, so these returns need no unwinding.
                if (validation.UnknownParams.Count > 0)
                {
                    var fixes = BuildUnknownParamFixes(name, validation.UnknownParams);
                    return SkillErrorResponse.Build(
                        SkillErrorCode.UnknownParam,
                        $"Unknown parameters: {string.Join(", ", ExtractValidationParameterNames(validation.UnknownParams))}",
                        skill: name,
                        details: new
                        {
                            unknownParams = validation.UnknownParams.ToArray(),
                            allowedParams = GetEffectiveParameterNames(skill, resolvedAction),
                            validation = BuildValidationBlock(validation),
                            parameters = BuildParameterReport(skill, resolvedAction)
                        },
                        suggestedFixes: fixes,
                        retryStrategy: SkillErrorResponse.RetryFixAndRetry,
                        extra: ResolutionNotesExtra(resolutionNotes));
                }

                if (validation.MissingParams.Count > 0)
                {
                    var missingMessage = validation.AllowedActions != null &&
                                         string.Equals(validation.MissingParams[0], "action", StringComparison.OrdinalIgnoreCase)
                        ? $"Missing required parameter: action. Allowed actions: {string.Join(", ", validation.AllowedActions)}"
                        : $"Missing required parameter: {validation.MissingParams[0]}";
                    object missingDetails = validation.AllowedActions != null
                        ? (object)new
                        {
                            missingParams = validation.MissingParams.ToArray(),
                            allowedActions = validation.AllowedActions,
                            allowedParams = GetEffectiveParameterNames(skill, resolvedAction),
                            validation = BuildValidationBlock(validation),
                            parameters = BuildParameterReport(skill, resolvedAction)
                        }
                        : new
                        {
                            missingParams = validation.MissingParams.ToArray(),
                            allowedParams = GetEffectiveParameterNames(skill, resolvedAction),
                            validation = BuildValidationBlock(validation),
                            parameters = BuildParameterReport(skill, resolvedAction)
                        };
                    return SkillErrorResponse.Build(
                        SkillErrorCode.MissingParam,
                        missingMessage,
                        skill: name,
                        details: missingDetails,
                        retryStrategy: SkillErrorResponse.RetryFixAndRetry,
                        extra: ResolutionNotesExtra(resolutionNotes));
                }

                if (validation.TypeErrors.Count > 0)
                {
                    var firstTypeError = validation.TypeErrors[0];
                    var message = SkillResultHelper.TryGetMemberValue(firstTypeError, "error", out var errorValue) && errorValue != null
                        ? errorValue.ToString()
                        : "Parameter type mismatch";
                    object typeDetails = validation.AllowedActions != null
                        ? (object)new
                        {
                            typeErrors = validation.TypeErrors.ToArray(),
                            allowedActions = validation.AllowedActions,
                            allowedParams = GetEffectiveParameterNames(skill, resolvedAction),
                            validation = BuildValidationBlock(validation),
                            parameters = BuildParameterReport(skill, resolvedAction)
                        }
                        : new
                        {
                            typeErrors = validation.TypeErrors.ToArray(),
                            allowedParams = GetEffectiveParameterNames(skill, resolvedAction),
                            validation = BuildValidationBlock(validation),
                            parameters = BuildParameterReport(skill, resolvedAction)
                        };
                    return SkillErrorResponse.Build(
                        SkillErrorCode.TypeMismatch,
                        message,
                        skill: name,
                        details: typeDetails,
                        retryStrategy: SkillErrorResponse.RetryFixAndRetry,
                        extra: ResolutionNotesExtra(resolutionNotes));
                }

                if (validation.SemanticErrors.Count > 0)
                {
                    var actionFixes = BuildInvalidActionFixes(name, validation.SemanticErrors);
                    object semanticDetails = validation.AllowedActions != null
                        ? (object)new
                        {
                            semanticErrors = validation.SemanticErrors.ToArray(),
                            allowedActions = validation.AllowedActions,
                            warnings = validation.Warnings.Count > 0 ? validation.Warnings.ToArray() : null,
                            allowedParams = GetEffectiveParameterNames(skill, resolvedAction),
                            validation = BuildValidationBlock(validation),
                            parameters = BuildParameterReport(skill, resolvedAction)
                        }
                        : new
                        {
                            semanticErrors = validation.SemanticErrors.ToArray(),
                            warnings = validation.Warnings.Count > 0 ? validation.Warnings.ToArray() : null,
                            allowedParams = GetEffectiveParameterNames(skill, resolvedAction),
                            validation = BuildValidationBlock(validation),
                            parameters = BuildParameterReport(skill, resolvedAction)
                        };
                    var semanticMessage = ExtractValidationMessage(validation.SemanticErrors[0], "Semantic validation failed");
                    var classification = SkillErrorClassifier.Classify(semanticMessage);
                    bool targetMissing = resolvedAction != null && classification.Code == SkillErrorCode.TargetNotFound;
                    var extra = targetMissing
                        ? SkillErrorResponse.WithTargetNotFoundInstance(SkillErrorCode.TargetNotFound, null, SkillErrorResponse.CurrentInstanceLabel())
                        : null;
                    return SkillErrorResponse.Build(
                        targetMissing ? SkillErrorCode.TargetNotFound : SkillErrorCode.SemanticInvalid,
                        semanticMessage,
                        skill: name,
                        details: semanticDetails,
                        suggestedFixes: targetMissing ? classification.SuggestedFixes :
                            actionFixes ?? (classification.Code == SkillErrorCode.SemanticInvalid ? classification.SuggestedFixes : null),
                        relatedSkills: targetMissing ? classification.RelatedSkills : null,
                        retryStrategy: targetMissing ? classification.RetryStrategy : SkillErrorResponse.RetryFixAndRetry,
                        extra: WithResolutionNotes(extra, resolutionNotes));
                }

                // The surface profile gate. Must run *before* the permission gate -- this ordering is itself a contract:
                // the permission tier answers "can this skill run," the profile answers "did the user even put it on the menu."
                // Bypass mode and the allowlist are authorization, so they cannot lift an exclusion -- only the user switching the profile back to full can.
                // If the profile gate ran second, Bypass could hand out a skill the panel marks hidden.
                var surfaceGate = ApplySurfaceGate(skill, policy, name);
                if (surfaceGate != null)
                    return surfaceGate;

                // The declared-package gate: a pure metadata check with no side effects. After the surface gate, so a hidden
                // skill never sends the agent off to install a package for a call it can never make; before the permission
                // gate, so the user is never asked to approve a call that can only fail.
                if (validation.MissingPackages.Count > 0)
                    return BuildMissingPackageResponse(skill, policy, name, validation, resolutionNotes);

                // The dryRun policy gate: after validation and the terminal surface / package verdicts (a token for a call
                // that can never run is waste), before the permission gate (the user is never asked to approve a call that
                // then bounces for a missing token, and a consumed token is not asked for again by the grant replay).
                if (dryRunGate != null)
                {
                    var dryRunRequired = ApplyDryRunPolicyGate(skill, policy, name, json, dryRunGate);
                    if (dryRunRequired != null)
                        return dryRunRequired;
                }

                // The permission tier gate. Placed before the high-risk confirmation gate, so a skill that is both FullAuto and high-risk
                // reports MODE_RESTRICTED first; the ConfirmationToken step only matters once the skill is already allowed to run.
                var modeGate = ApplyModeGate(skill, policy, name, validation);
                if (modeGate != null)
                    return modeGate;

                // Confirmation gate: once ConfirmationTokenService.RequireConfirmation is enabled,
                // a high-risk skill requires an explicit one-time token.
                // Off by default -- enable it in Window > UnitySkills > Server > Settings.
                if (ConfirmationTokenService.RequireConfirmation && ConfirmationTokenService.IsHighRisk(policy))
                {
                    var gateResult = ApplyConfirmationGate(skill, policy, name, json, validation);
                    if (gateResult != null)
                        return gateResult;
                }

                var args = validation.Args;
                var invoke = validation.InvokeArgs;

                wrapWithUndoTransaction = !policy.ReadOnly
                    && !_transactionlessSkills.Contains(policy.PermissionKey)
                    && !_transactionlessSkills.Contains(name);

                // Pre-capture for the semantic diff (?diff=1). A pure side-channel observer, positioned after the permission gates and before invoke;
                // skipped for read-only skills (nothing to diff against). CaptureBefore fully isolates its own exceptions internally.
                SkillSceneDiff.DiffCapture diffCapture = null;
                if (captureDiff && !policy.ReadOnly)
                    diffCapture = SkillSceneDiff.CaptureBefore(args);

                if (wrapWithUndoTransaction)
                {
                    UnityEditor.Undo.IncrementCurrentGroup();
                    UnityEditor.Undo.SetCurrentGroupName($"Skill: {policy.PermissionKey}");
                    undoGroup = UnityEditor.Undo.GetCurrentGroup();
                }

                // ========== Automatic workflow recording ==========
                if (policy.TracksWorkflow && !WorkflowManager.IsRecording)
                {
                    var desc = $"{policy.PermissionKey} - {(json?.Length > 80 ? json.Substring(0, 80) + "..." : json ?? "")}";
                    WorkflowManager.BeginAutoTask(policy, desc, DescribeWorkflowTarget(args));
                    autoStartedWorkflow = true;
                }

                // Automatically snapshots the target objects *before* the skill executes, to support rollback.
                // A skill that manages its own dedicated snapshot opts out via SkipAutoPresnapshot, to avoid a redundant generic backup.
                if (WorkflowManager.IsRecording && !policy.SkipAutoPresnapshot)
                {
                    TrySnapshotTargetsFromArgs(args);
                }
                // ==============================================

                // verbose control
                bool verbose = true; // Defaults to true when unspecified, for backward compatibility with direct calls
                if (!SkillDeclaresParameter(skill, resolvedAction, "verbose") &&
                    args.TryGetValue("verbose", StringComparison.OrdinalIgnoreCase, out var verboseToken))
                {
                    // TryParseVerboseFlag is shared with ValidateParameters's dryRun-time check
                    // (ValidateReservedBodyParameters), so the two paths accept and reject the same values.
                    if (!TryParseVerboseFlag(verboseToken, out verbose))
                    {
                        // Nothing has been invoked yet at this point; roll back the bookkeeping started above,
                        // consistent with the catch handling below.
                        if (autoStartedWorkflow && WorkflowManager.IsRecording)
                            WorkflowManager.AbortTask();
                        else if (WorkflowManager.IsRecording)
                            WorkflowManager.TruncateCurrentTask(workflowSnapshotCountBefore);
                        if (undoGroup >= 0)
                            UnityEditor.Undo.RevertAllInCurrentGroup();

                        return SkillErrorResponse.Build(
                            SkillErrorCode.TypeMismatch,
                            $"Parameter 'verbose' must be a boolean (true/false), got: {verboseToken.ToString(Formatting.None)}",
                            skill: name,
                            details: new { typeErrors = new object[] { new { parameter = "verbose", expectedType = "boolean", error = $"Cannot convert {verboseToken.Type} to Boolean" } } },
                            retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                    }
                    args.Remove("verbose");
                }

                // Pagination control for Summary mode.
                // Skipped if the skill itself declares a parameter with the same name: 'limit' belongs to asset_find/light_find_all/etc. themselves,
                // and must reach them as their own parameter rather than being swallowed by the envelope layer as pagination (which would also wrap small results in a page).
                int? offset = null;
                int? limit = null;

                if (args.TryGetValue("pageOffset", StringComparison.OrdinalIgnoreCase, out var pageOffsetToken))
                {
                    if (!TryReadPagingArg(pageOffsetToken, "pageOffset", 0, out var value, out var error))
                    {
                        UnwindBeforeInvoke(autoStartedWorkflow, workflowSnapshotCountBefore, undoGroup);
                        return SkillErrorResponse.Build(SkillErrorCode.TypeMismatch, error, skill: name,
                            retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                    }
                    offset = value;
                    args.Remove("pageOffset");
                }

                if (args.TryGetValue("pageLimit", StringComparison.OrdinalIgnoreCase, out var pageLimitToken))
                {
                    if (!TryReadPagingArg(pageLimitToken, "pageLimit", 1, out var value, out var error))
                    {
                        UnwindBeforeInvoke(autoStartedWorkflow, workflowSnapshotCountBefore, undoGroup);
                        return SkillErrorResponse.Build(SkillErrorCode.TypeMismatch, error, skill: name,
                            retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                    }
                    limit = value;
                    args.Remove("pageLimit");
                }

                if (!offset.HasValue && !SkillDeclaresParameter(skill, resolvedAction, "offset") &&
                    args.TryGetValue("offset", StringComparison.OrdinalIgnoreCase, out var offsetToken))
                {
                    if (!TryReadPagingArg(offsetToken, "offset", minValue: 0, out var offsetValue, out var offsetError))
                    {
                        // Nothing has been invoked yet at this point; roll back the bookkeeping started above.
                        UnwindBeforeInvoke(autoStartedWorkflow, workflowSnapshotCountBefore, undoGroup);
                        return SkillErrorResponse.Build(
                            SkillErrorCode.TypeMismatch,
                            offsetError,
                            skill: name,
                            details: new { typeErrors = new object[] { new { parameter = "offset", expectedType = "integer", error = offsetError } } },
                            retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                    }
                    offset = offsetValue;
                    args.Remove("offset");
                }

                if (!limit.HasValue && !SkillDeclaresParameter(skill, resolvedAction, "limit") &&
                    args.TryGetValue("limit", StringComparison.OrdinalIgnoreCase, out var limitToken))
                {
                    if (!TryReadPagingArg(limitToken, "limit", minValue: 1, out var limitValue, out var limitError))
                    {
                        UnwindBeforeInvoke(autoStartedWorkflow, workflowSnapshotCountBefore, undoGroup);
                        return SkillErrorResponse.Build(
                            SkillErrorCode.TypeMismatch,
                            limitError,
                            skill: name,
                            details: new { typeErrors = new object[] { new { parameter = "limit", expectedType = "integer", error = limitError } } },
                            retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                    }
                    limit = limitValue;
                    args.Remove("limit");
                }

                // Discard notes from the workflow pre-snapshot / diff pre-capture: they look up the names a create is about to
                // make, which says nothing about what the skill itself resolves (the skill records its own notes again).
                GameObjectFinder.DrainResolutionNotes();
                var result = skill.Method.Invoke(null, invoke);
                // Drained before the success envelope is built: the entityId enrichment there looks objects up by name
                // again, and those lookups describe the response, not what the skill resolved.
                resolutionNotes = MergeResolutionNotes(resolutionNotes);

                if (!policy.ReadOnly)
                    UnityEditor.Undo.FlushUndoRecordObjects();

                if (SkillResultHelper.TryGetErrorContext(result, out var errorContext))
                {
                    if (autoStartedWorkflow && WorkflowManager.IsRecording)
                        WorkflowManager.AbortTask();
                    else if (WorkflowManager.IsRecording)
                        WorkflowManager.TruncateCurrentTask(workflowSnapshotCountBefore);

                    if (undoGroup >= 0)
                        UnityEditor.Undo.RevertAllInCurrentGroup();

                    // Every skill's business error funnels in here. Whatever the skill itself declared takes priority field by field;
                    // the classifier only fills gaps, so the roughly 700 skills that just return { error = "..." } still get an error code
                    // and retry strategy, instead of a uniform SKILL_ERROR + abort. Declaring errorCode also pulls the rest of the fields along,
                    // keeping a partial declaration self-consistent.
                    var classified = errorContext.Code.HasValue
                        ? SkillErrorClassifier.ForCode(errorContext.Code.Value, errorContext.Message)
                        : SkillErrorClassifier.Classify(errorContext.Message);

                    var finalCode = errorContext.Code ?? classified.Code;
                    // TARGET_NOT_FOUND names the answering editor, so a call that reached the wrong one of several running editors is visible.
                    var extra = finalCode == SkillErrorCode.TargetNotFound
                        ? SkillErrorResponse.WithTargetNotFoundInstance(finalCode, errorContext.Extra, SkillErrorResponse.CurrentInstanceLabel())
                        : errorContext.Extra;

                    return SkillErrorResponse.Build(
                        finalCode,
                        errorContext.Message,
                        skill: name,
                        suggestedFixes: errorContext.SuggestedFixes ?? classified.SuggestedFixes,
                        relatedSkills: errorContext.RelatedSkills ?? classified.RelatedSkills,
                        retryStrategy: errorContext.RetryStrategy ?? classified.RetryStrategy,
                        extra: WithResolutionNotes(extra, resolutionNotes));
                }

                // The label waits for the task this call records. Only a call that got here succeeded: a failed one returned above.
                if (policy.TracksWorkflow && TryReadCheckpointLabel(args, out var checkpointLabel))
                    WorkflowManager.SetPendingCheckpointLabel(checkpointLabel);

                // ========== Automatic workflow wrap-up ==========
                // A manual task or session records nothing here: its task reaches the log when it ends.
                if (autoStartedWorkflow)
                {
                    // On the auto-workflow path, persistence is entirely EndTask's responsibility (it appends the task's record).
                    // The cost is measured here and reaches the telemetry row through ConsumeLastWorkflowEndMs.
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    WorkflowManager.EndTask();
                    sw.Stop();
                    _lastWorkflowEndMs = sw.ElapsedMilliseconds;
                }
                // ========================================

                if (wrapWithUndoTransaction)
                {
                    // Commit the transaction
                    UnityEditor.Undo.CollapseUndoOperations(undoGroup);

                    // A skill invoked over REST never passes through the usual menu/mouse event boundaries that advance Unity's undo stack.
                    // So explicitly move to the next group, so editor_undo/editor_redo act on the change that was just completed.
                    if (!policy.ReadOnly)
                        UnityEditor.Undo.IncrementCurrentGroup();
                }

                // Post-capture and comparison for the semantic diff (?diff=1). Attached to the success envelope as a top-level "sceneDiff";
                // null on the default path, to keep output byte-for-byte unchanged. BuildSceneDiff already isolates its own exceptions --
                // the diff can never break the response, and a skill that reported an error above never reaches this point anyway.
                JToken sceneDiff = BuildSceneDiff(captureDiff, policy, diffCapture, result);

                // Explicit paging keys page the response whatever verbose says; verbose only governs the automatic truncation.
                bool explicitPaging = offset.HasValue || limit.HasValue;
                if ((!verbose || explicitPaging) && result != null)
                {
                    // "Summary Mode" logic with pagination
                    var jsonResult = JToken.FromObject(result);

                    var outputs = policy.SupportsBatchItems && SkillPlanningService.HasBatchItemsArg(args)
                        ? ActionBatchOutputNames(policy.ActionInfo)
                        : policy.Outputs;
                    // The post-process list publishes effects and a components alias for the same entries.
                    var arrayAlias = explicitPaging && policy.PermissionKey == "volume:list" &&
                        jsonResult is JObject volume && volume["effects"] is JArray effects &&
                        volume["components"] is JArray components && JToken.DeepEquals(effects, components)
                        ? "components" : null;
                    var arr = FindPageArray(jsonResult, outputs, explicitPaging, arrayAlias, out var arrayProperty);
                    if (arr == null && explicitPaging && jsonResult is JObject unpageable)
                    {
                        // Returning everything without a word would read as the page that was asked for.
                        unpageable["pagingIgnored"] = DescribeUnpageableResult(unpageable, outputs, arrayAlias);
                        return SerializeSuccessResponse(unpageable, sceneDiff, resolutionNotes);
                    }
                    if (arrayProperty != "effects")
                        arrayAlias = null;
                    // Read once: a single main-thread EditorPrefs-backed property access, reused below as both the
                    // auto-truncation trigger and the default page size, so the two can never disagree with each other.
                    int summaryPageSize = SummaryPageSize;
                    if (arr != null && ((SummaryAutoTruncate && arr.Count > summaryPageSize) || explicitPaging))
                    {
                        int startIndex = offset ?? 0;
                        int pageSize = limit ?? summaryPageSize;

                        // Clamp to a valid range
                        if (startIndex >= arr.Count)
                        {
                            // offset is beyond the array bounds, return an empty page
                            var emptyWrapper = new JObject
                            {
                                ["isTruncated"] = true,
                                ["totalCount"] = arr.Count,
                                ["offset"] = startIndex,
                                ["limit"] = pageSize,
                                ["showing"] = 0,
                                ["items"] = new JArray(),
                                ["hint"] = $"Offset {startIndex} is beyond array bounds (totalCount: {arr.Count}). To see items, pass a lower 'pageOffset' value."
                            };
                            return SerializeSuccessResponse(
                                ApplyResultPage(jsonResult, arrayProperty, arrayAlias, emptyWrapper), sceneDiff, resolutionNotes);
                        }

                        int endIndex = (int)Math.Min((long)startIndex + pageSize, arr.Count);
                        int actualCount = endIndex - startIndex;

                        var paginatedItems = new JArray();
                        for (int i = startIndex; i < endIndex; i++)
                            paginatedItems.Add(arr[i]);

                        bool hasMore = endIndex < arr.Count;
                        int? nextOffset = hasMore ? (int?)endIndex : null;

                        // Return a wrapper object carrying pagination metadata
                        var wrapper = new JObject
                        {
                            ["isTruncated"] = true,
                            ["totalCount"] = arr.Count,
                            ["offset"] = startIndex,
                            ["limit"] = pageSize,
                            ["showing"] = actualCount,
                            ["items"] = paginatedItems
                        };

                        if (hasMore)
                        {
                            // With paging keys sent, verbose=true alone returns this same page again.
                            var allItems = explicitPaging ? "drop the paging keys and pass 'verbose=true'" : "'verbose=true'";
                            wrapper["nextOffset"] = nextOffset;
                            wrapper["hint"] = $"Showing items {startIndex}-{endIndex - 1} of {arr.Count}. To see more, pass 'pageOffset={nextOffset}' (or {allItems} for all items).";
                        }
                        else
                        {
                            wrapper["hint"] = $"Showing items {startIndex}-{endIndex - 1} of {arr.Count} (last page).";
                        }

                        return SerializeSuccessResponse(
                            ApplyResultPage(jsonResult, arrayProperty, arrayAlias, wrapper), sceneDiff, resolutionNotes);
                    }
                }

                // Full mode (verbose=true without paging keys, or the result is already small): return as-is
                return SerializeSuccessResponse(result, sceneDiff, resolutionNotes);
            }
            catch (TargetInvocationException ex)
            {
                // Clean up an auto-started workflow on error
                if (autoStartedWorkflow && WorkflowManager.IsRecording)
                    WorkflowManager.AbortTask();
                else if (WorkflowManager.IsRecording)
                    WorkflowManager.TruncateCurrentTask(workflowSnapshotCountBefore);

                if (undoGroup >= 0)
                {
                    // Roll back the transaction
                    UnityEditor.Undo.RevertAllInCurrentGroup();
                }

                var inner = ex.InnerException ?? ex;
                return SkillErrorResponse.Build(
                    SkillErrorCode.Internal,
                    $"[Transactional Revert] {inner.Message}",
                    skill: name,
                    details: new { exceptionType = inner.GetType().Name },
                    retryStrategy: SkillErrorResponse.RetryWaitAndRetry,
                    extra: ResolutionNotesExtra(MergeResolutionNotes(resolutionNotes)));
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                // Malformed request body -- JObject.Parse inside ValidateParameters throws before any change or undo group
                // has been opened. This is a client error, not a server or transaction failure: return
                // InvalidJson + fix_and_retry, so the agent edits the request body instead of spinning on wait_and_retry
                // (the generic catch below would mislabel it as "[Transactional Revert]"). Consistent with DryRun.
                return SkillErrorResponse.Build(
                    SkillErrorCode.InvalidJson,
                    $"Invalid JSON: {ex.Message}",
                    skill: name,
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
            }
            catch (Exception ex)
            {
                // Clean up an auto-started workflow on error
                if (autoStartedWorkflow && WorkflowManager.IsRecording)
                    WorkflowManager.AbortTask();
                else if (WorkflowManager.IsRecording)
                    WorkflowManager.TruncateCurrentTask(workflowSnapshotCountBefore);

                if (undoGroup >= 0)
                {
                    // Roll back the transaction
                    UnityEditor.Undo.RevertAllInCurrentGroup();
                }

                return SkillErrorResponse.Build(
                    SkillErrorCode.Internal,
                    $"[Transactional Revert] {ex.Message}",
                    skill: name,
                    details: new { exceptionType = ex.GetType().Name },
                    retryStrategy: SkillErrorResponse.RetryWaitAndRetry,
                    extra: ResolutionNotesExtra(MergeResolutionNotes(resolutionNotes)));
            }
            finally
            {
                // Whatever is left was recorded after the response was decided (entityId enrichment); never carry it over.
                GameObjectFinder.DrainResolutionNotes();
                EditorChangeTrackerService.EndRestExecution();
                WorkflowManager.NoteAgentCall();
            }
        }

        private static JObject ApplyResultPage(JToken result, string arrayProperty, string arrayAlias, JObject page)
        {
            if (arrayProperty == null)
                return page;

            var preserved = (JObject)result.DeepClone();
            preserved[arrayProperty] = page["items"];
            if (arrayAlias != null)
                preserved[arrayAlias] = page["items"];
            foreach (var property in page.Properties().Where(property => property.Name != "items"))
                preserved[property.Name] = property.Value;
            return preserved;
        }

        /// <summary>
        /// The auto-workflow EndTask cost of the Execute that just returned on this thread, or null when it recorded no task;
        /// cleared by the read so a later call that records nothing never reports a stale value.
        /// </summary>
        internal static long? ConsumeLastWorkflowEndMs()
        {
            var value = _lastWorkflowEndMs;
            _lastWorkflowEndMs = null;
            return value;
        }

        public static string DryRun(string name, string json) => DryRun(name, json, WireV1);

        /// <summary>
        /// <c>?wire=v2</c> keeps every verdict field (valid / validation / impact / authorization / steps / changes) and slims the two echo
        /// blocks: <c>skill</c> becomes name, category, operation, mode, riskLevel, longRunning and a flags array; <c>parameters</c> lists only
        /// what the caller sent plus required parameters still missing. The v1 body is byte-for-byte unchanged.
        /// </summary>
        public static string DryRun(string name, string json, int wire) => DryRun(name, json, wire, issuePolicyToken: false);

        /// <summary>
        /// <paramref name="issuePolicyToken"/> is true only for POST /skill/{name}?mode=dryRun: a valid preview of a call the
        /// dryRun policy would gate then carries "dryRunToken" right after "valid". Every other preview keeps its exact bytes.
        /// </summary>
        internal static string DryRun(string name, string json, int wire, bool issuePolicyToken)
        {
            Initialize();
            if (!_skills.TryGetValue(name, out var skill))
                return ResolveSkillNotFound(name, json);

            try
            {
                GameObjectFinder.DrainResolutionNotes();
                var validation = ValidateParameters(skill, json);
                var legacyImport = ResolveLegacyAssetImportRequest(name, validation);
                if (legacyImport != null) return legacyImport;
                var policy = validation.EffectivePolicy ?? skill.ResolvePolicy();
                var planData = SkillPlanningService.BuildPlanData(skill, validation);
                // Inside a /skills/batch dry run, what this step would create becomes nameable by the steps after it.
                SkillPlanningService.RegisterPendingCreates(skill, validation, planData);
                var resolutionNotes = MergeResolutionNotes(null);
                var dryRunToken = issuePolicyToken && validation.Valid && DryRunGateApplies(skill, policy)
                    ? DryRunPolicyService.IssueToken(policy.PermissionKey, DryRunPolicyService.HashSkillArgs(skill, json))
                    : null;
                if (wire == WireV2)
                {
                    var flags = BuildPolicyFlags(policy) ?? Array.Empty<string>();
                    var compactParameters = validation.ParameterDetails
                        .Select(p => JObject.FromObject(p))
                        .Where(p => p.Value<bool?>("provided") == true || (p.Value<bool?>("required") == true && p.Value<bool?>("provided") != true))
                        .ToArray();
                    object skillBlockV2 = policy.Action != null
                        ? (object)new
                        {
                            name = skill.Name,
                            action = policy.Action,
                            permissionKey = policy.PermissionKey,
                            category = skill.Category != SkillCategory.Uncategorized ? skill.Category.ToString() : null,
                            operation = FormatOperation(policy.Operation),
                            mode = SkillsModeManager.SkillModeToWire(policy.Mode),
                            riskLevel = policy.RiskLevel,
                            longRunning = policy.LongRunning,
                            flags
                        }
                        : new
                        {
                            name = skill.Name,
                            category = skill.Category != SkillCategory.Uncategorized ? skill.Category.ToString() : null,
                            operation = FormatOperation(policy.Operation),
                            mode = SkillsModeManager.SkillModeToWire(policy.Mode),
                            riskLevel = policy.RiskLevel,
                            longRunning = policy.LongRunning,
                            flags
                        };
                    return SerializeWithResolutionNotes(new
                    {
                        status = "dryRun",
                        wire = "v2",
                        valid = validation.Valid,
                        skill = skillBlockV2,
                        parameters = compactParameters,
                        validation = BuildValidationBlock(validation),
                        impact = new
                        {
                            readOnly = policy.ReadOnly,
                            tracksWorkflow = policy.TracksWorkflow,
                            operation = FormatOperation(policy.Operation),
                            mutatesScene = policy.MutatesScene,
                            mutatesAssets = policy.MutatesAssets,
                            mayTriggerReload = policy.MayTriggerReload,
                            mayEnterPlayMode = policy.MayEnterPlayMode,
                            riskLevel = policy.RiskLevel
                        },
                        authorization = BuildAuthorizationPreview(skill, policy),
                        steps = planData?["steps"],
                        changes = planData?["changes"],
                        note = DryRunV2Note(validation.Valid && planData == null)
                    }, resolutionNotes, dryRunToken);
                }
                object skillBlockV1 = policy.Action != null
                    ? (object)new
                    {
                        name = skill.Name,
                        action = policy.Action,
                        permissionKey = policy.PermissionKey,
                        description = !string.IsNullOrEmpty(policy.ActionInfo?.Description) ? policy.ActionInfo.Description : GetEffectiveDescription(skill),
                        category = skill.Category != SkillCategory.Uncategorized ? skill.Category.ToString() : null,
                        operation = FormatOperation(policy.Operation),
                        tags = skill.Tags,
                        outputs = GetEffectiveOutputs(policy),
                        requiresInput = policy.RequiresInput,
                        readOnly = policy.ReadOnly,
                        tracksWorkflow = policy.TracksWorkflow,
                        mutatesScene = policy.MutatesScene,
                        mutatesAssets = policy.MutatesAssets,
                        mayTriggerReload = policy.MayTriggerReload,
                        mayEnterPlayMode = policy.MayEnterPlayMode,
                        supportsDryRun = policy.SupportsDryRun,
                        longRunning = policy.LongRunning,
                        riskLevel = policy.RiskLevel,
                        requiresPackages = policy.RequiresPackages,
                        mode = SkillsModeManager.SkillModeToWire(policy.Mode),
                        approvalBehavior = SkillsModeManager.ApprovalBehaviorForPolicy(policy)
                    }
                    : new
                    {
                        name = skill.Name,
                        description = GetEffectiveDescription(skill),
                        category = skill.Category != SkillCategory.Uncategorized ? skill.Category.ToString() : null,
                        operation = FormatOperation(policy.Operation),
                        tags = skill.Tags,
                        outputs = GetEffectiveOutputs(policy),
                        requiresInput = policy.RequiresInput,
                        readOnly = policy.ReadOnly,
                        tracksWorkflow = policy.TracksWorkflow,
                        mutatesScene = policy.MutatesScene,
                        mutatesAssets = policy.MutatesAssets,
                        mayTriggerReload = policy.MayTriggerReload,
                        mayEnterPlayMode = policy.MayEnterPlayMode,
                        supportsDryRun = policy.SupportsDryRun,
                        // Always output, regardless of value. This flag used to exist only in ?wire=v2's sparse "flags" array,
                        // so the default surface (the v1 payload and this preview) never mentioned that the call about to be made
                        // would block the main thread (and the whole HTTP queue) for seconds. The preview is exactly the place that should say this:
                        // outputting it only when true would make "absent" ambiguous between "fast" and "old version," so both values are emitted.
                        longRunning = policy.LongRunning,
                        riskLevel = policy.RiskLevel,
                        requiresPackages = policy.RequiresPackages,
                        mode = SkillsModeManager.SkillModeToWire(policy.Mode),
                        approvalBehavior = SkillsModeManager.ApprovalBehaviorForPolicy(policy)
                    };
                return SerializeWithResolutionNotes(new
                {
                    status = "dryRun",
                    valid = validation.Valid,
                    skill = skillBlockV1,
                    parameters = validation.ParameterDetails,
                    validation = BuildValidationBlock(validation),
                    impact = new
                    {
                        readOnly = policy.ReadOnly,
                        tracksWorkflow = policy.TracksWorkflow,
                        operation = FormatOperation(policy.Operation),
                        mutatesScene = policy.MutatesScene,
                        mutatesAssets = policy.MutatesAssets,
                        mayTriggerReload = policy.MayTriggerReload,
                        mayEnterPlayMode = policy.MayEnterPlayMode,
                        riskLevel = policy.RiskLevel
                    },
                    authorization = BuildAuthorizationPreview(skill, policy),
                    steps = planData?["steps"],
                    changes = planData?["changes"],
                    note = "No execution performed"
                }, resolutionNotes, dryRunToken);
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                return SkillErrorResponse.Build(
                    SkillErrorCode.InvalidJson,
                    $"Invalid JSON: {ex.Message}",
                    skill: name,
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
            }
            catch (Exception ex)
            {
                // Even valid JSON can still crash plan/semantic validation (e.g. an NRE). Reporting this case as INVALID_JSON
                // would send the agent into repeatedly rewriting a request body that was never the problem; so, following Execute's catch split,
                // the real failure is reported honestly.
                return SkillErrorResponse.Build(
                    SkillErrorCode.Internal,
                    $"Dry-run failed: {ex.Message}",
                    skill: name,
                    details: new { exceptionType = ex.GetType().Name },
                    retryStrategy: SkillErrorResponse.Abort);
            }
        }

        /// <summary>
        /// The v2 dryRun note says what valid:true covers. A valid preview without planner output checked parameters only,
        /// so it must not read as "the target exists". An invalid one keeps the short note; its errors say the rest
        /// (a planner that rejects a missing target also returns no output).
        /// </summary>
        private static string DryRunV2Note(bool validWithoutPlan) => validWithoutPlan
            ? "No execution performed. valid:true = no validation errors; warnings never block; this skill has no planner, so the target was not looked up."
            : "No execution performed. valid:true = no validation errors; warnings never block.";

        // ========== Correction report and resolution notes ==========

        internal const string ResolutionNotesKey = "resolutionNotes";

        public static string Plan(string name, string json)
        {
            Initialize();
            if (!_skills.TryGetValue(name, out var skill))
                return ResolveSkillNotFound(name, json);

            try
            {
                GameObjectFinder.DrainResolutionNotes();
                var validation = ValidateParameters(skill, json);
                var legacyImport = ResolveLegacyAssetImportRequest(name, validation);
                if (legacyImport != null) return legacyImport;
                var policy = validation.EffectivePolicy ?? skill.ResolvePolicy();
                var plan = SkillPlanningService.BuildPlan(skill, validation);
                SkillPlanningService.RegisterPendingCreates(skill, validation, plan);
                var resolutionNotes = MergeResolutionNotes(null);

                // A plan made for a skill the profile hides is a plan that can never execute, and ?mode=plan used to be the one preview
                // that never said so -- an agent would plan out the whole sequence, hit SURFACE_EXCLUDED on the very first execute,
                // with nothing in the plan having hinted at it. This uses the same block, the same shape
                // as the dry-run branch (BuildAuthorizationPreview returns the SURFACE_EXCLUDED verdict here too), so the caller only ever has to read one contract.
                // Only appended when there's actually something to say: for every skill the profile directly allows, the plan bytes stay unchanged,
                // and the plan output is already the largest of the three preview payloads. The second branch covers the "carried-write" entry points,
                // whose rejection is decided by a payload no preview has access to -- planning for a batch_execute
                // a profile is going to reject is the same trap one level up.
                if (SkillsSurfaceProfile.IsExcluded(skill, policy) ||
                    SkillsSurfaceProfile.CarriedWritePreviewGate(skill.Name, policy.Action) != null)
                    plan["authorization"] = BuildAuthorizationPreview(skill, policy);

                if (resolutionNotes != null && resolutionNotes.Count > 0)
                    plan[ResolutionNotesKey] = resolutionNotes.ToArray();

                return JsonConvert.SerializeObject(plan, _jsonSettings);
            }
            catch (Newtonsoft.Json.JsonException ex)
            {
                return SkillErrorResponse.Build(
                    SkillErrorCode.InvalidJson,
                    $"Invalid JSON: {ex.Message}",
                    skill: name,
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
            }
            catch (Exception ex)
            {
                // Even valid JSON can still crash plan/semantic validation (e.g. an NRE). Reporting this case as INVALID_JSON
                // would send the agent into repeatedly rewriting a request body that was never the problem; so, following Execute's catch split,
                // the real failure is reported honestly.
                return SkillErrorResponse.Build(
                    SkillErrorCode.Internal,
                    $"Plan failed: {ex.Message}",
                    skill: name,
                    details: new { exceptionType = ex.GetType().Name },
                    retryStrategy: SkillErrorResponse.Abort);
            }
        }
    }
}

// Producer:Betsy
