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
        static partial void RegisterGameObjectPlanners()
        {
            RegisterPlanner("gameobject", "create", AnalyzeGameObjectCreateOrBatch);
            RegisterPlanner("gameobject", "set_transform", AnalyzeGameObjectSetTransformOrBatch);
            RegisterPlanner("gameobject", "set_parent", AnalyzeGameObjectSetParentOrBatch);
            RegisterPlanner("gameobject", "set_active", AnalyzeGameObjectSetActiveOrBatch);
            RegisterPlanner("gameobject", "set_layer", AnalyzeGameObjectSetLayerOrBatch);
            RegisterPlanner("gameobject", "set_tag", AnalyzeGameObjectSetTagOrBatch);
            RegisterPlanner("gameobject", "rename", AnalyzeGameObjectRenameOrBatch);
            RegisterPlanner("gameobject", "duplicate", AnalyzeGameObjectDuplicateOrBatch);
            RegisterPlanner("gameobject", "set_sibling_index", AnalyzeGameObjectSetSiblingIndexOrBatch);
            RegisterPlanner("gameobject", "delete", AnalyzeGameObjectDeleteOrBatch);
        }

        private static void AnalyzeGameObjectCreateOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectCreateBatch(validation, plan);
            else
                AnalyzeGameObjectCreate(validation, plan);
        }

        private static void AnalyzeGameObjectSetTransformOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectSetTransformBatch(validation, plan);
            else
                AnalyzeGameObjectSetTransform(validation, plan);
        }

        private static void AnalyzeGameObjectSetParentOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectSetParentBatch(validation, plan);
            else
                AnalyzeGameObjectSetParent(validation, plan);
        }

        private static void AnalyzeGameObjectSetActiveOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectSetActiveBatch(validation, plan);
            else
                AnalyzeGameObjectSetActive(validation, plan);
        }

        private static void AnalyzeGameObjectSetLayerOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectSetLayerBatch(validation, plan);
            else
                AnalyzeGameObjectSetLayer(validation, plan);
        }

        private static void AnalyzeGameObjectSetTagOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectSetTagBatch(validation, plan);
            else
                AnalyzeGameObjectSetTag(validation, plan);
        }

        private static void AnalyzeGameObjectRenameOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectRenameBatch(validation, plan);
            else
                AnalyzeGameObjectRename(validation, plan);
        }

        private static void AnalyzeGameObjectDuplicateOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectDuplicateBatch(validation, plan);
            else
                AnalyzeGameObjectDuplicate(validation, plan);
        }

        private static void AnalyzeGameObjectSetSiblingIndexOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectSetSiblingIndexBatch(validation, plan);
            else
                AnalyzeGameObjectSetSiblingIndex(validation, plan);
        }

        private static void AnalyzeGameObjectDeleteOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeGameObjectDeleteBatch(validation, plan);
            else
                AnalyzeGameObjectDelete(validation, plan);
        }

        // ===================== create =====================

        private static void AnalyzeGameObjectCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var name = GetStringArg(args, "name");
            AddErrorFromValidation(validation, Validate.Required(name, "name"), "name");

            var primitiveType = GetStringArg(args, "primitiveType");
            if (IsUnknownPrimitiveType(primitiveType))
                AddSemanticError(validation, "primitiveType", $"Unknown primitive type: {primitiveType}");

            var space = ReadTransformSpace(args, out var spaceError);
            if (spaceError != null)
                AddSemanticError(validation, "space", spaceError);

            string parentPath = null;
            var (hasParent, parentName, parentInstanceId, parentLocatorPath, parentEntityId) = ReadObjectLocator(args, "parentName", "parentInstanceId", "parentPath", "parentEntityId");
            if (hasParent)
            {
                var parent = ResolveLocator(parentName, parentInstanceId, parentLocatorPath, parentEntityId);
                if (parent.Error != null)
                {
                    AddSemanticError(validation, "parent", ExtractError(parent.Error));
                }
                else
                {
                    parentPath = parent.Path;
                    WarnIfPending(validation, "parent", parent);
                }
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var predictedPath = string.IsNullOrWhiteSpace(name)
                    ? "(unresolved)"
                    : parentPath != null ? parentPath + "/" + name : name;
                SetPlanDetails(
                    plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Create GameObject",
                            ["target"] = name,
                            ["primitiveType"] = string.IsNullOrWhiteSpace(primitiveType) ? "Empty" : primitiveType,
                            ["parent"] = parentPath ?? "(root)"
                        }
                    },
                    create: new List<object> { BuildCreatePrediction(args, name, predictedPath, primitiveType, space) });
            }
        }

        private static void AnalyzeGameObjectCreateBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            // The error-free items seen so far, so a later item can be parented to one this same call creates.
            var batchCreated = new PendingObjectSet();
            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var name = GetStringArg(item, "name");
                if (Validate.Required(name, "name") is object nameErr)
                    errors.Add(ExtractError(nameErr));

                var primitiveType = GetStringArg(item, "primitiveType");
                if (IsUnknownPrimitiveType(primitiveType))
                    errors.Add($"Unknown primitive type: {primitiveType}");

                var space = ReadTransformSpace(item, out var spaceError);
                if (spaceError != null)
                    errors.Add(spaceError);

                string parentPath = null;
                var (hasParent, parentName, parentInstanceId, parentLocatorPath, parentEntityId) = ReadObjectLocator(item, "parentName", "parentInstanceId", "parentPath", "parentEntityId");
                if (hasParent)
                {
                    var parent = ResolveLocator(parentName, parentInstanceId, parentLocatorPath, parentEntityId, batchCreated);
                    if (parent.Error != null)
                    {
                        errors.Add(ExtractError(parent.Error));
                    }
                    else
                    {
                        parentPath = parent.Path;
                        WarnIfPending(validation, "parent", parent, i);
                    }
                }

                ctx.ReportItemErrors(i, errors);

                var predictedPath = string.IsNullOrWhiteSpace(name)
                    ? "(unresolved)"
                    : parentPath != null ? parentPath + "/" + name : name;
                ctx.AddItemPlan(i,
                    name,
                    errors.Count == 0,
                    errors.ToArray(),
                    new Dictionary<string, object> { ["predictedPath"] = predictedPath });

                if (errors.Count == 0)
                {
                    creates.Add(BuildCreatePrediction(item, name, predictedPath, primitiveType, space));
                    batchCreated.Register(name, predictedPath);
                }
            }
            ctx.EmitPlan("Create GameObjects (batch)", create: creates);
        }

        // Same acceptance as the executor: only null/empty, "Empty" and "None" mean an empty GameObject.
        private static bool IsUnknownPrimitiveType(string primitiveType) =>
            !string.IsNullOrEmpty(primitiveType) &&
            !primitiveType.Equals("Empty", StringComparison.OrdinalIgnoreCase) &&
            !primitiveType.Equals("None", StringComparison.OrdinalIgnoreCase) &&
            !Enum.TryParse<PrimitiveType>(primitiveType, true, out _);

        /// <summary>
        /// The <c>space</c> of gameobject:create, accepted exactly as the executor does: omitted or empty means
        /// "local", otherwise "local" or "world", case-insensitively.
        /// </summary>
        private static string ReadTransformSpace(JObject args, out string error)
        {
            error = null;
            var raw = GetStringArg(args, "space");
            if (string.IsNullOrEmpty(raw) || raw.Equals("local", StringComparison.OrdinalIgnoreCase))
                return "local";
            if (raw.Equals("world", StringComparison.OrdinalIgnoreCase))
                return "world";
            error = $"Invalid value '{raw}' for parameter 'space'. Valid values: local, world";
            return raw;
        }

        private static Dictionary<string, object> BuildCreatePrediction(JObject args, string name, string predictedPath, string primitiveType, string space)
        {
            var created = new Dictionary<string, object>
            {
                ["name"] = name,
                ["predictedPath"] = predictedPath,
                ["primitiveType"] = string.IsNullOrWhiteSpace(primitiveType) ? "Empty" : primitiveType,
                ["position"] = ReadVector(args, "x", "y", "z", 0f),
                ["space"] = space
            };
            if (HasAnyArg(args, "rotX", "rotY", "rotZ"))
                created["rotation"] = ReadVector(args, "rotX", "rotY", "rotZ", 0f);
            if (HasAnyArg(args, "scaleX", "scaleY", "scaleZ"))
                created["scale"] = ReadVector(args, "scaleX", "scaleY", "scaleZ", 1f);
            return created;
        }

        private static Dictionary<string, object> ReadVector(JObject args, string xKey, string yKey, string zKey, float fallback) =>
            new Dictionary<string, object>
            {
                ["x"] = GetFloatArg(args, xKey, fallback),
                ["y"] = GetFloatArg(args, yKey, fallback),
                ["z"] = GetFloatArg(args, zKey, fallback)
            };

        private static bool HasAnyArg(JObject args, params string[] keys) =>
            args != null && keys.Any(key => args.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out var token) && token.Type != JTokenType.Null);

        // ===================== set_transform =====================

        private static void AnalyzeGameObjectSetTransform(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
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
                            ["action"] = "Set Transform",
                            ["target"] = target.Path
                        }
                    },
                    modify: new List<object> { TransformChanges(target, args) });
            }
        }

        private static Dictionary<string, object> TransformChanges(TargetResolution target, JObject args)
        {
            var change = new Dictionary<string, object> { ["target"] = target.Path };
            AddAxes(change, "position", "pos", "XYZ");
            AddAxes(change, "localPosition", "localPos", "XYZ");
            AddAxes(change, "rotation", "rot", "XYZ");
            AddAxes(change, "scale", "scale", "XYZ");

            if (target.IsPending || target.LiveObject?.transform is RectTransform)
            {
                var rect = target.IsPending ? new Dictionary<string, object>() : change;
                AddAxes(rect, "anchoredPosition", "anchoredPos", "XY");
                AddAxes(rect, "anchorMin", "anchorMin", "XY");
                AddAxes(rect, "anchorMax", "anchorMax", "XY");
                AddAxes(rect, "pivot", "pivot", "XY");
                AddAxes(rect, "sizeDelta", "sizeDelta", "XY");
                foreach (var dimension in new[] { "width", "height" })
                    if (HasAnyArg(args, dimension))
                        rect[dimension] = GetFloatArg(args, dimension);
                if (target.IsPending && rect.Count > 0) change["ifRectTransform"] = rect;
            }
            return change;

            // Execution merges each supplied axis at that step, including after earlier items in a batch.
            void AddAxes(Dictionary<string, object> output, string field, string prefix, string axes)
            {
                Dictionary<string, float> values = null;
                foreach (char axis in axes)
                {
                    string key = prefix + axis;
                    if (!args.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out var token) || token.Type == JTokenType.Null)
                        continue;
                    values ??= new Dictionary<string, float>();
                    values[char.ToLowerInvariant(axis).ToString()] = GetFloatArg(args, key);
                }
                if (values != null) output[field] = values;
            }
        }

        private static void AnalyzeGameObjectSetTransformBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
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

                if (plan != null && errors.Count == 0)
                    modifies.Add(TransformChanges(target, item));
            }
            ctx.EmitPlan("Set Transforms (batch)", modify: modifies);
        }

        // ===================== rename =====================

        private static void AnalyzeGameObjectRename(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var newName = GetStringArg(args, "newName");
            AddErrorFromValidation(validation, Validate.Required(newName, "newName"), "newName");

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
                            ["action"] = "Rename GameObject",
                            ["target"] = target.Path,
                            ["newName"] = newName
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["oldName"] = target.Name,
                            ["newName"] = newName
                        }
                    });
            }
        }

        private static void AnalyzeGameObjectRenameBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var newName = GetStringArg(item, "newName");
                if (Validate.Required(newName, "newName") is object nameErr)
                    errors.Add(ExtractError(nameErr));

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
                    new Dictionary<string, object> { ["newName"] = newName });

                if (errors.Count == 0)
                {
                    modifies.Add(new Dictionary<string, object>
                    {
                        ["target"] = target.Path,
                        ["oldName"] = target.Name,
                        ["newName"] = newName
                    });
                }
            }
            ctx.EmitPlan("Rename GameObjects (batch)", modify: modifies);
        }

        // ===================== set_parent =====================

        private static (TargetResolution target, string errorField) ResolveSetParentChild(JObject args)
        {
            var (hasChild, childName, childInstanceId, childPath, childEntityId) =
                ReadObjectLocator(args, "childName", "childInstanceId", "childPath", "childEntityId");
            if (hasChild)
                return (ResolveLocator(childName, childInstanceId, childPath, childEntityId), "child");
            return (ResolveTarget(args), "gameObject");
        }

        private static void AnalyzeGameObjectSetParent(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;

            var (child, childField) = ResolveSetParentChild(args);
            if (child.Error != null)
            {
                AddSemanticError(validation, childField, ExtractError(child.Error));
                return;
            }
            WarnIfPending(validation, "child", child);

            GameObject parentLive = null;
            string parentPath = null;
            var (hasParent, parentName, parentInstanceId, parentLocatorPath, parentEntityId) = ReadObjectLocator(args, "parentName", "parentInstanceId", "parentPath", "parentEntityId");
            if (hasParent)
            {
                var parent = ResolveLocator(parentName, parentInstanceId, parentLocatorPath, parentEntityId);
                if (parent.Error != null)
                {
                    AddSemanticError(validation, "parent", ExtractError(parent.Error));
                }
                else
                {
                    parentLive = parent.LiveObject;
                    parentPath = parent.Path;
                    WarnIfPending(validation, "parent", parent);
                }
            }

            if (child.LiveObject != null && GameObjectSkills.TryBlockedByPrefabStructure(child.LiveObject, parentLive, out var prefabErr))
                AddSemanticError(validation, "parent", ExtractError(prefabErr));

            if (plan != null)
            {
                var oldPath = child.Path;
                var newParentPath = parentPath ?? "(root)";
                var predictedPath = parentPath != null ? parentPath + "/" + child.Name : child.Name;

                MarkSemantic(plan);
                SetPlanDetails(
                    plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Set Parent",
                            ["target"] = oldPath,
                            ["newParent"] = newParentPath
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = oldPath,
                            ["oldPath"] = oldPath,
                            ["newPath"] = predictedPath,
                            ["newParent"] = newParentPath
                        }
                    });
            }
        }

        private static void AnalyzeGameObjectSetParentBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var (child, _) = ResolveSetParentChild(item);
                if (child.Error != null)
                    errors.Add(ExtractError(child.Error));
                else
                    WarnIfPending(validation, "child", child, i);

                GameObject parentLive = null;
                string parentPath = null;
                var (hasParent, parentName, parentInstanceId, parentLocatorPath, parentEntityId) =
                    ReadObjectLocator(item, "parentName", "parentInstanceId", "parentPath", "parentEntityId");
                if (hasParent)
                {
                    var parent = ResolveLocator(parentName, parentInstanceId, parentLocatorPath, parentEntityId);
                    if (parent.Error != null)
                        errors.Add(ExtractError(parent.Error));
                    else
                    {
                        parentLive = parent.LiveObject;
                        parentPath = parent.Path;
                        WarnIfPending(validation, "parent", parent, i);
                    }
                }

                if (errors.Count == 0 && child.LiveObject != null &&
                    GameObjectSkills.TryBlockedByPrefabStructure(child.LiveObject, parentLive, out var prefabErr))
                {
                    errors.Add(ExtractError(prefabErr));
                }

                ctx.ReportItemErrors(i, errors);
                var newParentPath = parentPath ?? "(root)";
                ctx.AddItemPlan(i,
                    child.Error == null ? child.Path : GetStringArg(item, "childName", "childPath", "name", "path") ?? "(unspecified)",
                    errors.Count == 0,
                    errors.ToArray(),
                    new Dictionary<string, object> { ["newParent"] = newParentPath });

                if (errors.Count == 0)
                {
                    modifies.Add(new Dictionary<string, object>
                    {
                        ["target"] = child.Path,
                        ["oldPath"] = child.Path,
                        ["newPath"] = parentPath != null ? parentPath + "/" + child.Name : child.Name,
                        ["newParent"] = newParentPath
                    });
                }
            }
            ctx.EmitPlan("Set Parents (batch)", modify: modifies);
        }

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
