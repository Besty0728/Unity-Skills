using UnityEngine;
using UnityEditor;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Object = UnityEngine.Object;
using UnitySkills.Internal;

#if CINEMACHINE_3
using Unity.Cinemachine;
#elif CINEMACHINE_2
using Cinemachine;
#endif

#if SPLINES_2
using UnityEngine.Splines;
#endif

namespace UnitySkills
{
    public static partial class CinemachineSkills
    {
        public static object CinemachineSetTargets(string vcamName = null, int instanceId = 0, string path = null, string followName = null, string lookAtName = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

            // GameObjectFinder.Find(...)?.transform returns null when not found, and null for
            // CinemachineAdapter.SetFollow/SetLookAt specifically means "clear this binding" -- so
            // a typo in followName/lookAtName would wipe out an otherwise-working target while still reporting success:true.
            // So both targets are first resolved via FindOrError (missing target yields TARGET_NOT_FOUND) before touching the binding;
            // an empty string / omission means "leave as-is" rather than "clear", so it short-circuits before the lookup.
            Transform followTransform = null;
            if (!string.IsNullOrEmpty(followName))
            {
                var (followGo, followErr) = GameObjectFinder.FindOrError(name: followName);
                if (followErr != null) return followErr;
                followTransform = followGo.transform;
            }

            Transform lookAtTransform = null;
            if (!string.IsNullOrEmpty(lookAtName))
            {
                var (lookAtGo, lookAtErr) = GameObjectFinder.FindOrError(name: lookAtName);
                if (lookAtErr != null) return lookAtErr;
                lookAtTransform = lookAtGo.transform;
            }

            WorkflowManager.SnapshotObject(vcam);
            Undo.RecordObject(vcam, "Set Targets");
            if (!string.IsNullOrEmpty(followName))
                CinemachineAdapter.SetFollow(vcam, followTransform);
            if (!string.IsNullOrEmpty(lookAtName))
                CinemachineAdapter.SetLookAt(vcam, lookAtTransform);

            EditorUtility.SetDirty(go);
            return new { success = true };
#endif
        }

        public static object CinemachineAddComponent(string vcamName = null, int instanceId = 0, string path = null, string componentType = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var type = FindCinemachineType(componentType);
            if (type == null) return new { error = "Could not find Cinemachine component type: " + componentType };

            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

            Component comp;
            if (CinemachineAdapter.TryGetPipelineStage(type, out var pipelineStage))
            {
                var existing = CinemachineAdapter.GetPipelineComponent(go, pipelineStage.ToString());
                if (existing != null && existing.GetType() == type)
                    return new { success = true, message = type.Name + " already exists on " + go.name };

                if (existing != null)
                {
                    if (!WorkflowManager.DeleteSceneObject(existing))
                        return new { error = "Failed to capture existing " + pipelineStage + " pipeline component." };
                    CinemachineAdapter.InvalidatePipeline(go);
                }

                comp = CinemachineAdapter.AddPipelineComponent(go, type, out var addError);
                if (comp == null) return new { error = addError };
            }
            else
            {
                if (!typeof(Component).IsAssignableFrom(type) || type.IsAbstract)
                    return new { error = type.Name + " is not a component type." };
                comp = Undo.AddComponent(go, type);
            }

            if (comp != null)
            {
                WorkflowManager.SnapshotCreatedComponent(comp);
                return new { success = true, message = "Added " + type.Name + " to " + comp.gameObject.name };
            }
            return new { error = "Failed to add component." };
#endif
        }

        public static object CinemachineSetLens(string vcamName = null, int instanceId = 0, string path = null, float? fov = null, float? nearClip = null, float? farClip = null, float? orthoSize = null, string mode = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

            // mode must be fully parsed before touching lens: otherwise a misspelled projection mode gets silently dropped,
            // while the fov/clip planes in the same call still get written.
            if (!SkillParamUtil.TryParseOptionalEnum<LensSettings.OverrideModes>(
                    mode, "mode", out var modeOverride, out var modeError))
            {
                return modeError;
            }

            WorkflowManager.SnapshotObject(vcam);
            var lens = CinemachineAdapter.GetLens(vcam);
            bool changed = false;

            if (fov.HasValue) { lens.FieldOfView = fov.Value; changed = true; }
            if (nearClip.HasValue) { lens.NearClipPlane = nearClip.Value; changed = true; }
            if (farClip.HasValue) { lens.FarClipPlane = farClip.Value; changed = true; }
            if (orthoSize.HasValue) { lens.OrthographicSize = orthoSize.Value; changed = true; }
            // LensSettings.ModeOverride has the same name and meaning in CM2 and CM3, so like the fields above it needs no version branch.
            if (modeOverride.HasValue) { lens.ModeOverride = modeOverride.Value; changed = true; }

            if (changed)
            {
                CinemachineAdapter.SetLens(vcam, lens);
                EditorUtility.SetDirty(go);
                return new { success = true, message = "Updated Lens settings" };
            }

            return new { error = "No values provided to update." };
#endif
        }

