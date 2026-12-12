using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    public static partial class ComponentSkills
    {
        #region Reference Resolution

        /// <summary>
        /// Resolves an in-scene Unity object reference by entityId, path, or name, supporting Transform, GameObject, and components.
        /// </summary>
        private static object ResolveReference(Type targetType, string referencePath, string referenceName, string referenceEntityId = null)
        {
            if (UnityObjectIdUtility.IsGivenEntityId(referenceEntityId) &&
                UnityObjectIdUtility.EntityIdToObject(referenceEntityId) is Component named && targetType.IsInstanceOfType(named))
                return named;

            GameObject targetGo = GameObjectFinder.Find(name: referenceName, path: referencePath, entityId: referenceEntityId);
            if (targetGo == null)
                return null;

            if (targetType == typeof(Transform))
                return targetGo.transform;
            if (targetType == typeof(GameObject))
                return targetGo;
            if (typeof(Component).IsAssignableFrom(targetType))
                return targetGo.GetComponent(targetType);

            return null;
        }

        /// <summary>
        /// Resolves a project asset reference by asset path, supporting any UnityEngine.Object:
        /// ScriptableObject, Prefab (GameObject), Material, Texture, AudioClip, etc.
        /// </summary>
        private static object ResolveAssetReference(Type targetType, string assetPath)
        {
            var asset = AssetDatabase.LoadAssetAtPath(assetPath, targetType);
            if (asset != null) return asset;

            asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null && targetType.IsAssignableFrom(asset.GetType()))
                return asset;

            return null;
        }

        #endregion

        #region Helpers

        private static string FormatValue(object val)
        {
            if (val == null) return "null";
            if (val is Vector2 v2) return SkillParamUtil.FormatVector2(v2);
            if (val is Vector3 v3) return SkillParamUtil.FormatVector3(v3);
            if (val is Vector4 v4) return SkillParamUtil.FormatVector4(v4);
            if (val is Quaternion q) return SkillParamUtil.FormatVector3(q.eulerAngles);
            if (val is Color c) return SkillParamUtil.FormatColor(c);
            if (val is UnityEngine.Object obj) return obj.name;
            return SkillParamUtil.FormatScalarR(val);
        }

        /// <summary>
        /// Looks up a property or field by name (with caching): exact match first, then case-insensitive fallback.
        /// </summary>
        internal static (PropertyInfo prop, FieldInfo field) FindMember(Type type, string memberName)
        {
            var cacheKey = $"{type.FullName}:{memberName}";
            if (_memberCache.TryGetValue(cacheKey, out var cached))
                return cached;

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var prop = type.GetProperty(memberName, flags);
            var field = type.GetField(memberName, flags);

            if (prop == null && field == null)
            {
                prop = type.GetProperties(flags)
                    .FirstOrDefault(p => p.Name.Equals(memberName, StringComparison.OrdinalIgnoreCase));
                field = type.GetFields(flags)
                    .FirstOrDefault(f => f.Name.Equals(memberName, StringComparison.OrdinalIgnoreCase));
            }

            var result = (prop, field);
            if (_memberCache.Count > 500) _memberCache.Clear();
            _memberCache[cacheKey] = result;
            return result;
        }

        private static string[] GetAvailableProperties(Type type)
        {
            var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanWrite)
                .Select(p => $"{p.Name} ({p.PropertyType.Name})")
                .Take(20);
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Select(f => $"{f.Name} ({f.FieldType.Name})")
                .Take(20);
            return props.Concat(fields).ToArray();
        }

        private static Dictionary<string, object> GetComponentPropertiesSummary(Component c)
        {
            var result = new Dictionary<string, object>();

            if (c is Transform t)
            {
                result["position"] = FormatValue(t.position);
                result["rotation"] = FormatValue(t.rotation);
                result["scale"] = FormatValue(t.localScale);
            }
            else if (c is RectTransform rt)
            {
                result["anchoredPosition"] = FormatValue(rt.anchoredPosition);
                result["sizeDelta"] = FormatValue(rt.sizeDelta);
            }
            else if (c is Camera cam)
            {
                result["fieldOfView"] = cam.fieldOfView;
                result["orthographic"] = cam.orthographic;
            }

            return result;
        }

        private static (string name, int instanceId, string path, string entityId) ResolveSourceLocator(
            string sourceName, int sourceInstanceId, string sourcePath, string sourceEntityId,
            string fallbackName, int fallbackInstanceId, string fallbackPath, string fallbackEntityId)
        {
            bool hasSource = !string.IsNullOrEmpty(sourceEntityId) || sourceInstanceId != 0 ||
                             !string.IsNullOrEmpty(sourcePath) || !string.IsNullOrEmpty(sourceName);
            return hasSource
                ? (sourceName, sourceInstanceId, sourcePath, sourceEntityId)
                : (fallbackName, fallbackInstanceId, fallbackPath, fallbackEntityId);
        }

        #endregion

        public static object ComponentCopy(string sourceName = null, int sourceInstanceId = 0, string sourcePath = null, string targetName = null, int targetInstanceId = 0, string targetPath = null, string componentType = null, string sourceEntityId = null, string targetEntityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object err) return err;
            var (srcGo, srcErr) = GameObjectFinder.FindOrError(name: sourceName, instanceId: sourceInstanceId, path: sourcePath, entityId: sourceEntityId);
            if (srcErr != null) return srcErr;
            var (dstGo, dstErr) = GameObjectFinder.FindOrError(name: targetName, instanceId: targetInstanceId, path: targetPath, entityId: targetEntityId);
            if (dstErr != null) return dstErr;

            var type = FindComponentType(componentType);
            if (type == null) return new { error = $"Component type not found: {componentType}" };

            var srcComp = srcGo.GetComponent(type);
            if (srcComp == null) return new { error = $"No {componentType} on {srcGo.name}" };

            var before = new HashSet<Component>(dstGo.GetComponents(type));
            WorkflowManager.SnapshotObject(dstGo);
            Undo.RegisterCompleteObjectUndo(dstGo, "Copy Component");

            UnityEditorInternal.ComponentUtility.CopyComponent(srcComp);
            bool pasted = UnityEditorInternal.ComponentUtility.PasteComponentAsNew(dstGo);

            var copied = dstGo.GetComponents(type).FirstOrDefault(c => !before.Contains(c));
            if (copied != null)
            {
                Undo.RegisterCreatedObjectUndo(copied, "Copy Component");
                WorkflowManager.SnapshotObject(copied, SnapshotType.Created);
                EditorUtility.SetDirty(copied);
            }

            return new { success = true, source = srcGo.name, target = dstGo.name, componentType = type.Name, pasted = pasted && copied != null };
        }

        public static object ComponentCopyExact(string sourceName = null, int sourceInstanceId = 0, string sourcePath = null, string targetName = null, int targetInstanceId = 0, string targetPath = null, string componentType = null, string sourceEntityId = null, string targetEntityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object err) return err;
            var (srcGo, srcErr) = GameObjectFinder.FindOrError(name: sourceName, instanceId: sourceInstanceId, path: sourcePath, entityId: sourceEntityId);
            if (srcErr != null) return srcErr;
            var (dstGo, dstErr) = GameObjectFinder.FindOrError(name: targetName, instanceId: targetInstanceId, path: targetPath, entityId: targetEntityId);
            if (dstErr != null) return dstErr;

            var type = FindComponentType(componentType);
            if (type == null) return new { error = $"Component type not found: {componentType}" };

            var srcComp = srcGo.GetComponent(type);
            if (srcComp == null) return new { error = $"No {componentType} on {srcGo.name}" };

            var before = new HashSet<Component>(dstGo.GetComponents(type).OfType<Component>());

            WorkflowManager.SnapshotObject(dstGo);
            Undo.RegisterCompleteObjectUndo(dstGo, "Copy Component Exact");

            UnityEditorInternal.ComponentUtility.CopyComponent(srcComp);
            if (!UnityEditorInternal.ComponentUtility.PasteComponentAsNew(dstGo))
                return new { error = $"Failed to paste component as new: {componentType}" };

            var copied = dstGo.GetComponents(type).OfType<Component>().FirstOrDefault(c => !before.Contains(c));
            if (copied == null)
                return new { error = $"Could not locate copied component after paste: {componentType}" };

            Undo.RegisterCreatedObjectUndo(copied, "Copy Component Exact");
            WorkflowManager.SnapshotObject(copied, SnapshotType.Created);
            EditorUtility.SetDirty(copied);

            var mismatches = SerializedPropertySkillUtility.CompareSerializedProperties(srcComp, copied);
            if (mismatches.Count > 0)
            {
                return new
                {
                    success = false,
                    source = srcGo.name,
                    target = dstGo.name,
                    componentType,
                    verified = false,
                    mismatchCount = mismatches.Count,
                    mismatches = mismatches.ToArray()
                };
            }

            return new
            {
                success = true,
                source = srcGo.name,
                target = dstGo.name,
                componentType,
                copiedComponentIndex = Array.IndexOf(dstGo.GetComponents(type), copied),
                verified = true,
                mismatchCount = 0
            };
        }

        public static object ComponentCopyBatch(string items)
        {
            return BatchExecutor.Execute<BatchCopyComponentItem>(items, item =>
            {
                var (sName, sInstanceId, sPath, sEntityId) = ResolveSourceLocator(
                    item.sourceName, item.sourceInstanceId, item.sourcePath, item.sourceEntityId,
                    item.name, item.instanceId, item.path, item.entityId);
                return item.exact
                    ? ComponentCopyExact(sName, sInstanceId, sPath, item.targetName, item.targetInstanceId, item.targetPath, item.componentType, sEntityId, item.targetEntityId)
                    : ComponentCopy(sName, sInstanceId, sPath, item.targetName, item.targetInstanceId, item.targetPath, item.componentType, sEntityId, item.targetEntityId);
            }, item => (item.sourceName ?? item.sourcePath ?? item.sourceEntityId ?? item.name ?? "") + "->" + (item.targetName ?? item.targetPath ?? item.targetEntityId ?? ""), atomic: true);
        }

        private class BatchCopyComponentItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string sourceName { get; set; }
            public string sourceEntityId { get; set; }
            public int sourceInstanceId { get; set; }
            public string sourcePath { get; set; }
            public string targetName { get; set; }
            public string targetEntityId { get; set; }
            public int targetInstanceId { get; set; }
            public string targetPath { get; set; }
            public string componentType { get; set; }
            public bool exact { get; set; }
        }

        public static object ComponentSetEnabled(string name = null, int instanceId = 0, string path = null, string componentType = null, bool enabled = true, string entityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object err) return err;
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var type = FindComponentType(componentType);
            if (type == null) return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null) return new { error = $"No {componentType} on {go.name}" };

            if (!(comp is Behaviour) && !(comp is Renderer) && !(comp is Collider))
                return new { error = $"{componentType} does not have an enabled property" };

            WorkflowManager.SnapshotObject(comp);
            Undo.RecordObject(comp, "Set Component Enabled");
            bool storedEnabled;
            if (comp is Behaviour behaviour) { behaviour.enabled = enabled; storedEnabled = behaviour.enabled; }
            else if (comp is Renderer renderer) { renderer.enabled = enabled; storedEnabled = renderer.enabled; }
            else { var collider = (Collider)comp; collider.enabled = enabled; storedEnabled = collider.enabled; }

            var response = new Dictionary<string, object>
            {
                ["success"] = true,
                ["gameObject"] = go.name,
                ["componentType"] = type.Name,
                ["enabled"] = storedEnabled,
            };
            // A Behaviour on an inactive GameObject stays switched off whatever its own flag says.
            if (comp is Behaviour activeCheck)
                response["isActiveAndEnabled"] = activeCheck.isActiveAndEnabled;
            return response;
        }

        public static object ComponentSetEnabledBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetEnabledItem>(items, item =>
            {
                var result = ComponentSetEnabled(item.name, item.instanceId, item.path, item.componentType, item.enabled, item.entityId);
                if (SkillResultHelper.TryGetError(result, out var errMsg))
                    return new { error = errMsg, target = item.name ?? item.path ?? item.entityId };
                if (result is Dictionary<string, object> dict && !dict.ContainsKey("target") &&
                    dict.TryGetValue("gameObject", out var goName))
                    dict["target"] = goName;
                return result;
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchSetEnabledItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
            public bool enabled { get; set; } = true;
        }
    }
}

// Producer:Betsy
