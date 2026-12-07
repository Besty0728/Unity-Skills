using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

#if URP
using UnityEngine.Rendering.Universal;
#endif

namespace UnitySkills
{
    /// <summary>
    /// Internal URP asset and Renderer Feature helpers invoked by the consolidated <c>graphics</c>
    /// and <c>decal</c> skills. Compiles to <see cref="RenderPipelineSkillsCommon.NoURP"/> stubs
    /// when <c>com.unity.render-pipelines.universal</c> is not installed.
    /// </summary>
    internal static class URPSkills
    {
#if !URP
        internal static object GetInfo(string assetPath = null) => RenderPipelineSkillsCommon.NoURP();

        internal static object SetAssetSettings(
            string assetPath = null,
            bool? supportsHDR = null,
            int? msaaSampleCount = null,
            float? renderScale = null,
            bool? supportsMainLightShadows = null,
            bool? supportsAdditionalLightShadows = null,
            bool? supportsCameraDepthTexture = null,
            bool? supportsCameraOpaqueTexture = null,
            float? shadowDistance = null) => RenderPipelineSkillsCommon.NoURP();

        internal static object ListRenderers(string assetPath = null) => RenderPipelineSkillsCommon.NoURP();

        internal static object ListRendererFeatures(string assetPath = null, int rendererIndex = -1, string rendererDataPath = null) =>
            RenderPipelineSkillsCommon.NoURP();

        internal static object AddRendererFeature(string featureType, string assetPath = null, int rendererIndex = -1, string rendererDataPath = null, string featureName = null, bool active = true) =>
            RenderPipelineSkillsCommon.NoURP();

        internal static object RemoveRendererFeature(string assetPath = null, int rendererIndex = -1, string rendererDataPath = null, int featureIndex = -1, string featureName = null, string featureType = null) =>
            RenderPipelineSkillsCommon.NoURP();

        internal static object SetRendererFeatureActive(bool active, string assetPath = null, int rendererIndex = -1, string rendererDataPath = null, int featureIndex = -1, string featureName = null, string featureType = null) =>
            RenderPipelineSkillsCommon.NoURP();

        internal static object EnsureRendererFeature(string featureType, string assetPath = null, int rendererIndex = -1, string rendererDataPath = null, string featureName = null, bool active = true) =>
            RenderPipelineSkillsCommon.NoURP();
#else
        internal static object GetInfo(string assetPath = null)
        {
            var asset = LoadAssetOrError(assetPath, out var error);
            if (error != null) return error;

            return new
            {
                success = true,
                asset = DescribeURPAsset(asset),
                renderers = GetRendererInfos(asset),
                creatableRendererFeatures = URPRendererFeatureHelper.GetCreatableFeatures()
                    .Select(x => new { name = x.Name, notes = x.Notes })
                    .ToArray()
            };
        }

        internal static object SetAssetSettings(
            string assetPath = null,
            bool? supportsHDR = null,
            int? msaaSampleCount = null,
            float? renderScale = null,
            bool? supportsMainLightShadows = null,
            bool? supportsAdditionalLightShadows = null,
            bool? supportsCameraDepthTexture = null,
            bool? supportsCameraOpaqueTexture = null,
            float? shadowDistance = null)
        {
            var asset = LoadAssetOrError(assetPath, out var error);
            if (error != null) return error;

            if (msaaSampleCount.HasValue)
            {
                var msaa = msaaSampleCount.Value;
                if (msaa != 1 && msaa != 2 && msaa != 4 && msaa != 8)
                    return SkillParamUtil.InvalidValueError(msaa.ToString(), "msaaSampleCount", new[] { "1", "2", "4", "8" });
            }
            if (renderScale.HasValue)
            {
                var scale = renderScale.Value;
                if (scale < UniversalRenderPipeline.minRenderScale || scale > UniversalRenderPipeline.maxRenderScale)
                    return SkillParamUtil.InvalidValueError(SkillParamUtil.FormatFloatR(scale), "renderScale",
                        new[] { $"{SkillParamUtil.FormatFloatR(UniversalRenderPipeline.minRenderScale)}-{SkillParamUtil.FormatFloatR(UniversalRenderPipeline.maxRenderScale)}" });
            }
            if (shadowDistance.HasValue && shadowDistance.Value < 0f)
                return SkillParamUtil.InvalidValueError(SkillParamUtil.FormatFloatR(shadowDistance.Value), "shadowDistance", new[] { ">= 0" });

            var serializedObject = new SerializedObject(asset);
            var missing = new List<string>();
            SetIfProvided(serializedObject, "m_SupportsHDR", supportsHDR, "supportsHDR", missing);
            SetIfProvided(serializedObject, "m_MSAA", msaaSampleCount, "msaaSampleCount", missing);
            SetIfProvided(serializedObject, "m_RenderScale", renderScale, "renderScale", missing);
            SetIfProvided(serializedObject, "m_MainLightShadowsSupported", supportsMainLightShadows, "supportsMainLightShadows", missing);
            SetIfProvided(serializedObject, "m_AdditionalLightShadowsSupported", supportsAdditionalLightShadows, "supportsAdditionalLightShadows", missing);
            SetIfProvided(serializedObject, "m_RequireDepthTexture", supportsCameraDepthTexture, "supportsCameraDepthTexture", missing);
            SetIfProvided(serializedObject, "m_RequireOpaqueTexture", supportsCameraOpaqueTexture, "supportsCameraOpaqueTexture", missing);
            SetIfProvided(serializedObject, "m_ShadowDistance", shadowDistance, "shadowDistance", missing);
            if (missing.Count > 0)
                return new { error = $"This URP version's asset has no serialized field for {string.Join(", ", missing)}; nothing was changed." };

            WorkflowManager.SnapshotObject(asset);
            Undo.RegisterCompleteObjectUndo(asset, "Modify URP Asset Settings");
            serializedObject.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            return new
            {
                success = true,
                asset = DescribeURPAsset(asset)
            };
        }

