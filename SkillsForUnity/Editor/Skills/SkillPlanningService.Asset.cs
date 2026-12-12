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
        static partial void RegisterAssetPlanners()
        {
            // asset
            RegisterPlanner("asset", "import", AnalyzeAssetImportAction);
            RegisterPlanner("asset", "move", AnalyzeAssetMoveAction);
            RegisterPlanner("asset", "copy", AnalyzeAssetCopyAction);
            RegisterPlanner("asset", "rename", AnalyzeAssetRenameAction);
            RegisterPlanner("asset", "delete", AnalyzeAssetDeleteAction);
            RegisterPlanner("asset", "create_folder", AnalyzeAssetCreateFolderAction);
            RegisterPlanner("asset", "labels", AnalyzeAssetLabelsAction);

            // asset_import
            RegisterPlanner("asset_import", "set_settings", AnalyzeAssetImportSetSettingsAction);
            RegisterPlanner("asset_import", "platform_settings", AnalyzeAssetImportPlatformSettingsAction);
            RegisterPlanner("asset_import", "sprite_settings", AnalyzeAssetImportSpriteSettingsAction);
            RegisterPlanner("asset_import", "animation_clips", AnalyzeAssetImportAnimationClips);
            RegisterPlanner("asset_import", "skeleton", AnalyzeAssetImportSkeleton);
            RegisterPlanner("asset_import", "reimport", AnalyzeAssetImportReimportAction);

            // audio
            RegisterPlanner("audio", "source", AnalyzeAudioSourceAction);
            RegisterPlanner("audio", "mixer_create", AnalyzeAudioMixerCreate);
            RegisterPlanner("audio", "mixer_configure", AnalyzeAudioMixerConfigure);
            RegisterPlanner("audio", "import_settings", AnalyzeAudioImportSettingsAction);
        }

        #region asset planners

        private static void AnalyzeAssetImportAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetImportBatch(validation, plan);
            else
                AnalyzeAssetImport(validation, plan);
        }

        private static void AnalyzeAssetMoveAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetMoveBatch(validation, plan);
            else
                AnalyzeAssetMove(validation, plan);
        }

        private static void AnalyzeAssetDeleteAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetDeleteBatch(validation, plan);
            else
                AnalyzeAssetDelete(validation, plan);
        }

        private static void AnalyzeAssetCopyAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetCopyBatch(validation, plan);
            else
                AnalyzeAssetCopy(validation, plan);
        }

        private static void AnalyzeAssetRenameAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetRenameBatch(validation, plan);
            else
                AnalyzeAssetRename(validation, plan);
        }

        private static void AnalyzeAssetCreateFolderAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetCreateFolderBatch(validation, plan);
            else
                AnalyzeAssetCreateFolder(validation, plan);
        }

        private static void AnalyzeAssetLabelsAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeAssetLabelsBatch(validation, plan);
            else
                AnalyzeAssetLabels(validation, plan);
        }

        private static void AnalyzeAssetImport(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var sourcePath = GetStringArg(args, "sourcePath");
            var destinationPath = GetStringArg(args, "destinationPath");
            AddErrorFromValidation(validation, Validate.Required(sourcePath, "sourcePath"), "sourcePath");
            AddErrorFromValidation(validation, Validate.Required(destinationPath, "destinationPath"), "destinationPath");

            if (!string.IsNullOrEmpty(sourcePath))
            {
                bool isDir = Directory.Exists(sourcePath);
                if (!File.Exists(sourcePath) && !isDir)
                    AddSemanticError(validation, "sourcePath", $"Source not found: {sourcePath}");
                else if (isDir)
                    AddSemanticError(validation, "sourcePath", $"Source path must be a file, not a directory: {sourcePath}");
            }
            if (!string.IsNullOrEmpty(destinationPath) && Validate.SafePath(destinationPath, "destinationPath") is object dstErr)
                AddSemanticError(validation, "destinationPath", ExtractError(dstErr));

            if (plan != null)
            {
                MarkSemantic(plan);
                var dir = string.IsNullOrEmpty(destinationPath) ? null : Path.GetDirectoryName(destinationPath)?.Replace("\\", "/");
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Import Asset",
                            ["target"] = destinationPath,
                            ["sourcePath"] = sourcePath
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["sourcePath"] = sourcePath,
                            ["destinationPath"] = destinationPath,
                            ["createsDirectory"] = !string.IsNullOrEmpty(dir) && !Directory.Exists(dir)
                        }
                    });
            }
        }

        private static void AnalyzeAssetImportBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeAssetImport(iv, null);
                ctx.ReportDelegatedErrors(i, iv);

                ctx.AddItemPlan(i,
                    GetStringArg(item, "destinationPath") ?? GetStringArg(item, "sourcePath"),
                    iv.SemanticErrors.Count == 0,
                    iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());

                if (iv.SemanticErrors.Count == 0)
                {
                    creates.Add(new Dictionary<string, object>
                    {
                        ["sourcePath"] = GetStringArg(item, "sourcePath"),
                        ["destinationPath"] = GetStringArg(item, "destinationPath")
                    });
                }
            }
            ctx.EmitPlan("Import Assets (batch)", create: creates);
        }

        private static void AnalyzeAssetDelete(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var assetPath = GetStringArg(validation.Args, "assetPath", "path");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            if (!string.IsNullOrEmpty(assetPath) && Validate.SafePath(assetPath, "assetPath", isDelete: true) is object pathErr)
                AddSemanticError(validation, "assetPath", ExtractError(pathErr));
            if (!string.IsNullOrEmpty(assetPath) && !SkillsCommon.PathExists(assetPath))
                AddSemanticError(validation, "assetPath", $"Asset not found: {assetPath}");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Delete Asset",
                            ["target"] = assetPath
                        }
                    },
                    delete: new List<object>
                    {
                        new Dictionary<string, object> { ["target"] = assetPath }
                    });
            }
        }

        private static void AnalyzeAssetDeleteBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var deletes = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var path = GetStringArg(item, "assetPath", "path");
                var errors = new List<string>();
                if (Validate.Required(path, "assetPath") is object pathRequired)
                    errors.Add(ExtractError(pathRequired));
                else
                {
                    if (Validate.SafePath(path, "assetPath", isDelete: true) is object pathErr)
                        errors.Add(ExtractError(pathErr));
                    if (!SkillsCommon.PathExists(path))
                        errors.Add($"Asset not found: {path}");
                }

                ctx.ReportItemErrors(i, errors);
                ctx.AddItemPlan(i, path, errors.Count == 0, errors.ToArray());

                if (errors.Count == 0)
                    deletes.Add(new Dictionary<string, object> { ["target"] = path });
            }
            ctx.EmitPlan("Delete Assets (batch)", delete: deletes);
        }

        private static void AnalyzeAssetMove(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var sourcePath = GetStringArg(args, "sourcePath");
            var destinationPath = GetStringArg(args, "destinationPath");
            AddErrorFromValidation(validation, Validate.Required(sourcePath, "sourcePath"), "sourcePath");
            AddErrorFromValidation(validation, Validate.Required(destinationPath, "destinationPath"), "destinationPath");

            if (!string.IsNullOrEmpty(sourcePath) && Validate.SafePath(sourcePath, "sourcePath") is object srcErr)
                AddSemanticError(validation, "sourcePath", ExtractError(srcErr));
            if (!string.IsNullOrEmpty(destinationPath) && Validate.SafePath(destinationPath, "destinationPath") is object dstErr)
                AddSemanticError(validation, "destinationPath", ExtractError(dstErr));
            if (!string.IsNullOrEmpty(sourcePath) && !SkillsCommon.PathExists(sourcePath))
                AddSemanticError(validation, "sourcePath", $"Asset not found: {sourcePath}");
            if (!string.IsNullOrEmpty(destinationPath) && AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(destinationPath) != null)
                AddWarning(validation, $"Destination already exists and may cause move failure: {destinationPath}");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Move Asset",
                            ["target"] = sourcePath,
                            ["destinationPath"] = destinationPath
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object> { ["from"] = sourcePath, ["to"] = destinationPath }
                    });
            }
        }

        private static void AnalyzeAssetMoveBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeAssetMove(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var warning in iv.Warnings)
                    AddWarning(validation, $"items[{i}]: {warning}");

                ctx.AddItemPlan(i,
                    GetStringArg(item, "sourcePath"),
                    iv.SemanticErrors.Count == 0,
                    iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());

                if (iv.SemanticErrors.Count == 0)
                {
                    modifies.Add(new Dictionary<string, object>
                    {
                        ["from"] = GetStringArg(item, "sourcePath"),
                        ["to"] = GetStringArg(item, "destinationPath")
                    });
                }
            }
            ctx.EmitPlan("Move Assets (batch)", modify: modifies);
        }

        private static void AnalyzeAssetCopy(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var destinationPath = GetStringArg(args, "destinationPath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");

            if (!string.IsNullOrEmpty(assetPath))
            {
                if (Validate.SafePath(assetPath, "assetPath") is object srcErr)
                    AddSemanticError(validation, "assetPath", ExtractError(srcErr));
                else if (!SkillsCommon.PathExists(assetPath))
                    AddSemanticError(validation, "assetPath", $"Asset not found: {assetPath}");
            }
            if (!string.IsNullOrEmpty(destinationPath) && Validate.SafePath(destinationPath, "destinationPath") is object dstErr)
                AddSemanticError(validation, "destinationPath", ExtractError(dstErr));

            if (plan != null)
            {
                MarkSemantic(plan);
                var predicted = !string.IsNullOrEmpty(destinationPath)
                    ? destinationPath
                    : (!string.IsNullOrEmpty(assetPath) ? AssetDatabase.GenerateUniqueAssetPath(assetPath) : "(unresolved)");
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = "Copy Asset", ["source"] = assetPath, ["target"] = predicted }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object> { ["original"] = assetPath, ["copy"] = predicted }
                    });
            }
        }

        private static void AnalyzeAssetCopyBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeAssetCopy(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                var src = GetStringArg(item, "assetPath");
                ctx.AddItemPlan(i, src, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    creates.Add(new Dictionary<string, object> { ["original"] = src, ["copy"] = GetStringArg(item, "destinationPath") });
            }
            ctx.EmitPlan("Copy Assets (batch)", create: creates);
        }

        private static void AnalyzeAssetRename(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var newName = GetStringArg(args, "newName");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            AddErrorFromValidation(validation, Validate.Required(newName, "newName"), "newName");

            if (!string.IsNullOrEmpty(assetPath))
            {
                if (Validate.SafePath(assetPath, "assetPath") is object safeErr)
                    AddSemanticError(validation, "assetPath", ExtractError(safeErr));
                else if (!SkillsCommon.PathExists(assetPath))
                    AddSemanticError(validation, "assetPath", $"Asset not found: {assetPath}");
            }
            if (!string.IsNullOrEmpty(newName) && (newName.Contains("/") || newName.Contains("\\") || newName.Contains("..")))
                AddSemanticError(validation, "newName", "newName must not contain path separators");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = "Rename Asset", ["target"] = assetPath, ["newName"] = newName }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object> { ["from"] = assetPath, ["newName"] = newName }
                    });
            }
        }

        private static void AnalyzeAssetRenameBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeAssetRename(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                var src = GetStringArg(item, "assetPath");
                ctx.AddItemPlan(i, src, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["from"] = src, ["newName"] = GetStringArg(item, "newName") });
            }
            ctx.EmitPlan("Rename Assets (batch)", modify: modifies);
        }

        private static void AnalyzeAssetCreateFolder(SkillRouter.ParameterValidationResult validation,
            IDictionary<string, object> plan, HashSet<string> earlierFolders = null)
        {
            var folderPath = GetStringArg(validation.Args, "folderPath");
            AddErrorFromValidation(validation, Validate.Required(folderPath, "folderPath"), "folderPath");
            if (!string.IsNullOrEmpty(folderPath))
            {
                var normalized = folderPath.Replace('\\', '/');
                if (Validate.SafePath(folderPath, "folderPath") is object pathErr)
                    AddSemanticError(validation, "folderPath", ExtractError(pathErr));
                else if (Directory.Exists(folderPath) || earlierFolders?.Contains(normalized) == true)
                    AddSemanticError(validation, "folderPath", $"Folder already exists: {folderPath}");
                else
                {
                    var parent = Path.GetDirectoryName(normalized)?.Replace('\\', '/');
                    if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent) && earlierFolders?.Contains(parent) != true)
                        AddSemanticError(validation, "folderPath", $"Parent folder does not exist: {parent}");
                    else
                        earlierFolders?.Add(normalized);
                }
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create Folder", ["target"] = folderPath } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "Folder", ["path"] = folderPath } });
            }
        }

        private static void AnalyzeAssetCreateFolderBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            var earlierFolders = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeAssetCreateFolder(iv, null, earlierFolders);
                ctx.ReportDelegatedErrors(i, iv);
                var folderPath = GetStringArg(item, "folderPath");
                ctx.AddItemPlan(i, folderPath, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    creates.Add(new Dictionary<string, object> { ["type"] = "Folder", ["path"] = folderPath });
            }
            ctx.EmitPlan("Create Folders (batch)", create: creates);
        }

        private static void AnalyzeAssetLabels(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var assetPath = GetStringArg(validation.Args, "assetPath");
            var labels = GetStringArg(validation.Args, "labels");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            if (!string.IsNullOrEmpty(assetPath) && AssetDatabase.LoadMainAssetAtPath(assetPath) == null)
                AddSemanticError(validation, "assetPath", $"Asset not found: {assetPath}");

            if (plan != null)
            {
                MarkSemantic(plan);
                bool isWrite = labels != null;
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = isWrite ? "Set Asset Labels" : "Read Asset Labels", ["target"] = assetPath } },
                    modify: isWrite ? new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["labels"] = labels } } : null);
            }
        }

        private static void AnalyzeAssetLabelsBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeAssetLabels(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                var assetPath = GetStringArg(item, "assetPath");
                ctx.AddItemPlan(i, assetPath, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["assetPath"] = assetPath, ["labels"] = GetStringArg(item, "labels") });
            }
            ctx.EmitPlan("Set Asset Labels (batch)", modify: modifies);
        }

        #endregion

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
