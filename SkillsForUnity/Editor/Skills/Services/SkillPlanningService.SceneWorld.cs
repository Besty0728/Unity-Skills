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
        private static readonly string[] SceneLayoutTypes = { "Linear", "Grid", "Circle", "Arc" };
        private static readonly string[] SceneLayoutAxes = { "X", "Y", "Z", "-X", "-Y", "-Z" };
        private static readonly string[] LightmapBakeOps = { "status", "bake", "bake_async", "cancel" };
        private static readonly string[] AmbientModes = { "Skybox", "Trilight", "Flat" };
        private static readonly string[] BookmarkOps = { "set", "goto", "list" };

        static partial void RegisterSceneWorldPlanners()
        {
            // scene_layout
            RegisterPlanner("scene_layout", "auto_layout", AnalyzeSceneLayoutAutoLayout);
            RegisterPlanner("scene_layout", "distribute", AnalyzeSceneLayoutDistribute);
            RegisterPlanner("scene_layout", "snap_to_ground", AnalyzeSceneLayoutSelectionOne);
            RegisterPlanner("scene_layout", "grid_snap", AnalyzeSceneLayoutSelectionOne);
            RegisterPlanner("scene_layout", "randomize", AnalyzeSceneLayoutSelectionOne);
            RegisterPlanner("scene_layout", "replace", AnalyzeSceneLayoutReplace);
            RegisterPlanner("scene_layout", "auto_bind", AnalyzeSceneLayoutAutoBind);

            // terrain
            RegisterPlanner("terrain", "trees_details", AnalyzeTerrainVegetation);
            RegisterPlanner("terrain", "clear_vegetation", AnalyzeTerrainVegetation);

            // light & lighting
            RegisterPlanner("light", "create", AnalyzeLightCreateOrBatch);
            RegisterPlanner("light", "configure", AnalyzeLightConfigureOrBatch);
            RegisterPlanner("light", "toggle", AnalyzeLightToggleOrBatch);
            RegisterPlanner("light", "delete", AnalyzeLightDeleteOrBatch);
            RegisterPlanner("lighting", "probe_group", AnalyzeLightingProbeGroup);
            RegisterPlanner("lighting", "reflection_probe", AnalyzeLightingReflectionProbe);
            RegisterPlanner("lighting", "lightmap_bake", AnalyzeLightingLightmapBake);
            RegisterPlanner("lighting", "clear_lightmaps", AnalyzeLightingLightmapBake);
            RegisterPlanner("lighting", "ambient", AnalyzeLightingAmbient);

            // camera
            RegisterPlanner("camera", "create", AnalyzeCameraCreate);
            RegisterPlanner("camera", "configure", AnalyzeCameraConfigure);
            RegisterPlanner("camera", "delete", AnalyzeCameraDelete);
            RegisterPlanner("camera", "bookmark", AnalyzeCameraBookmark);
            RegisterPlanner("camera", "bookmark_delete", AnalyzeCameraBookmark);

            // ui
            RegisterPlanner("ui", "create", AnalyzeUiCreateOrBatch);
            RegisterPlanner("ui", "add_layout", AnalyzeUiTargetOrBatch);
            RegisterPlanner("ui", "set_layout", AnalyzeUiTargetOrBatch);
            RegisterPlanner("ui", "configure", AnalyzeUiConfigureOrBatch);
            RegisterPlanner("ui", "align", AnalyzeUiAlign);
            RegisterPlanner("ui", "delete", AnalyzeUiDeleteOrBatch);

            // uitoolkit & uitoolkit_document
            RegisterPlanner("uitoolkit", "file_write", AnalyzeUitkFileWrite);
            RegisterPlanner("uitoolkit", "file_delete", AnalyzeUitkFileDelete);
            RegisterPlanner("uitoolkit", "template", AnalyzeUitkTemplate);
            RegisterPlanner("uitoolkit", "generate_script", AnalyzeUitkGenerateScript);
            RegisterPlanner("uitoolkit", "add_element", AnalyzeUitkFileTarget);
            RegisterPlanner("uitoolkit", "modify_element", AnalyzeUitkFileTarget);
            RegisterPlanner("uitoolkit", "remove_element", AnalyzeUitkFileTarget);
            RegisterPlanner("uitoolkit", "uss_rule", AnalyzeUitkFileTarget);
            RegisterPlanner("uitoolkit", "remove_uss_rule", AnalyzeUitkFileTarget);
            RegisterPlanner("uitoolkit", "data_binding", AnalyzeUitkFileTarget);
            RegisterPlanner("uitoolkit_document", "create", AnalyzeUitkDocumentCreate);
            RegisterPlanner("uitoolkit_document", "configure", AnalyzeUitkDocumentConfigure);
            RegisterPlanner("uitoolkit_document", "panel_settings", AnalyzeUitkPanelSettings);

            // Timeline scene locators must not be mistaken for asset paths.
            foreach (var action in new[] { "get_info", "track", "remove_track", "clip", "binding", "playback", "duration", "delete" })
                RegisterPlanner("timeline", action, (validation, plan) => AnalyzeTimelineSceneLocatorSkill("timeline:" + action, validation));
        }

        // ==================================================================================
        // scene_layout planners
        // ==================================================================================

        private static void AnalyzeSceneLayoutAutoLayout(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            AnalyzeRequiresEditorSelection(validation, minimumCount: 1, requireRectTransform: false);

            var layoutType = GetStringArg(validation.Args, "layoutType");
            if (!string.IsNullOrWhiteSpace(layoutType) &&
                !SceneLayoutTypes.Contains(layoutType.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "layoutType",
                    $"Invalid value '{layoutType}' for parameter 'layoutType'. Valid values: {string.Join(", ", SceneLayoutTypes)}");
            }

            var axis = GetStringArg(validation.Args, "axis");
            if (!string.IsNullOrWhiteSpace(axis) &&
                !SceneLayoutAxes.Contains(axis.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "axis",
                    $"Invalid value '{axis}' for parameter 'axis'. Valid values: {string.Join(", ", SceneLayoutAxes)}");
            }

            if (plan != null)
            {
                var count = Selection.gameObjects?.Length ?? 0;
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Auto Layout Selected Objects",
                            ["layoutType"] = string.IsNullOrWhiteSpace(layoutType) ? "Linear" : layoutType,
                            ["selectedCount"] = count
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object> { ["type"] = "SelectionTransforms", ["count"] = count }
                    });
            }
        }

        private static void AnalyzeSceneLayoutDistribute(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            AnalyzeRequiresEditorSelection(validation, minimumCount: 3, requireRectTransform: false);

            var axis = GetStringArg(validation.Args, "axis");
            if (!string.IsNullOrWhiteSpace(axis) &&
                !SceneLayoutAxes.Contains(axis.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "axis",
                    $"Invalid value '{axis}' for parameter 'axis'. Valid values: {string.Join(", ", SceneLayoutAxes)}");
            }

            if (plan != null)
            {
                var count = Selection.gameObjects?.Length ?? 0;
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Distribute Selected Objects",
                            ["axis"] = string.IsNullOrWhiteSpace(axis) ? "X" : axis,
                            ["selectedCount"] = count
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object> { ["type"] = "SelectionTransforms", ["count"] = count }
                    });
            }
        }

        private static void AnalyzeSceneLayoutSelectionOne(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            AnalyzeRequiresEditorSelection(validation, minimumCount: 1, requireRectTransform: false);

            if (plan != null)
            {
                var count = Selection.gameObjects?.Length ?? 0;
                var action = validation.EffectivePolicy?.Action ?? "modify";
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = $"Scene Layout ({action})",
                            ["selectedCount"] = count
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object> { ["type"] = "SelectionTransforms", ["count"] = count }
                    });
            }
        }

        private static void AnalyzeSceneLayoutReplace(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            AnalyzeRequiresEditorSelection(validation, minimumCount: 1, requireRectTransform: false);

            var prefabPath = GetStringArg(validation.Args, "prefabPath");
            AddErrorFromValidation(validation, Validate.Required(prefabPath, "prefabPath"), "prefabPath");
            if (!string.IsNullOrWhiteSpace(prefabPath) && AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
                AddSemanticError(validation, "prefabPath", $"Prefab not found: {prefabPath}");

            if (plan != null)
            {
                var selected = Selection.gameObjects ?? Array.Empty<GameObject>();
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Replace Selected Objects with Prefab",
                            ["prefabPath"] = prefabPath ?? "(unresolved)",
                            ["selectedCount"] = selected.Length
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object> { ["type"] = "PrefabInstances", ["prefabPath"] = prefabPath, ["count"] = selected.Length }
                    },
                    delete: selected.Select(go => (object)new Dictionary<string, object>
                    {
                        ["target"] = GameObjectFinder.GetPath(go),
                        ["entityId"] = UnityObjectIdUtility.GetEntityId(go)
                    }).ToList());
            }
        }

        private static void AnalyzeSceneLayoutAutoBind(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var targetName = GetStringArg(args, "targetName", "name");
            var targetPath = GetStringArg(args, "targetPath");
            var targetEntityId = GetStringArg(args, "targetEntityId");
            var targetInstanceId = GetIntArg(args, "targetInstanceId");
            bool hasTarget = !string.IsNullOrWhiteSpace(targetName) || !string.IsNullOrWhiteSpace(targetPath) ||
                             UnityObjectIdUtility.IsGivenEntityId(targetEntityId) || targetInstanceId != 0;
            if (!hasTarget)
                AddSemanticError(validation, "targetName", "Provide targetName, name, targetPath, targetInstanceId, or targetEntityId.");

            var componentName = GetStringArg(args, "componentName", "componentType");
            AddErrorFromValidation(validation, Validate.Required(componentName, "componentName"), "componentName");
            var fieldName = GetStringArg(args, "fieldName");
            AddErrorFromValidation(validation, Validate.Required(fieldName, "fieldName"), "fieldName");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Auto-Bind References",
                            ["target"] = targetName ?? targetPath ?? targetEntityId ?? "(unresolved)",
                            ["component"] = componentName,
                            ["field"] = fieldName
                        }
                    },
                    modify: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["target"] = targetName ?? targetPath ?? targetEntityId,
                            ["component"] = componentName,
                            ["field"] = fieldName
                        }
                    });
            }
        }

        // ==================================================================================
        // light & lighting planners
        // ==================================================================================

        private static void AnalyzeLightCreateOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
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
                    var lt = GetStringArg(item, "lightType");
                    if (!string.IsNullOrWhiteSpace(lt) && !SkillParamUtil.TryParseEnumParam<LightType>(lt, "lightType", out _, out var ltErr))
                        errors.Add(ExtractError(ltErr));
                    var sh = GetStringArg(item, "shadows");
                    if (!string.IsNullOrWhiteSpace(sh) && !SkillParamUtil.TryParseEnumParam<LightShadows>(sh, "shadows", out _, out var shErr))
                        errors.Add(ExtractError(shErr));
                    ctx.ReportItemErrors(i, errors);
                    var name = GetStringArg(item, "name") ?? "New Light";
                    ctx.AddItemPlan(i, name, errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0)
                        creates.Add(new Dictionary<string, object> { ["type"] = "Light", ["name"] = name, ["lightType"] = lt ?? "Point" });
                }
                ctx.EmitPlan("Create Lights (batch)", create: creates);
                return;
            }

            AnalyzeRequiredEnumParameter<LightType>(validation, "lightType");
            AnalyzeRequiredEnumParameter<LightShadows>(validation, "shadows");
        }

        private static void AnalyzeLightConfigureOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var itemsJson = GetStringArg(validation.Args, "items");
                if (string.IsNullOrWhiteSpace(itemsJson)) return;
                JArray items;
                try { items = JArray.Parse(itemsJson); }
                catch { return; }
                for (int i = 0; i < items.Count; i++)
                {
                    if (!(items[i] is JObject item)) continue;
                    var shadows = GetStringArg(item, "shadows");
                    if (!string.IsNullOrWhiteSpace(shadows) &&
                        !SkillParamUtil.TryParseEnumParam<LightShadows>(shadows, "shadows", out _, out var err))
                    {
                        AddSemanticError(validation, $"items[{i}].shadows", ExtractError(err));
                    }
                }
                return;
            }

            // Validation-only (matches SetterEchoAndDryRunTests invariant: valid enum does not alter plan blocks).
            AnalyzeEnumSetterParameter<LightShadows>(validation, "shadows");
        }

        private static void AnalyzeLightToggleOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeLightSetEnabledBatch(validation);
        }

        private static void AnalyzeLightDeleteOrBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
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
                    else if (target.LiveObject != null && target.LiveObject.GetComponent<Light>() == null)
                        errors.Add($"No Light component on {target.LiveObject.name}");
                    ctx.ReportItemErrors(i, errors);
                    ctx.AddItemPlan(i, target.Error == null ? target.Path : InferPrimaryTarget(item), errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0)
                        deletes.Add(new Dictionary<string, object> { ["target"] = target.Path });
                }
                ctx.EmitPlan("Delete Lights (batch)", delete: deletes);
                return;
            }

            var single = ResolveTarget(validation.Args);
            if (single.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(single.Error));
                return;
            }
            if (single.LiveObject != null && single.LiveObject.GetComponent<Light>() == null)
            {
                AddSemanticError(validation, "gameObject", $"No Light component on {single.LiveObject.name}");
                return;
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = "Delete Light", ["target"] = single.Path }
                    },
                    delete: new List<object> { new Dictionary<string, object> { ["target"] = single.Path } });
            }
        }

        private static void AnalyzeLightingProbeGroup(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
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
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = "Add/Configure LightProbeGroup", ["target"] = target.Path }
                    },
                    modify: new List<object> { new Dictionary<string, object> { ["target"] = target.Path, ["component"] = "LightProbeGroup" } });
            }
        }

        private static void AnalyzeLightingReflectionProbe(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var probeName = GetStringArg(validation.Args, "probeName") ?? "ReflectionProbe";
            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create ReflectionProbe", ["target"] = probeName }
                    },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "ReflectionProbe", ["name"] = probeName } });
            }
        }

        private static void AnalyzeTerrainVegetation(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            bool isClear = validation.EffectivePolicy?.Action == "clear_vegetation";
            var mode = (GetStringArg(validation.Args, "mode") ?? (isClear ? "" : "info")).Trim().ToLowerInvariant();
            var valid = isClear ? new[] { "clear_trees", "clear_details" } : new[] { "info", "add_tree", "set_detail" };
            if (!valid.Contains(mode))
                AddSemanticError(validation, "mode", $"Invalid vegetation mode '{mode}'. Valid values: {string.Join(", ", valid)}.");

            if (plan != null)
            {
                MarkSemantic(plan);
                var target = GetStringArg(validation.Args, "path", "name") ?? "(first terrain)";
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"Terrain vegetation ({mode})", ["target"] = target } },
                    modify: !isClear && mode != "info" ? new List<object> { new Dictionary<string, object> { ["target"] = target, ["mode"] = mode } } : null,
                    delete: isClear ? new List<object> { new Dictionary<string, object> { ["target"] = target, ["mode"] = mode } } : null);
            }
        }

        private static void AnalyzeLightingLightmapBake(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var isClear = validation.EffectivePolicy?.Action == "clear_lightmaps";
            var op = isClear ? "clear" : GetStringArg(validation.Args, "operation");
            if (!isClear && !string.IsNullOrWhiteSpace(op) && !LightmapBakeOps.Contains(op.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "operation",
                    $"Invalid value '{op}' for parameter 'operation'. Valid values: {string.Join(", ", LightmapBakeOps)}");
            }

            if (plan != null)
            {
                var resolvedOp = string.IsNullOrWhiteSpace(op) ? "bake_async" : op.Trim().ToLowerInvariant();
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = $"Lightmap ({resolvedOp})", ["operation"] = resolvedOp }
                    });
            }
        }

        private static void AnalyzeLightingAmbient(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var mode = GetStringArg(validation.Args, "mode");
            if (!string.IsNullOrWhiteSpace(mode) &&
                !mode.Trim().Equals("get", StringComparison.OrdinalIgnoreCase) &&
                !mode.Trim().Equals("set", StringComparison.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "mode", $"Invalid value '{mode}' for parameter 'mode'. Valid values: get, set");
            }

            var ambientMode = GetStringArg(validation.Args, "ambientMode");
            if (!string.IsNullOrWhiteSpace(ambientMode) &&
                !AmbientModes.Contains(ambientMode.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "ambientMode",
                    $"Invalid value '{ambientMode}' for parameter 'ambientMode'. Valid values: {string.Join(", ", AmbientModes)}");
            }
        }

        // ==================================================================================
        // camera planners
        // ==================================================================================

        private static void AnalyzeCameraCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var name = GetStringArg(validation.Args, "name") ?? "New Camera";
            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create Camera", ["target"] = name }
                    },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "Camera", ["name"] = name } });
            }
        }

        private static void AnalyzeCameraConfigure(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            // Validation-only: preserves SetterEchoAndDryRunTests invariants (no plan mutation on legal enums; target existence not checked).
            AnalyzeEnumSetterParameter<CameraClearFlags>(validation, "clearFlags");

            var layerNames = GetStringArg(validation?.Args, "layerNames");
            if (!string.IsNullOrWhiteSpace(layerNames))
            {
                foreach (var ln in layerNames.Split(','))
                {
                    var trimmed = ln.Trim();
                    if (LayerMask.NameToLayer(trimmed) < 0)
                    {
                        AddSemanticError(validation, "layerNames",
                            $"Invalid layer name '{trimmed}' in 'layerNames'. Valid values: {string.Join(", ", SkillsCommon.DefinedLayerNames())}");
                    }
                }
            }
        }

        private static void AnalyzeCameraDelete(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var target = ResolveTarget(validation.Args);
            if (target.Error != null)
            {
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));
                return;
            }
            if (target.LiveObject != null && target.LiveObject.GetComponent<Camera>() == null)
            {
                AddSemanticError(validation, "gameObject", $"No Camera component on {target.LiveObject.name}");
                return;
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object> { ["index"] = 1, ["action"] = "Delete Camera", ["target"] = target.Path }
                    },
                    delete: new List<object> { new Dictionary<string, object> { ["target"] = target.Path } });
            }
        }

        private static void AnalyzeCameraBookmark(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var op = GetStringArg(validation.Args, "operation");
            if (!string.IsNullOrWhiteSpace(op) && !BookmarkOps.Contains(op.Trim(), StringComparer.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "operation",
                    $"Invalid value '{op}' for parameter 'operation'. Valid values: {string.Join(", ", BookmarkOps)}");
                return;
            }

            var resolvedOp = validation.EffectivePolicy?.Action == "bookmark_delete" ? "delete" : string.IsNullOrWhiteSpace(op)
                ? (string.IsNullOrWhiteSpace(GetStringArg(validation.Args, "bookmarkName")) ? "list" : "goto")
                : op.Trim().ToLowerInvariant();

            if (resolvedOp != "list" && string.IsNullOrWhiteSpace(GetStringArg(validation.Args, "bookmarkName")))
                AddSemanticError(validation, "bookmarkName", $"bookmarkName is required for bookmark operation '{resolvedOp}'.");
        }

        // ==================================================================================
        // ui planners
        // ==================================================================================

        private static readonly string[] ValidUiCreateTypes =
        {
            "canvas", "panel", "button", "text", "image", "rawimage",
            "inputfield", "slider", "toggle", "dropdown", "scrollview", "scrollbar"
        };
    }
}

// Producer:Betsy
