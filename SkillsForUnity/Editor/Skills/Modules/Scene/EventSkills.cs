using UnityEngine;
using UnityEngine.Events;
using UnityEditor;
using UnityEditor.Events;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

namespace UnitySkills
{
    /// <summary>
    /// Unified UnityEvent skill (<c>unity_event</c>): list UnityEvents and persistent listeners,
    /// add (single or <c>items</c> batch), replace, remove/clear, copy, change call state, and invoke UnityEvents.
    /// </summary>
    public static partial class EventSkills
    {
        private static readonly string[] ValidActions =
        {
            "list", "add", "set", "remove", "copy", "set_state", "invoke"
        };

        [UnitySkill("unity_event",
            "Inspect and modify persistent UnityEvent listeners via action (list, add, set, remove, copy, set_state, invoke). Locates emitter GameObjects by name/entityId/instanceId/path; listener targets by targetEntityId > targetInstanceId > targetPath > targetObjectName/targetName; Object arguments by objectArg* / objectReference*.",
            Category = SkillCategory.Event,
            Operation = SkillOperation.Query | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Execute,
            Tags = new[] { "event", "unityevent", "listener", "callback", "invoke", "batch" },
            Outputs = new[] { "success", "gameObject", "component", "eventName", "listeners", "index", "count" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path", "componentName", "eventName" },
            TracksWorkflow = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("list",
            "List UnityEvent fields on a component (when eventName is omitted) or inspect persistent listeners and count of a specific UnityEvent (when eventName is given).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            RequiresInput = new[] { "gameObject", "componentName" },
            Outputs = new[] { "success", "gameObject", "component", "eventName", "count", "events", "listenerCount", "listeners" })]
        [SkillAction("add",
            "Add one persistent listener (or multiple via items JSON array) to a UnityEvent. Supports void/int/float/string/bool/object static arguments and targetEntityId/targetInstanceId/targetPath/targetObjectName locators.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[]
            {
                "targetObjectName", "targetName", "targetComponentName", "methodName", "mode", "argType",
                "floatArg", "intArg", "stringArg", "boolArg",
                "targetInstanceId", "targetEntityId", "targetPath",
                "objectArgName", "objectArgInstanceId", "objectArgEntityId", "objectArgPath", "objectArgAssetPath", "objectArgType",
                "items"
            },
            RequiredParams = new[] { "methodName" },
            RequiresInput = new[] { "gameObject", "componentName", "eventName", "targetObjectName|targetName|targetEntityId|targetInstanceId|targetPath", "methodName" },
            Outputs = new[] { "success", "message", "index", "mode", "target", "targetType", "targetEntityId", "targetInstanceId", "targetPath", "targetAssetPath", "method", "argType", "added", "failed", "total", "results" })]
        [SkillAction("set",
            "Replace a persistent UnityEvent listener at index (supports void/int/float/string/bool/object static arguments and targetEntityId/targetInstanceId/targetPath/targetName locators).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[]
            {
                "index", "targetName", "targetObjectName", "targetInstanceId", "targetEntityId", "targetPath",
                "targetComponentName", "methodName", "mode", "argType",
                "floatArg", "intArg", "stringArg", "boolArg",
                "objectReferenceName", "objectReferenceInstanceId", "objectReferenceEntityId", "objectReferencePath", "objectAssetPath", "objectType",
                "objectArgName", "objectArgInstanceId", "objectArgEntityId", "objectArgPath", "objectArgAssetPath", "objectArgType"
            },
            RequiredParams = new[] { "componentName", "eventName", "methodName" },
            RequiresInput = new[] { "gameObject", "componentName", "eventName", "targetObjectName|targetName|targetEntityId|targetInstanceId|targetPath", "methodName" },
            Outputs = new[] { "success", "index", "target", "targetType", "targetEntityId", "targetInstanceId", "targetPath", "targetAssetPath", "method", "state", "argType" })]
        [SkillAction("remove",
            "Remove a persistent listener by index (clearAll=false) or clear all persistent listeners on the event (clearAll=true) (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "index", "clearAll" },
            RequiredParams = new[] { "componentName", "eventName" },
            RequiresInput = new[] { "gameObject", "componentName", "eventName" },
            Outputs = new[] { "success", "remainingCount", "removed" })]
        [SkillAction("copy",
            "Copy persistent listeners from one UnityEvent to another, preserving each listener's argument type, value, and call state.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[]
            {
                "sourceObject", "sourceEntityId", "sourceInstanceId", "sourcePath", "sourceComponent", "sourceEvent",
                "targetObject", "targetEntityId", "targetInstanceId", "targetPath", "targetComponent", "targetEvent"
            },
            Outputs = new[] { "success", "copied", "skipped", "failures" })]
        [SkillAction("set_state",
            "Set a persistent listener's call state (Off, RuntimeOnly, or EditorAndRuntime) at index.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "index", "state" },
            RequiredParams = new[] { "componentName", "eventName", "state" },
            RequiresInput = new[] { "gameObject", "componentName", "eventName" },
            Outputs = new[] { "success", "index", "state" })]
        [SkillAction("invoke",
            "Invoke a UnityEvent explicitly (outside Play Mode only EditorAndRuntime listeners fire).",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, RiskLevel = "medium",
            Params = new string[0],
            RequiredParams = new[] { "componentName", "eventName" },
            RequiresInput = new[] { "gameObject", "componentName", "eventName" },
            Outputs = new[] { "success", "message" })]
        public static object ManageUnityEvent(
            [SkillParam("Action: list, add, set, remove, copy, set_state, or invoke.")]
            string action,
            // Shared emitter locators
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string of the emitter GameObject (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            string componentName = null,
            string eventName = null,
            // Listener target locators (add / set / copy)
            string targetObjectName = null,
            string targetName = null,
            string targetComponentName = null,
            string methodName = null,
            string mode = "RuntimeOnly",
            [SkillParam("void, int, float, string, bool or object. object takes its argument from objectArgAssetPath (an asset) or objectArgEntityId / objectArgInstanceId / objectArgPath / objectArgName (a scene object).")]
            string argType = "void",
            float floatArg = 0,
            int intArg = 0,
            string stringArg = null,
            bool boolArg = false,
            [SkillParam("Legacy instance id of the target (always 0 on Unity 6000.4+; use targetEntityId). The first target locator given decides, in this order: targetEntityId, targetInstanceId, targetPath, targetObjectName/targetName; one that finds nothing is an error, never a fallback to the next.")]
            int targetInstanceId = 0,
            [SkillParam("Entity id of the target: a GameObject, one of its components (targetComponentName naming its type then binds that exact component) or an asset such as a ScriptableObject. unity_event (action='list') reports it.")]
            string targetEntityId = null,
            [SkillParam("Hierarchy path of the target GameObject, e.g. Canvas/Menu; tells same-name objects apart. Used when no id is given.")]
            string targetPath = null,
            // Object argument locators (add / set)
            string objectArgName = null,
            int objectArgInstanceId = 0,
            string objectArgEntityId = null,
            string objectArgPath = null,
            [SkillParam("Project path of an asset to pass as the Object argument; when given, the scene locators objectArgName / objectArgInstanceId / objectArgEntityId / objectArgPath are ignored.")]
            string objectArgAssetPath = null,
            [SkillParam("Type bound for the Object argument: a scene reference is the GameObject unless this names a component (Transform, Rigidbody...), whose own id then binds that exact component; for objectArgAssetPath an asset type (Material...).")]
            string objectArgType = null,
            // Legacy/alias Object argument locators (set)
            string objectReferenceName = null,
            int objectReferenceInstanceId = 0,
            string objectReferencePath = null,
            string objectAssetPath = null,
            string objectType = null,
            [SkillParam("Entity id of the scene object passed as the Object argument (alias of objectArgEntityId on set); used when objectAssetPath is empty, and an id that names nothing is an error.")]
            string objectReferenceEntityId = null,
            // Index / remove / set_state
            int index = 0,
            bool clearAll = false,
            string state = null,
            // Copy params
            string sourceObject = null,
            int sourceInstanceId = 0,
            string sourceEntityId = null,
            string sourcePath = null,
            string sourceComponent = null,
            string sourceEvent = null,
            string targetObject = null,
            string targetComponent = null,
            string targetEvent = null,
            // Batch items (add)
            [SkillParam("JSON array of {targetObjectName|targetName|targetEntityId|targetInstanceId|targetPath, targetComponentName?, methodName, mode? (default RuntimeOnly), argType? (default void), floatArg?, intArg?, stringArg?, boolArg?, objectArgName|objectArgEntityId|objectArgInstanceId|objectArgPath|objectArgAssetPath?, objectArgType?}, each as in unity_event:add.")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "list":
                    return string.IsNullOrEmpty(eventName)
                        ? EventListEvents(name, instanceId, path, componentName, entityId)
                        : EventGetListeners(name, instanceId, path, componentName, eventName, entityId);

                case "add":
                    if (!string.IsNullOrEmpty(items))
                        return EventAddListenerBatch(name, instanceId, path, componentName, eventName, items, entityId);
                    return EventAddListener(
                        name, instanceId, path, componentName, eventName,
                        targetObjectName ?? targetName, targetComponentName, methodName,
                        mode, argType, floatArg, intArg, stringArg, boolArg,
                        targetInstanceId, targetEntityId, targetPath,
                        objectArgName, objectArgInstanceId, objectArgEntityId, objectArgPath,
                        objectArgAssetPath, objectArgType, entityId);

                case "set":
                    return EventSetListener(
                        name, instanceId, path, componentName, eventName, index,
                        targetName ?? targetObjectName, targetInstanceId, targetPath,
                        targetComponentName, methodName, mode, argType,
                        floatArg, intArg, stringArg, boolArg,
                        objectReferenceName ?? objectArgName,
                        objectReferenceInstanceId != 0 ? objectReferenceInstanceId : objectArgInstanceId,
                        objectReferencePath ?? objectArgPath,
                        objectAssetPath ?? objectArgAssetPath,
                        objectType ?? objectArgType,
                        targetEntityId,
                        objectReferenceEntityId ?? objectArgEntityId,
                        entityId);

                case "remove":
                    return clearAll
                        ? EventClearListeners(name, instanceId, path, componentName, eventName, entityId)
                        : EventRemoveListener(name, instanceId, path, componentName, eventName, index, entityId);

                case "copy":
                {
                    bool hasSourceLoc = !string.IsNullOrEmpty(sourceObject) || sourceInstanceId != 0 ||
                                        !string.IsNullOrEmpty(sourcePath) || UnityObjectIdUtility.IsGivenEntityId(sourceEntityId);
                    return EventCopyListeners(
                        hasSourceLoc ? sourceObject : name,
                        hasSourceLoc ? sourceInstanceId : instanceId,
                        hasSourceLoc ? sourcePath : path,
                        hasSourceLoc ? sourceEntityId : entityId,
                        sourceComponent ?? componentName,
                        sourceEvent ?? eventName,
                        targetObject ?? targetName ?? targetObjectName,
                        targetInstanceId,
                        targetPath,
                        targetEntityId,
                        targetComponent ?? targetComponentName,
                        targetEvent);
                }

                case "set_state":
                    return EventSetListenerState(name, instanceId, path, componentName, eventName, index, state, entityId);

                case "invoke":
                    return EventInvoke(name, instanceId, path, componentName, eventName, entityId);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        // ============================================================
        // Action implementations (non-skill C# helpers)
        // ============================================================

        public static object EventGetListeners(string name = null, int instanceId = 0, string path = null, string componentName = null, string eventName = null, string entityId = null)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            var component = FindComponentOnGameObject(go, componentName);
            if (component == null)
                return new { error = $"Component not found: {componentName} on {go.name}" };

            var type = component.GetType();
            var field = type.GetField(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var property = type.GetProperty(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            UnityEventBase unityEvent = null;

            if (field != null)
                unityEvent = field.GetValue(component) as UnityEventBase;
            else if (property != null)
                unityEvent = property.GetValue(component) as UnityEventBase;

            if (unityEvent == null)
                return new { error = $"UnityEvent field/property '{eventName}' not found or null on {componentName}" };

            int count = unityEvent.GetPersistentEventCount();
            var listeners = new List<object>();

            for (int i = 0; i < count; i++)
            {
                var target = unityEvent.GetPersistentTarget(i);
                var methodName = unityEvent.GetPersistentMethodName(i);
                var state = unityEvent.GetPersistentListenerState(i);

                var (targetPath, targetAssetPath) = LocateTarget(target);

                listeners.Add(new
                {
                    index = i,
                    target = target != null ? target.name : "null",
                    targetType = target != null ? target.GetType().Name : "null",
                    targetEntityId = UnityObjectIdUtility.GetEntityId(target),
                    targetInstanceId = UnityObjectIdUtility.GetObjectId(target),
                    targetPath,
                    targetAssetPath,
                    method = methodName,
                    state = state.ToString()
                });
            }

            return new
            {
                success = true,
                gameObject = go.name,
                component = componentName,
                eventName = eventName,
                count,
                listenerCount = count,
                listeners
            };
        }

        public static object EventAddListener(
            string name = null, int instanceId = 0, string path = null, string componentName = null, string eventName = null,
            string targetObjectName = null, string targetComponentName = null, string methodName = null,
            string mode = "RuntimeOnly",
            string argType = "void",
            float floatArg = 0, int intArg = 0, string stringArg = null, bool boolArg = false,
            int targetInstanceId = 0,
            string targetEntityId = null,
            string targetPath = null,
            string objectArgName = null, int objectArgInstanceId = 0, string objectArgEntityId = null, string objectArgPath = null,
            string objectArgAssetPath = null,
            string objectArgType = null, string entityId = null)
        {
            // mode must be strictly parsed up front: comparing it with two string.Equals calls would
            // let an unrecognized value fall through to RuntimeOnly after the listener is already
            // added, so "EditorOnly" would silently become a runtime listener while reporting success.
            if (!SkillParamUtil.TryParseRequiredEnum<UnityEventCallState>(mode, "mode", out var callState, out var modeError))
                return modeError;
            if (Validate.Required(methodName, "methodName") is object methodErr) return methodErr;

            var (go, goErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (goErr != null) return goErr;

            var component = FindComponentOnGameObject(go, componentName);
            if (component == null) return new { error = $"Source Component not found: {componentName}" };

            // "GameObject" (or no component name) is not a component; in that case the GameObject itself is the target object.
            if (!TryResolveListenerTarget(targetObjectName, targetInstanceId, targetEntityId, targetPath, targetComponentName,
                    out var targetObj, out var targetType, out var targetError))
            {
                return targetError;
            }

            var type = component.GetType();
            var field = type.GetField(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var property = type.GetProperty(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            UnityEvent unityEvent = null;

            object rawEvent = null;
            if (field != null) rawEvent = field.GetValue(component);
            else if (property != null) rawEvent = property.GetValue(component);

            if (rawEvent == null)
                return new { error = $"UnityEvent '{eventName}' not found on {componentName}" };

            unityEvent = rawEvent as UnityEvent;
            if (unityEvent == null)
                return new { error = $"Field '{eventName}' is not a standard UnityEvent. Generic events (UnityEvent<T>) not yet supported in this version." };

            var normalizedArgType = (argType ?? "void").Trim().ToLowerInvariant();

            // Whatever can fail on the caller's input (the Object argument, the method, the argType) is settled before anything
            // is recorded, so a bad call leaves no snapshot or Undo entry behind.
            Object objectArg = null;
            if (normalizedArgType == "object" &&
                !TryResolveObjectArgument(objectArgName, objectArgInstanceId, objectArgEntityId, objectArgPath, objectArgAssetPath, objectArgType,
                    "objectArgAssetPath, objectArgEntityId, objectArgInstanceId, objectArgPath or objectArgName",
                    out objectArg, out var objectArgError))
            {
                return objectArgError;
            }

            if (!TryFindListenerMethod(targetType, methodName, normalizedArgType, argType, objectArg, out var methodInfo, out var methodError))
                return methodError;

            WorkflowManager.SnapshotObject(component);
            Undo.RecordObject(component, "Add Event Listener");

            switch (normalizedArgType)
            {
                case "void":
                    UnityEventTools.AddPersistentListener(unityEvent,
                        System.Delegate.CreateDelegate(typeof(UnityAction), targetObj, methodInfo) as UnityAction);
                    break;

                case "float":
                    UnityEventTools.AddFloatPersistentListener(unityEvent,
                        System.Delegate.CreateDelegate(typeof(UnityAction<float>), targetObj, methodInfo) as UnityAction<float>, floatArg);
                    break;

                case "int":
                    UnityEventTools.AddIntPersistentListener(unityEvent,
                        System.Delegate.CreateDelegate(typeof(UnityAction<int>), targetObj, methodInfo) as UnityAction<int>, intArg);
                    break;

                case "string":
                    UnityEventTools.AddStringPersistentListener(unityEvent,
                        System.Delegate.CreateDelegate(typeof(UnityAction<string>), targetObj, methodInfo) as UnityAction<string>, stringArg);
                    break;

                case "bool":
                    UnityEventTools.AddBoolPersistentListener(unityEvent,
                        System.Delegate.CreateDelegate(typeof(UnityAction<bool>), targetObj, methodInfo) as UnityAction<bool>, boolArg);
                    break;

                case "object":
                    if (!TryAddObjectPersistentListener(unityEvent, targetObj, methodInfo, objectArg, out var objectAddError))
                        return new { error = objectAddError };
                    break;
            }

            // The listener just added is guaranteed to be at the end of the list.
            int index = unityEvent.GetPersistentEventCount() - 1;
            unityEvent.SetPersistentListenerState(index, callState);
            EditorUtility.SetDirty(component);

            var (boundPath, boundAssetPath) = LocateTarget(targetObj);
            return new
            {
                success = true,
                message = $"Added listener {(string.IsNullOrWhiteSpace(targetComponentName) ? targetType.Name : targetComponentName)}.{methodName} to {componentName}.{eventName}",
                index,
                mode = callState.ToString(),
                target = targetObj.name,
                targetType = targetType.Name,
                targetEntityId = UnityObjectIdUtility.GetEntityId(targetObj),
                targetInstanceId = UnityObjectIdUtility.GetObjectId(targetObj),
                targetPath = boundPath,
                targetAssetPath = boundAssetPath,
                method = methodName,
                argType = normalizedArgType
            };
        }

        public static object EventRemoveListener(string name = null, int instanceId = 0, string path = null, string componentName = null, string eventName = null, int index = 0, string entityId = null)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            var component = FindComponentOnGameObject(go, componentName);
            if (component == null) return new { error = $"Component not found: {componentName}" };

            var type = component.GetType();
            var field = type.GetField(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var property = type.GetProperty(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            UnityEventBase unityEvent = null;
            if (field != null) unityEvent = field.GetValue(component) as UnityEventBase;
            else if (property != null) unityEvent = property.GetValue(component) as UnityEventBase;

            if (unityEvent == null) return new { error = "UnityEvent not found" };

            if (Validate.InRange(index, 0, unityEvent.GetPersistentEventCount() - 1, "index") is object rangeErr) return rangeErr;

            WorkflowManager.SnapshotObject(component);
            Undo.RecordObject(component, "Remove Event Listener");
            UnityEventTools.RemovePersistentListener(unityEvent, index);

            return new { success = true, removed = 1, remainingCount = unityEvent.GetPersistentEventCount() };
        }

        public static object EventInvoke(string name = null, int instanceId = 0, string path = null, string componentName = null, string eventName = null, string entityId = null)
        {
            var (go, goErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (goErr != null) return goErr;

            var component = FindComponentOnGameObject(go, componentName);
            if (component == null) return new { error = $"Component not found: {componentName}" };

            var type = component.GetType();
            var field = type.GetField(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var property = type.GetProperty(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            UnityEventBase unityEvent = null;
            if (field != null) unityEvent = field.GetValue(component) as UnityEventBase;
            else if (property != null) unityEvent = property.GetValue(component) as UnityEventBase;

            if (unityEvent == null) return new { error = "UnityEvent not found" };

            var invokeMethod = unityEvent.GetType().GetMethod("Invoke", BindingFlags.Instance | BindingFlags.Public);
            if (invokeMethod == null)
                return new { error = "Could not find Invoke method on event" };

            try
            {
                invokeMethod.Invoke(unityEvent, null);
            }
            catch (System.Reflection.TargetInvocationException ex)
            {
                return new { error = $"Event invoke failed: {(ex.InnerException ?? ex).Message}" };
            }

            return new { success = true, message = "Event invoked" };
        }

        private static (UnityEventBase evt, Component comp, object error) FindEvent(string name, int instanceId, string path, string componentName, string eventName, string entityId = null)
        {
            var (go, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return (null, null, findErr);
            var component = FindComponentOnGameObject(go, componentName);
            if (component == null) return (null, null, new { error = $"Component not found: {componentName}" });
            var type = component.GetType();
            var field = type.GetField(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var property = type.GetProperty(eventName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            UnityEventBase evt = null;
            if (field != null) evt = field.GetValue(component) as UnityEventBase;
            else if (property != null) evt = property.GetValue(component) as UnityEventBase;
            if (evt == null) return (null, null, new { error = $"UnityEvent '{eventName}' not found" });
            return (evt, component, null);
        }

        /// <summary>
        /// Locates the listener's target with <see cref="SerializedPropertySkillUtility.TryFindObject"/>: the first of
        /// entityId, instance id, path and name that is given decides, and one that finds nothing is an error, never a fallback
        /// to the next (a stale id must not bind a same-name object). An id may name a component, which a
        /// <paramref name="targetComponentName"/> of its own type (or a base type) binds exactly, or an asset, which is bound as it
        /// is. A blank component name (or "GameObject") targets the GameObject itself. <paramref name="error"/> is a
        /// ready-to-return skill result.
        /// </summary>
        private static bool TryResolveListenerTarget(
            string targetName,
            int targetInstanceId,
            string targetEntityId,
            string targetPath,
            string targetComponentName,
            out Object targetObj,
            out System.Type targetType,
            out object error)
        {
            targetObj = null;
            targetType = null;
            error = null;

            // Validation already refuses a call with no locator; in-process callers such as batch items reach this check instead.
            if (string.IsNullOrWhiteSpace(targetName) && targetInstanceId == 0 && string.IsNullOrWhiteSpace(targetEntityId) && string.IsNullOrWhiteSpace(targetPath))
            {
                error = new
                {
                    error = "A target is required: pass one of the target name, targetEntityId, targetInstanceId or targetPath",
                    errorCode = SkillErrorCode.MissingParam.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    suggestedFixes = new[] { new { action = "fix_param", reason = "Name the GameObject that holds the method; targetEntityId or targetPath tells same-name objects apart." } }
                };
                return false;
            }

            if (!SerializedPropertySkillUtility.TryFindObject(targetName, targetInstanceId, targetEntityId, targetPath, "Target object", out var found, out error))
                return false;

            var namedComponent = found as Component;
            var targetGo = found as GameObject ?? namedComponent?.gameObject;
            var wantsGameObject = string.IsNullOrWhiteSpace(targetComponentName) || IsGameObjectTypeName(targetComponentName);

            if (targetGo == null)
            {
                // An id named an asset (a ScriptableObject, a Material...): the listener binds it as it is.
                if (!string.IsNullOrWhiteSpace(targetComponentName) && !MatchesTypeName(found.GetType(), targetComponentName))
                {
                    error = new { error = $"Target '{found.name}' is a {found.GetType().Name}, not a {targetComponentName}" };
                    return false;
                }

                targetObj = found;
                targetType = found.GetType();
                return true;
            }

            if (wantsGameObject)
            {
                targetObj = targetGo;
                targetType = typeof(GameObject);
                return true;
            }

            // A component's own id names that component, even when its GameObject carries several of the type.
            var targetComponent = namedComponent != null && MatchesTypeName(namedComponent.GetType(), targetComponentName)
                ? namedComponent
                : FindComponentOnGameObject(targetGo, targetComponentName);
            if (targetComponent == null)
            {
                error = new { error = $"Target Component not found: {targetComponentName}" };
                return false;
            }

            targetObj = targetComponent;
            targetType = targetComponent.GetType();
            return true;
        }
    }
}

// Producer:Betsy
