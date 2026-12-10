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
        static partial void RegisterPrefabPlanners()
        {
            RegisterPlanner("prefab", "create", AnalyzePrefabCreateAction);
            RegisterPlanner("prefab", "instantiate", AnalyzePrefabInstantiateAction);
            RegisterPlanner("prefab", "apply", AnalyzePrefabApplyAction);
            RegisterPlanner("prefab", "revert", AnalyzePrefabRevertAction);
            RegisterPlanner("prefab", "unpack", AnalyzePrefabUnpackAction);
            RegisterPlanner("prefab", "create_variant", AnalyzePrefabCreateVariant);
            RegisterPlanner("prefab", "edit", (validation, plan) => AnalyzePrefabEdit(validation, plan, allowDeletion: false));
            RegisterPlanner("prefab_edit", (validation, plan) => AnalyzePrefabEdit(validation, plan, allowDeletion: true));
        }

        private static void AnalyzePrefabCreateAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzePrefabCreateBatch(validation, plan);
            else
                AnalyzePrefabCreate(validation, plan);
        }

        private static void AnalyzePrefabInstantiateAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzePrefabInstantiateBatch(validation, plan);
            else
                AnalyzePrefabInstantiate(validation, plan);
        }

        private static void AnalyzePrefabApplyAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzePrefabInstanceBatch(validation, plan, "Apply Prefab Overrides (batch)", AnalyzePrefabApply);
            else
                AnalyzePrefabApply(validation, plan);
        }

        private static void AnalyzePrefabRevertAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzePrefabInstanceBatch(validation, plan, "Revert Prefab Overrides (batch)", AnalyzePrefabRevert);
            else
                AnalyzePrefabRevert(validation, plan);
        }

        private static void AnalyzePrefabUnpackAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzePrefabInstanceBatch(validation, plan, "Unpack Prefab Instances (batch)", AnalyzePrefabUnpack);
            else
                AnalyzePrefabUnpack(validation, plan);
        }

        private static void AnalyzePrefabEdit(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan, bool allowDeletion)
        {
            var args = validation?.Args;
            if (args == null) return;

            var planned = new List<object>();
            var isMultiAssetBatch = HasBatchItemsArg(args);

            try
            {
                var groups = new List<(string prefabPath, List<(string op, JObject opArgs)> ops)>();
                if (isMultiAssetBatch)
                {
                    if (!TryParseBatchItems(validation, out var items)) return;
                    if (items.Count > 50)
                    {
                        AddSemanticError(validation, "items", "At most 50 prefab asset edit groups are allowed");
                        return;
                    }
                    int totalOps = 0;
                    foreach (var token in items)
                    {
                        if (!(token is JObject item))
                        {
                            AddSemanticError(validation, "items", "Each batch item must be an object {prefabPath, ops}");
                            return;
                        }
                        var path = item.Value<string>("prefabPath");
                        JArray rawOps;
                        if (item["ops"] is JArray arr) rawOps = arr;
                        else if (item["ops"] != null && item["ops"].Type == JTokenType.String) rawOps = JArray.Parse(item["ops"].Value<string>());
                        else { AddSemanticError(validation, "items", $"ops array is required for '{path}'"); return; }

                        var parsed = UnitySkills.Internal.PrefabAssetEditor.NormalizeAndValidateOps(rawOps, allowDeletion);
                        totalOps += parsed.Count;
                        if (totalOps > 50)
                        {
                            AddSemanticError(validation, "items", "At most 50 total operations are allowed across a prefab edit batch");
                            return;
                        }
                        groups.Add((path, parsed));
                    }
                }
                else
                {
                    var prefabPath = GetStringArg(args, "prefabPath");
                    var opsJson = GetStringArg(args, "ops");
                    if (string.IsNullOrEmpty(prefabPath))
                    {
                        AddSemanticError(validation, "prefabPath", "prefabPath is required (or pass items for multi-asset batch)");
                        return;
                    }
                    if (string.IsNullOrEmpty(opsJson))
                    {
                        AddSemanticError(validation, "ops", "ops array is required (or pass items for multi-asset batch)");
                        return;
                    }
                    var rawOps = JArray.Parse(opsJson);
                    var parsed = UnitySkills.Internal.PrefabAssetEditor.NormalizeAndValidateOps(rawOps, allowDeletion);
                    groups.Add((prefabPath, parsed));
                }

                var pendingAssets = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (prefabPath, ops) in groups)
                {
                    foreach (var (op, opArgs) in ops)
                    {
                        try
                        {
                            UnitySkills.Internal.PrefabAssetEditor.RequireAsset(prefabPath, true);
                            UnitySkills.Internal.PrefabAssetEditor.PreviewOp(prefabPath, op, opArgs);
                        }
                        catch (Exception ex)
                        {
                            if (isMultiAssetBatch && !pendingAssets.Contains(prefabPath))
                                AddWarning(validation, $"Asset group '{prefabPath}' may fail: {ex.Message}. Other asset groups will still execute.");
                            else if (pendingAssets.Contains(prefabPath))
                                AddWarning(validation, "A later prefab operation depends on an earlier edit; its target and values will be validated on isolated contents at execution.");
                            else
                                AddSemanticError(validation, "prefabPath", ex.Message);
                        }
                        planned.Add(new { op, prefabPath, gameObjectPath = opArgs.Value<string>("gameObjectPath") ?? "" });
                        pendingAssets.Add(prefabPath);
                    }
                }
            }
            catch (Exception ex)
            {
                AddSemanticError(validation, isMultiAssetBatch ? "items" : "ops", ex.Message);
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan, planned, modify: planned);
            }
        }

        private static void AnalyzePrefabCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var savePath = GetStringArg(args, "savePath");
            AddErrorFromValidation(validation, Validate.Required(savePath, "savePath"), "savePath");
            AddErrorFromValidation(validation, Validate.SafePath(savePath, "savePath"), "savePath");

            var source = ResolveTarget(args);
            if (source.Error != null)
                AddSemanticError(validation, "gameObject", ExtractError(source.Error));
            else
                WarnIfPending(validation, "source", source);

            if (!string.IsNullOrWhiteSpace(savePath))
            {
                if (!savePath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    savePath += ".prefab";
                if (File.Exists(savePath))
                    AddWarning(validation, $"Prefab already exists at '{savePath}' and will be overwritten.");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var goName = source.Error == null ? source.Name : GetStringArg(args, "name", "path");
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Create Prefab",
                            ["source"] = goName ?? "(unresolved)",
                            ["target"] = savePath ?? "(unresolved)"
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["type"] = "Prefab",
                            ["path"] = savePath,
                            ["sourceName"] = goName
                        }
                    });
            }
        }

        private static void AnalyzePrefabCreateBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzePrefabCreate(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var w in iv.Warnings) AddWarning(validation, $"items[{i}]: {w}");

                var target = GetStringArg(item, "savePath") ?? InferPrimaryTarget(item);
                ctx.AddItemPlan(i, target, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    creates.Add(new Dictionary<string, object> { ["type"] = "Prefab", ["path"] = GetStringArg(item, "savePath") });
            }
            ctx.EmitPlan("Create Prefabs (batch)", create: creates);
        }

        private static void AnalyzePrefabInstantiate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan, bool allowFindFallback = false)
        {
            var args = validation.Args;
            var prefabPath = GetStringArg(args, "prefabPath");
            AddErrorFromValidation(validation, Validate.Required(prefabPath, "prefabPath"), "prefabPath");

            if (!string.IsNullOrEmpty(prefabPath) && AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
            {
                bool foundFallback = allowFindFallback && AssetDatabase.FindAssets(prefabPath + " t:Prefab").Length > 0;
                if (!foundFallback)
                    AddSemanticError(validation, "prefabPath", $"Prefab not found: {prefabPath}");
            }

            var parentName = GetStringArg(args, "parentName");
            var parentPath = GetStringArg(args, "parentPath");
            var parentEntityId = GetStringArg(args, "parentEntityId");
            var parentInstanceId = GetIntArg(args, "parentInstanceId");
            if (!string.IsNullOrEmpty(parentName) || !string.IsNullOrEmpty(parentPath) || UnityObjectIdUtility.IsGivenEntityId(parentEntityId) || parentInstanceId != 0)
            {
                var parentArgs = new JObject();
                if (!string.IsNullOrEmpty(parentName)) parentArgs["name"] = parentName;
                if (!string.IsNullOrEmpty(parentPath)) parentArgs["path"] = parentPath;
                if (!string.IsNullOrEmpty(parentEntityId)) parentArgs["entityId"] = parentEntityId;
                if (parentInstanceId != 0) parentArgs["instanceId"] = parentInstanceId;
                var parent = ResolveTarget(parentArgs);
                if (parent.Error != null)
                    AddSemanticError(validation, "parent", ExtractError(parent.Error));
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var instanceName = GetStringArg(args, "name") ?? Path.GetFileNameWithoutExtension(prefabPath ?? "Prefab");
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Instantiate Prefab",
                            ["prefabPath"] = prefabPath,
                            ["target"] = instanceName
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["type"] = "PrefabInstance",
                            ["prefabPath"] = prefabPath,
                            ["name"] = instanceName
                        }
                    });
            }
        }

        private static void AnalyzePrefabInstantiateBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzePrefabInstantiate(iv, null, allowFindFallback: true);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var w in iv.Warnings) AddWarning(validation, $"items[{i}]: {w}");

                var label = GetStringArg(item, "name") ?? GetStringArg(item, "prefabPath");
                ctx.AddItemPlan(i, label, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    creates.Add(new Dictionary<string, object> { ["type"] = "PrefabInstance", ["prefabPath"] = GetStringArg(item, "prefabPath"), ["name"] = label });
            }
            ctx.EmitPlan("Instantiate Prefabs (batch)", create: creates);
        }

        private static void AnalyzePrefabApply(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var target = ResolveTarget(args);
            var go = target.LiveObject;
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
            }
            else if (go != null)
            {
                if (!PrefabUtility.IsPartOfPrefabInstance(go))
                    AddSemanticError(validation, "gameObject", $"'{go.name}' is not a prefab instance.");
            }
            else
            {
                WarnIfPending(validation, "target", target);
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var goName = target.Error == null ? target.Name : GetStringArg(args, "name", "path");
                string prefabPath = null;
                if (go != null && PrefabUtility.IsPartOfPrefabInstance(go))
                {
                    var prefab = PrefabUtility.GetCorrespondingObjectFromSource(go);
                    if (prefab != null)
                        prefabPath = AssetDatabase.GetAssetPath(prefab);
                }

                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Apply Prefab Overrides",
                            ["source"] = goName ?? "(unresolved)",
                            ["target"] = prefabPath ?? "(unresolved)"
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["type"] = "Prefab",
                            ["instanceName"] = goName,
                            ["prefabPath"] = prefabPath
                        }
                    });
            }
        }

        private static void AnalyzePrefabRevert(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var target = ResolveTarget(args);
            var go = target.LiveObject;
            if (target.Error != null)
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
            else if (go != null && !PrefabUtility.IsPartOfPrefabInstance(go))
                AddSemanticError(validation, "gameObject", $"'{go.name}' is not a prefab instance.");
            else if (go == null)
                WarnIfPending(validation, "target", target);

            if (plan != null)
            {
                MarkSemantic(plan);
                var goName = target.Error == null ? target.Name : GetStringArg(args, "name", "path");
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Revert Prefab Overrides",
                            ["target"] = goName ?? "(unresolved)"
                        }
                    },
                    modify: new List<object> { new Dictionary<string, object> { ["type"] = "PrefabInstance", ["target"] = goName } });
            }
        }

        private static void AnalyzePrefabUnpack(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var target = ResolveTarget(args);
            var go = target.LiveObject;
            if (target.Error != null)
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
            else if (go != null && !PrefabUtility.IsPartOfPrefabInstance(go))
                AddSemanticError(validation, "gameObject", $"'{go.name}' is not a prefab instance.");
            else if (go == null)
                WarnIfPending(validation, "target", target);

            if (plan != null)
            {
                MarkSemantic(plan);
                var goName = target.Error == null ? target.Name : GetStringArg(args, "name", "path");
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Unpack Prefab Instance",
                            ["target"] = goName ?? "(unresolved)"
                        }
                    },
                    modify: new List<object> { new Dictionary<string, object> { ["type"] = "PrefabInstance", ["target"] = goName } });
            }
        }

        private static void AnalyzePrefabInstanceBatch(
            SkillRouter.ParameterValidationResult validation,
            IDictionary<string, object> plan,
            string label,
            Action<SkillRouter.ParameterValidationResult, IDictionary<string, object>> perItem)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                perItem(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var w in iv.Warnings) AddWarning(validation, $"items[{i}]: {w}");

                var target = ResolveTarget(item);
                var targetLabel = target.Error == null ? target.Path : InferPrimaryTarget(item);
                ctx.AddItemPlan(i, targetLabel, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    modifies.Add(new Dictionary<string, object> { ["target"] = targetLabel });
            }
            ctx.EmitPlan(label, modify: modifies);
        }

        private static void AnalyzePrefabCreateVariant(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var sourcePrefabPath = GetStringArg(args, "sourcePrefabPath");
            var variantPath = GetStringArg(args, "variantPath");
            AddErrorFromValidation(validation, Validate.Required(sourcePrefabPath, "sourcePrefabPath"), "sourcePrefabPath");
            AddErrorFromValidation(validation, Validate.Required(variantPath, "variantPath"), "variantPath");
            AddErrorFromValidation(validation, Validate.SafePath(variantPath, "variantPath"), "variantPath");

            if (!string.IsNullOrEmpty(sourcePrefabPath) && AssetDatabase.LoadAssetAtPath<GameObject>(sourcePrefabPath) == null)
                AddSemanticError(validation, "sourcePrefabPath", $"Prefab not found: {sourcePrefabPath}");

            if (!string.IsNullOrWhiteSpace(variantPath) && !variantPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                variantPath += ".prefab";

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Create Prefab Variant",
                            ["source"] = sourcePrefabPath ?? "(unresolved)",
                            ["target"] = variantPath ?? "(unresolved)"
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["type"] = "PrefabVariant",
                            ["sourcePath"] = sourcePrefabPath,
                            ["variantPath"] = variantPath
                        }
                    });
            }
        }
    }
}

// Producer:Betsy
