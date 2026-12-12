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
        // ===================== Brain / Priority / Blend =====================

        public static object CinemachineSetBrain(
            string updateMethod = null,
            string blendUpdateMethod = null,
            string defaultBlendStyle = null,
            float? defaultBlendTime = null,
            bool? showDebugText = null,
            bool? showCameraFrustum = null,
            bool? ignoreTimeScale = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            if (updateMethod == null && blendUpdateMethod == null &&
                defaultBlendStyle == null && !defaultBlendTime.HasValue &&
                !showDebugText.HasValue && !showCameraFrustum.HasValue &&
                !ignoreTimeScale.HasValue)
            {
                return new { error = "No Brain settings were provided to update." };
            }
            // The adapter setters' TryParse had no else: a typo was dropped (update methods) or reset the blend to Cut.
            if (CinemachineAdapter.InvalidBrainUpdateMethod(updateMethod, "updateMethod") is object updateErr) return updateErr;
            if (CinemachineAdapter.InvalidBrainBlendUpdateMethod(blendUpdateMethod, "blendUpdateMethod") is object blendUpdateErr) return blendUpdateErr;
            if (CinemachineAdapter.InvalidBlendStyle(defaultBlendStyle, "defaultBlendStyle") is object styleErr) return styleErr;

            var brain = CinemachineAdapter.FindBrain();
            if (brain == null) return new { error = "No CinemachineBrain found. cinemachine:create adds one to the Main Camera; there is no separate add-brain skill." };

            WorkflowManager.SnapshotObject(brain);
            Undo.RecordObject(brain, "Set Brain");

            if (!string.IsNullOrWhiteSpace(updateMethod))
                CinemachineAdapter.SetBrainUpdateMethod(brain, updateMethod);
            if (!string.IsNullOrWhiteSpace(blendUpdateMethod))
                CinemachineAdapter.SetBrainBlendUpdateMethod(brain, blendUpdateMethod);

            if (!string.IsNullOrWhiteSpace(defaultBlendStyle) || defaultBlendTime.HasValue)
                CinemachineAdapter.SetBrainDefaultBlend(brain,
                    CinemachineAdapter.MergeBlend(CinemachineAdapter.GetBrainDefaultBlend(brain), defaultBlendStyle, defaultBlendTime));

            if (showDebugText.HasValue) CinemachineAdapter.SetBrainBool(brain, "ShowDebugText", showDebugText.Value);
            if (showCameraFrustum.HasValue) CinemachineAdapter.SetBrainBool(brain, "ShowCameraFrustum", showCameraFrustum.Value);
            if (ignoreTimeScale.HasValue) CinemachineAdapter.SetBrainBool(brain, "IgnoreTimeScale", ignoreTimeScale.Value);

            EditorUtility.SetDirty(brain);

            var blend = CinemachineAdapter.GetBrainDefaultBlend(brain);
            return new
            {
                success = true,
                settings = new
                {
                    updateMethod = CinemachineAdapter.GetBrainUpdateMethod(brain),
                    blendUpdateMethod = CinemachineAdapter.GetBrainBlendUpdateMethod(brain),
                    defaultBlendStyle = CinemachineAdapter.GetBlendStyle(blend),
                    defaultBlendTime = CinemachineAdapter.GetBlendTime(blend),
                    showDebugText = CinemachineAdapter.GetBrainBool(brain, "ShowDebugText"),
                    showCameraFrustum = CinemachineAdapter.GetBrainBool(brain, "ShowCameraFrustum"),
                    ignoreTimeScale = CinemachineAdapter.GetBrainBool(brain, "IgnoreTimeScale")
                }
            };
#endif
        }

        public static object CinemachineSetPriority(
            string vcamName = null, int instanceId = 0, string path = null,
            int priority = 10, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

            WorkflowManager.SnapshotObject(vcam);
            Undo.RecordObject(vcam, "Set Priority");
            CinemachineAdapter.SetPriority(vcam, priority);
            EditorUtility.SetDirty(vcam);

            return new { success = true, name = go.name, priority };
#endif
        }

        public static object CinemachineSetBlend(
            string style = "EaseInOut",
            float time = 2f,
            string fromCamera = null,
            string toCamera = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            if (CinemachineAdapter.InvalidBlendStyle(style, "style") is object styleErr) return styleErr;
            if (string.IsNullOrWhiteSpace(style)) style = "EaseInOut";
            var brain = CinemachineAdapter.FindBrain();
            if (brain == null) return new { error = "No CinemachineBrain found." };

            var blend = CinemachineAdapter.CreateBlendDefinition(style, time);

            if (string.IsNullOrEmpty(fromCamera) && string.IsNullOrEmpty(toCamera))
            {
                WorkflowManager.SnapshotObject(brain);
                Undo.RecordObject(brain, "Set Default Blend");
                CinemachineAdapter.SetBrainDefaultBlend(brain, blend);
                EditorUtility.SetDirty(brain);
                return new { success = true, message = $"Set default blend: {CinemachineAdapter.GetBlendStyle(blend)} {time}s" };
            }

            if (string.IsNullOrEmpty(fromCamera) || string.IsNullOrEmpty(toCamera))
                return new { error = "fromCamera and toCamera must be provided together for a per-camera blend." };

            return new
            {
                error = "Per-camera-pair blends require a persistent CinemachineBlenderSettings asset and are not supported by this skill. Leave fromCamera/toCamera empty to set the default blend."
            };
#endif
        }

        // ===================== Sequencer camera =====================

        public static object CinemachineCreateSequencer(string name, bool loop = false)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var go = new GameObject(name);
            var type = CinemachineAdapter.FindCinemachineType(CinemachineAdapter.SequencerTypeName);
            if (type == null) return new { error = "Could not find Sequencer type: " + CinemachineAdapter.SequencerTypeName };

            var seq = go.AddComponent(type) as MonoBehaviour;
            CinemachineAdapter.SetSequencerLoop(seq, loop);

            // Ensure Brain exists
            var mainCamera = Camera.main;
            if (mainCamera != null && mainCamera.GetComponent<CinemachineBrain>() == null)
            {
                var brain = Undo.AddComponent<CinemachineBrain>(mainCamera.gameObject);
                WorkflowManager.SnapshotCreatedComponent(brain);
            }

            Undo.RegisterCreatedObjectUndo(go, "Create Sequencer Camera");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new { success = true, gameObjectName = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), instanceId = UnityObjectIdUtility.GetObjectId(go), type = CinemachineAdapter.SequencerTypeName, loop };
