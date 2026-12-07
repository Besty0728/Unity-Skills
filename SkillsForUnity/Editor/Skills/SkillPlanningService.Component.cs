using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    internal static partial class SkillPlanningService
    {
        static partial void RegisterComponentPlanners()
        {
            RegisterPlanner("component", "add", AnalyzeComponentAddOrBatch);
            RegisterPlanner("component", "remove", AnalyzeComponentRemoveOrBatch);
            RegisterPlanner("component", "set", AnalyzeComponentSetOrBatch);
            RegisterPlanner("component", "copy", AnalyzeComponentCopyOrBatch);
            RegisterPlanner("component", "set_enabled", AnalyzeComponentSetEnabledOrBatch);
            RegisterPlanner("component", "invoke", AnalyzeComponentInvokeOrBatch);
        }

        private static void AnalyzeComponentAddOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeComponentAddBatch(validation, plan);
            else
                AnalyzeComponentAdd(validation, plan);
        }

        private static void AnalyzeComponentRemoveOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeComponentRemoveBatch(validation, plan);
            else
                AnalyzeComponentRemove(validation, plan);
        }

        private static void AnalyzeComponentSetOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeComponentSetBatch(validation, plan);
            else
                AnalyzeComponentSet(validation, plan);
        }

        private static void AnalyzeComponentCopyOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeComponentCopyBatch(validation, plan);
            else
                AnalyzeComponentCopy(validation, plan);
        }

        private static void AnalyzeComponentSetEnabledOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeComponentSetEnabledBatch(validation, plan);
            else
                AnalyzeComponentSetEnabled(validation, plan);
        }

        private static void AnalyzeComponentInvokeOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (!validation.Valid) return;
            try
            {
                var serializer = JsonSerializer.Create(SkillsCommon.JsonSettings);
                object preview;
                if (HasBatchItemsArg(validation.Args))
                {
                    if (!TryParseBatchItems(validation, out var items))
                        return;
                    var results = new JArray();
                    foreach (var item in items)
                    {
                        var request = item.ToObject<ComponentInvocationService.Request>(serializer);
                        var result = JToken.FromObject(ComponentInvocationService.Preview(request));
                        if (result["error"] != null)
                            validation.SemanticErrors.Add(new { field = "items", parameter = "items", error = result["error"].ToString(), details = result["details"] });
                        results.Add(result);
                    }
                    preview = results;
                }
                else
                {
                    preview = ComponentInvocationService.Preview(validation.Args.ToObject<ComponentInvocationService.Request>(serializer));
                }

                var data = JToken.FromObject(preview);
                if (data is JObject && data["error"] != null)
                    validation.SemanticErrors.Add(new { field = "target", parameter = "target", error = data["error"].ToString(), details = data["details"] });

                if (plan != null)
                {
                    plan["runtimePreview"] = data;
                    plan["planLevel"] = "semantic";
                }
                AddWarning(validation, "Arbitrary method side effects cannot be undone; cancellation stops waiting and subsequent work only.");
            }
            catch (Exception ex)
            {
                AddSemanticError(validation, "arguments", ex.Message);
            }
        }

        // ===================== add =====================

        private static void AnalyzeComponentAdd(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var componentType = GetStringArg(args, "componentType");
            AddErrorFromValidation(validation, Validate.Required(componentType, "componentType"), "componentType");

            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            WarnIfPending(validation, "target", target);

            if (string.IsNullOrEmpty(componentType))
                return;

            var type = ComponentSkills.FindComponentType(componentType);
            if (type == null)
            {
                AddSemanticError(validation, "componentType", $"Component type not found: {componentType}");
                return;
            }

            var go = target.LiveObject;
            bool alreadyExists = go != null && go.GetComponent(type) != null && !AllowsMultiple(type);
            if (alreadyExists)
                AddWarning(validation, $"Component {type.Name} already exists on {go.name}; execution will be a no-op warning.");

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
                            ["action"] = "Add Component",
                            ["target"] = target.Path,
                            ["componentType"] = type.FullName
                        }
                    },
                    create: alreadyExists
                        ? new List<object>()
                        : new List<object>
                        {
                            new Dictionary<string, object>
                            {
                                ["target"] = target.Path,
                                ["component"] = type.Name,
                                ["fullTypeName"] = type.FullName
                            }
                        });
            }
        }

        private static void AnalyzeComponentAddBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();
                var warnings = new List<string>();

                var componentType = GetStringArg(item, "componentType");
                if (Validate.Required(componentType, "componentType") is object typeErr)
                    errors.Add(ExtractError(typeErr));

                var target = ResolveTarget(item);
                if (target.Error != null)
                    errors.Add(ExtractError(target.Error));

                Type type = null;
                if (errors.Count == 0)
                {
                    type = ComponentSkills.FindComponentType(componentType);
                    var go = target.LiveObject;
                    if (type == null)
                        errors.Add($"Component type not found: {componentType}");
                    else if (go != null && go.GetComponent(type) != null && !AllowsMultiple(type))
                        warnings.Add($"Component {type.Name} already exists on {go.name}");
                }

                ctx.ReportItemErrors(i, errors);
                foreach (var warning in warnings)
                    AddWarning(validation, $"items[{i}]: {warning}");
                if (errors.Count == 0)
                    WarnIfPending(validation, "target", target, i);

                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    errors.Count == 0,
                    errors.ToArray());

                if (errors.Count == 0 && type != null && warnings.Count == 0)
                {
                    creates.Add(new Dictionary<string, object>
                    {
                        ["target"] = target.Path,
                        ["component"] = type.Name,
                        ["fullTypeName"] = type.FullName
                    });
                }
            }
            ctx.EmitPlan("Add Components (batch)", create: creates);
        }

        // ===================== remove =====================

        private static void AnalyzeComponentRemove(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var componentType = GetStringArg(args, "componentType");
            AddErrorFromValidation(validation, Validate.Required(componentType, "componentType"), "componentType");

            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }

            if (string.IsNullOrEmpty(componentType))
                return;

            var type = ComponentSkills.FindComponentType(componentType);
            if (type == null)
            {
                AddSemanticError(validation, "componentType", $"Component type not found: {componentType}");
                return;
            }

            int componentIndex = GetIntArg(args, "componentIndex");
            var go = target.LiveObject;
            if (go != null)
            {
                var components = go.GetComponents(type);
                var pending = components.Length == 0 ? PendingComponentsOf(go, type) : null;
                int found = pending?.Count ?? components.Length;
                if (found == 0)
                {
                    AddSemanticError(validation, "component", $"Component not found on {go.name}: {componentType}");
                    return;
                }

                if (componentIndex < 0 || componentIndex >= found)
                {
                    AddSemanticError(validation, "componentIndex", $"Component index {componentIndex} out of range. Found {found} components of type {componentType}");
                    return;
                }

                if (pending != null)
                {
                    WarnPendingComponent(validation, pending[componentIndex], target.Path);
                }
                else
                {
                    var requiredBy = ComponentSkills.FindBlockingDependents(go, new[] { components[componentIndex] });
                    if (requiredBy.Length > 0)
                    {
                        AddSemanticError(validation, "component", $"Cannot remove {componentType} - required by: {string.Join(", ", requiredBy)}");
                        return;
                    }
                }
            }
            else
            {
                WarnIfPending(validation, "target", target);
            }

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
                            ["action"] = "Remove Component",
                            ["target"] = target.Path,
                            ["componentType"] = type.FullName,
                            ["componentIndex"] = componentIndex
                        }
                    },
                    delete: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["component"] = type.Name,
                            ["componentIndex"] = componentIndex
                        }
                    });
            }
        }

        private static void AnalyzeComponentRemoveBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var deletes = new List<object>();
            var removedSoFar = new HashSet<Component>();
            var pendingLeft = new Dictionary<string, List<Type>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var errors = new List<string>();

                var componentType = GetStringArg(item, "componentType");
                if (Validate.Required(componentType, "componentType") is object typeErr)
                    errors.Add(ExtractError(typeErr));

                var target = ResolveTarget(item);
                if (target.Error != null)
                    errors.Add(ExtractError(target.Error));

                Type type = null;
                Component[] toRemove = null;
                List<Type> pendingLeftOnTarget = null;
                List<Type> pendingToRemove = null;
                var componentIndex = GetOptionalIntArg(item, "componentIndex");
                if (errors.Count == 0)
                {
                    type = ComponentSkills.FindComponentType(componentType);
                    var go = target.LiveObject;
                    if (type == null)
                        errors.Add($"Component type not found: {componentType}");
                    else if (go != null && go.GetComponents(type).Length == 0)
                    {
                        if (!pendingLeft.TryGetValue(target.Path, out pendingLeftOnTarget))
                            pendingLeft[target.Path] = pendingLeftOnTarget = PendingComponentsOf(go, typeof(Component));
                        var matching = pendingLeftOnTarget.Where(t => type.IsAssignableFrom(t)).ToList();
                        if (matching.Count == 0)
                            errors.Add($"Component not found: {componentType}");
                        else if (componentIndex.HasValue && (componentIndex.Value < 0 || componentIndex.Value >= matching.Count))
                            errors.Add($"Component index {componentIndex.Value} out of range. Found {matching.Count} components of type {componentType}");
                        else
                            pendingToRemove = componentIndex.HasValue ? new List<Type> { matching[componentIndex.Value] } : matching;
                    }
                    else if (go != null)
                    {
                        var components = go.GetComponents(type).Where(c => !removedSoFar.Contains(c)).ToArray();
                        if (components.Length == 0)
                            errors.Add($"Component not found: {componentType}");
                        else if (componentIndex.HasValue && (componentIndex.Value < 0 || componentIndex.Value >= components.Length))
                            errors.Add($"Component index {componentIndex.Value} out of range. Found {components.Length} components of type {componentType}");
                        else
                        {
                            toRemove = componentIndex.HasValue ? new[] { components[componentIndex.Value] } : components;
                            var requiredBy = ComponentSkills.FindBlockingDependents(go, toRemove, removedSoFar);
                            if (requiredBy.Length > 0)
                                errors.Add($"Cannot remove {componentType} - required by: {string.Join(", ", requiredBy)}");
                        }
                    }
                }

                ctx.ReportItemErrors(i, errors);
                if (errors.Count == 0)
                {
                    WarnIfPending(validation, "target", target, i);
                    if (pendingToRemove != null)
                        WarnPendingComponent(validation, pendingToRemove[0], target.Path, i);
                }

                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    errors.Count == 0,
                    errors.ToArray());

                if (errors.Count == 0 && type != null)
                {
                    var removed = new Dictionary<string, object>
                    {
                        ["target"] = target.Path,
                        ["component"] = type.Name
                    };
                    if (toRemove != null)
                    {
                        removed["count"] = toRemove.Length;
                        removedSoFar.UnionWith(toRemove);
                    }
                    else if (pendingToRemove != null)
                    {
                        removed["count"] = pendingToRemove.Count;
                        foreach (var pendingType in pendingToRemove)
                            pendingLeftOnTarget.Remove(pendingType);
                    }
                    if (componentIndex.HasValue)
                        removed["componentIndex"] = componentIndex.Value;
                    deletes.Add(removed);
                }
            }
            ctx.EmitPlan("Remove Components (batch)", delete: deletes);
        }

        // ===================== set (reflection + serialized) =====================

        private static bool GetBoolArg(JObject args, string key, bool fallback = false)
        {
            if (args != null && args.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out var token) && token.Type != JTokenType.Null)
            {
                try { return token.ToObject<bool>(); } catch { }
            }
            return fallback;
        }

        private static void AnalyzeComponentSet(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan,
            IReadOnlyDictionary<(string componentEntityId, string arrayPath), int> plannedArraySizes = null)
        {
            var args = validation.Args;
            var componentType = GetStringArg(args, "componentType");
            var propertyName = GetStringArg(args, "propertyName");
            var propertyPath = GetStringArg(args, "propertyPath");
            bool serialized = GetBoolArg(args, "serialized", false);

            AddErrorFromValidation(validation, Validate.Required(componentType, "componentType"), "componentType");
            bool useSerialized = serialized || (!string.IsNullOrEmpty(propertyPath) && string.IsNullOrEmpty(propertyName));
            string effectiveProp = useSerialized
                ? (!string.IsNullOrEmpty(propertyPath) ? propertyPath : propertyName)
                : propertyName;
            if (string.IsNullOrEmpty(effectiveProp))
                AddErrorFromValidation(validation, Validate.Required(null, useSerialized ? "propertyPath" : "propertyName"), useSerialized ? "propertyPath" : "propertyName");

            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }

            if (string.IsNullOrEmpty(componentType))
                return;

            var type = ComponentSkills.FindComponentType(componentType);
            if (type == null)
            {
                AddSemanticError(validation, "componentType", $"Component type not found: {componentType}");
                return;
            }

            var go = target.LiveObject;
            Component liveComp = null;
            if (go != null)
            {
                liveComp = go.GetComponent(type);
                if (liveComp == null)
                {
                    var pending = PendingOrRequiredComponentOf(go, type);
                    if (pending == null)
                    {
                        AddSemanticError(validation, "component", $"Component not found: {componentType}");
                        return;
                    }
                    WarnPendingComponent(validation, pending, target.Path);
                }
            }
            else
            {
                WarnIfPending(validation, "target", target);
            }

            if (string.IsNullOrEmpty(effectiveProp))
                return;

            string objectType = GetStringArg(args, "objectType");
            int referenceInstanceId = GetIntArg(args, "referenceInstanceId");
            bool preferSerialized = useSerialized || !string.IsNullOrEmpty(objectType) || referenceInstanceId != 0 ||
                                    effectiveProp.IndexOf('.') >= 0 || effectiveProp.IndexOf('[') >= 0;

            if (preferSerialized)
            {
                if (liveComp != null)
                {
                    bool createdByEarlierResize = false;
                    if (plannedArraySizes != null && TryGetDirectArrayElement(effectiveProp, out var arrayPath, out var elementIndex) &&
                        plannedArraySizes.TryGetValue((UnityObjectIdUtility.GetEntityId(liveComp), arrayPath), out var plannedSize))
                    {
                        if (elementIndex >= plannedSize)
                        {
                            AddSemanticError(validation, useSerialized ? "propertyPath" : "propertyName",
                                $"Serialized array index {elementIndex} is outside the preceding batch size {plannedSize}: {arrayPath}");
                            return;
                        }
                        createdByEarlierResize = true;
                    }
                    var so = new SerializedObject(liveComp);
                    so.Update();
                    var sp = SerializedPropertySkillUtility.FindProperty(so, effectiveProp);
                    if (sp != null)
                    {
                        EmitSerializedSetPlan(plan, target.Path, type, sp.propertyPath);
                        return;
                    }
                    if (createdByEarlierResize)
                    {
                        AddWarning(validation, $"Serialized array element {effectiveProp} will exist after an earlier batch resize.");
                        EmitSerializedSetPlan(plan, target.Path, type, effectiveProp);
                        return;
                    }
                    if (useSerialized)
                    {
                        AddSemanticError(validation, "propertyPath", $"Serialized property not found: {effectiveProp}");
                        return;
                    }
                }
                else if (useSerialized)
                {
                    EmitSerializedSetPlan(plan, target.Path, type, effectiveProp);
                    return;
                }
            }

            var (prop, field) = ComponentSkills.FindMember(type, effectiveProp);
            if (prop == null && field == null)
            {
                // Auto-detect serialized property (e.g. m_Mass) when reflection misses.
                if (liveComp != null)
                {
                    var so = new SerializedObject(liveComp);
                    so.Update();
                    var sp = SerializedPropertySkillUtility.FindProperty(so, effectiveProp);
                    if (sp != null)
                    {
                        EmitSerializedSetPlan(plan, target.Path, type, sp.propertyPath);
                        return;
                    }
                }
                AddSemanticError(validation, "propertyName", $"Property/field not found: {effectiveProp}");
                return;
            }

            var targetType = prop?.PropertyType ?? field?.FieldType;
            if (targetType == null)
            {
                AddSemanticError(validation, "propertyName", $"Property/field not found: {effectiveProp}");
                return;
            }

            if (prop != null && !prop.CanWrite && field == null)
            {
                AddSemanticError(validation, "propertyName", $"Property {effectiveProp} is read-only");
                return;
            }

            TryValidateComponentAssignment(args, effectiveProp, targetType, validation);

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
                            ["action"] = "Set Component Property",
                            ["target"] = target.Path,
                            ["componentType"] = type.FullName,
                            ["propertyName"] = effectiveProp,
                            ["valueType"] = targetType.Name
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["component"] = type.Name,
                            ["property"] = effectiveProp,
                            ["valueType"] = targetType.Name
                        }
                    });
            }
        }

        private static void EmitSerializedSetPlan(IDictionary<string, object> plan, string targetPath, Type componentType, string propertyPath)
        {
            if (plan == null) return;
            MarkSemantic(plan);
            SetPlanDetails(
                plan,
                new List<object>
                {
                    new Dictionary<string, object>
                    {
                        ["index"] = 1,
                        ["action"] = "Set Serialized Property",
                        ["target"] = targetPath,
                        ["componentType"] = componentType.FullName,
                        ["propertyPath"] = propertyPath
                    }
                },
                modify: new List<object>
                {
                    new Dictionary<string, object>
                    {
                        ["target"] = targetPath,
                        ["component"] = componentType.Name,
                        ["propertyPath"] = propertyPath
                    }
                });
        }

        private static void AnalyzeComponentSetBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            var plannedArraySizes = new Dictionary<(string componentEntityId, string arrayPath), int>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeComponentSet(iv, null, plannedArraySizes);
                if (iv.SemanticErrors.Count == 0)
                    RecordPlannedArrayResize(item, plannedArraySizes);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var warning in iv.Warnings)
                    AddWarning(validation, $"items[{i}]: {warning}");

                var target = ResolveTarget(item);
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    iv.SemanticErrors.Count == 0,
                    iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());

                if (iv.SemanticErrors.Count == 0 && target.Error == null)
                {
                    modifies.Add(new Dictionary<string, object>
                    {
                        ["target"] = target.Path,
                        ["component"] = GetStringArg(item, "componentType"),
                        ["property"] = GetStringArg(item, "propertyName", "propertyPath")
                    });
                }
            }
            ctx.EmitPlan("Set Component Properties (batch)", modify: modifies);
        }

        private static bool TryGetDirectArrayElement(string path, out string arrayPath, out int index)
        {
            arrayPath = null;
            index = 0;
            const string marker = ".Array.data[";
            if (string.IsNullOrEmpty(path) || !path.EndsWith("]", StringComparison.Ordinal)) return false;
            var at = path.LastIndexOf(marker, StringComparison.Ordinal);
            if (at <= 0 || !int.TryParse(path.Substring(at + marker.Length, path.Length - at - marker.Length - 1),
                    NumberStyles.None, CultureInfo.InvariantCulture, out index)) return false;
            arrayPath = path.Substring(0, at);
            return true;
        }

        private static void RecordPlannedArrayResize(JObject item, IDictionary<(string componentEntityId, string arrayPath), int> sizes)
        {
            const string suffix = ".Array.size";
            var propertyPath = GetStringArg(item, "propertyPath");
            var propertyName = GetStringArg(item, "propertyName");
            var useSerialized = GetBoolArg(item, "serialized", false) ||
                                (!string.IsNullOrEmpty(propertyPath) && string.IsNullOrEmpty(propertyName));
            var path = useSerialized ? (!string.IsNullOrEmpty(propertyPath) ? propertyPath : propertyName) : propertyName;
            if (string.IsNullOrEmpty(path) || !path.EndsWith(suffix, StringComparison.Ordinal) ||
                !int.TryParse(GetStringArg(item, "value"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) ||
                size < 0) return;
            var target = ResolveTarget(item);
            var type = ComponentSkills.FindComponentType(GetStringArg(item, "componentType"));
            var component = target.LiveObject != null && type != null ? target.LiveObject.GetComponent(type) : null;
            if (component == null) return;
            var serialized = new SerializedObject(component);
            serialized.Update();
            var property = SerializedPropertySkillUtility.FindProperty(serialized, path);
            if (property == null || property.propertyType != SerializedPropertyType.ArraySize ||
                !property.propertyPath.EndsWith(suffix, StringComparison.Ordinal)) return;
            var componentEntityId = UnityObjectIdUtility.GetEntityId(component);
            sizes[(componentEntityId, path.Substring(0, path.Length - suffix.Length))] = size;
            sizes[(componentEntityId, property.propertyPath.Substring(0, property.propertyPath.Length - suffix.Length))] = size;
        }

        // ===================== copy =====================

        private static (TargetResolution target, string errorField) ResolveCopySource(JObject args)
        {
            var (hasSource, sourceName, sourceInstanceId, sourcePath, sourceEntityId) =
                ReadObjectLocator(args, "sourceName", "sourceInstanceId", "sourcePath", "sourceEntityId");
            if (hasSource)
                return (ResolveLocator(sourceName, sourceInstanceId, sourcePath, sourceEntityId), "source");
            return (ResolveTarget(args), "gameObject");
        }

        private static void AnalyzeComponentCopy(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var componentType = GetStringArg(args, "componentType");
            AddErrorFromValidation(validation, Validate.Required(componentType, "componentType"), "componentType");

            var (source, sourceField) = ResolveCopySource(args);
            if (source.Error != null)
                AddSemanticError(validation, sourceField, ExtractError(source.Error));
            else
                WarnIfPending(validation, "source", source);

            var target = ResolveTarget(args, "targetName", "targetInstanceId", "targetPath", "targetEntityId");
            if (target.Error != null)
                AddSemanticError(validation, "target", ExtractError(target.Error));
            else
                WarnIfPending(validation, "target", target);

            if (string.IsNullOrEmpty(componentType) || source.Error != null || target.Error != null)
                return;

            var type = ComponentSkills.FindComponentType(componentType);
            if (type == null)
            {
                AddSemanticError(validation, "componentType", $"Component type not found: {componentType}");
                return;
            }

            if (source.LiveObject != null && source.LiveObject.GetComponent(type) == null &&
                PendingOrRequiredComponentOf(source.LiveObject, type) == null)
            {
                AddSemanticError(validation, "component", $"No {componentType} on {source.LiveObject.name}");
                return;
            }

            bool exact = GetBoolArg(args, "exact", false);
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
                            ["action"] = exact ? "Copy Component (exact)" : "Copy Component",
                            ["source"] = source.Path,
                            ["target"] = target.Path,
                            ["componentType"] = type.FullName
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["source"] = source.Path,
                            ["component"] = type.Name,
                            ["fullTypeName"] = type.FullName,
                            ["exact"] = exact
                        }
                    });
            }
        }

        private static void AnalyzeComponentCopyBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeComponentCopy(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var warning in iv.Warnings)
                    AddWarning(validation, $"items[{i}]: {warning}");

                var target = ResolveTarget(item, "targetName", "targetInstanceId", "targetPath", "targetEntityId");
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : GetStringArg(item, "targetName", "targetPath") ?? "(unspecified)",
                    iv.SemanticErrors.Count == 0,
                    iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());

                if (iv.SemanticErrors.Count == 0 && target.Error == null)
                {
                    var type = ComponentSkills.FindComponentType(GetStringArg(item, "componentType"));
                    creates.Add(new Dictionary<string, object>
                    {
                        ["target"] = target.Path,
                        ["component"] = type?.Name ?? GetStringArg(item, "componentType"),
                        ["fullTypeName"] = type?.FullName
                    });
                }
            }
            ctx.EmitPlan("Copy Components (batch)", create: creates);
        }

        // ===================== set_enabled =====================

        private static void AnalyzeComponentSetEnabled(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var componentType = GetStringArg(args, "componentType");
            AddErrorFromValidation(validation, Validate.Required(componentType, "componentType"), "componentType");

            var target = ResolveTarget(args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }

            if (string.IsNullOrEmpty(componentType))
                return;

            var type = ComponentSkills.FindComponentType(componentType);
            if (type == null)
            {
                AddSemanticError(validation, "componentType", $"Component type not found: {componentType}");
                return;
            }

            if (!typeof(Behaviour).IsAssignableFrom(type) &&
                !typeof(Renderer).IsAssignableFrom(type) &&
                !typeof(Collider).IsAssignableFrom(type))
            {
                AddSemanticError(validation, "componentType", $"{componentType} does not have an enabled property");
                return;
            }

            var go = target.LiveObject;
            if (go != null)
            {
                if (go.GetComponent(type) == null)
                {
                    var pending = PendingOrRequiredComponentOf(go, type);
                    if (pending == null)
                    {
                        AddSemanticError(validation, "component", $"No {componentType} on {go.name}");
                        return;
                    }
                    WarnPendingComponent(validation, pending, target.Path);
                }
            }
            else
            {
                WarnIfPending(validation, "target", target);
            }

            bool enabled = GetBoolArg(args, "enabled", true);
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
                            ["action"] = "Set Component Enabled",
                            ["target"] = target.Path,
                            ["componentType"] = type.FullName,
                            ["enabled"] = enabled
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = target.Path,
                            ["component"] = type.Name,
                            ["enabled"] = enabled
                        }
                    });
            }
        }

        private static void AnalyzeComponentSetEnabledBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var modifies = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeComponentSetEnabled(iv, null);
                ctx.ReportDelegatedErrors(i, iv);
                foreach (var warning in iv.Warnings)
                    AddWarning(validation, $"items[{i}]: {warning}");

                var target = ResolveTarget(item);
                ctx.AddItemPlan(i,
                    target.Error == null ? target.Path : InferPrimaryTarget(item),
                    iv.SemanticErrors.Count == 0,
                    iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());

                if (iv.SemanticErrors.Count == 0 && target.Error == null)
                {
                    modifies.Add(new Dictionary<string, object>
                    {
                        ["target"] = target.Path,
                        ["component"] = GetStringArg(item, "componentType"),
                        ["enabled"] = GetBoolArg(item, "enabled", true)
                    });
                }
            }
            ctx.EmitPlan("Set Component Enabled (batch)", modify: modifies);
        }
    }
}

// Producer:Betsy
