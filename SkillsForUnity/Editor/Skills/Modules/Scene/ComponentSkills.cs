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
    public static partial class ComponentSkills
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
    }
}

// Producer:Betsy
