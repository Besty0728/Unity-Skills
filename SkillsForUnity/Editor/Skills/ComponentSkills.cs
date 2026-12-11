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
    /// <summary>
    /// Unified Component skill (<c>component</c>): add, remove, list, inspect/read, set (reflection or
    /// SerializedProperty), copy (standard or exact verified), toggle enabled, discover methods, and invoke
    /// methods (single or <c>items</c> batch). Supports locating targets by entityId, legacy instanceId, path, or name.
    /// </summary>
    public static class ComponentSkills
    {
        // Also used by BatchSkills' set_property preview, which resolves members and values through the same helpers.
        internal const string PropertyValueNote = "Parsed per member type: vectors '1,2,3' or {\"x\":1,...}; Color 'r,g,b[,a]' (0-1), #RRGGBB or a name; enums by name; Quaternion 'x,y,z' = Euler degrees or 'x,y,z,w'; Rect 'x,y,w,h'; Bounds 'cx,cy,cz,sx,sy,sz' (center, size); LayerMask a layer name or integer bit mask; bool true/false/1/0/yes/no/on/off; AnimationCurve preset (linear, easeIn, easeOut, easeInOut, constant) or JSON {keys:[...]}. Omitted or 'null' = type default.";
        internal const string PropertyNameNote = "C# property/field name, exact then case-insensitive. On get, selects one member; includePrivate enables non-public members. On set, serialized m_* or nested paths auto-route to SerializedProperty (or use serialized=true / propertyPath).";
        internal const string AssetReferenceNote = "Project asset path for an object-reference member (Material, Prefab, ScriptableObject...); takes precedence over referencePath/referenceName and value.";
        private const string BatchItemsNote = "JSON array of per-action item objects. add/remove/set/copy/set_enabled run as all-or-nothing atomic batches; get_methods runs read-only per item; invoke starts non-atomic async jobs.";

        private static readonly string[] ValidActions =
        {
            "add", "remove", "list", "get", "set", "copy", "set_enabled", "get_methods", "invoke"
        };

        private static readonly Dictionary<string, Type> _typeCache = new Dictionary<string, Type>();

        // Property / field lookup cache, avoids repeated reflection.
        // Note: not thread-safe — only ever accessed on the Unity main thread
        // (guaranteed by SkillsHttpServer's producer-consumer model).
        private static readonly Dictionary<string, (PropertyInfo prop, FieldInfo field)> _memberCache =
            new Dictionary<string, (PropertyInfo, FieldInfo)>();

        // Extra namespaces searched when looking up a component type by simple class name (covers common third-party plugins).
        private static readonly string[] ExtendedNamespaces = new[]
        {
            // Unity built-in
            "UnityEngine.",
            "UnityEngine.UI.",
            "UnityEngine.Rendering.",
            "UnityEngine.Rendering.Universal.",
            "UnityEngine.Rendering.HighDefinition.",
            "UnityEngine.Animations.",
            "UnityEngine.Playables.",
            "UnityEngine.AI.",
            "UnityEngine.Audio.",
            "UnityEngine.Video.",
            "UnityEngine.VFX.",
            "UnityEngine.Tilemaps.",
            "UnityEngine.U2D.",
            // Cinemachine (namespace differs between its two major versions)
            "Cinemachine.",
            "Unity.Cinemachine.",
            // TextMeshPro
            "TMPro.",
            // Input System
            "UnityEngine.InputSystem.",
            // XR
            "UnityEngine.XR.",
            "UnityEngine.XR.Interaction.Toolkit.",
            // Common third-party
            "DG.Tweening.",
            "Rewired.",
        };

        [UnitySkill("component",
            "Manage components on a GameObject via action (add, remove, list, get, set, copy, set_enabled, get_methods, invoke). Locates targets by entityId > instanceId > path > name. Write actions accept an items JSON array for batching.",
            Category = SkillCategory.Component,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Execute,
            Tags = new[] { "component", "property", "serialized", "inspector", "behaviour", "method", "invoke", "batch" },
            Outputs = new[] { "gameObject", "component", "fullTypeName" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("add",
            "Attach a component to a GameObject (supports atomic items batch; works with Cinemachine, TextMeshPro, custom scripts).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "componentType", "items" },
            RequiredParams = new[] { "componentType" },
            RequiresInput = new[] { "gameObject", "component" },
            Outputs = new[] { "gameObject", "entityId", "instanceId", "component", "fullTypeName" })]
        [SkillAction("remove",
            "Remove a component from a GameObject (NeverInSemi; blocks if required by another component; supports atomic items batch).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "high",
            Params = new[] { "componentType", "componentIndex", "items" },
            RequiredParams = new[] { "componentType" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "removed", "remainingOfType" })]
        [SkillAction("list",
            "List all components on a GameObject with types, enabled state, and optional key property summaries.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "includeProperties" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "entityId", "instanceId", "path", "componentCount", "components" })]
        [SkillAction("get",
            "Read component members. With componentType, use propertyName for one C# member or propertyPath for one Inspector entry. Add includeChildren:true to expand that Inspector entry. Omit selectors for a member list, or omit componentType to list components. Batch up to 50 reads at /skills/batch.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "componentType", "propertyName", "propertyPath", "serialized", "includePrivate", "includeChildren", "limit", "includeHidden", "includeProperties" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "component", "fullTypeName", "properties" })]
        [SkillAction("set",
            "Set a component property/field or Inspector SerializedProperty (auto-detects serialized paths or use serialized=true / propertyPath; supports scene/asset references, read-back, and atomic items batch).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "componentType", "propertyName", "propertyPath", "value", "serialized", "referencePath", "referenceName", "referenceInstanceId", "referenceEntityId", "assetPath", "objectType", "items" },
            RequiredParams = new[] { "componentType" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "component", "valueSet" })]
        [SkillAction("copy",
            "Copy a component from source to target GameObject (set exact=true to verify every serialized Inspector field matches after paste; supports atomic items batch).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "sourceName", "sourceInstanceId", "sourcePath", "sourceEntityId", "targetName", "targetInstanceId", "targetPath", "targetEntityId", "componentType", "exact", "items" },
            RequiredParams = new[] { "componentType" },
            Outputs = new[] { "source", "target", "componentType" })]
        [SkillAction("set_enabled",
            "Enable or disable a Behaviour, Renderer, or Collider component (supports atomic items batch).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "componentType", "enabled", "items" },
            RequiredParams = new[] { "componentType" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "componentType", "enabled" })]
        [SkillAction("get_methods",
            "Discover public/private/protected method signatures and exact parameterTypes for component or static C# calls (supports items batch). Pass the exact methodName to list its overloads. Omit methodName to list methods.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "componentType", "isStatic", "includePrivate", "methodName", "assembly", "items" },
            RequiredParams = new[] { "componentType" },
            Outputs = new[] { "componentType", "methods" })]
        [SkillAction("invoke",
            "Invoke a component or static C# method as an async job. Poll GET /jobs/{jobId} for resultData.returnValue (Unity objects expose entityId), refOut, and logWindow. Items batch is non-atomic.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            RiskLevel = "high", MutatesScene = true, MutatesAssets = true, MayEnterPlayMode = true, MayTriggerReload = true,
            SupportsDryRun = true, SupportsBatchItems = true,
            Params = new[] { "componentType", "methodName", "componentIndex", "isStatic", "parameterTypes", "genericTypeArguments", "arguments", "executionMode", "timeoutSeconds", "assembly", "items" },
            RequiredParams = new[] { "componentType", "methodName" },
            Outputs = new[] { "jobId", "kind", "waitUrl" })]
        public static object Component(
            [SkillParam("Action: add, remove, list, get, set, copy, set_enabled, get_methods, or invoke.")]
            string action,
            // Shared target locators
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            // Component type & index
            [SkillParam("Type name, simple or namespace-qualified (Rigidbody, BoxCollider, TMPro.TextMeshProUGUI, your script class); case-insensitive.")]
            string componentType = null,
            int componentIndex = 0,
            // list / get params
            bool includeProperties = false,
            [SkillParam("On get without a selector, list Inspector data. On set, use SerializedProperty; serialized paths are also auto-detected.")]
            bool serialized = false,
            [SkillParam("Include non-public members (defaults to false on get, true on get_methods).")]
            bool? includePrivate = null,
            [SkillParam("Include descendants of propertyPath (default false) or nested entries throughout a serialized listing without a selector (default true).")]
            bool? includeChildren = null,
            [SkillParam("Max entries in a serialized read, counting the selected entry and any descendants.")]
            int limit = 200,
            [SkillParam(SerializedPropertySkillUtility.IncludeHiddenNote)]
            bool includeHidden = false,
            // get / set selectors
            [SkillParam(PropertyNameNote)] string propertyName = null,
            [SkillParam("Inspector SerializedProperty path, e.g. m_Mass or m_Materials.Array.data[0]. On get, selects one entry or its subtree with includeChildren:true. Respects includeHidden. A bare name also tries m_<Name>, _<name>, and m_<name>.")]
            string propertyPath = null,
            // set params
            [SkillParam(PropertyValueNote)] string value = null,
            [SkillParam("Hierarchy path of a scene object for a GameObject/Transform/Component reference; overrides value.")]
            string referencePath = null,
            [SkillParam("Scene object name for a reference member; used when referencePath is omitted or misses.")]
            string referenceName = null,
            int referenceInstanceId = 0,
            [SkillParam("entityId of the scene object (or of the exact component) for a reference member; outranks referencePath and referenceName.")]
            string referenceEntityId = null,
            [SkillParam(AssetReferenceNote)] string assetPath = null,
            [SkillParam("Type bound for serialized object references: a scene reference is the GameObject unless this names a component (Transform, Rigidbody...); for assetPath an asset type (Material...).")]
            string objectType = null,
            // copy params
            string sourceName = null, int sourceInstanceId = 0, string sourcePath = null, string sourceEntityId = null,
            string targetName = null, int targetInstanceId = 0, string targetPath = null, string targetEntityId = null,
            [SkillParam("When true on copy, verify every serialized Inspector field matches after pasting (returns verified and mismatchCount).")]
            bool exact = false,
            // set_enabled param
            bool enabled = true,
            // get_methods / invoke params
            bool isStatic = false,
            string methodName = null,
            string assembly = null,
            [SkillParam("Exact CLR parameter type JSON array string; required for overloaded methods (include '&' for ref/out).")]
            string parameterTypes = null,
            [SkillParam("JSON array string of CLR type names closing a generic method.")]
            string genericTypeArguments = null,
            [SkillParam("Positional JSON array or JSON array string. For a UnityEngine.Object argument use an object such as {\"referencePath\":\"Root/Target\"} for a scene object or component, or {\"assetPath\":\"Assets/Target.asset\"} for an asset. Also accepts referenceEntityId, referenceInstanceId, or referenceName.")]
            string arguments = null,
            [SkillParam("'play' (default) or 'edit', lowercase, and it must equal the Editor's current state: 'play' only while in Play Mode, 'edit' only while stopped.")]
            string executionMode = "play",
            int timeoutSeconds = 30,
            // Batch payload
            [SkillParam(BatchItemsNote)]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            bool hasItems = !string.IsNullOrEmpty(items);
            switch (action.Trim().ToLowerInvariant())
            {
                case "add":
                    return hasItems
                        ? ComponentAddBatch(items)
                        : ComponentAdd(name, instanceId, path, componentType, entityId);

                case "remove":
                    return hasItems
                        ? ComponentRemoveBatch(items)
                        : ComponentRemove(name, instanceId, path, componentType, componentIndex, entityId);

                case "list":
                    return ComponentList(name, instanceId, path, includeProperties, entityId);

                case "get":
                    if (propertyName != null && propertyPath != null)
                        return JObject.Parse(SkillErrorResponse.Build(SkillErrorCode.SemanticInvalid,
                            "Pass one of propertyName or propertyPath.", retryStrategy: SkillErrorResponse.RetryFixAndRetry));
                    if (string.IsNullOrEmpty(componentType) && propertyName == null && propertyPath == null)
                        return ComponentList(name, instanceId, path, includeProperties, entityId);
                    return propertyPath != null || (propertyName == null && serialized)
                        ? ComponentGetSerializedProperties(name, instanceId, path, componentType, includeChildren, limit, includeHidden, entityId, propertyPath)
                        : ComponentGetProperties(name, instanceId, path, componentType, includePrivate ?? false, entityId, propertyName);

                case "set":
                    return hasItems
                        ? ComponentSetBatch(items)
                        : ComponentSet(name, instanceId, path, componentType, propertyName, propertyPath, value,
                            serialized, referencePath, referenceName, referenceInstanceId, referenceEntityId,
                            assetPath, objectType, entityId);

                case "copy":
                    if (hasItems) return ComponentCopyBatch(items);
                    var (sName, sInstanceId, sPath, sEntityId) = ResolveSourceLocator(
                        sourceName, sourceInstanceId, sourcePath, sourceEntityId,
                        name, instanceId, path, entityId);
                    return exact
                        ? ComponentCopyExact(sName, sInstanceId, sPath, targetName, targetInstanceId, targetPath, componentType, sEntityId, targetEntityId)
                        : ComponentCopy(sName, sInstanceId, sPath, targetName, targetInstanceId, targetPath, componentType, sEntityId, targetEntityId);

                case "set_enabled":
                    return hasItems
                        ? ComponentSetEnabledBatch(items)
                        : ComponentSetEnabled(name, instanceId, path, componentType, enabled, entityId);

                case "get_methods":
                    return hasItems
                        ? ComponentGetMethodsBatch(items)
                        : ComponentGetMethods(componentType, isStatic, includePrivate ?? true, methodName, assembly);

                case "invoke":
                    return hasItems
                        ? ComponentInvokeMethodBatch(items)
                        : ComponentInvokeMethod(componentType, methodName, name, instanceId, path, componentIndex,
                            isStatic, parameterTypes, genericTypeArguments, arguments, executionMode, timeoutSeconds, assembly, entityId);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        // ============================================================
        // Action implementations (non-skill C# helpers)
        // ============================================================

        public static object ComponentAdd(string name = null, int instanceId = 0, string path = null,
            string componentType = null, string entityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object err) return err;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null)
                return new
                {
                    error = $"Component type not found: {componentType}",
                    hint = "Try using full type name like 'CinemachineVirtualCamera' or 'Unity.Cinemachine.CinemachineCamera'",
                    availableTypes = GetSimilarTypes(componentType)
                };

            // Component doesn't allow multiple instances — skip adding if it already exists.
            if (go.GetComponent(type) != null && !AllowMultiple(type))
                return new
                {
                    warning = $"Component {type.Name} already exists on {go.name}",
                    gameObject = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    component = type.Name,
                    fullTypeName = type.FullName,
                    alreadyPresent = true
                };

            var comp = Undo.AddComponent(go, type);

            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotCreatedComponent(comp);

            EditorUtility.SetDirty(go);

            return new
            {
                success = true,
                gameObject = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                component = type.Name,
                fullTypeName = type.FullName
            };
        }

        public static object ComponentAddBatch(string items)
        {
            return BatchExecutor.Execute<BatchAddComponentItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                if (string.IsNullOrEmpty(item.componentType))
                    return new { error = "componentType required" };

                var type = FindComponentType(item.componentType);
                if (type == null)
                    return new { error = $"Component type not found: {item.componentType}" };

                // Component doesn't allow multiple instances — skip adding if it already exists.
                if (go.GetComponent(type) != null && !AllowMultiple(type))
                    return new { target = go.name, success = true, warning = "Component already exists", component = type.Name };

                var comp = Undo.AddComponent(go, type);

                if (WorkflowManager.IsRecording)
                    WorkflowManager.SnapshotCreatedComponent(comp);

                EditorUtility.SetDirty(go);
                return new { target = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), success = true, component = type.Name, fullTypeName = type.FullName };
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchAddComponentItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
        }

        public static object ComponentRemove(string name = null, int instanceId = 0, string path = null, string componentType = null, int componentIndex = 0, string entityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object err) return err;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null)
                return new { error = $"Component type not found: {componentType}" };

            // Multiple instances of the same type may be attached; use componentIndex to specify which one to remove.
            var components = go.GetComponents(type);
            if (components.Length == 0)
                return new { error = $"Component not found on {go.name}: {componentType}" };

            if (componentIndex < 0 || componentIndex >= components.Length)
                return new { error = $"Component index {componentIndex} out of range. Found {components.Length} components of type {componentType}" };

            var comp = components[componentIndex];

            var requiredBy = FindBlockingDependents(go, new[] { comp });
            if (requiredBy.Length > 0)
                return new
                {
                    error = $"Cannot remove {componentType} - required by: {string.Join(", ", requiredBy)}",
                    hint = "Remove dependent components first",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    requiredBy
                };

            if (!WorkflowManager.DeleteSceneObject(comp))
                return new { error = $"Failed to capture and remove {componentType}" };
            EditorUtility.SetDirty(go);

            return new { success = true, gameObject = go.name, removed = type.Name, remainingOfType = go.GetComponents(type).Length };
        }

        public static object ComponentRemoveBatch(string items)
        {
            return BatchExecutor.Execute<BatchRemoveComponentItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                if (string.IsNullOrEmpty(item.componentType))
                    return new { error = "componentType required", target = go.name };

                var type = FindComponentType(item.componentType);
                if (type == null)
                    return new { error = $"Component type not found: {item.componentType}", target = go.name };

                var components = go.GetComponents(type);
                if (components.Length == 0)
                    return new { error = $"Component not found: {item.componentType}", target = go.name };

                if (item.componentIndex.HasValue &&
                    (item.componentIndex.Value < 0 || item.componentIndex.Value >= components.Length))
                    return new { error = $"Component index {item.componentIndex.Value} out of range. Found {components.Length} components of type {item.componentType}", target = go.name };

                var toRemove = item.componentIndex.HasValue ? new[] { components[item.componentIndex.Value] } : components;
                var requiredBy = FindBlockingDependents(go, toRemove);
                if (requiredBy.Length > 0)
                    return new
                    {
                        error = $"Cannot remove {item.componentType} - required by: {string.Join(", ", requiredBy)}",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        target = go.name,
                        requiredBy,
                        suggestedFixes = new object[]
                        {
                            new { action = "fix_param", reason = "Remove the dependent components first (an earlier item or call), then retry." }
                        }
                    };

                foreach (var c in toRemove)
                {
                    if (!WorkflowManager.DeleteSceneObject(c))
                        return new { error = $"Failed to capture and remove {item.componentType}", target = go.name };
                }

                EditorUtility.SetDirty(go);
                return new { target = go.name, success = true, removed = type.Name, count = toRemove.Length, remainingOfType = go.GetComponents(type).Length };
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchRemoveComponentItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
            public int? componentIndex { get; set; }
        }

        public static object ComponentList(string name = null, int instanceId = 0, string path = null, bool includeProperties = false, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var components = go.GetComponents<Component>()
                .Where(c => c != null)
                .Select(c =>
                {
                    var info = new Dictionary<string, object>
                    {
                        { "type", c.GetType().Name },
                        { "fullType", c.GetType().FullName },
                    };

                    // Behaviour, Renderer, and Collider/Collider2D each declare their own `enabled`.
                    // Types with no concept of `enabled` (e.g. Transform) omit the field rather than guessing.
                    if (c is Behaviour behaviour)
                        info["enabled"] = behaviour.enabled;
                    else if (c is Renderer renderer)
                        info["enabled"] = renderer.enabled;
                    else if (c is Collider collider)
                        info["enabled"] = collider.enabled;
                    else if (c is Collider2D collider2D)
                        info["enabled"] = collider2D.enabled;

                    if (includeProperties)
                    {
                        var props = GetComponentPropertiesSummary(c);
                        if (props.Any())
                            info["keyProperties"] = props;
                    }

                    return info;
                })
                .ToArray();

            return new
            {
                gameObject = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go),
                componentCount = components.Length,
                components
            };
        }

        /// <summary>
        /// Unified single-component setter routing between reflection (C# member name) and SerializedProperty
        /// (explicit <paramref name="serialized"/>, <paramref name="propertyPath"/>, or auto-detected serialized path).
        /// </summary>
        internal static object ComponentSet(
            string name = null, int instanceId = 0, string path = null,
            string componentType = null, string propertyName = null, string propertyPath = null,
            string value = null, bool serialized = false,
            string referencePath = null, string referenceName = null, int referenceInstanceId = 0, string referenceEntityId = null,
            string assetPath = null, string objectType = null, string entityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object typeErr) return typeErr;

            string effectiveSerializedPath = !string.IsNullOrEmpty(propertyPath) ? propertyPath : propertyName;
            if (string.IsNullOrEmpty(propertyName) && string.IsNullOrEmpty(propertyPath))
                return Validate.Required(null, serialized ? "propertyPath" : "propertyName");

            if (serialized || (!string.IsNullOrEmpty(propertyPath) && string.IsNullOrEmpty(propertyName)))
            {
                return ComponentSetSerializedProperty(
                    name, instanceId, path, componentType, effectiveSerializedPath, value,
                    referenceName, referenceInstanceId, referencePath, assetPath, objectType,
                    entityId: entityId, referenceEntityId: referenceEntityId);
            }

            // Auto-detect: prefer C# reflection for ordinary member names, but route cleanly to SerializedProperty
            // when objectType/referenceInstanceId is supplied or when reflection finds no member and SerializedObject does.
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null)
                return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null)
                return new { error = $"Component not found: {componentType}" };

            bool preferSerialized = !string.IsNullOrEmpty(objectType) || referenceInstanceId != 0 ||
                                    propertyName.IndexOf('.') >= 0 || propertyName.IndexOf('[') >= 0;
            if (preferSerialized)
            {
                var probeSo = new SerializedObject(comp);
                probeSo.Update();
                if (SerializedPropertySkillUtility.FindProperty(probeSo, propertyName) != null)
                {
                    return ComponentSetSerializedProperty(
                        name, instanceId, path, componentType, propertyName, value,
                        referenceName, referenceInstanceId, referencePath, assetPath, objectType,
                        entityId: entityId, referenceEntityId: referenceEntityId);
                }
            }

            var (prop, field) = FindMember(type, propertyName);
            if (prop != null || field != null)
            {
                return ComponentSetProperty(
                    name, instanceId, path, componentType, propertyName, value,
                    referencePath, referenceName, assetPath, entityId, referenceEntityId);
            }

            // Reflection missed: auto-detect whether propertyName resolves as a SerializedProperty (e.g. m_Mass).
            var autoSo = new SerializedObject(comp);
            autoSo.Update();
            if (SerializedPropertySkillUtility.FindProperty(autoSo, propertyName) != null)
            {
                return ComponentSetSerializedProperty(
                    name, instanceId, path, componentType, propertyName, value,
                    referenceName, referenceInstanceId, referencePath, assetPath, objectType,
                    entityId: entityId, referenceEntityId: referenceEntityId);
            }

            return new
            {
                error = $"Property/field not found: {propertyName}",
                availableProperties = GetAvailableProperties(type)
            };
        }

        internal static object ComponentSetBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetComponentItem>(items, item =>
            {
                if (Validate.Required(item.componentType, "componentType") is object typeErr) return typeErr;

                bool explicitSerialized = item.serialized == true ||
                    (!string.IsNullOrEmpty(item.propertyPath) && string.IsNullOrEmpty(item.propertyName));
                if (string.IsNullOrEmpty(item.propertyName) && string.IsNullOrEmpty(item.propertyPath))
                    return Validate.Required(null, explicitSerialized ? "propertyPath" : "propertyName");

                string valStr = FormatBatchValue(item.value);
                var result = ComponentSet(
                    item.name, item.instanceId, item.path,
                    item.componentType, item.propertyName, item.propertyPath, valStr,
                    item.serialized == true,
                    item.referencePath, item.referenceName, item.referenceInstanceId, item.referenceEntityId,
                    item.assetPath, item.objectType, item.entityId);

                if (SkillResultHelper.TryGetError(result, out var errMsg))
                {
                    var target = item.name ?? item.path ?? item.entityId;
                    if (SkillResultHelper.TryGetMemberValue(result, "errorCode", out var errCode) && errCode != null)
                        return new { error = errMsg, errorCode = errCode, target };
                    return new { error = errMsg, target };
                }

                // Preserve `target` in batch item responses for parity with legacy batch results.
                if (result is Dictionary<string, object> dict && !dict.ContainsKey("target") &&
                    dict.TryGetValue("gameObject", out var goName))
                {
                    dict["target"] = goName;
                }
                return result;
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private static string FormatBatchValue(object value)
        {
            if (value == null) return null;
            if (value is JToken token)
                return token.Type == JTokenType.String ? token.Value<string>() : token.ToString(Formatting.None);
            return SkillParamUtil.FormatScalarR(value);
        }

        private class BatchSetComponentItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
            public string propertyName { get; set; }
            public string propertyPath { get; set; }
            public bool? serialized { get; set; }
            public object value { get; set; }
            public string referencePath { get; set; }
            public string referenceName { get; set; }
            public int referenceInstanceId { get; set; }
            public string referenceEntityId { get; set; }
            public string assetPath { get; set; }
            public string objectType { get; set; }
        }

        public static object ComponentSetProperty(
            string name = null, int instanceId = 0, string path = null,
            string componentType = null, string propertyName = null, string value = null,
            string referencePath = null, string referenceName = null,
            string assetPath = null, string entityId = null, string referenceEntityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object typeErr) return typeErr;
            if (Validate.Required(propertyName, "propertyName") is object propErr) return propErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null)
                return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null)
                return new { error = $"Component not found: {componentType}" };

            var (prop, field) = FindMember(type, propertyName);

            if (prop == null && field == null)
                return new
                {
                    error = $"Property/field not found: {propertyName}",
                    availableProperties = GetAvailableProperties(type)
                };

            WorkflowManager.SnapshotObject(comp);
            Undo.RecordObject(comp, "Set Property");

            try
            {
                var targetType = prop?.PropertyType ?? field.FieldType;
                object converted;

                // Project asset reference (ScriptableObject, Prefab, Material, Texture, etc.).
                if (!string.IsNullOrEmpty(assetPath))
                {
                    converted = ResolveAssetReference(targetType, assetPath);
                    if (converted == null)
                        return new { error = $"Asset not found or type mismatch: '{assetPath}' (expected {targetType.Name})" };
                }
                // In-scene reference (Transform / GameObject / Component).
                else if (!string.IsNullOrEmpty(referencePath) || !string.IsNullOrEmpty(referenceName) || UnityObjectIdUtility.IsGivenEntityId(referenceEntityId))
                {
                    converted = ResolveReference(targetType, referencePath, referenceName, referenceEntityId);
                    if (converted == null)
                        return new { error = $"Could not resolve reference for {propertyName}. Target: path='{referencePath}', name='{referenceName}', entityId='{referenceEntityId}'" };
                }
                else
                {
                    converted = ConvertValue(value, targetType);
                }

                bool viaProperty = prop != null && prop.CanWrite;
                if (viaProperty)
                    prop.SetValue(comp, converted);
                else if (field != null)
                    field.SetValue(comp, converted);
                else
                    return new { error = $"Property {propertyName} is read-only" };

                EditorUtility.SetDirty(comp);

                var stored = ReadStoredValue(comp, viaProperty ? prop : null, viaProperty ? null : field, converted);
                var response = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["gameObject"] = go.name,
                    ["component"] = type.Name,
                    ["property"] = viaProperty ? prop.Name : field.Name,
                    ["valueSet"] = stored.valueSet,
                };
                if (stored.valueRequested != null)
                    response["valueRequested"] = stored.valueRequested;
                if (!stored.readBack)
                    response["readBack"] = false;
                response["valueType"] = targetType.Name;
                response["fullTypeName"] = type.FullName;
                return response;
            }
            catch (PropertyValueException ex)
            {
                // This is "the value was rejected", not "the skill is broken": declare an explicit error code
                // so the router sends back "fix the value and retry" instead of SKILL_ERROR + abort.
                return new
                {
                    error = ex.Message,
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "value",
                };
            }
            catch (Exception ex)
            {
                return new { error = ex.Message };
            }
        }

        public static object ComponentSetPropertyBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetPropertyItem>(items, item =>
            {
                if (Validate.Required(item.componentType, "componentType") is object typeErr) return typeErr;
                if (Validate.Required(item.propertyName, "propertyName") is object propErr) return propErr;

                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var type = FindComponentType(item.componentType);
                if (type == null)
                    return new { error = $"Component type not found: {item.componentType}" };

                var comp = go.GetComponent(type);
                if (comp == null)
                    return new { error = $"Component not found: {item.componentType}", target = go.name };

                var (prop, field) = FindMember(type, item.propertyName);

                if (prop == null && field == null)
                    return new { error = $"Property/field not found: {item.propertyName}" };

                WorkflowManager.SnapshotObject(comp);
                Undo.RecordObject(comp, "Batch Set Property");

                var targetType = prop?.PropertyType ?? field.FieldType;
                object converted;

                if (!string.IsNullOrEmpty(item.assetPath))
                {
                    converted = ResolveAssetReference(targetType, item.assetPath);
                    if (converted == null)
                        return new { error = $"Asset not found or type mismatch: '{item.assetPath}' (expected {targetType.Name})" };
                }
                else if (!string.IsNullOrEmpty(item.referencePath) || !string.IsNullOrEmpty(item.referenceName) || UnityObjectIdUtility.IsGivenEntityId(item.referenceEntityId))
                {
                    converted = ResolveReference(targetType, item.referencePath, item.referenceName, item.referenceEntityId);
                    if (converted == null)
                        return new { error = $"Reference resolution failed for {item.propertyName}" };
                }
                else
                {
                    converted = ConvertValue(FormatBatchValue(item.value), targetType);
                }

                bool viaProperty = prop != null && prop.CanWrite;
                if (viaProperty)
                    prop.SetValue(comp, converted);
                else if (field != null)
                    field.SetValue(comp, converted);
                else
                    return new { error = $"Property {item.propertyName} is read-only" };

                EditorUtility.SetDirty(comp);

                var stored = ReadStoredValue(comp, viaProperty ? prop : null, viaProperty ? null : field, converted);
                var itemResult = new Dictionary<string, object>
                {
                    ["target"] = go.name,
                    ["success"] = true,
                    ["property"] = viaProperty ? prop.Name : field.Name,
                    ["valueSet"] = stored.valueSet,
                };
                if (stored.valueRequested != null)
                    itemResult["valueRequested"] = stored.valueRequested;
                if (!stored.readBack)
                    itemResult["readBack"] = false;
                itemResult["valueType"] = targetType.Name;
                itemResult["component"] = type.Name;
                return itemResult;
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        public static object ComponentGetSerializedProperties(
            string name = null, int instanceId = 0, string path = null,
            string componentType = null, bool includeChildren = true,
            int limit = 200, bool includeHidden = false, string entityId = null) =>
            ComponentGetSerializedProperties(name, instanceId, path, componentType, includeChildren, limit, includeHidden, entityId, null);

        private static object ComponentGetSerializedProperties(string name, int instanceId, string path, string componentType,
            bool? includeChildren, int limit, bool includeHidden, string entityId, string propertyPath)
        {
            if (Validate.Required(componentType, "componentType") is object reqErr) return reqErr;
            if (propertyPath != null && Validate.Required(propertyPath.Trim(), "propertyPath") is object selectorErr) return selectorErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null) return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null) return new { error = $"Component not found: {componentType}" };

            var properties = propertyPath == null
                ? SerializedPropertySkillUtility.ListProperties(comp, includeChildren ?? true, limit, includeHidden)
                : SerializedPropertySkillUtility.ReadProperties(comp, propertyPath, includeChildren == true, limit, includeHidden);
            if (properties == null)
            {
                int arrayIndex = propertyPath.LastIndexOf(".Array.data[", StringComparison.Ordinal);
                string hint = arrayIndex >= 0
                    ? $"Read {propertyPath.Substring(0, arrayIndex)}.Array.size and check the element index and path."
                    : "Get the Inspector paths with serialized:true and no propertyPath.";
                if (!includeHidden)
                    hint += " Set includeHidden:true to read a hidden Inspector field.";
                return MissingReadMember($"Serialized property not found: {propertyPath}", hint);
            }

            return new
            {
                success = true,
                gameObject = go.name,
                component = componentType,
                fullTypeName = type.FullName,
                properties
            };
        }

        public static object ComponentSetSerializedProperty(
            string name = null, int instanceId = 0, string path = null,
            string componentType = null, string propertyPath = null, string value = null,
            string referenceName = null, int referenceInstanceId = 0, string referencePath = null,
            string assetPath = null, string objectType = null, string entityId = null, string referenceEntityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object reqErr1) return reqErr1;
            if (Validate.Required(propertyPath, "propertyPath") is object reqErr2) return reqErr2;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null) return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null) return new { error = $"Component not found: {componentType}" };

            var serializedObject = new SerializedObject(comp);
            serializedObject.Update();
            var property = SerializedPropertySkillUtility.FindProperty(serializedObject, propertyPath);
            if (property == null)
            {
                return new
                {
                    error = $"Serialized property not found: {propertyPath}",
                    availableProperties = SerializedPropertySkillUtility.ListProperties(comp, true, 60)
                };
            }

            // Only the SerializedObject copy changes here, so a rejected value leaves the component and its history untouched.
            if (!SerializedPropertySkillUtility.TrySetProperty(
                    property, value, referenceName, referenceInstanceId, referencePath, assetPath, objectType, out var setError, out var setWarning,
                    referenceEntityId))
            {
                return new { error = setError };
            }

            WorkflowManager.SnapshotObject(comp);
            Undo.RecordObject(comp, "Set Serialized Property");
            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(comp);

            // Re-read after applying: OnValidate and native setters may adjust what was written.
            serializedObject.Update();
            var stored = SerializedPropertySkillUtility.FindProperty(serializedObject, property.propertyPath) ?? property;

            var response = new Dictionary<string, object>
            {
                ["success"] = true,
                ["gameObject"] = go.name,
                ["component"] = componentType,
                ["propertyPath"] = property.propertyPath,
                ["valueSet"] = SerializedPropertySkillUtility.DescribeValue(stored)
            };
            if (setWarning != null)
                response["warnings"] = new[] { setWarning };
            return response;
        }

        public static object ComponentSetSerializedPropertyBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetSerializedPropertyItem>(items, item =>
            {
                var result = ComponentSetSerializedProperty(
                    item.name, item.instanceId, item.path,
                    item.componentType, item.propertyPath, item.value,
                    item.referenceName, item.referenceInstanceId, item.referencePath,
                    item.assetPath, item.objectType, entityId: item.entityId, referenceEntityId: item.referenceEntityId);
                if (SkillResultHelper.TryGetError(result, out var error))
                    return new { error = error, target = item.name ?? item.path ?? item.entityId };
                return result;
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchSetPropertyItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
            public string propertyName { get; set; }
            public object value { get; set; }
            public string referencePath { get; set; }
            public string referenceName { get; set; }
            public string referenceEntityId { get; set; }
            public string assetPath { get; set; }
        }

        private class BatchSetSerializedPropertyItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
            public string propertyPath { get; set; }
            public string value { get; set; }
            public string referenceName { get; set; }
            public string referenceEntityId { get; set; }
            public int referenceInstanceId { get; set; }
            public string referencePath { get; set; }
            public string assetPath { get; set; }
            public string objectType { get; set; }
        }

        public static object ComponentGetMethods(string componentType, bool isStatic = false, bool includePrivate = true, string methodName = null, string assembly = null)
        {
            return ComponentInvocationService.GetMethods(componentType, isStatic, includePrivate, methodName, assembly);
        }

        public static object ComponentGetMethodsBatch(string items)
        {
            return BatchExecutor.Execute<MethodDiscoveryItem>(items, item => ComponentGetMethods(item.componentType, item.isStatic, item.includePrivate, item.methodName, item.assembly), item => item.componentType);
        }

        private sealed class MethodDiscoveryItem
        {
            public string componentType, methodName, assembly;
            public bool isStatic;
            public bool includePrivate = true;
        }

        public static object ComponentInvokeMethod(string componentType, string methodName, string name = null, int instanceId = 0,
            string path = null, int componentIndex = 0, bool isStatic = false, string parameterTypes = null,
            string genericTypeArguments = null, string arguments = null,
            string executionMode = "play", int timeoutSeconds = 30, string assembly = null, string entityId = null)
        {
            return ComponentInvocationService.Start(new ComponentInvocationService.Request
            {
                componentType = componentType,
                methodName = methodName,
                name = name,
                instanceId = instanceId,
                path = path,
                entityId = entityId,
                componentIndex = componentIndex,
                isStatic = isStatic,
                parameterTypes = parameterTypes,
                genericTypeArguments = genericTypeArguments,
                arguments = arguments,
                executionMode = executionMode,
                timeoutSeconds = timeoutSeconds,
                assembly = assembly
            });
        }

        public static object ComponentInvokeMethodBatch(string items)
        {
            return BatchExecutor.Execute<ComponentInvocationService.Request>(items, ComponentInvocationService.Start, item => item.componentType + "." + item.methodName, atomic: false);
        }

        public static object ComponentGetProperties(string name = null, int instanceId = 0, string path = null,
            string componentType = null, bool includePrivate = false, string entityId = null) =>
            ComponentGetProperties(name, instanceId, path, componentType, includePrivate, entityId, null);

        private static object ComponentGetProperties(string name, int instanceId, string path, string componentType,
            bool includePrivate, string entityId, string propertyName)
        {
            if (Validate.Required(componentType, "componentType") is object err) return err;
            if (propertyName != null && Validate.Required(propertyName.Trim(), "propertyName") is object selectorErr) return selectorErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null)
                return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null)
                return new { error = $"Component not found: {componentType}" };

            var bindingFlags = BindingFlags.Public | BindingFlags.Instance;
            if (includePrivate)
                bindingFlags |= BindingFlags.NonPublic;

            var properties = type.GetProperties(bindingFlags).Where(p => p.CanRead && !p.GetIndexParameters().Any());
            IEnumerable<FieldInfo> fields = type.GetFields(bindingFlags);
            if (propertyName != null)
            {
                var members = properties.Cast<MemberInfo>().Concat(fields);
                var selected = members.FirstOrDefault(m => m.Name == propertyName) ??
                    members.FirstOrDefault(m => m.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase));
                if (selected == null)
                {
                    string hint = includePrivate
                        ? "Check the C# member name or use propertyPath for an Inspector field."
                        : "propertyName reads public C# members. Use propertyPath for an Inspector field, including private [SerializeField] fields, or includePrivate:true for non-public C# members.";
                    return MissingReadMember($"Property/field not found: {propertyName}", hint);
                }
                properties = selected is PropertyInfo property ? new[] { property } : Array.Empty<PropertyInfo>();
                fields = selected is FieldInfo field ? new[] { field } : Array.Empty<FieldInfo>();
            }

            var props = properties
                .Select(p =>
                {
                    try
                    {
                        var val = ReadPropertyValueSafely(comp, p);
                        return new
                        {
                            name = p.Name,
                            type = p.PropertyType.Name,
                            fullType = p.PropertyType.FullName,
                            value = FormatValue(val),
                            canWrite = p.CanWrite
                        };
                    }
                    catch { return new { name = p.Name, type = p.PropertyType.Name, fullType = p.PropertyType.FullName, value = "(error reading)", canWrite = p.CanWrite }; }
                })
                .ToArray();

            var fieldValues = fields
                .Select(f =>
                {
                    try
                    {
                        var val = f.GetValue(comp);
                        return new
                        {
                            name = f.Name,
                            type = f.FieldType.Name,
                            fullType = f.FieldType.FullName,
                            value = FormatValue(val),
                            isSerializable = f.IsPublic || f.GetCustomAttribute<SerializeField>() != null
                        };
                    }
                    catch { return new { name = f.Name, type = f.FieldType.Name, fullType = f.FieldType.FullName, value = "(error reading)", isSerializable = false }; }
                })
                .ToArray();

            return new
            {
                gameObject = go.name,
                component = componentType,
                fullTypeName = type.FullName,
                properties = props,
                fields = fieldValues
            };
        }

        private static JObject MissingReadMember(string message, string hint)
        {
            return JObject.Parse(SkillErrorResponse.Build(SkillErrorCode.SemanticInvalid, message, "component",
                suggestedFixes: new[] { new SuggestedFix { action = "fix_param", skill = "component", reason = hint } },
                relatedSkills: new[] { "component" }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));
        }

        private static object ReadPropertyValueSafely(Component comp, PropertyInfo property)
        {
            // These getters instantiate a private copy in edit mode (and leak it), so read the shared asset instead.
            if (comp is Renderer renderer)
            {
                if (property.Name == "material")
                    return renderer.sharedMaterial;
                if (property.Name == "materials")
                    return renderer.sharedMaterials;
            }
            else if (comp is MeshFilter meshFilter && property.Name == "mesh")
                return meshFilter.sharedMesh;
            else if (comp is Collider collider && property.Name == "material")
                return collider.sharedMaterial;

            return property.GetValue(comp);
        }

        /// <summary>
        /// Reads back the member just written — setters clamp, normalise or wrap what they are given (spotAngle clamps,
        /// localEulerAngles wraps into [0,360)), so echoing the request could report a value the component never stored.
        /// valueRequested is non-null only when the two differ; readBack is false for a write-only member, whose valueSet
        /// then falls back to the converted request.
        /// </summary>
        private static (string valueSet, string valueRequested, bool readBack) ReadStoredValue(Component comp, PropertyInfo prop, FieldInfo field, object requested)
        {
            var requestedText = FormatValue(requested);
            try
            {
                object stored;
                if (prop != null && prop.CanRead)
                    stored = ReadPropertyValueSafely(comp, prop);
                else if (field != null)
                    stored = field.GetValue(comp);
                else
                    return (requestedText, null, false);

                var storedText = FormatValue(stored);
                return (storedText, string.Equals(storedText, requestedText, StringComparison.Ordinal) ? null : requestedText, true);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Read-back of {comp.GetType().Name}.{prop?.Name ?? field?.Name} failed: {ex.Message}");
                return (requestedText, null, false);
            }
        }

        #region Type Finding (Enhanced for Third-Party)

        /// <summary>
        /// Searches broadly across namespaces for a component type, so it can hit common plugins like Cinemachine and TextMeshPro.
        /// </summary>
        public static Type FindComponentType(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            if (_typeCache.TryGetValue(name, out var cached))
                return cached;

            Type result = null;

            // 1. First try it as-is as a fully-qualified name.
            result = Type.GetType(name);
            if (result != null && typeof(Component).IsAssignableFrom(result))
            {
                CacheType(name, result);
                return result;
            }

            // 2. Extract the simple class name.
            var simpleName = name.Contains(".") ? name.Substring(name.LastIndexOf('.') + 1) : name;

            // 3. Try prefixing common namespaces.
            foreach (var ns in ExtendedNamespaces)
            {
                result = TryGetTypeFromAssemblies(ns + simpleName);
                if (result != null && typeof(Component).IsAssignableFrom(result))
                {
                    CacheType(name, result);
                    return result;
                }
            }

            // 4. Fallback: scan all loaded assemblies by simple name (slowest, but broadest coverage).
            result = SkillsCommon.GetAllLoadedTypes()
                .FirstOrDefault(t =>
                    (t.Name.Equals(simpleName, StringComparison.OrdinalIgnoreCase) ||
                     t.FullName == name) &&
                    typeof(Component).IsAssignableFrom(t));

            if (result != null)
                CacheType(name, result);

            return result;
        }

        private static void CacheType(string name, Type type)
        {
            if (_typeCache.Count > 5000) _typeCache.Clear();
            _typeCache[name] = type;
        }

        private static Type TryGetTypeFromAssemblies(string fullName)
        {
            // Only search these common assemblies, to avoid a full scan.
            var assemblyNames = new[]
            {
                "UnityEngine",
                "UnityEngine.UI",
                "UnityEngine.CoreModule",
                "Unity.TextMeshPro",
                "Unity.Cinemachine",
                "Cinemachine",
                "Unity.InputSystem",
                "Unity.RenderPipelines.Universal.Runtime",
                "Unity.RenderPipelines.HighDefinition.Runtime"
            };

            foreach (var asmName in assemblyNames)
            {
                try
                {
                    var type = Type.GetType($"{fullName}, {asmName}");
                    if (type != null) return type;
                }
                catch { /* Type not in this assembly — expected during package detection */ }
            }
            return null;
        }

        internal static string[] GetSimilarTypes(string searchTerm)
        {
            var simpleName = searchTerm.Contains(".") ? searchTerm.Substring(searchTerm.LastIndexOf('.') + 1) : searchTerm;

            return SkillsCommon.GetAllLoadedTypes()
                .Where(t => typeof(Component).IsAssignableFrom(t) &&
                           t.Name.IndexOf(simpleName, StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(10)
                .Select(t => t.FullName)
                .ToArray();
        }

        /// <summary>
        /// SEMANTIC_INVALID for a component type name no loaded Component matches, in the shape gameobject:find uses
        /// for its component filter. A dotted parameter (queryJson.componentType) is a key inside a JSON argument, so
        /// its closest type goes into the reason rather than args.
        /// </summary>
        internal static object UnknownComponentTypeError(string componentType, string parameter)
        {
            var similarTypes = GetSimilarTypes(componentType);
            var fixes = new List<object>();
            if (similarTypes.Length > 0)
            {
                if (parameter.Contains("."))
                    fixes.Add(new { action = "fix_param", reason = $"Closest loaded component type: '{similarTypes[0]}'." });
                else
                    fixes.Add(new { action = "fix_param", args = new Dictionary<string, object> { [parameter] = similarTypes[0] }, reason = "Closest loaded component type." });
            }
            fixes.Add(new { action = "fix_param", skill = "script", args = new { action = "analyze" }, reason = "A script class can only be used as a filter after it compiles." });

            return new
            {
                error = $"Invalid value '{componentType}' for parameter '{parameter}': no loaded Component type has that name.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                parameter,
                similarTypes,
                suggestedFixes = fixes.ToArray()
            };
        }

        private static bool AllowMultiple(Type type)
        {
            try { return type.GetCustomAttributes(typeof(DisallowMultipleComponent), true).Length == 0; }
            catch { return true; }
        }

        /// <summary>
        /// Components on <paramref name="go"/> whose RequireComponent would be left unmet by removing
        /// <paramref name="toRemove"/>: a requirement is met by any remaining component assignable to it, so removing
        /// one of two BoxColliders is allowed, and a requirement on a base type (Collider) counts every subclass.
        /// <paramref name="alreadyRemoved"/> are treated as gone (earlier items of the same batch).
        /// </summary>
        internal static string[] FindBlockingDependents(GameObject go, IReadOnlyCollection<Component> toRemove,
            IEnumerable<Component> alreadyRemoved = null)
        {
            if (go == null || toRemove == null || toRemove.Count == 0)
                return new string[0];

            var removing = new HashSet<Component>(toRemove.Where(c => c != null));
            var gone = alreadyRemoved != null ? new HashSet<Component>(alreadyRemoved.Where(c => c != null)) : new HashSet<Component>();
            var remaining = go.GetComponents<Component>()
                .Where(c => c != null && !removing.Contains(c) && !gone.Contains(c))
                .ToArray();

            var blockers = new List<string>();
            foreach (var dependent in remaining)
            {
                RequireComponent[] requirements;
                try
                {
                    requirements = dependent.GetType().GetCustomAttributes(typeof(RequireComponent), true).OfType<RequireComponent>().ToArray();
                }
                catch
                {
                    continue;
                }

                foreach (var requirement in requirements)
                {
                    foreach (var required in new[] { requirement.m_Type0, requirement.m_Type1, requirement.m_Type2 })
                    {
                        if (required == null ||
                            !removing.Any(c => required.IsAssignableFrom(c.GetType())) ||
                            remaining.Any(c => required.IsAssignableFrom(c.GetType())))
                            continue;
                        blockers.Add(dependent.GetType().Name);
                    }
                }
            }
            return blockers.Distinct().ToArray();
        }

        #endregion

        #region Value Conversion (Enhanced)

        /// <summary>
        /// Converts a string value to the target type, covering primitive types, common Unity structs, enums, and AnimationCurve.
        /// </summary>
        internal static object ConvertValue(string value, Type targetType)
        {
            if (value == null || value.Equals("null", StringComparison.OrdinalIgnoreCase))
                return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;

            if (targetType == typeof(string)) return value;
            if (targetType == typeof(int)) return int.Parse(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(float)) return float.Parse(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(double)) return double.Parse(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(bool)) return ParseBool(value);
            if (targetType == typeof(long)) return long.Parse(value, CultureInfo.InvariantCulture);

            if (targetType == typeof(Vector2)) return ParseVector2(value);
            if (targetType == typeof(Vector3)) return ParseVector3(value);
            if (targetType == typeof(Vector4)) return ParseVector4(value);
            if (targetType == typeof(Vector2Int)) return ParseVector2Int(value);
            if (targetType == typeof(Vector3Int)) return ParseVector3Int(value);

            if (targetType == typeof(Quaternion)) return ParseQuaternion(value);
            if (targetType == typeof(Color)) return ParseColor(value);
            if (targetType == typeof(Color32)) return ParseColor32(value);
            if (targetType == typeof(Rect)) return ParseRect(value);
            if (targetType == typeof(Bounds)) return ParseBounds(value);
            if (targetType == typeof(LayerMask)) return ParseLayerMask(value);

            if (targetType.IsEnum)
                return Enum.Parse(targetType, value, true);

            if (targetType == typeof(AnimationCurve))
                return ParseAnimationCurve(value);

            return Convert.ChangeType(value, targetType);
        }

        private static bool ParseBool(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return false;
            if (SkillParamUtil.TryParseBoolText(value, out var parsed))
                return parsed;
            throw new PropertyValueException($"Invalid value '{value}' for a Boolean member. Valid values: true, false, 1, 0, yes, no, on, off.");
        }

        private static Vector2 ParseVector2(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                var json = ParseJsonObjectFloats(value, new[] { "x", "y" }, new float[] { 0, 0 }, requiredKeyCount: 2);
                return new Vector2(json[0], json[1]);
            }
            var parts = ParseFloatArray(value, 2);
            return new Vector2(parts[0], parts[1]);
        }

        private static Vector3 ParseVector3(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                var json = ParseJsonObjectFloats(value, new[] { "x", "y", "z" }, new float[] { 0, 0, 0 }, requiredKeyCount: 3);
                return new Vector3(json[0], json[1], json[2]);
            }
            var parts = ParseFloatArray(value, 3);
            return new Vector3(parts[0], parts[1], parts[2]);
        }

        private static Vector4 ParseVector4(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                var json = ParseJsonObjectFloats(value, new[] { "x", "y", "z", "w" }, new float[] { 0, 0, 0, 0 }, requiredKeyCount: 4);
                return new Vector4(json[0], json[1], json[2], json[3]);
            }
            var parts = ParseFloatArray(value, 4);
            return new Vector4(parts[0], parts[1], parts[2], parts[3]);
        }

        private static Vector2Int ParseVector2Int(string value)
        {
            var parts = ParseIntArray(value, 2);
            return new Vector2Int(parts[0], parts[1]);
        }

        private static Vector3Int ParseVector3Int(string value)
        {
            var parts = ParseIntArray(value, 3);
            return new Vector3Int(parts[0], parts[1], parts[2]);
        }

        private static Quaternion ParseQuaternion(string value)
        {
            var parts = ParseFloatArray(value, -1);
            if (parts.Length == 3)
                return Quaternion.Euler(parts[0], parts[1], parts[2]);
            if (parts.Length == 4)
                return new Quaternion(parts[0], parts[1], parts[2], parts[3]);
            throw new ArgumentException("Quaternion requires 3 (euler) or 4 (xyzw) values");
        }

        private static Color ParseColor(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                var json = ParseJsonObjectFloats(value, new[] { "r", "g", "b", "a" }, new float[] { 0, 0, 0, 1 }, requiredKeyCount: 3);
                return new Color(json[0], json[1], json[2], json[3]);
            }

            if (value.StartsWith("#"))
            {
                if (ColorUtility.TryParseHtmlString(value, out var color))
                    return color;
            }

            var namedColor = GetNamedColor(value);
            if (namedColor.HasValue)
                return namedColor.Value;

            var parts = ParseFloatArray(value, -1);
            if (parts.Length == 3)
                return new Color(parts[0], parts[1], parts[2], 1);
            if (parts.Length == 4)
                return new Color(parts[0], parts[1], parts[2], parts[3]);
            throw new ArgumentException("Color requires 3-4 float values (0-1) or hex string (#RRGGBB)");
        }

        private static Color32 ParseColor32(string value)
        {
            var color = ParseColor(value);
            return color;
        }

        private static Color? GetNamedColor(string name)
        {
            switch (name.ToLower().Trim())
            {
                case "red": return Color.red;
                case "green": return Color.green;
                case "blue": return Color.blue;
                case "white": return Color.white;
                case "black": return Color.black;
                case "yellow": return Color.yellow;
                case "cyan": return Color.cyan;
                case "magenta": return Color.magenta;
                case "gray": case "grey": return Color.gray;
                case "clear": return Color.clear;
                default: return null;
            }
        }

        private static Rect ParseRect(string value)
        {
            var parts = ParseFloatArray(value, 4);
            return new Rect(parts[0], parts[1], parts[2], parts[3]);
        }

        private static Bounds ParseBounds(string value)
        {
            var parts = ParseFloatArray(value, 6);
            return new Bounds(
                new Vector3(parts[0], parts[1], parts[2]),
                new Vector3(parts[3], parts[4], parts[5]));
        }

        private static LayerMask ParseLayerMask(string value)
        {
            int layer = LayerMask.NameToLayer(value);
            if (layer != -1)
                return 1 << layer;
            if (int.TryParse(value, out var mask))
                return mask;
            throw new ArgumentException($"Invalid layer: {value}");
        }

        private static AnimationCurve ParseAnimationCurve(string value)
        {
            if (SkillParamUtil.LooksLikeJsonObject(value))
            {
                if (!SerializedPropertySkillUtility.TryParseAnimationCurveJson(value, out var curve, out var error))
                    throw new PropertyValueException($"Invalid value '{value}' for an AnimationCurve member: {error}");
                return curve;
            }

            switch (value.Trim().ToLowerInvariant())
            {
                case "linear": return AnimationCurve.Linear(0, 0, 1, 1);
                case "easein": return new AnimationCurve(new Keyframe(0, 0, 0, 0), new Keyframe(1, 1, 2, 0));
                case "easeout": return new AnimationCurve(new Keyframe(0, 0, 0, 2), new Keyframe(1, 1, 0, 0));
                case "easeinout": return AnimationCurve.EaseInOut(0, 0, 1, 1);
                case "constant": return AnimationCurve.Constant(0, 1, 1);
                default:
                    throw new PropertyValueException($"Invalid value '{value}' for an AnimationCurve member. Valid values: linear, easeIn, easeOut, easeInOut, constant, or a JSON curve {{\"keys\":[{{\"time\":0,\"value\":0}},...]}}.");
            }
        }

        private sealed class PropertyValueException : Exception
        {
            public PropertyValueException(string message) : base(message) { }
        }

        private static float[] ParseJsonObjectFloats(string value, string[] keys, float[] defaults, int requiredKeyCount)
        {
            JObject obj;
            try
            {
                obj = JObject.Parse(value);
            }
            catch (JsonException ex)
            {
                throw new PropertyValueException(
                    $"Invalid JSON object '{value}': {ex.Message}. Expected {{{string.Join(", ", keys.Select(k => $"\"{k}\": <number>"))}}}.");
            }

            var result = (float[])defaults.Clone();
            var supplied = new bool[keys.Length];

            foreach (var property in obj.Properties())
            {
                int index = Array.FindIndex(keys,
                    k => string.Equals(k, property.Name, StringComparison.OrdinalIgnoreCase));
                if (index < 0)
                    throw new PropertyValueException(
                        $"Invalid key '{property.Name}'. Expected only: {string.Join(", ", keys)}.");

                if (property.Value == null || property.Value.Type == JTokenType.Null)
                    continue;

                try
                {
                    result[index] = property.Value.Value<float>();
                }
                catch (Exception ex)
                {
                    throw new PropertyValueException(
                        $"Invalid value for key '{property.Name}': " +
                        $"{property.Value.ToString(Formatting.None)} is not a number ({ex.Message}).");
                }
                supplied[index] = true;
            }

            var missing = new List<string>();
            for (int i = 0; i < requiredKeyCount && i < keys.Length; i++)
            {
                if (!supplied[i]) missing.Add(keys[i]);
            }

            if (missing.Count > 0)
            {
                var required = string.Join(", ", keys.Take(requiredKeyCount));
                var optional = requiredKeyCount < keys.Length
                    ? $" Optional: {string.Join(", ", keys.Skip(requiredKeyCount))}."
                    : string.Empty;
                throw new PropertyValueException(
                    $"Invalid value '{value}': missing required key(s) {string.Join(", ", missing)}. " +
                    $"All of these are required: {required}.{optional}");
            }

            return result;
        }

        private static float[] ParseFloatArray(string value, int expectedCount)
        {
            value = value.Trim('(', ')', '[', ']', '{', '}');
            var parts = value.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);

            if (expectedCount > 0 && parts.Length != expectedCount)
                throw new ArgumentException($"Expected {expectedCount} values, got {parts.Length}");

            return parts.Select(p => float.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
        }

        private static int[] ParseIntArray(string value, int expectedCount)
        {
            value = value.Trim('(', ')', '[', ']', '{', '}');
            var parts = value.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);

            if (expectedCount > 0 && parts.Length != expectedCount)
                throw new ArgumentException($"Expected {expectedCount} values, got {parts.Length}");

            return parts.Select(p => int.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToArray();
        }

        #endregion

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
