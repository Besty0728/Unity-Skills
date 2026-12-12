using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Graphics &amp; URP skill (<c>graphics</c>, v3.5.0): get_settings, set_settings,
    /// quality, srp_asset, urp_asset, urp_renderer, and urp_feature.
    /// Preserves rollback-capable <see cref="WorkflowSettingRestorerRegistry"/> bindings and
    /// <see cref="ApplyShaderStripping(string, SerializedObject)"/>.
    /// </summary>
    public static class GraphicsSkills
    {
        private static readonly string[] ValidActions =
        {
            "get_settings", "set_settings", "quality", "srp_asset",
            "urp_asset", "urp_renderer", "urp_feature", "urp_feature_remove",
            "get_quality", "list_srp_assets", "get_urp_asset", "list_urp_features"
        };

        #region Workflow Setting Restorers

        private sealed class ShaderStrippingValue
        {
            public int lightmap;
            public int fog;
            public int instancing;
        }

        [InitializeOnLoadMethod]
        private static void RegisterSettingRestorers()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            WorkflowSettingRestorerRegistry.Register("graphics.qualityLevel",
                () => JsonConvert.SerializeObject(QualitySettings.GetQualityLevel()),
                json =>
                {
                    int level = JsonConvert.DeserializeObject<int>(json);
                    if (level < 0 || level >= QualitySettings.names.Length) return false;
                    QualitySettings.SetQualityLevel(level, true);
                    return true;
                });

            WorkflowSettingRestorerRegistry.Register("graphics.defaultRenderPipeline",
                () => JsonConvert.SerializeObject(AssetDatabase.GetAssetPath(GraphicsSettings.defaultRenderPipeline) ?? string.Empty),
                json =>
                {
                    string path = JsonConvert.DeserializeObject<string>(json) ?? string.Empty;
                    GraphicsSettings.defaultRenderPipeline = string.IsNullOrEmpty(path)
                        ? null
                        : AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(path);
                    return true;
                });

            WorkflowSettingRestorerRegistry.Register("graphics.alwaysIncludedShaders",
                CaptureAlwaysIncludedShaders,
                ApplyAlwaysIncludedShaders);

            WorkflowSettingRestorerRegistry.Register("graphics.shaderStripping",
                CaptureShaderStripping,
                ApplyShaderStripping);

            for (var level = 0; level < QualitySettings.names.Length; level++)
                EnsureQualityRenderPipelineRestorer(level);
        }

        private static string QualityRenderPipelineKey(int level) => "graphics.qualityRenderPipeline:" + level;

        private static void EnsureQualityRenderPipelineRestorer(int level)
        {
            WorkflowSettingRestorerRegistry.Register(QualityRenderPipelineKey(level),
                () => JsonConvert.SerializeObject(AssetDatabase.GetAssetPath(QualitySettings.GetRenderPipelineAssetAt(level)) ?? string.Empty),
                json =>
                {
                    if (level < 0 || level >= QualitySettings.names.Length) return false;
                    string path = JsonConvert.DeserializeObject<string>(json) ?? string.Empty;
                    var asset = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(path);
                    int previousLevel = QualitySettings.GetQualityLevel();
                    QualitySettings.SetQualityLevel(level, false);
                    QualitySettings.renderPipeline = asset;
                    if (previousLevel != level)
                        QualitySettings.SetQualityLevel(previousLevel, false);
                    return true;
                });
        }

        private static string CaptureAlwaysIncludedShaders()
        {
            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            var property = graphicsSettings?.FindProperty("m_AlwaysIncludedShaders");
            var paths = new List<string>();
            if (property != null)
            {
                for (var i = 0; i < property.arraySize; i++)
                {
                    var shader = property.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                    paths.Add(shader != null ? AssetDatabase.GetAssetPath(shader) : null);
                }
            }
            return JsonConvert.SerializeObject(paths);
        }

        private static bool ApplyAlwaysIncludedShaders(string json)
        {
            var paths = JsonConvert.DeserializeObject<List<string>>(json) ?? new List<string>();
            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            var property = graphicsSettings?.FindProperty("m_AlwaysIncludedShaders");
            if (property == null) return false;

            property.ClearArray();
            for (var i = 0; i < paths.Count; i++)
            {
                property.InsertArrayElementAtIndex(i);
                var shader = string.IsNullOrEmpty(paths[i]) ? null : AssetDatabase.LoadAssetAtPath<Shader>(paths[i]);
                property.GetArrayElementAtIndex(i).objectReferenceValue = shader;
            }
            graphicsSettings.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        private static string CaptureShaderStripping()
        {
            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            return JsonConvert.SerializeObject(new ShaderStrippingValue
            {
                lightmap = graphicsSettings?.FindProperty("m_LightmapStripping")?.enumValueIndex ?? 0,
                fog = graphicsSettings?.FindProperty("m_FogStripping")?.enumValueIndex ?? 0,
                instancing = graphicsSettings?.FindProperty("m_InstancingStripping")?.enumValueIndex ?? 0
            });
        }

        private static bool ApplyShaderStripping(string json) =>
            ApplyShaderStripping(json, RenderPipelineSkillsCommon.GetGraphicsSettingsObject());

        /// <summary>
        /// Restores all three stripping modes or none: a field that can't be found fails the restore instead of being
        /// skipped while the restore still reports success.
        /// </summary>
        internal static bool ApplyShaderStripping(string json, SerializedObject graphicsSettings)
        {
            var value = JsonConvert.DeserializeObject<ShaderStrippingValue>(json);
            if (value == null || graphicsSettings == null)
                return false;

            var lightmap = graphicsSettings.FindProperty("m_LightmapStripping");
            var fog = graphicsSettings.FindProperty("m_FogStripping");
            var instancing = graphicsSettings.FindProperty("m_InstancingStripping");
            if (lightmap == null || fog == null || instancing == null)
                return false;
            lightmap.enumValueIndex = value.lightmap;
            fog.enumValueIndex = value.fog;
            instancing.enumValueIndex = value.instancing;
            graphicsSettings.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        #endregion

        #region Consolidated Skill Entry Point

        [UnitySkill("graphics",
            "Inspect and configure Unity GraphicsSettings, QualitySettings, SRP pipeline assets, and URP asset/renderer/feature settings via action (get_settings, set_settings, quality, srp_asset, urp_asset, urp_renderer, urp_feature, urp_feature_remove).",
            Category = SkillCategory.Graphics,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "graphics", "quality", "srp", "urp", "render pipeline", "renderer feature", "shader stripping", "always included" },
            Outputs = new[] { "currentQuality", "defaultRenderPipeline", "currentRenderPipeline", "alwaysIncludedShaderCount", "shaderStripping", "count", "shaders", "lightmap", "fog", "instancing", "currentLevel", "levels", "level", "name", "qualityLevels", "asset", "renderers", "features", "feature", "removedFeature" },
            TracksWorkflow = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("get_settings",
            "Read GraphicsSettings: section='overview' (default), 'always_included_shaders', or 'shader_stripping'.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "section" },
            Outputs = new[] { "currentQuality", "defaultRenderPipeline", "currentRenderPipeline", "alwaysIncludedShaderCount", "shaderStripping", "count", "shaders", "lightmap", "fog", "instancing" })]
        [SkillAction("set_settings",
            "Modify GraphicsSettings: add/remove Always Included Shaders (addShader / removeShader) and/or configure shader stripping modes (lightmapMode/fogMode/instancingMode or *Value).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "addShader", "removeShader", "lightmapMode", "fogMode", "instancingMode", "lightmapValue", "fogValue", "instancingValue" },
            Outputs = new[] { "success" })]
        [SkillAction("get_quality", "Read current quality settings and the render pipeline assigned to each quality level.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "currentLevel", "currentName", "antiAliasing", "vSyncCount", "shadowResolution", "shadows", "levels" })]
        [SkillAction("list_srp_assets", "Read the default, current and per-quality Scriptable Render Pipeline assets.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "defaultRenderPipeline", "currentRenderPipeline", "qualityLevels" })]
        [SkillAction("get_urp_asset", "Read URP asset settings, configured renderers and creatable renderer features.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "assetPath" },
            Outputs = new[] { "asset", "renderers", "creatableRendererFeatures" })]
        [SkillAction("list_urp_features", "List renderer features with their index, type and active state for a selected URP renderer.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "assetPath", "rendererIndex", "rendererDataPath" },
            Outputs = new[] { "rendererIndex", "renderer", "count", "features" })]
        [SkillAction("quality",
            "Read quality settings and per-level pipelines (omit level/levelName) or switch active quality level (level or levelName).",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "level", "levelName" },
            Outputs = new[] { "success" })]
        [SkillAction("srp_asset",
            "List default/current/per-quality SRP RenderPipelineAssets (scope='list' or omit write args), or assign/clear default (scope='default') or per-quality (scope='quality' or level/levelName) pipeline asset.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "scope", "assetPath", "clear", "level", "levelName" },
            Outputs = new[] { "success" })]
        [SkillAction("urp_asset",
            "Inspect the active/specified URP asset (omit write params) or modify URP asset settings (supportsHDR, msaaSampleCount 1|2|4|8, renderScale, shadowDistance, light shadows, depth/opaque texture).",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "assetPath", "supportsHDR", "msaaSampleCount", "renderScale", "supportsMainLightShadows", "supportsAdditionalLightShadows", "supportsCameraDepthTexture", "supportsCameraOpaqueTexture", "shadowDistance" },
            Outputs = new[] { "asset" })]
        [SkillAction("urp_renderer",
            "List UniversalRendererData assets configured on the active or specified URP asset.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "assetPath" },
            Outputs = new[] { "count", "renderers" })]
        [SkillAction("urp_feature",
            "Manage ScriptableRendererFeatures on a URP renderer: operation = list (default), add, ensure, or set_active.",
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "operation", "assetPath", "rendererIndex", "rendererDataPath", "featureType", "featureName", "featureIndex", "active" },
            Outputs = new[] { "success" })]
        [SkillAction("urp_feature_remove",
            "Remove a ScriptableRendererFeature from a URP renderer (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "assetPath", "rendererIndex", "rendererDataPath", "featureType", "featureName", "featureIndex" },
            Outputs = new[] { "success", "rendererIndex", "renderer", "removedFeature", "featureType" })]
        public static object ManageGraphics(
            [SkillParam("Graphics operation. Read-only actions include get_settings, get_quality, list_srp_assets, get_urp_asset, urp_renderer, and list_urp_features.")]
            string action,
            [SkillParam("Section for get_settings: overview (default), always_included_shaders, or shader_stripping.")]
            string section = "overview",
            [SkillParam("Shader name or asset path to add to Always Included Shaders (set_settings).")]
            string addShader = null,
            [SkillParam("Shader name or asset path to remove from Always Included Shaders (set_settings).")]
            string removeShader = null,
            [SkillParam("Lightmap shader stripping mode name (Automatic, Custom) for set_settings.")]
            string lightmapMode = null,
            [SkillParam("Fog shader stripping mode name (Automatic, Custom) for set_settings.")]
            string fogMode = null,
            [SkillParam("Instancing shader stripping mode name (StripUnused, StripAll, KeepAll) for set_settings.")]
            string instancingMode = null,
            [SkillParam("Raw enum integer for lightmap stripping (set_settings).")]
            int? lightmapValue = null,
            [SkillParam("Raw enum integer for fog stripping (set_settings).")]
            int? fogValue = null,
            [SkillParam("Raw enum integer for instancing stripping (set_settings).")]
            int? instancingValue = null,
            [SkillParam("Quality level index (0-based) for quality or srp_asset.")]
            int level = -1,
            [SkillParam("Quality level exact name for quality or srp_asset.")]
            string levelName = null,
            [SkillParam("Target scope for srp_asset: list, default, or quality (auto-inferred when omitted).")]
            string scope = null,
            [SkillParam("RenderPipelineAsset or URP asset path under Assets/.")]
            string assetPath = null,
            [SkillParam("Set true on srp_asset to clear the default or quality-level RenderPipelineAsset.")]
            bool clear = false,
            // URP asset settings
            bool? supportsHDR = null,
            [SkillParam("URP MSAA sample count: 1, 2, 4, or 8.")]
            int? msaaSampleCount = null,
            float? renderScale = null,
            bool? supportsMainLightShadows = null,
            bool? supportsAdditionalLightShadows = null,
            bool? supportsCameraDepthTexture = null,
            bool? supportsCameraOpaqueTexture = null,
            float? shadowDistance = null,
            // URP renderer feature params
            [SkillParam("Sub-operation for urp_feature: list (default), add, ensure, or set_active. Use urp_feature_remove to remove a feature.")]
            string operation = "list",
            [SkillParam("URP renderer index on the URP asset (-1 = default renderer).")]
            int rendererIndex = -1,
            [SkillParam("Explicit UniversalRendererData asset path (takes precedence over rendererIndex).")]
            string rendererDataPath = null,
            [SkillParam("Built-in URP renderer feature type name (e.g. DecalRendererFeature, ScreenSpaceAmbientOcclusion, FullScreenPassRendererFeature).")]
            string featureType = null,
            [SkillParam("Renderer feature instance name.")]
            string featureName = null,
            [SkillParam("0-based renderer feature index for remove or set_active.")]
            int featureIndex = -1,
            [SkillParam("Active state for urp_feature add/ensure/set_active.")]
            bool? active = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "get_settings":
                    return GetSettings(section);
                case "set_settings":
                    return SetSettings(addShader, removeShader, lightmapMode, fogMode, instancingMode, lightmapValue, fogValue, instancingValue);
                case "get_quality":
                    return GetQuality();
                case "list_srp_assets":
                    return ListSrpAssets();
                case "get_urp_asset":
                    return URPSkills.GetInfo(assetPath);
                case "list_urp_features":
                    return URPSkills.ListRendererFeatures(assetPath, rendererIndex, rendererDataPath);
                case "quality":
                    return ManageQuality(level, levelName);
                case "srp_asset":
                    return ManageSrpAsset(scope, assetPath, clear, level, levelName);
                case "urp_asset":
                    return ManageUrpAsset(assetPath, supportsHDR, msaaSampleCount, renderScale, supportsMainLightShadows, supportsAdditionalLightShadows, supportsCameraDepthTexture, supportsCameraOpaqueTexture, shadowDistance);
                case "urp_renderer":
                    return URPSkills.ListRenderers(assetPath);
                case "urp_feature":
                    if (string.Equals(operation?.Trim(), "remove", StringComparison.OrdinalIgnoreCase))
                        return Newtonsoft.Json.Linq.JObject.Parse(SkillErrorResponse.Build(
                            SkillErrorCode.SemanticInvalid, "Use graphics action 'urp_feature_remove' to remove a renderer feature.",
                            skill: "graphics", suggestedFixes: new[]
                            {
                                new SuggestedFix { action = "retry", skill = "graphics", args = new { action = "urp_feature_remove" }, reason = "Removing a renderer feature requires the delete action's permission gate." }
                            }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));
                    return ManageUrpFeature(operation, assetPath, rendererIndex, rendererDataPath, featureType, featureName, featureIndex, active);
                case "urp_feature_remove":
                    return ManageUrpFeature("remove", assetPath, rendererIndex, rendererDataPath, featureType, featureName, featureIndex, active);
                default:
                    return new
                    {
                        error = $"Unknown graphics action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
        }

        #endregion

        #region Action Implementations

        private static object GetSettings(string section)
        {
            var normalized = string.IsNullOrWhiteSpace(section) ? "overview" : section.Trim().ToLowerInvariant();
            switch (normalized)
            {
                case "overview":
                    return GetOverview();
                case "always_included_shaders":
                    return ListAlwaysIncludedShaders();
                case "shader_stripping":
                    return GetShaderStripping();
                default:
                    return SkillParamUtil.InvalidValueError(section, "section", new[] { "overview", "always_included_shaders", "shader_stripping" });
            }
        }

        private static object GetOverview()
        {
            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            var alwaysIncluded = graphicsSettings?.FindProperty("m_AlwaysIncludedShaders");
            var lightmap = graphicsSettings?.FindProperty("m_LightmapStripping");
            var fog = graphicsSettings?.FindProperty("m_FogStripping");
            var instancing = graphicsSettings?.FindProperty("m_InstancingStripping");
            var currentLevel = QualitySettings.GetQualityLevel();

            return new
            {
                success = true,
                currentQuality = new
                {
                    index = currentLevel,
                    name = QualitySettings.names[currentLevel],
                    antiAliasing = QualitySettings.antiAliasing,
                    shadows = QualitySettings.shadows.ToString(),
                    lodBias = QualitySettings.lodBias
                },
                defaultRenderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(GraphicsSettings.defaultRenderPipeline),
                currentRenderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(GraphicsSettings.currentRenderPipeline),
                qualityOverrideRenderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(QualitySettings.renderPipeline),
                alwaysIncludedShaderCount = alwaysIncluded?.arraySize ?? 0,
                shaderStripping = new
                {
                    lightmap = RenderPipelineSkillsCommon.GetEnumSerializedPropertyValue(lightmap),
                    fog = RenderPipelineSkillsCommon.GetEnumSerializedPropertyValue(fog),
                    instancing = RenderPipelineSkillsCommon.GetEnumSerializedPropertyValue(instancing)
                }
            };
        }

        private static object ListAlwaysIncludedShaders()
        {
            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            var property = graphicsSettings?.FindProperty("m_AlwaysIncludedShaders");
            if (property == null)
                return new { error = "Always Included Shaders property not found in GraphicsSettings" };

            var shaders = new List<object>();
            for (var i = 0; i < property.arraySize; i++)
            {
                var shader = property.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                shaders.Add(new
                {
                    index = i,
                    shader = shader != null ? new
                    {
                        name = shader.name,
                        path = AssetDatabase.GetAssetPath(shader)
                    } : null
                });
            }

            return new { success = true, count = shaders.Count, shaders };
        }

        private static object GetShaderStripping()
        {
            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            if (graphicsSettings == null)
                return new { error = "GraphicsSettings asset not found" };

            return new
            {
                success = true,
                lightmap = DescribeSerializedEnum(graphicsSettings.FindProperty("m_LightmapStripping")),
                fog = DescribeSerializedEnum(graphicsSettings.FindProperty("m_FogStripping")),
                instancing = DescribeSerializedEnum(graphicsSettings.FindProperty("m_InstancingStripping"))
            };
        }

        private static object SetSettings(
            string addShader, string removeShader,
            string lightmapMode, string fogMode, string instancingMode,
            int? lightmapValue, int? fogValue, int? instancingValue)
        {
            bool hasAdd = !string.IsNullOrWhiteSpace(addShader);
            bool hasRemove = !string.IsNullOrWhiteSpace(removeShader);
            bool hasStripping = !string.IsNullOrWhiteSpace(lightmapMode) || !string.IsNullOrWhiteSpace(fogMode) ||
                                !string.IsNullOrWhiteSpace(instancingMode) || lightmapValue.HasValue ||
                                fogValue.HasValue || instancingValue.HasValue;

            if (!hasAdd && !hasRemove && !hasStripping)
            {
                return new
                {
                    error = "Provide at least one setting to change (addShader, removeShader, lightmapMode/Value, fogMode/Value, instancingMode/Value).",
                    errorCode = SkillParamUtil.SemanticInvalidCode
                };
            }

            if (hasAdd && !hasRemove && !hasStripping)
                return AddAlwaysIncludedShader(addShader);
            if (hasRemove && !hasAdd && !hasStripping)
                return RemoveAlwaysIncludedShader(removeShader);
            if (hasStripping && !hasAdd && !hasRemove)
                return SetShaderStripping(lightmapMode, fogMode, instancingMode, lightmapValue, fogValue, instancingValue);

            var response = new Dictionary<string, object> { ["success"] = true };
            if (hasAdd)
            {
                var addRes = AddAlwaysIncludedShader(addShader);
                if (SkillResultHelper.TryGetError(addRes, out _)) return addRes;
                response["addedShader"] = addRes;
            }
            if (hasRemove)
            {
                var remRes = RemoveAlwaysIncludedShader(removeShader);
                if (SkillResultHelper.TryGetError(remRes, out _)) return remRes;
                response["removedShader"] = remRes;
            }
            if (hasStripping)
            {
                var stripRes = SetShaderStripping(lightmapMode, fogMode, instancingMode, lightmapValue, fogValue, instancingValue);
                if (SkillResultHelper.TryGetError(stripRes, out _)) return stripRes;
                response["shaderStripping"] = stripRes;
            }
            return response;
        }

        private static object AddAlwaysIncludedShader(string shaderNameOrPath)
        {
            var shader = FindShaderByNameOrPath(shaderNameOrPath);
            if (shader == null)
                return new { error = $"Shader not found: {shaderNameOrPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            var property = graphicsSettings?.FindProperty("m_AlwaysIncludedShaders");
            if (property == null)
                return new { error = "Always Included Shaders property not found in GraphicsSettings" };

            for (var i = 0; i < property.arraySize; i++)
            {
                if (property.GetArrayElementAtIndex(i).objectReferenceValue == shader)
                    return new { success = true, alreadyIncluded = true, shader = shader.name, count = property.arraySize };
            }

            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("graphics.alwaysIncludedShaders",
                    CaptureAlwaysIncludedShaders(), "Graphics: Always Included Shaders");

            property.InsertArrayElementAtIndex(property.arraySize);
            property.GetArrayElementAtIndex(property.arraySize - 1).objectReferenceValue = shader;
            graphicsSettings.ApplyModifiedPropertiesWithoutUndo();

            return new { success = true, shader = shader.name, count = property.arraySize };
        }

        private static object RemoveAlwaysIncludedShader(string shaderNameOrPath)
        {
            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            var property = graphicsSettings?.FindProperty("m_AlwaysIncludedShaders");
            if (property == null)
                return new { error = "Always Included Shaders property not found in GraphicsSettings" };

            for (var i = 0; i < property.arraySize; i++)
            {
                var shader = property.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                if (shader == null) continue;

                if (string.Equals(shader.name, shaderNameOrPath, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(AssetDatabase.GetAssetPath(shader), shaderNameOrPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (WorkflowManager.IsRecording)
                        WorkflowManager.SnapshotSetting("graphics.alwaysIncludedShaders",
                            CaptureAlwaysIncludedShaders(), "Graphics: Always Included Shaders");

                    property.DeleteArrayElementAtIndex(i);
                    graphicsSettings.ApplyModifiedPropertiesWithoutUndo();
                    return new { success = true, removedShader = shader.name, count = property.arraySize };
                }
            }

            return new { error = $"Shader not present in Always Included Shaders: {shaderNameOrPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
        }

        private static object SetShaderStripping(
            string lightmapMode, string fogMode, string instancingMode,
            int? lightmapValue, int? fogValue, int? instancingValue)
        {
            var graphicsSettings = RenderPipelineSkillsCommon.GetGraphicsSettingsObject();
            if (graphicsSettings == null)
                return new { error = "GraphicsSettings asset not found" };

            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("graphics.shaderStripping",
                    CaptureShaderStripping(), "Graphics: Shader Stripping");

            if (!ApplyEnumSetting(graphicsSettings.FindProperty("m_LightmapStripping"), lightmapMode, lightmapValue, out var lightmapError))
                return new { error = lightmapError };
            if (!ApplyEnumSetting(graphicsSettings.FindProperty("m_FogStripping"), fogMode, fogValue, out var fogError))
                return new { error = fogError };
            if (!ApplyEnumSetting(graphicsSettings.FindProperty("m_InstancingStripping"), instancingMode, instancingValue, out var instancingError))
                return new { error = instancingError };

            graphicsSettings.ApplyModifiedPropertiesWithoutUndo();
            return GetShaderStripping();
        }

        private static object GetQuality()
        {
            var currentLevel = QualitySettings.GetQualityLevel();
            var levels = QualitySettings.names
                .Select((name, index) => new
                {
                    index,
                    name,
                    renderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(QualitySettings.GetRenderPipelineAssetAt(index))
                })
                .ToArray();

            return new
            {
                success = true,
                currentLevel,
                currentName = QualitySettings.names[currentLevel],
                antiAliasing = QualitySettings.antiAliasing,
                vSyncCount = QualitySettings.vSyncCount,
                shadowResolution = QualitySettings.shadowResolution.ToString(),
                shadows = QualitySettings.shadows.ToString(),
                levels
            };
        }

        private static object ManageQuality(int level, string levelName)
        {
            if (level < 0 && string.IsNullOrWhiteSpace(levelName))
                return GetQuality();

            if (!string.IsNullOrWhiteSpace(levelName))
            {
                level = Array.FindIndex(QualitySettings.names, x => string.Equals(x, levelName, StringComparison.Ordinal));
                if (level < 0)
                    return new { error = $"Quality level '{levelName}' not found" };
            }

            if (level < 0 || level >= QualitySettings.names.Length)
                return new { error = $"Invalid quality level: {level}" };

            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("graphics.qualityLevel",
                    JsonConvert.SerializeObject(QualitySettings.GetQualityLevel()), "Graphics: Quality Level");

            QualitySettings.SetQualityLevel(level, true);
            return new
            {
                success = true,
                level,
                name = QualitySettings.names[level],
                renderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(QualitySettings.renderPipeline)
            };
        }

        private static object ListSrpAssets()
        {
            var qualityLevels = QualitySettings.names
                .Select((name, index) => new
                {
                    index,
                    name,
                    renderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(QualitySettings.GetRenderPipelineAssetAt(index))
                })
                .ToArray();

            return new
            {
                success = true,
                defaultRenderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(GraphicsSettings.defaultRenderPipeline),
                currentRenderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(GraphicsSettings.currentRenderPipeline),
                qualityLevels
            };
        }

        private static object ManageSrpAsset(string scope, string assetPath, bool clear, int level, string levelName)
        {
            bool hasQualitySelector = level >= 0 || !string.IsNullOrWhiteSpace(levelName);
            bool hasWrite = !string.IsNullOrWhiteSpace(assetPath) || clear;

            var effectiveScope = string.IsNullOrWhiteSpace(scope)
                ? (hasQualitySelector ? "quality" : (hasWrite ? "default" : "list"))
                : scope.Trim().ToLowerInvariant();

            switch (effectiveScope)
            {
                case "list":
                    return ListSrpAssets();

                case "default":
                {
                    if (!clear)
                    {
                        if (Validate.Required(assetPath, "assetPath") is object err) return err;
                        if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
                    }

                    RenderPipelineAsset asset = null;
                    if (!clear)
                    {
                        asset = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(assetPath);
                        if (asset == null)
                            return new { error = $"RenderPipelineAsset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
                    }

                    if (WorkflowManager.IsRecording)
                        WorkflowManager.SnapshotSetting("graphics.defaultRenderPipeline",
                            JsonConvert.SerializeObject(AssetDatabase.GetAssetPath(GraphicsSettings.defaultRenderPipeline) ?? string.Empty),
                            "Graphics: Default Render Pipeline");

                    GraphicsSettings.defaultRenderPipeline = asset;
                    return new
                    {
                        success = true,
                        defaultRenderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(GraphicsSettings.defaultRenderPipeline)
                    };
                }

                case "quality":
                {
                    if (!string.IsNullOrWhiteSpace(levelName))
                    {
                        level = Array.FindIndex(QualitySettings.names, x => string.Equals(x, levelName, StringComparison.Ordinal));
                        if (level < 0)
                            return new { error = $"Quality level '{levelName}' not found" };
                    }

                    if (level < 0 || level >= QualitySettings.names.Length)
                        return new { error = $"Invalid quality level: {level}" };

                    if (!clear)
                    {
                        if (Validate.Required(assetPath, "assetPath") is object err) return err;
                        if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
                    }

                    RenderPipelineAsset asset = null;
                    if (!clear)
                    {
                        asset = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(assetPath);
                        if (asset == null)
                            return new { error = $"RenderPipelineAsset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
                    }

                    if (WorkflowManager.IsRecording)
                    {
                        EnsureQualityRenderPipelineRestorer(level);
                        WorkflowManager.SnapshotSetting(QualityRenderPipelineKey(level),
                            JsonConvert.SerializeObject(AssetDatabase.GetAssetPath(QualitySettings.GetRenderPipelineAssetAt(level)) ?? string.Empty),
                            $"Graphics: Quality Render Pipeline (level {level})");
                    }

                    var previousLevel = QualitySettings.GetQualityLevel();
                    QualitySettings.SetQualityLevel(level, false);
                    QualitySettings.renderPipeline = asset;
                    if (previousLevel != level)
                        QualitySettings.SetQualityLevel(previousLevel, false);

                    return new
                    {
                        success = true,
                        level,
                        name = QualitySettings.names[level],
                        renderPipeline = RenderPipelineSkillsCommon.DescribePipelineAsset(QualitySettings.GetRenderPipelineAssetAt(level))
                    };
                }

                default:
                    return SkillParamUtil.InvalidValueError(scope, "scope", new[] { "list", "default", "quality" });
            }
        }

        private static object ManageUrpAsset(
            string assetPath,
            bool? supportsHDR, int? msaaSampleCount, float? renderScale,
            bool? supportsMainLightShadows, bool? supportsAdditionalLightShadows,
            bool? supportsCameraDepthTexture, bool? supportsCameraOpaqueTexture, float? shadowDistance)
        {
            bool hasWrite = supportsHDR.HasValue || msaaSampleCount.HasValue || renderScale.HasValue ||
                            supportsMainLightShadows.HasValue || supportsAdditionalLightShadows.HasValue ||
                            supportsCameraDepthTexture.HasValue || supportsCameraOpaqueTexture.HasValue ||
                            shadowDistance.HasValue;

            return hasWrite
                ? URPSkills.SetAssetSettings(assetPath, supportsHDR, msaaSampleCount, renderScale,
                    supportsMainLightShadows, supportsAdditionalLightShadows,
                    supportsCameraDepthTexture, supportsCameraOpaqueTexture, shadowDistance)
                : URPSkills.GetInfo(assetPath);
        }

        private static object ManageUrpFeature(string operation, string assetPath, int rendererIndex, string rendererDataPath, string featureType, string featureName, int featureIndex, bool? active)
        {
            var op = string.IsNullOrWhiteSpace(operation) ? "list" : operation.Trim().ToLowerInvariant();
            switch (op)
            {
                case "list":
                    return URPSkills.ListRendererFeatures(assetPath, rendererIndex, rendererDataPath);
                case "add":
                    return URPSkills.AddRendererFeature(featureType, assetPath, rendererIndex, rendererDataPath, featureName, active ?? true);
                case "ensure":
                    return URPSkills.EnsureRendererFeature(featureType, assetPath, rendererIndex, rendererDataPath, featureName, active ?? true);
                case "remove":
                    return URPSkills.RemoveRendererFeature(assetPath, rendererIndex, rendererDataPath, featureIndex, featureName, featureType);
                case "set_active":
                    if (!active.HasValue)
                        return new { error = "active (true/false) is required for urp_feature operation='set_active'", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "active" };
                    return URPSkills.SetRendererFeatureActive(active.Value, assetPath, rendererIndex, rendererDataPath, featureIndex, featureName, featureType);
                default:
                    return SkillParamUtil.InvalidValueError(operation, "operation", new[] { "list", "add", "ensure", "remove", "set_active" });
            }
        }

        #endregion

        #region Helpers

        private static Shader FindShaderByNameOrPath(string shaderNameOrPath)
        {
            if (string.IsNullOrWhiteSpace(shaderNameOrPath))
                return null;

            if (shaderNameOrPath.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) ||
                shaderNameOrPath.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
            {
                return AssetDatabase.LoadAssetAtPath<Shader>(shaderNameOrPath);
            }

            return Shader.Find(shaderNameOrPath);
        }

        private static object DescribeSerializedEnum(SerializedProperty property)
        {
            if (property == null) return null;

            return new
            {
                value = RenderPipelineSkillsCommon.GetEnumSerializedPropertyValue(property),
                options = property.propertyType == SerializedPropertyType.Enum ? property.enumNames : Array.Empty<string>()
            };
        }

        private static bool ApplyEnumSetting(SerializedProperty property, string enumName, int? rawValue, out string error)
        {
            if (property == null)
            {
                error = "GraphicsSettings serialized property not found";
                return false;
            }

            if (string.IsNullOrWhiteSpace(enumName) && !rawValue.HasValue)
            {
                error = null;
                return true;
            }

            return RenderPipelineSkillsCommon.TrySetEnumSerializedProperty(property, enumName, rawValue, out error);
        }

        #endregion
    }
}

// Producer:Betsy