#endif
        }

        public static object CinemachineSequencerAddInstruction(
            string sequencerName = null, int sequencerInstanceId = 0, string sequencerPath = null, string sequencerEntityId = null,
            string childCameraName = null, int childInstanceId = 0, string childPath = null, string childEntityId = null,
            float hold = 2f,
            string blendStyle = "EaseInOut",
            float blendTime = 2f)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            if (CinemachineAdapter.InvalidBlendStyle(blendStyle, "blendStyle") is object styleErr) return styleErr;
            if (string.IsNullOrWhiteSpace(blendStyle)) blendStyle = "EaseInOut";
            var (go, err) = GameObjectFinder.FindOrError(sequencerName, sequencerInstanceId, sequencerPath, entityId: sequencerEntityId);
            if (err != null) return err;

            var seq = CinemachineAdapter.GetSequencer(go);
            if (seq == null) return new { error = $"Not a {CinemachineAdapter.SequencerTypeName}" };

            var (childGo, childErr) = GameObjectFinder.FindOrError(childCameraName, childInstanceId, childPath, entityId: childEntityId);
            if (childErr != null) return childErr;
            var childVcam = childGo.GetComponent<CinemachineVirtualCameraBase>();
            if (childVcam == null) return new { error = "Child is not a Cinemachine Virtual Camera" };

            WorkflowManager.SnapshotObject(seq);
            Undo.RecordObject(seq, "Add Sequencer Instruction");

            var blend = CinemachineAdapter.CreateBlendDefinition(blendStyle, blendTime);
            CinemachineAdapter.AddSequencerInstruction(seq, childVcam, hold, blend);
            EditorUtility.SetDirty(seq);

            int count = CinemachineAdapter.GetSequencerInstructionCount(seq);
            return new { success = true, message = $"Added instruction #{count}: {childGo.name} (hold={hold}s, blend={CinemachineAdapter.GetBlendStyle(blend)} {blendTime}s)" };
