using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace UnitySkills
{
    internal static partial class SkillPlanningService
    {
        // ===================== set_active =====================

        private static void AnalyzeGameObjectSetActive(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            WarnIfPending(validation, "target", target);

            bool active = !args.TryGetValue("active", StringComparison.OrdinalIgnoreCase, out var activeToken) ||
                          activeToken.Type == JTokenType.Null || activeToken.ToObject<bool>();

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
                            ["action"] = "Set Active",
                            ["target"] = target.Path,
                            ["active"] = active
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["active"] = active
                        }
                    });
            }
        }

        private static void AnalyzeGameObjectSetActiveBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var target = ResolveTarget(item);
                if (target.Error != null)
                    errors.Add(ExtractError(target.Error));
                else
                    WarnIfPending(validation, "target", target, i);

                ctx.ReportItemErrors(i, errors);
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    errors.Count == 0,
                    errors.ToArray());

                if (errors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["target"] = target.Path });
            }
            ctx.EmitPlan("Set Active (batch)", modify: modifies);
        }

        // ===================== set_layer =====================

        private static void AnalyzeGameObjectSetLayer(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var layer = GetStringArg(args, "layer");
            AddErrorFromValidation(validation, Validate.Required(layer, "layer"), "layer");

            if (!string.IsNullOrEmpty(layer) && LayerMask.NameToLayer(layer) < 0)
                AddSemanticError(validation, "layer", $"Layer not found: {layer}");

            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            WarnIfPending(validation, "target", target);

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
                            ["action"] = "Set Layer",
                            ["target"] = target.Path,
                            ["layer"] = layer
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["layer"] = layer
                        }
                    });
            }
        }

        private static void AnalyzeGameObjectSetLayerBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var layer = GetStringArg(item, "layer");
                if (Validate.Required(layer, "layer") is object layerErr)
                    errors.Add(ExtractError(layerErr));
                else if (LayerMask.NameToLayer(layer) < 0)
                    errors.Add($"Layer not found: {layer}");

                var target = ResolveTarget(item);
                if (target.Error != null)
                    errors.Add(ExtractError(target.Error));
                else
                    WarnIfPending(validation, "target", target, i);

                ctx.ReportItemErrors(i, errors);
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    errors.Count == 0,
                    errors.ToArray(),
                    new Dictionary<string, object> { ["layer"] = layer });

                if (errors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["target"] = target.Path, ["layer"] = layer });
            }
            ctx.EmitPlan("Set Layers (batch)", modify: modifies);
        }

        // ===================== set_tag =====================

        private static void AnalyzeGameObjectSetTag(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var tag = GetStringArg(args, "tag");
            AddErrorFromValidation(validation, Validate.Required(tag, "tag"), "tag");

            if (!string.IsNullOrEmpty(tag) && !SkillsCommon.IsTagDefined(tag))
                AddSemanticError(validation, "tag", ExtractError(SkillParamUtil.InvalidValueError(tag, "tag", InternalEditorUtility.tags)));

            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            WarnIfPending(validation, "target", target);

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
                            ["action"] = "Set Tag",
                            ["target"] = target.Path,
                            ["tag"] = tag
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["tag"] = tag
                        }
                    });
            }
        }

        private static void AnalyzeGameObjectSetTagBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var tag = GetStringArg(item, "tag");
                if (Validate.Required(tag, "tag") is object tagErr)
                    errors.Add(ExtractError(tagErr));
                else if (!SkillsCommon.IsTagDefined(tag))
                    errors.Add(ExtractError(SkillParamUtil.InvalidValueError(tag, "tag", InternalEditorUtility.tags)));

                var target = ResolveTarget(item);
                if (target.Error != null)
                    errors.Add(ExtractError(target.Error));
                else
                    WarnIfPending(validation, "target", target, i);

                ctx.ReportItemErrors(i, errors);
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    errors.Count == 0,
                    errors.ToArray(),
                    new Dictionary<string, object> { ["tag"] = tag });

                if (errors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["target"] = target.Path, ["tag"] = tag });
            }
            ctx.EmitPlan("Set Tags (batch)", modify: modifies);
        }

        // ===================== duplicate =====================

        private static void AnalyzeGameObjectDuplicate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var target = ResolveTarget(validation.Args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            WarnIfPending(validation, "target", target);

            if (plan != null)
            {
                var copyName = target.Name + "_Copy";
                var slash = target.Path?.LastIndexOf('/') ?? -1;
                var predictedPath = slash > 0 ? target.Path.Substring(0, slash + 1) + copyName : copyName;
                MarkSemantic(plan);
                SetPlanDetails(
                    plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Duplicate GameObject",
                            ["target"] = target.Path,
                            ["copyName"] = copyName
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["name"] = copyName,
                            ["predictedPath"] = predictedPath,
                            ["source"] = target.Path
                        }
                    });
            }
        }

        private static void AnalyzeGameObjectDuplicateBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var target = ResolveTarget(item);
                if (target.Error != null)
                    errors.Add(ExtractError(target.Error));
                else
                    WarnIfPending(validation, "target", target, i);

                ctx.ReportItemErrors(i, errors);
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    errors.Count == 0,
                    errors.ToArray());

                if (errors.Count == 0)
                {
                    var copyName = target.Name + "_Copy";
                    var slash = target.Path?.LastIndexOf('/') ?? -1;
                    var predictedPath = slash > 0 ? target.Path.Substring(0, slash + 1) + copyName : copyName;
                    creates.Add(new Dictionary<string, object>
                    {
                        ["name"] = copyName,
                        ["predictedPath"] = predictedPath,
                        ["source"] = target.Path
                    });
                }
            }
            ctx.EmitPlan("Duplicate GameObjects (batch)", create: creates);
        }

        // ===================== set_sibling_index =====================

        private static void AnalyzeGameObjectSetSiblingIndex(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            WarnIfPending(validation, "target", target);

            int index = GetIntArg(args, "index");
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
                            ["action"] = "Set Sibling Index",
                            ["target"] = target.Path,
                            ["siblingIndex"] = index
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["index"] = index
                        }
                    });
            }
        }

        private static void AnalyzeGameObjectSetSiblingIndexBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var target = ResolveTarget(item);
                if (target.Error != null)
                    errors.Add(ExtractError(target.Error));
                else
                    WarnIfPending(validation, "target", target, i);

                ctx.ReportItemErrors(i, errors);
                int index = GetIntArg(item, "index");
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    errors.Count == 0,
                    errors.ToArray(),
                    new Dictionary<string, object> { ["index"] = index });

                if (errors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["target"] = target.Path, ["index"] = index });
            }
            ctx.EmitPlan("Set Sibling Indices (batch)", modify: modifies);
        }

        // ===================== delete =====================

        private static void AnalyzeGameObjectDelete(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var target = ResolveTarget(validation.Args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            WarnIfPending(validation, "target", target);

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
                            ["action"] = "Delete GameObject",
                            ["target"] = target.Path
                        }
                    },
                    delete: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["name"] = target.Name
                        }
                    });
            }
        }

        private static void AnalyzeGameObjectDeleteBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var deletes = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var token = ctx.Items[i];
                var item = token as JObject;
                if (item == null && token.Type == JTokenType.String)
                    item = new JObject { ["name"] = token.ToString() };
                item ??= new JObject();

                var errors = new List<string>();
                var target = ResolveTarget(item);
                if (target.Error != null)
                    errors.Add(ExtractError(target.Error));
                else
                    WarnIfPending(validation, "target", target, i);
                ctx.ReportItemErrors(i, errors);

                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    errors.Count == 0,
                    errors.ToArray());

                if (errors.Count == 0)
                {
                    deletes.Add(new Dictionary<string, object>
                    {
                        ["target"] = target.Path,
                        ["name"] = target.Name
                    });
                }
            }
            ctx.EmitPlan("Delete GameObjects (batch)", delete: deletes);
        }
    }
}

// Producer:Betsy
