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
        private const string SummaryHintText = "AWARENESS ONLY — parameter schemas are omitted and descriptions are informal (human-written; some omit parameter hints entirely), not a formal signature. Before executing any skill listed here, validate its parameters with ?mode=dryRun (the server returns unknownParam suggestions + the full parameter schema) or fetch its scoped schema GET /skills/schema?category=<Category>. Do NOT guess parameters from descriptions alone.";

        internal const string MetaEndpointPath = "/skills/meta";

        // The one riskLevel value a v2 entry omits. Compared with Ordinal (not IgnoreCase),
        // so any other spelling passes through unchanged rather than being silently normalized away.
        private const string DefaultRiskLevel = "low";

        /// <summary>
        /// The per-skill values that <c>?wire=v2</c> omits from an entry, declared here once, centrally.
        /// Both the v2 envelope and <see cref="GetMeta"/> output it, and the way it's constructed guarantees the two are always identical --
        /// this block alone is what makes those omissions reversible.
        /// </summary>
        private static object BuildWireDefaults() => new
        {
            riskLevel = DefaultRiskLevel,
            supportsDryRun = true
        };

        /// <summary>
        /// <c>?wire=v2</c> envelope. Single-action skills keep the exact flat v2 entry contract;
        /// multi-action skills emit the action-grouped schema (<c>sharedParams</c> + <c>actions</c>), pruned by
        /// surface profile and optionally narrowed to a single action via <c>?action=&lt;act&gt;</c>.
        /// </summary>
        private static object BuildManifestV2(SkillInfo[] skillArray, bool filtered, Dictionary<string, string> filters, string manifestType,
            bool summary, string actionFilter, Func<SkillInfo, SkillActionInfo[]> actionsFor, bool omitNotes)
        {
            var policyTable = !filtered && !summary && manifestType == "schema" ? new ActionPolicyTable() : null;
            var entries = summary
                ? skillArray.Select(s => BuildSummaryEntryV2(s, actionsFor(s))).ToArray()
                : skillArray.Select(s => BuildFullEntryV2(s, actionFilter, policyTable, actionsFor(s), omitNotes)).ToArray();

            return new
            {
                manifestType,
                schemaVersion = SkillSchemaVersion,
                wire = "v2",
                version = SkillsLogger.Version,
                unityVersion = Application.unityVersion,
                totalSkills = skillArray.Length,
                filtered,
                filters,
                summary,
                summaryHint = summary
                    ? SummaryHintText
                    : null,
                metaUrl = MetaEndpointPath,
                defaults = BuildWireDefaults(),
                actionPolicies = policyTable?.Policies,
                batchOutputs = policyTable != null ? ActionBatchOutputNames() : null,
                skills = entries
            };
        }

        private static object BuildSummaryEntryV2(SkillInfo s, SkillActionInfo[] actions)
        {
            if (s.HasActions)
            {
                return new
                {
                    name = s.Name,
                    description = GetEffectiveDescription(s),
                    category = s.Category != SkillCategory.Uncategorized ? s.Category.ToString() : null,
                    operation = FormatOperation(s.Operation),
                    actions = actions.Select(a => a.Action).ToArray(),
                    flags = BuildSkillFlags(s),
                    riskLevel = NonDefaultRiskLevel(s),
                    supportsDryRun = s.SupportsDryRun ? (bool?)null : false
                };
            }
            return new
            {
                name = s.Name,
                description = GetEffectiveDescription(s),
                category = s.Category != SkillCategory.Uncategorized ? s.Category.ToString() : null,
                operation = FormatOperation(s.Operation),
                flags = BuildSkillFlags(s),
                riskLevel = NonDefaultRiskLevel(s),
                supportsDryRun = s.SupportsDryRun ? (bool?)null : false
            };
        }

        private static object BuildFullEntryV2(SkillInfo s, string actionFilter, ActionPolicyTable policyTable,
            SkillActionInfo[] visibleActions, bool omitNotes)
        {
            if (s.HasActions)
            {
                List<object[]> actionParameters = null;
                var actions = policyTable == null
                    ? BuildActionsSchemaV2(s, actionFilter, visibleActions: visibleActions, omitNotes: omitNotes)
                    : BuildIndexedActionsSchemaV2(s, visibleActions, policyTable, out actionParameters);
                return new
                {
                    name = s.Name,
                    category = s.Category != SkillCategory.Uncategorized ? s.Category.ToString() : null,
                    description = omitNotes ? null : GetEffectiveDescription(s),
                    tags = omitNotes ? null : s.Tags,
                    requiresPackages = s.RequiresPackages,
                    doc = SkillModuleDocs.DocFor(s.Category),
                    sharedParams = BuildSharedParamsV2(s, omitNotes),
                    actionParameters,
                    actions
                };
            }
            return new
            {
                name = s.Name,
                description = omitNotes ? null : GetEffectiveDescription(s),
                category = s.Category != SkillCategory.Uncategorized ? s.Category.ToString() : null,
                operation = FormatOperation(s.Operation),
                tags = omitNotes ? null : s.Tags,
                outputs = GetEffectiveOutputs(s),
                requiresInput = s.RequiresInput,
                flags = BuildSkillFlags(s),
                riskLevel = NonDefaultRiskLevel(s),
                supportsDryRun = s.SupportsDryRun ? (bool?)null : false,
                requiresPackages = s.RequiresPackages,
                mode = SkillsModeManager.SkillModeToWire(s.Mode),
                approvalBehavior = SkillsModeManager.ApprovalBehaviorForSkill(s),
                parameters = BuildParameterSchema(s, omitNotes),
                doc = SkillModuleDocs.DocFor(s.Category)
            };
        }

        private static Dictionary<string, object> BuildSharedParamsV2(SkillInfo s, bool omitNotes = false)
        {
            if (s?.SharedParams == null || s.SharedParams.Length == 0)
                return null;

            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var sp in s.SharedParams)
            {
                var idx = FindParameterIndex(s, sp);
                if (idx >= 0)
                {
                    var p = s.Parameters[idx];
                    dict[p.Name] = BuildCompactParamEntryV2(s, idx, p, forceArrayType: false, omitNotes: omitNotes);
                }
            }

            if (ShouldExposeSyntheticEntityId(s) &&
                dict.Keys.Any(k => string.Equals(k, "instanceId", StringComparison.OrdinalIgnoreCase)) &&
                !dict.Keys.Any(k => string.Equals(k, EntityIdParameterName, StringComparison.OrdinalIgnoreCase)))
            {
                dict[EntityIdParameterName] = new { type = "string", desc = omitNotes ? null : "Exact entityId (preferred when known)" };
            }

            return dict.Count > 0 ? dict : null;
        }

        private static Dictionary<string, object> BuildActionsSchemaV2(
            SkillInfo s, string actionFilter = null, string[] preferredOrder = null,
            bool includeBatchOutputs = true, bool onlyPreferred = false, SkillActionInfo[] visibleActions = null, bool omitNotes = false)
        {
            var visible = visibleActions ?? SkillsSurfaceProfile.VisibleActions(s);
            IEnumerable<SkillActionInfo> selected = visible;
            if (!string.IsNullOrWhiteSpace(actionFilter))
            {
                selected = visible.Where(a => string.Equals(a.Action, actionFilter, StringComparison.OrdinalIgnoreCase));
            }
            else if (preferredOrder != null && preferredOrder.Length > 0)
            {
                var orderRank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < preferredOrder.Length; i++)
                    if (!orderRank.ContainsKey(preferredOrder[i]))
                        orderRank[preferredOrder[i]] = i;
                selected = visible
                    .Select((a, idx) => (action: a, rank: orderRank.TryGetValue(a.Action, out var r) ? r : int.MaxValue, idx))
                    .Where(x => !onlyPreferred || x.rank != int.MaxValue)
                    .OrderBy(x => x.rank)
                    .ThenBy(x => x.idx)
                    .Select(x => x.action);
            }
            else if (onlyPreferred)
            {
                selected = Array.Empty<SkillActionInfo>();
            }

            var sharedSet = SharedActionParameters(s);
            var serializer = JsonSerializer.Create(_jsonSettingsV2);

            var actions = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var a in selected)
            {
                var actionSchema = BuildActionPolicyV2(a, serializer);
                if (!omitNotes && !string.IsNullOrEmpty(a.Description))
                    actionSchema["desc"] = a.Description;
                if (a.RequiredParams?.Length > 0)
                    actionSchema["required"] = JArray.FromObject(a.RequiredParams, serializer);
                var outputs = GetEffectiveOutputs(a.Outputs);
                if (outputs != null)
                    actionSchema["outputs"] = JArray.FromObject(outputs, serializer);

                var parameters = new Dictionary<string, object>(StringComparer.Ordinal);
                foreach (var index in GetActionParameterIndices(s, a, sharedSet))
                {
                    var p = s.Parameters[index];
                    parameters[p.Name] = BuildCompactParamEntryV2(s, index, p, IsBatchItemsParameter(a, p), omitNotes);
                }
                if (parameters.Count > 0)
                    actionSchema["params"] = JObject.FromObject(parameters, serializer);
                if (includeBatchOutputs && a.SupportsBatchItems)
                    actionSchema["batchOutputs"] = JArray.FromObject(ActionBatchOutputNames(a), serializer);
                actions[a.Action] = actionSchema;
            }
            return actions;
        }

        private static JObject BuildActionPolicyV2(SkillActionInfo action, JsonSerializer serializer)
        {
            return JObject.FromObject(new
            {
                op = FormatActionOperation(action.Operation),
                mode = action.Mode.ToString(),
                flags = BuildActionFlags(action),
                risk = NonDefaultRiskLevel(action.RiskLevel),
                supportsDryRun = action.SupportsDryRun ? (bool?)null : false,
                approvalBehavior = SkillsModeManager.ApprovalBehaviorForAction(action),
                requiresPackages = action.RequiresPackages?.Length > 0 ? action.RequiresPackages : null
            }, serializer);
        }

        internal static string[] ActionBatchOutputNames(SkillActionInfo action = null) =>
            action?.BatchOutputs ?? new[] { "totalItems", "successCount", "failCount", "results" };

        private static HashSet<string> SharedActionParameters(SkillInfo skill) =>
            new HashSet<string>(skill.SharedParams ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        private static bool IsBatchItemsParameter(SkillActionInfo action, ParameterInfo parameter) =>
            action.SupportsBatchItems && string.Equals(parameter.Name, "items", StringComparison.OrdinalIgnoreCase);

        private static List<int> GetActionParameterIndices(SkillInfo skill, SkillActionInfo action, HashSet<string> shared)
        {
            var indices = new List<int>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddParam(string paramName)
            {
                if (string.IsNullOrWhiteSpace(paramName) ||
                    string.Equals(paramName, "action", StringComparison.OrdinalIgnoreCase) ||
                    shared.Contains(paramName) ||
                    !seen.Add(paramName))
                {
                    return;
                }
                int index = FindParameterIndex(skill, paramName);
                if (index >= 0)
                    indices.Add(index);
            }

            foreach (var name in action.Params ?? Array.Empty<string>())
                AddParam(name);
            foreach (var name in action.RequiredParams ?? Array.Empty<string>())
                AddParam(name);
            if (action.SupportsBatchItems)
                AddParam("items");

            return indices;
        }

        // The full schema shares exact types and defaults within each skill and reuses common action policies
        // across the payload. Descriptions and parameter notes remain in scoped schemas.
        private static Dictionary<string, object> BuildIndexedActionsSchemaV2(
            SkillInfo skill, SkillActionInfo[] visibleActions, ActionPolicyTable policies, out List<object[]> actionParameters)
        {
            var definitions = new List<object[]>();
            var definitionIndices = new Dictionary<(int Index, bool IsArray), int>();
            var shared = SharedActionParameters(skill);
            var actions = new Dictionary<string, object>(StringComparer.Ordinal);

            foreach (var action in visibleActions)
            {
                var references = new List<int>();
                foreach (var paramIndex in GetActionParameterIndices(skill, action, shared))
                {
                    var parameter = skill.Parameters[paramIndex];
                    bool forceArray = IsBatchItemsParameter(action, parameter);
                    var key = (paramIndex, forceArray);
                    if (!definitionIndices.TryGetValue(key, out var reference))
                    {
                        reference = definitions.Count;
                        definitionIndices.Add(key, reference);
                        var type = forceArray ? "array" : GetJsonType(parameter.ParameterType);
                        definitions.Add(parameter.HasDefaultValue && parameter.DefaultValue != null
                            ? new object[] { parameter.Name, type, parameter.DefaultValue }
                            : new object[] { parameter.Name, type });
                    }
                    references.Add(reference);
                }
                actions[action.Action] = new
                {
                    policy = policies.GetIndex(action),
                    required = action.RequiredParams?.Length > 0 ? action.RequiredParams : null,
                    outputs = GetEffectiveOutputs(action.Outputs),
                    batchOutputs = action.BatchOutputs,
                    @params = references.Count > 0 ? references : null
                };
            }

            actionParameters = definitions.Count > 0 ? definitions : null;
            return actions;
        }

        private sealed class ActionPolicyTable
        {
            private readonly JsonSerializer _serializer = JsonSerializer.Create(_jsonSettingsV2);
            private readonly Dictionary<string, int> _indices = new Dictionary<string, int>(StringComparer.Ordinal);
            public List<JObject> Policies { get; } = new List<JObject>();

            public int GetIndex(SkillActionInfo action)
            {
                var policy = BuildActionPolicyV2(action, _serializer);
                var key = policy.ToString(Formatting.None);
                if (_indices.TryGetValue(key, out var index))
                    return index;

                index = Policies.Count;
                _indices.Add(key, index);
                Policies.Add(policy);
                return index;
            }
        }

        private static object BuildCompactParamEntryV2(SkillInfo s, int paramIndex, ParameterInfo p, bool forceArrayType, bool omitNotes)
        {
            var type = forceArrayType ? "array" : GetJsonType(p.ParameterType);
            var desc = omitNotes ? null : GetParameterDescription(s, paramIndex);
            object defaultVal = p.HasDefaultValue && p.DefaultValue != null ? p.DefaultValue : null;
            return new
            {
                type,
                desc,
                @default = defaultVal
            };
        }

        private static int FindParameterIndex(SkillInfo s, string paramName)
        {
            if (s?.Parameters == null || string.IsNullOrEmpty(paramName))
                return -1;
            for (int i = 0; i < s.Parameters.Length; i++)
            {
                if (string.Equals(s.Parameters[i].Name, paramName, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private static string FormatActionOperation(SkillOperation op)
        {
            var parts = FormatOperation(op);
            return parts == null ? null : string.Join("|", parts);
        }

        private static string NonDefaultRiskLevel(SkillInfo s) => NonDefaultRiskLevel(s?.RiskLevel);

        private static string NonDefaultRiskLevel(string riskLevel) =>
            string.IsNullOrEmpty(riskLevel) || string.Equals(riskLevel, DefaultRiskLevel, StringComparison.Ordinal)
                ? null
                : riskLevel;

        /// <summary>
        /// Replaces the six impact booleans plus longRunning in v2: lists only the flags that are set, in a fixed order to keep payload bytes stable.
        /// Null when none are set (and therefore omitted); a flag's absence from the array means false.
        /// </summary>
        private static string[] BuildSkillFlags(SkillInfo s)
        {
            var flags = new List<string>(7);
            if (s.ReadOnly) flags.Add("readOnly");
            if (s.TracksWorkflow) flags.Add("tracksWorkflow");
            if (s.MutatesScene) flags.Add("mutatesScene");
            if (s.MutatesAssets) flags.Add("mutatesAssets");
            if (s.MayTriggerReload) flags.Add("mayTriggerReload");
            if (s.MayEnterPlayMode) flags.Add("mayEnterPlayMode");
            if (s.LongRunning) flags.Add("longRunning");
            return flags.Count > 0 ? flags.ToArray() : null;
        }

        private static string[] BuildActionFlags(SkillActionInfo a)
        {
            var flags = new List<string>(8);
            if (a.ReadOnly) flags.Add("readOnly");
            if (a.TracksWorkflow) flags.Add("tracksWorkflow");
            if (a.MutatesScene) flags.Add("mutatesScene");
            if (a.MutatesAssets) flags.Add("mutatesAssets");
            if (a.MayTriggerReload) flags.Add("mayTriggerReload");
            if (a.MayEnterPlayMode) flags.Add("mayEnterPlayMode");
            if (a.LongRunning) flags.Add("longRunning");
            if (a.SupportsBatchItems) flags.Add("batchItems");
            return flags.Count > 0 ? flags.ToArray() : null;
        }

        private static string[] BuildPolicyFlags(EffectiveSkillPolicy p)
        {
            var flags = new List<string>(8);
            if (p.ReadOnly) flags.Add("readOnly");
            if (p.TracksWorkflow) flags.Add("tracksWorkflow");
            if (p.MutatesScene) flags.Add("mutatesScene");
            if (p.MutatesAssets) flags.Add("mutatesAssets");
            if (p.MayTriggerReload) flags.Add("mayTriggerReload");
            if (p.MayEnterPlayMode) flags.Add("mayEnterPlayMode");
            if (p.LongRunning) flags.Add("longRunning");
            if (p.SupportsBatchItems) flags.Add("batchItems");
            return flags.Count > 0 ? flags.ToArray() : null;
        }

        /// <summary>
        /// The catalog-layer manifest -- what bare <c>GET /skills</c> (and <c>?brief=1</c>) returns:
        /// skill names grouped by category, nothing else. Both module keys and names are sorted, so the payload bytes are stable for the same skill set,
        /// which is why the cached string (and its fast-path ETag) stays valid until Refresh().
        /// </summary>
        private static object BuildBriefManifest()
        {
            var modules = new SortedDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            int visibleCount = 0;
            foreach (var s in VisibleSkills())
            {
                var category = s.Category.ToString();
                if (!modules.TryGetValue(category, out var names))
                    modules[category] = names = new List<string>();
                names.Add(s.Name);
                visibleCount++;
            }
            foreach (var names in modules.Values)
                names.Sort(StringComparer.OrdinalIgnoreCase);

            return new
            {
                manifestType = "brief",
                schemaVersion = SkillSchemaVersion,
                version = SkillsLogger.Version,
                // Reports the count actually listed in this payload. Under a non-full surfaceProfile it's smaller than the registry's total --
                // reporting the registry's total count here would send the agent looking for names that don't exist in the catalog.
                totalSkills = visibleCount,
                briefHint = "DIRECTORY ONLY — names + categories, no descriptions or parameters. This is the default answer for GET /skills. Locate the module(s) you need, then fetch exact signatures via GET /skills/schema?names=<a,b>&wire=v2 or ?category=<Category>&wire=v2 (dryRun where the root protocol asks: deletes, high risk, reload, approval mode). If a name is ambiguous, use GET /skills/recommend?intent=...&includeSchema=true&topN=3&wire=v2 or GET /skills?summary=1 (full descriptions). The complete manifest is still available at GET /skills?full=1 (~853KB — add &wire=v2 to cut it down), and session constants live at GET /skills/meta.",
                modules
            };
        }
    }
}

// Producer:Betsy
