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
        static partial void RegisterMaterialPlanners()
        {
            RegisterPlanner("material", "create", AnalyzeMaterialCreateAction);
            RegisterPlanner("material", "assign", AnalyzeMaterialAssignAction);
            RegisterPlanner("material", "patch", AnalyzeMaterialPatchAction);
            RegisterPlanner("material", "duplicate", AnalyzeMaterialDuplicateAction);
            RegisterPlanner("material", "delete", AnalyzeMaterialDeleteAction);
        }

        private static void AnalyzeMaterialCreateAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeMaterialCreateBatch(validation, plan);
            else
                AnalyzeMaterialCreate(validation, plan);
        }

        private static void AnalyzeMaterialAssignAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeMaterialAssignBatch(validation, plan);
            else
                AnalyzeMaterialAssign(validation, plan);
        }

        private static void AnalyzeMaterialPatchAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeMaterialPatchBatch(validation, plan);
            else
                AnalyzeMaterialPatch(validation, plan);
        }

        private static void AnalyzeMaterialDuplicateAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeMaterialDuplicateBatch(validation, plan);
            else
                AnalyzeMaterialDuplicate(validation, plan);
        }

        private static void AnalyzeMaterialDeleteAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeMaterialDeleteBatch(validation, plan);
            else
                AnalyzeMaterialDelete(validation, plan);
        }

        private static void AnalyzeMaterialCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var name = GetStringArg(args, "name");
            AddErrorFromValidation(validation, Validate.Required(name, "name"), "name");

            var savePath = GetStringArg(args, "savePath");
            bool savePathSafe = true;
            if (!string.IsNullOrEmpty(savePath) && Validate.SafePath(savePath, "savePath") is object saveErr)
            {
                AddSemanticError(validation, "savePath", ExtractError(saveErr));
                savePathSafe = false;
            }

            var resolvedShaderName = ResolveShaderName(GetStringArg(args, "shaderName"), validation);
            string resolvedPath = null;
            if (!string.IsNullOrEmpty(savePath) && !string.IsNullOrEmpty(name))
            {
                if (savePathSafe && !MaterialSkills.TryResolveMaterialSavePath(savePath, name, out resolvedPath, out var resolveErr))
                    AddSemanticError(validation, "savePath", ExtractError(resolveErr));
            }
            else if (string.IsNullOrEmpty(savePath))
                AddWarning(validation, "Material will be created in memory only because savePath is omitted.");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(
                    plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Create Material",
                            ["target"] = name,
                            ["shader"] = resolvedShaderName,
                            ["savePath"] = resolvedPath
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["name"] = name,
                            ["shader"] = resolvedShaderName,
                            ["path"] = resolvedPath,
                            ["renderPipeline"] = ProjectSkills.DetectRenderPipeline().ToString(),
                            ["persistent"] = !string.IsNullOrEmpty(resolvedPath)
                        }
                    });
            }
        }

        private static void AnalyzeMaterialCreateBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeMaterialCreate(iv, null);

                var name = GetStringArg(item, "name");
                var savePath = GetStringArg(item, "savePath");
                var resolvedShader = ResolveShaderName(GetStringArg(item, "shaderName"), iv);

                ctx.ReportDelegatedErrors(i, iv);
                foreach (var warning in iv.Warnings)
                    AddWarning(validation, $"items[{i}]: {warning}");

                ctx.AddItemPlan(i,
                    name,
                    iv.SemanticErrors.Count == 0,
                    iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());

                if (iv.SemanticErrors.Count == 0)
                {
                    string resolvedPath = null;
                    if (!string.IsNullOrEmpty(savePath) && !string.IsNullOrEmpty(name))
                        MaterialSkills.TryResolveMaterialSavePath(savePath, name, out resolvedPath, out _);
                    creates.Add(new Dictionary<string, object>
                    {
                        ["name"] = name,
                        ["shader"] = resolvedShader,
                        ["path"] = resolvedPath
                    });
                }
            }
            ctx.EmitPlan("Create Materials (batch)", create: creates);
        }

        private static void AnalyzeMaterialAssign(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var materialPath = GetStringArg(args, "materialPath");
            AddErrorFromValidation(validation, Validate.Required(materialPath, "materialPath"), "materialPath");

            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }

            Renderer renderer = null;
            if (target.LiveObject != null)
            {
                renderer = target.LiveObject.GetComponent<Renderer>();
                if (renderer == null)
                {
                    AddSemanticError(validation, "renderer", "No Renderer component found");
                    return;
                }
            }
            else
            {
                WarnIfPending(validation, "target", target);
            }

            if (string.IsNullOrEmpty(materialPath))
                return;

            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                AddSemanticError(validation, "materialPath", $"Material not found: {materialPath}");
                return;
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var assigned = new Dictionary<string, object>
                {
                    ["target"] = target.Path,
                    ["material"] = materialPath
                };
                if (renderer != null)
                    assigned["rendererType"] = renderer.GetType().Name;
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Assign Material",
                            ["target"] = target.Path,
                            ["materialPath"] = materialPath
                        }
                    },
                    modify: new List<object> { assigned });
            }
        }

        private static void AnalyzeMaterialAssignBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeMaterialAssign(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var warning in iv.Warnings)
                    AddWarning(validation, $"items[{i}]: {warning}");

                var target = ResolveTarget(item);
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    iv.SemanticErrors.Count == 0,
                    iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());

                if (iv.SemanticErrors.Count == 0 && target.Error == null)
                    modifies.Add(new Dictionary<string, object>
                    {
                        ["target"] = target.Path,
                        ["material"] = GetStringArg(item, "materialPath")
                    });
            }
            ctx.EmitPlan("Assign Materials (batch)", modify: modifies);
        }

        private static readonly string[] MaterialPatchFieldNames =
        {
            "shader", "color", "baseColor", "emission", "floats", "ints",
            "vectors", "textures", "tiling", "offset", "keywords", "renderQueue", "giFlags"
        };

        private static void AnalyzeMaterialPatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan, bool batchContext = false)
        {
            var args = validation.Args;
            var presentFields = MaterialPatchFieldNames
                .Where(f => args != null && args.TryGetValue(f, StringComparison.OrdinalIgnoreCase, out var tok) && tok != null && tok.Type != JTokenType.Null)
                .ToArray();

            if (presentFields.Length == 0)
                AddSemanticError(validation, "patch", "At least one patch field is required (shader, color, baseColor, emission, floats, ints, vectors, textures, tiling, offset, keywords, renderQueue, giFlags).");

            var giFlags = GetStringArg(args, "giFlags");
            if (!string.IsNullOrEmpty(giFlags) && !Enum.TryParse<MaterialGlobalIlluminationFlags>(giFlags, true, out _))
                AddSemanticError(validation, "giFlags", $"Invalid GI flags: {giFlags}. Valid values: None, RealtimeEmissive, BakedEmissive, EmissiveIsBlack, AnyEmissive.");

            var shaderName = GetStringArg(args, "shader");
            if (!string.IsNullOrEmpty(shaderName) && Shader.Find(shaderName) == null)
                AddSemanticError(validation, "shader", $"Shader not found: {shaderName}");

            var path = GetStringArg(args, "path");
            var entityId = GetStringArg(args, "entityId");
            string targetLabel = path;
            bool targetAvailable = false;

            if (!UnityObjectIdUtility.IsGivenEntityId(entityId) && !string.IsNullOrEmpty(path) && (path.StartsWith("Assets/") || path.EndsWith(".mat")))
            {
                targetAvailable = AssetDatabase.LoadAssetAtPath<Material>(path) != null;
                if (!targetAvailable)
                    AddSemanticError(validation, "path", $"Material asset not found: {path}");
            }
            else
            {
                var target = ResolveTarget(args);
                if (target.Error != null)
                {
                    AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                }
                else
                {
                    targetLabel = target.Path;
                    if (target.LiveObject != null)
                    {
                        var renderer = target.LiveObject.GetComponent<Renderer>();
                        if (renderer == null)
                            AddSemanticError(validation, "renderer", "No Renderer component found");
                        else if (renderer.sharedMaterial == null)
                            AddSemanticError(validation, "material", "No material assigned to renderer");
                        else targetAvailable = true;
                    }
                    else
                    {
                        WarnIfPending(validation, "target", target);
                    }
                }
            }

            if (targetAvailable && validation.SemanticErrors.Count == 0)
            {
                var preview = MaterialSkills.PreviewPatch(args, batchContext);
                if (SkillResultHelper.TryGetError(preview, out var previewError))
                    AddSemanticError(validation, "patch", previewError);
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Patch Material",
                            ["target"] = targetLabel ?? "(unresolved)",
                            ["fields"] = presentFields
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = targetLabel ?? "(unresolved)",
                            ["fields"] = presentFields
                        }
                    });
            }
        }

        private static void AnalyzeMaterialPatchBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeMaterialPatch(iv, null, batchContext: true);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var warning in iv.Warnings)
                    AddWarning(validation, $"items[{i}]: {warning}");

                var label = InferPrimaryTarget(item);
                ctx.AddItemPlan(i, label, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["target"] = label });
            }
            ctx.EmitPlan("Patch Materials (batch)", modify: modifies);
        }

        private static void AnalyzeMaterialDuplicate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var sourcePath = GetStringArg(args, "sourcePath");
            var newName = GetStringArg(args, "newName");
            var savePath = GetStringArg(args, "savePath");

            AddErrorFromValidation(validation, Validate.Required(sourcePath, "sourcePath"), "sourcePath");
            AddErrorFromValidation(validation, Validate.Required(newName, "newName"), "newName");

            if (!string.IsNullOrEmpty(sourcePath))
            {
                if (Validate.SafePath(sourcePath, "sourcePath") is object srcErr)
                    AddSemanticError(validation, "sourcePath", ExtractError(srcErr));
                else if (AssetDatabase.LoadAssetAtPath<Material>(sourcePath) == null)
                    AddSemanticError(validation, "sourcePath", $"Source material not found: {sourcePath}");
            }

            string resolvedPath = null;
            if (!string.IsNullOrEmpty(savePath) && Validate.SafePath(savePath, "savePath") is object saveErr)
            {
                AddSemanticError(validation, "savePath", ExtractError(saveErr));
            }
            else if (!string.IsNullOrEmpty(sourcePath) && !string.IsNullOrEmpty(newName))
            {
                var effective = string.IsNullOrEmpty(savePath)
                    ? Path.Combine(Path.GetDirectoryName(sourcePath) ?? "Assets", newName + ".mat").Replace("\\", "/")
                    : savePath;
                if (!MaterialSkills.TryResolveMaterialSavePath(effective, newName, out resolvedPath, out var resolveErr))
                    AddSemanticError(validation, "savePath", ExtractError(resolveErr));
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Duplicate Material",
                            ["source"] = sourcePath,
                            ["target"] = resolvedPath ?? newName
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["name"] = newName,
                            ["sourcePath"] = sourcePath,
                            ["path"] = resolvedPath
                        }
                    });
            }
        }

        private static void AnalyzeMaterialDuplicateBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeMaterialDuplicate(iv, null);
                ctx.ReportDelegatedErrors(i, iv);

                var label = GetStringArg(item, "newName") ?? GetStringArg(item, "sourcePath");
                ctx.AddItemPlan(i, label, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    creates.Add(new Dictionary<string, object> { ["name"] = GetStringArg(item, "newName"), ["sourcePath"] = GetStringArg(item, "sourcePath") });
            }
            ctx.EmitPlan("Duplicate Materials (batch)", create: creates);
        }

        private static void AnalyzeMaterialDelete(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var targetPath = GetStringArg(args, "path", "materialPath");
            if (string.IsNullOrEmpty(targetPath))
            {
                AddSemanticError(validation, "path", "Provide path or materialPath of the material asset to delete.");
            }
            else if (Validate.SafePath(targetPath, "path", isDelete: true) is object safeErr)
            {
                AddSemanticError(validation, "path", ExtractError(safeErr));
            }
            else if (!SkillsCommon.PathExists(targetPath))
            {
                AddSemanticError(validation, "path", $"Material asset not found: {targetPath}");
            }
            else if (AssetDatabase.LoadAssetAtPath<Material>(targetPath) == null)
            {
                AddSemanticError(validation, "path", $"Asset at '{targetPath}' is not a Material asset.");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Delete Material",
                            ["target"] = targetPath ?? "(unresolved)"
                        }
                    },
                    delete: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["type"] = "Material",
                            ["path"] = targetPath
                        }
                    });
            }
        }

        private static void AnalyzeMaterialDeleteBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var deletes = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeMaterialDelete(iv, null);
                ctx.ReportDelegatedErrors(i, iv);

                var targetPath = GetStringArg(item, "path", "materialPath");
                ctx.AddItemPlan(i, targetPath, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    deletes.Add(new Dictionary<string, object> { ["type"] = "Material", ["path"] = targetPath });
            }
            ctx.EmitPlan("Delete Materials (batch)", delete: deletes);
        }
    }
}

// Producer:Betsy
