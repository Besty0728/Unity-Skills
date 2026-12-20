using UnityEngine;
using UnityEditor;
using UnityEditorInternal;
using System;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    public static partial class GameObjectSkills
    {
        public static object GameObjectRenameBatch(string items)
        {
            return BatchExecutor.Execute<BatchRenameItem>(items, item =>
            {
                if (string.IsNullOrEmpty(item.newName))
                    return new { error = "newName is required" };

                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var oldName = go.name;
                WorkflowManager.SnapshotObject(go);
                Undo.RecordObject(go, "Batch Rename " + go.name);
                go.name = item.newName;
                GameObjectFinder.InvalidateCache();

                return new
                {
                    success = true,
                    oldName,
                    newName = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    path = GameObjectFinder.GetPath(go)
                };
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchRenameItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string newName { get; set; }
        }

        public static object GameObjectDelete(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var deletedName = go.name;
            if (!WorkflowManager.DeleteSceneObject(go))
                return new { error = $"Failed to capture and delete: {deletedName}" };
            return new { success = true, deleted = deletedName };
        }

        public static object GameObjectDeleteBatch(string items)
        {
            if (Validate.RequiredJsonArray(items, "items") is object err) return err;

            try
            {
                var normalizedItems = NormalizeDeleteBatchItems(items);
                return BatchExecutor.Execute<BatchDeleteItem>(normalizedItems, item =>
                {
                    var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                    if (error != null)
                        return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                    var deletedName = go.name;
                    if (!WorkflowManager.DeleteSceneObject(go))
                        return new { error = "Failed to capture and delete object" };
                    return new { target = deletedName, deleted = deletedName, success = true };
                }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to parse items JSON: {ex.Message}" };
            }
        }

        private static string NormalizeDeleteBatchItems(string items)
        {
            var tokens = JArray.Parse(items);
            var normalized = tokens.Select(token =>
            {
                if (token.Type == JTokenType.String)
                    return new BatchDeleteItem { name = token.ToObject<string>() };

                return token.ToObject<BatchDeleteItem>();
            }).ToList();

            return Newtonsoft.Json.JsonConvert.SerializeObject(normalized);
        }

        private class BatchDeleteItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
        }

        public static object GameObjectFind(
            string name = null,
            bool useRegex = false,
            string tag = null,
            string layer = null,
            string component = null,
            int limit = 50)
        {
            // A tag that isn't registered in TagManager makes GameObject.FindGameObjectsWithTag throw
            // UnityException, so this must be rejected at the entry point rather than letting that call
            // become an unhandled exception.
            if (!string.IsNullOrEmpty(tag) && !SkillsCommon.IsTagDefined(tag))
                return SkillParamUtil.InvalidValueError(tag, "tag", InternalEditorUtility.tags);

            // Same reasoning for layer/component: silently skipping an unresolvable filter would
            // return every object as if it matched instead of rejecting the invalid filter.
            if (!string.IsNullOrEmpty(layer) && LayerMask.NameToLayer(layer) < 0)
            {
                var layerError = JObject.FromObject(SkillParamUtil.InvalidValueError(layer, "layer", SkillsCommon.DefinedLayerNames()));
                layerError["retryStrategy"] = SkillErrorResponse.RetryFixAndRetry;
                return layerError;
            }

            Type compType = null;
            if (!string.IsNullOrEmpty(component))
            {
                compType = ComponentSkills.FindComponentType(component);
                if (compType == null)
                {
                    var similarTypes = ComponentSkills.GetSimilarTypes(component);
                    var fixes = new List<object>();
                    if (similarTypes.Length > 0)
                        fixes.Add(new { action = "fix_param", args = new { component = similarTypes[0] }, reason = "Closest loaded component type." });
                    fixes.Add(new { action = "fix_param", skill = "script", args = new { action = "analyze" }, reason = "A script class can only be used as a filter after it compiles." });
                    return new
                    {
                        error = $"Invalid value '{component}' for parameter 'component': no loaded Component type has that name.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "component",
                        similarTypes,
                        suggestedFixes = fixes.ToArray(),
                    };
                }
            }

            System.Text.RegularExpressions.Regex regex = null;
            if (!string.IsNullOrEmpty(name) && useRegex)
            {
                try
                {
                    regex = new System.Text.RegularExpressions.Regex(name, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
                }
                catch (ArgumentException ex)
                {
                    return new
                    {
                        error = $"Invalid value '{name}' for parameter 'name': not a valid .NET regular expression ({ex.Message}).",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "name",
                        suggestedFixes = new object[] { new { action = "fix_param", args = new { useRegex = false }, reason = "Search for the literal text instead." } },
                    };
                }
            }

            // If a tag is given, narrow the scope first with FindGameObjectsWithTag (faster); filtering continues below regardless.
            IEnumerable<GameObject> results;
            if (!string.IsNullOrEmpty(tag))
                results = UnityEngine.GameObject.FindGameObjectsWithTag(tag);
            else
                results = GameObjectFinder.GetSceneObjects();

            // Filter by name (regex or contains).
            if (!string.IsNullOrEmpty(name))
            {
                results = useRegex
                    ? results.Where(go => regex.IsMatch(go.name))
                    : results.Where(go => go.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            // Re-check the tag again, in case the earlier path took the fallback branch.
            if (!string.IsNullOrEmpty(tag))
                results = results.Where(go => go.CompareTag(tag));

            if (!string.IsNullOrEmpty(layer))
            {
                int layerId = LayerMask.NameToLayer(layer);
                results = results.Where(go => go.layer == layerId);
            }

            // Filter by component type.
            if (compType != null)
                results = results.Where(go => go.GetComponent(compType) != null);

            List<GameObject> materialized;
            int total;
            try
            {
                materialized = TakeWithTotal(results, limit, out total);
            }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
            {
                return new
                {
                    error = $"Invalid value '{name}' for parameter 'name': regular expression timed out after 1 s; simplify the pattern.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    parameter = "name",
                };
            }

            var list = materialized.Select(go => new
            {
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetCachedPath(go),
                tag = go.tag,
                layer = LayerMask.LayerToName(go.layer),
                position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z }
            }).ToArray();

            return new { count = list.Length, totalMatched = total, truncated = total > list.Length, objects = list };
        }

        // Keeps the first `limit` matches and counts the rest, so a find reports its cut instead of hiding it.
        internal static List<GameObject> TakeWithTotal(IEnumerable<GameObject> matches, int limit, out int total)
        {
            var page = new List<GameObject>();
            total = 0;
            foreach (var go in matches)
            {
                if (total < limit)
                    page.Add(go);
                total++;
            }
            return page;
        }

        public static object GameObjectSetTransform(
            string name = null, int instanceId = 0, string path = null,
            float? posX = null, float? posY = null, float? posZ = null,
            float? rotX = null, float? rotY = null, float? rotZ = null,
            float? scaleX = null, float? scaleY = null, float? scaleZ = null,
            float? localPosX = null, float? localPosY = null, float? localPosZ = null,
            float? anchoredPosX = null, float? anchoredPosY = null,
            float? anchorMinX = null, float? anchorMinY = null,
            float? anchorMaxX = null, float? anchorMaxY = null,
            float? pivotX = null, float? pivotY = null,
            float? sizeDeltaX = null, float? sizeDeltaY = null,
            float? width = null, float? height = null,
            string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            WorkflowManager.SnapshotObject(go.transform);
            Undo.RecordObject(go.transform, "Set Transform");

            var rt = go.GetComponent<RectTransform>();
            bool isUI = rt != null;

            if (TryMergeVector3(posX, posY, posZ, go.transform.position, out var newPos))
                go.transform.position = newPos;
            if (TryMergeVector3(localPosX, localPosY, localPosZ, go.transform.localPosition, out var newLocalPos))
                go.transform.localPosition = newLocalPos;
            if (TryMergeVector3(rotX, rotY, rotZ, go.transform.eulerAngles, out var newRot))
                go.transform.eulerAngles = newRot;
            if (TryMergeVector3(scaleX, scaleY, scaleZ, go.transform.localScale, out var newScale))
                go.transform.localScale = newScale;

            // RectTransform-specific properties.
            if (isUI)
            {
                if (TryMergeVector2(anchoredPosX, anchoredPosY, rt.anchoredPosition, out var newAnchoredPos))
                    rt.anchoredPosition = newAnchoredPos;
                if (TryMergeVector2(anchorMinX, anchorMinY, rt.anchorMin, out var newAnchorMin))
                    rt.anchorMin = newAnchorMin;
                if (TryMergeVector2(anchorMaxX, anchorMaxY, rt.anchorMax, out var newAnchorMax))
                    rt.anchorMax = newAnchorMax;
                if (TryMergeVector2(pivotX, pivotY, rt.pivot, out var newPivot))
                    rt.pivot = newPivot;
                if (TryMergeVector2(sizeDeltaX, sizeDeltaY, rt.sizeDelta, out var newSizeDelta))
                    rt.sizeDelta = newSizeDelta;

                // width/height are convenience shorthand for sizeDelta.
                if (width.HasValue || height.HasValue)
                {
                    rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width ?? rt.rect.width);
                    rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height ?? rt.rect.height);
                }

                EditorUtility.SetDirty(rt);

                return new
                {
                    success = true,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    isUI = true,
                    anchoredPosition = new { x = rt.anchoredPosition.x, y = rt.anchoredPosition.y },
                    anchorMin = new { x = rt.anchorMin.x, y = rt.anchorMin.y },
                    anchorMax = new { x = rt.anchorMax.x, y = rt.anchorMax.y },
                    pivot = new { x = rt.pivot.x, y = rt.pivot.y },
                    sizeDelta = new { x = rt.sizeDelta.x, y = rt.sizeDelta.y },
                    rect = new { width = rt.rect.width, height = rt.rect.height },
                    localPosition = new { x = go.transform.localPosition.x, y = go.transform.localPosition.y, z = go.transform.localPosition.z },
                    position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                    rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                    scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z }
                };
            }

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                isUI = false,
                position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                localPosition = new { x = go.transform.localPosition.x, y = go.transform.localPosition.y, z = go.transform.localPosition.z },
                rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z }
            };
        }

        public static object GameObjectSetTransformBatch(string items)
        {
            return BatchExecutor.Execute<BatchTransformItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                WorkflowManager.SnapshotObject(go.transform);
                Undo.RecordObject(go.transform, "Batch Set Transform");

                var rt = go.GetComponent<RectTransform>();
                bool isUI = rt != null;

                if (TryMergeVector3(item.posX, item.posY, item.posZ, go.transform.position, out var newPos))
                    go.transform.position = newPos;
                if (TryMergeVector3(item.localPosX, item.localPosY, item.localPosZ, go.transform.localPosition, out var newLocalPos))
                    go.transform.localPosition = newLocalPos;
                if (TryMergeVector3(item.rotX, item.rotY, item.rotZ, go.transform.eulerAngles, out var newRot))
                    go.transform.eulerAngles = newRot;
                if (TryMergeVector3(item.scaleX, item.scaleY, item.scaleZ, go.transform.localScale, out var newScale))
                    go.transform.localScale = newScale;

                if (isUI)
                {
                    if (TryMergeVector2(item.anchoredPosX, item.anchoredPosY, rt.anchoredPosition, out var newAnchoredPos))
                        rt.anchoredPosition = newAnchoredPos;
                    if (TryMergeVector2(item.anchorMinX, item.anchorMinY, rt.anchorMin, out var newAnchorMin))
                        rt.anchorMin = newAnchorMin;
                    if (TryMergeVector2(item.anchorMaxX, item.anchorMaxY, rt.anchorMax, out var newAnchorMax))
                        rt.anchorMax = newAnchorMax;
                    if (TryMergeVector2(item.pivotX, item.pivotY, rt.pivot, out var newPivot))
                        rt.pivot = newPivot;
                    if (TryMergeVector2(item.sizeDeltaX, item.sizeDeltaY, rt.sizeDelta, out var newSizeDelta))
                        rt.sizeDelta = newSizeDelta;
                    if (item.width.HasValue)
                        rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, item.width.Value);
                    if (item.height.HasValue)
                        rt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, item.height.Value);

                    EditorUtility.SetDirty(rt);

                    // Echo back every field this call can write, matching set_transform's two response shapes.
                    // pos is kept alongside position (world) for existing callers.
                    return new
                    {
                        success = true,
                        name = go.name,
                        entityId = UnityObjectIdUtility.GetEntityId(go),
                        instanceId = UnityObjectIdUtility.GetObjectId(go),
                        isUI = true,
                        position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                        pos = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                        localPosition = new { x = go.transform.localPosition.x, y = go.transform.localPosition.y, z = go.transform.localPosition.z },
                        rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                        scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z },
                        anchoredPosition = new { x = rt.anchoredPosition.x, y = rt.anchoredPosition.y },
                        anchorMin = new { x = rt.anchorMin.x, y = rt.anchorMin.y },
                        anchorMax = new { x = rt.anchorMax.x, y = rt.anchorMax.y },
                        pivot = new { x = rt.pivot.x, y = rt.pivot.y },
                        sizeDelta = new { x = rt.sizeDelta.x, y = rt.sizeDelta.y },
                        rect = new { width = rt.rect.width, height = rt.rect.height }
                    };
                }

                return new
                {
                    success = true,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    isUI = false,
                    position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                    pos = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                    localPosition = new { x = go.transform.localPosition.x, y = go.transform.localPosition.y, z = go.transform.localPosition.z },
                    rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                    scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z }
                };
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchTransformItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }

            // World transform
            public float? posX { get; set; }
            public float? posY { get; set; }
            public float? posZ { get; set; }
            public float? rotX { get; set; }
            public float? rotY { get; set; }
            public float? rotZ { get; set; }
            public float? scaleX { get; set; }
            public float? scaleY { get; set; }
            public float? scaleZ { get; set; }

            // Local transform
            public float? localPosX { get; set; }
            public float? localPosY { get; set; }
            public float? localPosZ { get; set; }

            // RectTransform (UI)
            public float? anchoredPosX { get; set; }
            public float? anchoredPosY { get; set; }
            public float? anchorMinX { get; set; }
            public float? anchorMinY { get; set; }
            public float? anchorMaxX { get; set; }
            public float? anchorMaxY { get; set; }
            public float? pivotX { get; set; }
            public float? pivotY { get; set; }
            public float? sizeDeltaX { get; set; }
            public float? sizeDeltaY { get; set; }
            public float? width { get; set; }
            public float? height { get; set; }
        }

        private static bool TryMergeVector3(float? x, float? y, float? z, Vector3 current, out Vector3 result)
        {
            if (!x.HasValue && !y.HasValue && !z.HasValue) { result = current; return false; }
            result = new Vector3(x ?? current.x, y ?? current.y, z ?? current.z);
            return true;
        }

        private static bool TryMergeVector2(float? x, float? y, Vector2 current, out Vector2 result)
        {
            if (!x.HasValue && !y.HasValue) { result = current; return false; }
            result = new Vector2(x ?? current.x, y ?? current.y);
            return true;
        }

        public static object GameObjectDuplicate(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var copy = UnityEngine.Object.Instantiate(go, go.transform.parent);
            copy.name = go.name + "_Copy";
            Undo.RegisterCreatedObjectUndo(copy, "Duplicate " + go.name);
            WorkflowManager.SnapshotObject(copy, SnapshotType.Created);
            GameObjectFinder.RegisterCreated(copy);

            return DescribeCopy(go, copy);
        }

        /// <summary>The copy's identity read back from the new object, including where it landed in the hierarchy.</summary>
        private static object DescribeCopy(GameObject original, GameObject copy)
        {
            return new
            {
                success = true,
                originalName = original.name,
                copyName = copy.name,
                copyEntityId = UnityObjectIdUtility.GetEntityId(copy),
                copyInstanceId = UnityObjectIdUtility.GetObjectId(copy),
                copyPath = GameObjectFinder.GetPath(copy),
                copyParentPath = copy.transform.parent != null ? GameObjectFinder.GetPath(copy.transform.parent.gameObject) : null
            };
        }

        public static object GameObjectDuplicateBatch(string items)
        {
            return BatchExecutor.Execute<BatchDuplicateItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var copy = UnityEngine.Object.Instantiate(go, go.transform.parent);
                copy.name = go.name + "_Copy";
                Undo.RegisterCreatedObjectUndo(copy, "Batch Duplicate " + go.name);
                WorkflowManager.SnapshotObject(copy, SnapshotType.Created);
                GameObjectFinder.RegisterCreated(copy);

                return DescribeCopy(go, copy);
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchDuplicateItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
        }

        private static (string name, int instanceId, string path, string entityId) ResolveChildLocator(
            string childName, int childInstanceId, string childPath, string childEntityId,
            string fallbackName, int fallbackInstanceId, string fallbackPath, string fallbackEntityId)
        {
            bool hasChild = !string.IsNullOrEmpty(childEntityId) || childInstanceId != 0 ||
                            !string.IsNullOrEmpty(childPath) || !string.IsNullOrEmpty(childName);
            return hasChild
                ? (childName, childInstanceId, childPath, childEntityId)
                : (fallbackName, fallbackInstanceId, fallbackPath, fallbackEntityId);
        }

        public static object GameObjectSetParent(string childName = null, int childInstanceId = 0, string childPath = null,
            string parentName = null, int parentInstanceId = 0, string parentPath = null,
            string childEntityId = null, string parentEntityId = null)
        {
            var (child, childError) = GameObjectFinder.FindOrError(childName, childInstanceId, childPath, entityId: childEntityId);
            if (childError != null) return childError;

            GameObject parentGo = null;
            Transform parent = null;
            if (!string.IsNullOrEmpty(parentEntityId) || !string.IsNullOrEmpty(parentName) || parentInstanceId != 0 || !string.IsNullOrEmpty(parentPath))
            {
                var (foundParentGo, parentError) = GameObjectFinder.FindOrError(parentName, parentInstanceId, parentPath, entityId: parentEntityId);
                if (parentError != null) return parentError;
                parentGo = foundParentGo;
                parent = parentGo.transform;
            }

            if (TryBlockedByPrefabStructure(child, parentGo, out var prefabError))
                return prefabError;

            WorkflowManager.SnapshotObject(child.transform);
            Undo.SetTransformParent(child.transform, parent, "Set Parent");

            if (!ReferenceEquals(child.transform.parent, parent))
                return ReparentRefusedError(child, parent);

            GameObjectFinder.InvalidateCache();
            var t = child.transform;
            return new
            {
                success = true,
                child = child.name,
                childEntityId = UnityObjectIdUtility.GetEntityId(child),
                parent = t.parent != null ? t.parent.name : "(root)",
                parentEntityId = t.parent != null ? UnityObjectIdUtility.GetEntityId(t.parent.gameObject) : null,
                parentPath = t.parent != null ? GameObjectFinder.GetPath(t.parent.gameObject) : null,
                newPath = GameObjectFinder.GetPath(child),
                position = new { x = t.position.x, y = t.position.y, z = t.position.z },
                localPosition = new { x = t.localPosition.x, y = t.localPosition.y, z = t.localPosition.z },
            };
        }

        /// <summary>
        /// Reparenting an existing (prefab-sourced) child of a Prefab instance to a destination
        /// outside that instance isn't a supported override -- Unity's own SetParent refuses it and
        /// logs an error. Checking this before calling SetTransformParent turns that into a clean
        /// structured error instead of an editor LogError plus a silent no-op reported as success:true.
        /// The instance root itself, added overrides, and any reparent that stays inside the same
        /// instance are unaffected.
        /// </summary>
    }
}

// Producer:Betsy
