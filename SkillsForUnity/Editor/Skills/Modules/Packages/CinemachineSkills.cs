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
    public static partial class CinemachineSkills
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
    }
}

// Producer:Betsy
