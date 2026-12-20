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
        internal static bool TryBlockedByPrefabStructure(GameObject child, GameObject newParentOrNull, out object error)
        {
            error = null;
            if (!PrefabUtility.IsPartOfPrefabInstance(child))
                return false;

            if (PrefabUtility.IsAddedGameObjectOverride(child))
                return false;

            var childInstanceRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(child);
            if (childInstanceRoot == child)
                return false;

            var targetInstanceRoot = newParentOrNull != null ? PrefabUtility.GetOutermostPrefabInstanceRoot(newParentOrNull) : null;
            if (targetInstanceRoot == childInstanceRoot)
                return false;

            error = new
            {
                error = $"'{child.name}' is a nested part of a Prefab instance and can't be reparented outside it; unpack the instance first.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                parameter = "parent",
                target = child.name,
                suggestedFixes = new object[]
                {
                    new { action = "fix_param", skill = "prefab", args = new { action = "unpack" }, reason = "Unpack the Prefab instance, then reparent freely." }
                }
            };
            return true;
        }

        /// <summary>Defense in depth for any other case Unity refuses a reparent that <see cref="TryBlockedByPrefabStructure"/> didn't predict.</summary>
        private static object ReparentRefusedError(GameObject child, Transform requestedParent)
        {
            var actualParent = child.transform.parent;
            return new
            {
                error = $"'{child.name}' was not reparented: Unity left it under '{(actualParent != null ? actualParent.name : "(root)")}' instead of '{(requestedParent != null ? requestedParent.name : "(root)")}'.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                parameter = "parent",
                target = child.name,
            };
        }

        public static object GameObjectGetInfo(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var componentBuffer = new List<Component>(8);
            go.GetComponents(componentBuffer);
            var components = new List<string>(componentBuffer.Count);
            foreach (var component in componentBuffer)
            {
                if (component != null)
                    components.Add(component.GetType().Name);
            }

            var children = new List<object>(go.transform.childCount);
            foreach (Transform child in go.transform)
            {
                children.Add(new
                {
                    name = child.name,
                    entityId = UnityObjectIdUtility.GetEntityId(child.gameObject),
                    instanceId = UnityObjectIdUtility.GetObjectId(child.gameObject),
                    path = GameObjectFinder.GetCachedPath(child.gameObject)
                });
            }

            return new
            {
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetCachedPath(go),
                tag = go.tag,
                layer = LayerMask.LayerToName(go.layer),
                isActive = go.activeSelf,
                position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z },
                rotation = new { x = go.transform.eulerAngles.x, y = go.transform.eulerAngles.y, z = go.transform.eulerAngles.z },
                scale = new { x = go.transform.localScale.x, y = go.transform.localScale.y, z = go.transform.localScale.z },
                parent = go.transform.parent?.name,
                parentPath = go.transform.parent != null ? GameObjectFinder.GetCachedPath(go.transform.parent.gameObject) : null,
                childCount = go.transform.childCount,
                children,
                components = components.ToArray()
            };
        }

        public static object GameObjectSetSiblingIndex(string name = null, int instanceId = 0, string path = null, int index = 0, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var t = go.transform;
            int siblingCount = t.parent != null ? t.parent.childCount : go.scene.rootCount;
            int previousIndex = t.GetSiblingIndex();
            int clampedIndex = Mathf.Clamp(index, 0, siblingCount - 1);

            WorkflowManager.SnapshotObject(t);
            Undo.SetSiblingIndex(t, clampedIndex, "Set Sibling Index");
            GameObjectFinder.InvalidateCache();

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                path = GameObjectFinder.GetPath(go),
                parent = t.parent != null ? t.parent.name : "(scene root)",
                previousIndex,
                index = t.GetSiblingIndex(),
                clamped = clampedIndex != index
            };
        }

        public static object GameObjectSetSiblingIndexBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetSiblingIndexItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var t = go.transform;
                int siblingCount = t.parent != null ? t.parent.childCount : go.scene.rootCount;
                int previousIndex = t.GetSiblingIndex();
                int clampedIndex = Mathf.Clamp(item.index, 0, siblingCount - 1);

                WorkflowManager.SnapshotObject(t);
                Undo.SetSiblingIndex(t, clampedIndex, "Batch Set Sibling Index");
                GameObjectFinder.InvalidateCache();

                return new
                {
                    success = true,
                    target = go.name,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    path = GameObjectFinder.GetPath(go),
                    parent = t.parent != null ? t.parent.name : "(scene root)",
                    previousIndex,
                    index = t.GetSiblingIndex(),
                    clamped = clampedIndex != item.index
                };
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchSetSiblingIndexItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public int index { get; set; }
        }

        public static object GameObjectSetActive(string name = null, int instanceId = 0, string path = null, bool active = true, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Set Active");
            go.SetActive(active);

            return new { success = true, name = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), active = go.activeSelf, activeInHierarchy = go.activeInHierarchy };
        }

        public static object GameObjectSetActiveBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetActiveItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                WorkflowManager.SnapshotObject(go);
                Undo.RecordObject(go, "Batch Set Active");
                go.SetActive(item.active);
                return new { target = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), success = true, active = go.activeSelf, activeInHierarchy = go.activeInHierarchy };
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        public class BatchSetActiveItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public bool active { get; set; } = true;
        }

        public static object GameObjectSetLayer(string name = null, int instanceId = 0, string path = null, string layer = null, bool recursive = false, string entityId = null)
        {
            if (Validate.Required(layer, "layer") is object reqErr) return reqErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            int layerId = LayerMask.NameToLayer(layer);
            if (layerId == -1)
            {
                var layerError = JObject.FromObject(SkillParamUtil.InvalidValueError(layer, "layer", SkillsCommon.DefinedLayerNames()));
                layerError["retryStrategy"] = SkillErrorResponse.RetryFixAndRetry;
                return layerError;
            }

            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Set Layer");
            go.layer = layerId;

            int childrenUpdated = 0;
            if (recursive)
            {
                foreach (Transform child in go.GetComponentsInChildren<Transform>(true))
                {
                    if (child.gameObject == go) continue;
                    WorkflowManager.SnapshotObject(child.gameObject);
                    Undo.RecordObject(child.gameObject, "Set Layer Recursive");
                    child.gameObject.layer = layerId;
                    childrenUpdated++;
                }
            }

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["name"] = go.name,
                ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                ["layer"] = LayerMask.LayerToName(go.layer),
            };
            if (recursive)
                result["childrenUpdated"] = childrenUpdated;
            return result;
        }

        public static object GameObjectSetLayerBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetLayerItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                if (string.IsNullOrEmpty(item.layer))
                    return new { error = "layer is required", target = go.name };

                int layerId = LayerMask.NameToLayer(item.layer);
                if (layerId == -1)
                    return new { error = $"Layer not found: {item.layer}", target = go.name };

                WorkflowManager.SnapshotObject(go);
                Undo.RecordObject(go, "Batch Set Layer");
                go.layer = layerId;

                int childrenUpdated = 0;
                if (item.recursive)
                {
                    foreach (Transform child in go.GetComponentsInChildren<Transform>(true))
                    {
                        if (child.gameObject == go) continue;
                        WorkflowManager.SnapshotObject(child.gameObject);
                        Undo.RecordObject(child.gameObject, "Batch Set Layer Recursive");
                        child.gameObject.layer = layerId;
                        childrenUpdated++;
                    }
                }

                var result = new Dictionary<string, object>
                {
                    ["target"] = go.name,
                    ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                    ["success"] = true,
                    ["layer"] = LayerMask.LayerToName(go.layer),
                };
                if (item.recursive)
                    result["childrenUpdated"] = childrenUpdated;
                return result;
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchSetLayerItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string layer { get; set; }
            public bool recursive { get; set; } = false;
        }

        public static object GameObjectSetTag(string name = null, int instanceId = 0, string path = null, string tag = null, string entityId = null)
        {
            if (Validate.Required(tag, "tag") is object reqErr) return reqErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            if (!SkillsCommon.IsTagDefined(tag))
                return SkillParamUtil.InvalidValueError(tag, "tag", InternalEditorUtility.tags, go.name);

            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Set Tag");
            go.tag = tag;
            return new { success = true, name = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), tag = go.tag };
        }

        public static object GameObjectSetTagBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetTagItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                // Assigning an unregistered tag to go.tag fails silently in the editor (no-op) without throwing,
                // so a misspelled tag must be rejected explicitly rather than reported as success:true.
                string target = item.name ?? item.path ?? item.entityId;
                if (!SkillsCommon.IsTagDefined(item.tag))
                    return SkillParamUtil.InvalidValueError(item.tag, "tag", InternalEditorUtility.tags, target);

                WorkflowManager.SnapshotObject(go);
                Undo.RecordObject(go, "Batch Set Tag");
                go.tag = item.tag;
                return new { target = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), success = true, tag = go.tag };
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchSetTagItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string tag { get; set; }
        }

        public static object GameObjectSetParentBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetParentItem>(items, item =>
            {
                var (cName, cInstanceId, cPath, cEntityId) = ResolveChildLocator(
                    item.childName, item.childInstanceId, item.childPath, item.childEntityId,
                    item.name, item.instanceId, item.path, item.entityId);
                var targetLabel = cName ?? cPath ?? cEntityId;

                var (child, childError) = GameObjectFinder.FindOrError(cName, cInstanceId, cPath, entityId: cEntityId);
                if (childError != null) return new { error = "Child object not found", target = targetLabel };

                GameObject parentGo = null;
                Transform parent = null;
                if (!string.IsNullOrEmpty(item.parentEntityId) || !string.IsNullOrEmpty(item.parentName) || item.parentInstanceId != 0 || !string.IsNullOrEmpty(item.parentPath))
                {
                    var (foundParentGo, parentError) = GameObjectFinder.FindOrError(item.parentName, item.parentInstanceId, item.parentPath, entityId: item.parentEntityId);
                    if (parentError != null)
                        return new { error = $"Parent not found: {item.parentName ?? item.parentPath ?? item.parentEntityId}", target = targetLabel };
                    parentGo = foundParentGo;
                    parent = parentGo.transform;
                }

                if (TryBlockedByPrefabStructure(child, parentGo, out var prefabError))
                    return prefabError;

                WorkflowManager.SnapshotObject(child.transform);
                Undo.SetTransformParent(child.transform, parent, "Batch Set Parent");

                if (!ReferenceEquals(child.transform.parent, parent))
                    return ReparentRefusedError(child, parent);

                GameObjectFinder.InvalidateCache();
                var t = child.transform;
                return new
                {
                    target = child.name,
                    entityId = UnityObjectIdUtility.GetEntityId(child),
                    success = true,
                    parent = t.parent != null ? t.parent.name : "(root)",
                    parentPath = t.parent != null ? GameObjectFinder.GetPath(t.parent.gameObject) : null,
                    newPath = GameObjectFinder.GetPath(child),
                    position = new { x = t.position.x, y = t.position.y, z = t.position.z },
                    localPosition = new { x = t.localPosition.x, y = t.localPosition.y, z = t.localPosition.z },
                };
            }, item => item.childName ?? item.childPath ?? item.childEntityId ?? item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchSetParentItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string childName { get; set; }
            public string childEntityId { get; set; }
            public int childInstanceId { get; set; }
            public string childPath { get; set; }
            public string parentName { get; set; }
            public string parentEntityId { get; set; }
            public int parentInstanceId { get; set; }
            public string parentPath { get; set; }
        }
    }
}

// Producer:Betsy
