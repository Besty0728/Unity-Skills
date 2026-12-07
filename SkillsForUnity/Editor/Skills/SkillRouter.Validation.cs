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
        internal static ParameterValidationResult ValidateParameters(SkillInfo skill, string json)
        {
            var validation = new ParameterValidationResult
            {
                Args = string.IsNullOrEmpty(json) ? new JObject() : SkillsCommon.ParseObjectKeepingStrings(json),
                RawJson = json
            };

            SkillActionInfo resolvedAction = null;
            if (skill.HasActions)
            {
                if (!TryResolveActionParameter(skill, validation, out resolvedAction))
                {
                    validation.InvokeArgs = BuildDefaultInvokeArgs(skill.Parameters);
                    return validation;
                }
                validation.ResolvedAction = resolvedAction;
                validation.EffectivePolicy = skill.ResolvePolicy(resolvedAction);
            }
            else
            {
                validation.EffectivePolicy = skill.ResolvePolicy();
            }

            var policy = validation.EffectivePolicy;
            var ps = skill.Parameters;
            NormalizeSyntheticEntityIdLocator(skill, resolvedAction, validation);
            CollectUnknownParameters(skill, resolvedAction, validation);

            bool hasBatchItems = ValidateBatchItemsIfPresent(skill, resolvedAction, validation);

            var invoke = new object[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                var p = ps[i];
                bool isActionParam = resolvedAction != null && string.Equals(p.Name, "action", StringComparison.OrdinalIgnoreCase);

                if (resolvedAction != null && !isActionParam && !resolvedAction.AllowedParameterSet.Contains(p.Name))
                {
                    invoke[i] = GetParameterDefaultValue(p);
                    continue;
                }

                bool provided = validation.Args.TryGetValue(p.Name, StringComparison.OrdinalIgnoreCase, out var token);
                bool required = resolvedAction != null
                    ? (isActionParam || (!hasBatchItems && IsParameterRequiredForAction(resolvedAction, p)))
                    : IsParameterRequired(skill, p);

                if (isActionParam)
                {
                    invoke[i] = resolvedAction.Action;
                    provided = true;
                }
                else if (provided)
                {
                    try
                    {
                        // Batch-style skills declare a JSON payload as a string parameter, and an agent frequently sends a native
                        // array/object directly. Serializes it back to a string here, instead of failing with TYPE_MISMATCH --
                        // the skill re-parses that JSON internally, so the round trip is lossless.
                        // This leniency only applies when the target type is string; every other type stays strict.
                        if (p.ParameterType == typeof(string) && (token is JArray || token is JObject))
                            invoke[i] = token.ToString(Formatting.None);
                        else
                            invoke[i] = token.ToObject(p.ParameterType);
                    }
                    catch (Exception ex)
                    {
                        validation.TypeErrors.Add(new { parameter = p.Name, expectedType = GetJsonType(p.ParameterType), error = ex.Message });
                    }
                }
                else if (required)
                {
                    validation.MissingParams.Add(p.Name);
                }
                else
                {
                    invoke[i] = GetParameterDefaultValue(p);
                }

                var name = p.Name;
                var type = (resolvedAction != null && resolvedAction.SupportsBatchItems && string.Equals(p.Name, "items", StringComparison.OrdinalIgnoreCase))
                    ? "array"
                    : GetJsonType(p.ParameterType);
                var defaultValue = p.HasDefaultValue ? p.DefaultValue?.ToString() : null;
                var description = GetParameterDescription(skill, i);
                validation.ParameterDetails.Add(description == null
                    ? (object)new { name, type, required, provided, defaultValue }
                    : new { name, type, required, provided, defaultValue, description });
            }

            ValidateReservedBodyParameters(skill, validation);

            if (ShouldExposeSyntheticEntityId(skill, resolvedAction))
            {
                validation.ParameterDetails.Add(new
                {
                    name = EntityIdParameterName,
                    type = "string",
                    required = false,
                    provided = validation.Args.TryGetValue(EntityIdParameterName, StringComparison.OrdinalIgnoreCase, out _),
                    defaultValue = (string)null,
                    synthetic = true
                });
            }

            validation.InvokeArgs = invoke;
            ApplyRequiredPackages(skill, policy, validation);
            SkillPlanningService.ApplySemanticValidation(skill, validation);
            return validation;
        }

        private static object GetParameterDefaultValue(ParameterInfo p)
        {
            if (p.HasDefaultValue)
                return p.DefaultValue;
            if (p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) == null)
                return Activator.CreateInstance(p.ParameterType);
            return null;
        }

        private static object[] BuildDefaultInvokeArgs(ParameterInfo[] parameters)
        {
            var invoke = new object[parameters.Length];
            for (int i = 0; i < parameters.Length; i++)
                invoke[i] = GetParameterDefaultValue(parameters[i]);
            return invoke;
        }

        private static bool TryResolveActionParameter(SkillInfo skill, ParameterValidationResult validation, out SkillActionInfo resolvedAction)
        {
            resolvedAction = null;
            var visibleActions = SkillsSurfaceProfile.VisibleActions(skill);
            var allowedActions = visibleActions.Select(a => a.Action).ToArray();

            if (!validation.Args.TryGetValue("action", StringComparison.OrdinalIgnoreCase, out var actionToken) ||
                actionToken == null ||
                actionToken.Type == JTokenType.Null)
            {
                validation.MissingParams.Add("action");
                validation.AllowedActions = allowedActions;
                AddActionParameterDetail(skill, validation, provided: false);
                return false;
            }

            if (actionToken.Type != JTokenType.String)
            {
                validation.TypeErrors.Add(new
                {
                    parameter = "action",
                    expectedType = "string",
                    error = $"Parameter 'action' must be a string, got: {actionToken.ToString(Formatting.None)}"
                });
                validation.AllowedActions = allowedActions;
                AddActionParameterDetail(skill, validation, provided: true);
                return false;
            }

            var rawAction = actionToken.Value<string>()?.Trim();
            if (string.IsNullOrEmpty(rawAction))
            {
                validation.MissingParams.Add("action");
                validation.AllowedActions = allowedActions;
                AddActionParameterDetail(skill, validation, provided: false);
                return false;
            }

            if (skill.TryGetAction(rawAction, out resolvedAction))
                return true;

            var suggestions = SuggestActions(rawAction, allowedActions);
            var entry = new Dictionary<string, object>
            {
                ["field"] = "action",
                ["parameter"] = "action",
                ["error"] = $"Invalid action '{rawAction}' for skill '{skill.Name}'. Allowed actions: {string.Join(", ", allowedActions)}",
                ["received"] = rawAction,
                ["allowedActions"] = allowedActions
            };
            if (suggestions.Length > 0)
                entry["suggestions"] = suggestions;

            validation.SemanticErrors.Add(entry);
            validation.AllowedActions = allowedActions;
            AddActionParameterDetail(skill, validation, provided: true);
            return false;
        }

        private static void AddActionParameterDetail(SkillInfo skill, ParameterValidationResult validation, bool provided)
        {
            var actionIndex = Array.FindIndex(skill.Parameters, p => string.Equals(p.Name, "action", StringComparison.OrdinalIgnoreCase));
            var description = actionIndex >= 0 ? GetParameterDescription(skill, actionIndex) : null;
            validation.ParameterDetails.Add(description == null
                ? (object)new { name = "action", type = "string", required = true, provided, defaultValue = (string)null }
                : new { name = "action", type = "string", required = true, provided, defaultValue = (string)null, description });
        }

        private static string[] SuggestActions(string invalidAction, string[] allowedActions)
        {
            if (string.IsNullOrWhiteSpace(invalidAction) || allowedActions == null || allowedActions.Length == 0)
                return Array.Empty<string>();

            var fuzzy = allowedActions
                .Select(act => new { Action = act, Distance = ComputeLevenshteinDistance(invalidAction, act) })
                .Where(x =>
                    x.Distance <= 3 ||
                    x.Action.IndexOf(invalidAction, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    invalidAction.IndexOf(x.Action, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(x => x.Distance)
                .ThenBy(x => x.Action, StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .Select(x => x.Action)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (fuzzy.Length > 0)
                return fuzzy;

            var invalidTokens = invalidAction.ToLowerInvariant().Split(new[] { '_', '-', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (invalidTokens.Length == 0)
                return fuzzy;

            return allowedActions
                .Where(act => act.ToLowerInvariant().Split('_').Any(t => Array.IndexOf(invalidTokens, t) >= 0))
                .Select(act => new { Action = act, Distance = ComputeLevenshteinDistance(invalidAction, act) })
                .OrderBy(x => x.Distance)
                .ThenBy(x => x.Action, StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .Select(x => x.Action)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>
        /// When a multi-action skill's resolved action sets <see cref="SkillActionAttribute.SupportsBatchItems"/> and
        /// the request provides an <c>items</c> argument, validates each item against the action's allowed/required
        /// parameter set and parameter types. Returns true when batch-items mode is active (so top-level action-required
        /// parameters are skipped).
        /// </summary>
        private static bool ValidateBatchItemsIfPresent(SkillInfo skill, SkillActionInfo actionInfo, ParameterValidationResult validation)
        {
            if (actionInfo == null || !actionInfo.SupportsBatchItems || validation?.Args == null)
                return false;

            if (!validation.Args.TryGetValue("items", StringComparison.OrdinalIgnoreCase, out var itemsToken) ||
                itemsToken == null ||
                itemsToken.Type == JTokenType.Null)
            {
                return false;
            }

            if (itemsToken.Type == JTokenType.String && string.IsNullOrWhiteSpace(itemsToken.Value<string>()))
                return false;

            JArray itemsArray;
            if (itemsToken is JArray nativeArray)
            {
                itemsArray = nativeArray;
            }
            else if (itemsToken.Type == JTokenType.String)
            {
                try
                {
                    var parsed = JToken.Parse(itemsToken.Value<string>());
                    if (parsed is JArray parsedArray)
                    {
                        itemsArray = parsedArray;
                    }
                    else
                    {
                        validation.TypeErrors.Add(new
                        {
                            parameter = "items",
                            expectedType = "array",
                            error = $"Parameter 'items' must be a JSON array of objects, got: {parsed.Type}"
                        });
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    validation.SemanticErrors.Add(new Dictionary<string, object>
                    {
                        ["field"] = "items",
                        ["parameter"] = "items",
                        ["error"] = $"Failed to parse 'items' JSON array: {ex.Message}"
                    });
                    return true;
                }
            }
            else
            {
                validation.TypeErrors.Add(new
                {
                    parameter = "items",
                    expectedType = "array",
                    error = $"Parameter 'items' must be an array, got: {itemsToken.Type}"
                });
                return true;
            }

            if (itemsArray.Count == 0)
            {
                validation.SemanticErrors.Add(new Dictionary<string, object>
                {
                    ["field"] = "items",
                    ["parameter"] = "items",
                    ["error"] = "Parameter 'items' must be a non-empty array."
                });
                return true;
            }

            var paramMap = new Dictionary<string, ParameterInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in skill.Parameters)
                paramMap[p.Name] = p;

            for (int i = 0; i < itemsArray.Count; i++)
            {
                // gameobject:delete also accepts the original batch shorthand of object names.
                if (string.Equals(skill.Name, "gameobject", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(actionInfo.Action, "delete", StringComparison.OrdinalIgnoreCase) &&
                    itemsArray[i].Type == JTokenType.String)
                    continue;
                if (!(itemsArray[i] is JObject itemObj))
                {
                    validation.TypeErrors.Add(new
                    {
                        parameter = $"items[{i}]",
                        expectedType = "object",
                        error = $"items[{i}] must be a JSON object, got: {itemsArray[i]?.Type}"
                    });
                    continue;
                }

                // 1. Unknown parameters in item
                foreach (var prop in itemObj.Properties())
                {
                    if (actionInfo.ItemAllowedParameterSet.Contains(prop.Name))
                        continue;

                    var suggestions = SuggestParameters(actionInfo.PermissionKey, skill.Name, prop.Name, actionInfo.ItemParameterNames);
                    var entry = new Dictionary<string, object>
                    {
                        ["parameter"] = $"items[{i}].{prop.Name}"
                    };
                    if (suggestions.Length > 0)
                        entry["suggestions"] = suggestions;

                    var hint = GetParameterHint(actionInfo.PermissionKey, skill.Name, prop.Name);
                    if (!string.IsNullOrWhiteSpace(hint))
                        entry["hint"] = hint;

                    validation.UnknownParams.Add(entry);
                }

                // 2. Missing required parameters in item
                if (actionInfo.RequiredParams != null)
                {
                    foreach (var req in actionInfo.RequiredParams)
                    {
                        if (string.IsNullOrWhiteSpace(req) ||
                            string.Equals(req, "action", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(req, "items", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (!itemObj.TryGetValue(req, StringComparison.OrdinalIgnoreCase, out var reqToken) ||
                            reqToken == null ||
                            reqToken.Type == JTokenType.Null)
                        {
                            validation.MissingParams.Add($"items[{i}].{req}");
                        }
                    }
                }

                // 3. Type checks for known method parameters in item
                foreach (var prop in itemObj.Properties())
                {
                    if (!actionInfo.ItemAllowedParameterSet.Contains(prop.Name))
                        continue;
                    if (!paramMap.TryGetValue(prop.Name, out var p))
                        continue;

                    var token = prop.Value;
                    if (token == null || token.Type == JTokenType.Null)
                    {
                        if (p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) == null)
                        {
                            validation.TypeErrors.Add(new
                            {
                                parameter = $"items[{i}].{p.Name}",
                                expectedType = GetJsonType(p.ParameterType),
                                error = $"Cannot convert null to {p.ParameterType.Name}"
                            });
                        }
                        continue;
                    }

                    if (p.ParameterType == typeof(string) && (token is JArray || token is JObject))
                        continue;

                    try
                    {
                        token.ToObject(p.ParameterType);
                    }
                    catch (Exception ex)
                    {
                        validation.TypeErrors.Add(new
                        {
                            parameter = $"items[{i}].{p.Name}",
                            expectedType = GetJsonType(p.ParameterType),
                            error = ex.Message
                        });
                    }
                }
            }

            return true;
        }

        private static bool IsParameterRequiredForAction(SkillActionInfo actionInfo, ParameterInfo p)
        {
            if (ContainsParameter(actionInfo?.RequiredParams, p.Name))
                return true;
            if (p.HasDefaultValue)
                return false;
            if (p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) == null)
                return true;
            return false;
        }

        /// <summary>
        /// dryRun-time counterpart to the reserved-body-parameter parsing Execute performs just before invoking
        /// the skill (verbose bool coercion, _checkpoint string check, offset/limit/pageOffset/pageLimit integer + range checks): without
        /// this, POST /skill/xxx?mode=dryRun with e.g. <c>{"offset":"abc"}</c> reported valid:true, and the same
        /// body without ?mode=dryRun failed with TYPE_MISMATCH -- dryRun is supposed to preview exactly that
        /// failure, not miss it. Skipped whenever the skill itself declares a same-named parameter (its own
        /// declaration governs, e.g. asset_reimport_batch's own int <c>limit</c>) via the same
        /// <see cref="SkillDeclaresParameter"/> guard Execute already uses for offset/limit -- extended here to
        /// verbose/pageOffset/pageLimit too, so a skill can never have two different rules for the same name
        /// depending on whether the call is a dryRun or not.
        /// </summary>
        private static void ValidateReservedBodyParameters(SkillInfo skill, ParameterValidationResult validation)
        {
            var args = validation.Args;

            if (!SkillDeclaresParameter(skill, validation.ResolvedAction, "verbose") &&
                args.TryGetValue("verbose", StringComparison.OrdinalIgnoreCase, out var verboseToken) &&
                !TryParseVerboseFlag(verboseToken, out _))
            {
                validation.TypeErrors.Add(new
                {
                    parameter = "verbose",
                    expectedType = "boolean",
                    error = $"Parameter 'verbose' must be a boolean (true/false), got: {verboseToken.ToString(Formatting.None)}"
                });
            }

            if (args.TryGetValue(CheckpointParameterName, StringComparison.OrdinalIgnoreCase, out var checkpointToken) &&
                checkpointToken.Type != JTokenType.String && checkpointToken.Type != JTokenType.Null)
            {
                validation.TypeErrors.Add(new
                {
                    parameter = CheckpointParameterName,
                    expectedType = "string",
                    error = $"Parameter '{CheckpointParameterName}' must be a string label, got: {checkpointToken.ToString(Formatting.None)}"
                });
            }

            ValidateReservedPagingParameter(skill, args, validation, "pageOffset", minValue: 0);
            ValidateReservedPagingParameter(skill, args, validation, "pageLimit", minValue: 1);
            ValidateReservedPagingParameter(skill, args, validation, "offset", minValue: 0);
            ValidateReservedPagingParameter(skill, args, validation, "limit", minValue: 1);
        }

        private static void ValidateReservedPagingParameter(SkillInfo skill, JObject args, ParameterValidationResult validation, string parameterName, int minValue)
        {
            if (SkillDeclaresParameter(skill, validation.ResolvedAction, parameterName) ||
                !args.TryGetValue(parameterName, StringComparison.OrdinalIgnoreCase, out var token))
                return;

            if (!TryReadPagingArg(token, parameterName, minValue, out _, out var error))
                validation.TypeErrors.Add(new { parameter = parameterName, expectedType = "integer", error });
        }

        /// <summary>
        /// Checks the skill's declared RequiresPackages against what is installed, so dryRun stops calling a call
        /// valid that can only fail and Execute refuses it before any side effect. Three verdicts:
        /// <list type="bullet">
        /// <item>absent, for a skill that writes -> <see cref="ParameterValidationResult.MissingPackages"/> (invalid);</item>
        /// <item>absent, for a ReadOnly skill -> a warning only: status probes must keep answering "not installed" themselves;</item>
        /// <item>unconfirmed while the async package list is still loading -> a warning, and the refresh is kicked off.
        /// Same guard as recommend (<see cref="HasUninstalledPackage"/>): "don't know yet" must never read as "not installed".</item>
        /// </list>
        /// </summary>
        private static void ApplyRequiredPackages(SkillInfo skill, EffectiveSkillPolicy policy, ParameterValidationResult validation)
        {
            var requiredPackages = policy?.RequiresPackages ?? skill?.RequiresPackages;
            if (requiredPackages == null || requiredPackages.Length == 0)
                return;

            bool listReady = PackageManagerHelper.InstalledPackages != null;
            // IsPackageInstalled also answers from a direct registry lookup, so a package confirmed that way is settled
            // even before the list arrives; only a miss needs the list to be believed.
            var missing = FindUninstalledPackages(requiredPackages, new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase));
            if (missing == null)
                return;

            if (!listReady)
            {
                PackageManagerHelper.EnsurePackageListRefresh();
                validation.Warnings.Add($"Package list is still refreshing; requiresPackages unverified: {string.Join(", ", missing)}.");
                return;
            }

            if (policy?.ReadOnly ?? skill.ReadOnly)
            {
                validation.Warnings.Add($"Required package(s) not installed: {string.Join(", ", missing)}. This read-only skill still runs and reports availability itself.");
                return;
            }

            validation.MissingPackages.AddRange(missing);
        }

        /// <summary>
        /// Test seam: makes <see cref="NormalizeSyntheticEntityIdLocator"/> act as on Unity 6000.4+, where
        /// <see cref="UnityObjectIdUtility.GetObjectId"/> is always 0, so its path and refusal branches run on every editor.
        /// </summary>
        internal static bool LegacyInstanceIdUnavailableForTests;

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
