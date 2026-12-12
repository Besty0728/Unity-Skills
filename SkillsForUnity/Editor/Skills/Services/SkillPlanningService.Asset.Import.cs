using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    internal static partial class SkillPlanningService
    {
        #region asset_import planners

        private static void AnalyzeAssetImportSetSettingsAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetImportSetSettingsBatch(validation, plan);
            else
                AnalyzeAssetImportSetSettings(validation, plan);
        }

        private static void AnalyzeAssetImportSetSettings(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");

            string importerType = null;
            if (!string.IsNullOrEmpty(assetPath))
            {
                var importer = AssetImporter.GetAtPath(assetPath);
                if (importer == null)
                {
                    AddSemanticError(validation, "assetPath", $"Asset or importer not found: {assetPath}");
                }
                else if (importer is TextureImporter)
                {
                    importerType = "Texture";
                    var textureTypeArg = GetStringArg(args, "textureType");
                    var spriteModeArg = GetStringArg(args, "spriteMode");
                    ValidateOptionalEnum(validation, textureTypeArg, "textureType", SkillParamUtil.TextureTypeAliases, typeof(TextureImporterType));
                    ValidateOptionalEnum(validation, spriteModeArg, "spriteMode", null, typeof(SpriteImportMode));
                    if (!string.IsNullOrWhiteSpace(textureTypeArg) &&
                        string.Equals(textureTypeArg.Trim(), "Sprite", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(spriteModeArg) &&
                        string.Equals(spriteModeArg.Trim(), "None", StringComparison.OrdinalIgnoreCase))
                    {
                        AddSemanticError(validation, "spriteMode", "Invalid value 'None' for parameter 'spriteMode' when textureType is 'Sprite'. Valid values: Single, Multiple, Polygon.");
                    }
                    ValidateOptionalEnum(validation, GetStringArg(args, "filterMode"), "filterMode", null, typeof(FilterMode));
                    ValidateOptionalEnum(validation, GetStringArg(args, "wrapMode"), "wrapMode", null, typeof(TextureWrapMode));
                    ValidateOptionalEnum(validation, GetStringArg(args, "npotScale"), "npotScale", null, typeof(TextureImporterNPOTScale));
                    ValidateOptionalEnum(validation, GetStringArg(args, "compression"), "compression", SkillParamUtil.TextureCompressionAliases, typeof(TextureImporterCompression));
                }
                else if (importer is ModelImporter)
                {
                    importerType = "Model";
                    ValidateOptionalEnum(validation, GetStringArg(args, "meshCompression"), "meshCompression", null, typeof(ModelImporterMeshCompression));
                    ValidateOptionalEnum(validation, GetStringArg(args, "importNormals"), "importNormals", null, typeof(ModelImporterNormals));
                    ValidateOptionalEnum(validation, GetStringArg(args, "importTangents"), "importTangents", null, typeof(ModelImporterTangents));
                    ValidateOptionalEnum(validation, GetStringArg(args, "animationType"), "animationType", SkillParamUtil.ModelAnimationTypeAliases, typeof(ModelImporterAnimationType));
                    ValidateOptionalEnum(validation, GetStringArg(args, "materialImportMode"), "materialImportMode", null, typeof(ModelImporterMaterialImportMode));
                    if (assetPath.Replace('\\', '/').StartsWith("Packages/", StringComparison.OrdinalIgnoreCase))
                        AddSemanticError(validation, "assetPath", $"Model import settings cannot be persisted for a read-only asset: {assetPath}");
                }
                else if (importer is AudioImporter)
                {
                    importerType = "Audio";
                    ValidateOptionalEnum(validation, GetStringArg(args, "loadType"), "loadType", null, typeof(AudioClipLoadType));
                    ValidateOptionalEnum(validation, GetStringArg(args, "compressionFormat"), "compressionFormat", null, typeof(AudioCompressionFormat));
                    ValidateOptionalEnum(validation, GetStringArg(args, "sampleRateSetting"), "sampleRateSetting", null, typeof(AudioSampleRateSetting));
                }
                else
                {
                    AddSemanticError(validation, "assetPath", $"Unsupported importer type '{importer.GetType().Name}' for set_settings.");
                }
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Set Import Settings", ["target"] = assetPath, ["importerType"] = importerType } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["importerType"] = importerType } });
            }
        }

        private static void AnalyzeAssetImportSetSettingsBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeAssetImportSetSettings(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                var assetPath = GetStringArg(item, "assetPath");
                ctx.AddItemPlan(i, assetPath, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["assetPath"] = assetPath });
            }
            ctx.EmitPlan("Set Import Settings (batch)", modify: modifies);
        }

        private static void AnalyzeAssetImportPlatformSettingsAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var modifies = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeAssetImportPlatformSettings(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var assetPath = GetStringArg(item, "assetPath");
                    ctx.AddItemPlan(i, assetPath, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0)
                        modifies.Add(new Dictionary<string, object> { ["assetPath"] = assetPath, ["platform"] = GetStringArg(item, "platform") });
                }
                ctx.EmitPlan("Set Platform Texture Settings (batch)", modify: modifies);
            }
            else
            {
                AnalyzeAssetImportPlatformSettings(validation, plan);
            }
        }

        private static void AnalyzeAssetImportPlatformSettings(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var platform = GetStringArg(args, "platform");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            AddErrorFromValidation(validation, Validate.Required(platform, "platform"), "platform");

            if (!string.IsNullOrEmpty(platform) && Array.IndexOf(TextureSkills.ValidTexturePlatforms, platform) < 0)
                AddSemanticError(validation, "platform", ExtractError(TextureSkills.InvalidPlatformError(platform)));
            if (!string.IsNullOrEmpty(assetPath) && !(AssetImporter.GetAtPath(assetPath) is TextureImporter))
                AddSemanticError(validation, "assetPath", $"Not a texture or asset not found: {assetPath}");
            ValidateOptionalEnum(validation, GetStringArg(args, "format"), "format", null, typeof(TextureImporterFormat));

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Configure Platform Texture Settings", ["target"] = assetPath, ["platform"] = platform } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["platform"] = platform } });
            }
        }

        private static void AnalyzeAssetImportSpriteSettingsAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var modifies = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeAssetImportSpriteSettings(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var assetPath = GetStringArg(item, "assetPath");
                    ctx.AddItemPlan(i, assetPath, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0)
                        modifies.Add(new Dictionary<string, object> { ["assetPath"] = assetPath });
                }
                ctx.EmitPlan("Configure Sprite Settings (batch)", modify: modifies);
            }
            else
            {
                AnalyzeAssetImportSpriteSettings(validation, plan);
            }
        }

        private static void AnalyzeAssetImportSpriteSettings(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var pivotX = GetStringArg(args, "pivotX");
            var pivotY = GetStringArg(args, "pivotY");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");

            if ((pivotX == null) != (pivotY == null))
                AddSemanticError(validation, pivotX == null ? "pivotX" : "pivotY", "pivotX and pivotY go together: pass both, or neither.");
            if (!string.IsNullOrEmpty(assetPath) && !(AssetImporter.GetAtPath(assetPath) is TextureImporter))
                AddSemanticError(validation, "assetPath", $"Not a texture or asset not found: {assetPath}");
            ValidateOptionalEnum(validation, GetStringArg(args, "spriteMode"), "spriteMode", null, typeof(SpriteImportMode));

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Configure Sprite Import Settings", ["target"] = assetPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath } });
            }
        }

        private static void AnalyzeAssetImportAnimationClips(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var clips = GetStringArg(args, "clips");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");

            if (!string.IsNullOrEmpty(assetPath) && !(AssetImporter.GetAtPath(assetPath) is ModelImporter))
                AddSemanticError(validation, "assetPath", $"Not a model or asset not found: {assetPath}");
            if (!string.IsNullOrWhiteSpace(clips))
            {
                try { JArray.Parse(clips); }
                catch (Exception ex) { AddSemanticError(validation, "clips", $"Invalid clips JSON: {ex.Message}"); }
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                bool isWrite = !string.IsNullOrWhiteSpace(clips);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = isWrite ? "Set Model Animation Clips" : "Read Model Animation Clips", ["target"] = assetPath } },
                    modify: isWrite ? new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath } } : null);
            }
        }

        private static void AnalyzeAssetImportSkeleton(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");

            if (!string.IsNullOrEmpty(assetPath) && !(AssetImporter.GetAtPath(assetPath) is ModelImporter))
                AddSemanticError(validation, "assetPath", $"Not a model or asset not found: {assetPath}");
            ValidateOptionalEnum(validation, GetStringArg(args, "animationType"), "animationType", SkillParamUtil.ModelAnimationTypeAliases, typeof(ModelImporterAnimationType));
            ValidateOptionalEnum(validation, GetStringArg(args, "avatarSetup"), "avatarSetup", null, typeof(ModelImporterAvatarSetup));

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Configure Model Skeleton/Rig", ["target"] = assetPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath } });
            }
        }

        private static void AnalyzeAssetImportReimportAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            if (HasBatchItemsArg(args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var modifies = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var assetPath = GetStringArg(item, "assetPath");
                    var errors = new List<string>();
                    if (Validate.Required(assetPath, "assetPath") is object reqErr) errors.Add(ExtractError(reqErr));
                    else if (Validate.SafePath(assetPath, "assetPath") is object pathErr) errors.Add(ExtractError(pathErr));
                    else if (!SkillsCommon.PathExists(assetPath)) errors.Add($"Asset not found: {assetPath}");
                    ctx.ReportItemErrors(i, errors);
                    ctx.AddItemPlan(i, assetPath, errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0) modifies.Add(new Dictionary<string, object> { ["assetPath"] = assetPath });
                }
                ctx.EmitPlan("Reimport Assets (batch)", modify: modifies);
                return;
            }

            var singlePath = GetStringArg(args, "assetPath");
            if (!string.IsNullOrEmpty(singlePath))
            {
                if (Validate.SafePath(singlePath, "assetPath") is object pathErr)
                    AddSemanticError(validation, "assetPath", ExtractError(pathErr));
                else if (!SkillsCommon.PathExists(singlePath))
                    AddSemanticError(validation, "assetPath", $"Asset not found: {singlePath}");
            }
            else
            {
                var folder = GetStringArg(args, "folder") ?? "Assets";
                if (Validate.SafePath(folder, "folder") is object folderErr)
                    AddSemanticError(validation, "folder", ExtractError(folderErr));
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var target = !string.IsNullOrEmpty(singlePath) ? singlePath : (GetStringArg(args, "folder") ?? "Assets");
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Reimport Asset(s)", ["target"] = target } },
                    modify: new List<object> { new Dictionary<string, object> { ["target"] = target } });
            }
        }

        #endregion

        #region audio planners

        private static void AnalyzeAudioSourceAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            if (HasBatchItemsArg(args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var modifies = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeAudioSourceSingle(iv, null, GetStringArg(args, "operation") ?? "set");
                    ctx.ReportDelegatedErrors(i, iv);
                    var label = InferPrimaryTarget(item);
                    ctx.AddItemPlan(i, label, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0) modifies.Add(new Dictionary<string, object> { ["target"] = label });
                }
                ctx.EmitPlan("Configure AudioSources (batch)", modify: modifies);
                return;
            }

            AnalyzeAudioSourceSingle(validation, plan, null);
        }

        private static void AnalyzeAudioSourceSingle(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan, string defaultOp)
        {
            var args = validation.Args;
            var op = (GetStringArg(args, "operation") ?? defaultOp ?? string.Empty).Trim().ToLowerInvariant();
            var clipPath = GetStringArg(args, "clipPath");
            if (!string.IsNullOrEmpty(clipPath) && AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath) == null)
                AddSemanticError(validation, "clipPath", $"AudioClip not found: {clipPath}");

            if (op == "add" || op == "set" || op == "get")
            {
                var target = ResolveTarget(args);
                if (target.Error != null)
                {
                    AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                }
                else if (op != "add" && target.LiveObject != null && target.LiveObject.GetComponent<AudioSource>() == null)
                {
                    AddSemanticError(validation, "audioSource", $"No AudioSource component on {target.LiveObject.name}");
                }

                if (plan != null)
                {
                    MarkSemantic(plan);
                    SetPlanDetails(plan,
                        new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"AudioSource ({op})", ["target"] = target.Path ?? InferPrimaryTarget(args) } },
                        create: op == "add" ? new List<object> { new Dictionary<string, object> { ["target"] = target.Path, ["component"] = "AudioSource" } } : null,
                        modify: op == "set" ? new List<object> { new Dictionary<string, object> { ["target"] = target.Path, ["component"] = "AudioSource" } } : null);
                }
            }
        }

        private static void AnalyzeAudioMixerCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var mixerName = GetStringArg(args, "mixerName") ?? "NewAudioMixer";
            var folder = GetStringArg(args, "folder") ?? "Assets";
            if (mixerName.Contains("/") || mixerName.Contains("\\") || mixerName.Contains(".."))
                AddSemanticError(validation, "mixerName", "mixerName must not contain path separators");
            if (Validate.SafePath(folder, "folder") is object folderErr)
                AddSemanticError(validation, "folder", ExtractError(folderErr));

            var savePath = Path.Combine(folder, mixerName + ".mixer").Replace("\\", "/");
            if (File.Exists(savePath))
                AddSemanticError(validation, "mixerName", $"Mixer already exists: {savePath}");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create AudioMixer", ["target"] = savePath } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "AudioMixer", ["path"] = savePath } });
            }
        }

        private static void AnalyzeAudioMixerConfigure(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            if (!string.IsNullOrEmpty(assetPath) && AssetDatabase.LoadAssetAtPath<UnityEngine.Audio.AudioMixer>(assetPath) == null)
                AddSemanticError(validation, "assetPath", $"AudioMixer not found: {assetPath}");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Configure AudioMixer", ["target"] = assetPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["parameterName"] = GetStringArg(args, "parameterName") } });
            }
        }

        private static void AnalyzeAudioImportSettingsAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetImportSetSettingsBatch(validation, plan);
            else
                AnalyzeAssetImportSetSettings(validation, plan);
        }

        #endregion

        private static void ValidateOptionalEnum(
            SkillRouter.ParameterValidationResult validation,
            string rawValue,
            string paramName,
            IDictionary<string, string> aliases,
            Type enumType)
        {
            if (string.IsNullOrWhiteSpace(rawValue)) return;
            var lookup = rawValue.Trim();
            if (aliases != null && aliases.TryGetValue(lookup, out var mapped))
                lookup = mapped;
            if (!Enum.GetNames(enumType).Any(n => string.Equals(n, lookup, StringComparison.OrdinalIgnoreCase)))
                AddSemanticError(validation, paramName, $"Invalid value '{rawValue}' for parameter '{paramName}'. Valid values: {string.Join(", ", Enum.GetNames(enumType))}.");
        }
    }
}

// Producer:Betsy
