using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    internal static partial class SkillPlanningService
    {
        private static void AnalyzeRuntimeExecution(string name, SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (!validation.Valid) return;
            try
            {
                var args = validation.Args;
                object preview;
                if (name == "editor_run_scenario")
                    preview = RuntimeScenarioService.Preview(args.Value<string>("steps"), args.Value<string>("executionMode") ?? "play", args.Value<int?>("timeoutSeconds") ?? 60);
                else if (name.EndsWith("_batch", StringComparison.Ordinal))
                {
                    var items = JArray.Parse(args.Value<string>("items") ?? "");
                    var results = new JArray();
                    foreach (var item in items)
                    {
                        var request = item.ToObject<ComponentInvocationService.Request>(Newtonsoft.Json.JsonSerializer.Create(SkillsCommon.JsonSettings));
                        var result = JToken.FromObject(ComponentInvocationService.Preview(request));
                        if (result["error"] != null) validation.SemanticErrors.Add(new { parameter = "items", error = result["error"].ToString(), details = result["details"] });
                        results.Add(result);
                    }
                    preview = results;
                }
                else
                    preview = ComponentInvocationService.Preview(args.ToObject<ComponentInvocationService.Request>(Newtonsoft.Json.JsonSerializer.Create(SkillsCommon.JsonSettings)));
                var data = JToken.FromObject(preview);
                if (data is JObject && data["error"] != null) validation.SemanticErrors.Add(new { parameter = "target", error = data["error"].ToString(), details = data["details"] });
                if (plan != null)
                {
                    plan["runtimePreview"] = data;
                    plan["planLevel"] = "semantic";
                }
                AddWarning(validation, "Arbitrary method side effects cannot be undone; cancellation stops waiting and subsequent work only.");
            }
            catch (Exception ex) { AddSemanticError(validation, "arguments", ex.Message); }
        }

        // Partial registration hooks implemented by modular planner files (no reflection, no static-init ordering hazards).
        static partial void RegisterGameObjectPlanners();
        static partial void RegisterComponentPlanners();
        static partial void RegisterMaterialPlanners();
        static partial void RegisterPrefabPlanners();

        private static void EnsurePlannersInitialized()
        {
            if (_plannersInitialized)
                return;
            _plannersInitialized = true;
            RegisterGameObjectPlanners();
            RegisterComponentPlanners();
            RegisterMaterialPlanners();
            RegisterPrefabPlanners();
        }

        private static void ApplySemanticPlanner(
            SkillRouter.SkillInfo skill,
            SkillRouter.ParameterValidationResult validation,
            IDictionary<string, object> plan)
        {
            // When a multi-action skill failed action resolution, skip planners so only the action error is reported.
            if (skill.HasActions && validation?.ResolvedAction == null)
                return;

            var actionName = validation?.ResolvedAction?.Action;
            var permissionKey = validation?.EffectivePolicy?.PermissionKey ?? skill.Name;

            if (TryGetPlanner(skill.Name, actionName, out var registeredHandler))
            {
                registeredHandler(validation, plan);
            }
            else
            {
                if (SkillsHttpServer.IsRuntimeInvocationSkill(permissionKey) ||
                    SkillsHttpServer.IsRuntimeInvocationSkill(skill.Name))
                    AnalyzeRuntimeExecution(permissionKey, validation, plan);

                if (ParticleSkills.HasPlanner(permissionKey) || ParticleSkills.HasPlanner(skill.Name))
                    AnalyzeParticleSkill(skill, validation, plan);

                switch (skill.Name)
                {
                    case "camera_set_properties":
                        AnalyzeEnumSetterParameter<CameraClearFlags>(validation, "clearFlags");
                        break;
                    case "light_set_properties":
                        AnalyzeEnumSetterParameter<LightShadows>(validation, "shadows");
                        break;
                    case "light_create":
                        AnalyzeRequiredEnumParameter<LightType>(validation, "lightType");
                        AnalyzeRequiredEnumParameter<LightShadows>(validation, "shadows");
                        break;
                    case "light_set_enabled_batch":
                        AnalyzeLightSetEnabledBatch(validation);
                        break;
                    case "asset_import":
                        AnalyzeAssetImport(validation, plan);
                        break;
                    case "asset_import_batch":
                        AnalyzeAssetImportBatch(validation, plan);
                        break;
                    case "asset_delete":
                        AnalyzeAssetDelete(validation, plan);
                        break;
                    case "asset_delete_batch":
                        AnalyzeAssetDeleteBatch(validation, plan);
                        break;
                    case "asset_move":
                        AnalyzeAssetMove(validation, plan);
                        break;
                    case "asset_move_batch":
                        AnalyzeAssetMoveBatch(validation, plan);
                        break;
                    case "scene_create":
                        AnalyzeSceneCreate(validation, plan);
                        break;
                    case "scene_save":
                        AnalyzeSceneSave(validation, plan);
                        break;
                    case "scene_load":
                        AnalyzeSceneLoad(validation, plan);
                        break;
                    case "script_create":
                        AnalyzeScriptCreate(validation, plan);
                        break;
                    case "workflow_restore":
                        AnalyzeWorkflowRestore(validation, plan);
                        break;
                    case "workflow_undo_task":
                        AnalyzeWorkflowUndoTask(validation, plan);
                        break;
                    case "workflow_redo_task":
                        AnalyzeWorkflowRedoTask(validation, plan);
                        break;
                    case "workflow_session_undo":
                        AnalyzeWorkflowSessionUndo(validation, plan);
                        break;
                    case "timeline_add_audio_track":
                    case "timeline_add_animation_track":
                    case "timeline_add_activation_track":
                    case "timeline_add_control_track":
                    case "timeline_add_signal_track":
                    case "timeline_remove_track":
                    case "timeline_list_tracks":
                    case "timeline_add_clip":
                    case "timeline_set_duration":
                    case "timeline_play":
                    case "timeline_set_binding":
                        AnalyzeTimelineSceneLocatorSkill(skill.Name, validation);
                        break;
                    case "smart_scene_layout":
                    case "smart_align_to_ground":
                    case "smart_snap_to_grid":
                    case "smart_randomize_transform":
                    case "smart_replace_objects":
                        AnalyzeRequiresEditorSelection(validation, minimumCount: 1, requireRectTransform: false);
                        break;
                    case "smart_distribute":
                        AnalyzeRequiresEditorSelection(validation, minimumCount: 3, requireRectTransform: false);
                        break;
                    case "ui_align_selected":
                        AnalyzeRequiresEditorSelection(validation, minimumCount: 2, requireRectTransform: true);
                        break;
                    case "ui_distribute_selected":
                        AnalyzeRequiresEditorSelection(validation, minimumCount: 3, requireRectTransform: true);
                        break;
                }
            }

            // Must go last, not first: the per-skill analyzers above name the parameter that genuinely can't be resolved,
            // and this generic check actively yields when one of them already covers the same target (see TokenAlreadyReported).
            // If placed first, an empty request body would get both verdicts at once, since nothing would yet be reported to yield to.
            if (!skill.HasActions)
                ApplyRequiredInputGroups(skill, validation);
            else if (validation?.EffectivePolicy?.RequiresInput != null &&
                     validation.EffectivePolicy.RequiresInput.Length > 0 &&
                     !(validation.EffectivePolicy.SupportsBatchItems && HasBatchItemsArg(validation.Args)))
                ApplyActionRequiredInputGroups(skill, validation.EffectivePolicy, validation);

            ApplyEntityIdLocatorChecks(skill, validation);
        }

        private static void ApplyActionRequiredInputGroups(
            SkillRouter.SkillInfo skill,
            EffectiveSkillPolicy policy,
            SkillRouter.ParameterValidationResult validation)
        {
            if (skill == null || policy?.RequiresInput == null || validation?.Args == null)
                return;

            var allowed = policy.ActionInfo?.AllowedParameterSet ?? skill.AllowedParameterSet;
            foreach (var token in policy.RequiresInput)
            {
                if (token == null || !_requiredInputGroups.TryGetValue(token, out var candidates))
                    continue;

                var accepted = candidates.Where(c => allowed != null && allowed.Contains(c)).ToArray();
                if (accepted.Length == 0)
                    continue;

                if (accepted.Any(candidate => validation.MissingParams.Any(missing =>
                        string.Equals(missing, candidate, StringComparison.OrdinalIgnoreCase))))
                    continue;

                if (accepted.Any(candidate => HasUsableArgument(validation.Args, candidate)))
                    continue;

                if (TokenAlreadyReported(validation, token, accepted))
                    continue;

                AddSemanticError(validation, RequiredInputGroupField(token),
                    $"Provide one of: {string.Join(", ", accepted)}.");
            }
        }

        /// <summary>
        /// light_set_enabled_batch refuses an item without <c>enabled</c> (MISSING_PARAM) rather than guessing a default,
        /// so dryRun lists each such item as a missing parameter, <c>items[i].enabled</c>. Validation only, like the enum
        /// analyzers above: a correct body gets exactly the response it got before, and malformed items are left to the
        /// executor's own parse error.
        /// </summary>
        private static void AnalyzeLightSetEnabledBatch(SkillRouter.ParameterValidationResult validation)
        {
            var itemsJson = GetStringArg(validation?.Args, "items");
            if (string.IsNullOrWhiteSpace(itemsJson))
                return;

            JArray items;
            try { items = JArray.Parse(itemsJson); }
            catch { return; }

            for (int i = 0; i < items.Count; i++)
            {
                var missing = $"items[{i}].enabled";
                // A dryRun runs the planners twice on one validation (ValidateParameters, then BuildPlanData).
                if (items[i] is JObject item &&
                    (!item.TryGetValue("enabled", StringComparison.OrdinalIgnoreCase, out var enabled) || enabled.Type == JTokenType.Null) &&
                    !validation.MissingParams.Contains(missing))
                {
                    validation.MissingParams.Add(missing);
                }
            }
        }

        private static void AnalyzeTimelineSceneLocatorSkill(string skillName, SkillRouter.ParameterValidationResult validation)
        {
            var args = validation?.Args;
            if (args == null)
                return;

            var path = GetStringArg(args, "path");
            if (!string.IsNullOrWhiteSpace(path) && path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                AddSemanticError(
                    validation,
                    "path",
                    $"The path parameter of {skillName} is a scene hierarchy path, not an Assets resource path. Use the name, instanceId or hierarchy path of the Timeline GameObject in the scene instead.");
            }

            var name = GetStringArg(args, "name");
            if (!string.IsNullOrWhiteSpace(name) && name.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
            {
                AddSemanticError(
                    validation,
                    "name",
                    $"{skillName} targets a PlayableDirector GameObject in the scene; it does not accept an Assets resource path as name.");
            }
        }
    }
}

// Producer:Betsy