        public static object CinemachineListComponents()
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var cmAssembly = CinemachineAdapter.CmAssembly;
            System.Type[] assemblyTypes;
            try { assemblyTypes = cmAssembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { assemblyTypes = ex.Types.Where(t => t != null).ToArray(); }

            var componentTypes = assemblyTypes
                .Where(t => t.IsSubclassOf(typeof(MonoBehaviour)) && !t.IsAbstract && t.IsPublic)
                .Select(t => t.Name)
                .Where(n => n.StartsWith("Cinemachine"))
                .OrderBy(n => n)
                .ToList();

            return new { success = true, count = componentTypes.Count, components = componentTypes };
#endif
        }

        public static object CinemachineSetComponent(string vcamName = null, int instanceId = 0, string path = null, string stage = null, string componentType = null, string entityId = null)
        {
#if CINEMACHINE_2 || CINEMACHINE_3
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;
            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

            if (!CinemachineAdapter.TryParsePipelineStage(stage, out var stageEnum))
            {
                return new { error = "Invalid stage. Use Body, Aim, or Noise." };
            }

            System.Type requestedType = null;
            if (!string.IsNullOrEmpty(componentType) && !componentType.Equals("None", System.StringComparison.OrdinalIgnoreCase))
            {
                requestedType = FindCinemachineType(componentType);
                if (requestedType == null) return new { error = "Could not find Cinemachine component type: " + componentType };
                if (!CinemachineAdapter.TryGetPipelineStage(requestedType, out var actualStage))
                    return new { error = requestedType.Name + " is not a Cinemachine pipeline component." };
                if (actualStage != stageEnum)
                    return new { error = requestedType.Name + " belongs to the " + actualStage + " stage, not " + stageEnum + "." };
            }

            // 1. First remove any existing component on this stage
            var existing = CinemachineAdapter.GetPipelineComponent(go, stageEnum.ToString());
            if (existing != null && requestedType != null && existing.GetType() == requestedType)
                return new { success = true, message = "Set " + stageEnum + " to " + requestedType.Name + " (already configured)" };

            if (existing != null)
            {
                if (!WorkflowManager.DeleteSceneObject(existing))
                    return new { error = "Failed to capture existing pipeline component." };
                CinemachineAdapter.InvalidatePipeline(go);
            }

            // 2. Add the new component only when it's not "None"
            if (requestedType != null)
            {
                var comp = CinemachineAdapter.AddPipelineComponent(go, requestedType, out var addError);
                if (comp == null) return new { error = addError };
                WorkflowManager.SnapshotCreatedComponent(comp);
            }

            EditorUtility.SetDirty(vcam);
            return new { success = true, message = "Set " + stageEnum + " to " + (requestedType?.Name ?? "None") };
#else
            return NoCinemachine();
#endif
        }

        public static object CinemachineImpulseGenerate(string sourceParams = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
             var sources = FindAllObjects<CinemachineImpulseSource>();
             if (sources.Length == 0) return new { success = false, error = "No CinemachineImpulseSource found in scene." };

             var source = sources[0];
             Vector3 velocity = Vector3.down;
             string parseWarning = null;

             if (!string.IsNullOrEmpty(sourceParams))
             {
                 try
                 {
                     var json = JObject.Parse(sourceParams);
                     if (json["velocity"] != null)
                     {
                         var v = json["velocity"];
                         velocity = new Vector3((float)v["x"], (float)v["y"], (float)v["z"]);
                     }
                 }
                 catch (System.Exception ex)
                 {
                     SkillsLogger.LogWarning($"Failed to parse impulse params: {ex.Message}");
                     parseWarning = $"Failed to parse sourceParams, used default velocity {velocity}: {ex.Message}";
                 }
             }

             source.GenerateImpulse(velocity);
             return new { success = true, message = "Generated Impulse from " + source.name + " with velocity " + velocity, warning = parseWarning };
#endif
        }
        
