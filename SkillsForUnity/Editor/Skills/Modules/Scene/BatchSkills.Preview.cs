using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    public static partial class BatchSkills
    {
        public static object BatchRetryFailed(string reportId, bool runAsync = true, int chunkSize = 100)
        {
            chunkSize = Mathf.Clamp(chunkSize, 1, 200);
            if (Validate.Required(reportId, "reportId") is object err)
                return err;

            var report = BatchPersistence.GetReport(reportId);
            if (report == null)
                return new { error = $"Report not found: {reportId}" };

            // The executor is the same as batch_job:execute, just entering by reportId instead of token,
            // so it likewise has to look up the recorded kind against the surface profile.
            var withdrawn = SurfaceRejectionForKind(report.kind, "batch_job:retry_failed",
                "re-running this report's failed items");
            if (withdrawn != null)
                return withdrawn;

            var failedItems = report.items?.Where(i =>
                string.Equals(i.status, "failed", StringComparison.OrdinalIgnoreCase)).ToList();

            if (failedItems == null || failedItems.Count == 0)
                return new { success = true, retryCount = 0, message = "No failed items to retry.", originalReportId = reportId };

            if (!CanRetryFromReport(report))
            {
                return new
                {
                    success = false,
                    error = $"Report '{reportId}' does not contain enough operation context to retry kind '{report.kind}'. Re-run the original preview first."
                };
            }

            var preview = new BatchPreviewEnvelope
            {
                confirmToken = Guid.NewGuid().ToString("N").Substring(0, 12),
                kind = report.kind ?? "retry",
                createdAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                expiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 3600,
                riskLevel = "medium",
                summary = $"Retry {failedItems.Count} failed items from report {reportId}.",
                rollbackAvailable = report.rollbackAvailable,
                mayCreateJob = true,
                query = CloneQuery(report.query),
                targetCount = failedItems.Count,
                executableCount = failedItems.Count,
                skipCount = 0,
                operation = CloneOperation(report.operation)
            };

            preview.operation["retrySource"] = reportId;

            foreach (var fi in failedItems)
            {
                preview.items.Add(new BatchPreviewItem
                {
                    action = fi.action ?? report.kind,
                    targetName = fi.targetName,
                    targetPath = fi.targetPath,
                    entityId = fi.entityId,
                    instanceId = fi.instanceId,
                    willChange = true,
                    valid = true
                });
            }

            BatchPersistence.UpsertPreview(preview);

            var job = BatchJobService.Start(preview, chunkSize);
            if (!runAsync && job != null)
            {
                var result = BatchJobService.Wait(job.jobId, BatchJobService.MaxWaitTimeoutMs);
                if (result != null && result.status == "completed")
                {
                    return new
                    {
                        success = true,
                        status = "completed",
                        retryCount = failedItems.Count,
                        originalReportId = reportId,
                        reportId = result.reportId,
                        resultSummary = result.resultSummary
                    };
                }
            }

            return new
            {
                success = true,
                status = "accepted",
                jobId = job?.jobId,
                retryCount = failedItems.Count,
                originalReportId = reportId
            };
        }

        internal static BatchReportItemRecord ExecutePreviewItem(BatchPreviewEnvelope preview, BatchPreviewItem item, int chunkIndex)
        {
            switch (preview.kind)
            {
                case "rename":
                case "standardize_naming":
                    return ExecuteRenameItem(item, chunkIndex);
                case "set_property":
                    return ExecuteSetPropertyItem(preview, item, chunkIndex);
                case "replace_material":
                    return ExecuteReplaceMaterialItem(preview, item, chunkIndex);
                case "fix_missing_scripts":
                    return ExecuteMissingScriptsItem(item, chunkIndex);
                case "set_render_layer":
                    return ExecuteSetLayerItem(preview, item, chunkIndex);
                case "cleanup_temp_objects":
                    return ExecuteDeleteGameObjectItem(item, chunkIndex);
                default:
                    return new BatchReportItemRecord
                    {
                        targetName = item.targetName,
                        targetPath = item.targetPath,
                        entityId = item.entityId,
                        instanceId = item.instanceId,
                        action = item.action,
                        status = "failed",
                        reason = $"Unsupported batch preview kind: {preview.kind}",
                        chunkIndex = chunkIndex
                    };
            }
        }

        /// <summary>
        /// Which write category a given preview kind belongs to, used by the surface profile check on
        /// the execution path. Kept in sync with <see cref="ExecutePreviewItem"/>'s dispatch; the category
        /// chosen serves both the verdict and the manual documentation handed to the agent alongside a
        /// rejection — each of the three categories Guide revokes has its own manual, so a rejection can
        /// say "read this, follow it."
        ///
        /// The default branch deliberately fails closed: an unmapped kind can't execute anyway
        /// (ExecutePreviewItem's own default fails every item of that kind), so treating it as a scene
        /// write costs nothing, and it also prevents a newly added kind from becoming a new way to bypass
        /// the profile before its mapping is filled in.
        /// </summary>
        private static SkillCategory SurfaceCategoryForKind(string kind)
        {
            switch (kind)
            {
                case "rename":
                case "standardize_naming":
                case "set_render_layer":
                case "cleanup_temp_objects":
                    return SkillCategory.GameObject;
                // Removing a MonoBehaviour with a missing script is component surgery on an object, mapping to manual-component.
                case "set_property":
                case "fix_missing_scripts":
                    return SkillCategory.Component;
                // Writes Renderer.sharedMaterial: the material asset itself is untouched, what changes is
                // which material the object uses, mapping to the drag-and-drop operation manual-material teaches.
                case "replace_material":
                    return SkillCategory.Material;
                default:
                    return SkillCategory.GameObject;
            }
        }

        /// <summary>
        /// Returns a SURFACE_EXCLUDED payload when the current profile revokes write permission for this
        /// kind, or null when it's allowed; always null under the full profile.
        /// </summary>
        private static object SurfaceRejectionForKind(string kind, string skillName, string subject)
        {
            var category = SurfaceCategoryForKind(kind);
            return SkillsSurfaceProfile.WithdrawsWriteIn(category)
                ? SkillsSurfaceProfile.CarriedWriteRejection(skillName, category, subject, kind)
                : null;
        }

        internal static BatchReportRecord CreateReportFromJob(BatchJobRecord job)
        {
            var report = new BatchReportRecord
            {
                reportId = Guid.NewGuid().ToString("N").Substring(0, 8),
                kind = job.kind,
                status = job.status,
                createdAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                workflowId = job.relatedWorkflowId,
                jobId = job.jobId,
                rollbackAvailable = !string.IsNullOrEmpty(job.relatedWorkflowId),
                query = CloneQuery(job.preview?.query),
                operation = CloneOperation(job.preview?.operation),
                items = job.items.ToList()
            };

            report.totals.total = report.items.Count;
            report.totals.success = report.items.Count(item => item.status == "success");
            report.totals.failed = report.items.Count(item => item.status == "failed");
            report.totals.skipped = report.items.Count(item => item.status == "skipped");
            report.failureGroups = report.items
                .Where(item => item.status != "success" && !string.IsNullOrWhiteSpace(item.reason))
                .GroupBy(item => item.reason)
                .Select(group => new BatchFailureGroup { reason = group.Key, count = group.Count() })
                .OrderByDescending(group => group.count)
                .ToList();
            report.summary = $"{report.totals.success} succeeded, {report.totals.failed} failed, {report.totals.skipped} skipped.";
            return report;
        }

        private static bool CanRetryFromReport(BatchReportRecord report)
        {
            if (report == null)
                return false;

            if (report.operation != null && report.operation.Count > 0)
                return true;

            switch (report.kind)
            {
                case "rename":
                case "cleanup_temp_objects":
                case "fix_missing_scripts":
                    return true;
                default:
                    return false;
            }
        }

        private static BatchTargetQuery CloneQuery(BatchTargetQuery query)
        {
            if (query == null)
                return null;

            return JsonConvert.DeserializeObject<BatchTargetQuery>(
                JsonConvert.SerializeObject(query));
        }

        private static Dictionary<string, object> CloneOperation(Dictionary<string, object> operation)
        {
            if (operation == null)
                return new Dictionary<string, object>();

            return JsonConvert.DeserializeObject<Dictionary<string, object>>(
                       JsonConvert.SerializeObject(operation))
                   ?? new Dictionary<string, object>();
        }

        private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(1);

        private static readonly string[] QueryKeys = typeof(BatchTargetQuery)
            .GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(field => field.GetCustomAttribute<JsonIgnoreAttribute>() == null)
            .Select(field => field.Name)
            .ToArray();

        private static readonly string[] RenameModes = { "prefix", "suffix", "replace", "regex_replace" };

        /// <summary>
        /// Carries a structured rejection out of a query or preview builder (a pattern that timed out while
        /// matching); every entry point returns its payload instead of letting it surface as an INTERNAL error.
        /// </summary>
        private sealed class QueryRejectedException : Exception
        {
            public readonly object Payload;

            public QueryRejectedException(object payload) : base(SkillResultHelper.TryGetError(payload, out var message) ? message : "Query rejected")
            {
                Payload = payload;
            }
        }

        /// <summary>
        /// Parses and validates queryJson before anything is queried or a token minted: malformed JSON, an unknown key
        /// (which would silently widen the filter), an invalid namePattern and an unregistered tag / unknown layer /
        /// unknown componentType (which would silently match nothing) are rejected as SEMANTIC_INVALID.
        /// active:false with includeInactive false can only match nothing, so it implies includeInactive (noted).
        /// </summary>
        private static bool TryParseQuery(string queryJson, out BatchTargetQuery query, out List<string> notes, out object error,
            string componentTypeOverride = null)
        {
            query = null;
            notes = new List<string>();
            error = null;

            JObject raw = null;
            if (!string.IsNullOrWhiteSpace(queryJson))
            {
                JToken token;
                try
                {
                    token = JToken.Parse(queryJson);
                }
                catch (JsonException ex)
                {
                    error = QueryJsonError(ex.Message);
                    return false;
                }

                if (token.Type != JTokenType.Null)
                {
                    raw = token as JObject;
                    if (raw == null)
                    {
                        error = QueryJsonError($"expected a JSON object, got {token.Type}");
                        return false;
                    }
                }
            }

            if (raw != null)
            {
                foreach (var property in raw.Properties())
                {
                    if (QueryKeys.Any(key => string.Equals(key, property.Name, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    var unknown = new Dictionary<string, object>
                    {
                        ["error"] = $"Invalid value '{property.Name}' for parameter 'queryJson': unknown filter key. Valid values: {string.Join(", ", QueryKeys)}.",
                        ["errorCode"] = SkillParamUtil.SemanticInvalidCode,
                        ["retryStrategy"] = SkillErrorResponse.RetryFixAndRetry,
                        ["parameter"] = "queryJson",
                        ["validValues"] = QueryKeys
                    };
                    var closest = SkillsCommon.ClosestMatch(property.Name, QueryKeys);
                    if (closest != null)
                        unknown["suggestedFixes"] = new object[] { new { action = "fix_param", reason = $"Did you mean '{closest}'?" } };
                    error = unknown;
                    return false;
                }

                try
                {
                    query = raw.ToObject<BatchTargetQuery>();
                }
                catch (Exception ex)
                {
                    error = QueryJsonError(ex.Message);
                    return false;
                }
            }

            query = query ?? new BatchTargetQuery();
            if (query.limit <= 0)
                query.limit = 500;
            if (!string.IsNullOrWhiteSpace(componentTypeOverride))
                query.componentType = componentTypeOverride;

            if (!string.IsNullOrWhiteSpace(query.namePattern))
            {
                try
                {
                    new Regex(query.namePattern, NameRegexOptions(query), PatternTimeout);
                }
                catch (ArgumentException ex)
                {
                    error = InvalidRegexError(query.namePattern, "queryJson.namePattern", ex.Message);
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(query.tag) && !SkillsCommon.IsTagDefined(query.tag))
            {
                error = InvalidQueryValue(query.tag, "queryJson.tag", UnityEditorInternal.InternalEditorUtility.tags);
                return false;
            }

            if (!string.IsNullOrWhiteSpace(query.layer) && LayerMask.NameToLayer(query.layer) < 0)
            {
                error = InvalidQueryValue(query.layer, "queryJson.layer", SkillsCommon.DefinedLayerNames());
                return false;
            }

            if (!string.IsNullOrWhiteSpace(query.componentType) && ComponentSkills.FindComponentType(query.componentType) == null)
            {
                error = ComponentSkills.UnknownComponentTypeError(query.componentType,
                    string.IsNullOrWhiteSpace(componentTypeOverride) ? "queryJson.componentType" : "componentType");
                return false;
            }

            if (query.active == false && !query.includeInactive)
            {
                query.includeInactive = true;
                notes.Add("active:false implies includeInactive:true (an inactive object is never active in the hierarchy).");
            }

            return true;
        }

        private static object QueryJsonError(string detail) => new
        {
            error = $"Invalid value for parameter 'queryJson': {detail}",
            errorCode = SkillParamUtil.SemanticInvalidCode,
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            parameter = "queryJson"
        };

        private static object InvalidQueryValue(string value, string parameter, string[] validValues) => new
        {
            error = $"Invalid value '{value}' for parameter '{parameter}'. Valid values: {string.Join(", ", validValues)}.",
            errorCode = SkillParamUtil.SemanticInvalidCode,
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            parameter,
            validValues
        };

        private static object InvalidRegexError(string pattern, string parameter, string detail) => new
        {
            error = $"Invalid value '{pattern}' for parameter '{parameter}': not a valid .NET regular expression ({detail}).",
            errorCode = SkillParamUtil.SemanticInvalidCode,
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            parameter
        };

        private static object RegexTimeoutError(string pattern, string parameter) => new
        {
            error = $"Invalid value '{pattern}' for parameter '{parameter}': matching timed out after 1 s; simplify the pattern.",
            errorCode = SkillParamUtil.SemanticInvalidCode,
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            parameter
        };

        /// <summary>
        /// batch_job:preview_rename's mode and the input that mode needs, checked before anything is queried or minted: an
        /// unknown mode or a missing prefix/suffix/search/regexPattern used to preview zero changes under a fresh token.
        /// </summary>
        private static bool TryValidateRenameMode(string mode, string prefix, string suffix, string search, string regexPattern,
            out string canonicalMode, out object error)
        {
            error = null;
            canonicalMode = (mode ?? "prefix").Trim().ToLowerInvariant();
            if (!RenameModes.Contains(canonicalMode))
            {
                error = InvalidQueryValue(mode, "mode", RenameModes);
                return false;
            }

            string missing = null;
            if (canonicalMode == "prefix" && string.IsNullOrEmpty(prefix)) missing = "prefix";
            else if (canonicalMode == "suffix" && string.IsNullOrEmpty(suffix)) missing = "suffix";
            else if (canonicalMode == "replace" && string.IsNullOrEmpty(search)) missing = "search";
            else if (canonicalMode == "regex_replace" && string.IsNullOrEmpty(regexPattern)) missing = "regexPattern";
            if (missing != null)
            {
                error = new
                {
                    error = $"{missing} is required for mode={canonicalMode}",
                    errorCode = SkillErrorCode.MissingParam.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    parameter = missing
                };
                return false;
            }

            if (canonicalMode == "regex_replace")
            {
                try
                {
                    new Regex(regexPattern, RegexOptions.None, PatternTimeout);
                }
                catch (ArgumentException ex)
                {
                    error = InvalidRegexError(regexPattern, "regexPattern", ex.Message);
                    return false;
                }
            }

            return true;
        }

        // At most query.limit matches, plus a count of all of them: the scan runs on past the limit so callers can report the cut.
        private static List<GameObject> QueryTargets(BatchTargetQuery query, out int totalMatched)
        {
            try
            {
                return GameObjectSkills.TakeWithTotal(FilterTargets(query), query.limit, out totalMatched);
            }
            catch (RegexMatchTimeoutException)
            {
                throw new QueryRejectedException(RegexTimeoutError(query.namePattern, "queryJson.namePattern"));
            }
        }

        private static StringComparison NameComparison(BatchTargetQuery query) =>
            query.caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        private static RegexOptions NameRegexOptions(BatchTargetQuery query) =>
            query.caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;

        private static IEnumerable<GameObject> FilterTargets(BatchTargetQuery query)
        {
            IEnumerable<GameObject> results = ResolveInitialCandidates(
                query,
                out bool entityIdApplied,
                out bool instanceIdApplied,
                out bool pathApplied,
                out bool parentPathApplied,
                out bool underPathApplied);

            if (!query.includeInactive)
                results = results.Where(go => go.activeInHierarchy);
            if (!entityIdApplied && !string.IsNullOrWhiteSpace(query.entityId))
                results = results.Where(go => UnityObjectIdUtility.MatchesEntityId(go, query.entityId));
            if (!instanceIdApplied && query.instanceId != 0)
                results = results.Where(go => UnityObjectIdUtility.MatchesObjectId(go, query.instanceId));
            if (!pathApplied && !string.IsNullOrWhiteSpace(query.path))
                results = results.Where(go => string.Equals(GameObjectFinder.GetCachedPath(go), query.path.Trim(), StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(query.name))
                results = results.Where(go => go.name.IndexOf(query.name, NameComparison(query)) >= 0);
            if (!string.IsNullOrWhiteSpace(query.namePattern))
            {
                // Validated by TryParseQuery; this empty-set fallback only guards a query restored from a stored preview.
                System.Text.RegularExpressions.Regex regex;
                try { regex = new System.Text.RegularExpressions.Regex(query.namePattern, NameRegexOptions(query), PatternTimeout); }
                catch { return Enumerable.Empty<GameObject>(); }
                results = results.Where(go => regex.IsMatch(go.name));
            }
            if (query.isStatic.HasValue)
                results = results.Where(go => go.isStatic == query.isStatic.Value);
            if (!string.IsNullOrWhiteSpace(query.tag))
            {
                results = results.Where(go =>
                {
                    try { return go.CompareTag(query.tag); }
                    catch { return false; }
                });
            }
            if (!string.IsNullOrWhiteSpace(query.layer))
            {
                var layerId = LayerMask.NameToLayer(query.layer);
                results = layerId >= 0 ? results.Where(go => go.layer == layerId) : Enumerable.Empty<GameObject>();
            }
            if (query.active.HasValue)
                results = results.Where(go => go.activeSelf == query.active.Value);
            if (!string.IsNullOrWhiteSpace(query.componentType))
            {
                var componentType = ComponentSkills.FindComponentType(query.componentType);
                results = componentType != null ? results.Where(go => go.GetComponent(componentType) != null) : Enumerable.Empty<GameObject>();
            }
            if (!string.IsNullOrWhiteSpace(query.sceneName))
                results = results.Where(go => string.Equals(go.scene.name, query.sceneName, StringComparison.OrdinalIgnoreCase));
            if (!parentPathApplied && !string.IsNullOrWhiteSpace(query.parentPath))
            {
                results = results.Where(go =>
                    go.transform.parent != null &&
                    string.Equals(GameObjectFinder.GetCachedPath(go.transform.parent.gameObject), query.parentPath, StringComparison.OrdinalIgnoreCase));
            }
            if (!underPathApplied && !string.IsNullOrWhiteSpace(query.underPath))
            {
                // Descendants at any depth, not the node itself.
                var prefix = query.underPath.Trim().Trim('/') + "/";
                results = results.Where(go => GameObjectFinder.GetCachedPath(go).StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(query.prefabSource))
            {
                results = results.Where(go =>
                {
                    var source = PrefabUtility.GetCorrespondingObjectFromSource(go);
                    if (source == null)
                        return false;
                    if (string.Equals(query.prefabSource, "Any", StringComparison.OrdinalIgnoreCase))
                        return true;
                    var prefabPath = AssetDatabase.GetAssetPath(source);
                    return source.name.IndexOf(query.prefabSource, StringComparison.OrdinalIgnoreCase) >= 0 ||
                           prefabPath.IndexOf(query.prefabSource, StringComparison.OrdinalIgnoreCase) >= 0;
                });
            }

            return results;
        }

        /// <summary>
        /// Picks the narrowest locator anchor (entityId -> instanceId -> path -> parentPath -> underPath) so large-scene
        /// path or id queries traverse only the matching branch instead of scanning or indexing every object in the scene.
        /// </summary>
        private static IEnumerable<GameObject> ResolveInitialCandidates(
            BatchTargetQuery query,
            out bool entityIdApplied,
            out bool instanceIdApplied,
            out bool pathApplied,
            out bool parentPathApplied,
            out bool underPathApplied)
        {
            entityIdApplied = false;
            instanceIdApplied = false;
            pathApplied = false;
            parentPathApplied = false;
            underPathApplied = false;

            if (!string.IsNullOrWhiteSpace(query.entityId))
            {
                entityIdApplied = true;
                var go = UnityObjectIdUtility.EntityIdToObject(query.entityId) as GameObject;
                return go != null && GameObjectFinder.IsInOpenScene(go) && UnityObjectIdUtility.MatchesEntityId(go, query.entityId)
                    ? new[] { go }
                    : Enumerable.Empty<GameObject>();
            }

            if (query.instanceId != 0)
            {
                instanceIdApplied = true;
                var go = UnityObjectIdUtility.ObjectIdToObject(query.instanceId) as GameObject;
                return go != null && GameObjectFinder.IsInOpenScene(go) && UnityObjectIdUtility.MatchesObjectId(go, query.instanceId)
                    ? new[] { go }
                    : Enumerable.Empty<GameObject>();
            }

            if (!string.IsNullOrWhiteSpace(query.path))
            {
                pathApplied = true;
                return FindSceneNodesAtPath(query.path.Trim(), query.sceneName, query.includeInactive);
            }

            if (!string.IsNullOrWhiteSpace(query.parentPath))
            {
                parentPathApplied = true;
                return EnumerateDirectChildrenAtPath(query.parentPath, query.sceneName, query.includeInactive);
            }

            if (!string.IsNullOrWhiteSpace(query.underPath))
            {
                var trimmed = query.underPath.Trim().Trim('/');
                if (trimmed.Length > 0)
                {
                    underPathApplied = true;
                    return EnumerateDescendantsAtPath(trimmed, query.sceneName, query.includeInactive);
                }
            }

            return GameObjectFinder.GetSceneObjects().Where(go => go != null);
        }

        private static List<GameObject> FindSceneNodesAtPath(string targetPath, string sceneName, bool includeInactive)
        {
            var matches = new List<GameObject>();
            if (string.IsNullOrEmpty(targetPath))
                return matches;

            foreach (var root in GameObjectFinder.GetSceneRoots())
            {
                if (root == null)
                    continue;
                if (!string.IsNullOrWhiteSpace(sceneName) &&
                    !string.Equals(root.scene.name, sceneName, StringComparison.OrdinalIgnoreCase))
                    continue;

                MatchPathSubtree(root.transform, targetPath, includeInactive, matches);
            }

            return matches;
        }

        private static void MatchPathSubtree(Transform current, string remainingPath, bool includeInactive, List<GameObject> matches)
        {
            var go = current.gameObject;
            if (!includeInactive && !go.activeInHierarchy)
                return;

            var name = go.name;
            if (string.Equals(name, remainingPath, StringComparison.OrdinalIgnoreCase))
                matches.Add(go);

            // Prefix + '/' check also matches nodes whose own name contains '/' without splitting paths into segments.
            if (remainingPath.Length > name.Length &&
                remainingPath[name.Length] == '/' &&
                remainingPath.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                var nextRemaining = remainingPath.Substring(name.Length + 1);
                for (int i = 0; i < current.childCount; i++)
                    MatchPathSubtree(current.GetChild(i), nextRemaining, includeInactive, matches);
            }
        }

        private static IEnumerable<GameObject> EnumerateDirectChildrenAtPath(string parentPath, string sceneName, bool includeInactive)
        {
            var parents = FindSceneNodesAtPath(parentPath, sceneName, includeInactive);
            foreach (var parent in parents)
            {
                var transform = parent.transform;
                for (int i = 0; i < transform.childCount; i++)
                {
                    var childGo = transform.GetChild(i).gameObject;
                    if (!includeInactive && !childGo.activeInHierarchy)
                        continue;
                    yield return childGo;
                }
            }
        }

        private static IEnumerable<GameObject> EnumerateDescendantsAtPath(string rootPath, string sceneName, bool includeInactive)
        {
            var roots = FindSceneNodesAtPath(rootPath, sceneName, includeInactive);
            HashSet<GameObject> seen = roots.Count > 1 ? new HashSet<GameObject>() : null;
            var stack = new Stack<Transform>();

            foreach (var root in roots)
            {
                var rootTransform = root.transform;
                for (int i = rootTransform.childCount - 1; i >= 0; i--)
                    stack.Push(rootTransform.GetChild(i));

                while (stack.Count > 0)
                {
                    var current = stack.Pop();
                    var go = current.gameObject;
                    if (!includeInactive && !go.activeInHierarchy)
                        continue;

                    if (seen == null || seen.Add(go))
                        yield return go;

                    for (int i = current.childCount - 1; i >= 0; i--)
                        stack.Push(current.GetChild(i));
                }
            }
        }

        private static BatchPreviewEnvelope BuildRenamePreview(
            BatchTargetQuery query,
            string mode,
            string prefix,
            string suffix,
            string search,
            string replacement,
            string regexPattern,
            string regexReplacement)
        {
            var preview = CreatePreviewEnvelope("rename", query, "medium");
            preview.operation["mode"] = mode ?? "prefix";
            preview.operation["prefix"] = prefix;
            preview.operation["suffix"] = suffix;
            preview.operation["search"] = search;
            preview.operation["replacement"] = replacement;
            preview.operation["regexPattern"] = regexPattern;
            preview.operation["regexReplacement"] = regexReplacement;

            foreach (var target in QueryPreviewTargets(preview, query))
            {
                string nextName;
                try
                {
                    nextName = ComputeRenamedValue(target.name, mode, prefix, suffix, search, replacement, regexPattern, regexReplacement);
                }
                catch (RegexMatchTimeoutException)
                {
                    throw new QueryRejectedException(RegexTimeoutError(regexPattern, "regexPattern"));
                }
                if (string.IsNullOrWhiteSpace(nextName))
                {
                    preview.items.Add(CreateSkippedItem(target, "rename", "rename_rule_produced_empty_name"));
                    continue;
                }
                if (string.Equals(target.name, nextName, StringComparison.Ordinal))
                {
                    preview.items.Add(CreateSkippedItem(target, "rename", "already_target_value", target.name, nextName));
                    continue;
                }

                preview.items.Add(new BatchPreviewItem
                {
                    action = "rename",
                    targetName = target.name,
                    targetPath = GameObjectFinder.GetCachedPath(target),
                    entityId = UnityObjectIdUtility.GetEntityId(target),
                    instanceId = UnityObjectIdUtility.GetObjectId(target),
                    sceneName = target.scene.name,
                    currentValue = target.name,
                    nextValue = nextName,
                    willChange = true
                });
            }

            CompletePreviewEnvelope(preview);
            preview.summary = $"Will rename {preview.executableCount} of {preview.targetCount} matched objects.";
            if (preview.targetCount > 200)
                preview.riskLevel = "high";
            return preview;
        }

        private static BatchPreviewEnvelope BuildSetPropertyPreview(
            BatchTargetQuery query,
            string componentType,
            string propertyName,
            string value,
            string referencePath,
            string referenceName,
            string assetPath,
            string referenceEntityId)
        {
            if (string.IsNullOrWhiteSpace(componentType) || string.IsNullOrWhiteSpace(propertyName))
                throw new ArgumentException("componentType and propertyName are required");

            var preview = CreatePreviewEnvelope("set_property", query, "medium");
            preview.operation["componentType"] = componentType;
            preview.operation["propertyName"] = propertyName;
            preview.operation["value"] = value;
            preview.operation["referencePath"] = referencePath;
            preview.operation["referenceName"] = referenceName;
            preview.operation["referenceEntityId"] = referenceEntityId;
            preview.operation["assetPath"] = assetPath;

            var targetComponentType = ComponentSkills.FindComponentType(componentType);
            if (targetComponentType == null)
                throw new ArgumentException($"Component type not found: {componentType}");

            foreach (var target in QueryPreviewTargets(preview, query))
            {
                var component = target.GetComponent(targetComponentType);
                if (component == null)
                {
                    preview.items.Add(CreateSkippedItem(target, "set_property", "component_missing"));
                    continue;
                }

                if (!TryFindMember(targetComponentType, propertyName, out var property, out var field))
                {
                    preview.items.Add(CreateSkippedItem(target, "set_property", "property_missing"));
                    continue;
                }

                var memberType = property != null ? property.PropertyType : field.FieldType;
                object converted;
                try { converted = ResolveValue(memberType, value, referencePath, referenceName, assetPath, referenceEntityId); }
                catch (Exception ex)
                {
                    preview.items.Add(CreateSkippedItem(target, "set_property", $"invalid_value:{ex.Message}"));
                    continue;
                }

                var currentValue = property != null ? property.GetValue(component) : field.GetValue(component);
                var currentString = FormatValue(currentValue);
                var nextString = FormatValue(converted);
                if (AreSameValue(currentValue, converted))
                {
                    preview.items.Add(CreateSkippedItem(target, "set_property", "already_target_value", currentString, nextString));
                    continue;
                }

                preview.items.Add(new BatchPreviewItem
                {
                    action = "set_property",
                    targetName = target.name,
                    targetPath = GameObjectFinder.GetCachedPath(target),
                    entityId = UnityObjectIdUtility.GetEntityId(target),
                    instanceId = UnityObjectIdUtility.GetObjectId(target),
                    sceneName = target.scene.name,
                    componentType = componentType,
                    propertyName = propertyName,
                    currentValue = currentString,
                    nextValue = nextString,
                    willChange = true
                });
            }

            CompletePreviewEnvelope(preview);
            preview.summary = $"Will set {componentType}.{propertyName} on {preview.executableCount} objects.";
            return preview;
        }
    }
}

// Producer:Betsy
