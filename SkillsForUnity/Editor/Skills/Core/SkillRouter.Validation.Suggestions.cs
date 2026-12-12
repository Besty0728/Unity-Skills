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
        private const int MaxEntityIdCandidates = 10;

        /// <summary>
        /// A skill exposing the synthetic entityId reads only name/instanceId/path, so the entityId is forwarded through a
        /// locator that names this one object: the legacy instanceId where this Unity version still has one, otherwise the
        /// hierarchy path when it leads back to this object alone. Anything else is a semantic error listing the candidates;
        /// a shared path or a bare name would hand the call to another same-name object. Runs inside ValidateParameters, so
        /// Execute, DryRun and Plan all reach the same verdict.
        /// </summary>
        private static void NormalizeSyntheticEntityIdLocator(SkillInfo skill, SkillActionInfo actionInfo, ParameterValidationResult validation)
        {
            if (!ShouldExposeSyntheticEntityId(skill, actionInfo) ||
                validation?.Args == null ||
                !validation.Args.TryGetValue(EntityIdParameterName, StringComparison.OrdinalIgnoreCase, out var token))
            {
                return;
            }

            var entityId = token.Type == JTokenType.Null ? null : token.ToString();
            if (!UnityObjectIdUtility.IsGivenEntityId(entityId))
                return;

            var unityObject = UnityObjectIdUtility.EntityIdToObject(entityId);
            var gameObject = unityObject as GameObject ?? (unityObject as Component)?.gameObject;
            if (gameObject == null)
            {
                validation.SemanticErrors.Add(new
                {
                    // "field" is the established semanticErrors key (SkillPlanningService.AddSemanticError,
                    // ~50 call sites); "parameter" is UnknownParams's key. This was the one producer mixing the
                    // two, so a skill's own semantic analyzer re-reporting the same failed entityId lookup under
                    // "field" was never recognized as a duplicate by TokenAlreadyReported (which only reads
                    // "field"). Both keys, same value, so either convention's reader gets the right answer.
                    field = EntityIdParameterName,
                    parameter = EntityIdParameterName,
                    error = $"Object not found for entityId: {entityId}"
                });
                return;
            }

            var instanceIdParameter = FindDeclaredParameter(skill, "instanceId");
            var legacyId = LegacyInstanceIdUnavailableForTests ? 0 : UnityObjectIdUtility.GetObjectId(gameObject);
            if (instanceIdParameter != null && legacyId != 0)
            {
                validation.Args[instanceIdParameter] = legacyId;
                return;
            }

            var path = GameObjectFinder.GetCachedPath(gameObject);
            var pathParameter = _entityIdPathFallbackParameters
                .Select(candidate => FindDeclaredParameter(skill, candidate))
                .FirstOrDefault(declared => declared != null);
            var pathMatches = pathParameter != null ? FindObjectsAtPath(path) : null;
            if (pathMatches != null &&
                pathMatches.Count == 1 && pathMatches[0] == gameObject &&
                GameObjectFinder.FindByPath(path) == gameObject)
            {
                validation.Args[pathParameter] = path;
                return;
            }

            validation.SemanticErrors.Add(BuildUnforwardableEntityIdError(skill, entityId, gameObject, path, pathMatches));
        }

        private static string FindDeclaredParameter(SkillInfo skill, string parameterName) =>
            skill.ParameterNames?.FirstOrDefault(name => string.Equals(name, parameterName, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Every scene object a path lookup for <paramref name="path"/> could land on: its hierarchy path, bare or prefixed
        /// with its scene name (FindByPath accepts both), equals the path case-insensitively.
        /// </summary>
        private static List<GameObject> FindObjectsAtPath(string path)
        {
            var matches = new List<GameObject>();
            var key = GameObjectFinder.NormalizePathKey(path);
            if (key == null)
                return matches;

            foreach (var candidate in GameObjectFinder.GetSceneObjects())
            {
                if (candidate == null)
                    continue;

                var candidatePath = GameObjectFinder.GetCachedPath(candidate);
                var sceneName = candidate.scene.name;
                if (PathKeyEquals(candidatePath, key) ||
                    (!string.IsNullOrEmpty(sceneName) && PathKeyEquals(sceneName + "/" + candidatePath, key)))
                    matches.Add(candidate);
            }

            return matches;
        }

        private static bool PathKeyEquals(string path, string normalizedKey) =>
            string.Equals(GameObjectFinder.NormalizePathKey(path), normalizedKey, StringComparison.OrdinalIgnoreCase);

        /// <summary><paramref name="pathMatches"/> is null when the skill has no path parameter.</summary>
        private static object BuildUnforwardableEntityIdError(SkillInfo skill, string entityId, GameObject target, string path,
            List<GameObject> pathMatches)
        {
            string reason;
            string error;
            List<GameObject> candidates;
            if (pathMatches == null)
            {
                reason = "noPathParameter";
                candidates = GameObjectFinder.GetSceneObjects()
                    .Where(go => go != null && string.Equals(go.name, target.name, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                error = $"entityId {entityId} ('{path}') cannot be passed to {skill.Name}: it locates objects by name or instanceId only, " +
                        "this Unity version has no legacy instanceId, and entityId is never forwarded as a name. " +
                        "Pass name yourself only if candidates lists a single object.";
            }
            else if (pathMatches.Count > 1)
            {
                reason = "ambiguousPath";
                candidates = pathMatches;
                error = $"entityId {entityId} resolves to '{path}', a path {pathMatches.Count} objects share, and this Unity version has no " +
                        $"legacy instanceId, so {skill.Name} cannot be pointed at it alone. Rename or move it so its path is unique " +
                        "(gameobject action=rename takes entityId), then retry.";
            }
            else
            {
                reason = "pathUnresolvable";
                candidates = pathMatches;
                error = $"entityId {entityId} names '{path}', but a path lookup does not lead back to it (it is not in an open scene, " +
                        $"or its name breaks the path syntax), and this Unity version has no legacy instanceId, so {skill.Name} cannot target it.";
            }

            return new
            {
                // Same two keys as the not-found entry above, for the same reason.
                field = EntityIdParameterName,
                parameter = EntityIdParameterName,
                error,
                reason,
                path,
                candidates = candidates.Take(MaxEntityIdCandidates).Select(go => new
                {
                    name = go.name,
                    path = GameObjectFinder.GetCachedPath(go),
                    scene = go.scene.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go)
                }).ToArray()
            };
        }

        private static void CollectUnknownParameters(SkillInfo skill, SkillActionInfo actionInfo, ParameterValidationResult validation)
        {
            if (validation?.Args == null)
                return;

            var allowed = actionInfo?.AllowedParameterSet ?? skill.AllowedParameterSet;
            var parameterNames = actionInfo?.EffectiveParameterNames ?? skill.ParameterNames;
            var primaryKey = actionInfo?.PermissionKey ?? skill.Name;

            foreach (var property in validation.Args.Properties())
            {
                if (allowed.Contains(property.Name))
                    continue;

                var suggestions = SuggestParameters(primaryKey, skill.Name, property.Name, parameterNames);
                var entry = new Dictionary<string, object>
                {
                    ["parameter"] = property.Name
                };

                if (suggestions.Length > 0)
                    entry["suggestions"] = suggestions;

                var hint = GetParameterHint(primaryKey, skill.Name, property.Name);
                if (!string.IsNullOrWhiteSpace(hint))
                    entry["hint"] = hint;

                validation.UnknownParams.Add(entry);
            }
        }

        private static List<SuggestedFix> BuildUnknownParamFixes(string skillName, List<object> unknownParams)
        {
            var fixes = new List<SuggestedFix>();
            if (unknownParams == null || unknownParams.Count == 0)
                return fixes;

            foreach (var entry in unknownParams)
            {
                if (entry is not IDictionary<string, object> dict)
                    continue;

                string param = dict.TryGetValue("parameter", out var pv) ? pv?.ToString() : null;
                string hint = dict.TryGetValue("hint", out var hv) ? hv?.ToString() : null;

                // The schema's supportsDryRun flag advertises a router-level preview transport mode
                // (POST /skill/<name>?mode=dryRun), not a request-body parameter -- but an agent that reads that flag
                // invariably passes one anyway, and Levenshtein finds no useful neighbor for "dryRun".
                if (string.Equals(param, "dryRun", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(param, "dry_run", StringComparison.OrdinalIgnoreCase))
                {
                    fixes.Add(new SuggestedFix
                    {
                        action = "fix_param",
                        skill = skillName,
                        reason = $"'{param}' is not a parameter — dry run is a transport mode: " +
                                 $"POST /skill/{skillName}?mode=dryRun with the same JSON body, then execute without the query flag."
                    });
                    continue;
                }

                if (dict.TryGetValue("suggestions", out var sObj) && sObj is IEnumerable<string> sugs)
                {
                    foreach (var s in sugs)
                    {
                        fixes.Add(new SuggestedFix
                        {
                            action = "fix_param",
                            skill = skillName,
                            args = new Dictionary<string, string> { [s] = "<value>" },
                            reason = !string.IsNullOrEmpty(hint)
                                ? $"Did you mean '{s}'? {hint}"
                                : (!string.IsNullOrEmpty(param)
                                    ? $"Replace unknown parameter '{param}' with '{s}'"
                                    : $"Use '{s}'")
                        });
                    }
                }
                else if (!string.IsNullOrEmpty(hint))
                {
                    fixes.Add(new SuggestedFix
                    {
                        action = "fix_param",
                        skill = skillName,
                        reason = hint
                    });
                }
            }
            return fixes.Count > 0 ? fixes : null;
        }

        private static string[] SuggestParameters(string primaryKey, string fallbackSkillName, string unknownParameter, string[] allowedParameterNames)
        {
            if (_commonParameterSuggestions.TryGetValue(primaryKey, out var primarySuggestions) &&
                primarySuggestions.TryGetValue(unknownParameter, out var directPrimary) &&
                directPrimary?.Length > 0)
            {
                return directPrimary;
            }
            if (!string.Equals(primaryKey, fallbackSkillName, StringComparison.OrdinalIgnoreCase) &&
                _commonParameterSuggestions.TryGetValue(fallbackSkillName, out var skillSuggestions) &&
                skillSuggestions.TryGetValue(unknownParameter, out var directSuggestions) &&
                directSuggestions?.Length > 0)
            {
                return directSuggestions;
            }

            var fuzzyMatches = allowedParameterNames
                .Select(name => new
                {
                    Name = name,
                    Distance = ComputeLevenshteinDistance(unknownParameter, name)
                })
                .Where(x =>
                    x.Distance <= 3 ||
                    x.Name.IndexOf(unknownParameter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    unknownParameter.IndexOf(x.Name, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(x => x.Distance)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .Select(x => x.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (fuzzyMatches.Length > 0)
                return fuzzyMatches;

            // Last-resort fallback: neither the alias table nor edit distance catches a rename like assetPath->savePath
            // (distance 4, no substring overlap), but parameter names across the whole skill library reuse the same set of camelCase tokens
            // (path/name/id/target/source/...), so "sharing any token" is a strong signal.
            // Only enabled when the stricter tiers find nothing, to avoid adding noise to suggestions that already have a good match.
            var unknownTokens = SplitCamelCaseTokens(unknownParameter);
            if (unknownTokens.Count == 0)
                return fuzzyMatches;

            return allowedParameterNames
                .Where(name => SplitCamelCaseTokens(name).Overlaps(unknownTokens))
                .Select(name => new
                {
                    Name = name,
                    Distance = ComputeLevenshteinDistance(unknownParameter, name)
                })
                .OrderBy(x => x.Distance)
                .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .Select(x => x.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static HashSet<string> SplitCamelCaseTokens(string name)
        {
            var tokens = new HashSet<string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(name))
                return tokens;

            var current = new System.Text.StringBuilder();
            foreach (var c in name)
            {
                if (!char.IsLetter(c))
                {
                    if (current.Length > 0)
                    {
                        tokens.Add(current.ToString());
                        current.Clear();
                    }
                    continue;
                }

                if (char.IsUpper(c) && current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
                current.Append(char.ToLowerInvariant(c));
            }

            if (current.Length > 0)
                tokens.Add(current.ToString());
            return tokens;
        }

        private static string GetParameterHint(string primaryKey, string fallbackSkillName, string parameterName)
        {
            if (_commonParameterHints.TryGetValue(primaryKey, out var primaryHints) &&
                primaryHints.TryGetValue(parameterName, out var primaryHint))
            {
                return primaryHint;
            }
            if (!string.Equals(primaryKey, fallbackSkillName, StringComparison.OrdinalIgnoreCase) &&
                _commonParameterHints.TryGetValue(fallbackSkillName, out var hints) &&
                hints.TryGetValue(parameterName, out var hint))
            {
                return hint;
            }

            return null;
        }

        private static int ComputeLevenshteinDistance(string left, string right)
        {
            if (string.IsNullOrEmpty(left))
                return string.IsNullOrEmpty(right) ? 0 : right.Length;
            if (string.IsNullOrEmpty(right))
                return left.Length;

            var matrix = new int[left.Length + 1, right.Length + 1];
            for (int i = 0; i <= left.Length; i++)
                matrix[i, 0] = i;
            for (int j = 0; j <= right.Length; j++)
                matrix[0, j] = j;

            for (int i = 1; i <= left.Length; i++)
            {
                for (int j = 1; j <= right.Length; j++)
                {
                    int cost = char.ToUpperInvariant(left[i - 1]) == char.ToUpperInvariant(right[j - 1]) ? 0 : 1;
                    matrix[i, j] = Math.Min(
                        Math.Min(matrix[i - 1, j] + 1, matrix[i, j - 1] + 1),
                        matrix[i - 1, j - 1] + cost);
                }
            }

            return matrix[left.Length, right.Length];
        }

        private static string[] ExtractValidationParameterNames(IEnumerable<object> validationEntries)
        {
            if (validationEntries == null)
                return Array.Empty<string>();

            return validationEntries
                .Select(entry => TryGetValidationEntryField(entry, "parameter"))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string ExtractValidationMessage(object validationEntry, string fallback)
        {
            return SkillResultHelper.TryGetMemberValue(validationEntry, "error", out var errorValue) && errorValue != null
                ? errorValue.ToString()
                : fallback;
        }

        private static string TryGetValidationEntryField(object validationEntry, string fieldName)
        {
            return SkillResultHelper.TryGetMemberValue(validationEntry, fieldName, out var value) && value != null
                ? value.ToString()
                : null;
        }
    }
}

// Producer:Betsy