        public static object CinemachineGetBrainInfo()
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var mainCamera = Camera.main;
            if (mainCamera == null) return new { error = "No Main Camera" };
            var brain = mainCamera.GetComponent<CinemachineBrain>();
            if (brain == null) return new { error = "No CinemachineBrain on Main Camera" };

            var activeCam = brain.ActiveVirtualCamera as Component;
            var updateMethod = CinemachineAdapter.GetBrainUpdateMethod(brain);
            return new {
                success = true,
                activeCamera = activeCam ? activeCam.name : "None",
                isBlending = brain.IsBlending,
                activeBlend = brain.ActiveBlend?.Description ?? "None",
                updateMethod
            };
#endif
        }

        public static object CinemachineSetActive(string vcamName = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

            WorkflowManager.SnapshotObject(vcam);
            int maxPrio = CinemachineAdapter.GetMaxPriority();
            CinemachineAdapter.SetPriority(vcam, maxPrio + 1);
            EditorUtility.SetDirty(vcam);

            return new { success = true, message = "Set Priority to " + CinemachineAdapter.GetPriority(vcam) + " (Highest)" };
#endif
        }

        public static object CinemachineSetNoise(string vcamName = null, int instanceId = 0, string path = null, float amplitudeGain = 1f, float frequencyGain = 1f, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

            var noise = CinemachineAdapter.GetPipelineComponent(go, "Noise");
            var perlin = noise as CinemachineBasicMultiChannelPerlin;
            if (perlin == null)
            {
                if (noise != null)
                {
                    if (!WorkflowManager.DeleteSceneObject(noise))
                        return new { error = "Failed to capture existing Noise pipeline component." };
                    CinemachineAdapter.InvalidatePipeline(go);
                }

                perlin = CinemachineAdapter.AddPipelineComponent(
                    go, typeof(CinemachineBasicMultiChannelPerlin), out var addError) as CinemachineBasicMultiChannelPerlin;
                if (perlin == null) return new { error = addError };
                WorkflowManager.SnapshotCreatedComponent(perlin);
            }
            else
            {
                WorkflowManager.SnapshotObject(perlin);
                Undo.RecordObject(perlin, "Set Cinemachine Noise");
            }

            CinemachineAdapter.SetNoiseGains(perlin, amplitudeGain, frequencyGain);
            EditorUtility.SetDirty(perlin);

            return new { success = true, message = "Set Noise profile." };
#endif
        }

        // --- Helper methods ---

        private static void RecordAndSetDirty(Object target, string name)
        {
            Undo.RecordObject(target, name);
            EditorUtility.SetDirty(target);
        }

