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
    /// <summary>
    /// Cinemachine skills -- supports both Cinemachine 2.x and 3.x
    /// </summary>
    public static class CinemachineSkills
    {
#if !CINEMACHINE_2 && !CINEMACHINE_3
        private static object NoCinemachine() => new { error = "Cinemachine is not installed. Install Cinemachine 2.x or 3.x via Package Manager." };
#endif
        [UnitySkill("cinemachine", "Create and configure a Cinemachine virtual camera, its lens, targets, body and aim.",
            Category = SkillCategory.Cinemachine, Operation = SkillOperation.Create | SkillOperation.Query | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "cinemachine", "camera", "lens", "follow", "aim" })]
        [SkillAction("create", "Create a new Virtual Camera. Also adds a CinemachineBrain to the Main Camera when it has none.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "name", "folder" }, RequiredParams = new[] { "name" },
            Outputs = new[] { "gameObjectName", "instanceId" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("get_info", "Deeply inspect a VCam, returning fields and tooltips.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "vcamName", "instanceId", "path", "entityId" }, RequiresInput = new[] { "vcam" },
            Outputs = new[] { "name", "priority", "follow", "lookAt", "lens", "components" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("configure", "Set any property on VCam or its pipeline components.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "componentType", "propertyName", "value", "fov", "nearClip", "farClip", "orthoSize", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("set_targets", "Set Follow and LookAt targets.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "followName", "lookAtName", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("add_component", "Add a Cinemachine component (e.g., OrbitalFollow).",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true,
            MutatesScene = true, Params = new[] { "vcamName", "instanceId", "path", "componentType", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("set_lens", "Quickly configure Lens settings (FOV, Near, Far, OrthoSize) and the projection ModeOverride. 'mode' accepts None / Orthographic / Perspective / Physical (case-insensitive); an invalid value rejects the whole call without writing anything.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "fov", "nearClip", "farClip", "orthoSize", "mode", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("list_components", "List all available Cinemachine component names.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "count", "components" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("set_component", "Switch VCam pipeline component (Body/Aim/Noise). Supports Cinemachine 2.x and 3.x. Removes the stage's current component before adding the requested one; componentType 'None' only removes it, and requesting the type already present is a no-op.",
            Operation = SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Create, TracksWorkflow = true,
            SkipAutoPresnapshot = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "vcamName", "instanceId", "path", "stage", "componentType", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("set_active", "Force activation of a VCam (SOLO) by setting highest priority.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "entityId" }, RequiresInput = new[] { "vcam" },
            Outputs = new[] { "success", "message" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("set_noise", "Configure Noise settings (Basic Multi Channel Perlin).",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "amplitudeGain", "frequencyGain", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("set_priority", "Set explicit priority value for a Virtual Camera.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "priority", "entityId" }, RequiresInput = new[] { "vcam" },
            Outputs = new[] { "success", "priority" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("body", "Configure Body stage component (Follow, OrbitalFollow, ThirdPersonFollow, PositionComposer, etc.) in one call.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "offsetX", "offsetY", "offsetZ", "bindingMode", "dampingX", "dampingY", "dampingZ", "orbitStyle", "radius", "topHeight", "topRadius", "midHeight", "midRadius", "bottomHeight", "bottomRadius", "shoulderX", "shoulderY", "shoulderZ", "verticalArmLength", "cameraSide", "cameraDistance", "screenX", "screenY", "deadZoneWidth", "deadZoneHeight", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "componentType", "changes", "warnings" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("aim", "Configure Aim stage component (RotationComposer, PanTilt, Composer, POV, etc.) in one call.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "screenX", "screenY", "deadZoneWidth", "deadZoneHeight", "softZoneWidth", "softZoneHeight", "horizontalDamping", "verticalDamping", "lookaheadTime", "lookaheadSmoothing", "centerOnActivate", "referenceFrame", "panValue", "tiltValue", "targetOffsetX", "targetOffsetY", "targetOffsetZ", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "componentType", "changes", "warnings" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        public static object ManageCameras(string action,
            string name = null, string folder = "Assets/Settings", string vcamName = null, int instanceId = 0,
            string path = null, string entityId = null, string componentType = null, string propertyName = null,
            object value = null, float? fov = null, float? nearClip = null, float? farClip = null,
            float? orthoSize = null, string followName = null, string lookAtName = null, string mode = null,
            string stage = null, float amplitudeGain = 1f, float frequencyGain = 1f, int priority = 10,
            float? offsetX = null, float? offsetY = null, float? offsetZ = null, string bindingMode = null,
            float? dampingX = null, float? dampingY = null, float? dampingZ = null, string orbitStyle = null,
            float? radius = null, float? topHeight = null, float? topRadius = null, float? midHeight = null,
            float? midRadius = null, float? bottomHeight = null, float? bottomRadius = null, float? shoulderX = null,
            float? shoulderY = null, float? shoulderZ = null, float? verticalArmLength = null,
            float? cameraSide = null, float? cameraDistance = null, float? screenX = null, float? screenY = null,
            float? deadZoneWidth = null, float? deadZoneHeight = null, float? softZoneWidth = null,
            float? softZoneHeight = null, float? horizontalDamping = null, float? verticalDamping = null,
            float? lookaheadTime = null, float? lookaheadSmoothing = null, bool? centerOnActivate = null,
            string referenceFrame = null, float? panValue = null, float? tiltValue = null, float? targetOffsetX = null,
            float? targetOffsetY = null, float? targetOffsetZ = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "create":
                    return CinemachineCreateVCam(name, folder);
                case "get_info":
                    return CinemachineInspectVCam(vcamName, instanceId, path, entityId);
                case "configure":
                    return CinemachineSetVCamProperty(
                        vcamName, instanceId, path, componentType, propertyName, value, fov, nearClip, farClip,
                        orthoSize, entityId);
                case "set_targets":
                    return CinemachineSetTargets(vcamName, instanceId, path, followName, lookAtName, entityId);
                case "add_component":
                    return CinemachineAddComponent(vcamName, instanceId, path, componentType, entityId);
                case "set_lens":
                    return CinemachineSetLens(
                        vcamName, instanceId, path, fov, nearClip, farClip, orthoSize, mode, entityId);
                case "list_components":
                    return CinemachineListComponents();
                case "set_component":
                    return CinemachineSetComponent(vcamName, instanceId, path, stage, componentType, entityId);
                case "set_active":
                    return CinemachineSetActive(vcamName, instanceId, path, entityId);
                case "set_noise":
                    return CinemachineSetNoise(vcamName, instanceId, path, amplitudeGain, frequencyGain, entityId);
                case "set_priority":
                    return CinemachineSetPriority(vcamName, instanceId, path, priority, entityId);
                case "body":
                    return CinemachineConfigureBody(
                        vcamName, instanceId, path, offsetX, offsetY, offsetZ, bindingMode, dampingX, dampingY,
                        dampingZ, orbitStyle, radius, topHeight, topRadius, midHeight, midRadius, bottomHeight,
                        bottomRadius, shoulderX, shoulderY, shoulderZ, verticalArmLength, cameraSide, cameraDistance,
                        screenX, screenY, deadZoneWidth, deadZoneHeight, entityId);
                case "aim":
                    return CinemachineConfigureAim(
                        vcamName, instanceId, path, screenX, screenY, deadZoneWidth, deadZoneHeight, softZoneWidth,
                        softZoneHeight, horizontalDamping, verticalDamping, lookaheadTime, lookaheadSmoothing,
                        centerOnActivate, referenceFrame, panValue, tiltValue, targetOffsetX, targetOffsetY,
                        targetOffsetZ, entityId);
                default:
                    return new { error = $"Unknown cinemachine action: {action}." };
            }
        }

        [UnitySkill("cinemachine_rig", "Configure the Brain, camera groups, blend, splines, extensions and impulse sources.",
            Category = SkillCategory.Cinemachine, Operation = SkillOperation.Execute | SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "cinemachine", "rig", "brain", "blend", "impulse" })]
        [SkillAction("impulse_generate", "Trigger an Impulse. Params: {velocity: {x,y,z}} or empty.",
            Operation = SkillOperation.Execute, Params = new[] { "sourceParams" },
            Outputs = new[] { "success", "message", "warning" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("brain", "Get info about the Active Camera and Blend.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "activeCamera", "isBlending", "activeBlend", "updateMethod" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("target_group", "Create a CinemachineTargetGroup. Returns name.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "name" }, RequiredParams = new[] { "name" }, Outputs = new[] { "success", "name" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("target_group_add", "Add/Update member in TargetGroup. Inputs: groupName, targetName, weight, radius.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "groupName", "groupInstanceId", "groupPath", "targetName", "targetInstanceId", "targetPath", "weight", "radius", "groupEntityId", "targetEntityId" },
            RequiresInput = new[] { "groupName|groupInstanceId|groupPath|groupEntityId", "targetName|targetInstanceId|targetPath|targetEntityId" },
            Outputs = new[] { "success", "message" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("target_group_remove", "Remove member from TargetGroup. Inputs: groupName, targetName.",
            Operation = SkillOperation.Modify | SkillOperation.Delete, TracksWorkflow = true, SkipAutoPresnapshot = true,
            MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "groupName", "groupInstanceId", "groupPath", "targetName", "targetInstanceId", "targetPath", "groupEntityId", "targetEntityId" },
            RequiresInput = new[] { "groupName|groupInstanceId|groupPath|groupEntityId", "targetName|targetInstanceId|targetPath|targetEntityId" },
            Outputs = new[] { "success", "message" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("spline", "Set Spline for VCam Body. CM3 + Splines only. Inputs: vcamName, splineName.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "vcamInstanceId", "vcamPath", "splineName", "splineInstanceId", "splinePath", "vcamEntityId", "splineEntityId" },
            RequiresInput = new[] { "vcamName|vcamInstanceId|vcamPath|vcamEntityId", "splineContainer" },
            Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine", "com.unity.splines" })]
        [SkillAction("add_extension", "Add a CinemachineExtension. Inputs: vcamName, extensionName (e.g. CinemachineStoryboard).",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true,
            MutatesScene = true, Params = new[] { "vcamName", "instanceId", "path", "extensionName", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("remove_extension", "Remove a CinemachineExtension. Inputs: vcamName, extensionName.",
            Operation = SkillOperation.Delete, TracksWorkflow = true, SkipAutoPresnapshot = true, RiskLevel = "medium",
            Params = new[] { "vcamName", "instanceId", "path", "extensionName", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("mixing", "Create a Cinemachine Mixing Camera.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "name" }, RequiredParams = new[] { "name" }, Outputs = new[] { "success", "name" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("mixing_weight", "Set weight of a child camera in a Mixing Camera. Inputs: mixerName, childName, weight.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "mixerName", "mixerInstanceId", "mixerPath", "mixerEntityId", "childName", "childInstanceId", "childPath", "childEntityId", "weight" },
            RequiresInput = new[] { "mixerName|mixerInstanceId|mixerPath|mixerEntityId", "childName|childInstanceId|childPath|childEntityId" },
            Outputs = new[] { "success", "message" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("clearshot", "Create a Cinemachine Clear Shot Camera.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "name" }, RequiredParams = new[] { "name" }, Outputs = new[] { "success", "name" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("state_driven", "Create a Cinemachine State Driven Camera. Optional: targetAnimatorName.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "name", "targetAnimatorName" }, RequiredParams = new[] { "name" },
            Outputs = new[] { "success", "name" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("state_instruction", "Add instruction to State Driven Camera. Inputs: cameraName, stateName, childCameraName, minDuration, activateAfter.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "cameraName", "cameraInstanceId", "cameraPath", "cameraEntityId", "stateName", "childCameraName", "childInstanceId", "childPath", "childEntityId", "minDuration", "activateAfter" },
            RequiredParams = new[] { "stateName" },
            RequiresInput = new[] { "cameraName|cameraInstanceId|cameraPath|cameraEntityId", "childCameraName|childInstanceId|childPath|childEntityId" },
            Outputs = new[] { "success", "message" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("configure_brain", "Configure CinemachineBrain: update method, default blend, debug display.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "updateMethod", "blendUpdateMethod", "defaultBlendStyle", "defaultBlendTime", "showDebugText", "showCameraFrustum", "ignoreTimeScale" },
            Outputs = new[] { "success", "settings" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("blend", "Set default blend or per-camera-pair blend. Leave fromCamera/toCamera empty for default.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "style", "time", "fromCamera", "toCamera" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("sequencer", "Create a Sequencer camera (CM3) or BlendList camera (CM2) that plays child cameras in sequence.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "name", "loop" }, RequiredParams = new[] { "name" },
            Outputs = new[] { "gameObjectName", "instanceId" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("sequencer_instruction", "Add a child camera instruction to a Sequencer/BlendList camera.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "sequencerName", "sequencerInstanceId", "sequencerPath", "sequencerEntityId", "childCameraName", "childInstanceId", "childPath", "childEntityId", "hold", "blendStyle", "blendTime" },
            RequiresInput = new[] { "sequencer", "childCameraName|childInstanceId|childPath|childEntityId" },
            Outputs = new[] { "success", "message" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("freelook", "Create a FreeLook camera. CM2: CinemachineFreeLook. CM3: CinemachineCamera + OrbitalFollow(ThreeRing) + RotationComposer.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "name", "followName", "lookAtName" }, RequiredParams = new[] { "name" },
            Outputs = new[] { "gameObjectName", "instanceId" }, RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("configure_manager", "Configure ClearShot/StateDriven/Sequencer camera properties.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "cameraName", "cameraInstanceId", "cameraPath", "activateAfter", "minDuration", "randomizeChoice", "animatorName", "layerIndex", "defaultBlendStyle", "defaultBlendTime", "loop", "cameraEntityId" },
            RequiresInput = new[] { "camera" }, Outputs = new[] { "success", "message" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("configure_extension", "Configure Cinemachine extension properties (Confiner, Deoccluder, FollowZoom, GroupFraming, etc.).",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "vcamName", "instanceId", "path", "extensionName", "boundingShapeName", "damping", "slowingDistance", "cameraRadius", "strategy", "maximumEffort", "smoothingTime", "width", "fovMin", "fovMax", "framingMode", "framingSize", "sizeAdjustment", "entityId" },
            RequiresInput = new[] { "vcam" }, Outputs = new[] { "success", "extensionType", "changes", "warnings" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        [SkillAction("configure_impulse", "Configure CinemachineImpulseSource definition (shape, duration, gains).",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            Params = new[] { "sourceName", "sourceInstanceId", "sourcePath", "amplitudeGain", "frequencyGain", "impactRadius", "duration", "dissipationRate", "sourceEntityId" },
            RequiresInput = new[] { "source" }, Outputs = new[] { "success", "changes", "warnings" },
            RequiresPackages = new[] { "com.unity.cinemachine" })]
        public static object ManageCinemachineRig(string action,
            string sourceParams = null, string name = null, string groupName = null, int groupInstanceId = 0,
            string groupPath = null, string targetName = null, int targetInstanceId = 0, string targetPath = null,
            float weight = 1f, float radius = 1f, string groupEntityId = null, string targetEntityId = null,
            string vcamName = null, int vcamInstanceId = 0, string vcamPath = null, string splineName = null,
            int splineInstanceId = 0, string splinePath = null, string vcamEntityId = null,
            string splineEntityId = null, int instanceId = 0, string path = null, string extensionName = null,
            string entityId = null, string mixerName = null, int mixerInstanceId = 0, string mixerPath = null,
            string mixerEntityId = null, string childName = null, int childInstanceId = 0, string childPath = null,
            string childEntityId = null, string targetAnimatorName = null, string cameraName = null,
            int cameraInstanceId = 0, string cameraPath = null, string cameraEntityId = null, string stateName = null,
            string childCameraName = null, float? minDuration = null, float? activateAfter = null,
            string updateMethod = null, string blendUpdateMethod = null, string defaultBlendStyle = null,
            float? defaultBlendTime = null, bool? showDebugText = null, bool? showCameraFrustum = null,
            bool? ignoreTimeScale = null, string style = "EaseInOut", float time = 2f, string fromCamera = null,
            string toCamera = null, bool? loop = null, string sequencerName = null, int sequencerInstanceId = 0,
            string sequencerPath = null, string sequencerEntityId = null, float hold = 2f,
            string blendStyle = "EaseInOut", float blendTime = 2f, string followName = null, string lookAtName = null,
            bool? randomizeChoice = null, string animatorName = null, int? layerIndex = null,
            string boundingShapeName = null, float? damping = null, float? slowingDistance = null,
            float? cameraRadius = null, string strategy = null, int? maximumEffort = null, float? smoothingTime = null,
            float? width = null, float? fovMin = null, float? fovMax = null, string framingMode = null,
            float? framingSize = null, string sizeAdjustment = null, string sourceName = null,
            int sourceInstanceId = 0, string sourcePath = null, float? amplitudeGain = null,
            float? frequencyGain = null, float? impactRadius = null, float? duration = null,
            float? dissipationRate = null, string sourceEntityId = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "impulse_generate":
                    return CinemachineImpulseGenerate(sourceParams);
                case "brain":
                    return CinemachineGetBrainInfo();
                case "target_group":
                    return CinemachineCreateTargetGroup(name);
                case "target_group_add":
                    return CinemachineTargetGroupAddMember(
                        groupName, groupInstanceId, groupPath, targetName, targetInstanceId, targetPath, weight,
                        radius, groupEntityId, targetEntityId);
                case "target_group_remove":
                    return CinemachineTargetGroupRemoveMember(
                        groupName, groupInstanceId, groupPath, targetName, targetInstanceId, targetPath,
                        groupEntityId, targetEntityId);
                case "spline":
                    return CinemachineSetSpline(
                        vcamName, vcamInstanceId, vcamPath, splineName, splineInstanceId, splinePath, vcamEntityId,
                        splineEntityId);
                case "add_extension":
                    return CinemachineAddExtension(vcamName, instanceId, path, extensionName, entityId);
                case "remove_extension":
                    return CinemachineRemoveExtension(vcamName, instanceId, path, extensionName, entityId);
                case "mixing":
                    return CinemachineCreateMixingCamera(name);
                case "mixing_weight":
                    return CinemachineMixingCameraSetWeight(
                        mixerName, mixerInstanceId, mixerPath, mixerEntityId, childName, childInstanceId, childPath,
                        childEntityId, weight);
                case "clearshot":
                    return CinemachineCreateClearShot(name);
                case "state_driven":
                    return CinemachineCreateStateDrivenCamera(name, targetAnimatorName);
                case "state_instruction":
                    return CinemachineStateDrivenCameraAddInstruction(
                        cameraName, cameraInstanceId, cameraPath, cameraEntityId, stateName, childCameraName,
                        childInstanceId, childPath, childEntityId, minDuration ?? 0, activateAfter ?? 0);
                case "configure_brain":
                    return CinemachineSetBrain(
                        updateMethod, blendUpdateMethod, defaultBlendStyle, defaultBlendTime, showDebugText,
                        showCameraFrustum, ignoreTimeScale);
                case "blend":
                    return CinemachineSetBlend(style, time, fromCamera, toCamera);
                case "sequencer":
                    return CinemachineCreateSequencer(name, loop ?? false);
                case "sequencer_instruction":
                    return CinemachineSequencerAddInstruction(
                        sequencerName, sequencerInstanceId, sequencerPath, sequencerEntityId, childCameraName,
                        childInstanceId, childPath, childEntityId, hold, blendStyle, blendTime);
                case "freelook":
                    return CinemachineCreateFreeLook(name, followName, lookAtName);
                case "configure_manager":
                    return CinemachineConfigureCameraManager(
                        cameraName, cameraInstanceId, cameraPath, activateAfter, minDuration, randomizeChoice,
                        animatorName, layerIndex, defaultBlendStyle, defaultBlendTime, loop, cameraEntityId);
                case "configure_extension":
                    return CinemachineConfigureExtension(
                        vcamName, instanceId, path, extensionName, boundingShapeName, damping, slowingDistance,
                        cameraRadius, strategy, maximumEffort, smoothingTime, width, fovMin, fovMax, framingMode,
                        framingSize, sizeAdjustment, entityId);
                case "configure_impulse":
                    return CinemachineConfigureImpulseSource(
                        sourceName, sourceInstanceId, sourcePath, amplitudeGain, frequencyGain, impactRadius,
                        duration, dissipationRate, sourceEntityId);
                default:
                    return new { error = $"Unknown cinemachine_rig action: {action}." };
            }
        }

        public static object CinemachineCreateVCam(string name, string folder = "Assets/Settings")
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var go = new GameObject(name);
            var vcam = go.AddComponent(CinemachineAdapter.FindCinemachineType(CinemachineAdapter.VCamTypeName)) as MonoBehaviour;
            CinemachineAdapter.SetPriority(vcam, 10);

            Undo.RegisterCreatedObjectUndo(go, "Create Virtual Camera");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            // Ensure a CinemachineBrain exists
            var mainCamera = Camera.main;
            if (mainCamera != null)
            {
                var brain = mainCamera.GetComponent<CinemachineBrain>();
                if (brain == null)
                {
                    var brainComp = Undo.AddComponent<CinemachineBrain>(mainCamera.gameObject);
                    WorkflowManager.SnapshotCreatedComponent(brainComp);
                }
            }

            return new { success = true, gameObjectName = go.name, entityId = UnityObjectIdUtility.GetEntityId(go), instanceId = UnityObjectIdUtility.GetObjectId(go) };
#endif
        }

        public static object CinemachineInspectVCam(string vcamName = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(name: vcamName, instanceId: instanceId, path: path, entityId: entityId);
            if (err != null) return err;

            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr) return vcamErr;

            var followName = CinemachineAdapter.GetFollow(vcam) ? CinemachineAdapter.GetFollow(vcam).name : "None";
            var lookAtName = CinemachineAdapter.GetLookAt(vcam) ? CinemachineAdapter.GetLookAt(vcam).name : "None";
            var priority = CinemachineAdapter.GetPriority(vcam);
            var lens = Sanitize(CinemachineAdapter.GetLens(vcam));

            var components = go.GetComponents<MonoBehaviour>()
                               .Concat(CinemachineAdapter.GetPipelineComponents(go))
                               .Distinct()
                               .Where(mb => mb != null && mb.GetType().Namespace != null && mb.GetType().Namespace.Contains("Cinemachine"))
                               .Select(mb => InspectCmComponent(mb))
                               .ToList();

            return new
            {
                name = vcam.name,
                priority = priority,
                follow = followName,
                lookAt = lookAtName,
                lens = lens,
                components = components
            };
#endif
        }

#if CINEMACHINE_2 || CINEMACHINE_3
        private static object InspectCmComponent(MonoBehaviour mb)
        {
            var t = mb.GetType();
            var result = new Dictionary<string, object>();
            result["_type"] = t.Name;

            var serialized = new Dictionary<string, object>();
            var flags = BindingFlags.Public | BindingFlags.Instance;

            foreach (var field in t.GetFields(flags))
            {
                try { if (field.GetCustomAttribute<System.ObsoleteAttribute>() != null) continue; } catch { continue; }
                // Fields deemed to appear in the Inspector: public fields with an m_ prefix, fields with
                // [SerializeField] / [Tooltip], and simple value types.
                bool isInspector = field.Name.StartsWith("m_")
                    || field.GetCustomAttribute<SerializeField>() != null
                    || field.GetCustomAttribute<TooltipAttribute>() != null
                    || field.FieldType.IsValueType
                    || field.FieldType == typeof(string)
                    || typeof(Object).IsAssignableFrom(field.FieldType);

                if (!isInspector) continue;
                // Skip MonoBehaviour's own internal / runtime fields.
                if (field.Name == "destroyCancellationToken" || field.Name == "useGUILayout"
                    || field.Name == "runInEditMode" || field.Name == "enabled") continue;

                try
                {
                    var val = field.GetValue(mb);
                    serialized[field.Name] = SanitizeShallow(val, field.FieldType);
                }
                catch { /* skip */ }
            }

            result["settings"] = serialized;

            if (CinemachineAdapter.TryGetPipelineStage(mb, out var pipelineStage))
                result["stage"] = pipelineStage.ToString();
            else if (typeof(CinemachineExtension).IsAssignableFrom(t)) result["stage"] = "Extension";

            return result;
        }

        private static object SanitizeShallow(object val, System.Type declaredType, int depth = 0)
        {
            if (val == null) return null;
            if (depth > 3) return val.ToString();

            var t = val.GetType();
            if (t.IsPrimitive || t == typeof(string) || t.IsEnum) return val;
            if (val is Vector2 v2) return new { v2.x, v2.y };
            if (val is Vector3 v3) return new { v3.x, v3.y, v3.z };
            if (val is Vector4 v4) return new { v4.x, v4.y, v4.z, v4.w };
            if (val is Quaternion q) return new { q.x, q.y, q.z, q.w };
            if (val is Color c) return new { c.r, c.g, c.b, c.a };
            if (val is Object uo) return uo != null ? uo.name : "None";

            // Recurse one more level for structs.
            if (t.IsValueType && !t.IsPrimitive)
            {
                var dict = new Dictionary<string, object>();
                foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    try { dict[f.Name] = SanitizeShallow(f.GetValue(val), f.FieldType, depth + 1); } catch { }
                }
                return dict;
            }

            return val.ToString();
        }
#endif

        // --- Custom serialization sanitizer, used to break circular references ---
#if CINEMACHINE_2 || CINEMACHINE_3
        private static object Sanitize(object obj, int depth = 0, HashSet<int> visited = null)
        {
            if (obj == null) return null;
            if (depth > 5) return obj.ToString();

            var t = obj.GetType();
            if (t.IsPrimitive || t == typeof(string) || t == typeof(bool) || t.IsEnum) return obj;

            // Manually expand Unity structs.
            if (obj is Vector2 v2) return new { v2.x, v2.y };
            if (obj is Vector3 v3) return new { v3.x, v3.y, v3.z };
            if (obj is Vector4 v4) return new { v4.x, v4.y, v4.z, v4.w };
            if (obj is Quaternion q) return new { q.x, q.y, q.z, q.w };
            if (obj is Color c) return new { c.r, c.g, c.b, c.a };
            if (obj is Rect r) return new { r.x, r.y, r.width, r.height };

            // Do cycle detection for reference types.
            if (!t.IsValueType)
            {
                if (visited == null) visited = new HashSet<int>();
                int id = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
                if (!visited.Add(id)) return $"[Circular: {t.Name}]";
            }

            // Dictionaries must be handled before IEnumerable, otherwise the key-value structure gets flattened into a list.
            if (obj is System.Collections.IDictionary dict)
            {
                var dictResult = new Dictionary<string, object>();
                foreach (System.Collections.DictionaryEntry entry in dict)
                    dictResult[entry.Key.ToString()] = Sanitize(entry.Value, depth + 1, visited);
                return dictResult;
            }

            if (obj is System.Collections.IEnumerable list)
            {
                var result = new List<object>();
                foreach(var item in list) result.Add(Sanitize(item, depth + 1, visited));
                return result;
            }

            // Complex structs / classes go through deep sanitization.
            var memberDict = new Dictionary<string, object>();
            var members = t.GetMembers(BindingFlags.Public | BindingFlags.Instance)
                .Where(m => m.MemberType == MemberTypes.Field || m.MemberType == MemberTypes.Property);

            foreach (var member in members)
            {
                 try { if (member.GetCustomAttribute<System.ObsoleteAttribute>() != null) continue; } catch { continue; }
                 if (member.Name == "normalized" || member.Name == "magnitude" || member.Name == "sqrMagnitude") continue;

                 try
                 {
                     object val = null;
                     if (member is FieldInfo f) val = f.GetValue(obj);
                     else if (member is PropertyInfo p && p.CanRead && p.GetIndexParameters().Length == 0) val = p.GetValue(obj);

                     if (val != null)
                     {
                         memberDict[member.Name] = Sanitize(val, depth + 1, visited);
                     }
                 }
                 catch { /* Reflection read failed — skip member */ }
            }
            if (depth == 0) memberDict["_type"] = t.Name;

            return memberDict;
        }
#endif

        public static object CinemachineSetVCamProperty(
            string vcamName = null,
            int instanceId = 0,
            string path = null,
            string componentType = null,
            string propertyName = null,
            object value = null,
            float? fov = null,
            float? nearClip = null,
            float? farClip = null,
            float? orthoSize = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            if (string.IsNullOrWhiteSpace(propertyName) && value == null &&
                (fov.HasValue || nearClip.HasValue || farClip.HasValue || orthoSize.HasValue))
            {
                return CinemachineSetLens(vcamName, instanceId, path, fov, nearClip, farClip, orthoSize, entityId: entityId);
            }

            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var vcam = CinemachineAdapter.GetVCam(go);
            if (CinemachineAdapter.VCamOrError(vcam) is object vcamErr2) return vcamErr2;
            if (string.IsNullOrWhiteSpace(propertyName))
            {
                return new { error = "propertyName is required unless using shorthand lens parameters (fov/nearClip/farClip/orthoSize)." };
            }

            var normalizedComponentType = componentType?.Trim();

            object target = null;
            bool isLens = false;

            if (string.IsNullOrEmpty(normalizedComponentType) ||
                normalizedComponentType.Equals("Main", System.StringComparison.OrdinalIgnoreCase) ||
                normalizedComponentType.Equals(CinemachineAdapter.VCamTypeName, System.StringComparison.OrdinalIgnoreCase))
            {
                target = vcam;
            }
            else if (normalizedComponentType.Equals("Lens", System.StringComparison.OrdinalIgnoreCase))
            {
                target = CinemachineAdapter.GetLens(vcam);
                isLens = true;
            }
            else
            {
                var comps = go.GetComponents<MonoBehaviour>()
                    .Concat(CinemachineAdapter.GetPipelineComponents(go))
                    .Distinct()
                    .ToArray();
                target = comps.FirstOrDefault(c => c.GetType().Name.Equals(normalizedComponentType, System.StringComparison.OrdinalIgnoreCase));

                if (target == null &&
                    !string.IsNullOrEmpty(normalizedComponentType) &&
                    !normalizedComponentType.StartsWith("Cinemachine", System.StringComparison.OrdinalIgnoreCase))
                {
                    target = comps.FirstOrDefault(c => c.GetType().Name.Equals("Cinemachine" + normalizedComponentType, System.StringComparison.OrdinalIgnoreCase));
                }
            }

            if (target == null) return new { error = "Component " + normalizedComponentType + " not found on Object." };

            var undoTarget = isLens ? vcam : target as Object;
            WorkflowManager.SnapshotObject(undoTarget);
            Undo.RecordObject(undoTarget, "Set Cinemachine Property");

            if (isLens)
            {
                object boxedLens = CinemachineAdapter.GetLens(vcam);
                if (SetFieldOrProperty(boxedLens, propertyName, value))
                {
                   CinemachineAdapter.SetLens(vcam, (LensSettings)boxedLens);
                   EditorUtility.SetDirty(vcam);
                   return new { success = true, message = "Set Lens." + propertyName + " to " + value };
                }
                return new { error = "Property " + propertyName + " not found on Lens" };
            }

            if (SetFieldOrProperty(target, propertyName, value))
            {
                if (target is Object unityObj) EditorUtility.SetDirty(unityObj);
                return new { success = true, message = "Set " + target.GetType().Name + "." + propertyName + " to " + value };
            }

            return new { error = "Property " + propertyName + " not found on " + target.GetType().Name };
#endif
        }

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

        // ===================== Body / Aim stage configuration =====================

        public static object CinemachineConfigureBody(
            string vcamName = null, int instanceId = 0, string path = null,
            // Follow / Transposer offset
            float? offsetX = null, float? offsetY = null, float? offsetZ = null,
            string bindingMode = null,
            float? dampingX = null, float? dampingY = null, float? dampingZ = null,
            // OrbitalFollow / OrbitalTransposer
            string orbitStyle = null, float? radius = null,
            float? topHeight = null, float? topRadius = null,
            float? midHeight = null, float? midRadius = null,
            float? bottomHeight = null, float? bottomRadius = null,
            // ThirdPersonFollow
            float? shoulderX = null, float? shoulderY = null, float? shoulderZ = null,
            float? verticalArmLength = null, float? cameraSide = null,
            // PositionComposer / FramingTransposer
            float? cameraDistance = null,
            float? screenX = null, float? screenY = null,
            float? deadZoneWidth = null, float? deadZoneHeight = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var body = CinemachineAdapter.GetPipelineComponent(go, "Body");
            if (body == null) return new { error = "No Body stage component found. Add one first (e.g. CinemachineFollow, CinemachineOrbitalFollow)." };

            WorkflowManager.SnapshotObject(body);
            Undo.RecordObject(body, "Configure Body");
            var typeName = body.GetType().Name;
            var changes = new List<string>();
            var warnings = new List<string>();

            void TrySet(string prop, object val, string label)
            {
                if (val == null) return;
                if (SetFieldOrProperty(body, prop, val)) changes.Add($"{label}={val}");
                else warnings.Add($"Failed to set {label} ({prop})");
            }

            // --- Follow / Transposer ---
            if (typeName.Contains("Follow") && !typeName.Contains("ThirdPerson") && !typeName.Contains("Orbital")
                || typeName.Contains("Transposer") && !typeName.Contains("Orbital") && !typeName.Contains("Framing"))
            {
#if CINEMACHINE_3
                if (offsetX.HasValue || offsetY.HasValue || offsetZ.HasValue)
                {
                    var f = (CinemachineFollow)body;
                    var cur = f.FollowOffset;
                    f.FollowOffset = new Vector3(offsetX ?? cur.x, offsetY ?? cur.y, offsetZ ?? cur.z);
                    changes.Add($"offset=({f.FollowOffset.x},{f.FollowOffset.y},{f.FollowOffset.z})");
                }
                TrySet("TrackerSettings.BindingMode", bindingMode, "bindingMode");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var f = (CinemachineFollow)body;
                    var cur = f.TrackerSettings.PositionDamping;
                    var ts = f.TrackerSettings;
                    ts.PositionDamping = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    f.TrackerSettings = ts;
                    changes.Add($"damping=({ts.PositionDamping.x},{ts.PositionDamping.y},{ts.PositionDamping.z})");
                }
#else
                TrySet("m_FollowOffset", offsetX.HasValue || offsetY.HasValue || offsetZ.HasValue ? (object)null : null, "");
                if (offsetX.HasValue || offsetY.HasValue || offsetZ.HasValue)
                {
                    var cur = (Vector3)body.GetType().GetField("m_FollowOffset")?.GetValue(body);
                    var v = new Vector3(offsetX ?? cur.x, offsetY ?? cur.y, offsetZ ?? cur.z);
                    body.GetType().GetField("m_FollowOffset")?.SetValue(body, v);
                    changes.Add($"offset=({v.x},{v.y},{v.z})");
                }
                TrySet("m_BindingMode", bindingMode, "bindingMode");
                TrySet("m_XDamping", dampingX, "dampingX");
                TrySet("m_YDamping", dampingY, "dampingY");
                TrySet("m_ZDamping", dampingZ, "dampingZ");
#endif
            }
            // --- OrbitalFollow / OrbitalTransposer ---
            else if (typeName.Contains("Orbital"))
            {
#if CINEMACHINE_3
                TrySet("OrbitStyle", orbitStyle, "orbitStyle");
                TrySet("Radius", radius, "radius");
                TrySet("TrackerSettings.BindingMode", bindingMode, "bindingMode");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var o = (CinemachineOrbitalFollow)body;
                    var cur = o.TrackerSettings.PositionDamping;
                    var ts = o.TrackerSettings;
                    ts.PositionDamping = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    o.TrackerSettings = ts;
                    changes.Add($"damping=({ts.PositionDamping.x},{ts.PositionDamping.y},{ts.PositionDamping.z})");
                }
                if (topHeight.HasValue || topRadius.HasValue || midHeight.HasValue || midRadius.HasValue || bottomHeight.HasValue || bottomRadius.HasValue)
                {
                    var o = (CinemachineOrbitalFollow)body;
                    var orbits = o.Orbits;
                    if (topHeight.HasValue) { orbits.Top.Height = topHeight.Value; changes.Add($"topH={topHeight.Value}"); }
                    if (topRadius.HasValue) { orbits.Top.Radius = topRadius.Value; changes.Add($"topR={topRadius.Value}"); }
                    if (midHeight.HasValue) { orbits.Center.Height = midHeight.Value; changes.Add($"midH={midHeight.Value}"); }
                    if (midRadius.HasValue) { orbits.Center.Radius = midRadius.Value; changes.Add($"midR={midRadius.Value}"); }
                    if (bottomHeight.HasValue) { orbits.Bottom.Height = bottomHeight.Value; changes.Add($"botH={bottomHeight.Value}"); }
                    if (bottomRadius.HasValue) { orbits.Bottom.Radius = bottomRadius.Value; changes.Add($"botR={bottomRadius.Value}"); }
                    o.Orbits = orbits;
                }
#else
                TrySet("m_BindingMode", bindingMode, "bindingMode");
                TrySet("m_XDamping", dampingX, "dampingX");
                TrySet("m_YDamping", dampingY, "dampingY");
                TrySet("m_ZDamping", dampingZ, "dampingZ");
#endif
            }
            // --- ThirdPersonFollow ---
            else if (typeName.Contains("ThirdPerson") || typeName.Contains("3rdPerson"))
            {
#if CINEMACHINE_3
                if (shoulderX.HasValue || shoulderY.HasValue || shoulderZ.HasValue)
                {
                    var tp = (CinemachineThirdPersonFollow)body;
                    var cur = tp.ShoulderOffset;
                    tp.ShoulderOffset = new Vector3(shoulderX ?? cur.x, shoulderY ?? cur.y, shoulderZ ?? cur.z);
                    changes.Add($"shoulder=({tp.ShoulderOffset.x},{tp.ShoulderOffset.y},{tp.ShoulderOffset.z})");
                }
                TrySet("VerticalArmLength", verticalArmLength, "armLength");
                TrySet("CameraSide", cameraSide, "cameraSide");
                TrySet("CameraDistance", cameraDistance, "distance");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var tp = (CinemachineThirdPersonFollow)body;
                    var cur = tp.Damping;
                    tp.Damping = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    changes.Add($"damping=({tp.Damping.x},{tp.Damping.y},{tp.Damping.z})");
                }
#else
                TrySet("ShoulderOffset", shoulderX.HasValue || shoulderY.HasValue || shoulderZ.HasValue ? (object)null : null, "");
                if (shoulderX.HasValue || shoulderY.HasValue || shoulderZ.HasValue)
                {
                    var cur = (Vector3)(body.GetType().GetField("ShoulderOffset")?.GetValue(body) ?? Vector3.zero);
                    var v = new Vector3(shoulderX ?? cur.x, shoulderY ?? cur.y, shoulderZ ?? cur.z);
                    body.GetType().GetField("ShoulderOffset")?.SetValue(body, v);
                    changes.Add($"shoulder=({v.x},{v.y},{v.z})");
                }
                TrySet("VerticalArmLength", verticalArmLength, "armLength");
                TrySet("CameraSide", cameraSide, "cameraSide");
                TrySet("CameraDistance", cameraDistance, "distance");
                TrySet("Damping", dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue ? (object)null : null, "");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var cur = (Vector3)(body.GetType().GetField("Damping")?.GetValue(body) ?? Vector3.zero);
                    var v = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    body.GetType().GetField("Damping")?.SetValue(body, v);
                    changes.Add($"damping=({v.x},{v.y},{v.z})");
                }
#endif
            }
            // --- PositionComposer / FramingTransposer ---
            else if (typeName.Contains("PositionComposer") || typeName.Contains("FramingTransposer"))
            {
                TrySet("CameraDistance", cameraDistance, "distance");
#if CINEMACHINE_3
                TrySet("Composition.ScreenPosition", screenX.HasValue && screenY.HasValue ? (object)new Vector2(screenX.Value, screenY.Value) : null, "screen");
                if (screenX.HasValue && !screenY.HasValue) TrySet("Composition.ScreenPosition.x", screenX, "screenX");
                if (screenY.HasValue && !screenX.HasValue) TrySet("Composition.ScreenPosition.y", screenY, "screenY");
                TrySet("Composition.DeadZone.Size", deadZoneWidth.HasValue && deadZoneHeight.HasValue ? (object)new Vector2(deadZoneWidth.Value, deadZoneHeight.Value) : null, "deadZone");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var cur = (Vector3)(body.GetType().GetField("Damping")?.GetValue(body) ?? Vector3.zero);
                    var v = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    body.GetType().GetField("Damping")?.SetValue(body, v);
                    changes.Add($"damping=({v.x},{v.y},{v.z})");
                }
#else
                TrySet("m_ScreenX", screenX, "screenX");
                TrySet("m_ScreenY", screenY, "screenY");
                TrySet("m_DeadZoneWidth", deadZoneWidth, "deadZoneW");
                TrySet("m_DeadZoneHeight", deadZoneHeight, "deadZoneH");
                TrySet("m_XDamping", dampingX, "dampingX");
                TrySet("m_YDamping", dampingY, "dampingY");
                TrySet("m_ZDamping", dampingZ, "dampingZ");
#endif
            }
            else
            {
                // Generic fallback: for unrecognized component types, just try each offset/damping parameter.
                TrySet("FollowOffset", offsetX.HasValue || offsetY.HasValue || offsetZ.HasValue ? (object)new Vector3(offsetX ?? 0, offsetY ?? 0, offsetZ ?? 0) : null, "offset");
            }

            EditorUtility.SetDirty(body);
            // Like configure_extension / configure_impulse_source: nothing applied is a failure, not success with a note.
            if (changes.Count == 0)
                return new { error = $"No changes applied to {typeName}: the supplied parameters do not apply to it, or every write failed (see warnings).", componentType = typeName, warnings };
            return new { success = true, componentType = typeName, changes = string.Join(", ", changes), warnings };
#endif
        }

        public static object CinemachineConfigureAim(
            string vcamName = null, int instanceId = 0, string path = null,
            // Composer / RotationComposer
            float? screenX = null, float? screenY = null,
            float? deadZoneWidth = null, float? deadZoneHeight = null,
            float? softZoneWidth = null, float? softZoneHeight = null,
            float? horizontalDamping = null, float? verticalDamping = null,
            float? lookaheadTime = null, float? lookaheadSmoothing = null,
            bool? centerOnActivate = null,
            // PanTilt / POV
            string referenceFrame = null,
            float? panValue = null, float? tiltValue = null,
            // Target offset
            float? targetOffsetX = null, float? targetOffsetY = null, float? targetOffsetZ = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var aim = CinemachineAdapter.GetPipelineComponent(go, "Aim");
            if (aim == null) return new { error = "No Aim stage component found. Add one first (e.g. CinemachineRotationComposer, CinemachinePanTilt)." };

            WorkflowManager.SnapshotObject(aim);
            Undo.RecordObject(aim, "Configure Aim");
            var typeName = aim.GetType().Name;
            var changes = new List<string>();
            var warnings = new List<string>();

            void TrySet(string prop, object val, string label)
            {
                if (val == null) return;
                if (SetFieldOrProperty(aim, prop, val)) changes.Add($"{label}={val}");
                else warnings.Add($"Failed to set {label} ({prop})");
            }

            if (typeName.Contains("Composer") || typeName.Contains("GroupComposer"))
            {
#if CINEMACHINE_3
                TrySet("CenterOnActivate", centerOnActivate, "centerOnActivate");
                if (screenX.HasValue || screenY.HasValue)
                {
                    var rc = (CinemachineRotationComposer)aim;
                    var cur = rc.Composition.ScreenPosition;
                    var pos = new Vector2(screenX ?? cur.x, screenY ?? cur.y);
                    var comp = rc.Composition;
                    comp.ScreenPosition = pos;
                    rc.Composition = comp;
                    changes.Add($"screen=({pos.x},{pos.y})");
                }
                // CM3's RotationComposer has no m_DeadZoneWidth/Height, m_SoftZoneWidth/Height
                // fields (those belong to CM2's Composer); the equivalents are Composition.DeadZone.Size and
                // Composition.HardLimits.Size (Unity's own CM2->CM3 upgrader maps SoftZone to
                // HardLimits, not to a same-named "SoftZone" field). Without this branch these four parameters silently fail:
                // TrySet only recognizes the old field names, and the old names don't exist here, so nothing actually gets tried.
                if (deadZoneWidth.HasValue || deadZoneHeight.HasValue)
                {
                    var rc = (CinemachineRotationComposer)aim;
                    var comp = rc.Composition;
                    var cur = comp.DeadZone.Size;
                    comp.DeadZone.Size = new Vector2(deadZoneWidth ?? cur.x, deadZoneHeight ?? cur.y);
                    comp.DeadZone.Enabled = true;
                    rc.Composition = comp;
                    changes.Add($"deadZone=({comp.DeadZone.Size.x},{comp.DeadZone.Size.y})");
                }
                if (softZoneWidth.HasValue || softZoneHeight.HasValue)
                {
                    var rc = (CinemachineRotationComposer)aim;
                    var comp = rc.Composition;
                    var cur = comp.HardLimits.Size;
                    comp.HardLimits.Size = new Vector2(softZoneWidth ?? cur.x, softZoneHeight ?? cur.y);
                    comp.HardLimits.Enabled = true;
                    rc.Composition = comp;
                    changes.Add($"softZone=({comp.HardLimits.Size.x},{comp.HardLimits.Size.y})");
                }
                TrySet("Damping", horizontalDamping.HasValue && verticalDamping.HasValue ? (object)new Vector2(horizontalDamping.Value, verticalDamping.Value) : null, "damping");
                if (horizontalDamping.HasValue && !verticalDamping.HasValue) TrySet("Damping.x", horizontalDamping, "hDamping");
                if (verticalDamping.HasValue && !horizontalDamping.HasValue) TrySet("Damping.y", verticalDamping, "vDamping");
                TrySet("Lookahead.Time", lookaheadTime, "lookaheadTime");
                TrySet("Lookahead.Smoothing", lookaheadSmoothing, "lookaheadSmooth");
                if (targetOffsetX.HasValue || targetOffsetY.HasValue || targetOffsetZ.HasValue)
                {
                    var rc = (CinemachineRotationComposer)aim;
                    var cur = rc.TargetOffset;
                    rc.TargetOffset = new Vector3(targetOffsetX ?? cur.x, targetOffsetY ?? cur.y, targetOffsetZ ?? cur.z);
                    changes.Add($"targetOffset=({rc.TargetOffset.x},{rc.TargetOffset.y},{rc.TargetOffset.z})");
                }
#else
                TrySet("m_CenterOnActivate", centerOnActivate, "centerOnActivate");
                TrySet("m_ScreenX", screenX, "screenX");
                TrySet("m_ScreenY", screenY, "screenY");
                TrySet("m_DeadZoneWidth", deadZoneWidth, "deadZoneW");
                TrySet("m_DeadZoneHeight", deadZoneHeight, "deadZoneH");
                TrySet("m_SoftZoneWidth", softZoneWidth, "softZoneW");
                TrySet("m_SoftZoneHeight", softZoneHeight, "softZoneH");
                TrySet("m_HorizontalDamping", horizontalDamping, "hDamping");
                TrySet("m_VerticalDamping", verticalDamping, "vDamping");
                TrySet("m_LookaheadTime", lookaheadTime, "lookaheadTime");
                TrySet("m_LookaheadSmoothing", lookaheadSmoothing, "lookaheadSmooth");
                if (targetOffsetX.HasValue || targetOffsetY.HasValue || targetOffsetZ.HasValue)
                {
                    var cur = (Vector3)(aim.GetType().GetField("m_TrackedObjectOffset")?.GetValue(aim) ?? Vector3.zero);
                    var v = new Vector3(targetOffsetX ?? cur.x, targetOffsetY ?? cur.y, targetOffsetZ ?? cur.z);
                    aim.GetType().GetField("m_TrackedObjectOffset")?.SetValue(aim, v);
                    changes.Add($"targetOffset=({v.x},{v.y},{v.z})");
                }
#endif
            }
            else if (typeName.Contains("PanTilt") || typeName.Contains("POV"))
            {
#if CINEMACHINE_3
                TrySet("ReferenceFrame", referenceFrame, "referenceFrame");
                TrySet("PanAxis.Value", panValue, "pan");
                TrySet("TiltAxis.Value", tiltValue, "tilt");
#else
                TrySet("m_HorizontalAxis.Value", panValue, "pan");
                TrySet("m_VerticalAxis.Value", tiltValue, "tilt");
#endif
            }

            EditorUtility.SetDirty(aim);
            if (changes.Count == 0)
                return new { error = $"No changes applied to {typeName}: the supplied parameters do not apply to it, or every write failed (see warnings).", componentType = typeName, warnings };
            return new { success = true, componentType = typeName, changes = string.Join(", ", changes), warnings };
#endif
        }

        // ===================== Extensions / Impulse configuration =====================

        public static object CinemachineConfigureExtension(
            string vcamName = null, int instanceId = 0, string path = null,
            string extensionName = null,
            // Confiner
            string boundingShapeName = null,
            float? damping = null,
            float? slowingDistance = null,
            // Deoccluder / Collider
            float? cameraRadius = null,
            string strategy = null,
            int? maximumEffort = null,
            float? smoothingTime = null,
            // FollowZoom
            float? width = null,
            float? fovMin = null,
            float? fovMax = null,
            // GroupFraming
            string framingMode = null,
            float? framingSize = null,
            string sizeAdjustment = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            // An unresolved extensionName used to fall back to the first extension, configuring a different one.
            MonoBehaviour ext = null;
            if (!string.IsNullOrEmpty(extensionName))
            {
                var type = FindCinemachineType(extensionName);
                if (type != null && typeof(CinemachineExtension).IsAssignableFrom(type)) ext = go.GetComponent(type) as MonoBehaviour;
                if (ext == null)
                {
                    var present = go.GetComponents<CinemachineExtension>().Select(e => e.GetType().Name).ToArray();
                    return new
                    {
                        error = $"'{go.name}' has no extension '{extensionName}'. Extensions on it: {(present.Length > 0 ? string.Join(", ", present) : "none")}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        parameter = "extensionName",
                    };
                }
            }
            else
            {
                // When unspecified, automatically use the first CinemachineExtension on the object.
                var exts = go.GetComponents<CinemachineExtension>();
                ext = exts.Length > 0 ? exts[0] : null;
            }
            if (ext == null) return new { error = "No Cinemachine extension found. Add one first with cinemachine_rig:add_extension." };

            Collider2D shape2D = null;
            Collider shape3D = null;
            if (!string.IsNullOrEmpty(boundingShapeName))
            {
                var (shapeGo, shapeErr) = GameObjectFinder.FindOrError(name: boundingShapeName);
                if (shapeErr != null) return shapeErr;
                shape2D = shapeGo.GetComponent<Collider2D>();
                shape3D = shapeGo.GetComponent<Collider>();
                if (shape2D == null && shape3D == null)
                    return new { error = $"'{shapeGo.name}' has no Collider or Collider2D to confine to.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "boundingShapeName" };
            }

            WorkflowManager.SnapshotObject(ext);
            Undo.RecordObject(ext, "Configure Extension");
            var typeName = ext.GetType().Name;
            var changes = new List<string>();
            var warnings = new List<string>();
            var attempted = new List<string>();
            var applied = new HashSet<string>();

            // Several branches try two candidate names for one setting (CM3 "Damping" vs CM2 "m_Damping"), and one of the
            // pair always misses, so a setting is only reported as failed when none of its candidates took.
            void TrySet(string prop, object val, string label)
            {
                if (val == null) return;
                if (!attempted.Contains(label)) attempted.Add(label);
                if (SetFieldOrProperty(ext, prop, val) && applied.Add(label)) changes.Add($"{label}={val}");
            }

            // Confiner (CM2: CinemachineConfiner, CM3: CinemachineConfiner2D/3D)
            if (typeName.Contains("Confiner"))
            {
                if (!string.IsNullOrEmpty(boundingShapeName))
                {
                    // Try Collider2D first, then fall back to Collider.
                    if (shape2D != null && SetFieldOrProperty(ext, "BoundingShape2D", shape2D))
                        changes.Add($"boundingShape={boundingShapeName}(2D)");
                    else if (shape2D != null && SetFieldOrProperty(ext, "m_BoundingShape2D", shape2D))
                        changes.Add($"boundingShape={boundingShapeName}(2D)");
                    else if (shape3D != null && SetFieldOrProperty(ext, "BoundingVolume", shape3D))
                        changes.Add($"boundingVolume={boundingShapeName}(3D)");
                    else if (shape3D != null && SetFieldOrProperty(ext, "m_BoundingVolume", shape3D))
                        changes.Add($"boundingVolume={boundingShapeName}(3D)");
                    else
                        warnings.Add($"Failed to set boundingShape on {typeName} (it takes a {(typeName.Contains("2D") ? "Collider2D" : "Collider")})");
                }
                TrySet("Damping", damping, "damping");
                TrySet("m_Damping", damping, "damping");
                TrySet("SlowingDistance", slowingDistance, "slowingDist");
                TrySet("m_SlowingDistance", slowingDistance, "slowingDist");
            }
            // Deoccluder / Collider
            else if (typeName.Contains("Deoccluder") || typeName.Contains("Collider"))
            {
                TrySet("AvoidObstacles.CameraRadius", cameraRadius, "camRadius");
                TrySet("m_AvoidOcclusionRadius", cameraRadius, "camRadius");
                TrySet("AvoidObstacles.Strategy", strategy, "strategy");
                TrySet("m_Strategy", strategy, "strategy");
                TrySet("AvoidObstacles.MaximumEffort", maximumEffort, "maxEffort");
                TrySet("m_MaximumEffort", maximumEffort, "maxEffort");
                TrySet("AvoidObstacles.SmoothingTime", smoothingTime, "smoothTime");
                TrySet("m_SmoothingTime", smoothingTime, "smoothTime");
                TrySet("AvoidObstacles.Damping", damping, "damping");
                TrySet("m_Damping", damping, "damping");
            }
            // FollowZoom
            else if (typeName.Contains("FollowZoom"))
            {
                TrySet("Width", width, "width");
                TrySet("m_Width", width, "width");
                TrySet("Damping", damping, "damping");
                TrySet("m_Damping", damping, "damping");
                if (fovMin.HasValue && fovMax.HasValue)
                {
                    var range = new Vector2(fovMin.Value, fovMax.Value);
                    if (SetFieldOrProperty(ext, "FovRange", range) || SetFieldOrProperty(ext, "m_MinFOV", fovMin))
                    {
                        SetFieldOrProperty(ext, "m_MaxFOV", fovMax);
                        changes.Add($"fovRange=({fovMin},{fovMax})");
                    }
                    else
                        warnings.Add($"Failed to set fovRange on {typeName}");
                }
                else if (fovMin.HasValue || fovMax.HasValue)
                    warnings.Add("fovMin and fovMax are applied together; pass both");
            }
            // GroupFraming
            else if (typeName.Contains("GroupFraming"))
            {
                TrySet("FramingMode", framingMode, "framingMode");
                TrySet("FramingSize", framingSize, "framingSize");
                TrySet("SizeAdjustment", sizeAdjustment, "sizeAdjust");
                TrySet("Damping", damping, "damping");
            }
            else
            {
                // Generic fallback: try each parameter.
                TrySet("Damping", damping, "damping");
                TrySet("CameraRadius", cameraRadius, "camRadius");
            }

            warnings.AddRange(attempted.Where(label => !applied.Contains(label)).Select(label => $"Failed to set {label} on {typeName}"));
            if (changes.Count == 0)
                return new { error = $"No compatible properties were changed on {typeName}. Check the extension type and supplied parameters.", warnings };
            EditorUtility.SetDirty(ext);
            return new { success = true, extensionType = typeName, changes = string.Join(", ", changes), warnings };
#endif
        }

        public static object CinemachineConfigureImpulseSource(
            string sourceName = null, int sourceInstanceId = 0, string sourcePath = null,
            float? amplitudeGain = null,
            float? frequencyGain = null,
            float? impactRadius = null,
            float? duration = null,
            float? dissipationRate = null, string sourceEntityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            MonoBehaviour source = null;
            if (!string.IsNullOrEmpty(sourceName) || sourceInstanceId != 0 || !string.IsNullOrEmpty(sourcePath) || UnityObjectIdUtility.IsGivenEntityId(sourceEntityId))
            {
                var (go, err) = GameObjectFinder.FindOrError(sourceName, sourceInstanceId, sourcePath, entityId: sourceEntityId);
                if (err != null) return err;
                source = go.GetComponent<CinemachineImpulseSource>();
            }
            else
            {
                var sources = FindAllObjects<CinemachineImpulseSource>();
                source = sources.Length > 0 ? sources[0] : null;
            }
            if (source == null) return new { error = "No CinemachineImpulseSource found." };

            WorkflowManager.SnapshotObject(source);
            Undo.RecordObject(source, "Configure Impulse Source");
            var changes = new List<string>();
            var warnings = new List<string>();

            void TrySet(string prop, object val, string label)
            {
                if (val == null) return;
                if (SetFieldOrProperty(source, prop, val)) changes.Add($"{label}={val}");
                else warnings.Add($"Failed to set {label} ({prop})");
            }

            // Field name differs by version: CM3 uses ImpulseDefinition, CM2 uses m_ImpulseDefinition.
#if CINEMACHINE_3
            TrySet("ImpulseDefinition.ImpactRadius", impactRadius, "impactRadius");
            TrySet("ImpulseDefinition.DissipationRate", dissipationRate, "dissipationRate");
            TrySet("ImpulseDefinition.AmplitudeGain", amplitudeGain, "amplitudeGain");
            TrySet("ImpulseDefinition.FrequencyGain", frequencyGain, "frequencyGain");
            TrySet("ImpulseDefinition.ImpulseDuration", duration, "duration");
            TrySet("ImpulseDefinition.TimeEnvelope.SustainTime", duration, "legacyDuration");
#else
            TrySet("m_ImpulseDefinition.m_ImpactRadius", impactRadius, "impactRadius");
            TrySet("m_ImpulseDefinition.m_DissipationRate", dissipationRate, "dissipationRate");
            TrySet("m_ImpulseDefinition.m_AmplitudeGain", amplitudeGain, "amplitudeGain");
            TrySet("m_ImpulseDefinition.m_FrequencyGain", frequencyGain, "frequencyGain");
            TrySet("m_ImpulseDefinition.m_ImpulseDuration", duration, "duration");
            TrySet("m_ImpulseDefinition.m_TimeEnvelope.m_SustainTime", duration, "legacyDuration");
#endif

            if (changes.Count == 0)
                return new { error = "No compatible impulse properties were changed. Check the installed Cinemachine version and supplied parameters.", warnings };
            EditorUtility.SetDirty(source);
            return new { success = true, source = source.gameObject.name, changes = string.Join(", ", changes), warnings };
#endif
        }
    }
}

// Producer:Betsy
