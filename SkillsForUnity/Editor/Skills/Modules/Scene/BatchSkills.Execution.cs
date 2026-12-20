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
        private static BatchPreviewEnvelope BuildReplaceMaterialPreview(BatchTargetQuery query, string materialPath)
        {
            if (Validate.Required(materialPath, "materialPath") is object err)
                throw new ArgumentException(SkillResultHelper.TryGetError(err, out var errorText) ? errorText : "materialPath is required");

            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
                throw new ArgumentException($"Material not found: {materialPath}");

            var preview = CreatePreviewEnvelope("replace_material", query, "medium");
            preview.operation["materialPath"] = materialPath;

            foreach (var target in QueryPreviewTargets(preview, query))
            {
                var renderer = target.GetComponent<Renderer>();
                if (renderer == null)
                {
                    preview.items.Add(CreateSkippedItem(target, "replace_material", "renderer_missing"));
                    continue;
                }

                var currentPath = renderer.sharedMaterial != null ? AssetDatabase.GetAssetPath(renderer.sharedMaterial) : null;
                if (string.Equals(currentPath, materialPath, StringComparison.OrdinalIgnoreCase))
                {
                    preview.items.Add(CreateSkippedItem(target, "replace_material", "already_target_value", currentPath, materialPath));
                    continue;
                }

                preview.items.Add(new BatchPreviewItem
                {
                    action = "replace_material",
                    targetName = target.name,
                    targetPath = GameObjectFinder.GetCachedPath(target),
                    entityId = UnityObjectIdUtility.GetEntityId(target),
                    instanceId = UnityObjectIdUtility.GetObjectId(target),
                    sceneName = target.scene.name,
                    currentMaterialPath = currentPath,
                    nextMaterialPath = materialPath,
                    willChange = true
                });
            }

            CompletePreviewEnvelope(preview);
            preview.summary = $"Will replace materials on {preview.executableCount} renderers.";
            return preview;
        }

        private static BatchPreviewEnvelope BuildMissingScriptsPreview(BatchTargetQuery query)
        {
            var preview = CreatePreviewEnvelope("fix_missing_scripts", query, "high");
            foreach (var target in QueryPreviewTargets(preview, query))
            {
                var missingCount = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(target);
                if (missingCount <= 0)
                    continue;

                preview.items.Add(new BatchPreviewItem
                {
                    action = "remove_missing_scripts",
                    targetName = target.name,
                    targetPath = GameObjectFinder.GetCachedPath(target),
                    entityId = UnityObjectIdUtility.GetEntityId(target),
                    instanceId = UnityObjectIdUtility.GetObjectId(target),
                    sceneName = target.scene.name,
                    currentValue = missingCount.ToString(),
                    nextValue = "0",
                    missingCount = missingCount,
                    willChange = true
                });
            }

            CompletePreviewEnvelope(preview);
            preview.summary = $"Will remove missing scripts from {preview.executableCount} objects.";
            return preview;
        }

        private static BatchPreviewEnvelope BuildStandardizeNamingPreview(BatchTargetQuery query, string separator)
        {
            var preview = CreatePreviewEnvelope("standardize_naming", query, "medium");
            preview.operation["separator"] = string.IsNullOrWhiteSpace(separator) ? "_" : separator;

            foreach (var target in QueryPreviewTargets(preview, query))
            {
                var standardized = StandardizeName(target.name, GetOperationString(preview.operation, "separator", "_"));
                if (string.Equals(target.name, standardized, StringComparison.Ordinal))
                {
                    preview.items.Add(CreateSkippedItem(target, "rename", "already_target_value", target.name, standardized));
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
                    nextValue = standardized,
                    willChange = true
                });
            }

            CompletePreviewEnvelope(preview);
            preview.summary = $"Will standardize names for {preview.executableCount} objects.";
            return preview;
        }

        private static BatchPreviewEnvelope BuildSetLayerPreview(BatchTargetQuery query, string layer, bool recursive)
        {
            if (string.IsNullOrWhiteSpace(layer))
                throw new ArgumentException("layer is required");

            var layerId = LayerMask.NameToLayer(layer);
            if (layerId < 0)
                throw new ArgumentException($"Layer not found: {layer}");

            var preview = CreatePreviewEnvelope("set_render_layer", query, "medium");
            preview.operation["layer"] = layer;
            preview.operation["recursive"] = recursive;

            foreach (var target in QueryPreviewTargets(preview, query))
            {
                var currentLayer = LayerMask.LayerToName(target.layer);
                if (string.Equals(currentLayer, layer, StringComparison.OrdinalIgnoreCase))
                {
                    preview.items.Add(CreateSkippedItem(target, "set_layer", "already_target_value", currentLayer, layer));
                    continue;
                }

                preview.items.Add(new BatchPreviewItem
                {
                    action = "set_layer",
                    targetName = target.name,
                    targetPath = GameObjectFinder.GetCachedPath(target),
                    entityId = UnityObjectIdUtility.GetEntityId(target),
                    instanceId = UnityObjectIdUtility.GetObjectId(target),
                    sceneName = target.scene.name,
                    currentLayer = currentLayer,
                    nextLayer = layer,
                    recursive = recursive,
                    willChange = true
                });
            }

            CompletePreviewEnvelope(preview);
            preview.summary = $"Will set layer '{layer}' on {preview.executableCount} objects.";
            return preview;
        }

        private static BatchPreviewEnvelope BuildCleanupTempObjectsPreview(BatchTargetQuery query, string patternsCsv)
        {
            var preview = CreatePreviewEnvelope("cleanup_temp_objects", query, "high");
            var patterns = ParseTempPatterns(patternsCsv);
            var matchedTargets = QueryPreviewTargets(preview, query)
                .Where(target => patterns.Any(pattern => target.name.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0))
                .ToList();

            foreach (var target in matchedTargets)
            {
                var matchedPattern = patterns.First(pattern => target.name.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0);
                preview.items.Add(new BatchPreviewItem
                {
                    action = "delete_gameobject",
                    targetName = target.name,
                    targetPath = GameObjectFinder.GetCachedPath(target),
                    entityId = UnityObjectIdUtility.GetEntityId(target),
                    instanceId = UnityObjectIdUtility.GetObjectId(target),
                    sceneName = target.scene.name,
                    reason = $"matched_pattern:{matchedPattern}",
                    willChange = true
                });
            }

            CompletePreviewEnvelope(preview);
            preview.summary = $"Will delete {preview.executableCount} temporary objects.";
            return preview;
        }

        private static object SavePreview(BatchPreviewEnvelope preview, int sampleLimit, List<string> notes = null)
        {
            if (preview.truncated)
                preview.summary += $" Stopped at queryJson.limit {preview.query.limit}: {preview.totalMatched} objects matched the query, {preview.totalMatched - preview.query.limit} are not in this preview and batch_job:execute will not touch them; raise limit to include them.";

            BatchPersistence.UpsertPreview(preview);

            var samples = preview.items.Where(item => item.willChange).Take(Math.Max(1, sampleLimit)).Select(item => new
            {
                item.targetName,
                item.targetPath,
                item.entityId,
                item.action,
                before = ChooseBeforeValue(item),
                after = ChooseAfterValue(item)
            }).ToArray();

            var skipReasons = preview.items
                .Where(item => !item.willChange && !string.IsNullOrWhiteSpace(item.skipReason))
                .GroupBy(item => item.skipReason)
                .Select(group => new { reason = group.Key, count = group.Count() })
                .OrderByDescending(group => group.count)
                .ToArray();

            var payload = new
            {
                success = true,
                status = "preview",
                confirmToken = preview.confirmToken,
                kind = preview.kind,
                summary = preview.summary,
                riskLevel = preview.riskLevel,
                rollbackAvailable = preview.rollbackAvailable,
                mayCreateJob = preview.mayCreateJob,
                targetCount = preview.targetCount,
                executableCount = preview.executableCount,
                skipCount = preview.skipCount,
                totalMatched = preview.totalMatched,
                truncated = preview.truncated,
                sampleChanges = samples,
                skipReasons
            };

            // The preview still succeeds as before, still mints a token as before, still returns a diff as
            // before — under a teaching profile, that diff is itself the point.
            // The only difference is telling the caller ahead of time that batch_job:execute will reject this
            // token, so the agent reads this wall as the user's configuration rather than a bug.
            // This is "adding a field", not nulling one out, so under a profile that allows the operation
            // the payload stays byte-identical to before.
            var category = SurfaceCategoryForKind(preview.kind);
            bool withdrawn = SkillsSurfaceProfile.WithdrawsWriteIn(category);
            bool hasNotes = notes != null && notes.Count > 0;
            if (!withdrawn && !hasNotes)
                return payload;

            var annotated = JObject.FromObject(payload);
            if (hasNotes)
                annotated["warnings"] = JArray.FromObject(notes);
            if (withdrawn)
                annotated["surfaceExclusion"] =
                    JObject.FromObject(SkillsSurfaceProfile.CarriedWriteNotice("batch_job:execute", category));
            return annotated;
        }

        // The preview works on at most query.limit matches; totalMatched / truncated record what the limit left out.
        private static List<GameObject> QueryPreviewTargets(BatchPreviewEnvelope preview, BatchTargetQuery query)
        {
            var targets = QueryTargets(query, out var totalMatched);
            preview.totalMatched = totalMatched;
            preview.truncated = totalMatched > targets.Count;
            return targets;
        }

        private static BatchPreviewEnvelope CreatePreviewEnvelope(string kind, BatchTargetQuery query, string riskLevel)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            return new BatchPreviewEnvelope
            {
                confirmToken = Guid.NewGuid().ToString("N").Substring(0, 12),
                kind = kind,
                createdAt = now,
                expiresAt = now + PreviewTtlSeconds,
                riskLevel = riskLevel,
                rollbackAvailable = true,
                mayCreateJob = true,
                query = query
            };
        }

        private static void CompletePreviewEnvelope(BatchPreviewEnvelope preview)
        {
            preview.targetCount = preview.items.Count;
            preview.executableCount = preview.items.Count(item => item.valid && item.willChange);
            preview.skipCount = preview.items.Count(item => !item.willChange);
            preview.mayCreateJob = preview.executableCount > 50;
        }

        private static BatchPreviewItem CreateSkippedItem(GameObject target, string action, string skipReason, string currentValue = null, string nextValue = null)
        {
            return new BatchPreviewItem
            {
                action = action,
                targetName = target.name,
                targetPath = GameObjectFinder.GetCachedPath(target),
                entityId = UnityObjectIdUtility.GetEntityId(target),
                instanceId = UnityObjectIdUtility.GetObjectId(target),
                sceneName = target.scene.name,
                currentValue = currentValue,
                nextValue = nextValue,
                willChange = false,
                valid = true,
                skipReason = skipReason
            };
        }

        private static string ComputeRenamedValue(string currentName, string mode, string prefix, string suffix, string search, string replacement, string regexPattern, string regexReplacement)
        {
            switch ((mode ?? "prefix").ToLowerInvariant())
            {
                case "prefix":
                    return (prefix ?? string.Empty) + currentName;
                case "suffix":
                    return currentName + (suffix ?? string.Empty);
                case "replace":
                    return currentName.Replace(search ?? string.Empty, replacement ?? string.Empty);
                case "regex_replace":
                    if (string.IsNullOrEmpty(regexPattern))
                        return currentName;
                    return Regex.Replace(currentName, regexPattern, regexReplacement ?? string.Empty, RegexOptions.None, PatternTimeout);
                default:
                    return currentName;
            }
        }

        private static string StandardizeName(string currentName, string separator)
        {
            var result = currentName?.Trim() ?? string.Empty;
            result = MultiWhitespaceRegex.Replace(result, " ");
            result = result.Replace(" ", separator).Replace("-", separator).Replace("/", separator);
            result = MultiUnderscoreRegex.Replace(result, separator);
            return result.Trim(separator.ToCharArray());
        }

        private static string[] ParseTempPatterns(string patternsCsv)
        {
            if (string.IsNullOrWhiteSpace(patternsCsv))
                return new[] { "temp", "tmp", "preview", "_copy", "(clone)" };

            return patternsCsv
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim())
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static object BuildTargetInfo(GameObject go)
        {
            return new
            {
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetCachedPath(go),
                scene = go.scene.name,
                tag = go.tag,
                layer = LayerMask.LayerToName(go.layer),
                activeSelf = go.activeSelf,
                activeInHierarchy = go.activeInHierarchy,
                componentCount = go.GetComponents<Component>().Count(component => component != null)
            };
        }

        private static bool TryFindMember(Type type, string memberName, out PropertyInfo property, out FieldInfo field)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            property = type.GetProperty(memberName, flags) ?? type.GetProperties(flags).FirstOrDefault(info => info.Name.Equals(memberName, StringComparison.OrdinalIgnoreCase));
            field = type.GetField(memberName, flags) ?? type.GetFields(flags).FirstOrDefault(info => info.Name.Equals(memberName, StringComparison.OrdinalIgnoreCase));
            return property != null || field != null;
        }

        private static object ResolveValue(Type targetType, string value, string referencePath, string referenceName, string assetPath, string referenceEntityId)
        {
            if (!string.IsNullOrWhiteSpace(assetPath))
            {
                var asset = AssetDatabase.LoadAssetAtPath(assetPath, targetType);
                if (asset == null)
                    throw new ArgumentException($"Asset not found or type mismatch: {assetPath}");
                return asset;
            }
            if (!string.IsNullOrWhiteSpace(referencePath) || !string.IsNullOrWhiteSpace(referenceName) || UnityObjectIdUtility.IsGivenEntityId(referenceEntityId))
            {
                // An entityId naming a component of the member's type binds that exact component, not the first of its type.
                if (UnityObjectIdUtility.IsGivenEntityId(referenceEntityId) &&
                    UnityObjectIdUtility.EntityIdToObject(referenceEntityId) is Component named && targetType.IsInstanceOfType(named))
                    return named;

                var gameObject = GameObjectFinder.Find(referenceName, path: referencePath, entityId: referenceEntityId);
                if (gameObject == null)
                    throw new ArgumentException("Reference target not found");
                if (targetType == typeof(GameObject))
                    return gameObject;
                if (targetType == typeof(Transform))
                    return gameObject.transform;
                if (typeof(Component).IsAssignableFrom(targetType))
                {
                    var component = gameObject.GetComponent(targetType);
                    if (component == null)
                        throw new ArgumentException($"Reference target does not contain component: {targetType.Name}");
                    return component;
                }
                throw new ArgumentException($"Unsupported reference target type: {targetType.Name}");
            }
            return ComponentSkills.ConvertValue(value, targetType);
        }

        private static bool AreSameValue(object currentValue, object nextValue)
        {
            if (ReferenceEquals(currentValue, nextValue))
                return true;
            if (currentValue == null || nextValue == null)
                return false;

            if (currentValue is UnityEngine.Object currentObject && nextValue is UnityEngine.Object nextObject)
                return currentObject == nextObject;

            return Equals(currentValue, nextValue);
        }

        // currentValue/nextValue in the report get read back by the agent and written back as-is, so every
        // number must round-trip losslessly. SkillParamUtil's formatter is the single answer: culture-invariant
        // (a localized editor would otherwise emit "0,5", which no parser here recognizes), and validated by
        // re-parsing "R", falling back to a digit-safe format on runtimes where "R" is still the old lossy
        // implementation. Only cases SkillParamUtil has no way of knowing about are handled locally:
        // Unity's structs (whose own ToString rounds to one decimal place) and asset references (echoed back as a path).
        private static string FormatValue(object value)
        {
            if (value is Vector2 v2) return SkillParamUtil.FormatVector2(v2);
            if (value is Vector3 v3) return SkillParamUtil.FormatVector3(v3);
            if (value is Vector4 v4) return SkillParamUtil.FormatVector4(v4);
            if (value is Color color) return SkillParamUtil.FormatColor(color);
            if (value is UnityEngine.Object unityObject)
            {
                var assetPath = AssetDatabase.GetAssetPath(unityObject);
                return string.IsNullOrWhiteSpace(assetPath) ? unityObject.name : assetPath;
            }
            return SkillParamUtil.FormatScalarR(value);
        }

        private static GameObject FindTarget(BatchPreviewItem item)
        {
            return GameObjectFinder.Find(item.targetName, item.instanceId, item.targetPath, entityId: item.entityId);
        }

        private static BatchReportItemRecord ExecuteRenameItem(BatchPreviewItem item, int chunkIndex)
        {
            var target = FindTarget(item);
            if (target == null) return CreateSkippedReport(item, chunkIndex, "target_missing_at_execution");
            WorkflowManager.SnapshotObject(target);
            Undo.RecordObject(target, "Batch Rename");
            target.name = item.nextValue;
            GameObjectFinder.InvalidateCache();
            return CreateSuccessReport(item, chunkIndex, item.currentValue, item.nextValue);
        }

        private static BatchReportItemRecord ExecuteSetPropertyItem(BatchPreviewEnvelope preview, BatchPreviewItem item, int chunkIndex)
        {
            var target = FindTarget(item);
            if (target == null) return CreateSkippedReport(item, chunkIndex, "target_missing_at_execution");

            var componentType = ComponentSkills.FindComponentType(GetOperationString(preview.operation, "componentType"));
            if (componentType == null) return CreateFailedReport(item, chunkIndex, "component_type_missing_at_execution");

            var component = target.GetComponent(componentType);
            if (component == null) return CreateSkippedReport(item, chunkIndex, "component_missing_at_execution");
            if (!TryFindMember(componentType, GetOperationString(preview.operation, "propertyName"), out var property, out var field))
                return CreateSkippedReport(item, chunkIndex, "property_missing_at_execution");

            var memberType = property != null ? property.PropertyType : field.FieldType;
            object converted;
            try
            {
                converted = ResolveValue(memberType, GetOperationString(preview.operation, "value"), GetOperationString(preview.operation, "referencePath"), GetOperationString(preview.operation, "referenceName"), GetOperationString(preview.operation, "assetPath"),
                    GetOperationString(preview.operation, "referenceEntityId"));
            }
            catch (Exception ex)
            {
                return CreateFailedReport(item, chunkIndex, ex.Message);
            }

            WorkflowManager.SnapshotObject(component);
            Undo.RecordObject(component, "Batch Set Property");
            if (property != null && property.CanWrite) property.SetValue(component, converted);
            else if (field != null) field.SetValue(component, converted);
            else return CreateFailedReport(item, chunkIndex, "property_is_read_only");
            EditorUtility.SetDirty(component);
            return CreateSuccessReport(item, chunkIndex, item.currentValue, FormatValue(converted));
        }

        private static BatchReportItemRecord ExecuteReplaceMaterialItem(BatchPreviewEnvelope preview, BatchPreviewItem item, int chunkIndex)
        {
            var target = FindTarget(item);
            if (target == null) return CreateSkippedReport(item, chunkIndex, "target_missing_at_execution");
            var renderer = target.GetComponent<Renderer>();
            if (renderer == null) return CreateSkippedReport(item, chunkIndex, "renderer_missing_at_execution");

            var materialPath = GetOperationString(preview.operation, "materialPath");
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null) return CreateFailedReport(item, chunkIndex, $"material_missing:{materialPath}");

            WorkflowManager.SnapshotObject(renderer);
            Undo.RecordObject(renderer, "Batch Replace Material");
            renderer.sharedMaterial = material;
            EditorUtility.SetDirty(renderer);
            return CreateSuccessReport(item, chunkIndex, item.currentMaterialPath, materialPath);
        }

        private static BatchReportItemRecord ExecuteMissingScriptsItem(BatchPreviewItem item, int chunkIndex)
        {
            var target = FindTarget(item);
            if (target == null) return CreateSkippedReport(item, chunkIndex, "target_missing_at_execution");
            var before = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(target);
            if (before <= 0) return CreateSkippedReport(item, chunkIndex, "already_target_value");

            WorkflowManager.SnapshotObject(target);
            Undo.RegisterCompleteObjectUndo(target, "Batch Remove Missing Scripts");
            GameObjectUtility.RemoveMonoBehavioursWithMissingScript(target);
            return CreateSuccessReport(item, chunkIndex, before.ToString(), "0");
        }

        private static BatchReportItemRecord ExecuteSetLayerItem(BatchPreviewEnvelope preview, BatchPreviewItem item, int chunkIndex)
        {
            var target = FindTarget(item);
            if (target == null) return CreateSkippedReport(item, chunkIndex, "target_missing_at_execution");

            var layerName = GetOperationString(preview.operation, "layer");
            var layerId = LayerMask.NameToLayer(layerName);
            if (layerId < 0) return CreateFailedReport(item, chunkIndex, $"layer_missing:{layerName}");

            ApplyLayer(target, layerId, GetOperationBool(preview.operation, "recursive"));
            return CreateSuccessReport(item, chunkIndex, item.currentLayer, layerName);
        }

        private static BatchReportItemRecord ExecuteDeleteGameObjectItem(BatchPreviewItem item, int chunkIndex)
        {
            var target = FindTarget(item);
            if (target == null) return CreateSkippedReport(item, chunkIndex, "target_missing_at_execution");

            if (!WorkflowManager.DeleteSceneObject(target))
                return CreateSkippedReport(item, chunkIndex, "workflow_snapshot_failed");
            return new BatchReportItemRecord
            {
                targetName = item.targetName,
                targetPath = item.targetPath,
                entityId = item.entityId,
                instanceId = item.instanceId,
                action = item.action,
                status = "success",
                before = item.targetName,
                after = "(deleted)",
                chunkIndex = chunkIndex
            };
        }

        private static void ApplyLayer(GameObject target, int layerId, bool recursive)
        {
            WorkflowManager.SnapshotObject(target);
            Undo.RecordObject(target, "Batch Set Layer");
            target.layer = layerId;
            if (!recursive) return;

            foreach (Transform child in target.GetComponentsInChildren<Transform>(true))
            {
                WorkflowManager.SnapshotObject(child.gameObject);
                Undo.RecordObject(child.gameObject, "Batch Set Layer Recursive");
                child.gameObject.layer = layerId;
            }
        }

        private static BatchReportItemRecord CreateSuccessReport(BatchPreviewItem item, int chunkIndex, string before, string after)
        {
            return new BatchReportItemRecord { targetName = item.targetName, targetPath = item.targetPath, entityId = item.entityId, instanceId = item.instanceId, action = item.action, status = "success", before = before, after = after, chunkIndex = chunkIndex };
        }

        private static BatchReportItemRecord CreateSkippedReport(BatchPreviewItem item, int chunkIndex, string reason)
        {
            return new BatchReportItemRecord { targetName = item.targetName, targetPath = item.targetPath, entityId = item.entityId, instanceId = item.instanceId, action = item.action, status = "skipped", before = ChooseBeforeValue(item), after = ChooseAfterValue(item), reason = reason, chunkIndex = chunkIndex };
        }

        private static BatchReportItemRecord CreateFailedReport(BatchPreviewItem item, int chunkIndex, string reason)
        {
            return new BatchReportItemRecord { targetName = item.targetName, targetPath = item.targetPath, entityId = item.entityId, instanceId = item.instanceId, action = item.action, status = "failed", before = ChooseBeforeValue(item), after = ChooseAfterValue(item), reason = reason, chunkIndex = chunkIndex };
        }

        private static string ChooseBeforeValue(BatchPreviewItem item)
        {
            return !string.IsNullOrWhiteSpace(item.currentValue) ? item.currentValue : !string.IsNullOrWhiteSpace(item.currentLayer) ? item.currentLayer : item.currentMaterialPath;
        }

        private static string ChooseAfterValue(BatchPreviewItem item)
        {
            return !string.IsNullOrWhiteSpace(item.nextValue) ? item.nextValue : !string.IsNullOrWhiteSpace(item.nextLayer) ? item.nextLayer : item.nextMaterialPath;
        }

        private static string GetOperationString(IDictionary<string, object> operation, string key, string defaultValue = null)
        {
            if (operation == null || !operation.TryGetValue(key, out var value) || value == null) return defaultValue;
            return value.ToString();
        }

        private static bool GetOperationBool(IDictionary<string, object> operation, string key)
        {
            if (operation == null || !operation.TryGetValue(key, out var value) || value == null) return false;
            if (value is bool boolValue) return boolValue;
            return bool.TryParse(value.ToString(), out var parsed) && parsed;
        }

        private static bool IsTerminalStatus(string status)
        {
            return status == "completed" || status == "failed" || status == "cancelled";
        }

        /// <summary>
        /// Tells the caller where to fetch a job's full payload: job:status/job:wait now only report
        /// resultAvailable and no longer inline resultData (a completed test/compile job can reach tens of
        /// KB, and polling would resend it every time).
        /// A kind with a dedicated result skill points to that skill; a job that produced a batch report
        /// points to batch_job:report; everything else is told to re-query with includeDetails=true —
        /// that's the only way to fetch the payload.
        /// Returns null when there's no payload to fetch.
        /// </summary>
        private static string BuildJobResultHint(BatchJobRecord job, string selfSkill, bool resultAvailable)
        {
            if (!resultAvailable)
                return null;

            if (string.Equals(job.kind, "test", StringComparison.OrdinalIgnoreCase))
                return "Call test:result with jobId for the parsed totals, failed test names and failure details.";
            if (string.Equals(job.kind, "test_discovery", StringComparison.OrdinalIgnoreCase))
                return "Call test:discovery_result with jobId for the discovered test list.";

            if (!string.IsNullOrEmpty(job.reportId))
                return $"Call batch_job:report(reportId=\"{job.reportId}\") for the per-item execution report.";

            return $"Job kind '{job.kind}' has no dedicated result skill — re-call {selfSkill} with includeDetails=true to inline the full result payload.";
        }
    }
}

// Producer:Betsy