#endif
        }

        // ===================== FreeLook camera =====================

        public static object CinemachineCreateFreeLook(string name, string followName = null, string lookAtName = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            // Targets are resolved before anything is created: an unresolved name used to be skipped silently.
            Transform followTransform = null, lookAtTransform = null;
            if (!string.IsNullOrEmpty(followName))
            {
                var (followGo, followErr) = GameObjectFinder.FindOrError(name: followName);
                if (followErr != null) return followErr;
                followTransform = followGo.transform;
            }
            if (!string.IsNullOrEmpty(lookAtName))
            {
                var (lookAtGo, lookAtErr) = GameObjectFinder.FindOrError(name: lookAtName);
                if (lookAtErr != null) return lookAtErr;
                lookAtTransform = lookAtGo.transform;
            }

            var go = CinemachineAdapter.CreateFreeLook(name);

            // Ensure Brain exists
            var mainCamera = Camera.main;
            if (mainCamera != null && mainCamera.GetComponent<CinemachineBrain>() == null)
            {
                var brain = Undo.AddComponent<CinemachineBrain>(mainCamera.gameObject);
                WorkflowManager.SnapshotCreatedComponent(brain);
            }

            // Set targets
            var vcam = CinemachineAdapter.GetVCam(go);
            if (vcam != null)
            {
                if (followTransform != null) CinemachineAdapter.SetFollow(vcam, followTransform);
                if (lookAtTransform != null) CinemachineAdapter.SetLookAt(vcam, lookAtTransform);
            }
#if CINEMACHINE_2
            // CM2 FreeLook has independent Follow/LookAt
            var freeLook = go.GetComponent<CinemachineFreeLook>();
            if (freeLook != null)
            {
                if (followTransform != null) freeLook.m_Follow = followTransform;
                if (lookAtTransform != null) freeLook.m_LookAt = lookAtTransform;
            }
#endif

            Undo.RegisterCreatedObjectUndo(go, "Create FreeLook Camera");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new { success = true, gameObjectName = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), instanceId = UnityObjectIdUtility.GetObjectId(go) };
