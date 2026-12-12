using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    public static partial class AnimatorSkills
    {
        private static readonly string[] AssetEditModes = { "get", "set" };
        private static readonly string[] BlendTypes =
            { "Simple1D", "SimpleDirectional2D", "FreeformDirectional2D", "FreeformCartesian2D" };

        public sealed class ClipCurveKey
        {
            public float time { get; set; }
            public float value { get; set; }
            public float inTangent { get; set; }
            public float outTangent { get; set; }
        }

        public sealed class ClipEventItem
        {
            public float time { get; set; }
            public string functionName { get; set; }
            public float floatParameter { get; set; }
            public int intParameter { get; set; }
            public string stringParameter { get; set; }
            public string objectParameterPath { get; set; }
        }

        public sealed class BlendTreeChild
        {
            public string clipPath { get; set; }
            public float threshold { get; set; }
            public float x { get; set; }
            public float y { get; set; }
            public float timeScale { get; set; } = 1f;
            public bool mirror { get; set; }
        }

        private static object ClipCurve(string mode, string clipPath, string bindingPath, string bindingType,
            string propertyName, ClipCurveKey[] keyframes)
        {
            mode = mode?.Trim().ToLowerInvariant() ?? "get";
            if (!AssetEditModes.Contains(mode))
                return SkillParamUtil.InvalidValueError(mode, "mode", AssetEditModes);
            if (Validate.Required(clipPath, "clipPath") is object required) return required;
            if (Validate.SafePath(clipPath, "clipPath") is object pathError) return pathError;

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (mode == "get") return clip == null ? MissingClip(clipPath) : ReadCurves(clipPath, clip);
            if (Validate.Required(propertyName, "propertyName") is object propertyError) return propertyError;
            if (Validate.Required(bindingType, "bindingType") is object typeError) return typeError;
            if (keyframes == null || keyframes.Length == 0 || keyframes.Length > 4096)
                return EditError("Provide 1 to 4096 ordered keyframes.");
            if (!IsEditableClipPath(clipPath))
                return EditError("Curve writes require an editable Assets/*.anim path.");

            var type = SkillsCommon.FindTypeByName(bindingType) ?? SkillsCommon.FindTypeByName("UnityEngine." + bindingType);
            if (type == null || !(typeof(Component).IsAssignableFrom(type) || type == typeof(GameObject)))
                return EditError($"Use a Unity component type or GameObject for bindingType: '{bindingType}'.");

            var keys = new Keyframe[keyframes.Length];
            float lastTime = -1f;
            for (int i = 0; i < keys.Length; i++)
            {
                var key = keyframes[i];
                if (key == null || key.time < 0f || key.time <= lastTime ||
                    !IsFinite(key.time) || !IsFinite(key.value) || !IsFinite(key.inTangent) || !IsFinite(key.outTangent))
                    return EditError($"keyframes[{i}] needs a finite value and tangents and a strictly increasing, nonnegative time.");
                keys[i] = new Keyframe(key.time, key.value, key.inTangent, key.outTangent);
                lastTime = key.time;
            }

            bool create = clip == null;
            if (create)
            {
                if (AssetDatabase.LoadMainAssetAtPath(clipPath) != null || File.Exists(clipPath))
                    return EditError($"Another asset already occupies '{clipPath}'.");
                if (!AssetDatabase.IsValidFolder(Path.GetDirectoryName(clipPath)?.Replace('\\', '/')))
                    return EditError("Create the clip's parent asset folder first.");
                clip = new AnimationClip { name = Path.GetFileNameWithoutExtension(clipPath) };
            }
            else
            {
                WorkflowManager.SnapshotObject(clip);
                Undo.RecordObject(clip, "Set Animation Curve");
            }

            var binding = EditorCurveBinding.FloatCurve(bindingPath ?? "", type, propertyName);
            AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(keys));
            if (create)
            {
                AssetDatabase.CreateAsset(clip, clipPath);
                Undo.RegisterCreatedObjectUndo(clip, "Create Animation Clip");
                WorkflowManager.SnapshotObject(clip, SnapshotType.Created);
            }
            AssetDatabase.SaveAssetIfDirty(clip);
            return ReadCurves(clipPath, clip);
        }

        private static object ReadCurves(string clipPath, AnimationClip clip) => new
        {
            clipPath,
            curves = AnimationUtility.GetCurveBindings(clip).Select(binding => new
            {
                bindingPath = binding.path, bindingType = binding.type.FullName, propertyName = binding.propertyName,
                keyframes = AnimationUtility.GetEditorCurve(clip, binding)?.keys.Select(key => new
                {
                    key.time, key.value, key.inTangent, key.outTangent
                }).ToArray()
            }).ToArray()
        };

        private static object ClipEvents(string mode, string clipPath, ClipEventItem[] items)
        {
            mode = mode?.Trim().ToLowerInvariant() ?? "get";
            if (!AssetEditModes.Contains(mode))
                return SkillParamUtil.InvalidValueError(mode, "mode", AssetEditModes);
            if (Validate.Required(clipPath, "clipPath") is object required) return required;
            if (Validate.SafePath(clipPath, "clipPath") is object pathError) return pathError;
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (clip == null) return MissingClip(clipPath);

            if (mode == "set")
            {
                if (!IsEditableClipPath(clipPath))
                    return EditError("Event writes require an editable Assets/*.anim path.");
                if (items == null || items.Length > 1024)
                    return EditError("Provide an events array with up to 1024 entries.");
                var events = new AnimationEvent[items.Length];
                for (int i = 0; i < events.Length; i++)
                {
                    var item = items[i];
                    if (item == null || string.IsNullOrWhiteSpace(item.functionName) || !IsFinite(item.time) ||
                        item.time < 0f || !IsFinite(item.floatParameter))
                        return EditError($"events[{i}] needs a functionName, a finite floatParameter and a nonnegative time.");
                    Object reference = null;
                    if (!string.IsNullOrEmpty(item.objectParameterPath))
                    {
                        if (Validate.SafePath(item.objectParameterPath, "objectParameterPath") is object objectError) return objectError;
                        reference = AssetDatabase.LoadMainAssetAtPath(item.objectParameterPath);
                        if (reference == null) return EditError($"Object parameter asset not found: '{item.objectParameterPath}'.");
                    }
                    events[i] = new AnimationEvent
                    {
                        functionName = item.functionName, time = item.time, floatParameter = item.floatParameter,
                        intParameter = item.intParameter, stringParameter = item.stringParameter ?? "", objectReferenceParameter = reference
                    };
                }
                WorkflowManager.SnapshotObject(clip);
                Undo.RecordObject(clip, "Set Animation Events");
                AnimationUtility.SetAnimationEvents(clip, events.OrderBy(item => item.time).ToArray());
                AssetDatabase.SaveAssetIfDirty(clip);
            }

            return new
            {
                clipPath,
                events = AnimationUtility.GetAnimationEvents(clip).Select(item => new
                {
                    item.time, item.functionName, item.floatParameter, item.intParameter, item.stringParameter,
                    objectParameterPath = AssetDatabase.GetAssetPath(item.objectReferenceParameter)
                }).ToArray()
            };
        }

        private static object EditBlendTree(string mode, string controllerPath, string stateName, int layer,
            string blendType, string blendParameter, string blendParameterY, BlendTreeChild[] children)
        {
            mode = mode?.Trim().ToLowerInvariant() ?? "get";
            if (!AssetEditModes.Contains(mode))
                return SkillParamUtil.InvalidValueError(mode, "mode", AssetEditModes);
            if (Validate.Required(stateName, "stateName") is object required) return required;
            if (Validate.SafePath(controllerPath, "controllerPath") is object pathError) return pathError;
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
            if (controller == null) return EditError($"AnimatorController not found: '{controllerPath}'.");
            if (layer < 0 || layer >= controller.layers.Length) return EditError($"Controller has no layer {layer}.");
            var state = controller.layers[layer].stateMachine.states
                .Select(child => child.state).FirstOrDefault(candidate => candidate.name == stateName);
            if (state == null) return EditError($"State '{stateName}' not found in layer {layer}.");

            var tree = state.motion as BlendTree;
            if (mode == "set")
            {
                if (!controllerPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                    return EditError("Blend tree writes require an editable controller under Assets/.");
                if (tree != null && AssetDatabase.GetAssetPath(tree) != controllerPath)
                    return EditError("The state references a blend tree owned by another asset.");
                if (!BlendTypes.Any(value => string.Equals(blendType, value, StringComparison.OrdinalIgnoreCase)) ||
                    !Enum.TryParse(blendType, true, out BlendTreeType type))
                    return SkillParamUtil.InvalidValueError(blendType, "blendType", BlendTypes);
                bool oneD = type == BlendTreeType.Simple1D;
                var parameters = controller.parameters.Where(item => item.type == AnimatorControllerParameterType.Float)
                    .Select(item => item.name).ToArray();
                if (!parameters.Contains(blendParameter))
                    return EditError("blendParameter must name a float parameter on the controller.");
                if (!oneD && (!parameters.Contains(blendParameterY) || blendParameterY == blendParameter))
                    return EditError("A 2D tree needs a different float parameter for blendParameterY.");
                if (children == null || children.Length == 0 || children.Length > 128)
                    return EditError("Provide 1 to 128 child clips.");

                var motions = new ChildMotion[children.Length];
                for (int i = 0; i < motions.Length; i++)
                {
                    var item = children[i];
                    if (item == null || string.IsNullOrWhiteSpace(item.clipPath) || !IsFinite(item.threshold) ||
                        !IsFinite(item.x) || !IsFinite(item.y) || !IsFinite(item.timeScale) || item.timeScale == 0f)
                        return EditError($"children[{i}] needs a clipPath, finite coordinates and a nonzero timeScale.");
                    if (Validate.SafePath(item.clipPath, "clipPath") is object childError) return childError;
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(item.clipPath);
                    if (clip == null) return MissingClip(item.clipPath);
                    motions[i] = new ChildMotion
                    {
                        motion = clip, threshold = item.threshold, position = new Vector2(item.x, item.y),
                        timeScale = item.timeScale, mirror = item.mirror
                    };
                }
                if (oneD)
                {
                    if (motions.Select(child => child.threshold).Distinct().Count() != motions.Length)
                        return EditError("Set a unique threshold for each 1D child.");
                    Array.Sort(motions, (left, right) => left.threshold.CompareTo(right.threshold));
                }
                else if (motions.Select(child => child.position).Distinct().Count() != motions.Length)
                    return EditError("Set a unique position for each 2D child.");

                WorkflowManager.SnapshotObject(controller);
                if (tree == null)
                {
                    tree = new BlendTree { name = stateName + " Blend Tree", hideFlags = HideFlags.HideInHierarchy };
                    AssetDatabase.AddObjectToAsset(tree, controller);
                    Undo.RegisterCreatedObjectUndo(tree, "Create Blend Tree");
                    Undo.RecordObject(state, "Assign Blend Tree");
                    state.motion = tree;
                }
                else Undo.RecordObject(tree, "Set Blend Tree");

                tree.blendType = type;
                tree.blendParameter = blendParameter;
                if (!oneD) tree.blendParameterY = blendParameterY;
                tree.useAutomaticThresholds = false;
                if (oneD)
                {
                    tree.minThreshold = motions[0].threshold;
                    tree.maxThreshold = motions[motions.Length - 1].threshold;
                }
                tree.children = motions;
                EditorUtility.SetDirty(tree);
                AssetDatabase.SaveAssetIfDirty(controller);
            }
            return new
            {
                controller = controllerPath, stateName,
                tree = tree == null ? null : new
                {
                    name = tree.name, type = tree.blendType.ToString(), tree.blendParameter, tree.blendParameterY,
                    children = tree.children.Select(child => new
                    {
                        clipPath = AssetDatabase.GetAssetPath(child.motion), motion = child.motion ? child.motion.name : null,
                        child.threshold, x = child.position.x, y = child.position.y, child.timeScale, child.mirror
                    }).ToArray()
                }
            };
        }

        private static bool IsEditableClipPath(string path) =>
            path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase);

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static object MissingClip(string path) =>
            new { error = $"AnimationClip not found: '{path}'.", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

        private static object EditError(string error) => new { error, errorCode = SkillParamUtil.SemanticInvalidCode };
    }
}

// Producer:Betsy
