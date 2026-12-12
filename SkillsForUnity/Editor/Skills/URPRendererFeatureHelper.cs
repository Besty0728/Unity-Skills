using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

#if URP
using UnityEngine.Rendering.Universal;
#endif

namespace UnitySkills
{
#if URP
    internal static class URPRendererFeatureHelper
    {
        private static readonly Dictionary<string, URPRendererFeatureDescriptor> CreatableFeatures =
            new Dictionary<string, URPRendererFeatureDescriptor>(StringComparer.OrdinalIgnoreCase)
            {
                ["DecalRendererFeature"] = new URPRendererFeatureDescriptor
                {
                    Name = "DecalRendererFeature",
                    Type = ResolveURPType(
                        "UnityEngine.Rendering.Universal.DecalRendererFeature"),
                    Notes = "URP decal projection support"
                },
                ["RenderObjects"] = new URPRendererFeatureDescriptor
                {
                    Name = "RenderObjects",
                    Type = ResolveURPType(
                        "UnityEngine.Rendering.Universal.RenderObjects"),
                    Notes = "Filter and draw renderers with custom overrides"
                },
                ["ScreenSpaceAmbientOcclusion"] = new URPRendererFeatureDescriptor
                {
                    Name = "ScreenSpaceAmbientOcclusion",
                    Type = ResolveURPType(
                        "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion"),
                    Notes = "Screen-space ambient occlusion"
                },
                ["FullScreenPassRendererFeature"] = new URPRendererFeatureDescriptor
                {
                    Name = "FullScreenPassRendererFeature",
                    Type = ResolveURPType(
                        "UnityEngine.Rendering.Universal.FullScreenPassRendererFeature"),
                    Notes = "Inject a fullscreen pass"
                },
                ["ScreenSpaceReflectionRendererFeature"] = new URPRendererFeatureDescriptor
                {
                    Name = "ScreenSpaceReflectionRendererFeature",
                    Type = ResolveURPType(
                        "UnityEngine.Rendering.Universal.ScreenSpaceReflectionRendererFeature"),
                    Notes = "Screen-space reflections"
                },
                ["SurfaceCacheGIRendererFeature"] = new URPRendererFeatureDescriptor
                {
                    Name = "SurfaceCacheGIRendererFeature",
                    Type = ResolveURPType(
                        "UnityEngine.Rendering.Universal.SurfaceCacheGIRendererFeature"),
                    Notes = "Surface cache GI support"
                }
            };

        public static IReadOnlyCollection<URPRendererFeatureDescriptor> GetCreatableFeatures()
        {
            return CreatableFeatures.Values
                .Where(x => x.Type != null && typeof(ScriptableRendererFeature).IsAssignableFrom(x.Type))
                .OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        public static URPRendererFeatureDescriptor FindCreatableFeature(string featureType)
        {
            if (string.IsNullOrWhiteSpace(featureType) || !CreatableFeatures.TryGetValue(featureType, out var descriptor))
                return null;

            return descriptor.Type != null && typeof(ScriptableRendererFeature).IsAssignableFrom(descriptor.Type)
                ? descriptor
                : null;
        }

        public static UniversalRenderPipelineAsset GetCurrentAsset(string assetPath = null)
        {
            if (!string.IsNullOrWhiteSpace(assetPath))
                return AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);

            return GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset
                   ?? GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
        }

        public static int GetDefaultRendererIndex(UniversalRenderPipelineAsset asset)
        {
            var serializedObject = new SerializedObject(asset);
            return serializedObject.FindProperty("m_DefaultRendererIndex")?.intValue ?? 0;
        }

        public static bool TryGetRendererData(
            UniversalRenderPipelineAsset asset,
            int rendererIndex,
            string rendererDataPath,
            out UniversalRendererData rendererData,
            out int resolvedIndex,
            out string error)
        {
            rendererData = null;
            resolvedIndex = -1;
            error = null;

            if (asset == null)
            {
                error = "URP asset not found";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(rendererDataPath))
            {
                rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererDataPath);
                if (rendererData == null)
                {
                    error = $"UniversalRendererData not found: {rendererDataPath}";
                    return false;
                }

                var rendererDataList = GetRendererDataList(asset);
                for (var i = 0; i < rendererDataList.Length; i++)
                {
                    if (ReferenceEquals(rendererDataList[i], rendererData))
                    {
                        resolvedIndex = i;
                        return true;
                    }
                }

                error = $"RendererData '{rendererData.name}' does not belong to URP asset '{asset.name}'";
                return false;
            }

            if (rendererIndex < 0)
                rendererIndex = GetDefaultRendererIndex(asset);

            var list = GetRendererDataList(asset);
            if (rendererIndex >= list.Length)
            {
                error = $"Renderer index out of range: {rendererIndex}";
                return false;
            }

            rendererData = list[rendererIndex] as UniversalRendererData;
            if (rendererData == null)
            {
                error = $"Renderer at index {rendererIndex} is not a UniversalRendererData";
                return false;
            }

            resolvedIndex = rendererIndex;
            return true;
        }

        public static ScriptableRendererData[] GetRendererDataList(UniversalRenderPipelineAsset asset)
        {
            if (asset == null)
                return Array.Empty<ScriptableRendererData>();

            var field = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (field?.GetValue(asset) is ScriptableRendererData[] rendererDataList && rendererDataList != null)
                return rendererDataList;

            var serializedObject = new SerializedObject(asset);
            var property = serializedObject.FindProperty("m_RendererDataList");
            if (property == null || !property.isArray)
                return Array.Empty<ScriptableRendererData>();

            var results = new ScriptableRendererData[property.arraySize];
            for (var i = 0; i < property.arraySize; i++)
                results[i] = property.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableRendererData;
            return results;
        }

        public static void SyncRendererFeatureMap(ScriptableRendererData rendererData)
        {
            var mapField = typeof(ScriptableRendererData).GetField("m_RendererFeatureMap", BindingFlags.Instance | BindingFlags.NonPublic);
            if (mapField?.GetValue(rendererData) is not List<long> map)
                return;

            map.Clear();
            foreach (var feature in rendererData.rendererFeatures)
            {
                if (feature != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId))
                    map.Add(localId);
                else
                    map.Add(0);
            }
        }

        public static void MarkRendererDataDirty(ScriptableRendererData rendererData)
        {
            rendererData.SetDirty();
            EditorUtility.SetDirty(rendererData);
            AssetDatabase.SaveAssets();
        }

        private static Type ResolveURPType(string fullName) => SkillsCommon.FindTypeByName(fullName);
    }
#endif
}

// Producer:Betsy