        internal static object ListRenderers(string assetPath = null)
        {
            var asset = LoadAssetOrError(assetPath, out var error);
            if (error != null) return error;

            var renderers = GetRendererInfos(asset);
            return new
            {
                success = true,
                count = renderers.Length,
                defaultRendererIndex = URPRendererFeatureHelper.GetDefaultRendererIndex(asset),
                renderers
            };
        }

        internal static object ListRendererFeatures(string assetPath = null, int rendererIndex = -1, string rendererDataPath = null)
        {
            var asset = LoadAssetOrError(assetPath, out var error);
            if (error != null) return error;

            if (!URPRendererFeatureHelper.TryGetRendererData(asset, rendererIndex, rendererDataPath, out var rendererData, out var resolvedIndex, out var resolveError))
                return new { error = resolveError };

            var features = rendererData.rendererFeatures
                .Select((feature, index) => new
                {
                    index,
                    name = feature?.name,
                    type = feature?.GetType().Name,
                    active = feature?.isActive ?? false
                })
                .ToArray();

            return new
            {
                success = true,
                rendererIndex = resolvedIndex,
                renderer = new
                {
                    name = rendererData.name,
                    path = AssetDatabase.GetAssetPath(rendererData)
                },
                count = features.Length,
                features
            };
        }

        internal static object AddRendererFeature(string featureType, string assetPath = null, int rendererIndex = -1, string rendererDataPath = null, string featureName = null, bool active = true)
        {
            if (Validate.Required(featureType, "featureType") is object err) return err;

            var descriptor = URPRendererFeatureHelper.FindCreatableFeature(featureType);
            if (descriptor == null)
                return new { error = $"Unsupported featureType '{featureType}'. Use graphics (action='urp_asset') to inspect supported values." };

            var asset = LoadAssetOrError(assetPath, out var error);
            if (error != null) return error;

            if (!URPRendererFeatureHelper.TryGetRendererData(asset, rendererIndex, rendererDataPath, out var rendererData, out var resolvedIndex, out var resolveError))
                return new { error = resolveError };

            if (HasDisallowMultipleFeature(rendererData, descriptor.Type))
                return new { error = $"{descriptor.Name} already exists on renderer '{rendererData.name}'" };

            WorkflowManager.SnapshotObject(rendererData);
            Undo.RegisterCompleteObjectUndo(rendererData, "Add Renderer Feature");

            var feature = ScriptableObject.CreateInstance(descriptor.Type) as ScriptableRendererFeature;
            feature.name = string.IsNullOrWhiteSpace(featureName) ? descriptor.Name : featureName;
            feature.SetActive(active);
            AssetDatabase.AddObjectToAsset(feature, rendererData);
            rendererData.rendererFeatures.Add(feature);
            URPRendererFeatureHelper.SyncRendererFeatureMap(rendererData);
            URPRendererFeatureHelper.MarkRendererDataDirty(rendererData);

