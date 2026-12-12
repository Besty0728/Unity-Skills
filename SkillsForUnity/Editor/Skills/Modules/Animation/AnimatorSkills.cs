using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace UnitySkills
{
    /// <summary>
    /// Unified Animator skill (<c>animator</c>): create controllers, inspect Animator components,
    /// manage parameters, list/add states, add transitions, assign controllers, and play states.
    /// Scene actions locate targets by name/entityId/instanceId/path.
    /// </summary>
    public static partial class AnimatorSkills
    {
        private static readonly string[] ValidActions =
        {
            "create_controller", "get_info", "get_parameters", "list_states", "parameter", "state", "transition", "assign", "play",
            "clip_curve", "clip_event", "blend_tree"
        };

        private static readonly string[] ParameterModes = { "add", "get", "set" };
        private static readonly string[] StateModes = { "list", "add" };

        [UnitySkill("animator",
            "Manage Animator controllers, states, parameters, clip curves, animation events, blend trees and playback. Scene actions locate targets by name, entityId or path.",
            Category = SkillCategory.Animator,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Execute,
            Tags = new[] { "animator", "controller", "parameter", "state", "transition", "animation", "play" },
            Outputs = new[] { "success", "name", "path", "controller", "gameObject", "entityId", "instanceId" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path", "controllerPath" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("create_controller",
            "Create a new AnimatorController asset at '<folder>/<name>.controller'.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "folder" },
            RequiredParams = new[] { "name" },
            Outputs = new[] { "success", "name", "path" })]
        [SkillAction("get_info",
            "Get Animator component information on a scene GameObject (supports name/entityId/instanceId/path).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "entityId", "instanceId", "hasController", "controllerPath", "speed", "applyRootMotion", "updateMode", "cullingMode", "layerCount", "parameterCount" })]
        [SkillAction("get_parameters", "List an AnimatorController's parameters, types and default values.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            RequiredParams = new[] { "controllerPath" }, RequiresInput = new[] { "controllerPath" },
            Outputs = new[] { "controller", "parameters" })]
        [SkillAction("list_states", "List the states in an AnimatorController layer (default layer 0).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "layer" }, RequiredParams = new[] { "controllerPath" }, RequiresInput = new[] { "controllerPath" },
            Outputs = new[] { "controller", "layer", "layerName", "stateCount", "states" })]
        [SkillAction("parameter",
            "Manage Animator parameters: mode='add' adds a parameter to a controller asset, mode='get' lists controller parameters, mode='set' sets a parameter value on a GameObject's Animator (auto-inferred when omitted). Use get_parameters for read-only access.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "mode", "paramName", "paramType", "defaultFloat", "defaultInt", "defaultBool", "floatValue", "intValue", "boolValue" },
            Outputs = new[] { "controller", "parameters", "parameter", "gameObject" })]
        [SkillAction("state",
            "List (mode='list') or add (mode='add') states in an AnimatorController layer (auto-inferred: 'add' when stateName is given, else 'list'). Use list_states for read-only access.",
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "mode", "stateName", "clipPath", "layer" },
            RequiredParams = new[] { "controllerPath" },
            RequiresInput = new[] { "controllerPath" },
            Outputs = new[] { "controller", "layer", "layerName", "stateCount", "states", "stateName" })]
        [SkillAction("transition",
            "Add a transition between two states in an AnimatorController layer.",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "fromState", "toState", "layer", "hasExitTime", "duration" },
            RequiredParams = new[] { "controllerPath", "fromState", "toState" },
            RequiresInput = new[] { "controllerPath" },
            Outputs = new[] { "success", "from", "to", "layer", "hasExitTime", "duration" })]
        [SkillAction("assign",
            "Assign an AnimatorController asset to a GameObject (adds an Animator component if missing; supports name/entityId/instanceId/path).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new string[0],
            RequiredParams = new[] { "controllerPath" },
            RequiresInput = new[] { "gameObject", "controllerPath" },
            Outputs = new[] { "success", "gameObject", "controller" })]
        [SkillAction("play",
            "Play an animation state on a GameObject's Animator (supports name/entityId/instanceId/path).",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto, RiskLevel = "low",
            Params = new[] { "stateName", "layer", "normalizedTime" },
            RequiredParams = new[] { "stateName" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "success", "gameObject", "state", "layer" })]
        [SkillAction("clip_curve", "Get clip curve bindings or set a float curve on an editable .anim clip. Setting can create a clip at a new path.",
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true,
            Params = new[] { "mode", "clipPath", "bindingPath", "bindingType", "propertyName", "keyframes" },
            RequiredParams = new[] { "clipPath" }, Outputs = new[] { "clipPath", "curves" })]
        [SkillAction("clip_event", "Get or replace an AnimationClip's animation events. Set events to an empty array to clear them.",
            Operation = SkillOperation.Query | SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true,
            Params = new[] { "mode", "clipPath", "events" }, RequiredParams = new[] { "clipPath" },
            Outputs = new[] { "clipPath", "events" })]
        [SkillAction("blend_tree", "Get or set the 1D or 2D blend tree on an AnimatorController state. Setting replaces its child clip list.",
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true,
            Params = new[] { "mode", "stateName", "layer", "blendType", "blendParameter", "blendParameterY", "children" },
            RequiredParams = new[] { "controllerPath", "stateName" }, Outputs = new[] { "controller", "stateName", "tree" })]
        public static object ManageAnimator(
            string action,
            // Shared target / asset locators
            [SkillParam("Controller bare name (for create_controller, no path separators) or target scene GameObject name.")]
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            [SkillParam("Project asset path of an AnimatorController (e.g. 'Assets/Animations/Player.controller').")]
            string controllerPath = null,
            // create_controller
            string folder = "Assets/Animations",
            // mode for parameter / state
            [SkillParam("Parameter: add/get/set. State: list/add. Clip curves, events and blend trees: get/set, with get as the default.")]
            string mode = null,
            // parameter
            string paramName = null,
            [SkillParam("float, int, bool or trigger (case-insensitive); on parameter:add only the matching defaultFloat/defaultInt/defaultBool is applied; on parameter:set it must match the parameter's declared type on the controller.")]
            string paramType = "float",
            float defaultFloat = 0,
            int defaultInt = 0,
            bool defaultBool = false,
            float floatValue = 0,
            int intValue = 0,
            bool boolValue = false,
            // state / play
            [SkillParam("State name for state:add or play (play also accepts a 'SubMachine.State' dotted path for a state inside a sub-state machine).")]
            string stateName = null,
            [SkillParam("AnimationClip asset path. Use an editable Assets/*.anim path when creating or setting clip data.")]
            string clipPath = null,
            int layer = 0,
            [SkillParam("Normalized start position within the state's clip: 0 = beginning, 1 = end.")]
            float normalizedTime = 0,
            // transition
            string fromState = null,
            string toState = null,
            bool hasExitTime = true,
            float duration = 0.25f,
            [SkillParam("Relative transform path for a float curve. Empty targets the root.")] string bindingPath = "",
            [SkillParam("Component type for a float curve, such as Transform or UnityEngine.SpriteRenderer.")] string bindingType = "Transform",
            string propertyName = null,
            [SkillParam("Ordered float keys with time, value and optional inTangent and outTangent.")] ClipCurveKey[] keyframes = null,
            [SkillParam("Animation events with time, functionName and optional floatParameter, intParameter, stringParameter and objectParameterPath.")] ClipEventItem[] events = null,
            [SkillParam("Simple1D, SimpleDirectional2D, FreeformDirectional2D or FreeformCartesian2D.")] string blendType = "Simple1D",
            string blendParameter = null, string blendParameterY = null,
            [SkillParam("Children with clipPath and threshold for 1D or x and y for 2D. Optional timeScale and mirror.")] BlendTreeChild[] children = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create_controller":
                    return AnimatorCreateController(name, folder);

                case "get_info":
                    return AnimatorGetInfo(name, instanceId, path, entityId);

                case "get_parameters":
                    return AnimatorGetParameters(controllerPath);

                case "list_states":
                    return AnimatorListStates(controllerPath, layer);

                case "parameter":
                    return DispatchParameter(mode, controllerPath, name, instanceId, path, entityId,
                        paramName, paramType, defaultFloat, defaultInt, defaultBool, floatValue, intValue, boolValue);

                case "state":
                    return DispatchState(mode, controllerPath, stateName, clipPath, layer);

                case "transition":
                    return AnimatorAddTransition(controllerPath, fromState, toState, layer, hasExitTime, duration);

                case "assign":
                    return AnimatorAssignController(name, instanceId, path, controllerPath, entityId);

                case "play":
                    return AnimatorPlay(name, instanceId, path, stateName, layer, normalizedTime, entityId);

                case "clip_curve":
                    return ClipCurve(mode, clipPath, bindingPath, bindingType, propertyName, keyframes);

                case "clip_event":
                    return ClipEvents(mode, clipPath, events);

                case "blend_tree":
                    return EditBlendTree(mode, controllerPath, stateName, layer, blendType, blendParameter, blendParameterY, children);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        private static object DispatchParameter(
            string mode, string controllerPath, string name, int instanceId, string path, string entityId,
            string paramName, string paramType, float defaultFloat, int defaultInt, bool defaultBool,
            float floatValue, int intValue, bool boolValue)
        {
            string resolvedMode;
            if (!string.IsNullOrWhiteSpace(mode))
            {
                resolvedMode = mode.Trim().ToLowerInvariant();
            }
            else
            {
                bool hasObjectLocator = !string.IsNullOrEmpty(name) || instanceId != 0 ||
                                        !string.IsNullOrEmpty(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);
                if (hasObjectLocator && string.IsNullOrEmpty(controllerPath))
                    resolvedMode = "set";
                else if (!string.IsNullOrEmpty(controllerPath))
                    resolvedMode = string.IsNullOrEmpty(paramName) ? "get" : "add";
                else if (!string.IsNullOrEmpty(paramName))
                    resolvedMode = "set";
                else
                    resolvedMode = "get";
            }

            switch (resolvedMode)
            {
                case "add":
                    return AnimatorAddParameter(controllerPath, paramName, paramType, defaultFloat, defaultInt, defaultBool);
                case "get":
                    return AnimatorGetParameters(controllerPath);
                case "set":
                    return AnimatorSetParameter(name, instanceId, path, paramName, paramType, floatValue, intValue, boolValue, entityId);
                default:
                    return SkillParamUtil.InvalidValueError(mode, "mode", ParameterModes);
            }
        }

        private static object DispatchState(string mode, string controllerPath, string stateName, string clipPath, int layer)
        {
            string resolvedMode = !string.IsNullOrWhiteSpace(mode)
                ? mode.Trim().ToLowerInvariant()
                : (string.IsNullOrEmpty(stateName) ? "list" : "add");

            switch (resolvedMode)
            {
                case "list":
                    return AnimatorListStates(controllerPath, layer);
                case "add":
                    return AnimatorAddState(controllerPath, stateName, clipPath, layer);
                default:
                    return SkillParamUtil.InvalidValueError(mode, "mode", StateModes);
            }
        }

        // ============================================================
        // Action implementations (non-skill C# helpers)
        // ============================================================

        public static object AnimatorCreateController(string name, string folder = "Assets/Animations")
        {
            if (Validate.Required(name, "name") is object nameErr) return nameErr;
            if (name.Contains("/") || name.Contains("\\") || name.Contains(".."))
                return new { error = "name must not contain path separators" };

            var folderErr = Validate.SafePath(folder, "folder");
            if (folderErr != null) return folderErr;

            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            var path = Path.Combine(folder, name + ".controller");
            if (File.Exists(path))
                return new { error = $"Controller already exists: {path}" };

            var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            WorkflowManager.SnapshotObject(controller, SnapshotType.Created);
            AssetDatabase.SaveAssets();

            return new { success = true, name, path };
        }

        public static object AnimatorAddParameter(string controllerPath, string paramName,
            string paramType = "float",
            float defaultFloat = 0, int defaultInt = 0, bool defaultBool = false)
        {
            var pathErr = Validate.SafePath(controllerPath, "controllerPath");
            if (pathErr != null) return pathErr;
            if (Validate.Required(paramName, "paramName") is object paramNameErr) return paramNameErr;

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
                return new { error = $"Controller not found: {controllerPath}" };

            AnimatorControllerParameterType type;
            switch ((paramType ?? "float").ToLower())
            {
                case "float":
                    type = AnimatorControllerParameterType.Float;
                    break;
                case "int":
                    type = AnimatorControllerParameterType.Int;
                    break;
                case "bool":
                    type = AnimatorControllerParameterType.Bool;
                    break;
                case "trigger":
                    type = AnimatorControllerParameterType.Trigger;
                    break;
                default:
                    return new { error = $"Unknown parameter type: {paramType}. Use: float, int, bool, trigger" };
            }

            WorkflowManager.SnapshotObject(controller);
            controller.AddParameter(paramName, type);

            // AnimatorControllerParameter is a value type, so the array element must be mutated in
            // place by index and written back wholesale; mutating a copy pulled out of the enumeration has no effect.
            var parameters = controller.parameters;
            int idx = System.Array.FindIndex(parameters, p => p.name == paramName);
            if (idx >= 0)
            {
                switch (type)
                {
                    case AnimatorControllerParameterType.Float:
                        parameters[idx].defaultFloat = defaultFloat;
                        break;
                    case AnimatorControllerParameterType.Int:
                        parameters[idx].defaultInt = defaultInt;
                        break;
                    case AnimatorControllerParameterType.Bool:
                        parameters[idx].defaultBool = defaultBool;
                        break;
                    default: break;
                }
                controller.parameters = parameters;
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();

            return new { success = true, controller = controllerPath, parameter = paramName, type = paramType };
        }

        public static object AnimatorGetParameters(string controllerPath)
        {
            var pathErr = Validate.SafePath(controllerPath, "controllerPath");
            if (pathErr != null) return pathErr;

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
                return new { error = $"Controller not found: {controllerPath}" };

            var parameters = controller.parameters.Select(p => new
            {
                name = p.name,
                type = p.type.ToString(),
                defaultFloat = p.defaultFloat,
                defaultInt = p.defaultInt,
                defaultBool = p.defaultBool
            }).ToArray();

            return new { controller = controllerPath, parameters };
        }

        public static object AnimatorSetParameter(
            string name = null, int instanceId = 0, string path = null,
            string paramName = null,
            string paramType = "float",
            float floatValue = 0, int intValue = 0, bool boolValue = false, string entityId = null)
        {
            if (Validate.Required(paramName, "paramName") is object err) return err;

            var (animator, error) = GameObjectFinder.FindComponentOrError<Animator>(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            if (animator.runtimeAnimatorController == null)
                return new
                {
                    error = $"GameObject '{animator.gameObject.name}' has an Animator but no AnimatorController assigned",
                    errorCode = SkillErrorCode.TargetNotFound.ToWireString()
                };

            // Animator.SetFloat/SetInteger/SetBool/SetTrigger fail silently on a parameter name
            // that doesn't exist (no exception, no log), so the runtime parameter table must be
            // checked first, otherwise a misspelled paramName would be reported as a success.
            var parameters = animator.parameters;
            var matchedParam = parameters.FirstOrDefault(p => p.name == paramName);
            bool paramExists = parameters.Any(p => p.name == paramName);
            if (!paramExists)
            {
                return new
                {
                    error = $"Parameter '{paramName}' not found on Animator '{animator.gameObject.name}'",
                    errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                    availableParameters = parameters.Select(p => new { name = p.name, type = p.type.ToString() }).ToArray()
                };
            }

            var requestedType = (paramType ?? "float").ToLower();
            bool typeMatches = requestedType switch
            {
                "float" => matchedParam.type == AnimatorControllerParameterType.Float,
                "int" => matchedParam.type == AnimatorControllerParameterType.Int,
                "bool" => matchedParam.type == AnimatorControllerParameterType.Bool,
                "trigger" => matchedParam.type == AnimatorControllerParameterType.Trigger,
                _ => false
            };
            if (!typeMatches)
            {
                return new
                {
                    error = $"Parameter '{paramName}' is of type {matchedParam.type} on the controller, but paramType='{paramType}' was requested",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString()
                };
            }

            WorkflowManager.SnapshotObject(animator);
            Undo.RecordObject(animator, "Set Animator Parameter");

            switch (requestedType)
            {
                case "float":
                    animator.SetFloat(paramName, floatValue);
                    return new { success = true, gameObject = animator.gameObject.name, parameter = paramName, value = floatValue };
                case "int":
                    animator.SetInteger(paramName, intValue);
                    return new { success = true, gameObject = animator.gameObject.name, parameter = paramName, value = intValue };
                case "bool":
                    animator.SetBool(paramName, boolValue);
                    return new { success = true, gameObject = animator.gameObject.name, parameter = paramName, value = boolValue };
                case "trigger":
                    animator.SetTrigger(paramName);
                    return new { success = true, gameObject = animator.gameObject.name, parameter = paramName, triggered = true };
                default:
                    return new { error = $"Unknown parameter type: {paramType}" };
            }
        }

        public static object AnimatorPlay(string name = null, int instanceId = 0, string path = null,
            string stateName = null,
            int layer = 0,
            float normalizedTime = 0, string entityId = null)
        {
            if (Validate.Required(stateName, "stateName") is object err1) return err1;

            var (animator, error) = GameObjectFinder.FindComponentOrError<Animator>(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            // Animator.Play likewise fails silently on a state name that doesn't exist, so the state
            // machine (including sub-state machines) is walked recursively to validate first, so a misspelled stateName isn't reported as a successful play.
            var controller = animator.runtimeAnimatorController as AnimatorController;
            if (controller == null && animator.runtimeAnimatorController != null)
            {
                var controllerAssetPath = AssetDatabase.GetAssetPath(animator.runtimeAnimatorController);
                if (!string.IsNullOrEmpty(controllerAssetPath))
                    controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerAssetPath);
            }

            if (controller == null)
                return new
                {
                    error = $"GameObject '{animator.gameObject.name}' has an Animator but no AnimatorController assigned",
                    errorCode = SkillErrorCode.TargetNotFound.ToWireString()
                };

            if (layer < 0 || layer >= controller.layers.Length)
                return new
                {
                    error = $"Layer {layer} does not exist. Controller has {controller.layers.Length} layers.",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString()
                };

            var availableStates = new List<string>();
            if (!SearchStateMachineForState(controller.layers[layer].stateMachine, "", stateName, availableStates))
            {
                return new
                {
                    error = $"State '{stateName}' not found on layer {layer} of controller. The state must already exist; add it with animator (action='state', mode='add') first.",
                    errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                    availableStates = availableStates.ToArray()
                };
            }

            animator.Play(stateName, layer, normalizedTime);

            return new { success = true, gameObject = animator.gameObject.name, state = stateName, layer };
        }

        /// <summary>
        /// Collects the names of all reachable states in <paramref name="stateMachine"/> (dotted
        /// paths for sub-state machines) into <paramref name="names"/>, and returns whether
        /// <paramref name="target"/> matches a state's simple name or its full dotted path.
        /// </summary>
        private static bool SearchStateMachineForState(AnimatorStateMachine stateMachine, string prefix, string target, List<string> names)
        {
            bool found = false;
            foreach (var s in stateMachine.states)
            {
                var fullName = prefix + s.state.name;
                names.Add(fullName);
                if (s.state.name == target || fullName == target) found = true;
            }
            foreach (var child in stateMachine.stateMachines)
            {
                var childPrefix = prefix + child.stateMachine.name + ".";
                if (SearchStateMachineForState(child.stateMachine, childPrefix, target, names)) found = true;
            }
            return found;
        }

        public static object AnimatorGetInfo(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (animator, error) = GameObjectFinder.FindComponentOrError<Animator>(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var controllerPath = animator.runtimeAnimatorController != null
                ? AssetDatabase.GetAssetPath(animator.runtimeAnimatorController)
                : null;

            return new
            {
                gameObject = animator.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(animator.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(animator.gameObject),
                hasController = animator.runtimeAnimatorController != null,
                controllerPath,
                speed = animator.speed,
                applyRootMotion = animator.applyRootMotion,
                updateMode = animator.updateMode.ToString(),
                cullingMode = animator.cullingMode.ToString(),
                layerCount = animator.layerCount,
                parameterCount = animator.parameterCount
            };
        }

        public static object AnimatorAssignController(string name = null, int instanceId = 0, string path = null, string controllerPath = null, string entityId = null)
        {
            if (Validate.Required(controllerPath, "controllerPath") is object err2) return err2;
            var pathErr = Validate.SafePath(controllerPath, "controllerPath");
            if (pathErr != null) return pathErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
            if (controller == null)
                return new { error = $"Controller not found: {controllerPath}" };

            var animator = go.GetComponent<Animator>();
            if (animator == null)
            {
                animator = Undo.AddComponent<Animator>(go);
                WorkflowManager.SnapshotCreatedComponent(animator);
            }
            else
            {
                WorkflowManager.SnapshotObject(animator);
            }

            Undo.RecordObject(animator, "Assign Animator Controller");
            animator.runtimeAnimatorController = controller;

            return new { success = true, gameObject = go.name, controller = controllerPath };
        }

        public static object AnimatorListStates(string controllerPath, int layer = 0)
        {
            var pathErr = Validate.SafePath(controllerPath, "controllerPath");
            if (pathErr != null) return pathErr;

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null)
                return new { error = $"Controller not found: {controllerPath}" };

            if (layer < 0 || layer >= controller.layers.Length)
                return new { error = $"Layer {layer} does not exist. Controller has {controller.layers.Length} layers." };

            var stateMachine = controller.layers[layer].stateMachine;
            var states = stateMachine.states.Select(s => new
            {
                name = s.state.name,
                tag = s.state.tag,
                speed = s.state.speed,
                hasMotion = s.state.motion != null
            }).ToArray();

            return new
            {
                controller = controllerPath,
                layer,
                layerName = controller.layers[layer].name,
                stateCount = states.Length,
                states
            };
        }

        public static object AnimatorAddState(string controllerPath, string stateName, string clipPath = null, int layer = 0)
        {
            var pathErr = Validate.SafePath(controllerPath, "controllerPath");
            if (pathErr != null) return pathErr;
            if (Validate.Required(stateName, "stateName") is object nameErr) return nameErr;

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null) return new { error = $"Controller not found: {controllerPath}" };
            if (layer < 0 || layer >= controller.layers.Length) return new { error = $"Invalid layer: {layer}" };

            // Resolved before the state is added: an unresolvable path used to add a state with no motion and report success.
            AnimationClip clip = null;
            if (!string.IsNullOrEmpty(clipPath))
            {
                clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null) return new { error = $"AnimationClip not found: {clipPath}" };
            }

            WorkflowManager.SnapshotObject(controller);
            var sm = controller.layers[layer].stateMachine;
            var state = sm.AddState(stateName);
            if (clip != null) state.motion = clip;
            AssetDatabase.SaveAssets();
            return new { success = true, controller = controllerPath, stateName, layer };
        }

        public static object AnimatorAddTransition(string controllerPath, string fromState, string toState, int layer = 0, bool hasExitTime = true, float duration = 0.25f)
        {
            var pathErr = Validate.SafePath(controllerPath, "controllerPath");
            if (pathErr != null) return pathErr;
            if (Validate.Required(fromState, "fromState") is object fromErr) return fromErr;
            if (Validate.Required(toState, "toState") is object toErr) return toErr;

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null) return new { error = $"Controller not found: {controllerPath}" };
            if (layer < 0 || layer >= controller.layers.Length) return new { error = $"Invalid layer: {layer}" };

            var sm = controller.layers[layer].stateMachine;
            var states = sm.states;
            AnimatorState src = null, dst = null;
            foreach (var s in states)
            {
                if (s.state.name == fromState) src = s.state;
                if (s.state.name == toState) dst = s.state;
            }
            if (src == null) return new { error = $"State not found: {fromState}" };
            if (dst == null) return new { error = $"State not found: {toState}" };

            WorkflowManager.SnapshotObject(controller);
            var transition = src.AddTransition(dst);
            transition.hasExitTime = hasExitTime;
            transition.duration = duration;
            AssetDatabase.SaveAssets();
            return new { success = true, from = fromState, to = toState, layer, hasExitTime, duration };
        }
    }
}

// Producer:Betsy
