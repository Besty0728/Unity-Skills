using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnitySkills.Internal
{
    internal static partial class PrefabAssetEditor
    {
        private static Receipt Apply(GameObject root, string op, JObject args)
        {
            var target = Resolve(root, args.Value<string>("gameObjectPath"), allowBareName: op == "set_serialized_property");
            var receipt = new Receipt { Op = op, Target = target, OriginalPath = PathOf(root, target) };
            var typeName = args.Value<string>("componentType");
            var index = Integer(args, "componentIndex");

            switch (op)
            {
                case "add_component":
                {
                    var type = ConcreteComponentType(typeName);
                    if (typeof(Transform).IsAssignableFrom(type)) throw new EditFailure("Transform cannot be added or replaced");
                    var old = target.GetComponents(type);
                    for (var constrained = type; constrained != null && typeof(Component).IsAssignableFrom(constrained); constrained = constrained.BaseType)
                        if (constrained.IsDefined(typeof(DisallowMultipleComponent), false) && target.GetComponent(constrained) != null)
                            throw new EditFailure($"Component disallows multiple instances: {typeName}");
                    var component = target.AddComponent(type);
                    if (component == null || old.Contains(component)) throw new EditFailure($"Unity refused to add component: {typeName}");
                    receipt.Component = component;
                    receipt.MatchType = component.GetType();
                    break;
                }
                case "remove_component":
                {
                    var component = FindComponent(target, typeName, index);
                    if (component is Transform) throw new EditFailure("Transform cannot be removed");
                    var dependents = ComponentSkills.FindBlockingDependents(target, new[] { component });
                    if (dependents.Length > 0) throw new EditFailure($"Component is required by: {string.Join(", ", dependents)}");
                    var concreteType = component.GetType();
                    Object.DestroyImmediate(component);
                    if (component != null) throw new EditFailure($"Unity refused to remove component: {typeName}");
                    receipt.RemovedComponent = true;
                    receipt.MatchType = concreteType;
                    break;
                }
                case "set_component_enabled":
                {
                    RequireField(args, "enabled");
                    var component = FindComponent(target, typeName, index);
                    var so = new SerializedObject(component);
                    var prop = so.FindProperty("m_Enabled");
                    if (prop == null || prop.propertyType != SerializedPropertyType.Boolean)
                        throw new EditFailure($"Component cannot be enabled/disabled: {typeName}");
                    prop.boolValue = Boolean(args, "enabled");
                    so.ApplyModifiedPropertiesWithoutUndo();
                    receipt.Component = component;
                    receipt.MatchType = component.GetType();
                    receipt.Property = "m_Enabled";
                    break;
                }
                case "set_serialized_property":
                    SetProperty(root, receipt, args);
                    break;
                case "create_gameobject":
                {
                    var parent = Resolve(root, args.Value<string>("parentPath"));
                    var name = Required(args, "name");
                    UniqueName(parent.transform, name);
                    var created = new GameObject(name, Boolean(args, "rectTransform") ? typeof(RectTransform) : typeof(Transform));
                    created.transform.SetParent(parent.transform, false);
                    receipt.Target = created;
                    break;
                }
                case "delete_gameobject":
                    EditableStructure(root, target);
                    Object.DestroyImmediate(target);
                    receipt.Deleted = true;
                    break;
                case "duplicate_gameobject":
                {
                    if (target == root) throw new EditFailure("Cannot duplicate the prefab root");
                    var name = args.Value<string>("newName") ?? target.name + "_Copy";
                    UniqueName(target.transform.parent, name);
                    var duplicate = Object.Instantiate(target, target.transform.parent, false);
                    duplicate.name = name;
                    RestoreNestedConnections(target, duplicate);
                    receipt.Target = duplicate;
                    break;
                }
                case "rename_gameobject":
                {
                    var name = Required(args, "newName");
                    ValidName(name);
                    if (target != root) UniqueName(target.transform.parent, name, target.transform);
                    target.name = name;
                    break;
                }
                case "set_transform":
                    SetTransform(target.transform, args);
                    break;
                case "set_parent":
                {
                    EditableStructure(root, target);
                    var parent = Resolve(root, args.Value<string>("parentPath"));
                    if (parent == target || parent.transform.IsChildOf(target.transform))
                        throw new EditFailure("Reparent would create a hierarchy cycle");
                    UniqueName(parent.transform, target.name, target.transform);
                    target.transform.SetParent(parent.transform, Boolean(args, "worldPositionStays"));
                    break;
                }
                case "set_active":
                    RequireField(args, "active");
                    target.SetActive(Boolean(args, "active"));
                    break;
                case "set_sibling_index":
                    RequireField(args, "index");
                    if (target == root) throw new EditFailure("The prefab root has no editable sibling index");
                    EditableStructure(root, target);
                    target.transform.SetSiblingIndex(Integer(args, "index"));
                    break;
                default:
                    throw new EditFailure($"Unknown op: {op}", SkillErrorCode.SemanticInvalid);
            }

            if (receipt.Target != null && PrefabUtility.IsPartOfPrefabInstance(receipt.Target))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(receipt.Target);
                PrefabUtility.RecordPrefabInstancePropertyModifications(receipt.Target.transform);
                if (receipt.Component != null) PrefabUtility.RecordPrefabInstancePropertyModifications(receipt.Component);
            }
            return receipt;
        }

        private static void RestoreNestedConnections(GameObject original, GameObject duplicate)
        {
            var originals = original.GetComponentsInChildren<Transform>(true);
            var copies = duplicate.GetComponentsInChildren<Transform>(true);
            var copyByOriginal = new Dictionary<GameObject, GameObject>();
            for (var i = 0; i < originals.Length; i++) copyByOriginal[originals[i].gameObject] = copies[i].gameObject;

            foreach (var node in originals)
            {
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(node.gameObject)) continue;
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(node.gameObject));
                var copy = copyByOriginal[node.gameObject];
                if (copy == null || source == null) throw new EditFailure("Cannot preserve a missing nested prefab connection");
                if (PrefabUtility.GetCorrespondingObjectFromSource(copy) == source) continue;
                var removed = PrefabUtility.GetRemovedComponents(node.gameObject);
                PrefabUtility.ConvertToPrefabInstance(copy, source, new ConvertToPrefabInstanceSettings
                {
                    objectMatchMode = ObjectMatchMode.ByHierarchy,
                    changeRootNameToAssetName = false,
                    componentsNotMatchedBecomesOverride = true,
                    gameObjectsNotMatchedBecomesOverride = true,
                    recordPropertyOverridesOfMatches = true,
                    logInfo = false
                }, InteractionMode.AutomatedAction);
                foreach (var removal in removed)
                {
                    if (!copyByOriginal.TryGetValue(removal.containingInstanceGameObject, out var containingCopy) || containingCopy == null)
                        throw new EditFailure("Cannot preserve a removed component override during duplication");
                    foreach (var component in containingCopy.GetComponents<Component>())
                        if (component != null && PrefabUtility.GetCorrespondingObjectFromSource(component) == removal.assetComponent)
                            Object.DestroyImmediate(component);
                }
                if (PrefabUtility.GetCorrespondingObjectFromSource(copy) != source)
                    throw new EditFailure("Unity refused to preserve the nested prefab connection");
            }
        }

        private static void SetProperty(GameObject root, Receipt receipt, JObject args)
        {
            var typeName = Required(args, "componentType");
            var component = FindComponent(receipt.Target, typeName, Integer(args, "componentIndex"));
            var property = PrepareProperty(root, component, args, out var so, out var requestedReference,
                out var requested, out var warning);
            var isReference = property.propertyType == SerializedPropertyType.ObjectReference;
            receipt.Requested = requested;
            receipt.Warning = warning;
            receipt.Property = property.propertyPath;
            so.ApplyModifiedPropertiesWithoutUndo();
            so.Update();
            if (isReference && so.FindProperty(receipt.Property).objectReferenceValue != requestedReference)
                throw new EditFailure("The component refused the requested reference");
            receipt.Component = component;
            receipt.MatchType = component.GetType();
        }

        private static SerializedProperty PrepareProperty(GameObject root, Component component, JObject args,
            out SerializedObject so, out Object requestedReference, out string requested, out string warning)
        {
            so = new SerializedObject(component);
            var property = SerializedPropertySkillUtility.FindProperty(so, Required(args, "propertyPath"));
            if (property == null)
                throw new EditFailure("Serialized property not found", SkillErrorCode.TargetNotFound,
                    new { properties = SerializedPropertySkillUtility.ListProperties(component, true, 60) });
            if (!property.editable || property.propertyPath == "m_Script" || property.propertyPath.StartsWith("m_GameObject", StringComparison.Ordinal) ||
                property.propertyPath.StartsWith("m_Father", StringComparison.Ordinal) || property.propertyPath.StartsWith("m_Children", StringComparison.Ordinal) ||
                property.propertyPath.StartsWith("m_Prefab", StringComparison.Ordinal) || property.propertyPath == "m_CorrespondingSourceObject")
                throw new EditFailure("Cannot write structural or script bookkeeping properties");

            var referencePath = args.Value<string>("referenceGameObjectPath");
            var assetPath = args.Value<string>("assetPath");
            var clear = Boolean(args, "clearReference");
            var sources = (referencePath != null ? 1 : 0) + (!string.IsNullOrEmpty(assetPath) ? 1 : 0) + (clear ? 1 : 0);
            if (sources > 1) throw new EditFailure("Specify only one reference source");

            requestedReference = null;
            requested = null;
            warning = null;
            var isReference = property.propertyType == SerializedPropertyType.ObjectReference;
            if (sources > 0 && !isReference) throw new EditFailure("Reference arguments require an ObjectReference property");

            if (isReference)
            {
                if (referencePath != null)
                {
                    var referenced = Resolve(root, referencePath);
                    var referenceType = args.Value<string>("referenceComponentType");
                    requestedReference = string.IsNullOrEmpty(referenceType)
                        ? (Object)referenced
                        : FindComponent(referenced, referenceType, Integer(args, "referenceComponentIndex"));
                }
                else if (!string.IsNullOrEmpty(assetPath))
                {
                    if (Validate.SafePath(assetPath, "assetPath") != null) throw new EditFailure("Invalid assetPath");
                    requestedReference = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
                    if (requestedReference == null) throw new EditFailure($"Asset not found: {assetPath}", SkillErrorCode.TargetNotFound);
                }
                else if (!clear && args.Value<string>("value") != "null")
                {
                    throw new EditFailure("Object references need assetPath, referenceGameObjectPath or clearReference:true; scene references are not supported");
                }
                property.objectReferenceValue = requestedReference;
                if (property.objectReferenceValue != requestedReference)
                    throw new EditFailure("Reference type is incompatible with the field");
            }
            else
            {
                RequireField(args, "value");
                if (!SerializedPropertySkillUtility.TrySetProperty(property, args.Value<string>("value"), null, 0, null, null, null,
                        out var error, out warning))
                    throw new EditFailure(error);
                requested = SerializedPropertySkillUtility.DescribeValue(property);
            }
            return property;
        }

        private static float Axis(JObject args, string field, float current)
        {
            var value = args[field];
            if (value == null || value.Type == JTokenType.Null) return current;
            if (value.Type != JTokenType.Float && value.Type != JTokenType.Integer)
                throw new EditFailure($"{field} must be numeric", SkillErrorCode.TypeMismatch);
            var result = value.Value<float>();
            if (float.IsNaN(result) || float.IsInfinity(result)) throw new EditFailure($"{field} must be finite");
            return result;
        }

        private static Vector3 Axes(JObject a, string prefix, Vector3 v) =>
            new Vector3(Axis(a, prefix + "X", v.x), Axis(a, prefix + "Y", v.y), Axis(a, prefix + "Z", v.z));

        private static Vector2 Axes(JObject a, string prefix, Vector2 v) =>
            new Vector2(Axis(a, prefix + "X", v.x), Axis(a, prefix + "Y", v.y));

        private static void SetTransform(Transform transform, JObject args)
        {
            transform.localPosition = Axes(args, "pos", transform.localPosition);
            transform.localEulerAngles = Axes(args, "rot", transform.localEulerAngles);
            transform.localScale = Axes(args, "scale", transform.localScale);
            if (transform is RectTransform rect)
            {
                rect.anchorMin = Axes(args, "anchorMin", rect.anchorMin);
                rect.anchorMax = Axes(args, "anchorMax", rect.anchorMax);
                rect.pivot = Axes(args, "pivot", rect.pivot);
                rect.sizeDelta = Axes(args, "sizeDelta", rect.sizeDelta);
                rect.anchoredPosition = Axes(args, "anchoredPos", rect.anchoredPosition);
            }
            else if (args.Properties().Any(p => p.Value.Type != JTokenType.Null &&
                (p.Name.StartsWith("anchor", StringComparison.Ordinal) || p.Name.StartsWith("pivot", StringComparison.Ordinal) || p.Name.StartsWith("sizeDelta", StringComparison.Ordinal))))
            {
                throw new EditFailure("RectTransform layout fields require a RectTransform");
            }
        }

        private static void PrepareReadBack(GameObject root, Receipt receipt)
        {
            var path = receipt.FinalPath = receipt.Target != null ? PathOf(root, receipt.Target) : receipt.OriginalPath;
            var gone = receipt.Target == null;
            var componentGone = receipt.Component == null;
            var index = componentGone ? -1 : Array.IndexOf(ComponentsOfType(receipt.Target, receipt.MatchType), receipt.Component);
            receipt.ReadBack = persisted =>
            {
                var result = new JObject();
                if (gone) { result["deleted"] = true; return result; }
                var target = Resolve(persisted, path);
                result.Merge(Json(DescribeNode(persisted, target)));
                if (receipt.RemovedComponent)
                {
                    result["removed"] = true;
                    result["componentType"] = receipt.MatchType.FullName;
                    result["remainingCount"] = ComponentsOfType(target, receipt.MatchType).Length;
                }
                else if (receipt.MatchType != null)
                {
                    result["componentType"] = receipt.MatchType.FullName;
                    if (componentGone) { result["removed"] = true; return result; }
                    var component = FindComponent(target, receipt.MatchType.FullName, index);
                    result["componentIndex"] = index;
                    if (receipt.Property != null)
                    {
                        var prop = new SerializedObject(component).FindProperty(receipt.Property);
                        if (prop == null) throw new EditFailure("Saved property was not found", SkillErrorCode.SkillError);
                        result["propertyPath"] = receipt.Property;
                        result["valueSet"] = DescribePropertyValue(persisted, prop);
                        if (receipt.Requested != null && result.Value<string>("valueSet") != receipt.Requested) result["valueRequested"] = receipt.Requested;
                        if (receipt.Warning != null) result["warnings"] = new JArray(receipt.Warning);
                    }
                }
                return result;
            };
        }

        private static string DescribePropertyValue(GameObject root, SerializedProperty property)
        {
            if (property.propertyType != SerializedPropertyType.ObjectReference)
                return SerializedPropertySkillUtility.DescribeValue(property);
            var value = property.objectReferenceValue;
            if (value == null) return "null";
            var go = value as GameObject ?? (value as Component)?.gameObject;
            if (go != null && (go == root || go.transform.IsChildOf(root.transform)))
                return PathOf(root, go) + (value is Component comp ? ":" + comp.GetType().FullName + "[" + IndexOfComponent(go, comp) + "]" : "");
            return AssetDatabase.GetAssetPath(value);
        }

        /// <summary>Checks one validated op against existing saved prefab asset state only (dryRun never loads contents or saves).</summary>
        internal static string PreviewOp(string prefabPath, string op, JObject args)
        {
            var root = RequireAsset(prefabPath, true);
            var target = Resolve(root, args.Value<string>("gameObjectPath"), allowBareName: op == "set_serialized_property");
            var targetPath = PathOf(root, target);

            if (op == "delete_gameobject" || op == "set_parent")
                EditableStructure(root, target);

            if (op == "set_parent")
            {
                var parent = Resolve(root, args.Value<string>("parentPath"));
                if (parent == target || parent.transform.IsChildOf(target.transform))
                    throw new EditFailure("Reparent would create a hierarchy cycle");
                UniqueName(parent.transform, target.name, target.transform);
            }
            if (op == "create_gameobject")
                UniqueName(Resolve(root, args.Value<string>("parentPath")).transform, Required(args, "name"));
            if (op == "rename_gameobject")
            {
                var name = Required(args, "newName");
                ValidName(name);
                if (target != root) UniqueName(target.transform.parent, name, target.transform);
            }
            if (op == "duplicate_gameobject")
            {
                if (target == root) throw new EditFailure("Cannot duplicate the prefab root");
                UniqueName(target.transform.parent, args.Value<string>("newName") ?? target.name + "_Copy");
            }
            if (op == "set_active")
                Boolean(args, "active");
            if (op == "set_sibling_index")
            {
                EditableStructure(root, target);
                Integer(args, "index");
            }
            if (op == "set_transform")
            {
                foreach (var field in args.Properties().Where(p => p.Name != "gameObjectPath"))
                    Axis(args, field.Name, 0);
                if (!(target.transform is RectTransform) && args.Properties().Any(p => p.Value.Type != JTokenType.Null &&
                    (p.Name.StartsWith("anchor", StringComparison.Ordinal) || p.Name.StartsWith("pivot", StringComparison.Ordinal) || p.Name.StartsWith("sizeDelta", StringComparison.Ordinal))))
                    throw new EditFailure("RectTransform layout fields require a RectTransform");
            }

            if (op != "add_component" && op != "remove_component" && op != "set_component_enabled" && op != "set_serialized_property")
                return targetPath;

            if (op == "add_component")
            {
                var type = ConcreteComponentType(Required(args, "componentType"));
                if (typeof(Transform).IsAssignableFrom(type)) throw new EditFailure("Transform cannot be added or replaced");
                for (var constrained = type; constrained != null && typeof(Component).IsAssignableFrom(constrained); constrained = constrained.BaseType)
                    if (constrained.IsDefined(typeof(DisallowMultipleComponent), false) && target.GetComponent(constrained) != null)
                        throw new EditFailure("Component disallows multiple instances");
                return targetPath;
            }

            var component = FindComponent(target, Required(args, "componentType"), Integer(args, "componentIndex"));
            if (op == "remove_component")
            {
                if (component is Transform) throw new EditFailure("Transform cannot be removed");
                var dependents = ComponentSkills.FindBlockingDependents(target, new[] { component });
                if (dependents.Length > 0) throw new EditFailure("Component is required by: " + string.Join(", ", dependents));
            }
            if (op == "set_component_enabled")
            {
                Boolean(args, "enabled");
                if (new SerializedObject(component).FindProperty("m_Enabled") == null)
                    throw new EditFailure("Component cannot be enabled/disabled");
            }
            if (op == "set_serialized_property")
            {
                // Conversion mutates only this transient SerializedObject copy; dryRun never calls ApplyModifiedProperties.
                PrepareProperty(root, component, args, out _, out _, out _, out _);
            }
            return targetPath;
        }

        private static void InitializeFields()
        {
            OperationFields["add_component"] = new[] { "componentType", "gameObjectPath" };
            OperationFields["remove_component"] = new[] { "componentType", "gameObjectPath", "componentIndex" };
            OperationFields["set_component_enabled"] = new[] { "componentType", "enabled", "gameObjectPath", "componentIndex" };
            OperationFields["set_serialized_property"] = new[] { "componentType", "propertyPath", "gameObjectPath", "componentIndex", "value", "assetPath", "referenceGameObjectPath", "referenceComponentType", "referenceComponentIndex", "clearReference" };
            OperationFields["create_gameobject"] = new[] { "name", "parentPath", "rectTransform" };
            OperationFields["delete_gameobject"] = new[] { "gameObjectPath" };
            OperationFields["duplicate_gameobject"] = new[] { "gameObjectPath", "newName" };
            OperationFields["rename_gameobject"] = new[] { "newName", "gameObjectPath" };
            OperationFields["set_transform"] = new[] { "gameObjectPath", "posX", "posY", "posZ", "rotX", "rotY", "rotZ", "scaleX", "scaleY", "scaleZ", "anchoredPosX", "anchoredPosY", "anchorMinX", "anchorMinY", "anchorMaxX", "anchorMaxY", "pivotX", "pivotY", "sizeDeltaX", "sizeDeltaY" };
            OperationFields["set_parent"] = new[] { "gameObjectPath", "parentPath", "worldPositionStays" };
            OperationFields["set_active"] = new[] { "active", "gameObjectPath" };
            OperationFields["set_sibling_index"] = new[] { "index", "gameObjectPath" };

            OperationRequiredFields["add_component"] = new[] { "componentType" };
            OperationRequiredFields["remove_component"] = new[] { "componentType" };
            OperationRequiredFields["set_component_enabled"] = new[] { "componentType", "enabled" };
            OperationRequiredFields["set_serialized_property"] = new[] { "componentType", "propertyPath" };
            OperationRequiredFields["create_gameobject"] = new[] { "name" };
            OperationRequiredFields["delete_gameobject"] = new[] { "gameObjectPath" };
            OperationRequiredFields["duplicate_gameobject"] = new[] { "gameObjectPath" };
            OperationRequiredFields["rename_gameobject"] = new[] { "newName" };
            OperationRequiredFields["set_transform"] = Array.Empty<string>();
            OperationRequiredFields["set_parent"] = new[] { "gameObjectPath" };
            OperationRequiredFields["set_active"] = new[] { "active" };
            OperationRequiredFields["set_sibling_index"] = new[] { "index", "gameObjectPath" };
        }
    }
}

// Producer:Betsy