        private static T[] FindAllObjects<T>() where T : Object
        {
            return FindHelper.FindAll<T>();
        }

#if CINEMACHINE_2 || CINEMACHINE_3
        private static (Animator animator, object error) FindAnimatorOrError(string animatorName, string parameter)
        {
            var (go, err) = GameObjectFinder.FindOrError(name: animatorName);
            if (err != null) return (null, err);
            var animator = go.GetComponent<Animator>();
            if (animator == null)
                return (null, new { error = $"'{go.name}' has no Animator component.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter });
            return (animator, null);
        }

        private static bool SetFieldOrProperty(object target, string name, object value)
        {
            if (target == null) return false;

            if (name.Contains("."))
            {
                var parts = name.Split(new[] { '.' }, 2);
                string currentName = parts[0];
                string remainingName = parts[1];

                var type = target.GetType();
                var flags = BindingFlags.Public | BindingFlags.Instance;
                object nestedTarget = null;

                var field = type.GetField(currentName, flags);
                if (field != null) nestedTarget = field.GetValue(target);
                else
                {
                    var prop = type.GetProperty(currentName, flags);
                    if (prop != null && prop.CanRead) nestedTarget = prop.GetValue(target);
                }

                if (nestedTarget == null) return false;

                bool isStruct = nestedTarget.GetType().IsValueType;
                // A struct read through a get-only property is a copy: the write would land nowhere.
                if (isStruct && field == null && !(type.GetProperty(currentName, flags)?.CanWrite ?? false))
                    return false;
                bool success = SetFieldOrProperty(nestedTarget, remainingName, value);

                if (success && (isStruct || field != null))
                {
                    if (field != null) field.SetValue(target, nestedTarget);
                    else if (type.GetProperty(currentName, flags) is PropertyInfo p && p.CanWrite) p.SetValue(target, nestedTarget);
                }
                return success;
            }

            return SetFieldOrPropertySimple(target, name, value);
        }

        private static bool SetFieldOrPropertySimple(object target, string name, object value)
        {
            var type = target.GetType();
            var flags = BindingFlags.Public | BindingFlags.Instance;

            object SafeConvert(object val, System.Type destType)
            {
                if (val == null) return null;
                if (destType.IsAssignableFrom(val.GetType())) return val;

                if ((typeof(Component).IsAssignableFrom(destType) || destType == typeof(GameObject)) && val is string nameStr)
                {
                    var foundGo = GameObjectFinder.Find(name: nameStr);
                    if (foundGo != null)
                    {
                        if (destType == typeof(GameObject)) return foundGo;
                        if (destType == typeof(Transform)) return foundGo.transform;
                        return foundGo.GetComponent(destType);
                    }
                }
                if (destType.IsEnum) { try { return System.Enum.Parse(destType, val.ToString(), true); } catch { /* Enum parse fallthrough */ } }
                try { return JToken.FromObject(val).ToObject(destType); } catch { /* JSON conversion fallthrough */ }
                try { return System.Convert.ChangeType(val, destType); } catch { return null; }
            }

            var field = type.GetField(name, flags);
            if (field != null)
            {
                try {
                    object safeValue = SafeConvert(value, field.FieldType);
                    if (safeValue != null) { field.SetValue(target, safeValue); return true; }
                } catch (System.Exception ex) { SkillsLogger.LogWarning($"Failed to set field '{name}': {ex.Message}"); }
            }

            var prop = type.GetProperty(name, flags);
            if (prop != null && prop.CanWrite)
            {
                try {
                    object safeValue = SafeConvert(value, prop.PropertyType);
                    if (safeValue != null) { prop.SetValue(target, safeValue); return true; }
                } catch (System.Exception ex) { SkillsLogger.LogWarning($"Failed to set property '{name}': {ex.Message}"); }
            }
            return false;
        }
#endif

#if CINEMACHINE_2 || CINEMACHINE_3
        private static System.Type FindCinemachineType(string name)
        {
            return CinemachineAdapter.FindCinemachineType(name);
        }
#endif
        public static object CinemachineCreateTargetGroup(string name)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
             return NoCinemachine();
#else
             var go = new GameObject(name);
             Undo.RegisterCreatedObjectUndo(go, "Create TargetGroup");
             var group = Undo.AddComponent<CinemachineTargetGroup>(go);
             if (group == null) return new { error = "Failed to add CinemachineTargetGroup component" };
             WorkflowManager.SnapshotObject(go, SnapshotType.Created);
             return new { success = true, name = go.name };
#endif
        }

        public static object CinemachineTargetGroupAddMember(string groupName = null, int groupInstanceId = 0, string groupPath = null, string targetName = null, int targetInstanceId = 0, string targetPath = null, float weight = 1f, float radius = 1f, string groupEntityId = null, string targetEntityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
             return NoCinemachine();
#else
             var (groupGo, groupErr) = GameObjectFinder.FindOrError(groupName, groupInstanceId, groupPath, entityId: groupEntityId);
             if (groupErr != null) return groupErr;
             var group = groupGo.GetComponent<CinemachineTargetGroup>();
             if (group == null) return new { error = "GameObject is not a CinemachineTargetGroup" };

             var (targetGo, targetErr) = GameObjectFinder.FindOrError(targetName, targetInstanceId, targetPath, entityId: targetEntityId);
             if (targetErr != null) return targetErr;

             WorkflowManager.SnapshotObject(group);
             Undo.RecordObject(group, "Add TargetGroup Member");
             group.RemoveMember(targetGo.transform);
             group.AddMember(targetGo.transform, weight, radius);

             return new { success = true, message = $"Added {targetGo.name} to {groupGo.name} (W:{weight}, R:{radius})" };
#endif
        }

        public static object CinemachineTargetGroupRemoveMember(string groupName = null, int groupInstanceId = 0, string groupPath = null, string targetName = null, int targetInstanceId = 0, string targetPath = null, string groupEntityId = null, string targetEntityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
             return NoCinemachine();
#else
             var (groupGo, groupErr) = GameObjectFinder.FindOrError(groupName, groupInstanceId, groupPath, entityId: groupEntityId);
             if (groupErr != null) return groupErr;
             var group = groupGo.GetComponent<CinemachineTargetGroup>();
             if (group == null) return new { error = "GameObject is not a CinemachineTargetGroup" };

             var (targetGo, targetErr) = GameObjectFinder.FindOrError(targetName, targetInstanceId, targetPath, entityId: targetEntityId);
             if (targetErr != null) return targetErr;

             WorkflowManager.SnapshotObject(group);
             Undo.RecordObject(group, "Remove TargetGroup Member");
             group.RemoveMember(targetGo.transform);

             return new { success = true, message = $"Removed {targetGo.name} from {groupGo.name}" };
#endif
        }

        public static object CinemachineSetSpline(string vcamName = null, int vcamInstanceId = 0, string vcamPath = null, string splineName = null, int splineInstanceId = 0, string splinePath = null, string vcamEntityId = null, string splineEntityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#elif CINEMACHINE_2
            return new { error = "cinemachine_rig:spline requires Cinemachine 3.x together with the Splines package." };
#elif !SPLINES_2
            return new { error = "cinemachine_rig:spline requires com.unity.splines 2.x ([2.0,3.0)). No compatible version is installed in this project — it is either missing, or 1.x / 3.x is installed instead. Install the 2.x Splines package via Package Manager." };
#else
            var (vcamGo, vcamErr) = GameObjectFinder.FindOrError(vcamName, vcamInstanceId, vcamPath, entityId: vcamEntityId);
            if (vcamErr != null) return vcamErr;
            var vcam = vcamGo.GetComponent<CinemachineCamera>();
            if (vcam == null) return new { error = "Not a CinemachineCamera" };

            var dolly = vcam.GetCinemachineComponent(CinemachineCore.Stage.Body) as CinemachineSplineDolly;
            if (dolly == null)
            {
                return new { error = "VCam does not have a CinemachineSplineDolly component on Body stage. Use cinemachine:set_component first." };
            }

            var (splineGo, splineErr) = GameObjectFinder.FindOrError(splineName, splineInstanceId, splinePath, entityId: splineEntityId);
            if (splineErr != null) return splineErr;
            var container = splineGo.GetComponent<SplineContainer>();
            if (container == null) return new { error = "GameObject does not have a SplineContainer" };

            WorkflowManager.SnapshotObject(dolly);
            Undo.RecordObject(dolly, "Set Spline");
            dolly.Spline = container;

            return new { success = true, message = $"Assigned Spline {splineGo.name} to VCam {vcamGo.name}" };
#endif
        }
        public static object CinemachineAddExtension(string vcamName = null, int instanceId = 0, string path = null, string extensionName = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
             return NoCinemachine();
#else
             var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
             if (err != null) return err;

             var vcam = CinemachineAdapter.GetVCam(go);
             if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

             var type = FindCinemachineType(extensionName);
             if (type == null) return new { error = "Could not find Cinemachine extension type: " + extensionName };
             if (!typeof(CinemachineExtension).IsAssignableFrom(type)) return new { error = type.Name + " is not a CinemachineExtension" };

             if (go.GetComponent(type) != null) return new { success = true, message = "Extension " + type.Name + " already exists on " + go.name };

             var ext = Undo.AddComponent(go, type);
             if (ext == null) return new { error = "Failed to add extension " + type.Name };
             WorkflowManager.SnapshotCreatedComponent(ext);
             return new { success = true, message = "Added extension " + type.Name };
#endif
        }

        public static object CinemachineRemoveExtension(string vcamName = null, int instanceId = 0, string path = null, string extensionName = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
             return NoCinemachine();
#else
             var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
             if (err != null) return err;

             var type = FindCinemachineType(extensionName);
             if (type == null) return new { error = "Could not find Cinemachine extension type: " + extensionName };

             var ext = go.GetComponent(type);
             if (ext == null) return new { error = "Extension " + type.Name + " not found on " + go.name };

             if (!WorkflowManager.DeleteSceneObject(ext))
                 return new { error = "Failed to capture and remove extension " + type.Name };
             return new { success = true, message = "Removed extension " + type.Name };
#endif
        }

        public static object CinemachineCreateMixingCamera(string name)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create Mixing Camera");
            var cam = Undo.AddComponent<CinemachineMixingCamera>(go);
            if (cam == null) return new { error = "Failed to add CinemachineMixingCamera component" };
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            return new { success = true, name = name };
#endif
        }