            return new
            {
                success = true,
                rendererIndex = resolvedIndex,
                renderer = rendererData.name,
                feature = new
                {
                    name = feature.name,
                    type = feature.GetType().Name,
                    active = feature.isActive
                }
            };
        }

        internal static object EnsureRendererFeature(string featureType, string assetPath = null, int rendererIndex = -1, string rendererDataPath = null, string featureName = null, bool active = true)
        {
            if (Validate.Required(featureType, "featureType") is object err) return err;

            var asset = LoadAssetOrError(assetPath, out var error);
            if (error != null) return error;

            if (!URPRendererFeatureHelper.TryGetRendererData(asset, rendererIndex, rendererDataPath, out var rendererData, out var resolvedIndex, out var resolveError))
                return new { error = resolveError };

            var existing = rendererData.rendererFeatures.FirstOrDefault(x =>
                x != null && string.Equals(x.GetType().Name, featureType, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                return new
                {
                    success = true,
                    alreadyExists = true,
                    rendererIndex = resolvedIndex,
                    renderer = rendererData.name,
                    feature = existing.name
                };
            }

            return AddRendererFeature(featureType, assetPath, rendererIndex, rendererDataPath, featureName, active);
        }

        internal static object RemoveRendererFeature(string assetPath = null, int rendererIndex = -1, string rendererDataPath = null, int featureIndex = -1, string featureName = null, string featureType = null)
        {
            var asset = LoadAssetOrError(assetPath, out var error);
            if (error != null) return error;

            if (!URPRendererFeatureHelper.TryGetRendererData(asset, rendererIndex, rendererDataPath, out var rendererData, out var resolvedIndex, out var resolveError))
                return new { error = resolveError };

            if (!TryResolveFeature(rendererData, featureIndex, featureName, featureType, out var feature, out featureIndex, out var featureError))
                return new { error = featureError };

            var removedFeatureName = feature != null ? feature.name : null;
            var removedFeatureType = feature != null ? feature.GetType().Name : null;
            WorkflowManager.SnapshotObject(rendererData);
            Undo.RegisterCompleteObjectUndo(rendererData, "Remove Renderer Feature");
            rendererData.rendererFeatures.RemoveAt(featureIndex);
            if (feature != null)
                Undo.DestroyObjectImmediate(feature);
            URPRendererFeatureHelper.SyncRendererFeatureMap(rendererData);
            URPRendererFeatureHelper.MarkRendererDataDirty(rendererData);

            return new
            {
                success = true,
                rendererIndex = resolvedIndex,
                renderer = rendererData.name,
                removedFeature = removedFeatureName,
                featureType = removedFeatureType
            };
        }

        internal static object SetRendererFeatureActive(bool active, string assetPath = null, int rendererIndex = -1, string rendererDataPath = null, int featureIndex = -1, string featureName = null, string featureType = null)
        {
            var asset = LoadAssetOrError(assetPath, out var error);
            if (error != null) return error;

            if (!URPRendererFeatureHelper.TryGetRendererData(asset, rendererIndex, rendererDataPath, out var rendererData, out var resolvedIndex, out var resolveError))
                return new { error = resolveError };

            if (!TryResolveFeature(rendererData, featureIndex, featureName, featureType, out var feature, out _, out var featureError))
                return new { error = featureError };

            WorkflowManager.SnapshotObject(feature);
            Undo.RegisterCompleteObjectUndo(feature, "Toggle Renderer Feature");
            feature.SetActive(active);
            EditorUtility.SetDirty(feature);
            URPRendererFeatureHelper.MarkRendererDataDirty(rendererData);

            return new
            {
                success = true,
                rendererIndex = resolvedIndex,
                renderer = rendererData.name,
                feature = feature.name,
                featureType = feature.GetType().Name,
                active = feature.isActive
            };
        }

        internal static UniversalRenderPipelineAsset LoadAssetOrError(string assetPath, out object error)
        {
            error = null;
            if (!string.IsNullOrWhiteSpace(assetPath) && Validate.SafePath(assetPath, "assetPath") is object pathErr)
            {
                error = pathErr;
                return null;
            }

            var asset = URPRendererFeatureHelper.GetCurrentAsset(assetPath);
            if (asset == null)
            {
                error = new { error = "No active URP asset found" };
                return null;
            }

            return asset;
        }

