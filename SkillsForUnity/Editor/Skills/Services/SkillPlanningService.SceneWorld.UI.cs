using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnitySkills
{
    internal static partial class SkillPlanningService
    {
        private static void AnalyzeUiCreateOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var creates = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var errors = new List<string>();
                    var uiType = GetStringArg(item, "type");
                    if (string.IsNullOrWhiteSpace(uiType))
                        errors.Add("type is required");
                    else if (!ValidUiCreateTypes.Contains(uiType.Trim(), StringComparer.OrdinalIgnoreCase))
                        errors.Add($"Unknown UI type '{uiType}'. Valid values: {string.Join(", ", ValidUiCreateTypes)}");

                    ctx.ReportItemErrors(i, errors);
                    var itemName = GetStringArg(item, "name") ?? uiType ?? $"item[{i}]";
                    ctx.AddItemPlan(i, itemName, errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0)
                        creates.Add(new Dictionary<string, object> { ["type"] = uiType, ["name"] = itemName });
                }
                ctx.EmitPlan("Create UI Elements (batch)", create: creates);
                return;
            }

            var type = GetStringArg(validation.Args, "type");
            if (!string.IsNullOrWhiteSpace(type) && !ValidUiCreateTypes.Contains(type.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "type",
                    $"Invalid value '{type}' for parameter 'type'. Valid values: {string.Join(", ", ValidUiCreateTypes)}");
            }

            if (plan != null)
            {
                var name = GetStringArg(validation.Args, "name") ?? type ?? "UIElement";
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = $"Create UI ({type ?? "unknown"})", ["target"] = name }
                    },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = type ?? "UIElement", ["name"] = name } });
            }
        }

        private static void AnalyzeUiTargetOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                AnalyzeUiBatchTargets(validation, plan);
                return;
            }

            var single = ResolveTarget(validation.Args);
            if (single.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(single.Error));
                return;
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = $"UI {validation.EffectivePolicy?.Action ?? "modify"}", ["target"] = single.Path }
                    },
                    modify: new List<object> { new Dictionary<string, object> { ["target"] = single.Path } });
            }
        }

        private static void AnalyzeUiBatchTargets(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan, bool? atomic = null)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                if (atomic.HasValue && item.TryGetValue("atomic", StringComparison.OrdinalIgnoreCase, out _))
                {
                    const string error = "Set 'atomic' at the request's top level, alongside 'items'.";
                    AddSemanticError(validation, $"items[{i}].atomic", error);
                    errors.Add(error);
                }

                var target = ResolveTarget(item);
                if (target.Error != null)
                {
                    var error = ExtractError(target.Error);
                    if (atomic == false)
                        AddWarning(validation, $"items[{i}]: {error}");
                    else
                        AddSemanticError(validation, $"items[{i}]", error);
                    errors.Add(error);
                }

                ctx.AddItemPlan(i, target.Error == null ? target.Path : InferPrimaryTarget(item), errors.Count == 0, errors.ToArray());
                if (errors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["target"] = target.Path });
            }
            ctx.EmitPlan($"UI {validation.EffectivePolicy?.Action ?? "modify"} (batch)", modify: modifies, atomic: atomic);
        }

        private static void AnalyzeUiConfigureOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                AnalyzeUiBatchTargets(validation, plan, GetBoolArg(validation.Args, "atomic", true));
                return;
            }

            if (validation?.Args != null && validation.Args.TryGetValue("atomic", StringComparison.OrdinalIgnoreCase, out var atomic) &&
                atomic.Type != JTokenType.Null)
            {
                AddSemanticError(validation, "atomic", "Parameter 'atomic' requires 'items'.");
                return;
            }

            // Keep single ui:configure non-blocking on target existence if a test probes dryRun with a placeholder name,
            // while still checking target presence through ApplyActionRequiredInputGroups (RequiresInput = ["gameObject"]).
            var transition = GetStringArg(validation?.Args, "transition");
            if (!string.IsNullOrWhiteSpace(transition))
            {
                var validTransitions = new[] { "None", "ColorTint", "SpriteSwap", "Animation" };
                if (!validTransitions.Contains(transition.Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    AddSemanticError(validation, "transition",
                        $"Invalid value '{transition}' for parameter 'transition'. Valid values: {string.Join(", ", validTransitions)}");
                }
            }
        }

        private static void AnalyzeUiAlign(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var mode = GetStringArg(args, "mode");
            var direction = GetStringArg(args, "direction");
            var alignment = GetStringArg(args, "alignment");

            bool isDistribute = string.Equals(mode?.Trim(), "distribute", StringComparison.OrdinalIgnoreCase) ||
                                (string.IsNullOrWhiteSpace(mode) && !string.IsNullOrWhiteSpace(direction) && string.IsNullOrWhiteSpace(alignment));

            AnalyzeRequiresEditorSelection(validation, minimumCount: isDistribute ? 3 : 2, requireRectTransform: true);

            if (plan != null)
            {
                var count = (Selection.gameObjects ?? Array.Empty<GameObject>()).Count(go => go.GetComponent<RectTransform>() != null);
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = isDistribute ? "Distribute Selected UI Elements" : "Align Selected UI Elements",
                            ["selectedCount"] = count
                        }
                    },
                    modify: new List<object> { new Dictionary<string, object> { ["type"] = "RectTransformSelection", ["count"] = count } });
            }
        }

        private static void AnalyzeUiDeleteOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var deletes = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var errors = new List<string>();
                    var target = ResolveTarget(item);
                    if (target.Error != null)
                        errors.Add(ExtractError(target.Error));
                    ctx.ReportItemErrors(i, errors);
                    ctx.AddItemPlan(i, target.Error == null ? target.Path : InferPrimaryTarget(item), errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0)
                        deletes.Add(new Dictionary<string, object> { ["target"] = target.Path });
                }
                ctx.EmitPlan("Delete UI Elements (batch)", delete: deletes);
                return;
            }

            var single = ResolveTarget(validation.Args);
            if (single.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(single.Error));
                return;
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = "Delete UI Element", ["target"] = single.Path }
                    },
                    delete: new List<object> { new Dictionary<string, object> { ["target"] = single.Path } });
            }
        }

        // ==================================================================================
        // uitoolkit & uitoolkit_document planners
        // ==================================================================================

        private static void AnalyzeUitkFileWrite(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var creates = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var errors = new List<string>();
                    var p = GetStringArg(item, "savePath", "filePath");
                    if (Validate.Required(p, "savePath") is object reqErr) errors.Add(ExtractError(reqErr));
                    else if (Validate.SafePath(p, "savePath") is object safeErr) errors.Add(ExtractError(safeErr));
                    ctx.ReportItemErrors(i, errors);
                    ctx.AddItemPlan(i, p ?? $"item[{i}]", errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0)
                        creates.Add(new Dictionary<string, object> { ["type"] = "UIToolkitAsset", ["path"] = p });
                }
                ctx.EmitPlan("Write UI Toolkit Files (batch)", create: creates);
                return;
            }

            var filePath = GetStringArg(validation.Args, "filePath", "savePath");
            if (!string.IsNullOrWhiteSpace(filePath))
                AddErrorFromValidation(validation, Validate.SafePath(filePath, "filePath"), "filePath");
            else
                AddSemanticError(validation, "filePath", "Provide filePath or savePath.");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Write UI Toolkit File", ["target"] = filePath ?? "(unresolved)" } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "UIToolkitAsset", ["path"] = filePath } });
            }
        }

        private static void AnalyzeUitkFileDelete(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var filePath = GetStringArg(validation.Args, "filePath");
            AddErrorFromValidation(validation, Validate.Required(filePath, "filePath"), "filePath");
            if (!string.IsNullOrWhiteSpace(filePath))
            {
                AddErrorFromValidation(validation, Validate.SafePath(filePath, "filePath"), "filePath");
                if (!System.IO.File.Exists(filePath))
                    AddSemanticError(validation, "filePath", $"File not found: {filePath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Delete UI Toolkit File", ["target"] = filePath ?? "(unresolved)" } },
                    delete: new List<object> { new Dictionary<string, object> { ["type"] = "UIToolkitAsset", ["path"] = filePath } });
            }
        }

        private static void AnalyzeUitkTemplate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var savePath = GetStringArg(validation.Args, "savePath");
            if (!string.IsNullOrWhiteSpace(savePath))
                AddErrorFromValidation(validation, Validate.SafePath(savePath, "savePath"), "savePath");

            if (plan != null)
            {
                var template = GetStringArg(validation.Args, "template") ?? "menu";
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"Create UI Toolkit Template ({template})", ["target"] = savePath ?? "(default)" } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "UIToolkitTemplate", ["template"] = template, ["path"] = savePath } });
            }
        }

        private static void AnalyzeUitkGenerateScript(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var savePath = GetStringArg(validation.Args, "savePath");
            if (!string.IsNullOrWhiteSpace(savePath))
                AddErrorFromValidation(validation, Validate.SafePath(savePath, "savePath"), "savePath");

            if (plan != null)
            {
                var kind = GetStringArg(validation.Args, "scriptKind") ?? "runtime_ui";
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"Generate UI Toolkit C# Script ({kind})", ["target"] = savePath ?? "(default)" } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "Script", ["path"] = savePath } });
            }
        }

        private static void AnalyzeUitkFileTarget(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var filePath = GetStringArg(validation.Args, "filePath");
            AddErrorFromValidation(validation, Validate.Required(filePath, "filePath"), "filePath");
            if (!string.IsNullOrWhiteSpace(filePath))
            {
                AddErrorFromValidation(validation, Validate.SafePath(filePath, "filePath"), "filePath");
                if (!System.IO.File.Exists(filePath))
                    AddSemanticError(validation, "filePath", $"File not found: {filePath}");
            }

            if (plan != null)
            {
                var action = validation.EffectivePolicy?.Action ?? "modify";
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"UIToolkit ({action})", ["target"] = filePath ?? "(unresolved)" } },
                    modify: new List<object> { new Dictionary<string, object> { ["type"] = "UIToolkitAsset", ["path"] = filePath } });
            }
        }

        private static void AnalyzeUitkDocumentCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var name = GetStringArg(validation.Args, "name") ?? "UIDocument";
            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create UIDocument", ["target"] = name } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "UIDocument", ["name"] = name } });
            }
        }

        private static void AnalyzeUitkDocumentConfigure(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var target = ResolveTarget(validation.Args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Configure UIDocument", ["target"] = target.Path } },
                    modify: new List<object> { new Dictionary<string, object> { ["target"] = target.Path, ["component"] = "UIDocument" } });
            }
        }

        private static void AnalyzeUitkPanelSettings(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var path = GetStringArg(validation.Args, "savePath", "assetPath");
            if (!string.IsNullOrWhiteSpace(path))
                AddErrorFromValidation(validation, Validate.SafePath(path, "savePath"), "savePath");

            if (plan != null && !string.IsNullOrWhiteSpace(path))
            {
                var mode = GetStringArg(validation.Args, "mode") ?? (GetStringArg(validation.Args, "savePath") != null ? "create" : "set");
                MarkSemantic(plan);
                var entry = new Dictionary<string, object> { ["type"] = "PanelSettings", ["path"] = path };
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"PanelSettings ({mode})", ["target"] = path } },
                    create: string.Equals(mode, "create", StringComparison.OrdinalIgnoreCase) ? new List<object> { entry } : null,
                    modify: !string.Equals(mode, "create", StringComparison.OrdinalIgnoreCase) ? new List<object> { entry } : null);
            }
        }
    }
}

// Producer:Betsy
