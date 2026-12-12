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
        private static string ErrorJson(string error) =>
            SkillErrorResponse.Build(SkillErrorCode.Internal, error);

        private static string ErrorJson(SkillErrorCode code, string error, string skill = null, string retryStrategy = null, object details = null) =>
            SkillErrorResponse.Build(code, error, skill: skill, details: details, retryStrategy: retryStrategy);

        public static void Initialize()
        {
            if (_initialized) return;
            lock (_initLock)
            {
                if (_initialized) return;

                // Installed here rather than in a static constructor: every path that can produce a
                // cached output string first goes through Initialize(), so by the time a cache exists whose validity depends on the profile, this hook is guaranteed to already be listening.
                // Reset along with the other static fields on a domain reload.
                if (!_surfaceHookInstalled)
                {
                    SkillsSurfaceProfile.OnChanged += InvalidateOutputCaches;
                    _surfaceHookInstalled = true;
                }

                var skills = new Dictionary<string, SkillInfo>(StringComparer.OrdinalIgnoreCase);
                var trackedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Uses the Unity editor's index to query skill methods directly, avoiding enumerating every assembly and type after a Domain Reload.
                var methods = TypeCache.GetMethodsWithAttribute<UnitySkillAttribute>();
                foreach (var method in methods)
                {
                    if (!method.IsPublic || !method.IsStatic)
                        continue;

                    UnitySkillAttribute attr;
                    try { attr = method.GetCustomAttribute<UnitySkillAttribute>(); }
                    catch { continue; }
                    if (attr != null)
                    {
                        var info = BuildSkillInfo(method, attr);
                        if (skills.TryGetValue(info.Name, out var existing))
                            SkillsLogger.LogWarning($"[UnitySkills] Skill name conflict: '{info.Name}' declared by both {existing.Method.DeclaringType.FullName} and {method.DeclaringType.FullName}; using the latter.");
                        skills[info.Name] = info;
                        if (info.TracksWorkflow)
                            trackedSkills.Add(info.Name);
                    }
                }

                _skills = skills; // Atomic assignment once the whole thing is built
                _workflowTrackedSkills = trackedSkills;

                // Reverse index: output field -> the skill that produces it
                var outputIdx = new Dictionary<string, List<SkillInfo>>(StringComparer.OrdinalIgnoreCase);
                foreach (var s in skills.Values)
                {
                    var effectiveOutputs = GetEffectiveOutputs(s);
                    if (effectiveOutputs == null) continue;
                    foreach (var output in effectiveOutputs)
                    {
                        if (!outputIdx.TryGetValue(output, out var list))
                        {
                            list = new List<SkillInfo>();
                            outputIdx[output] = list;
                        }
                        list.Add(s);
                    }
                }
                _outputIndex = outputIdx;

                _initialized = true;
                SkillsLogger.LogVerbose($"Discovered {_skills.Count} skills"); // Start() reports the count on its own line
            }
        }

        /// <summary>
        /// One registry entry, built exactly as <see cref="Initialize"/> builds it. Internal so tests can wrap a probe method
        /// in a SkillInfo and validate calls against it without registering it.
        /// </summary>
        internal static SkillInfo BuildSkillInfo(MethodInfo method, UnitySkillAttribute attr)
        {
            var name = attr.Name ?? ToSnakeCase(method.Name);
            var parameters = method.GetParameters();
            var parameterNames = parameters.Select(p => p.Name).ToArray();
            var allowedSet = new HashSet<string>(parameterNames, StringComparer.OrdinalIgnoreCase);
            allowedSet.UnionWith(_reservedBodyParameters);
            bool syntheticEntityId = !allowedSet.Contains(EntityIdParameterName) && SupportsSyntheticEntityId(parameterNames);
            if (syntheticEntityId)
                allowedSet.Add(EntityIdParameterName);

            var sharedParams = attr.SharedParams?
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            SkillActionAttribute[] actionAttrs = Array.Empty<SkillActionAttribute>();
            try { actionAttrs = method.GetCustomAttributes<SkillActionAttribute>().ToArray(); }
            catch { }

            Dictionary<string, SkillActionInfo> actionsDict = null;
            SkillActionInfo[] actionList = null;
            List<string> duplicateActions = null;

            if (actionAttrs.Length > 0)
            {
                actionsDict = new Dictionary<string, SkillActionInfo>(StringComparer.OrdinalIgnoreCase);
                var orderedActions = new List<SkillActionInfo>(actionAttrs.Length);
                var hasItemsMethodParam = ContainsParameter(parameterNames, "items");

                foreach (var actAttr in actionAttrs)
                {
                    var actionName = actAttr.Action?.Trim() ?? string.Empty;
                    var actionAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    actionAllowed.UnionWith(_reservedBodyParameters);
                    actionAllowed.Add("action");

                    var itemAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    if (sharedParams != null)
                    {
                        foreach (var sp in sharedParams)
                        {
                            actionAllowed.Add(sp);
                            if (!string.Equals(sp, "action", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(sp, "items", StringComparison.OrdinalIgnoreCase))
                            {
                                itemAllowed.Add(sp);
                            }
                        }
                    }

                    if (actAttr.Params != null)
                    {
                        foreach (var ap in actAttr.Params)
                        {
                            if (string.IsNullOrWhiteSpace(ap)) continue;
                            actionAllowed.Add(ap);
                            if (!string.Equals(ap, "action", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(ap, "items", StringComparison.OrdinalIgnoreCase))
                            {
                                itemAllowed.Add(ap);
                            }
                        }
                    }

                    if (actAttr.RequiredParams != null)
                    {
                        foreach (var rp in actAttr.RequiredParams)
                        {
                            if (string.IsNullOrWhiteSpace(rp)) continue;
                            actionAllowed.Add(rp);
                            if (!string.Equals(rp, "action", StringComparison.OrdinalIgnoreCase) &&
                                !string.Equals(rp, "items", StringComparison.OrdinalIgnoreCase))
                            {
                                itemAllowed.Add(rp);
                            }
                        }
                    }

                    if (actAttr.SupportsBatchItems && hasItemsMethodParam)
                        actionAllowed.Add("items");

                    if (syntheticEntityId && actionAllowed.Contains("instanceId") && !actionAllowed.Contains(EntityIdParameterName))
                    {
                        actionAllowed.Add(EntityIdParameterName);
                        itemAllowed.Add(EntityIdParameterName);
                    }

                    // Effective parameter names for error reports and fuzzy suggestions (method-scoped, excluding reserved body keys).
                    var effectiveNames = new List<string>();
                    foreach (var pName in parameterNames)
                    {
                        if (actionAllowed.Contains(pName) && !effectiveNames.Contains(pName, StringComparer.OrdinalIgnoreCase))
                            effectiveNames.Add(pName);
                    }
                    if (syntheticEntityId && actionAllowed.Contains(EntityIdParameterName) &&
                        !effectiveNames.Contains(EntityIdParameterName, StringComparer.OrdinalIgnoreCase))
                    {
                        effectiveNames.Add(EntityIdParameterName);
                    }

                    var itemParamNames = effectiveNames
                        .Where(pName => !string.Equals(pName, "action", StringComparison.OrdinalIgnoreCase) &&
                                        !string.Equals(pName, "items", StringComparison.OrdinalIgnoreCase))
                        .ToArray();

                    var actionInfo = new SkillActionInfo
                    {
                        SkillName = name,
                        Action = actionName,
                        Description = actAttr.Description ?? string.Empty,
                        Operation = actAttr.Operation,
                        Mode = actAttr.Mode,
                        ReadOnly = actAttr.ReadOnly,
                        TracksWorkflow = actAttr.TracksWorkflow,
                        SkipAutoPresnapshot = actAttr.SkipAutoPresnapshot,
                        MutatesScene = actAttr.MutatesScene,
                        MutatesAssets = actAttr.MutatesAssets,
                        MayTriggerReload = actAttr.MayTriggerReload,
                        MayEnterPlayMode = actAttr.MayEnterPlayMode,
                        SupportsDryRun = actAttr.SupportsDryRun,
                        LongRunning = actAttr.LongRunning,
                        SupportsBatchItems = actAttr.SupportsBatchItems,
                        BatchOutputs = actAttr.BatchOutputs,
                        RiskLevel = actAttr.RiskLevel ?? "low",
                        Params = actAttr.Params,
                        RequiredParams = actAttr.RequiredParams,
                        Outputs = actAttr.Outputs,
                        RequiresInput = actAttr.RequiresInput,
                        RequiresPackages = actAttr.RequiresPackages,
                        ActionLower = actionName.ToLowerInvariant(),
                        DescriptionLower = (actAttr.Description ?? string.Empty).ToLowerInvariant(),
                        AllowedParameterSet = actionAllowed,
                        ItemAllowedParameterSet = itemAllowed,
                        EffectiveParameterNames = effectiveNames.ToArray(),
                        ItemParameterNames = itemParamNames
                    };

                    if (actionsDict.ContainsKey(actionName))
                    {
                        duplicateActions ??= new List<string>();
                        duplicateActions.Add(actionName);
                        SkillsLogger.LogWarning($"[UnitySkills] Duplicate [SkillAction(\"{actionName}\")] on skill '{name}'; using the latter.");
                    }
                    actionsDict[actionName] = actionInfo;
                    orderedActions.Add(actionInfo);
                }

                // Keep only the latest entry per duplicate key in declaration order so ActionList matches Actions.
                if (duplicateActions != null)
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var deduped = new List<SkillActionInfo>(actionsDict.Count);
                    foreach (var entry in orderedActions)
                    {
                        if (seen.Add(entry.Action))
                            deduped.Add(actionsDict[entry.Action]);
                    }
                    actionList = deduped.ToArray();
                }
                else
                {
                    actionList = orderedActions.ToArray();
                }
            }

            // Aggregate skill-level metadata from actions for multi-action skills so registry-wide checks
            // (SkillMetadataGuardTests, ?operation=, _outputIndex, batch fallbacks) stay truthful.
            bool hasActions = actionList != null && actionList.Length > 0;
            SkillOperation effectiveOperation = attr.Operation;
            bool effectiveReadOnly = attr.ReadOnly;
            bool effectiveTracksWorkflow = attr.TracksWorkflow;
            bool effectiveMutatesScene = attr.MutatesScene;
            bool effectiveMutatesAssets = attr.MutatesAssets;
            bool effectiveMayTriggerReload = attr.MayTriggerReload;
            bool effectiveMayEnterPlayMode = attr.MayEnterPlayMode;
            bool effectiveSupportsDryRun = attr.SupportsDryRun;
            bool effectiveLongRunning = attr.LongRunning;
            string effectiveRiskLevel = attr.RiskLevel ?? "low";
            SkillMode effectiveMode = attr.Mode;
            string[] effectiveOutputs = attr.Outputs;

            if (hasActions)
            {
                foreach (var a in actionList)
                {
                    effectiveOperation |= a.Operation;
                    effectiveTracksWorkflow |= a.TracksWorkflow;
                    effectiveMutatesScene |= a.MutatesScene;
                    effectiveMutatesAssets |= a.MutatesAssets;
                    effectiveMayTriggerReload |= a.MayTriggerReload;
                    effectiveMayEnterPlayMode |= a.MayEnterPlayMode;
                    effectiveLongRunning |= a.LongRunning;
                    if (RiskRank(a.RiskLevel) > RiskRank(effectiveRiskLevel))
                        effectiveRiskLevel = a.RiskLevel;
                }
                effectiveReadOnly = actionList.All(a => a.ReadOnly);
                effectiveSupportsDryRun = actionList.Any(a => a.SupportsDryRun);
                effectiveMode = actionList.All(a => a.Mode == SkillMode.SemiAuto) ? SkillMode.SemiAuto : SkillMode.FullAuto;

                var unionOutputs = new List<string>();
                if (attr.Outputs != null)
                {
                    foreach (var o in attr.Outputs)
                        if (!string.IsNullOrWhiteSpace(o) && !unionOutputs.Contains(o, StringComparer.OrdinalIgnoreCase))
                            unionOutputs.Add(o);
                }
                foreach (var a in actionList)
                {
                    if (a.Outputs == null) continue;
                    foreach (var o in a.Outputs)
                        if (!string.IsNullOrWhiteSpace(o) && !unionOutputs.Contains(o, StringComparer.OrdinalIgnoreCase))
                            unionOutputs.Add(o);
                }
                if (unionOutputs.Count > 0)
                    effectiveOutputs = unionOutputs.ToArray();
            }

            return new SkillInfo
            {
                Name = name,
                Description = attr.Description ?? "",
                Method = method,
                Parameters = parameters,
                TracksWorkflow = effectiveTracksWorkflow,
                SkipAutoPresnapshot = attr.SkipAutoPresnapshot,
                Category = attr.Category,
                Operation = effectiveOperation,
                Tags = attr.Tags,
                Outputs = effectiveOutputs,
                RequiresInput = attr.RequiresInput,
                RequiredParams = attr.RequiredParams,
                ReadOnly = effectiveReadOnly,
                MutatesScene = effectiveMutatesScene,
                MutatesAssets = effectiveMutatesAssets,
                MayTriggerReload = effectiveMayTriggerReload,
                MayEnterPlayMode = effectiveMayEnterPlayMode,
                SupportsDryRun = effectiveSupportsDryRun,
                LongRunning = effectiveLongRunning,
                RiskLevel = effectiveRiskLevel,
                RequiresPackages = attr.RequiresPackages,
                Mode = effectiveMode,
                SharedParams = sharedParams,
                Actions = actionsDict,
                ActionList = actionList,
                DuplicateActions = duplicateActions?.ToArray(),
                ParameterNames = parameterNames,
                ParameterDescriptions = ReadParameterDescriptions(parameters),
                AllowedParameterSet = allowedSet,
                NameLower = name.ToLowerInvariant(),
                DescriptionLower = (attr.Description ?? "").ToLowerInvariant(),
                TagsLower = attr.Tags?.Select(t => t.ToLowerInvariant()).ToArray()
            };
        }

        /// <summary>
        /// The set of skills the current surface profile exposes externally -- every external discovery
        /// surface (manifest, schema, filtered manifest/schema, brief, recommend, snapshot)
        /// must enumerate this rather than <c>_skills.Values</c>. The one deliberate exception is <see cref="ValidateMetadata"/>,
        /// which audits the registry itself and must see everything.
        ///
        /// Main-thread only (needs to read the profile; the first call may hit EditorPrefs). True for every caller:
        /// what the HTTP thread's fast path reads is always just a string this method helped build.
        /// </summary>
        private static IEnumerable<SkillInfo> VisibleSkills()
        {
            // Under the default profile, returns the same instance as before -- no allocation, no per-skill check.
            if (SkillsSurfaceProfile.IsFull)
                return _skills.Values;
            return _skills.Values.Where(s => !SkillsSurfaceProfile.IsExcluded(s));
        }

        /// <summary>
        /// The workflow-tracked skill names actually offered externally, in the same order as the
        /// original collection. Every payload carrying this block is external-facing, so it must draw from the same authority as <see cref="VisibleSkills"/> --
        /// listing a hidden name here is exactly the leak the profile is meant to prevent, and what it would leak is the most consequential half of the registry
        /// (tracked skills are by definition write operations, and write operations are exactly what a profile withdraws).
        ///
        /// Under the default full profile nothing gets filtered, so this array -- and every byte of the v1 envelope built from it --
        /// is identical to the unfiltered set. Main-thread only, for the same reason as VisibleSkills.
        /// </summary>
        private static string[] VisibleWorkflowTrackedSkills()
        {
            if (SkillsSurfaceProfile.IsFull)
                return _workflowTrackedSkills.OrderBy(name => name).ToArray();

            return _workflowTrackedSkills
                .Where(name => _skills.TryGetValue(name, out var skill) && IsWorkflowTrackedVisible(skill))
                .OrderBy(name => name)
                .ToArray();
        }

        private static bool IsWorkflowTrackedVisible(SkillInfo skill)
        {
            if (skill == null) return false;
            if (!skill.HasActions)
                return !SkillsSurfaceProfile.IsExcluded(skill);
            return SkillsSurfaceProfile.VisibleActions(skill).Any(a => a.TracksWorkflow);
        }

        /// <summary>
        /// Drops every cached output string, but doesn't rerun skill discovery. Hooked onto
        /// <see cref="SkillsSurfaceProfile.OnChanged"/>: switching profiles doesn't change the skill registry,
        /// but every payload built from it changes, so the strings must be rebuilt, though reflection doesn't need to be redone.
        /// ETag follows along automatically as a side effect -- an entry in <c>_etagCache</c> is only valid when its source string is reference-equal to the current cache,
        /// and a rebuilt string's content differs, so its hash is naturally different too.
        /// </summary>
        internal static void InvalidateOutputCaches()
        {
            lock (_initLock)
            {
                _cachedManifest = null;
                _cachedSchema = null;
                _cachedBrief = null;
                _cachedMeta = null;
                _cachedMetaV2 = null;
                _filteredOutputCache.Clear();
                _etagCache.Clear();
            }
        }

        public static void Refresh()
        {
            lock (_initLock)
            {
                _initialized = false;
                _skills = null;
                _outputIndex = null;
                InvalidateOutputCaches();
                _workflowTrackedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            Initialize();
        }

        internal static string ResolveSkillNotFound(string name, string json = null)
        {
            // A client helper function's name can never fuzzy-match any skill -- before falling back to nearest-name search,
            // answer with its corresponding REST usage first.
            if (!string.IsNullOrEmpty(name) &&
                k_ClientHelperRestEquivalents.TryGetValue(name, out var restEquivalent))
            {
                return SkillErrorResponse.ClientHelperNotASkill(name, restEquivalent);
            }

            // Gives up to 5 closest *externally offered* skill names, letting the AI agent self-correct a typo.
            // Drawn from VisibleSkills rather than the registry: an approximate match against a hidden skill
            // would hand back, verbatim, the very name the surface profile just withdrew,
            // turning typo correction into an enumeration channel for what the user chose not to expose.
            var nearest = VisibleSkills().Select(s => s.Name)
                .Select(k => new { Name = k, Distance = ComputeLevenshteinDistance(name ?? string.Empty, k) })
                .Where(x => x.Distance <= 5 ||
                            (!string.IsNullOrEmpty(name) && k_ContainsCi(x.Name, name)))
                .OrderBy(x => x.Distance)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Take(5)
                .Select(x => x.Name)
                .ToList();

            // Edit distance cannot reach the right skill for a known misnomer (or retired legacy skill), so it leads the list when visible.
            if (SkillMisnomers.TryGetCorrection(name, out var correct, out var correctAction))
            {
                correctAction = ResolveLegacyExportAction(name, correctAction, json);
                var matchedSkill = VisibleSkills().FirstOrDefault(s => s.Name == correct);
                bool actionVisible = matchedSkill != null &&
                    (string.IsNullOrEmpty(correctAction) ||
                     (matchedSkill.TryGetAction(correctAction, out var act) && !SkillsSurfaceProfile.IsActionExcluded(matchedSkill, act)));
                if (actionVisible)
                {
                    nearest = nearest.Where(n => n != correct).Take(4).ToList();
                    if (!string.IsNullOrEmpty(correctAction))
                    {
                        var related = new List<string> { correct }.Concat(nearest).ToList();
                        var fixes = new List<SuggestedFix>
                        {
                            new SuggestedFix
                            {
                                action = "retry",
                                skill = correct,
                                args = SkillMisnomers.RetryArguments(name, correctAction, json),
                                reason = $"Known wrong or retired name; use '{correct}' with action='{correctAction}' instead"
                            }
                        };
                        foreach (var s in nearest)
                        {
                            fixes.Add(new SuggestedFix
                            {
                                action = "retry",
                                skill = s,
                                reason = "Closest registered skill name"
                            });
                        }
                        fixes.Add(new SuggestedFix
                        {
                            action = "retry",
                            skill = "GET /skills/recommend?intent=...",
                            reason = "Discover skills by natural-language intent"
                        });
                        return SkillErrorResponse.Build(
                            SkillErrorCode.SkillNotFound,
                            $"Skill '{name}' not found — use '{correct}' with action='{correctAction}' instead.",
                            skill: name,
                            details: new { suggestedSkill = correct, suggestedAction = correctAction },
                            relatedSkills: related,
                            suggestedFixes: fixes,
                            retryStrategy: SkillErrorResponse.RetryFixAndRetry);
                    }
                    return SkillErrorResponse.SkillNotFound(name, nearest, correct);
                }
            }

            return SkillErrorResponse.SkillNotFound(name, nearest);
        }

        private static string ResolveLegacyExportAction(string legacyName, string defaultAction, string json)
        {
            string exportAction;
            if (string.Equals(legacyName, "scriptableobject_export_json", StringComparison.OrdinalIgnoreCase))
                exportAction = "export_json";
            else if (string.Equals(legacyName, "scene_dependency_analyze", StringComparison.OrdinalIgnoreCase))
                exportAction = "export_dependencies";
            else
                return defaultAction;

            if (string.IsNullOrWhiteSpace(json)) return defaultAction;
            try
            {
                var args = SkillsCommon.ParseObjectKeepingStrings(json);
                return args.TryGetValue("savePath", StringComparison.OrdinalIgnoreCase, out var path) &&
                       path.Type == JTokenType.String && !string.IsNullOrWhiteSpace(path.Value<string>())
                    ? exportAction
                    : defaultAction;
            }
            catch (JsonException) { return defaultAction; }
        }

        private static string ResolveLegacyAssetImportRequest(string name, ParameterValidationResult validation)
        {
            if (!string.Equals(name, "asset_import", StringComparison.OrdinalIgnoreCase) ||
                !validation.MissingParams.Contains("action") ||
                !(validation.Args.TryGetValue("sourcePath", StringComparison.OrdinalIgnoreCase, out _) ||
                  validation.Args.TryGetValue("destinationPath", StringComparison.OrdinalIgnoreCase, out _)))
                return null;

            return SkillErrorResponse.Build(SkillErrorCode.MissingParam,
                "To import external files, use the 'asset' skill with action='import' and the same sourcePath and destinationPath.",
                skill: name,
                details: new { suggestedSkill = "asset", suggestedAction = "import" },
                suggestedFixes: new[] { new SuggestedFix { action = "retry", skill = "asset", args = new { action = "import" } } },
                retryStrategy: SkillErrorResponse.RetryFixAndRetry);
        }

        private static bool k_ContainsCi(string haystack, string needle) =>
            !string.IsNullOrEmpty(haystack) && !string.IsNullOrEmpty(needle) &&
            haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

        internal static bool TryGetSkill(string name, out SkillInfo skill)
        {
            Initialize();
            return _skills.TryGetValue(name, out skill);
        }

        /// <summary>
        /// Resolves a permission key (<c>"skill"</c> or <c>"skill:action"</c>) to its registered
        /// <see cref="SkillInfo"/> and optional <see cref="SkillActionInfo"/>.
        /// </summary>
        internal static bool TryResolvePermissionKey(string permissionKey, out SkillInfo skill, out SkillActionInfo actionInfo)
        {
            skill = null;
            actionInfo = null;
            if (string.IsNullOrWhiteSpace(permissionKey))
                return false;

            Initialize();
            int colon = permissionKey.IndexOf(':');
            if (colon > 0 && colon < permissionKey.Length - 1)
            {
                var skillName = permissionKey.Substring(0, colon);
                var actionName = permissionKey.Substring(colon + 1);
                return _skills.TryGetValue(skillName, out skill) && skill.TryGetAction(actionName, out actionInfo);
            }

            return _skills.TryGetValue(permissionKey, out skill);
        }

        /// <summary>
        /// The externally-offered skill set, honoring the current surface profile. Anywhere skills get offered to a caller
        /// (allowlist picker, skill browser, smoke probing) should use this: offering a skill the profile hides
        /// would only earn a SURFACE_EXCLUDED later on. Use <see cref="GetAllSkillsSnapshotUnfiltered"/> when accounting
        /// needs to cover the entire registry.
        /// </summary>
        internal static SkillInfo[] GetAllSkillsSnapshot()
        {
            Initialize();
            return VisibleSkills()
                .OrderBy(skill => skill.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>
        /// Every registered skill, ignoring the surface profile -- for callers that must reason about the registry itself
        /// (rather than "what's offered externally"): resolving an already-persisted skill name (an allowlist entry stays valid
        /// across a profile switch, so rendering it as "(Unknown)" just because the current profile hides it would be a lie),
        /// and full-registry audits of the same kind as <see cref="ValidateMetadata"/>.
        ///
        /// Local editor UI and diagnostics only. Never wire this to any HTTP surface: the profile is the user's statement of
        /// "what can be offered to the AI," and any endpoint enumerating from here would hand back a skill name the user chose to withdraw --
        /// exactly the leak <see cref="VisibleSkills"/> exists to prevent.
        /// </summary>
        internal static SkillInfo[] GetAllSkillsSnapshotUnfiltered()
        {
            Initialize();
            return _skills.Values
                .OrderBy(skill => skill.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>
        /// Test-only seam: temporarily registers a probe skill built via <see cref="BuildSkillInfo"/> into the live
        /// router table without decorating it with <c>[UnitySkill]</c> (so global reflection scans never see it).
        /// Disposing the returned handle restores the prior entry and invalidates output caches.
        /// </summary>
        internal static IDisposable RegisterSkillForTests(MethodInfo method, UnitySkillAttribute attr)
        {
            Initialize();
            var info = BuildSkillInfo(method, attr);
            SkillInfo previous;
            bool hadPrevious;
            bool wasTracked;
            lock (_initLock)
            {
                hadPrevious = _skills.TryGetValue(info.Name, out previous);
                wasTracked = _workflowTrackedSkills.Contains(info.Name);
                _skills[info.Name] = info;
                if (info.TracksWorkflow)
                    _workflowTrackedSkills.Add(info.Name);
                else
                    _workflowTrackedSkills.Remove(info.Name);
            }
            InvalidateOutputCaches();
            return new TestSkillRegistrationScope(info.Name, hadPrevious, previous, wasTracked);
        }

        private sealed class TestSkillRegistrationScope : IDisposable
        {
            private readonly string _name;
            private readonly bool _hadPrevious;
            private readonly SkillInfo _previous;
            private readonly bool _wasTracked;
            private bool _disposed;

            public TestSkillRegistrationScope(string name, bool hadPrevious, SkillInfo previous, bool wasTracked)
            {
                _name = name;
                _hadPrevious = hadPrevious;
                _previous = previous;
                _wasTracked = wasTracked;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                lock (_initLock)
                {
                    if (_skills != null)
                    {
                        if (_hadPrevious) _skills[_name] = _previous;
                        else _skills.Remove(_name);
                    }
                    if (_workflowTrackedSkills != null)
                    {
                        if (_wasTracked) _workflowTrackedSkills.Add(_name);
                        else _workflowTrackedSkills.Remove(_name);
                    }
                }
                InvalidateOutputCaches();
            }
        }
    }
}

// Producer:Betsy
