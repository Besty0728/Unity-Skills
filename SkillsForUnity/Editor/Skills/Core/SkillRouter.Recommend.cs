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
        /// <summary>
        /// Maps keywords onto the dictionary via exact match plus substring match (substring matching is there for unsegmented Chinese).
        /// </summary>
        private static HashSet<TValue> MatchKeywords<TValue>(string[] keywords, Dictionary<string, TValue> map)
        {
            var results = new HashSet<TValue>();
            foreach (var kw in keywords)
            {
                if (map.TryGetValue(kw, out var val)) results.Add(val);
                foreach (var entry in map)
                {
                    if (TokenMatchesKey(kw, entry.Key))
                        results.Add(entry.Value);
                }
            }
            return results;
        }

        private static bool IsAscii(string s)
        {
            foreach (var c in s)
                if (c > 127) return false;
            return true;
        }

        /// <summary>
        /// Whole-word match for ASCII table keys (plus a prefix/suffix allowance for keys of 4+ letters, so "boxcollider" and
        /// "colliders" still reach "collider"); substring match for non-ASCII keys, because Chinese intents arrive as one token
        /// ("设置物体位置" must still hit "设置", "物体", "位置").
        /// </summary>
        private static bool TokenMatchesKey(string token, string key)
        {
            if (token.Equals(key, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!IsAscii(key))
                return key.Length >= 2 && token.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0;
            return key.Length >= 4 &&
                   (token.StartsWith(key, StringComparison.OrdinalIgnoreCase) || token.EndsWith(key, StringComparison.OrdinalIgnoreCase));
        }

        private static HashSet<SkillCategory> ExtractComponentTypeHints(string[] rawKeywords, List<string> hintWords)
        {
            var cats = new HashSet<SkillCategory>();
            foreach (var kw in rawKeywords)
            {
                foreach (var entry in _componentTypeHints)
                {
                    if (TokenMatchesKey(kw, entry.Key))
                    {
                        hintWords.Add(entry.Key);
                        foreach (var c in entry.Value) cats.Add(c);
                    }
                }
            }
            return cats;
        }

        private static string[] ExpandIntent(string[] keywords)
        {
            var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kw in keywords) expanded.Add(kw);
            foreach (var synonyms in MatchKeywords(keywords, _synonymMap))
            {
                foreach (var s in synonyms) expanded.Add(s);
            }
            return expanded.ToArray();
        }

        private static HashSet<SkillOperation> ExtractOperations(string[] keywords)
            => MatchKeywords(keywords, _operationKeywords);

        private static HashSet<SkillCategory> ExtractCategories(string[] keywords)
            => MatchKeywords(keywords, _categoryKeywords);

        private static bool IsPrimitiveShapeKeyword(string word) =>
            word == "primitive" ||
            (Enum.TryParse<PrimitiveType>(word, ignoreCase: true, out var shape) &&
             word.Equals(shape.ToString(), StringComparison.OrdinalIgnoreCase));

        // ========== Skill recommendations ==========

        /// <summary>
        /// Intent-based skill recommendation. Scores by keyword matches against name (3 points), tags (2 points), and description (1 point),
        /// returning the top N results. A query that repeats <c>intent=</c> is answered by <see cref="GetRecommendationsMulti"/>;
        /// a single intent keeps its original response bytes.
        /// </summary>
        public static string GetRecommendations(string queryString) =>
            BuildRecommendations(ReadQueryValues(queryString, "intent"), queryString, new RecommendContext());

        internal static string GetRecommendationsWithPackageCacheForTests(string queryString, Dictionary<string, bool> packageCache) =>
            BuildRecommendations(ReadQueryValues(queryString, "intent"), queryString, new RecommendContext(packageCache));

        /// <summary>
        /// Several intents in one call, for a multi-step task: each intent is ranked independently with the same topN /
        /// includeSchema / wire handling as a single intent, and the answer is
        /// <c>{ topN, includeSchema, ..., intents: [ { intent, expandedKeywords, totalMatches, results } ] }</c>.
        /// Blank and case-insensitively repeated intents are dropped; when only one remains, the single-intent response is returned unchanged.
        /// <paramref name="queryString"/> supplies topN / includeSchema / wire exactly as it does for <see cref="GetRecommendations"/>.
        /// </summary>
        private sealed class MultiIntentRecommendationEntry
        {
            [JsonProperty(Order = 0)] public string intent;
            [JsonProperty(Order = 1)] public string[] expandedKeywords;
            [JsonProperty(Order = 2)] public int totalMatches;
            [JsonProperty(Order = 3, NullValueHandling = NullValueHandling.Ignore)] public IReadOnlyList<AdvisoryRouter.RecommendedDoc> recommendedDocs;
            [JsonProperty(Order = 4)] public List<RecommendationEntry> results;
        }

        public static string GetRecommendationsMulti(IReadOnlyList<string> intents, string queryString) =>
            BuildRecommendations(intents, queryString, new RecommendContext());

        private static string BuildRecommendations(IEnumerable<string> intents, string queryString, RecommendContext context)
        {
            Initialize();
            var distinct = DistinctIntents(intents);
            if (distinct.Count <= 1)
                return BuildSingleIntentRecommendations(distinct.Count == 1 ? distinct[0] : "", queryString, context);

            var options = ReadRecommendOptions(queryString);
            bool shareSchema = options.Wire == WireV2 && options.IncludeSchema && options.SchemaScope == RecommendSchemaScope.Shared;
            bool topSchema = options.UseTopSchema;
            // Only reuse identical projections inside this request. Neither policy nor
            // package visibility can leak into the next request.
            var signatures = options.Wire == WireV2 && options.IncludeSchema && !shareSchema && !topSchema
                ? new Dictionary<(string skill, string actions), object>()
                : null;
            var perIntent = distinct.Select(intent =>
            {
                var ranked = RankIntent(intent, options.TopN, context);
                var docs = SafeRecommendDocs(intent, topN: 2);
                return new MultiIntentRecommendationEntry
                {
                    intent = intent,
                    expandedKeywords = ranked.ExpandedKeywords,
                    totalMatches = ranked.TotalMatches,
                    recommendedDocs = docs != null && docs.Count > 0 ? docs : null,
                    results = BuildRecommendationEntries(ranked, options, inlineSchema: !shareSchema && !topSchema, signatures: signatures)
                };
            }).ToList();

            // Same envelope branches as a single intent (see BuildSingleIntentRecommendations): v2 states its wire contract,
            // and v1 names the surface profile only when it pruned something.
            if (options.Wire == WireV2)
            {
                return JsonConvert.SerializeObject(new
                {
                    topN = options.TopN,
                    includeSchema = options.IncludeSchema,
                    schemaScope = RecommendSchemaScopeWire(options, shareSchema),
                    wire = "v2",
                    metaUrl = MetaEndpointPath,
                    defaults = BuildWireDefaults(),
                    surfaceProfile = SkillsSurfaceProfile.IsFull ? null : SkillsSurfaceProfile.CurrentWire,
                    surfaceProfileHint = SkillsSurfaceProfile.IsFull ? null : SurfaceProfilePrunedHint,
                    intents = perIntent,
                    schemas = topSchema
                        ? ShareRecommendationSchemas(perIntent.SelectMany(entry => entry.results.Take(1)), omitNotes: options.OmitNotes, firstActionOnly: true)
                        : shareSchema ? ShareRecommendationSchemas(perIntent.SelectMany(entry => entry.results), options.OmitNotes) : null
                }, _jsonSettingsV2);
            }

            if (!SkillsSurfaceProfile.IsFull)
            {
                return JsonConvert.SerializeObject(new
                {
                    topN = options.TopN,
                    includeSchema = options.IncludeSchema,
                    surfaceProfile = SkillsSurfaceProfile.CurrentWire,
                    surfaceProfileHint = SurfaceProfilePrunedHint,
                    intents = perIntent
                }, _jsonSettings);
            }

            return JsonConvert.SerializeObject(new
            {
                topN = options.TopN,
                includeSchema = options.IncludeSchema,
                intents = perIntent
            }, _jsonSettings);
        }

        private static IReadOnlyList<AdvisoryRouter.RecommendedDoc> SafeRecommendDocs(string intent, int topN = 2)
        {
            try
            {
                return AdvisoryRouter.RecommendDocs(intent, topN);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"AdvisoryRouter.RecommendDocs failed: {ex.Message}");
                return null;
            }
        }

        private static string BuildSingleIntentRecommendations(string intent, string queryString, RecommendContext context)
        {
            var options = ReadRecommendOptions(queryString);

            if (string.IsNullOrWhiteSpace(intent))
            {
                return SkillErrorResponse.Build(
                    SkillErrorCode.MissingParam,
                    "Missing required parameter: intent",
                    details: new { example = "/skills/recommend?intent=create+cube&topN=10&includeSchema=true" },
                    retryStrategy: SkillErrorResponse.RetryFixAndRetry);
            }

            var ranked = RankIntent(intent, options.TopN, context);
            var recommendedDocs = SafeRecommendDocs(intent, topN: 2);
            bool hasDocs = recommendedDocs != null && recommendedDocs.Count > 0;
            var entries = BuildRecommendationEntries(ranked, options, inlineSchema: !options.UseTopSchema);

            if (options.Wire == WireV2)
            {
                // v2's recommend keeps the same envelope, only reshaping the per-skill schema, so it's described by the same
                // `flags` / `defaults` contract as the manifest.
                return JsonConvert.SerializeObject(new
                {
                    intent,
                    expandedKeywords = ranked.ExpandedKeywords,
                    topN = options.TopN,
                    includeSchema = options.IncludeSchema,
                    schemaScope = RecommendSchemaScopeWire(options, shareSchema: false),
                    totalMatches = ranked.TotalMatches,
                    wire = "v2",
                    metaUrl = MetaEndpointPath,
                    defaults = BuildWireDefaults(),
                    // Null under `full`, and v2 drops nulls -- so under the default profile it costs nothing.
                    // See SurfaceProfilePrunedHint for why a ranking-style endpoint must state this.
                    surfaceProfile = SkillsSurfaceProfile.IsFull ? null : SkillsSurfaceProfile.CurrentWire,
                    surfaceProfileHint = SkillsSurfaceProfile.IsFull ? null : SurfaceProfilePrunedHint,
                    recommendedDocs = hasDocs ? recommendedDocs : null,
                    results = entries,
                    schemas = options.UseTopSchema ? ShareRecommendationSchemas(entries.Take(1), omitNotes: options.OmitNotes, firstActionOnly: true) : null
                }, _jsonSettingsV2);
            }

            // The scoring stage already skipped hidden skills, so a non-full profile silently shortens this ranking.
            // Same rationale as the chain envelope, and the same byte-stability branch: v1 serialization writes out null,
            // so `full` without recommendedDocs must never touch extra fields.
            if (!SkillsSurfaceProfile.IsFull)
            {
                if (hasDocs)
                {
                    return JsonConvert.SerializeObject(new
                    {
                        intent,
                        expandedKeywords = ranked.ExpandedKeywords,
                        topN = options.TopN,
                        includeSchema = options.IncludeSchema,
                        totalMatches = ranked.TotalMatches,
                        surfaceProfile = SkillsSurfaceProfile.CurrentWire,
                        surfaceProfileHint = SurfaceProfilePrunedHint,
                        recommendedDocs,
                        results = entries
                    }, _jsonSettings);
                }
                return JsonConvert.SerializeObject(new
                {
                    intent,
                    expandedKeywords = ranked.ExpandedKeywords,
                    topN = options.TopN,
                    includeSchema = options.IncludeSchema,
                    totalMatches = ranked.TotalMatches,
                    surfaceProfile = SkillsSurfaceProfile.CurrentWire,
                    surfaceProfileHint = SurfaceProfilePrunedHint,
                    results = entries
                }, _jsonSettings);
            }

            if (hasDocs)
            {
                return JsonConvert.SerializeObject(new
                {
                    intent,
                    expandedKeywords = ranked.ExpandedKeywords,
                    topN = options.TopN,
                    includeSchema = options.IncludeSchema,
                    totalMatches = ranked.TotalMatches,
                    recommendedDocs,
                    results = entries
                }, _jsonSettings);
            }

            return JsonConvert.SerializeObject(new
            {
                intent,
                expandedKeywords = ranked.ExpandedKeywords,
                topN = options.TopN,
                includeSchema = options.IncludeSchema,
                totalMatches = ranked.TotalMatches,
                results = entries
            }, _jsonSettings);
        }

        private enum RecommendSchemaScope
        {
            Matched,
            Full,
            Shared,
            Top
        }

        private readonly struct RecommendOptions
        {
            public readonly int TopN;
            public readonly bool IncludeSchema;
            public readonly int Wire;
            public readonly RecommendSchemaScope SchemaScope;
            public readonly bool OmitNotes;

            public bool UseTopSchema => Wire == WireV2 && IncludeSchema && SchemaScope == RecommendSchemaScope.Top;

            public RecommendOptions(int topN, bool includeSchema, int wire, RecommendSchemaScope schemaScope, bool omitNotes)
            {
                TopN = topN;
                IncludeSchema = includeSchema;
                Wire = wire;
                SchemaScope = schemaScope;
                OmitNotes = omitNotes;
            }
        }

        private static RecommendOptions ReadRecommendOptions(string queryString)
        {
            var filters = ParseQueryString(queryString);
            int topN = 10;
            bool includeSchema = false;
            if (filters.TryGetValue("topn", out var n) && int.TryParse(n, out var parsed)) topN = Mathf.Clamp(parsed, 1, 50);
            if (filters.TryGetValue("includeschema", out var inc))
                includeSchema = inc.Equals("true", StringComparison.OrdinalIgnoreCase) || inc == "1";
            var schemaScope = RecommendSchemaScope.Matched;
            if (filters.TryGetValue("schemascope", out var scope))
            {
                if (scope.Equals("full", StringComparison.OrdinalIgnoreCase)) schemaScope = RecommendSchemaScope.Full;
                else if (scope.Equals("shared", StringComparison.OrdinalIgnoreCase)) schemaScope = RecommendSchemaScope.Shared;
                else if (scope.Equals("top", StringComparison.OrdinalIgnoreCase)) schemaScope = RecommendSchemaScope.Top;
            }
            bool omitNotes = filters.TryGetValue("notes", out var notes) && notes == "0";
            return new RecommendOptions(topN, includeSchema, ResolveWireVersion(filters), schemaScope, omitNotes);
        }

        private static string RecommendSchemaScopeWire(RecommendOptions options, bool shareSchema) =>
            !options.IncludeSchema ? null
                : options.UseTopSchema ? "top"
                : shareSchema ? "shared"
                : options.SchemaScope == RecommendSchemaScope.Full ? "full"
                : "matched";

        /// <summary>Per-request state shared by every intent of one call.</summary>
        private sealed class RecommendContext
        {
            public readonly IReadOnlyDictionary<string, SkillTelemetryService.RecommendationHealth> HealthBySkill =
                SkillTelemetryService.GetRecommendationHealth();

            // A null cache means package presence has not been confirmed yet.
            public readonly Dictionary<string, bool> PackageCache;

            public RecommendContext() : this(PackageManagerHelper.InstalledPackages != null
                ? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                : null)
            {
            }

            public RecommendContext(Dictionary<string, bool> packageCache)
            {
                PackageCache = packageCache;
            }
        }

        private sealed class RankedIntent
        {
            public string[] ExpandedKeywords;
            public int TotalMatches;
            public List<RankedRecommendation> Top;
        }

        private sealed class RankedRecommendation
        {
            public SkillInfo Skill;
            public int Score;
            public int SemanticScore;
            public List<string> MatchedOn;
            public SkillTelemetryService.RecommendationHealth Health;
            public (string Name, List<string> MissingPackages)[] MatchedActions;
            public List<string> MissingPackages;
        }

        // Keep ASCII identifiers together but split at script boundaries, including short tokens like UI and GC.
        private static string[] IntentWords(string intent)
        {
            var words = new List<string>();
            string text = intent.ToLowerInvariant();
            int start = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                bool separator = i == text.Length || char.IsWhiteSpace(text[i]) ||
                    text[i] == '+' || text[i] == '_' || text[i] == ',' || text[i] == '，';
                if (!separator && (i == start || (text[i] < 128) == (text[start] < 128)))
                    continue;
                if (i > start)
                    words.Add(text.Substring(start, i - start));
                start = separator ? i + 1 : i;
            }
            return words.ToArray();
        }

        // Compound concepts supply stronger evidence than incidental words in descriptions.
        // Only visible actions receive these hints, and package and surface rules still apply.
        private static HashSet<(string resource, string action)> ActionHints(string[] keywords)
        {
            var words = new HashSet<string>(keywords, StringComparer.OrdinalIgnoreCase);
            var hints = new HashSet<(string, string)>();
            bool Has(string word) => words.Contains(word);
            if (Has("script") && (Has("content") || Has("source")) &&
                (Has("read") || Has("inspect") || Has("show")) && !Has("create"))
                hints.Add(("script", "read"));
            if (Has("filmstrip"))
                hints.Add(("visual_capture", "filmstrip"));
            if ((Has("diff") || Has("compare")) &&
                (Has("screenshot") || Has("screenshots") || Has("png") || Has("images")))
                hints.Add(("visual_capture", "diff"));
            if (Has("editor") && Has("window") && (Has("screenshot") || Has("capture")))
                hints.Add(("visual_capture", "editor_window"));
            if (Has("ui") || Has("button") || Has("ugui"))
            {
                if (!Has("create") && (Has("interact") || Has("click") || (Has("runtime") && Has("scroll"))))
                    hints.Add(("ui_runtime", "interact"));
                else if ((Has("runtime") || Has("live") || Has("occlusion")) &&
                         (Has("inspect") || Has("query") || Has("occlusion")))
                    hints.Add(("ui_runtime", "inspect_live"));
            }
            if ((Has("cpu") || Has("gc") || Has("allocations")) &&
                (Has("capture") || Has("sample") || Has("profile")))
                hints.Add(("profiler", "capture_window"));
            if (Has("tilemap") && (Has("query") || Has("read") || Has("inspect")))
                hints.Add(("unity_2d", "tilemap_query"));
            if ((Has("profile") || Has("profiles")) && Has("build") && Has("list"))
                hints.Add(("project", "build_profile_list"));
            if (Has("physics") && Has("raycast") && !Has("2d"))
                hints.Add(("physics", "raycast"));
            return hints;
        }

        private static RankedIntent RankIntent(string intent, int topN, RecommendContext context)
        {
            var rawKeywords = IntentWords(intent);
            var keywords = ExpandIntent(rawKeywords);
            var hints = ActionHints(keywords);
            var rawSet = new HashSet<string>(rawKeywords, StringComparer.OrdinalIgnoreCase);
            // Text-scoring vocabulary: no stopwords; operation verbs only as whole name tokens (handled inline below).
            var textKeywords = keywords.Where(k => !_intentStopwords.Contains(k)).ToArray();
            var scored = new List<RankedRecommendation>();

            // Precomputes operation and category matches (supports Chinese substrings)
            var matchedOps = ExtractOperations(rawKeywords);
            var explicitCats = ExtractCategories(rawKeywords);
            var matchedCats = new HashSet<SkillCategory>(explicitCats);
            var hintWords = new List<string>();
            var hintedCats = ExtractComponentTypeHints(rawKeywords, hintWords);
            matchedCats.UnionWith(hintedCats);
            // A scene can be the location of a component field write rather than the thing being edited.
            bool sceneComponentFieldWrite = explicitCats.Contains(SkillCategory.Component) && matchedOps.Contains(SkillOperation.Modify) &&
                (hintWords.Contains("field") || hintWords.Contains("property") || hintWords.Contains("properties"));
            bool genericRule = hintedCats.Contains(SkillCategory.Component) && !explicitCats.Any(category =>
                _genericRuleSuppressors.Contains(category) && !(category == SkillCategory.Scene && sceneComponentFieldWrite));
            // No verb at all ("box collider center size"): the caller wants component property access either way.
            bool genericAnyOp = genericRule && matchedOps.Count == 0;
            // "add public field to script": an explicit script intent about something *inside* a file is an edit, not a new file.
            bool scriptEditRule = explicitCats.Contains(SkillCategory.Script) && rawKeywords.Any(_scriptContentWords.Contains);

            // Input for intent alignment (see ApplyIntentAlignment). Drawn from the raw intent words rather than the synonym-expanded set:
            // expansion exists to loosen keyword matching, and letting it decide "does the caller want to observe or to change"
            // would count verbs the caller never wrote (材质 -> material, hierarchy -> parent/child/gameobject).
            bool readIntent = rawKeywords.Any(_readIntentVerbs.Contains) ||
                matchedOps.Contains(SkillOperation.Query) || keywords.Contains("inspect");
            bool writeIntent = rawKeywords.Any(_writeIntentVerbs.Contains) ||
                matchedOps.Contains(SkillOperation.Modify) || matchedOps.Contains(SkillOperation.Create) ||
                matchedOps.Contains(SkillOperation.Delete);
            bool sampleIntent = rawKeywords.Any(_sampleIntentWords.Contains);
            if (matchedOps.Contains(SkillOperation.Create) && explicitCats.Count == 0 && !sampleIntent &&
                !hintedCats.Contains(SkillCategory.Component) && textKeywords.Any(IsPrimitiveShapeKeyword))
            {
                matchedCats.Add(SkillCategory.GameObject);
            }

            foreach (var s in VisibleSkills())
            {
                int score = 0;
                var matchedOn = new List<string>();
                var nameLower = s.NameLower;
                var descLower = s.DescriptionLower;

                var nameTokens = nameLower.Split('_');
                foreach (var kw in textKeywords)
                {
                    bool raw = rawSet.Contains(kw);          // synonym expansions earn less than the caller's own words
                    bool opVerb = _operationKeywords.ContainsKey(kw);
                    bool wholeToken = Array.IndexOf(nameTokens, kw) >= 0;
                    if (wholeToken)
                    {
                        score += raw ? 3 : 1;
                        matchedOn.Add($"name:{kw}");
                    }
                    else if (!opVerb && nameLower.Contains(kw))
                    {
                        score += 1;
                        matchedOn.Add($"name~{kw}");
                    }
                    if (opVerb)
                        continue;                            // verbs never earn tag/description credit
                    if (s.TagsLower != null && s.TagsLower.Any(t => t.Equals(kw, StringComparison.Ordinal)))
                    {
                        score += raw ? 2 : 1;
                        matchedOn.Add($"tag:{kw}");
                    }
                    if (kw.Length >= 4 && descLower.Contains(kw))
                    {
                        score += 1;
                        matchedOn.Add($"desc:{kw}");
                    }
                }

                // Multi-action scoring: index visible action names & descriptions and highlight top matching actions.
                (string Name, List<string> MissingPackages)[] matchedActions = null;
                SkillActionInfo topMatchedAction = null;
                var missingPackages = FindUninstalledPackages(s.RequiresPackages, context.PackageCache);
                if (s.HasActions)
                {
                    var visibleActions = SkillsSurfaceProfile.VisibleActions(s);
                    var actionScores = new List<(SkillActionInfo action, int actionScore, int index,
                        List<string> tags, List<string> missingPackages)>(visibleActions.Length);

                    for (int ai = 0; ai < visibleActions.Length; ai++)
                    {
                        var a = visibleActions[ai];
                        int aScore = 0;
                        var aTags = new List<string>();
                        var aTokens = a.ActionLower.Split('_');

                        foreach (var kw in textKeywords)
                        {
                            bool raw = rawSet.Contains(kw);
                            bool opVerb = _operationKeywords.ContainsKey(kw);
                            if (Array.IndexOf(aTokens, kw) >= 0)
                            {
                                aScore += raw ? 3 : 1;
                                aTags.Add($"action:{a.Action}:{kw}");
                            }
                            else if (!opVerb && a.ActionLower.Contains(kw))
                            {
                                aScore += 1;
                                aTags.Add($"action~{a.Action}:{kw}");
                            }
                            if (!opVerb && kw.Length >= 4 && a.DescriptionLower.Contains(kw))
                            {
                                aScore += 1;
                                aTags.Add($"actionDesc:{a.Action}:{kw}");
                            }
                        }

                        if (matchedOps.Count > 0 && a.Operation != 0)
                        {
                            foreach (var op in matchedOps)
                            {
                                if (a.Operation.HasFlag(op))
                                {
                                    aScore += 2;
                                    break;
                                }
                            }
                        }

                        if (genericRule && s.Category == SkillCategory.Component)
                        {
                            if ((genericAnyOp || matchedOps.Contains(SkillOperation.Modify)) && a.ActionLower == "set")
                                aScore += 3;
                            else if ((genericAnyOp || matchedOps.Contains(SkillOperation.Query)) && (a.ActionLower == "get" || a.ActionLower == "list"))
                                aScore += 3;
                            else if (matchedOps.Contains(SkillOperation.Create) && a.ActionLower == "add")
                                aScore += 3;
                        }

                        if (hints.Count > 0 && hints.Contains((s.Name, a.Action)))
                        {
                            aScore += 8;
                            aTags.Insert(0, "concept:" + a.Action);
                        }
                        if (aScore > 0)
                        {
                            if (readIntent != writeIntent)
                            {
                                if (readIntent && a.ReadOnly) aScore += 2;
                                else if (writeIntent && !a.ReadOnly) aScore += 1;
                            }
                            var actionMissing = context.PackageCache != null && a.RequiresPackages?.Length > 0
                                ? FindUninstalledPackages(s.ResolvePolicy(a).RequiresPackages, context.PackageCache)
                                : missingPackages;
                            actionScores.Add((a, aScore, ai, aTags, actionMissing));
                        }
                    }

                    if (actionScores.Count > 0)
                    {
                        actionScores.Sort((x, y) =>
                        {
                            int xScore = x.actionScore - (x.missingPackages != null ? MissingPackagePenalty : 0);
                            int yScore = y.actionScore - (y.missingPackages != null ? MissingPackagePenalty : 0);
                            int cmp = yScore.CompareTo(xScore);
                            if (cmp == 0)
                                cmp = (x.missingPackages != null).CompareTo(y.missingPackages != null);
                            return cmp != 0 ? cmp : x.index.CompareTo(y.index);
                        });
                        topMatchedAction = actionScores[0].action;
                        missingPackages = actionScores[0].missingPackages;
                        matchedActions = actionScores.Take(3).Select(x => (x.action.Action, x.missingPackages)).ToArray();
                        // Credit the best matching action's text score (without double-counting the operation bonus below).
                        int bestActionBoost = actionScores[0].tags.Count > 0 ? actionScores[0].actionScore : 0;
                        if (bestActionBoost > 0)
                        {
                            score += bestActionBoost;
                            matchedOn.AddRange(actionScores[0].tags.Take(3));
                        }
                    }
                }

                if (genericRule && s.Category == SkillCategory.Component)
                {
                    if ((genericAnyOp || matchedOps.Contains(SkillOperation.Modify)) && Array.IndexOf(_genericModifySkills, s.Name) >= 0 ||
                        (genericAnyOp || matchedOps.Contains(SkillOperation.Query)) && Array.IndexOf(_genericQuerySkills, s.Name) >= 0 ||
                        matchedOps.Contains(SkillOperation.Create) && Array.IndexOf(_genericCreateSkills, s.Name) >= 0)
                    {
                        score += 4;
                        matchedOn.Add("generic:component");
                    }
                }
                if (scriptEditRule && Array.IndexOf(_scriptEditSkills, s.Name) >= 0)
                {
                    score += 4;
                    matchedOn.Add("generic:script_edit");
                }
                if (hintWords.Count > 0 && hintedCats.Contains(s.Category) && s.Category != SkillCategory.Component &&
                    s.Operation != 0 && matchedOps.Any(op => s.Operation.HasFlag(op)))
                {
                    // A dedicated module for the hinted type (light_*, camera_*, animator_*) with the requested operation.
                    score += 2;
                    matchedOn.Add($"hint:{hintWords[0]}");
                }

                // category bonus
                if (matchedCats.Count > 0 && s.Category != SkillCategory.Uncategorized && matchedCats.Contains(s.Category))
                {
                    score += 2;
                    matchedOn.Add($"category:{s.Category}");
                }

                // operation bonus
                if (matchedOps.Count > 0 && s.Operation != 0)
                {
                    foreach (var op in matchedOps)
                    {
                        bool opMatched = s.HasActions
                            ? SkillsSurfaceProfile.VisibleActions(s).Any(a => a.Operation.HasFlag(op))
                            : s.Operation.HasFlag(op);
                        if (opMatched)
                        {
                            score += 2;
                            matchedOn.Add($"operation:{op}");
                            break;
                        }
                    }
                }

                if (score > 0)
                {
                    // Only adjusts skills that already matched something. Applying the read-intent bonus to zero-score skills
                    // would pull every read-only skill in the registry into the results based on intent alone.
                    score = ApplyIntentAlignment(s, topMatchedAction, score, readIntent, writeIntent, sampleIntent, missingPackages != null, matchedOn);
                    SkillTelemetryService.RecommendationHealth health = null;
                    if (topMatchedAction != null)
                    {
                        if (!context.HealthBySkill.TryGetValue(s.Name + ":" + topMatchedAction.Action, out health))
                            context.HealthBySkill.TryGetValue(s.Name, out health);
                    }
                    else if (!context.HealthBySkill.TryGetValue("@group:" + s.Name, out health))
                    {
                        context.HealthBySkill.TryGetValue(s.Name, out health);
                    }
                    var adjustedScore = Math.Max(1, score - (health?.Penalty ?? 0));
                    scored.Add(new RankedRecommendation
                    {
                        Skill = s,
                        Score = adjustedScore,
                        SemanticScore = score,
                        MatchedOn = matchedOn,
                        Health = health,
                        MatchedActions = matchedActions,
                        MissingPackages = missingPackages
                    });
                }
            }

            var results = scored.OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.SemanticScore)
                // Stable tie-breaking. Without it, same-score skills would come out in reflection discovery order,
                // and that order differs across projects and across domain reloads --
                // the same intent would rank the same candidates differently for no reason.
                .ThenBy(x => x.Skill.Name, StringComparer.Ordinal)
                .Take(topN).ToList();

            return new RankedIntent
            {
                ExpandedKeywords = keywords.Length > rawKeywords.Length ? keywords : null,
                TotalMatches = scored.Count,
                Top = results
            };
        }
    }
}

// Producer:Betsy