        private static object DescribeURPAsset(UniversalRenderPipelineAsset asset)
        {
            return new
            {
                name = asset.name,
                path = AssetDatabase.GetAssetPath(asset),
                supportsHDR = asset.supportsHDR,
                msaaSampleCount = asset.msaaSampleCount,
                renderScale = asset.renderScale,
                supportsMainLightShadows = asset.supportsMainLightShadows,
                supportsAdditionalLightShadows = asset.supportsAdditionalLightShadows,
                supportsCameraDepthTexture = asset.supportsCameraDepthTexture,
                supportsCameraOpaqueTexture = asset.supportsCameraOpaqueTexture,
                shadowDistance = asset.shadowDistance,
                defaultRendererIndex = URPRendererFeatureHelper.GetDefaultRendererIndex(asset)
            };
        }

        private static object[] GetRendererInfos(UniversalRenderPipelineAsset asset)
        {
            var defaultIndex = URPRendererFeatureHelper.GetDefaultRendererIndex(asset);
            var rendererDataList = URPRendererFeatureHelper.GetRendererDataList(asset);
            var renderers = new object[rendererDataList.Length];
            for (var i = 0; i < rendererDataList.Length; i++)
            {
                var rendererData = rendererDataList[i];
                renderers[i] = new
                {
                    index = i,
                    isDefault = i == defaultIndex,
                    name = rendererData?.name,
                    path = rendererData != null ? AssetDatabase.GetAssetPath(rendererData) : null,
                    rendererType = rendererData?.GetType().Name,
                    featureCount = rendererData?.rendererFeatures.Count ?? 0
                };
            }

            return renderers;
        }

        private static bool HasDisallowMultipleFeature(UniversalRendererData rendererData, Type featureType)
        {
            var hasDisallowAttr = featureType.GetCustomAttributes(false)
                .Any(attr => attr.GetType().Name.IndexOf("DisallowMultipleRendererFeature", StringComparison.OrdinalIgnoreCase) >= 0);
            return hasDisallowAttr && rendererData.rendererFeatures.Any(x => x != null && x.GetType() == featureType);
        }

        private static bool TryResolveFeature(UniversalRendererData rendererData, int featureIndex, string featureName, string featureType, out ScriptableRendererFeature feature, out int resolvedIndex, out string error)
        {
            feature = null;
            resolvedIndex = -1;
            error = null;

            if (featureIndex >= 0)
            {
                if (featureIndex >= rendererData.rendererFeatures.Count)
                {
                    error = $"featureIndex out of range: {featureIndex}";
                    return false;
                }

                feature = rendererData.rendererFeatures[featureIndex];
                resolvedIndex = featureIndex;
                if (feature == null)
                {
                    error = $"Renderer feature at index {featureIndex} is null";
                    return false;
                }

                return true;
            }

            for (var i = 0; i < rendererData.rendererFeatures.Count; i++)
            {
                var candidate = rendererData.rendererFeatures[i];
                if (candidate == null)
                    continue;

                var nameMatches = !string.IsNullOrWhiteSpace(featureName) &&
                                  string.Equals(candidate.name, featureName, StringComparison.OrdinalIgnoreCase);
                var typeMatches = !string.IsNullOrWhiteSpace(featureType) &&
                                  string.Equals(candidate.GetType().Name, featureType, StringComparison.OrdinalIgnoreCase);

                if (nameMatches || typeMatches)
                {
                    feature = candidate;
                    resolvedIndex = i;
                    return true;
                }
            }

            error = "Renderer feature not found. Provide featureIndex, featureName, or featureType.";
            return false;
        }

        private static void SetIfProvided(SerializedObject serializedObject, string propertyName, bool? value, string label, List<string> missing)
        {
            if (!value.HasValue) return;
            var property = serializedObject.FindProperty(propertyName);
            if (property != null) property.boolValue = value.Value;
            else missing.Add(label);
        }

        private static void SetIfProvided(SerializedObject serializedObject, string propertyName, int? value, string label, List<string> missing)
        {
            if (!value.HasValue) return;
            var property = serializedObject.FindProperty(propertyName);
            if (property != null) property.intValue = value.Value;
            else missing.Add(label);
        }

        private static void SetIfProvided(SerializedObject serializedObject, string propertyName, float? value, string label, List<string> missing)
        {
            if (!value.HasValue) return;
            var property = serializedObject.FindProperty(propertyName);
            if (property != null) property.floatValue = value.Value;
            else missing.Add(label);
        }
#endif
    }
}

// Producer:Betsy