#endif
        }

        // ===================== Camera manager configuration =====================

        public static object CinemachineConfigureCameraManager(
            string cameraName = null, int cameraInstanceId = 0, string cameraPath = null,
            // ClearShot
            float? activateAfter = null,
            float? minDuration = null,
            bool? randomizeChoice = null,
            // StateDriven
            string animatorName = null,
            int? layerIndex = null,
            // Common to all three
            string defaultBlendStyle = null,
            float? defaultBlendTime = null,
            // Sequencer
            bool? loop = null, string cameraEntityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(cameraName, cameraInstanceId, cameraPath, entityId: cameraEntityId);
            if (err != null) return err;

            var clearShot = go.GetComponent<CinemachineClearShot>();
            var stateDriven = go.GetComponent<CinemachineStateDrivenCamera>();
            var seq = CinemachineAdapter.GetSequencer(go);

            // Everything is checked before the first write. A mistyped blend style used to reset the blend to Cut,
            // and an unresolved animatorName or a parameter for a manager type this camera lacks was dropped while
            // the other changes reported success.
            if (CinemachineAdapter.InvalidBlendStyle(defaultBlendStyle, "defaultBlendStyle") is object styleErr) return styleErr;
            bool blendRequested = !string.IsNullOrWhiteSpace(defaultBlendStyle) || defaultBlendTime.HasValue;
            var inapplicable = new List<string>();
            if (clearShot == null)
            {
                if (activateAfter.HasValue) inapplicable.Add("activateAfter");
                if (minDuration.HasValue) inapplicable.Add("minDuration");
                if (randomizeChoice.HasValue) inapplicable.Add("randomizeChoice");
            }
            if (stateDriven == null)
            {
                if (!string.IsNullOrEmpty(animatorName)) inapplicable.Add("animatorName");
                if (layerIndex.HasValue) inapplicable.Add("layerIndex");
            }
            if (clearShot == null && stateDriven == null && blendRequested) inapplicable.Add("defaultBlendStyle/defaultBlendTime");
            if (seq == null && loop.HasValue) inapplicable.Add("loop");
            if (inapplicable.Count > 0)
                return new
                {
                    error = $"'{go.name}' has no camera manager for {string.Join(", ", inapplicable)}. ClearShot takes activateAfter/minDuration/randomizeChoice, " +
                            "StateDriven takes animatorName/layerIndex, both take defaultBlendStyle/defaultBlendTime, Sequencer takes loop.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = inapplicable[0],
                };

            Animator animator = null;
            if (!string.IsNullOrEmpty(animatorName))
            {
                var (found, animatorErr) = FindAnimatorOrError(animatorName, "animatorName");
                if (animatorErr != null) return animatorErr;
                animator = found;
            }

            var changes = new List<string>();

            // ClearShot
            if (clearShot != null)
            {
                WorkflowManager.SnapshotObject(clearShot);
                Undo.RecordObject(clearShot, "Configure ClearShot");
#if CINEMACHINE_3
                if (activateAfter.HasValue) { clearShot.ActivateAfter = activateAfter.Value; changes.Add($"activateAfter={activateAfter.Value}"); }
                if (minDuration.HasValue) { clearShot.MinDuration = minDuration.Value; changes.Add($"minDuration={minDuration.Value}"); }
                if (randomizeChoice.HasValue) { clearShot.RandomizeChoice = randomizeChoice.Value; changes.Add($"randomize={randomizeChoice.Value}"); }
                if (blendRequested)
                {
                    clearShot.DefaultBlend = CinemachineAdapter.MergeBlend(clearShot.DefaultBlend, defaultBlendStyle, defaultBlendTime);
                    changes.Add($"blend={CinemachineAdapter.GetBlendStyle(clearShot.DefaultBlend)} {CinemachineAdapter.GetBlendTime(clearShot.DefaultBlend)}s");
                }
#else
                if (activateAfter.HasValue) { clearShot.m_ActivateAfter = activateAfter.Value; changes.Add($"activateAfter={activateAfter.Value}"); }
                if (minDuration.HasValue) { clearShot.m_MinDuration = minDuration.Value; changes.Add($"minDuration={minDuration.Value}"); }
                if (randomizeChoice.HasValue) { clearShot.m_RandomizeChoice = randomizeChoice.Value; changes.Add($"randomize={randomizeChoice.Value}"); }
                if (blendRequested)
                {
                    clearShot.m_DefaultBlend = CinemachineAdapter.MergeBlend(clearShot.m_DefaultBlend, defaultBlendStyle, defaultBlendTime);
                    changes.Add($"blend={CinemachineAdapter.GetBlendStyle(clearShot.m_DefaultBlend)} {CinemachineAdapter.GetBlendTime(clearShot.m_DefaultBlend)}s");
                }
#endif
                EditorUtility.SetDirty(clearShot);
            }

            // StateDriven
            if (stateDriven != null)
            {
                WorkflowManager.SnapshotObject(stateDriven);
                Undo.RecordObject(stateDriven, "Configure StateDriven");
                if (animator != null)
                {
#if CINEMACHINE_3
                    stateDriven.AnimatedTarget = animator;
#else
                    stateDriven.m_AnimatedTarget = animator;
#endif
                    changes.Add($"animator={animator.gameObject.name}");
                }
                if (layerIndex.HasValue)
                {
#if CINEMACHINE_3
                    stateDriven.LayerIndex = layerIndex.Value;
#else
                    stateDriven.m_LayerIndex = layerIndex.Value;
#endif
                    changes.Add($"layerIndex={layerIndex.Value}");
                }
                if (blendRequested)
                {
#if CINEMACHINE_3
                    stateDriven.DefaultBlend = CinemachineAdapter.MergeBlend(stateDriven.DefaultBlend, defaultBlendStyle, defaultBlendTime);
                    var applied = stateDriven.DefaultBlend;
#else
                    stateDriven.m_DefaultBlend = CinemachineAdapter.MergeBlend(stateDriven.m_DefaultBlend, defaultBlendStyle, defaultBlendTime);
                    var applied = stateDriven.m_DefaultBlend;
#endif
                    changes.Add($"blend={CinemachineAdapter.GetBlendStyle(applied)} {CinemachineAdapter.GetBlendTime(applied)}s");
                }
                EditorUtility.SetDirty(stateDriven);
            }

            // Sequencer
            if (seq != null && loop.HasValue)
            {
                WorkflowManager.SnapshotObject(seq);
                Undo.RecordObject(seq, "Configure Sequencer");
                CinemachineAdapter.SetSequencerLoop(seq, loop.Value);
                changes.Add($"loop={loop.Value}");
                EditorUtility.SetDirty(seq);
            }

            if (changes.Count == 0) return new { error = "No matching camera manager found or no properties to change." };
            return new { success = true, message = $"Configured {go.name}: {string.Join(", ", changes)}" };
#endif
        }
    }
}

// Producer:Betsy