        public static object CinemachineMixingCameraSetWeight(string mixerName = null, int mixerInstanceId = 0, string mixerPath = null, string mixerEntityId = null,
            string childName = null, int childInstanceId = 0, string childPath = null, string childEntityId = null, float weight = 1f)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (mixerGo, mixerErr) = GameObjectFinder.FindOrError(mixerName, mixerInstanceId, mixerPath, entityId: mixerEntityId);
            if (mixerErr != null) return mixerErr;
            var mixer = mixerGo.GetComponent<CinemachineMixingCamera>();
            if (mixer == null) return new { error = "Not a CinemachineMixingCamera" };

            var (childGo, childErr) = GameObjectFinder.FindOrError(childName, childInstanceId, childPath, entityId: childEntityId);
            if (childErr != null) return childErr;
            var childVcam = childGo.GetComponent<CinemachineVirtualCameraBase>();
            if (childVcam == null) return new { error = "Child is not a Cinemachine Virtual Camera" };
            if (childGo.transform.parent != mixerGo.transform)
            {
                return new
                {
                    error = $"{childGo.name} must be an immediate child of {mixerGo.name} before its mixing weight can be set."
                };
            }

            WorkflowManager.SnapshotObject(mixer);
            Undo.RecordObject(mixer, "Set Mixing Weight");
            mixer.SetWeight(childVcam, weight);
            EditorUtility.SetDirty(mixer);

