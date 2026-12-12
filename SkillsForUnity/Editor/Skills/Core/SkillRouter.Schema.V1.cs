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
        private static List<SkillInfo> FilterByNames(IEnumerable<SkillInfo> skills, string names,
            string actionFilter, out Dictionary<SkillInfo, SkillActionInfo[]> scopedActions)
        {
            var selectors = names.Split(',').Select(name => name.Trim().Split(new[] { ':' }, 2))
                .ToLookup(parts => parts[0].Trim(), parts => parts.Length == 1 ? null : parts[1].Trim(),
                    StringComparer.OrdinalIgnoreCase);
            var matches = new List<SkillInfo>();
            scopedActions = new Dictionary<SkillInfo, SkillActionInfo[]>();
            foreach (var skill in skills)
            {
                if (!selectors.Contains(skill.Name)) continue;
                var requested = new HashSet<string>(selectors[skill.Name], StringComparer.OrdinalIgnoreCase);
                // A bare resource includes every visible action even when also named with a suffix.
                if (!requested.Contains(null))
                {
                    var actions = SkillsSurfaceProfile.VisibleActions(skill)
                        .Where(a => requested.Contains(a.Action) &&
                            (actionFilter == null || string.Equals(a.Action, actionFilter, StringComparison.OrdinalIgnoreCase)))
                        .ToArray();
                    if (actions.Length == 0) continue;
                    scopedActions.Add(skill, actions);
                }
                matches.Add(skill);
            }
            return matches;
        }

        private static string BuildFilteredOutputCacheKey(Dictionary<string, string> filters, string manifestType)
        {
            // Normalizes and lowercases the keys. Every filter comparison in BuildFilteredOutput is case-insensitive
            // (category/tags/readonly use OrdinalIgnoreCase, operation's TryParse passes ignoreCase=true,
            // q goes through ToLowerInvariant), so lowercasing both keys and values together converges equivalent queries
            // (?category=GameObject and ?Category=gameobject) onto the same cache entry.
            var parts = filters.Keys
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Select(k => $"{k.ToLowerInvariant()}={(filters[k] ?? string.Empty).ToLowerInvariant()}");
            return manifestType + "|" + string.Join("|", parts);
        }

        private static bool ContainsParameter(IEnumerable<string> parameterNames, string parameterName)
        {
            return parameterNames != null &&
                parameterNames.Any(name => string.Equals(name, parameterName, StringComparison.OrdinalIgnoreCase));
        }

        private static bool SupportsSyntheticEntityId(string[] parameterNames)
        {
            return !ContainsParameter(parameterNames, EntityIdParameterName) &&
                ContainsParameter(parameterNames, "instanceId") &&
                (_entityIdPathFallbackParameters.Any(name => ContainsParameter(parameterNames, name)) ||
                 _entityIdNameFallbackParameters.Any(name => ContainsParameter(parameterNames, name)));
        }

        private static bool ShouldExposeSyntheticEntityId(SkillInfo skill) =>
            ShouldExposeSyntheticEntityId(skill, null);

        private static bool ShouldExposeSyntheticEntityId(SkillInfo skill, SkillActionInfo actionInfo)
        {
            if (skill == null || ContainsParameter(skill.ParameterNames, EntityIdParameterName))
                return false;

            if (actionInfo != null)
                return actionInfo.AllowedParameterSet != null && actionInfo.AllowedParameterSet.Contains(EntityIdParameterName);

            return skill.AllowedParameterSet != null &&
                skill.AllowedParameterSet.Contains(EntityIdParameterName);
        }

        private static string[] GetEffectiveParameterNames(SkillInfo skill, SkillActionInfo actionInfo = null)
        {
            if (actionInfo != null)
                return actionInfo.EffectiveParameterNames ?? Array.Empty<string>();

            if (skill?.ParameterNames == null)
                return Array.Empty<string>();

            if (!ShouldExposeSyntheticEntityId(skill))
                return skill.ParameterNames;

            return skill.ParameterNames
                .Concat(new[] { EntityIdParameterName })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>
        /// Whether the skill itself declares a parameter with this name. Such a name must reach it as its own parameter,
        /// and must not be swallowed by the envelope layer as a pagination parameter.
        /// </summary>
        private static bool SkillDeclaresParameter(SkillInfo skill, SkillActionInfo action, string parameterName)
        {
            if (skill == null)
                return false;
            return action == null
                ? ContainsParameter(skill.ParameterNames, parameterName)
                : ContainsParameter(action.Params, parameterName) || ContainsParameter(skill.SharedParams, parameterName);
        }

        /// <summary>
        /// Lenient boolean parse for the reserved 'verbose' body parameter: accepts a JSON bool, or the strings
        /// "true"/"false"/"1"/"0"/"yes"/"no" (ToObject&lt;bool&gt; alone accepts true/false/"true"/"false"/1/0 but
        /// rejects "1"/"yes"/"no"). Shared by Execute's own read and ValidateParameters's dryRun-time check
        /// (<see cref="ValidateReservedBodyParameters"/>), so the two paths accept and reject exactly the same
        /// values instead of dryRun silently allowing what Execute would reject as TYPE_MISMATCH.
        /// </summary>
        private static bool TryParseVerboseFlag(JToken token, out bool value)
        {
            try
            {
                value = token.ToObject<bool>();
                return true;
            }
            catch (Exception)
            {
                var raw = token.Type == JTokenType.String
                    ? token.Value<string>()?.Trim().ToLowerInvariant()
                    : null;
                if (raw == "true" || raw == "1" || raw == "yes") { value = true; return true; }
                if (raw == "false" || raw == "0" || raw == "no") { value = false; return true; }
                value = false;
                return false;
            }
        }

        /// <summary>
        /// Reads an envelope-layer pagination parameter ('offset'/'limit') as an integer no smaller than minValue.
        /// Also accepts both a JSON number and its string form ("10"), so a caller going through a query string also works.
        /// </summary>
        private static bool TryReadPagingArg(JToken token, string parameterName, int minValue, out int value, out string error)
        {
            value = 0;
            error = null;

            var raw = token.Type == JTokenType.Integer
                ? token.ToString(Formatting.None)
                : token.Type == JTokenType.String ? token.Value<string>()?.Trim() : null;
            if (!int.TryParse(raw, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            {
                error = $"Parameter '{parameterName}' must be an integer, got: {token.ToString(Formatting.None)}";
                return false;
            }

            if (parsed < minValue)
            {
                error = minValue <= 0
                    ? $"Parameter '{parameterName}' must be a non-negative integer, got: {parsed}"
                    : $"Parameter '{parameterName}' must be a positive integer, got: {parsed}";
                return false;
            }

            value = parsed;
            return true;
        }

        /// <summary>
        /// The list a summary page is cut from: the result itself when it is an array, else the first of the conventional
        /// names. Explicit paging keys also reach the sole top-level array declared by the active output contract.
        /// </summary>
        private static JArray FindPageArray(JToken result, string[] outputs, bool explicitPaging, string arrayAlias, out string propertyName)
        {
            propertyName = null;
            if (result is JArray array)
                return array;
            if (!(result is JObject obj))
                return null;

            foreach (var name in new[] { "items", "assets", "objects", "groups", "entries" })
            {
                if (obj[name] is JArray nested)
                {
                    propertyName = name;
                    return nested;
                }
            }

            if (!explicitPaging)
                return null;

            var declared = DeclaredTopLevelArrays(obj, outputs, arrayAlias);
            if (declared.Count != 1)
                return null;

            propertyName = declared[0].Name;
            return (JArray)declared[0].Value;
        }

        private static List<JProperty> DeclaredTopLevelArrays(JObject result, string[] outputs, string arrayAlias) =>
            result.Properties()
                .Where(property => property.Name != arrayAlias && property.Value is JArray &&
                    outputs != null &&
                    outputs.Any(output => string.Equals(output, property.Name, StringComparison.OrdinalIgnoreCase)))
                .ToList();

        /// <summary>
        /// Why explicit paging keys left a result whole: it declares no list, or several, so there is no one to page.
        /// Reported in the result instead of silently returning everything.
        /// </summary>
        private static string DescribeUnpageableResult(JObject result, string[] outputs, string arrayAlias)
        {
            var lists = DeclaredTopLevelArrays(result, outputs, arrayAlias).Select(property => property.Name).ToList();
            return lists.Count == 0
                ? "Paging keys ignored: this result has no list to page."
                : $"Paging keys ignored: this result has {lists.Count} lists ({string.Join(", ", lists)}), not one to page.";
        }

        /// <summary>
        /// Rolls back the workflow/undo bookkeeping opened before <c>Method.Invoke</c>, for when an envelope-layer parameter
        /// is judged invalid before anything has executed. Matches the cleanup each catch does in Execute.
        /// </summary>
        private static void UnwindBeforeInvoke(bool autoStartedWorkflow, int workflowSnapshotCountBefore, int undoGroup)
        {
            if (autoStartedWorkflow && WorkflowManager.IsRecording)
                WorkflowManager.AbortTask();
            else if (WorkflowManager.IsRecording)
                WorkflowManager.TruncateCurrentTask(workflowSnapshotCountBefore);

            if (undoGroup >= 0)
                UnityEditor.Undo.RevertAllInCurrentGroup();
        }

        private static object[] BuildParameterSchema(SkillInfo skill, bool omitNotes = false)
        {
            if (skill == null)
                return Array.Empty<object>();

            var parameters = new List<object>(skill.Parameters.Length + 1);
            for (int i = 0; i < skill.Parameters.Length; i++)
            {
                var p = skill.Parameters[i];
                var name = p.Name;
                var type = GetJsonType(p.ParameterType);
                var required = IsParameterRequired(skill, p);
                var defaultValue = p.HasDefaultValue ? p.DefaultValue?.ToString() : null;
                var description = omitNotes ? null : GetParameterDescription(skill, i);
                // Two shapes rather than a null member: v1 writes nulls, and an always-present key would change the bytes
                // of every parameter entry that carries no note.
                parameters.Add(description == null
                    ? (object)new { name, type, required, defaultValue }
                    : new { name, type, required, defaultValue, description });
            }

            if (ShouldExposeSyntheticEntityId(skill))
            {
                parameters.Add(new
                {
                    name = EntityIdParameterName,
                    type = "string",
                    required = false,
                    defaultValue = (string)null
                });
            }

            return parameters.ToArray();
        }

        // internal: /skills/batch's dry-run uses this to structurally validate $ref paths against the referenced skill's declared outputs
        // (including the synthesized entityId).
        internal static string[] GetEffectiveOutputs(SkillInfo skill) =>
            GetEffectiveOutputs(skill?.Outputs);

        internal static string[] GetEffectiveOutputs(EffectiveSkillPolicy policy) =>
            GetEffectiveOutputs(policy?.Outputs);

        internal static string[] GetEffectiveOutputs(string[] outputs)
        {
            if (outputs == null)
                return null;

            if (!outputs.Any(output => string.Equals(output, "instanceId", StringComparison.OrdinalIgnoreCase)) ||
                outputs.Any(output => string.Equals(output, EntityIdParameterName, StringComparison.OrdinalIgnoreCase)))
            {
                return outputs;
            }

            return outputs
                .Concat(new[] { EntityIdParameterName })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string GetEffectiveDescription(SkillInfo skill)
        {
            var description = skill?.Description ?? string.Empty;
            if (!ShouldExposeSyntheticEntityId(skill))
                return description;

            return description
                .Replace("name/instanceId/path", "name/entityId/instanceId/path")
                .Replace("name, instanceId, or path", "name, entityId, instanceId, or path")
                .Replace("name / instanceId / path", "name / entityId / instanceId / path");
        }

        private static object BuildManifest(IEnumerable<SkillInfo> skills, bool filtered, Dictionary<string, string> filters,
            string manifestType, bool summary = false, int wire = WireV1, string actionFilter = null,
            Dictionary<SkillInfo, SkillActionInfo[]> scopedActions = null, bool omitNotes = false)
        {
            var skillArray = skills
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            SkillActionInfo[] ActionsFor(SkillInfo skill) =>
                scopedActions != null && scopedActions.TryGetValue(skill, out var selected)
                    ? selected : SkillsSurfaceProfile.VisibleActions(skill);

            if (wire == WireV2)
                return BuildManifestV2(skillArray, filtered, filters, manifestType, summary, actionFilter, ActionsFor, omitNotes);

            return new
            {
                manifestType,
                schemaVersion = SkillSchemaVersion,
                version = SkillsLogger.Version,
                unityVersion = Application.unityVersion,
                totalSkills = skillArray.Length,
                filtered,
                filters,
                summary,
                summaryHint = summary
                    ? SummaryHintText
                    : null,
                categories = Enum.GetNames(typeof(SkillCategory)).Where(c => c != "Uncategorized").ToArray(),
                operationTypes = Enum.GetNames(typeof(SkillOperation)),
                reservedBodyParameters = _reservedBodyParameters.OrderBy(x => x).ToArray(),
                // Filtered by profile, not by query: this block is an envelope constant, so a scoped ?category=
                // fetch must still list every externally-offered tracked skill (narrowing it to the current page would change the v1 bytes
                // of every scoped query). See VisibleWorkflowTrackedSkills -- under the default profile it's the full set.
                workflowTrackedSkills = VisibleWorkflowTrackedSkills(),
                skills = summary
                    ? skillArray.Select(s => BuildSummaryEntryV1(s, ActionsFor(s)))
                    : skillArray.Select(s => BuildFullEntryV1(s, actionFilter, ActionsFor(s)))
            };
        }

        private static object BuildSummaryEntryV1(SkillInfo s, SkillActionInfo[] actions)
        {
            if (s.HasActions)
            {
                return new
                {
                    name = s.Name,
                    description = GetEffectiveDescription(s),
                    category = s.Category != SkillCategory.Uncategorized ? s.Category.ToString() : null,
                    operation = FormatOperation(s.Operation),
                    riskLevel = s.RiskLevel,
                    actions = actions.Select(a => a.Action).ToArray()
                };
            }
            return new
            {
                name = s.Name,
                description = GetEffectiveDescription(s),
                category = s.Category != SkillCategory.Uncategorized ? s.Category.ToString() : null,
                operation = FormatOperation(s.Operation),
                riskLevel = s.RiskLevel
            };
        }

        private static object BuildFullEntryV1(SkillInfo s, string actionFilter, SkillActionInfo[] actions)
        {
            if (s.HasActions)
            {
                return new
                {
                    name = s.Name,
                    description = GetEffectiveDescription(s),
                    category = s.Category != SkillCategory.Uncategorized ? s.Category.ToString() : null,
                    operation = FormatOperation(s.Operation),
                    tags = s.Tags,
                    outputs = GetEffectiveOutputs(s),
                    requiresInput = s.RequiresInput,
                    readOnly = s.ReadOnly,
                    tracksWorkflow = s.TracksWorkflow,
                    mutatesScene = s.MutatesScene,
                    mutatesAssets = s.MutatesAssets,
                    mayTriggerReload = s.MayTriggerReload,
                    mayEnterPlayMode = s.MayEnterPlayMode,
                    supportsDryRun = s.SupportsDryRun,
                    riskLevel = s.RiskLevel,
                    requiresPackages = s.RequiresPackages,
                    mode = SkillsModeManager.SkillModeToWire(s.Mode),
                    approvalBehavior = SkillsModeManager.ApprovalBehaviorForSkill(s),
                    parameters = BuildParameterSchema(s),
                    sharedParams = BuildSharedParamsV2(s),
                    actions = BuildActionsSchemaV2(s, actionFilter, includeBatchOutputs: false, visibleActions: actions)
                };
            }
            return new
            {
                name = s.Name,
                description = GetEffectiveDescription(s),
                category = s.Category != SkillCategory.Uncategorized ? s.Category.ToString() : null,
                operation = FormatOperation(s.Operation),
                tags = s.Tags,
                outputs = GetEffectiveOutputs(s),
                requiresInput = s.RequiresInput,
                readOnly = s.ReadOnly,
                tracksWorkflow = s.TracksWorkflow,
                mutatesScene = s.MutatesScene,
                mutatesAssets = s.MutatesAssets,
                mayTriggerReload = s.MayTriggerReload,
                mayEnterPlayMode = s.MayEnterPlayMode,
                supportsDryRun = s.SupportsDryRun,
                riskLevel = s.RiskLevel,
                requiresPackages = s.RequiresPackages,
                mode = SkillsModeManager.SkillModeToWire(s.Mode),
                approvalBehavior = SkillsModeManager.ApprovalBehaviorForSkill(s),
                parameters = BuildParameterSchema(s)
            };
        }

        // Shared between the v1 and v2 envelopes, so the two can never drift apart.
    }
}

// Producer:Betsy
