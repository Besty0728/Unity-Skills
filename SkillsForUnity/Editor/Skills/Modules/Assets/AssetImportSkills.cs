using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Asset Importer skill (<c>asset_import</c>, v3.5.0): unifies Texture, Sprite, Model,
    /// and Audio importer configuration and inspection into one resource-oriented skill with <c>items</c> batching.
    /// Actions: get_settings, set_settings, platform_settings, sprite_settings, mesh_info,
    /// material_mapping, animation_clips, skeleton, reimport.
    /// </summary>
    public static class AssetImportSkills
    {
        private static readonly string[] ValidActions =
        {
            "get_settings", "set_settings", "platform_settings", "sprite_settings",
            "mesh_info", "material_mapping", "animation_clips", "skeleton", "reimport",
            "get_platform_settings", "get_animation_clips", "get_skeleton"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("asset_import",
            "Inspect and configure Unity asset importers (Texture, Sprite, Model, Audio) by assetPath. Read platform texture settings, imported animation clips and rig data with get_platform_settings, get_animation_clips, and get_skeleton. Write actions support items batching.",
            Category = SkillCategory.AssetImport,
            Operation = SkillOperation.Query | SkillOperation.Modify | SkillOperation.Execute,
            Tags = new[] { "import", "importer", "texture", "sprite", "model", "fbx", "audio", "mesh", "rig", "animation", "reimport" },
            Outputs = new[] { "importerType", "assetPath", "path", "changesApplied", "changes", "platform", "overridden", "maxTextureSize", "format", "spriteMode", "pixelsPerUnit", "textureType", "vertexCount", "triangles", "materialCount", "clipCount", "animationType", "reimported", "count", "assets" },
            TracksWorkflow = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("get_settings",
            "Read import settings for any Texture, Model, or Audio asset (auto-detects importer type from assetPath).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "importerType", "assetPath", "path" })]
        [SkillAction("set_settings",
            "Configure Texture, Model, or Audio import settings (auto-detected by assetPath; supports items batch). Accepts Inspector aliases (e.g. textureType 'Editor GUI'=GUI, compression None/Normal/HighQuality/LowQuality, animationType 'Humanoid'=Human).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[]
            {
                "assetPath",
                // Texture
                "textureType", "spriteMode", "maxSize", "filterMode", "compression", "mipmapEnabled", "sRGB", "readable", "alphaIsTransparency", "pixelsPerUnit", "wrapMode", "npotScale",
                // Model
                "globalScale", "useFileScale", "importBlendShapes", "importVisibility", "importCameras", "importLights",
                "meshCompression", "optimizeMeshPolygons", "optimizeMeshVertices", "generateSecondaryUV", "generateColliders",
                "keepQuads", "weldVertices", "importNormals", "importTangents", "animationType", "importAnimation", "materialImportMode", "importMaterials",
                // Audio
                "forceToMono", "loadInBackground", "ambisonic", "loadType", "compressionFormat", "quality", "sampleRateSetting",
                "items"
            },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "importerType", "assetPath", "path", "changesApplied", "changes" })]
        [SkillAction("get_platform_settings", "Read TextureImporter settings for a specific target platform.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetPath", "platform" }, RequiredParams = new[] { "assetPath", "platform" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "path", "platform", "overridden", "maxTextureSize", "maxSize", "format", "compressionQuality" })]
        [SkillAction("platform_settings",
            "Read or modify platform-specific TextureImporter settings (Standalone, iPhone, Android, WebGL, DefaultTexturePlatform, etc.). Omit write params to read; pass maxSize/format/compressionQuality/overridden to write (supports items batch).",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "assetPath", "platform", "maxSize", "format", "compressionQuality", "overridden", "items" },
            RequiredParams = new[] { "assetPath", "platform" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "path", "platform", "overridden", "maxTextureSize", "format", "compressionQuality" })]
        [SkillAction("sprite_settings",
            "Configure Sprite-specific TextureImporter settings (spriteMode, pixelsPerUnit, packingTag, pivotX/pivotY). Single/Multiple/Polygon force textureType to Sprite; spriteMode=None leaves textureType unchanged. Supports items batch.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "assetPath", "spriteMode", "pixelsPerUnit", "packingTag", "pivotX", "pivotY", "items" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "path", "spriteMode", "pixelsPerUnit", "textureType" })]
        [SkillAction("mesh_info",
            "Inspect Mesh geometry details (vertices, triangles, submeshes, bounds, UVs, blend shapes) from a model assetPath or a scene GameObject (name/entityId/instanceId/path).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath", "name", "entityId", "instanceId", "path" },
            RequiresInput = new[] { "gameObject|assetPath" },
            Outputs = new[] { "name", "vertexCount", "triangles", "subMeshCount", "bounds", "blendShapeCount" })]
        [SkillAction("material_mapping",
            "Inspect embedded materials and meshes of a 3D model asset.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "materialCount", "materials", "meshCount", "meshes" })]
        [SkillAction("get_animation_clips", "Read a model's imported animation clips and importer clip definitions.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetPath" }, RequiredParams = new[] { "assetPath" }, RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "path", "importAnimation", "clipCount", "clips", "clipDefinitions" })]
        [SkillAction("get_skeleton", "Read a model's rig type, avatar setup and optimization settings.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetPath" }, RequiredParams = new[] { "assetPath" }, RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "path", "animationType", "avatarSetup", "sourceAvatar", "optimizeGameObjects", "isHuman" })]
        [SkillAction("animation_clips",
            "Read animation clips from a model asset (omit clips) or configure clip splitting (clips: JSON array of {name, takeName?, firstFrame, lastFrame, loop}).",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "assetPath", "clips" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "clipCount" })]
        [SkillAction("skeleton",
            "Read rig/skeleton binding info (omit write params) or configure animationType (None/Legacy/Generic/Human; alias Humanoid=Human), avatarSetup, and optimizeGameObjects on a model asset.",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "assetPath", "animationType", "avatarSetup", "optimizeGameObjects" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "animationType", "avatarSetup", "isHuman" })]
        [SkillAction("reimport",
            "Force reimport of one asset (assetPath), an explicit items batch ([{assetPath}]), or assets matching searchFilter inside folder.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "assetPath", "searchFilter", "folder", "limit", "items" },
            Outputs = new[] { "reimported", "count", "assets" })]
        public static object ManageAssetImport(
            [SkillParam("Importer operation. Read-only actions include get_settings, get_platform_settings, get_animation_clips, get_skeleton, mesh_info, and material_mapping.")]
            string action,
            [SkillParam("Project asset path under Assets/ (or Packages/ for read-only inspection).")]
            string assetPath = null,
            // Scene GameObject locators (mesh_info)
            [SkillParam("Target scene GameObject name for mesh_info.")]
            string name = null,
            [SkillParam("Exact entityId of target scene GameObject for mesh_info.")]
            string entityId = null,
            int instanceId = 0,
            [SkillParam("Scene hierarchy path of target GameObject for mesh_info.")]
            string path = null,
            // Texture settings
            [SkillParam("TextureImporterType: Default, NormalMap, GUI ('Editor GUI'), Sprite, Cursor, Cookie, Lightmap, SingleChannel, Shadowmask, DirectionalLightmap.")]
            string textureType = null,
            [SkillParam("Max texture size (32-8192).")]
            int? maxSize = null,
            [SkillParam("Texture FilterMode: Point, Bilinear, Trilinear.")]
            string filterMode = null,
            [SkillParam("TextureImporterCompression: Uncompressed (None), Compressed (Normal/NormalQuality), CompressedHQ (HighQuality), CompressedLQ (LowQuality).")]
            string compression = null,
            [SkillParam("Generate texture mipmaps.")]
            bool? mipmapEnabled = null,
            [SkillParam("Treat texture as sRGB color data.")]
            bool? sRGB = null,
            [SkillParam("Enable CPU read/write access (Texture or Model).")]
            bool? readable = null,
            [SkillParam("Treat texture alpha channel as transparency.")]
            bool? alphaIsTransparency = null,
            [SkillParam("Sprite pixels per unit (Texture or Sprite settings).")]
            float? pixelsPerUnit = null,
            [SkillParam("TextureWrapMode: Repeat, Clamp, Mirror, MirrorOnce.")]
            string wrapMode = null,
            [SkillParam("TextureImporterNPOTScale: None, ToNearest, ToLarger, ToSmaller.")]
            string npotScale = null,
            // Platform texture settings
            [SkillParam("Texture platform ID: DefaultTexturePlatform, Standalone, iPhone, Android, WebGL, PS5, Switch, etc.")]
            string platform = null,
            [SkillParam("TextureImporterFormat name for platform_settings (e.g. ASTC_6x6, DXT5, RGBA32, Automatic).")]
            string format = null,
            [SkillParam("Platform compression quality (0-100).")]
            int? compressionQuality = null,
            [SkillParam("Enable or disable platform override (defaults to true when writing platform_settings).")]
            bool? overridden = null,
            // Sprite settings
            [SkillParam("SpriteImportMode: None, Single, Multiple, Polygon.")]
            string spriteMode = null,
            [SkillParam("Legacy sprite packing tag (Unity 2022 only; ignored on Unity 2023+/6).")]
            string packingTag = null,
            [SkillParam("Sprite pivot X (0-1); must be passed together with pivotY.")]
            string pivotX = null,
            [SkillParam("Sprite pivot Y (0-1); must be passed together with pivotX.")]
            string pivotY = null,
            // Model settings
            [SkillParam("Model import global scale factor.")]
            float? globalScale = null,
            [SkillParam("Model useFileScale flag.")]
            bool? useFileScale = null,
            [SkillParam("Model importBlendShapes flag.")]
            bool? importBlendShapes = null,
            [SkillParam("Model importVisibility flag.")]
            bool? importVisibility = null,
            [SkillParam("Model importCameras flag.")]
            bool? importCameras = null,
            [SkillParam("Model importLights flag.")]
            bool? importLights = null,
            [SkillParam("ModelImporterMeshCompression: Off, Low, Medium, High.")]
            string meshCompression = null,
            [SkillParam("Model optimizeMeshPolygons flag.")]
            bool? optimizeMeshPolygons = null,
            [SkillParam("Model optimizeMeshVertices flag.")]
            bool? optimizeMeshVertices = null,
            [SkillParam("Model generateSecondaryUV (lightmap UVs) flag.")]
            bool? generateSecondaryUV = null,
            [SkillParam("Model generate colliders (addCollider) flag.")]
            bool? generateColliders = null,
            [SkillParam("Model keepQuads flag.")]
            bool? keepQuads = null,
            [SkillParam("Model weldVertices flag.")]
            bool? weldVertices = null,
            [SkillParam("ModelImporterNormals: Import, Calculate, None.")]
            string importNormals = null,
            [SkillParam("ModelImporterTangents: Import, CalculateMikk, CalculateLegacy, CalculateLegacyWithSplitTangents, None.")]
            string importTangents = null,
            [SkillParam("ModelImporterAnimationType: None, Legacy, Generic, Human (alias: Humanoid).")]
            string animationType = null,
            [SkillParam("Model importAnimation flag.")]
            bool? importAnimation = null,
            [SkillParam("ModelImporterMaterialImportMode: None, ImportViaMaterialDescription, ImportStandard.")]
            string materialImportMode = null,
            [SkillParam("Shorthand boolean for model material import (true=ImportViaMaterialDescription, false=None) when materialImportMode is omitted.")]
            bool? importMaterials = null,
            [SkillParam("ModelImporterAvatarSetup for skeleton: NoAvatar, CreateFromThisModel, CopyFromOther.")]
            string avatarSetup = null,
            [SkillParam("Model optimizeGameObjects flag for skeleton.")]
            bool? optimizeGameObjects = null,
            [SkillParam("JSON array of clip definitions [{name, takeName?, firstFrame, lastFrame, loop}] for animation_clips write.")]
            string clips = null,
            // Audio settings
            [SkillParam("Audio forceToMono flag.")]
            bool? forceToMono = null,
            [SkillParam("Audio loadInBackground flag.")]
            bool? loadInBackground = null,
            [SkillParam("Audio ambisonic flag.")]
            bool? ambisonic = null,
            [SkillParam("AudioClipLoadType: DecompressOnLoad, CompressedInMemory, Streaming.")]
            string loadType = null,
            [SkillParam("AudioCompressionFormat: PCM, Vorbis, ADPCM, MP3, etc.")]
            string compressionFormat = null,
            [SkillParam("Audio compression quality (0.0-1.0, or 0-100 percentage automatically normalized).")]
            float? quality = null,
            [SkillParam("AudioSampleRateSetting: PreserveSampleRate, OptimizeSampleRate, OverrideSampleRate.")]
            string sampleRateSetting = null,
            // Reimport filter params
            [SkillParam("Unity FindAssets filter for folder-scoped reimport (default '*').")]
            string searchFilter = null,
            [SkillParam("Folder scope for pattern reimport (default 'Assets').")]
            string folder = "Assets",
            [SkillParam("Max assets reimported in pattern mode (default 100).")]
            int limit = 100,
            [SkillParam("JSON array of per-item objects for batch execution on set_settings, platform_settings, sprite_settings, or reimport.")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "get_settings":
                    return GetSettings(assetPath);
                case "set_settings":
                    return !string.IsNullOrEmpty(items)
                        ? SetSettingsBatch(items)
                        : SetSettingsSingle(
                            assetPath,
                            textureType, maxSize, filterMode, compression, mipmapEnabled, sRGB, readable, alphaIsTransparency, pixelsPerUnit, wrapMode, npotScale, spriteMode,
                            globalScale, useFileScale, importBlendShapes, importVisibility, importCameras, importLights,
                            meshCompression, optimizeMeshPolygons, optimizeMeshVertices, generateSecondaryUV, generateColliders,
                            keepQuads, weldVertices, importNormals, importTangents, animationType, importAnimation, materialImportMode, importMaterials,
                            forceToMono, loadInBackground, ambisonic, loadType, compressionFormat, quality, sampleRateSetting);
                case "get_platform_settings":
                    return TextureSkills.PlatformSettings(assetPath, platform);
                case "platform_settings":
                    return !string.IsNullOrEmpty(items)
                        ? PlatformSettingsBatch(items)
                        : TextureSkills.PlatformSettings(assetPath, platform, maxSize, format, compressionQuality, overridden);
                case "sprite_settings":
                    return !string.IsNullOrEmpty(items)
                        ? SpriteSettingsBatch(items)
                        : TextureSkills.SpriteSettings(assetPath, spriteMode, pixelsPerUnit, packingTag, pivotX, pivotY);
                case "mesh_info":
                    return ModelSkills.GetMeshInfo(name, instanceId, path, assetPath, entityId);
                case "material_mapping":
                    return ModelSkills.GetMaterialMapping(assetPath);
                case "get_animation_clips":
                    return ModelSkills.AnimationClips(assetPath);
                case "get_skeleton":
                    return ModelSkills.Skeleton(assetPath);
                case "animation_clips":
                    return ModelSkills.AnimationClips(assetPath, clips);
                case "skeleton":
                    return ModelSkills.Skeleton(assetPath, animationType, avatarSetup, optimizeGameObjects);
                case "reimport":
                    if (!string.IsNullOrEmpty(items))
                        return ReimportItemsBatch(items);
                    if (!string.IsNullOrEmpty(assetPath))
                        return ReimportSingle(assetPath);
                    return ReimportByFilter(string.IsNullOrEmpty(searchFilter) ? "*" : searchFilter, folder, limit);
                default:
                    return new
                    {
                        error = $"Unknown asset_import action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
        }

        #endregion

        #region Unified Settings Dispatch

        private static object GetSettings(string assetPath)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;

            var importer = AssetImporter.GetAtPath(assetPath);
            if (importer == null)
                return new { error = $"Asset or importer not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            if (importer is TextureImporter texImporter)
                return TextureSkills.GetSettings(texImporter, assetPath);
            if (importer is ModelImporter modelImporter)
                return ModelSkills.GetSettings(modelImporter, assetPath);
            if (importer is AudioImporter audioImporter)
                return AudioSkills.GetImportSettingsInternal(audioImporter, assetPath);

            return new
            {
                success = true,
                importerType = importer.GetType().Name,
                assetPath,
                path = assetPath,
                userData = importer.userData,
                assetBundleName = importer.assetBundleName,
                assetBundleVariant = importer.assetBundleVariant
            };
        }

        private static object SetSettingsSingle(
            string assetPath,
            string textureType, int? maxSize, string filterMode, string compression, bool? mipmapEnabled, bool? sRGB, bool? readable, bool? alphaIsTransparency, float? pixelsPerUnit, string wrapMode, string npotScale, string spriteMode,
            float? globalScale, bool? useFileScale, bool? importBlendShapes, bool? importVisibility, bool? importCameras, bool? importLights,
            string meshCompression, bool? optimizeMeshPolygons, bool? optimizeMeshVertices, bool? generateSecondaryUV, bool? generateColliders,
            bool? keepQuads, bool? weldVertices, string importNormals, string importTangents, string animationType, bool? importAnimation, string materialImportMode, bool? importMaterials,
            bool? forceToMono, bool? loadInBackground, bool? ambisonic, string loadType, string compressionFormat, float? quality, string sampleRateSetting,
            string targetForError = null)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;

            var importer = AssetImporter.GetAtPath(assetPath);
            if (importer == null)
                return new { error = $"Asset or importer not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString(), target = targetForError ?? assetPath };

            if (importer is TextureImporter texImporter)
            {
                return TextureSkills.SetSettings(texImporter, assetPath,
                    textureType, maxSize, filterMode, compression, mipmapEnabled, sRGB, readable, alphaIsTransparency, pixelsPerUnit, wrapMode, npotScale, spriteMode, targetForError);
            }

            if (importer is ModelImporter modelImporter)
            {
                return ModelSkills.SetSettings(modelImporter, assetPath,
                    globalScale, useFileScale, importBlendShapes, importVisibility, importCameras, importLights,
                    meshCompression, readable, optimizeMeshPolygons, optimizeMeshVertices, generateSecondaryUV, generateColliders,
                    keepQuads, weldVertices, importNormals, importTangents, animationType, importAnimation, materialImportMode, importMaterials, targetForError);
            }

            if (importer is AudioImporter audioImporter)
            {
                return AudioSkills.SetImportSettingsInternal(audioImporter, assetPath,
                    forceToMono, loadInBackground, ambisonic, loadType, compressionFormat, quality, sampleRateSetting, targetForError);
            }

            return new
            {
                error = $"Unsupported importer type '{importer.GetType().Name}' for set_settings on '{assetPath}'. Supported: TextureImporter, ModelImporter, AudioImporter.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                parameter = "assetPath",
                target = targetForError ?? assetPath
            };
        }

        private static object SetSettingsBatch(string items)
        {
            return BatchExecutor.Execute<BatchImportSettingsItem>(items, item => SetSettingsSingle(
                item.assetPath,
                item.textureType, item.maxSize, item.filterMode, item.compression, item.mipmapEnabled, item.sRGB, item.readable, item.alphaIsTransparency, item.pixelsPerUnit, item.wrapMode, item.npotScale, item.spriteMode,
                item.globalScale, item.useFileScale, item.importBlendShapes, item.importVisibility, item.importCameras, item.importLights,
                item.meshCompression, item.optimizeMeshPolygons, item.optimizeMeshVertices, item.generateSecondaryUV, item.generateColliders,
                item.keepQuads, item.weldVertices, item.importNormals, item.importTangents, item.animationType, item.importAnimation, item.materialImportMode, item.importMaterials,
                item.forceToMono, item.loadInBackground, item.ambisonic, item.loadType, item.compressionFormat, item.quality, item.sampleRateSetting,
                targetForError: item.assetPath),
            item => item.assetPath,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: () => { AssetDatabase.StopAssetEditing(); AssetDatabase.Refresh(); });
        }

        private static object PlatformSettingsBatch(string items)
        {
            return BatchExecutor.Execute<BatchPlatformSettingsItem>(items, item =>
                TextureSkills.PlatformSettings(item.assetPath, item.platform, item.maxSize, item.format, item.compressionQuality, item.overridden),
            item => item.assetPath,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: () => { AssetDatabase.StopAssetEditing(); AssetDatabase.Refresh(); });
        }

        private static object SpriteSettingsBatch(string items)
        {
            return BatchExecutor.Execute<BatchSpriteSettingsItem>(items, item =>
                TextureSkills.SpriteSettings(item.assetPath, item.spriteMode, item.pixelsPerUnit, item.packingTag, item.pivotX, item.pivotY),
            item => item.assetPath,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: () => { AssetDatabase.StopAssetEditing(); AssetDatabase.Refresh(); });
        }

        private class BatchImportSettingsItem
        {
            public string assetPath { get; set; }
            // Texture
            public string textureType { get; set; }
            public int? maxSize { get; set; }
            public string filterMode { get; set; }
            public string compression { get; set; }
            public bool? mipmapEnabled { get; set; }
            public bool? sRGB { get; set; }
            public bool? readable { get; set; }
            public bool? alphaIsTransparency { get; set; }
            public float? pixelsPerUnit { get; set; }
            public string wrapMode { get; set; }
            public string npotScale { get; set; }
            public string spriteMode { get; set; }
            // Model
            public float? globalScale { get; set; }
            public bool? useFileScale { get; set; }
            public bool? importBlendShapes { get; set; }
            public bool? importVisibility { get; set; }
            public bool? importCameras { get; set; }
            public bool? importLights { get; set; }
            public string meshCompression { get; set; }
            public bool? optimizeMeshPolygons { get; set; }
            public bool? optimizeMeshVertices { get; set; }
            public bool? generateSecondaryUV { get; set; }
            public bool? generateColliders { get; set; }
            public bool? keepQuads { get; set; }
            public bool? weldVertices { get; set; }
            public string importNormals { get; set; }
            public string importTangents { get; set; }
            public string animationType { get; set; }
            public bool? importAnimation { get; set; }
            public string materialImportMode { get; set; }
            public bool? importMaterials { get; set; }
            // Audio
            public bool? forceToMono { get; set; }
            public bool? loadInBackground { get; set; }
            public bool? ambisonic { get; set; }
            public string loadType { get; set; }
            public string compressionFormat { get; set; }
            public float? quality { get; set; }
            public string sampleRateSetting { get; set; }
        }

        private class BatchPlatformSettingsItem
        {
            public string assetPath { get; set; }
            public string platform { get; set; }
            public int? maxSize { get; set; }
            public string format { get; set; }
            public int? compressionQuality { get; set; }
            public bool? overridden { get; set; }
        }

        private class BatchSpriteSettingsItem
        {
            public string assetPath { get; set; }
            public string spriteMode { get; set; }
            public float? pixelsPerUnit { get; set; }
            public string packingTag { get; set; }
            public string pivotX { get; set; }
            public string pivotY { get; set; }
        }

        #endregion

        #region Action: reimport

        private static object ReimportSingle(string assetPath)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;

            if (!SkillsCommon.PathExists(assetPath))
            {
                var projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                var fullPath = Path.Combine(projectRoot, assetPath);
                if (!SkillsCommon.PathExists(fullPath))
                    return new { success = false, error = $"Asset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            }

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["reimported"] = assetPath,
                ["count"] = 1,
                ["assets"] = new[] { assetPath }
            };

            if (ServerAvailabilityHelper.AffectsScriptDomain(assetPath))
            {
                ServerAvailabilityHelper.AttachTransientUnavailableNotice(
                    result,
                    $"Reimported script-domain asset: {assetPath}. Unity may briefly reload the script domain.",
                    alwaysInclude: true);
            }
            else
            {
                ServerAvailabilityHelper.AttachTransientUnavailableNotice(
                    result,
                    $"Asset reimport completed: {assetPath}. Unity may still be refreshing assets.",
                    alwaysInclude: false);
            }

            return result;
        }

        private static object ReimportItemsBatch(string items)
        {
            return BatchExecutor.Execute<BatchReimportItem>(items, item =>
            {
                if (Validate.Required(item.assetPath, "assetPath") is object reqErr) return reqErr;
                if (Validate.SafePath(item.assetPath, "assetPath") is object pathErr) return pathErr;
                if (!SkillsCommon.PathExists(item.assetPath))
                    return new { error = $"Asset not found: {item.assetPath}", target = item.assetPath };

                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(item.assetPath);
                if (asset != null) WorkflowManager.SnapshotObject(asset);

                AssetDatabase.ImportAsset(item.assetPath, ImportAssetOptions.ForceUpdate);
                return new { target = item.assetPath, reimported = item.assetPath, success = true };
            }, item => item.assetPath,
            setup: () => AssetDatabase.StartAssetEditing(),
            teardown: () => { AssetDatabase.StopAssetEditing(); AssetDatabase.Refresh(); });
        }

        private static object ReimportByFilter(string searchFilter, string folder, int limit)
        {
            if (Validate.SafePath(folder, "folder") is object folderErr) return folderErr;
            if (limit < 1)
                return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };

            var guids = AssetDatabase.FindAssets(searchFilter, new[] { folder });
            var reimported = new List<string>();

            foreach (var guid in guids.Take(limit))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(p);
                if (asset != null) WorkflowManager.SnapshotObject(asset);

                AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
                reimported.Add(p);
            }

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["reimported"] = reimported.FirstOrDefault(),
                ["count"] = reimported.Count,
                ["assets"] = reimported
            };

            if (reimported.Any(ServerAvailabilityHelper.AffectsScriptDomain))
            {
                ServerAvailabilityHelper.AttachTransientUnavailableNotice(
                    result,
                    "Batch reimport included script-domain assets. Unity may briefly reload the script domain.",
                    alwaysInclude: true);
            }
            else
            {
                ServerAvailabilityHelper.AttachTransientUnavailableNotice(
                    result,
                    "Batch reimport completed. Unity may still be refreshing assets.",
                    alwaysInclude: false);
            }

            return result;
        }

        private class BatchReimportItem
        {
            public string assetPath { get; set; }
        }

        #endregion
    }
}

// Producer:Betsy
