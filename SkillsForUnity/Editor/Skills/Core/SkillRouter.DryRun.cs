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
