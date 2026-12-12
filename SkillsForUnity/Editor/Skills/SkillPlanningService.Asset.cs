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
    }
}

// Producer:Betsy
