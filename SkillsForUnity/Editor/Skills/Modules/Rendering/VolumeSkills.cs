using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

#if SRP_CORE
using UnityEngine.Rendering;
#endif

namespace UnitySkills
{
    /// <summary>
    /// Consolidated SRP Volume &amp; Post-Processing skill (<c>volume</c>, v3.5.0):
    /// create, create_profile, get_info, add_component, remove_component, patch, set_override, and list.
    /// Compiles cleanly with <see cref="RenderPipelineSkillsCommon.NoSRP"/> stubs when
    /// <c>com.unity.render-pipelines.core</c> is absent.
    /// </summary>
    public static class VolumeSkills
    {
        private static readonly string[] ValidActions =
        {
            "create", "create_profile", "get_info", "add_component",
            "remove_component", "patch", "set_override", "list"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("volume",
            "Manage SRP Volumes, VolumeProfiles, VolumeComponents, and post-processing effects via action (create, create_profile, get_info, add_component, remove_component, patch, set_override, list). Locates scene Volume GameObjects by name/entityId/instanceId/path.",
            Category = SkillCategory.Volume,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "volume", "postprocess", "profile", "bloom", "tonemapping", "vignette", "dof", "color adjustments", "srp" },
            Outputs = new[] { "name", "path", "entityId", "instanceId", "isGlobal", "profilePath", "gameObject", "componentType", "effectType", "component", "parameterName", "value", "count", "components", "effects" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a global or local Volume GameObject in the scene (with optional VolumeProfile, position, priority, blendDistance, weight).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            Params = new[] { "name", "isGlobal", "profilePath", "x", "y", "z", "priority", "blendDistance", "weight" },
            Outputs = new[] { "name", "entityId", "instanceId", "isGlobal", "profilePath" })]
        [SkillAction("create_profile",
            "Create a new VolumeProfile (.asset) in the project.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            Params = new[] { "name", "savePath" },
            RequiredParams = new[] { "name" },
            RequiresInput = new[] { "name" },
            Outputs = new[] { "name", "path", "entityId", "instanceId" })]
        [SkillAction("get_info",
            "Inspect a VolumeComponent/post-process effect on a VolumeProfile (profilePath + componentType/effectType), list all components on a VolumeProfile (profilePath only), or inspect a scene Volume GameObject (name/entityId/instanceId/path).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            Params = new[] { "profilePath", "componentType", "effectType", "postProcessOnly", "name", "entityId", "instanceId", "path" },
            Outputs = new[] { "profilePath", "componentType", "effectType", "component", "name", "componentCount", "components", "gameObject", "entityId", "instanceId", "path" })]
        [SkillAction("add_component",
            "Add a VolumeComponent or post-process effect override to a VolumeProfile.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            Params = new[] { "profilePath", "componentType", "effectType", "overrides", "postProcessOnly" },
            RequiredParams = new[] { "profilePath" },
            RequiresInput = new[] { "profilePath" },
            Outputs = new[] { "profilePath", "componentType" })]
        [SkillAction("remove_component",
            "Remove a VolumeComponent or post-process effect override from a VolumeProfile.",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            Params = new[] { "profilePath", "componentType", "effectType", "postProcessOnly" },
            RequiredParams = new[] { "profilePath" },
            RequiresInput = new[] { "profilePath" },
            Outputs = new[] { "profilePath", "componentType" })]
        [SkillAction("patch",
            "Configure a scene Volume GameObject (assign profilePath, isGlobal, priority, blendDistance, weight via name/entityId/instanceId/path) OR apply high-level post-process presets on a VolumeProfile (effectType = Bloom|DepthOfField|Tonemapping|Vignette|ColorAdjustments, or generic parameters JSON).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, MutatesAssets = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            Params = new[]
            {
                "name", "entityId", "instanceId", "path",
                "profilePath", "isGlobal", "priority", "blendDistance", "weight",
                "componentType", "effectType", "parameters",
                // Post-process preset parameters
                "intensity", "threshold", "scatter", "tint",
                "mode", "focusDistance", "gaussianStart", "gaussianEnd",
                "smoothness", "color", "center", "rounded",
                "postExposure", "contrast", "colorFilter", "hueShift", "saturation"
            },
            Outputs = new[] { "success" })]
        [SkillAction("set_override",
            "Set one parameter (parameterName + value) or multiple parameters (items JSON array of {parameterName, value, overrideState}) on a VolumeComponent / post-process effect override. Pass autoAdd=true to add the component if absent.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            Params = new[] { "profilePath", "componentType", "effectType", "parameterName", "value", "overrideState", "autoAdd", "postProcessOnly", "items" },
            RequiredParams = new[] { "profilePath" },
            RequiresInput = new[] { "profilePath" },
            Outputs = new[] { "success" })]
        [SkillAction("list",
            "List supported VolumeComponent types / post-processing effects for the active SRP pipeline (or list scene Volume GameObjects when sceneVolumes=true).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.core" },
            Params = new[] { "includePostProcess", "postProcessOnly", "sceneVolumes", "limit" },
            Outputs = new[] { "pipeline", "count", "components", "effects", "volumes" })]
        public static object ManageVolume(
            [SkillParam("Action to perform: create, create_profile, get_info, add_component, remove_component, patch, set_override, or list.")]
            string action,
            [SkillParam("GameObject name (create/get_info/patch) or VolumeProfile name (create_profile).")]
            string name = null,
            [SkillParam("Exact entityId of target scene Volume GameObject (preferred when known).")]
            string entityId = null,
            int instanceId = 0,
            [SkillParam("Scene hierarchy path of target Volume GameObject.")]
            string path = null,
            [SkillParam("Save asset path for create_profile (defaults to Assets/<name>.asset).")]
            string savePath = null,
            [SkillParam("Project path to a VolumeProfile .asset.")]
            string profilePath = null,
            [SkillParam("True for Global Volume, false for Local Volume with BoxCollider trigger.")]
            bool? isGlobal = null,
            float x = 0f, float y = 0f, float z = 0f,
            float? priority = null,
            float? blendDistance = null,
            float? weight = null,
            [SkillParam("VolumeComponent type name (e.g. Bloom, Tonemapping, Vignette, DepthOfField, ColorAdjustments).")]
            string componentType = null,
            [SkillParam("Alias for componentType when targeting post-processing effects (Bloom, DepthOfField, Tonemapping, Vignette, ColorAdjustments, etc.).")]
            string effectType = null,
            [SkillParam("Set all parameter overrides active when adding a VolumeComponent (default true).")]
            bool overrides = true,
            [SkillParam("Restrict lookup/listing to post-processing effects only.")]
            bool postProcessOnly = false,
            [SkillParam("Include post-processing components in action='list' (default true).")]
            bool includePostProcess = true,
            [SkillParam("Set true on action='list' to list Volume components in the current scene instead of component types.")]
            bool sceneVolumes = false,
            [SkillParam("Max entries returned when listing scene volumes (default 50).")]
            int limit = 50,
            [SkillParam("Exact VolumeParameter field name from volume (action='get_info').")]
            string parameterName = null,
            [SkillParam("Value to assign on set_override.")]
            object value = null,
            [SkillParam("Parameter overrideState on set_override (default true).")]
            bool? overrideState = true,
            [SkillParam("Auto-add the VolumeComponent to the profile if not already present on set_override.")]
            bool autoAdd = false,
            [SkillParam("JSON object {paramName: value} for patching arbitrary VolumeComponent parameters on action='patch'.")]
            string parameters = null,
            // Post-process preset params for action='patch'
            float? intensity = null,
            float? threshold = null,
            float? scatter = null,
            string tint = null,
            string mode = null,
            float? focusDistance = null,
            float? gaussianStart = null,
            float? gaussianEnd = null,
            float? smoothness = null,
            string color = null,
            string center = null,
            bool? rounded = null,
            float? postExposure = null,
            float? contrast = null,
            string colorFilter = null,
            float? hueShift = null,
            float? saturation = null,
            [SkillParam("JSON array of {parameterName, value, overrideState?} for batch set_override.")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

#if !SRP_CORE
            return RenderPipelineSkillsCommon.NoSRP();
#else
            var resolvedType = !string.IsNullOrWhiteSpace(componentType) ? componentType : effectType;
            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return CreateVolume(string.IsNullOrWhiteSpace(name) ? "Global Volume" : name, isGlobal ?? true, profilePath, x, y, z, priority ?? 0f, blendDistance ?? 5f, weight ?? 1f);
                case "create_profile":
                    return CreateProfile(name, savePath);
                case "get_info":
                    return GetInfo(profilePath, resolvedType, postProcessOnly, name, instanceId, path, entityId);
                case "add_component":
                    return AddComponent(profilePath, resolvedType, overrides, postProcessOnly);
                case "remove_component":
                    return RemoveComponent(profilePath, resolvedType, postProcessOnly);
                case "patch":
                    return PatchVolumeOrEffect(name, instanceId, path, entityId, profilePath, isGlobal, priority, blendDistance, weight,
                        resolvedType, parameters, intensity, threshold, scatter, tint, mode, focusDistance, gaussianStart, gaussianEnd,
                        smoothness, color, center, rounded, postExposure, contrast, colorFilter, hueShift, saturation);
                case "set_override":
                    return !string.IsNullOrEmpty(items)
                        ? SetOverrideBatch(profilePath, resolvedType, autoAdd || postProcessOnly, postProcessOnly, items)
                        : SetOverrideSingle(profilePath, resolvedType, parameterName, value, overrideState, autoAdd || postProcessOnly, postProcessOnly);
                case "list":
                    return ListVolumesOrTypes(includePostProcess, postProcessOnly, sceneVolumes, limit);
                default:
                    return new
                    {
                        error = $"Unknown volume action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
#endif
        }

        #endregion

#if SRP_CORE
        #region SRP Implementation

        private static object CreateProfile(string name, string savePath)
        {
            if (Validate.Required(name, "name") is object err) return err;

            var resolvedPath = RenderPipelineSkillsCommon.ResolveAssetSavePath(savePath, name);
            if (Validate.SafePath(resolvedPath, "savePath") is object pathErr) return pathErr;
            if (File.Exists(resolvedPath))
                return new { error = $"Asset already exists: {resolvedPath}" };

            RenderPipelineSkillsCommon.EnsureAssetFolderExists(resolvedPath);

            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = name;
            AssetDatabase.CreateAsset(profile, resolvedPath);
            AssetDatabase.SaveAssets();
            WorkflowManager.SnapshotCreatedAsset(profile);

            return new
            {
                success = true,
                name,
                path = resolvedPath,
                entityId = UnityObjectIdUtility.GetEntityId(profile),
                instanceId = UnityObjectIdUtility.GetObjectId(profile),
                componentCount = profile.components.Count
            };
        }

        private static object CreateVolume(string name, bool isGlobal, string profilePath, float x, float y, float z, float priority, float blendDistance, float weight)
        {
            VolumeProfile profile = null;
            if (!string.IsNullOrWhiteSpace(profilePath))
            {
                if (Validate.SafePath(profilePath, "profilePath") is object pathErr) return pathErr;
                profile = RenderPipelineSkillsCommon.LoadVolumeProfile(profilePath);
                if (profile == null)
                    return new { error = $"VolumeProfile not found: {profilePath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            }

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create Volume");
            var volume = go.AddComponent<Volume>();
            go.transform.position = new Vector3(x, y, z);
            volume.isGlobal = isGlobal;
            volume.priority = priority;
            volume.blendDistance = isGlobal ? 0f : blendDistance;
            volume.weight = weight;
            volume.sharedProfile = profile;

            if (!isGlobal && go.GetComponent<Collider>() == null)
            {
                var collider = go.AddComponent<BoxCollider>();
                collider.size = Vector3.one * 10f;
                collider.isTrigger = true;
            }

            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go),
                isGlobal,
                priority = volume.priority,
                blendDistance = volume.blendDistance,
                weight = volume.weight,
                profilePath = profile != null ? AssetDatabase.GetAssetPath(profile) : null
            };
        }

        private static object GetInfo(string profilePath, string componentType, bool postProcessOnly, string name, int instanceId, string path, string entityId)
        {
            if (!string.IsNullOrWhiteSpace(profilePath))
            {
                if (!string.IsNullOrWhiteSpace(componentType))
                {
                    var descriptorResult = ResolveDescriptor(componentType, postProcessOnly);
                    if (descriptorResult.error != null) return descriptorResult.error;

                    var profileResult = RenderPipelineSkillsCommon.LoadProfileOrError(profilePath);
                    if (profileResult.error != null) return profileResult.error;

                    if (!profileResult.profile.TryGet(descriptorResult.type, out VolumeComponent component))
                        return new { error = $"Component '{descriptorResult.name}' not found in profile {profilePath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

                    return new
                    {
                        success = true,
                        profilePath,
                        componentType = descriptorResult.name,
                        effectType = descriptorResult.name,
                        component = RenderPipelineSkillsCommon.DescribeVolumeComponent(component)
                    };
                }

                var loaded = RenderPipelineSkillsCommon.LoadProfileOrError(profilePath);
                if (loaded.error != null) return loaded.error;
                var components = loaded.profile.components
                    .Where(c => c != null)
                    .Select(RenderPipelineSkillsCommon.DescribeVolumeComponent)
                    .ToArray();
                return new
                {
                    success = true,
                    profilePath,
                    name = loaded.profile.name,
                    componentCount = components.Length,
                    components
                };
            }

            var (go, goErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (goErr != null) return goErr;
            var volume = go.GetComponent<Volume>();
            if (volume == null)
                return new { error = $"No Volume component on {go.name}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var sharedProfile = volume.sharedProfile;
            return new
            {
                success = true,
                gameObject = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go),
                isGlobal = volume.isGlobal,
                priority = volume.priority,
                blendDistance = volume.blendDistance,
                weight = volume.weight,
                profilePath = sharedProfile != null ? AssetDatabase.GetAssetPath(sharedProfile) : null,
                components = sharedProfile != null
                    ? sharedProfile.components.Where(c => c != null).Select(c => c.GetType().Name).ToArray()
                    : Array.Empty<string>()
            };
        }

        private static object AddComponent(string profilePath, string componentType, bool overrides, bool postProcessOnly)
        {
            var descriptorResult = ResolveDescriptor(componentType, postProcessOnly);
            if (descriptorResult.error != null) return descriptorResult.error;

            var profileResult = RenderPipelineSkillsCommon.LoadProfileOrError(profilePath);
            if (profileResult.error != null) return profileResult.error;

            var profile = profileResult.profile;
            if (profile.Has(descriptorResult.type))
            {
                profile.TryGet(descriptorResult.type, out VolumeComponent existing);
                return new
                {
                    success = true,
                    alreadyExists = true,
                    componentType = descriptorResult.name,
                    effectType = descriptorResult.name,
                    profilePath,
                    component = existing != null ? RenderPipelineSkillsCommon.DescribeVolumeComponent(existing) : null
                };
            }

            WorkflowManager.SnapshotObject(profile);
            Undo.RegisterCompleteObjectUndo(profile, "Add Volume Component");
            var component = RenderPipelineSkillsCommon.GetOrAddVolumeComponent(profile, descriptorResult.type, overrides);
            RenderPipelineSkillsCommon.MarkDirty(profile);

            return new
            {
                success = true,
                componentType = descriptorResult.name,
                effectType = descriptorResult.name,
                profilePath,
                component = RenderPipelineSkillsCommon.DescribeVolumeComponent(component)
            };
        }

        private static object RemoveComponent(string profilePath, string componentType, bool postProcessOnly)
        {
            var descriptorResult = ResolveDescriptor(componentType, postProcessOnly);
            if (descriptorResult.error != null) return descriptorResult.error;

            var profileResult = RenderPipelineSkillsCommon.LoadProfileOrError(profilePath);
            if (profileResult.error != null) return profileResult.error;

            var profile = profileResult.profile;
            if (!profile.TryGet(descriptorResult.type, out VolumeComponent component))
                return new { error = $"Component '{descriptorResult.name}' not found in profile {profilePath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            WorkflowManager.SnapshotObject(profile);
            Undo.RegisterCompleteObjectUndo(profile, "Remove Volume Component");
            profile.Remove(descriptorResult.type);
            if (component != null)
                Undo.DestroyObjectImmediate(component);
            RenderPipelineSkillsCommon.MarkDirty(profile);

            return new
            {
                success = true,
                componentType = descriptorResult.name,
                effectType = descriptorResult.name,
                profilePath
            };
        }

        private static object PatchVolumeOrEffect(
            string name, int instanceId, string path, string entityId,
            string profilePath, bool? isGlobal, float? priority, float? blendDistance, float? weight,
            string componentType, string parameters,
            float? intensity, float? threshold, float? scatter, string tint,
            string mode, float? focusDistance, float? gaussianStart, float? gaussianEnd,
            float? smoothness, string color, string center, bool? rounded,
            float? postExposure, float? contrast, string colorFilter, float? hueShift, float? saturation)
        {
            bool hasGameObjectLocator = !string.IsNullOrWhiteSpace(name) || instanceId != 0 ||
                                        !string.IsNullOrWhiteSpace(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);

            // Scene Volume GameObject patch (assign profile / update Volume component fields)
            if (hasGameObjectLocator && string.IsNullOrWhiteSpace(componentType))
            {
                VolumeProfile newProfile = null;
                if (!string.IsNullOrWhiteSpace(profilePath))
                {
                    if (Validate.SafePath(profilePath, "profilePath") is object pathErr) return pathErr;
                    newProfile = RenderPipelineSkillsCommon.LoadVolumeProfile(profilePath);
                    if (newProfile == null)
                        return new { error = $"VolumeProfile not found: {profilePath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
                }

                var (go, goErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
                if (goErr != null) return goErr;

                var volume = go.GetComponent<Volume>();
                if (volume == null)
                    return new { error = $"No Volume component on {go.name}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

                WorkflowManager.SnapshotObject(volume);
                Undo.RecordObject(volume, "Patch Volume");
                if (newProfile != null) volume.sharedProfile = newProfile;
                if (isGlobal.HasValue) volume.isGlobal = isGlobal.Value;
                if (priority.HasValue) volume.priority = priority.Value;
                if (blendDistance.HasValue) volume.blendDistance = blendDistance.Value;
                if (weight.HasValue) volume.weight = weight.Value;
                EditorUtility.SetDirty(volume);

                return new
                {
                    success = true,
                    gameObject = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    profilePath = volume.sharedProfile != null ? AssetDatabase.GetAssetPath(volume.sharedProfile) : null,
                    isGlobal = volume.isGlobal,
                    priority = volume.priority,
                    blendDistance = volume.blendDistance,
                    weight = volume.weight
                };
            }

            if (Validate.Required(profilePath, "profilePath") is object profErr) return profErr;

            // High-level post-process presets or generic parameter map on VolumeProfile
            var normalizedEffect = (componentType ?? string.Empty).Replace(" ", string.Empty).Trim().ToLowerInvariant();

            if (!string.IsNullOrWhiteSpace(parameters))
            {
                if (Validate.Required(componentType, "componentType") is object typeErr) return typeErr;
                JObject paramObj;
                try { paramObj = JObject.Parse(parameters); }
                catch (Exception ex) { return new { error = $"Invalid parameters JSON: {ex.Message}", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "parameters" }; }

                var descriptorResult = ResolveDescriptor(componentType, postProcessOnly: false);
                if (descriptorResult.error != null) return descriptorResult.error;
                var profileResult = RenderPipelineSkillsCommon.LoadProfileOrError(profilePath);
                if (profileResult.error != null) return profileResult.error;

                var comp = RenderPipelineSkillsCommon.GetOrAddVolumeComponent(profileResult.profile, descriptorResult.type, true);
                WorkflowManager.SnapshotObject(comp);
                Undo.RegisterCompleteObjectUndo(comp, "Patch Volume Component");

                foreach (var prop in paramObj.Properties())
                {
                    if (!RenderPipelineSkillsCommon.TrySetVolumeParameter(comp, prop.Name, prop.Value, true, out var setErr))
                        return new { error = setErr, parameter = prop.Name };
                }

                RenderPipelineSkillsCommon.MarkDirty(profileResult.profile);
                return new
                {
                    success = true,
                    profilePath,
                    componentType = descriptorResult.name,
                    effectType = descriptorResult.name,
                    component = RenderPipelineSkillsCommon.DescribeVolumeComponent(comp)
                };
            }

            switch (normalizedEffect)
            {
                case "bloom":
                    return PostProcessSkills.SetBloom(profilePath, intensity, threshold, scatter, tint);
                case "depthoffield":
                case "dof":
                    return PostProcessSkills.SetDepthOfField(profilePath, mode, focusDistance, gaussianStart, gaussianEnd);
                case "tonemapping":
                    return PostProcessSkills.SetTonemapping(profilePath, mode);
                case "vignette":
                    return PostProcessSkills.SetVignette(profilePath, intensity, smoothness, color, center, rounded);
                case "coloradjustments":
                    return PostProcessSkills.SetColorAdjustments(profilePath, postExposure, contrast, colorFilter, hueShift, saturation);
                default:
                    return new
                    {
                        error = "Specify either a scene Volume target (name/entityId/instanceId/path) to assign profilePath/volume fields, or profilePath + effectType (Bloom, DepthOfField, Tonemapping, Vignette, ColorAdjustments) / parameters JSON.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        validValues = new[] { "Bloom", "DepthOfField", "Tonemapping", "Vignette", "ColorAdjustments" }
                    };
            }
        }

        private static object SetOverrideSingle(string profilePath, string componentType, string parameterName, object value, bool? overrideState, bool autoAdd, bool postProcessOnly)
        {
            if (Validate.Required(parameterName, "parameterName") is object paramErr) return paramErr;
            var componentResult = GetOrAddProfileComponent(profilePath, componentType, autoAdd, postProcessOnly);
            if (componentResult.error != null) return componentResult.error;

            WorkflowManager.SnapshotObject(componentResult.component);
            Undo.RegisterCompleteObjectUndo(componentResult.component, "Set Volume Parameter");

            if (!RenderPipelineSkillsCommon.TrySetVolumeParameter(componentResult.component, parameterName, value, overrideState, out var error))
                return new { error };

            RenderPipelineSkillsCommon.MarkDirty(componentResult.profile);
            return new
            {
                success = true,
                profilePath,
                componentType = componentResult.componentType,
                effectType = componentResult.componentType,
                parameterName,
                value = RenderPipelineSkillsCommon.GetVolumeParameterValue(componentResult.component, parameterName),
                component = RenderPipelineSkillsCommon.DescribeVolumeComponent(componentResult.component)
            };
        }

        private static object SetOverrideBatch(string profilePath, string componentType, bool autoAdd, bool postProcessOnly, string items)
        {
            if (Validate.RequiredJsonArray(items, "items") is object err) return err;

            var componentResult = GetOrAddProfileComponent(profilePath, componentType, autoAdd, postProcessOnly);
            if (componentResult.error != null) return componentResult.error;

            WorkflowManager.SnapshotObject(componentResult.component);
            Undo.RegisterCompleteObjectUndo(componentResult.component, "Set Volume Parameters");

            var result = BatchExecutor.Execute<VolumeParameterBatchItem>(items, item =>
            {
                if (Validate.Required(item.parameterName, "parameterName") is object itemErr)
                    throw new ArgumentException(SkillResultHelper.TryGetError(itemErr, out var message) ? message : "parameterName is required");

                if (!RenderPipelineSkillsCommon.TrySetVolumeParameter(componentResult.component, item.parameterName, item.value, item.overrideState ?? true, out var conversionError))
                    throw new ArgumentException(conversionError);

                return new
                {
                    success = true,
                    parameterName = item.parameterName,
                    value = RenderPipelineSkillsCommon.GetVolumeParameterValue(componentResult.component, item.parameterName)
                };
            }, item => item.parameterName);

            RenderPipelineSkillsCommon.MarkDirty(componentResult.profile);
            return result;
        }

        private static object ListVolumesOrTypes(bool includePostProcess, bool postProcessOnly, bool sceneVolumes, int limit)
        {
            if (sceneVolumes)
            {
                var volumes = FindHelper.FindAll<Volume>()
                    .Take(Math.Max(1, limit))
                    .Select(v => new
                    {
                        name = v.gameObject.name,
                        entityId = UnityObjectIdUtility.GetEntityId(v.gameObject),
                        instanceId = UnityObjectIdUtility.GetObjectId(v.gameObject),
                        path = GameObjectFinder.GetPath(v.gameObject),
                        isGlobal = v.isGlobal,
                        priority = v.priority,
                        weight = v.weight,
                        profilePath = v.sharedProfile != null ? AssetDatabase.GetAssetPath(v.sharedProfile) : null
                    }).ToArray();

                return new { success = true, count = volumes.Length, volumes };
            }

            var pipeline = RenderPipelineSkillsCommon.DetectPipeline();
            if (pipeline == RenderPipelineSupport.BuiltIn)
                return new { error = "Built-in Render Pipeline does not support the SRP Volume workflow used by these skills." };

            if (postProcessOnly)
            {
                var effects = RenderPipelineSkillsCommon.GetVolumeComponentRegistry(postProcessOnly: true)
                    .Select(x => new { name = x.Name, pipeline = x.Pipeline.ToString(), group = x.Group })
                    .ToArray();
                return new { success = true, pipeline = pipeline.ToString(), count = effects.Length, effects, components = effects };
            }

            var components = RenderPipelineSkillsCommon.GetVolumeComponentRegistry()
                .Where(x => includePostProcess || !x.IsPostProcess)
                .Select(x => new
                {
                    name = x.Name,
                    pipeline = x.Pipeline.ToString(),
                    group = x.Group,
                    isPostProcess = x.IsPostProcess
                })
                .ToArray();

            return new { success = true, pipeline = pipeline.ToString(), count = components.Length, components };
        }

        private static (string name, Type type, object error) ResolveDescriptor(string componentType, bool postProcessOnly)
        {
            if (Validate.Required(componentType, "componentType") is object err) return (null, null, err);

            var descriptor = RenderPipelineSkillsCommon.FindVolumeComponent(componentType, postProcessOnly: postProcessOnly);
            if (descriptor == null)
            {
                return (null, null, new
                {
                    error = $"Unsupported VolumeComponent '{componentType}'. Use volume (action='list') to inspect supported values."
                });
            }

            return (descriptor.Name, descriptor.Type, null);
        }

        private static (VolumeProfile profile, VolumeComponent component, string componentType, object error) GetOrAddProfileComponent(string profilePath, string componentType, bool autoAdd, bool postProcessOnly)
        {
            var descriptorResult = ResolveDescriptor(componentType, postProcessOnly);
            if (descriptorResult.error != null) return (null, null, null, descriptorResult.error);

            var profileResult = RenderPipelineSkillsCommon.LoadProfileOrError(profilePath);
            if (profileResult.error != null) return (null, null, null, profileResult.error);

            if (!profileResult.profile.TryGet(descriptorResult.type, out VolumeComponent component))
            {
                if (!autoAdd)
                {
                    return (null, null, null, new
                    {
                        error = $"Component '{descriptorResult.name}' not found in profile {profilePath}",
                        errorCode = SkillErrorCode.TargetNotFound.ToWireString()
                    });
                }
                component = RenderPipelineSkillsCommon.GetOrAddVolumeComponent(profileResult.profile, descriptorResult.type, true);
                RenderPipelineSkillsCommon.MarkDirty(profileResult.profile);
            }

            return (profileResult.profile, component, descriptorResult.name, null);
        }

        private sealed class VolumeParameterBatchItem
        {
            public string parameterName { get; set; }
            public object value { get; set; }
            public bool? overrideState { get; set; }
        }

        #endregion
#endif
    }
}

// Producer:Betsy