            return new { success = true, message = $"Set weight of {childGo.name} to {weight} in {mixerGo.name}" };
#endif
        }

        public static object CinemachineCreateClearShot(string name)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create Clear Shot");
            var cam = Undo.AddComponent<CinemachineClearShot>(go);
            if (cam == null) return new { error = "Failed to add CinemachineClearShot component" };
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            return new { success = true, name = name };
#endif
        }

        public static object CinemachineCreateStateDrivenCamera(string name, string targetAnimatorName = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            // Resolved before anything is created: an unresolved name or a target without Animator used to be skipped silently.
            Animator animator = null;
            if (!string.IsNullOrEmpty(targetAnimatorName))
            {
                var (found, animatorErr) = FindAnimatorOrError(targetAnimatorName, "targetAnimatorName");
                if (animatorErr != null) return animatorErr;
                animator = found;
            }

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create State Driven Camera");
            var cam = Undo.AddComponent<CinemachineStateDrivenCamera>(go);
            if (cam == null) return new { error = "Failed to add CinemachineStateDrivenCamera component" };

            if (animator != null)
            {
                Undo.RecordObject(cam, "Set Animated Target");
#if CINEMACHINE_3
                cam.AnimatedTarget = animator;
#elif CINEMACHINE_2
                cam.m_AnimatedTarget = animator;
#endif
            }
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            return new { success = true, name = name };
#endif
        }

        public static object CinemachineStateDrivenCameraAddInstruction(string cameraName = null, int cameraInstanceId = 0, string cameraPath = null, string cameraEntityId = null,
            string stateName = null, string childCameraName = null, int childInstanceId = 0, string childPath = null, string childEntityId = null,
            float minDuration = 0, float activateAfter = 0)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(cameraName, cameraInstanceId, cameraPath, entityId: cameraEntityId);
            if (err != null) return err;
            var stateCam = go.GetComponent<CinemachineStateDrivenCamera>();
            if (stateCam == null) return new { error = "Not a CinemachineStateDrivenCamera" };

            var (childGo, childErr) = GameObjectFinder.FindOrError(childCameraName, childInstanceId, childPath, entityId: childEntityId);
            if (childErr != null) return childErr;
            var childVcam = childGo.GetComponent<CinemachineVirtualCameraBase>();
            if (childVcam == null) return new { error = "Child is not a Cinemachine Virtual Camera" };

            int hash = Animator.StringToHash(stateName);

            WorkflowManager.SnapshotObject(stateCam);
            Undo.RecordObject(stateCam, "Add Instruction");

            CinemachineAdapter.AddStateDrivenInstruction(stateCam, hash, childVcam, minDuration, activateAfter);
            EditorUtility.SetDirty(stateCam);

            return new { success = true, message = $"Added instruction: {stateName} -> {childGo.name}" };
#endif
        }
    }
}

// Producer:Betsy
