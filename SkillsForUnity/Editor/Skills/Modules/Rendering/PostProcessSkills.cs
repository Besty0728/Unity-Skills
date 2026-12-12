using System;
using System.Linq;
using System.Reflection;
using UnityEditor;

#if SRP_CORE
using UnityEngine.Rendering;
#endif

namespace UnitySkills
{
    /// <summary>
    /// Internal SRP post-processing preset helpers invoked by the consolidated <c>volume</c> skill.
    /// Compiles to <see cref="RenderPipelineSkillsCommon.NoSRP"/> stubs when
    /// <c>com.unity.render-pipelines.core</c> is not installed.
    /// </summary>
    internal static class PostProcessSkills
    {
#if !SRP_CORE
        internal static object SetBloom(string profilePath, float? intensity = null, float? threshold = null, float? scatter = null, string tint = null) =>
            RenderPipelineSkillsCommon.NoSRP();

        internal static object SetDepthOfField(string profilePath, string mode = null, float? focusDistance = null, float? gaussianStart = null, float? gaussianEnd = null) =>
            RenderPipelineSkillsCommon.NoSRP();

        internal static object SetTonemapping(string profilePath, string mode = null) =>
            RenderPipelineSkillsCommon.NoSRP();

        internal static object SetVignette(string profilePath, float? intensity = null, float? smoothness = null, string color = null, string center = null, bool? rounded = null) =>
            RenderPipelineSkillsCommon.NoSRP();

        internal static object SetColorAdjustments(string profilePath, float? postExposure = null, float? contrast = null, string colorFilter = null, float? hueShift = null, float? saturation = null) =>
            RenderPipelineSkillsCommon.NoSRP();
#else
        internal static object SetBloom(string profilePath, float? intensity = null, float? threshold = null, float? scatter = null, string tint = null)
        {
            var result = GetOrAddEffect(profilePath, "Bloom", overrides: true);
            if (result.error != null) return result.error;

            if (intensity.HasValue && !SetParameter(result.component, result.profile, intensity.Value, out var e1, "intensity")) return new { error = e1 };
            if (threshold.HasValue && !SetParameter(result.component, result.profile, threshold.Value, out var e2, "threshold")) return new { error = e2 };
            if (scatter.HasValue && !SetParameter(result.component, result.profile, scatter.Value, out var e3, "scatter")) return new { error = e3 };
            if (!string.IsNullOrWhiteSpace(tint) && !SetParameter(result.component, result.profile, tint, out var e4, "tint")) return new { error = e4 };

            return EffectResponse(profilePath, result.descriptor.Name, result.component);
        }

        internal static object SetDepthOfField(string profilePath, string mode = null, float? focusDistance = null, float? gaussianStart = null, float? gaussianEnd = null)
        {
            var result = GetOrAddEffect(profilePath, "DepthOfField", overrides: true);
            if (result.error != null) return result.error;

            if (!string.IsNullOrWhiteSpace(mode))
            {
                if (ValidateModeParameter(result.component, mode, "mode", "focusMode") is object modeErr) return modeErr;
                if (!SetParameter(result.component, result.profile, mode, out var e1, "mode", "focusMode")) return new { error = e1 };
            }
            if (focusDistance.HasValue && !SetParameter(result.component, result.profile, focusDistance.Value, out var e2, "focusDistance")) return new { error = e2 };
            if (gaussianStart.HasValue && !SetParameter(result.component, result.profile, gaussianStart.Value, out var e3, "gaussianStart", "nearFocusStart")) return new { error = e3 };
            if (gaussianEnd.HasValue && !SetParameter(result.component, result.profile, gaussianEnd.Value, out var e4, "gaussianEnd", "farFocusStart")) return new { error = e4 };

            return EffectResponse(profilePath, result.descriptor.Name, result.component);
        }

        internal static object SetTonemapping(string profilePath, string mode = null)
        {
            var result = GetOrAddEffect(profilePath, "Tonemapping", overrides: true);
            if (result.error != null) return result.error;

            if (!string.IsNullOrWhiteSpace(mode))
            {
                if (ValidateModeParameter(result.component, mode, "mode") is object modeErr) return modeErr;
                if (!SetParameter(result.component, result.profile, mode, out var e1, "mode")) return new { error = e1 };
            }
            return EffectResponse(profilePath, result.descriptor.Name, result.component);
        }

        internal static object SetVignette(string profilePath, float? intensity = null, float? smoothness = null, string color = null, string center = null, bool? rounded = null)
        {
            var result = GetOrAddEffect(profilePath, "Vignette", overrides: true);
            if (result.error != null) return result.error;

