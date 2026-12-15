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
        private const string UnavailableMissingPackage = "missing_package";
        private const int MissingPackagePenalty = 5;

        /// <summary>
        /// One ranked candidate. A named type rather than an anonymous one only so the availability fields can be omitted
        /// when unset: v1 serialization writes nulls, and an always-present key would change every entry's bytes.
        /// Order pins the wire order to the anonymous shape this replaced.
        /// </summary>
        private sealed class RecommendationEntry
        {
            [JsonProperty(Order = 0)] public string name;
            // Set when the candidate cannot run here as-is; its ranking is untouched (ApplyIntentAlignment already demotes it).
            [JsonProperty(Order = 1, NullValueHandling = NullValueHandling.Ignore)] public string unavailable;
            [JsonProperty(Order = 2, NullValueHandling = NullValueHandling.Ignore)] public string[] missingPackages;
            [JsonProperty(Order = 3)] public string description;
            [JsonProperty(Order = 4)] public string category;
            [JsonProperty(Order = 5)] public int score;
            [JsonProperty(Order = 6)] public int semanticScore;
            [JsonProperty(Order = 7)] public string confidence;
            [JsonProperty(Order = 8)] public string[] matchedOn;
            [JsonProperty(Order = 9)] public object telemetry;
            [JsonProperty(Order = 10)] public int telemetryPenalty;
            [JsonProperty(Order = 11)] public string[] warnings;
            [JsonProperty(Order = 12)] public object schema;
            [JsonProperty(Order = 13, NullValueHandling = NullValueHandling.Ignore)] public string[] matchedActions;
            [JsonProperty(Order = 14, NullValueHandling = NullValueHandling.Ignore)] public Dictionary<string, string[]> unavailableActions;
            [JsonProperty(Order = 15, NullValueHandling = NullValueHandling.Ignore)] public string schemaRef;
        }

        /// <summary>
        /// Projects ranked candidates into result entries. A candidate whose declared package is missing is marked
        /// <c>unavailable: "missing_package"</c> with the ids to install. Skills hidden by the surface profile never reach
        /// this point (ranking enumerates <see cref="VisibleSkills"/> only), so there is no hidden-skill mark to give.
        /// </summary>
        private static List<RecommendationEntry> BuildRecommendationEntries(RankedIntent ranked, RecommendOptions options,
            bool inlineSchema, Dictionary<(string skill, string actions), object> signatures = null)
        {
            return ranked.Top.Select(x =>
            {
                var matchedActions = x.MatchedActions?.Select(a => a.Name).ToArray();
                var unavailableActions = x.MatchedActions?.Where(a => a.MissingPackages != null)
                    .ToDictionary(a => a.Name, a => a.MissingPackages.ToArray(), StringComparer.Ordinal);
                return new RecommendationEntry
                {
                    name = x.Skill.Name,
                    unavailable = x.MissingPackages != null ? UnavailableMissingPackage : null,
                    missingPackages = x.MissingPackages?.ToArray(),
                    description = GetEffectiveDescription(x.Skill),
                    category = x.Skill.Category != SkillCategory.Uncategorized ? x.Skill.Category.ToString() : null,
                    score = x.Score,
                    semanticScore = x.SemanticScore,
                    confidence = ScoreToConfidence(x.Score),
                    matchedOn = x.MatchedOn.Distinct().ToArray(),
                    telemetry = x.Health == null ? null : new
                    {
                        window = "7d",
                        calls = x.Health.Calls,
                        errors = x.Health.Errors,
                        errorRate = x.Health.ErrorRate,
                        avgMs = x.Health.AvgMs,
                    },
                    telemetryPenalty = x.Health?.Penalty ?? 0,
                    warnings = x.Health != null && x.Health.Warnings.Length > 0 ? x.Health.Warnings : null,
                    schema = options.IncludeSchema && inlineSchema
                        ? (options.Wire == WireV2
                            ? InlineSignature(x.Skill, matchedActions, options, signatures)
                            : BuildSkillSchemaForRecommend(x.Skill))
                        : null,
                    matchedActions = matchedActions,
                    unavailableActions = unavailableActions?.Count > 0 ? unavailableActions : null
                };
            }).ToList();
        }

        private static object InlineSignature(SkillInfo skill, string[] actions, RecommendOptions options,
            Dictionary<(string skill, string actions), object> signatures)
        {
            bool full = options.SchemaScope == RecommendSchemaScope.Full;
            if (signatures == null)
                return BuildSkillSchemaForRecommendV2(skill, actions, full, options.OmitNotes);

            // Action order is part of the answer even in full scope.
            var key = (skill.Name, actions == null ? null : string.Join("\0", actions));
            if (!signatures.TryGetValue(key, out var schema))
            {
                schema = BuildSkillSchemaForRecommendV2(skill, actions, full, options.OmitNotes);
                signatures.Add(key, schema);
            }
            return schema;
        }

        private static Dictionary<string, object> ShareRecommendationSchemas(IEnumerable<RecommendationEntry> entries,
            bool omitNotes, bool firstActionOnly = false)
        {
            var matchedBySkill = new Dictionary<string, (SkillInfo skill, List<string> actions)>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (!TryGetSkill(entry.name, out var skill) || (skill.HasActions && !(entry.matchedActions?.Length > 0)))
                    continue;

                if (!matchedBySkill.TryGetValue(entry.name, out var match))
                {
                    match = (skill, new List<string>());
                    matchedBySkill.Add(entry.name, match);
                }
                if (entry.matchedActions != null)
                    match.actions.AddRange(firstActionOnly ? entry.matchedActions.Take(1) : entry.matchedActions);
                entry.schemaRef = entry.name;
            }

            return matchedBySkill.Count == 0 && !firstActionOnly ? null : matchedBySkill.ToDictionary(
                x => x.Key, x => BuildSkillSchemaForRecommendV2(x.Value.skill, x.Value.actions.Distinct().ToArray(), fullSchema: false, omitNotes: omitNotes),
                StringComparer.Ordinal);
        }

        /// <summary>Trims each intent and drops blanks and case-insensitive repeats, keeping first-seen order.</summary>
        private static List<string> DistinctIntents(IEnumerable<string> intents)
        {
            var distinct = new List<string>();
            if (intents == null)
                return distinct;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var intent in intents)
            {
                var trimmed = intent?.Trim();
                if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
                    distinct.Add(trimmed);
            }
            return distinct;
        }

        /// <summary>
        /// Three corrections applied on top of the keyword score, each addressing an observed bad ranking:
        ///
        /// <list type="bullet">
        /// <item><b>Read/write intent alignment.</b> "read current camera properties inspect fov" once ranked
        /// camera_set_properties above camera_get_properties -- a setter's description inevitably mentions the properties a getter
        /// returns, and happens to mention them more. Now, an intent that's unambiguously "read" in shape favors read-only skills,
        /// and one that's unambiguously "write" pushes them down. Mixed or verb-less intents are left untouched: guessing there is worse than not.</item>
        /// <item><b>Demoting Sample.</b> Skills under <see cref="SkillCategory.Sample"/>
        /// (create_cube, set_object_position, ...) are teaching duplicates of the real gameobject_* / camera_* skills,
        /// and their short names reliably win the name-substring bonus -- when an agent wants to move an object,
        /// set_object_position would outrank gameobject_set_transform. They're still reachable,
        /// but only enter the ranking when sample/demo/example genuinely appears in the intent.</item>
        /// <item><b>Uninstalled optional packages.</b> Recommending yooasset_* / probuilder_* for an ordinary material edit
        /// is worse than not recommending it: the skill is registered, so nothing warns the agent before the call fails for a missing package.</item>
        /// </list>
        ///
        /// <para>Deliberately does not rewrite anything. Keyword weights (name 3 / tag 2 / desc 1), category and operation bonuses,
        /// the telemetry penalty, and the sort key are all left untouched. Every adjustment is appended to <c>matchedOn</c>,
        /// so an unexpected ranking can be audited from the response alone; the result floor is 1,
        /// so no adjustment can strike a genuine keyword hit out of <c>totalMatches</c> -- it can only push it to the bottom.</para>
        /// </summary>
        private static int ApplyIntentAlignment(
            SkillInfo skill,
            SkillActionInfo topMatchedAction,
            int score,
            bool readIntent,
            bool writeIntent,
            bool sampleIntent,
            bool missingPackage,
            List<string> matchedOn)
        {
            int delta = 0;

            bool effectiveReadOnly = topMatchedAction != null ? topMatchedAction.ReadOnly : skill.ReadOnly;

            // readIntent != writeIntent means "exactly one holds," i.e. the unambiguous cases.
            if (effectiveReadOnly && readIntent != writeIntent)
            {
                if (readIntent)
                {
                    delta += 3;
                    matchedOn.Add("intent:read+3");
                }
                else
                {
                    delta -= 1;
                    matchedOn.Add("intent:write-1");
                }
            }

            if (!sampleIntent && skill.Category == SkillCategory.Sample)
            {
                // Halve rather than subtract a constant: whole-token name credit (create_cube for "create cube") lifts demo skills
                // above the real module, and a fixed -3 no longer clears that gap. A sample-word intent still reaches them untouched.
                delta -= (score + 1) / 2;
                matchedOn.Add("demoted:sample-half");
            }

            if (missingPackage)
            {
                delta -= MissingPackagePenalty;
                matchedOn.Add($"demoted:packageMissing-{MissingPackagePenalty}");
            }

            return delta == 0 ? score : Math.Max(1, score + delta);
        }

        /// <summary>
        /// Whether this skill names an optional package that isn't installed yet. The mechanism matches the smoke test's skip gate
        /// (<c>TestSkills.EvaluateSmokeSkill</c>), including its empty-cache guard:
        /// <paramref name="packageCache"/> being null means
        /// <see cref="PackageManagerHelper.InstalledPackages"/>'s async refresh hasn't finished yet,
        /// and at that point the scorer would rather *demote no candidate at all* than answer based on a package list that doesn't exist yet --
        /// reading "don't know yet" as "not installed" would suppress every optional-package skill during the first few seconds of a session.
        ///
        /// This guard exists for correctness, not to save work. <c>IsPackageInstalled</c>'s miss path is
        /// <c>ResolveDirectly</c> -> <c>PackageInfo.FindForAssetPath("Packages/&lt;id&gt;")</c>,
        /// an in-memory registry lookup rather than a Package Manager client request -- so a single id is cheap enough,
        /// and <paramref name="packageCache"/> memoizes the result for the rest of *this request*,
        /// so a package shared by twenty skills is only resolved once. The cache is deliberately scoped per request:
        /// a longer-lived cache would keep answering "missing" even after the user installed the package.
        /// </summary>
        private static List<string> FindUninstalledPackages(string[] requiredPackages, Dictionary<string, bool> packageCache)
        {
            if (packageCache == null || requiredPackages == null || requiredPackages.Length == 0)
                return null;

            List<string> missing = null;
            foreach (var packageId in requiredPackages)
            {
                if (string.IsNullOrWhiteSpace(packageId))
                    continue;

                if (!packageCache.TryGetValue(packageId, out var installed))
                {
                    installed = PackageManagerHelper.IsPackageInstalled(packageId);
                    packageCache[packageId] = installed;
                }

                if (!installed && (missing == null || !missing.Contains(packageId)))
                    (missing ??= new List<string>()).Add(packageId);
            }

            return missing;
        }

        private static string ScoreToConfidence(int score)
        {
            if (score >= 10) return "high";
            if (score >= 5) return "medium";
            return "low";
        }

        private static object BuildSkillSchemaForRecommend(SkillInfo s) => new
        {
            parameters = BuildParameterSchema(s),
            outputs = GetEffectiveOutputs(s),
            requiresInput = s.RequiresInput,
            tags = s.Tags,
            operation = FormatOperation(s.Operation),
            riskLevel = s.RiskLevel,
            readOnly = s.ReadOnly,
            mutatesScene = s.MutatesScene,
            mutatesAssets = s.MutatesAssets,
            requiresPackages = s.RequiresPackages,
            mode = SkillsModeManager.SkillModeToWire(s.Mode),
            approvalBehavior = SkillsModeManager.ApprovalBehaviorForSkill(s),
        };

        /// <summary>
        /// The <c>?wire=v2</c> form of <see cref="BuildSkillSchemaForRecommend"/>: uses the same <c>flags</c> array and the same
        /// "omit the default" rule as a v2 manifest entry, so an agent only ever has to parse one shape across every endpoint.
        /// Note it outputs all seven flags, while v1 only carries three booleans (readOnly / mutatesScene / mutatesAssets) --
        /// strictly more information in fewer bytes; nothing v1 reported is lost.
        /// </summary>
        private static object BuildSkillSchemaForRecommendV2(SkillInfo s, string[] matchedActions, bool fullSchema, bool omitNotes = false)
        {
            if (s.HasActions)
            {
                if (!fullSchema && (matchedActions == null || matchedActions.Length == 0))
                    return null;

                return new
                {
                    tags = s.Tags,
                    requiresPackages = s.RequiresPackages,
                    doc = SkillModuleDocs.DocFor(s.Category),
                    sharedParams = BuildSharedParamsV2(s, omitNotes),
                    actions = BuildActionsSchemaV2(s, preferredOrder: matchedActions, onlyPreferred: !fullSchema, omitNotes: omitNotes)
                };
            }
            return new
            {
                parameters = BuildParameterSchema(s, omitNotes),
                outputs = GetEffectiveOutputs(s),
                requiresInput = s.RequiresInput,
                tags = s.Tags,
                operation = FormatOperation(s.Operation),
                flags = BuildSkillFlags(s),
                riskLevel = NonDefaultRiskLevel(s),
                requiresPackages = s.RequiresPackages,
                mode = SkillsModeManager.SkillModeToWire(s.Mode),
                approvalBehavior = SkillsModeManager.ApprovalBehaviorForSkill(s),
                doc = SkillModuleDocs.DocFor(s.Category),
            };
        }

        // ========== Skill dependency chain ==========

        /// <summary>
        /// Builds an operation chain via BFS along the Outputs -> RequiresInput relationship.
        /// Given a target output field, finds every skill that produces it and its dependencies.
        /// </summary>
        public static string GetSkillChain(string queryString)
        {
            Initialize();
            var filters = ParseQueryString(queryString);
            string targetOutput = "";
            int maxDepth = 3;
            if (filters.TryGetValue("output", out var o)) targetOutput = o;
            if (filters.TryGetValue("maxdepth", out var d) && int.TryParse(d, out var dp))
                maxDepth = Mathf.Clamp(dp, 1, 10);

            if (string.IsNullOrWhiteSpace(targetOutput))
            {
                return SkillErrorResponse.Build(
                    SkillErrorCode.MissingParam,
                    "Missing required parameter: output",
                    details: new { example = "/skills/chain?output=instanceId&maxDepth=3" },
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
            }

            // BFS: first find the skills that produce the target field, then trace back through their RequiresInput
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var queue = new Queue<(string field, int depth)>();
            queue.Enqueue((targetOutput, 0));
            visited.Add(targetOutput);

            var producers = new List<object>();

            while (queue.Count > 0)
            {
                var (field, depth) = queue.Dequeue();

                if (!_outputIndex.TryGetValue(field, out var fieldProducers))
                    continue;

                foreach (var skill in fieldProducers)
                {
                    if (SkillsSurfaceProfile.IsExcluded(skill))
                        continue;

                    if (skill.HasActions)
                    {
                        foreach (var action in SkillsSurfaceProfile.VisibleActions(skill))
                        {
                            if (!ContainsParameter(action.Outputs, field))
                                continue;

                            producers.Add(new
                            {
                                skill = skill.Name,
                                action = action.Action,
                                description = action.Description,
                                category = skill.Category != SkillCategory.Uncategorized ? skill.Category.ToString() : null,
                                depth,
                                producesField = field,
                                outputs = action.Outputs,
                                requiresInput = action.RequiresInput
                            });
                            EnqueueInputs(action.RequiresInput);
                        }
                    }
                    else
                    {
                        producers.Add(new
                        {
                            skill = skill.Name,
                            description = GetEffectiveDescription(skill),
                            category = skill.Category != SkillCategory.Uncategorized ? skill.Category.ToString() : null,
                            depth,
                            producesField = field,
                            outputs = GetEffectiveOutputs(skill),
                            requiresInput = skill.RequiresInput
                        });
                        EnqueueInputs(skill.RequiresInput);
                    }
                }

                void EnqueueInputs(string[] inputs)
                {
                    if (depth >= maxDepth || inputs == null)
                        return;

                    foreach (var input in inputs)
                    {
                        if (visited.Add(input))
                            queue.Enqueue((input, depth + 1));
                    }
                }
            }

            // Under `full`, nothing was trimmed and the payload is byte-for-byte identical to v1. Under a non-full profile, the producers list above
            // has already silently dropped some steps, and this envelope is the only place that can explain it: otherwise a shortened chain would be read as
            // "Unity has no way to produce this field," and the agent would report something impossible when the skill was actually just hidden.
            // Note this envelope serializes with _jsonSettings, which writes out null -- hence the branch here rather than a field that's simply null.
            if (SkillsSurfaceProfile.IsFull)
            {
                return JsonConvert.SerializeObject(new
                {
                    targetOutput,
                    maxDepth,
                    totalProducers = producers.Count,
                    producers
                }, _jsonSettings);
            }

            return JsonConvert.SerializeObject(new
            {
                targetOutput,
                maxDepth,
                totalProducers = producers.Count,
                surfaceProfile = SkillsSurfaceProfile.CurrentWire,
                surfaceProfileHint = SurfaceProfilePrunedHint,
                producers
            }, _jsonSettings);
        }

        /// <summary>
        /// Attached to discovery envelopes that "silently return fewer skills under a non-full surface profile"
        /// (<c>/skills/recommend</c>, <c>/skills/chain</c>). Both are ranking and traversal rather than enumeration,
        /// so a trimmed result is indistinguishable from an empty one -- without this hint, an agent would conclude the operation is impossible and tell the user so,
        /// when in fact the user hid it, and can also un-hide it.
        /// </summary>
        private const string SurfaceProfilePrunedHint = "Results were pruned by the user's surface profile — a skill missing here may exist but be hidden, so do not conclude Unity cannot do it. GET /health for the active profile; only the user can switch it back to \"full\" in the UnitySkills panel.";

        internal static string[] FormatOperationForPlanning(SkillOperation op)
        {
            return FormatOperation(op);
        }
    }
}

// Producer:Betsy