            if (intensity.HasValue && !SetParameter(result.component, result.profile, intensity.Value, out var e1, "intensity")) return new { error = e1 };
            if (smoothness.HasValue && !SetParameter(result.component, result.profile, smoothness.Value, out var e2, "smoothness")) return new { error = e2 };
            if (!string.IsNullOrWhiteSpace(color) && !SetParameter(result.component, result.profile, color, out var e3, "color")) return new { error = e3 };
            if (!string.IsNullOrWhiteSpace(center) && !SetParameter(result.component, result.profile, center, out var e4, "center")) return new { error = e4 };
            if (rounded.HasValue && !SetParameter(result.component, result.profile, rounded.Value, out var e5, "rounded")) return new { error = e5 };

            return EffectResponse(profilePath, result.descriptor.Name, result.component);
        }

        internal static object SetColorAdjustments(string profilePath, float? postExposure = null, float? contrast = null, string colorFilter = null, float? hueShift = null, float? saturation = null)
        {
            var result = GetOrAddEffect(profilePath, "ColorAdjustments", overrides: true);
            if (result.error != null) return result.error;

            if (postExposure.HasValue && !SetParameter(result.component, result.profile, postExposure.Value, out var e1, "postExposure")) return new { error = e1 };
            if (contrast.HasValue && !SetParameter(result.component, result.profile, contrast.Value, out var e2, "contrast")) return new { error = e2 };
            if (!string.IsNullOrWhiteSpace(colorFilter) && !SetParameter(result.component, result.profile, colorFilter, out var e3, "colorFilter")) return new { error = e3 };
            if (hueShift.HasValue && !SetParameter(result.component, result.profile, hueShift.Value, out var e4, "hueShift")) return new { error = e4 };
            if (saturation.HasValue && !SetParameter(result.component, result.profile, saturation.Value, out var e5, "saturation")) return new { error = e5 };

            return EffectResponse(profilePath, result.descriptor.Name, result.component);
        }

        private static object ValidateModeParameter(VolumeComponent component, string value, params string[] parameterNames)
        {
            if (component == null || string.IsNullOrWhiteSpace(value))
                return null;

            foreach (var parameterName in parameterNames)
            {
                var field = component.GetType()
                    .GetFields(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(f => string.Equals(f.Name, parameterName, StringComparison.OrdinalIgnoreCase));
                if (field == null) continue;

                if (!(field.GetValue(component) is VolumeParameter parameter))
                    return null;

                var valueType = RenderPipelineSkillsCommon.GetVolumeParameterValueType(parameter);
                if (valueType == null || !valueType.IsEnum)
                    return null;

                var validValues = Enum.GetNames(valueType);
                if (validValues.Any(name => string.Equals(name, value, StringComparison.OrdinalIgnoreCase)))
                    return null;

                return SkillParamUtil.InvalidValueError(value, "mode", validValues);
            }

            return null;
        }

        private static bool SetParameter(VolumeComponent component, VolumeProfile profile, object value, out string error, params string[] parameterNames)
        {
            WorkflowManager.SnapshotObject(component);
            Undo.RegisterCompleteObjectUndo(component, "Set Post Process Parameter");

            foreach (var parameterName in parameterNames)
            {
                if (RenderPipelineSkillsCommon.TrySetVolumeParameter(component, parameterName, value, true, out _))
                {
                    RenderPipelineSkillsCommon.MarkDirty(profile);
                    error = null;
                    return true;
                }
            }

            error = $"None of the parameters matched: {string.Join(", ", parameterNames)}";
            return false;
        }

        private static object EffectResponse(string profilePath, string effectType, VolumeComponent component)
        {
            return new
            {
                success = true,
                profilePath,
                componentType = effectType,
                effectType,
                component = RenderPipelineSkillsCommon.DescribeVolumeComponent(component)
            };
        }

        private static (VolumeProfile profile, VolumeComponent component, VolumeComponentDescriptor descriptor, object error) GetOrAddEffect(string profilePath, string effectType, bool overrides)
        {
            if (Validate.Required(effectType, "effectType") is object err) return (null, null, null, err);

            var descriptor = RenderPipelineSkillsCommon.FindVolumeComponent(effectType, postProcessOnly: true);
            if (descriptor == null)
            {
                return (null, null, null, new
                {
                    error = $"Unsupported post-process effect '{effectType}'. Use volume (action='list', postProcessOnly=true) to inspect supported values."
                });
            }

            var profileResult = RenderPipelineSkillsCommon.LoadProfileOrError(profilePath);
            if (profileResult.error != null) return (null, null, null, profileResult.error);

            var component = RenderPipelineSkillsCommon.GetOrAddVolumeComponent(profileResult.profile, descriptor.Type, overrides);
            RenderPipelineSkillsCommon.MarkDirty(profileResult.profile);
            return (profileResult.profile, component, descriptor, null);
        }
#endif
    }
}

// Producer:Betsy
