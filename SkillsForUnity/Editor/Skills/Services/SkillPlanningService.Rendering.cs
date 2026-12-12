using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace UnitySkills
{
    internal static partial class SkillPlanningService
    {
        static partial void RegisterRenderingPlanners()
        {
            // shader
            RegisterPlanner("shader", "create", AnalyzeShaderCreate);
            RegisterPlanner("shader", "delete", AnalyzeShaderDelete);
            RegisterPlanner("shader", "global_keywords", AnalyzeShaderGlobalKeywords);

            // shadergraph
            RegisterPlanner("shadergraph", "create", AnalyzeShaderGraphCreate);
            RegisterPlanner("shadergraph", "blackboard", AnalyzeShaderGraphBlackboard);
            RegisterPlanner("shadergraph", "blackboard_remove", AnalyzeShaderGraphBlackboard);
            RegisterPlanner("shadergraph", "node", AnalyzeShaderGraphNode);
            RegisterPlanner("shadergraph", "node_remove", AnalyzeShaderGraphNode);
            RegisterPlanner("shadergraph", "edge", AnalyzeShaderGraphEdge);
            RegisterPlanner("shadergraph", "validate", AnalyzeShaderGraphValidate);

            // graphics
            RegisterPlanner("graphics", "set_settings", AnalyzeGraphicsSetSettings);
            RegisterPlanner("graphics", "quality", AnalyzeGraphicsQuality);
            RegisterPlanner("graphics", "srp_asset", AnalyzeGraphicsSrpAsset);
            RegisterPlanner("graphics", "urp_asset", AnalyzeGraphicsUrpAsset);
            RegisterPlanner("graphics", "urp_feature", AnalyzeGraphicsUrpFeature);
            RegisterPlanner("graphics", "urp_feature_remove", AnalyzeGraphicsUrpFeature);

            // volume
            RegisterPlanner("volume", "create", AnalyzeVolumeCreate);
            RegisterPlanner("volume", "create_profile", AnalyzeVolumeCreateProfile);
            RegisterPlanner("volume", "add_component", AnalyzeVolumeComponentWrite);
            RegisterPlanner("volume", "remove_component", AnalyzeVolumeRemoveComponent);
            RegisterPlanner("volume", "patch", AnalyzeVolumePatch);
            RegisterPlanner("volume", "set_override", AnalyzeVolumeSetOverride);

            // decal
            RegisterPlanner("decal", "create", AnalyzeDecalCreateAction);
            RegisterPlanner("decal", "configure", AnalyzeDecalConfigureAction);
            RegisterPlanner("decal", "delete", AnalyzeDecalDeleteAction);
        }

        #region shader planners

        private static void AnalyzeShaderCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var shaderName = GetStringArg(args, "shaderName");
            var savePath = GetStringArg(args, "savePath");
            var template = GetStringArg(args, "template");
            var urpType = GetStringArg(args, "urpType");

            AddErrorFromValidation(validation, Validate.Required(shaderName, "shaderName"), "shaderName");
            AddErrorFromValidation(validation, Validate.Required(savePath, "savePath"), "savePath");

            if (!string.IsNullOrEmpty(savePath))
            {
                if (Validate.SafePath(savePath, "savePath") is object pathErr)
                    AddSemanticError(validation, "savePath", ExtractError(pathErr));
                else if (File.Exists(savePath))
                    AddSemanticError(validation, "savePath", $"File already exists: {savePath}");
            }

            if (string.IsNullOrEmpty(template) && !string.IsNullOrEmpty(urpType) &&
                !string.Equals(urpType, "Unlit", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(urpType, "Lit", StringComparison.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "urpType", $"Invalid value '{urpType}' for parameter 'urpType'. Valid values: Unlit, Lit.");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create Shader", ["target"] = savePath, ["shaderName"] = shaderName } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "Shader", ["name"] = shaderName, ["path"] = savePath } });
            }
        }

        private static void AnalyzeShaderDelete(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var shaderPath = GetStringArg(validation.Args, "shaderPath");
            AddErrorFromValidation(validation, Validate.Required(shaderPath, "shaderPath"), "shaderPath");
            if (!string.IsNullOrEmpty(shaderPath))
            {
                if (Validate.SafePath(shaderPath, "shaderPath", isDelete: true) is object pathErr)
                    AddSemanticError(validation, "shaderPath", ExtractError(pathErr));
                else if (!File.Exists(shaderPath))
                    AddSemanticError(validation, "shaderPath", $"Shader not found: {shaderPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Delete Shader", ["target"] = shaderPath } },
                    delete: new List<object> { new Dictionary<string, object> { ["type"] = "Shader", ["path"] = shaderPath } });
            }
        }

        private static void AnalyzeShaderGlobalKeywords(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var keyword = GetStringArg(validation.Args, "keyword");
            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Global Shader Keyword", ["target"] = keyword ?? "(all)" } },
                    modify: !string.IsNullOrEmpty(keyword) ? new List<object> { new Dictionary<string, object> { ["keyword"] = keyword } } : null);
            }
        }

        #endregion

        #region shadergraph planners

        private static void AnalyzeShaderGraphCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var savePath = GetStringArg(args, "savePath");
            var kind = (GetStringArg(args, "kind") ?? "graph").Trim().ToLowerInvariant();

            AddErrorFromValidation(validation, Validate.Required(savePath, "savePath"), "savePath");
            if (kind != "graph" && kind != "subgraph")
                AddSemanticError(validation, "kind", $"Invalid kind '{kind}'. Valid values: graph, subgraph.");

            string resolvedPath = null;
            if (!string.IsNullOrEmpty(savePath))
            {
                var ext = kind == "subgraph" ? ".shadersubgraph" : ".shadergraph";
                var fileName = Path.GetFileNameWithoutExtension(savePath);
                resolvedPath = RenderPipelineSkillsCommon.ResolveAssetSavePath(savePath, string.IsNullOrWhiteSpace(fileName) ? "New Shader Graph" : fileName, ext);
                if (Validate.SafePath(resolvedPath, "savePath") is object pathErr)
                    AddSemanticError(validation, "savePath", ExtractError(pathErr));
                else if (File.Exists(resolvedPath))
                    AddSemanticError(validation, "savePath", $"Asset already exists: {resolvedPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = kind == "subgraph" ? "Create Shader Sub Graph" : "Create Shader Graph", ["target"] = resolvedPath ?? savePath } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = kind, ["path"] = resolvedPath ?? savePath } });
            }
        }

        private static void AnalyzeShaderGraphBlackboard(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var operation = GetStringArg(args, "operation");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            AddErrorFromValidation(validation, Validate.Required(operation, "operation"), "operation");
            ValidateExistingShaderGraphPath(validation, assetPath);

            var validOps = validation.EffectivePolicy?.Action == "blackboard_remove"
                ? new[] { "remove_property", "remove_keyword" }
                : new[] { "add_property", "update_property", "list_properties", "add_keyword", "update_keyword", "list_keywords" };
            if (!string.IsNullOrEmpty(operation) && !validOps.Any(v => string.Equals(v, operation.Trim(), StringComparison.OrdinalIgnoreCase)))
                AddSemanticError(validation, "operation", $"Invalid blackboard operation '{operation}'. Valid values: {string.Join(", ", validOps)}.");

            if (plan != null)
            {
                MarkSemantic(plan);
                bool isDelete = operation != null && operation.StartsWith("remove_", StringComparison.OrdinalIgnoreCase);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"ShaderGraph Blackboard ({operation})", ["target"] = assetPath } },
                    modify: !isDelete ? new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["operation"] = operation } } : null,
                    delete: isDelete ? new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["operation"] = operation } } : null);
            }
        }

        private static void AnalyzeShaderGraphNode(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var operation = validation.EffectivePolicy?.Action == "node_remove" ? "remove" : GetStringArg(args, "operation");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            AddErrorFromValidation(validation, Validate.Required(operation, "operation"), "operation");
            ValidateExistingShaderGraphPath(validation, assetPath);

            var validOps = validation.EffectivePolicy?.Action == "node_remove"
                ? new[] { "remove" }
                : new[] { "add", "move", "set_defaults", "set_settings" };
            if (!string.IsNullOrEmpty(operation) && !validOps.Any(v => string.Equals(v, operation.Trim(), StringComparison.OrdinalIgnoreCase)))
                AddSemanticError(validation, "operation", $"Invalid node operation '{operation}'. Valid values: {string.Join(", ", validOps)}.");

            if (plan != null)
            {
                MarkSemantic(plan);
                bool isDelete = string.Equals(operation?.Trim(), "remove", StringComparison.OrdinalIgnoreCase);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"ShaderGraph Node ({operation})", ["target"] = assetPath } },
                    modify: !isDelete ? new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["operation"] = operation } } : null,
                    delete: isDelete ? new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["nodeId"] = GetStringArg(args, "nodeId") } } : null);
            }
        }

        private static void AnalyzeShaderGraphEdge(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var operation = GetStringArg(args, "operation");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            AddErrorFromValidation(validation, Validate.Required(operation, "operation"), "operation");
            ValidateExistingShaderGraphPath(validation, assetPath);

            if (!string.IsNullOrEmpty(operation) &&
                !string.Equals(operation.Trim(), "connect", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(operation.Trim(), "disconnect", StringComparison.OrdinalIgnoreCase))
            {
                AddSemanticError(validation, "operation", $"Invalid edge operation '{operation}'. Valid values: connect, disconnect.");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"ShaderGraph Edge ({operation})", ["target"] = assetPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["operation"] = operation } });
            }
        }

        private static void AnalyzeShaderGraphValidate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var assetPath = GetStringArg(validation.Args, "assetPath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            ValidateExistingShaderGraphPath(validation, assetPath);

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Validate ShaderGraph", ["target"] = assetPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath } });
            }
        }

        private static void ValidateExistingShaderGraphPath(SkillRouter.ParameterValidationResult validation, string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return;
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr)
                AddSemanticError(validation, "assetPath", ExtractError(pathErr));
            else if (!File.Exists(Path.GetFullPath(assetPath)))
                AddSemanticError(validation, "assetPath", $"Asset not found: {assetPath}");
        }

        #endregion

        #region graphics planners

        private static void AnalyzeGraphicsSetSettings(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var addShader = GetStringArg(args, "addShader");
            var removeShader = GetStringArg(args, "removeShader");
            bool hasStripping = !string.IsNullOrEmpty(GetStringArg(args, "lightmapMode")) ||
                                !string.IsNullOrEmpty(GetStringArg(args, "fogMode")) ||
                                !string.IsNullOrEmpty(GetStringArg(args, "instancingMode")) ||
                                GetOptionalIntArg(args, "lightmapValue").HasValue ||
                                GetOptionalIntArg(args, "fogValue").HasValue ||
                                GetOptionalIntArg(args, "instancingValue").HasValue;

            if (string.IsNullOrWhiteSpace(addShader) && string.IsNullOrWhiteSpace(removeShader) && !hasStripping)
                AddSemanticError(validation, "set_settings", "Provide at least one setting to change (addShader, removeShader, or shader stripping mode/value).");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Modify GraphicsSettings", ["target"] = "ProjectSettings/GraphicsSettings.asset" } },
                    modify: new List<object> { new Dictionary<string, object> { ["target"] = "GraphicsSettings", ["addShader"] = addShader, ["removeShader"] = removeShader } });
            }
        }

        private static void AnalyzeGraphicsQuality(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var level = GetOptionalIntArg(args, "level") ?? -1;
            var levelName = GetStringArg(args, "levelName");

            if (!string.IsNullOrWhiteSpace(levelName))
            {
                var found = Array.FindIndex(QualitySettings.names, x => string.Equals(x, levelName, StringComparison.Ordinal));
                if (found < 0)
                    AddSemanticError(validation, "levelName", $"Quality level '{levelName}' not found.");
            }
            else if (level >= QualitySettings.names.Length)
            {
                AddSemanticError(validation, "level", $"Invalid quality level: {level}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                bool isWrite = level >= 0 || !string.IsNullOrWhiteSpace(levelName);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = isWrite ? "Set Quality Level" : "Read Quality Settings", ["target"] = levelName ?? (level >= 0 ? $"Level {level}" : "QualitySettings") } },
                    modify: isWrite ? new List<object> { new Dictionary<string, object> { ["level"] = level, ["levelName"] = levelName } } : null);
            }
        }

        private static void AnalyzeGraphicsSrpAsset(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var clear = args != null && args.TryGetValue("clear", StringComparison.OrdinalIgnoreCase, out var clrTok) && clrTok.Type == JTokenType.Boolean && clrTok.Value<bool>();
            var scope = GetStringArg(args, "scope");

            if (!clear && !string.IsNullOrWhiteSpace(assetPath))
            {
                if (Validate.SafePath(assetPath, "assetPath") is object pathErr)
                    AddSemanticError(validation, "assetPath", ExtractError(pathErr));
                else if (AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(assetPath) == null)
                    AddSemanticError(validation, "assetPath", $"RenderPipelineAsset not found: {assetPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                bool isWrite = clear || !string.IsNullOrWhiteSpace(assetPath);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = isWrite ? "Assign SRP RenderPipelineAsset" : "List SRP Assets", ["target"] = scope ?? "srp_asset" } },
                    modify: isWrite ? new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["clear"] = clear } } : null);
            }
        }

        private static void AnalyzeGraphicsUrpAsset(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            if (!string.IsNullOrWhiteSpace(assetPath) && Validate.SafePath(assetPath, "assetPath") is object pathErr)
                AddSemanticError(validation, "assetPath", ExtractError(pathErr));

            var msaa = GetOptionalIntArg(args, "msaaSampleCount");
            if (msaa.HasValue && msaa.Value != 1 && msaa.Value != 2 && msaa.Value != 4 && msaa.Value != 8)
                AddSemanticError(validation, "msaaSampleCount", $"Invalid msaaSampleCount '{msaa.Value}'. Valid values: 1, 2, 4, 8.");

            if (args != null && args.TryGetValue("shadowDistance", StringComparison.OrdinalIgnoreCase, out var sdTok) && sdTok.Type != JTokenType.Null)
            {
                if (GetFloatArg(args, "shadowDistance") < 0f)
                    AddSemanticError(validation, "shadowDistance", "shadowDistance must be >= 0.");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "URP Asset Settings", ["target"] = assetPath ?? "(active URP asset)" } },
                    modify: new List<object> { new Dictionary<string, object> { ["target"] = assetPath ?? "(active URP asset)" } });
            }
        }

        private static void AnalyzeGraphicsUrpFeature(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var isRemove = validation.EffectivePolicy?.Action == "urp_feature_remove";
            var operation = isRemove ? "remove" : (GetStringArg(args, "operation") ?? "list").Trim().ToLowerInvariant();
            var validOps = isRemove ? new[] { "remove" } : new[] { "list", "add", "ensure", "set_active" };
            if (!validOps.Contains(operation))
                AddSemanticError(validation, "operation", $"Invalid urp_feature operation '{operation}'. Valid values: {string.Join(", ", validOps)}.");

            if ((operation == "add" || operation == "ensure") && string.IsNullOrWhiteSpace(GetStringArg(args, "featureType")))
                AddSemanticError(validation, "featureType", "featureType is required for add/ensure.");

            if (plan != null)
            {
                MarkSemantic(plan);
                bool isDelete = operation == "remove";
                bool isCreate = operation == "add" || operation == "ensure";
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = $"URP Renderer Feature ({operation})", ["target"] = GetStringArg(args, "featureType", "featureName") ?? "(renderer)" } },
                    create: isCreate ? new List<object> { new Dictionary<string, object> { ["featureType"] = GetStringArg(args, "featureType") } } : null,
                    modify: operation == "set_active" ? new List<object> { new Dictionary<string, object> { ["feature"] = GetStringArg(args, "featureName", "featureType") } } : null,
                    delete: isDelete ? new List<object> { new Dictionary<string, object> { ["feature"] = GetStringArg(args, "featureName", "featureType") } } : null);
            }
        }

        #endregion

        #region volume planners

        private static void AnalyzeVolumeCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var name = GetStringArg(args, "name") ?? "Global Volume";
            var profilePath = GetStringArg(args, "profilePath");
            if (!string.IsNullOrWhiteSpace(profilePath) && Validate.SafePath(profilePath, "profilePath") is object pathErr)
                AddSemanticError(validation, "profilePath", ExtractError(pathErr));

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create Volume GameObject", ["target"] = name } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "Volume", ["name"] = name, ["profilePath"] = profilePath } });
            }
        }

        private static void AnalyzeVolumeCreateProfile(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var name = GetStringArg(args, "name");
            var savePath = GetStringArg(args, "savePath");
            AddErrorFromValidation(validation, Validate.Required(name, "name"), "name");

            string resolved = null;
            if (!string.IsNullOrWhiteSpace(name))
            {
                resolved = RenderPipelineSkillsCommon.ResolveAssetSavePath(savePath, name);
                if (Validate.SafePath(resolved, "savePath") is object pathErr)
                    AddSemanticError(validation, "savePath", ExtractError(pathErr));
                else if (File.Exists(resolved))
                    AddSemanticError(validation, "savePath", $"Asset already exists: {resolved}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create VolumeProfile", ["target"] = resolved ?? name } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "VolumeProfile", ["name"] = name, ["path"] = resolved } });
            }
        }

        private static void AnalyzeVolumeComponentWrite(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var profilePath = GetStringArg(args, "profilePath");
            var componentType = GetStringArg(args, "componentType", "effectType");
            AddErrorFromValidation(validation, Validate.Required(profilePath, "profilePath"), "profilePath");
            if (string.IsNullOrWhiteSpace(componentType))
                AddSemanticError(validation, "componentType", "componentType or effectType is required.");
            if (!string.IsNullOrEmpty(profilePath) && Validate.SafePath(profilePath, "profilePath") is object pathErr)
                AddSemanticError(validation, "profilePath", ExtractError(pathErr));

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Add Volume Component", ["target"] = profilePath, ["componentType"] = componentType } },
                    modify: new List<object> { new Dictionary<string, object> { ["profilePath"] = profilePath, ["componentType"] = componentType } });
            }
        }

        private static void AnalyzeVolumeRemoveComponent(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var profilePath = GetStringArg(args, "profilePath");
            var componentType = GetStringArg(args, "componentType", "effectType");
            AddErrorFromValidation(validation, Validate.Required(profilePath, "profilePath"), "profilePath");
            if (string.IsNullOrWhiteSpace(componentType))
                AddSemanticError(validation, "componentType", "componentType or effectType is required.");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Remove Volume Component", ["target"] = profilePath, ["componentType"] = componentType } },
                    delete: new List<object> { new Dictionary<string, object> { ["profilePath"] = profilePath, ["componentType"] = componentType } });
            }
        }

        private static void AnalyzeVolumePatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var profilePath = GetStringArg(args, "profilePath");
            var componentType = GetStringArg(args, "componentType", "effectType");
            if (!string.IsNullOrWhiteSpace(profilePath) && Validate.SafePath(profilePath, "profilePath") is object pathErr)
                AddSemanticError(validation, "profilePath", ExtractError(pathErr));

            if (plan != null)
            {
                MarkSemantic(plan);
                var target = !string.IsNullOrWhiteSpace(componentType) ? $"{profilePath}::{componentType}" : (InferPrimaryTarget(args) ?? profilePath);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Patch Volume / PostProcess", ["target"] = target } },
                    modify: new List<object> { new Dictionary<string, object> { ["target"] = target } });
            }
        }

        private static void AnalyzeVolumeSetOverride(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var profilePath = GetStringArg(args, "profilePath");
            var componentType = GetStringArg(args, "componentType", "effectType");
            AddErrorFromValidation(validation, Validate.Required(profilePath, "profilePath"), "profilePath");
            if (string.IsNullOrWhiteSpace(componentType))
                AddSemanticError(validation, "componentType", "componentType or effectType is required.");
            if (!HasBatchItemsArg(args) && string.IsNullOrWhiteSpace(GetStringArg(args, "parameterName")))
                AddSemanticError(validation, "parameterName", "parameterName or items is required.");

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Set Volume Override", ["target"] = profilePath, ["componentType"] = componentType } },
                    modify: new List<object> { new Dictionary<string, object> { ["profilePath"] = profilePath, ["componentType"] = componentType } });
            }
        }

        #endregion

        #region decal planners

        private static void AnalyzeDecalCreateAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            if (HasBatchItemsArg(args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var creates = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeDecalCreate(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var label = GetStringArg(item, "name") ?? "Decal Projector";
                    ctx.AddItemPlan(i, label, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0) creates.Add(new Dictionary<string, object> { ["type"] = "DecalProjector", ["name"] = label });
                }
                ctx.EmitPlan("Create Decal Projectors (batch)", create: creates);
            }
            else
            {
                AnalyzeDecalCreate(validation, plan);
            }
        }

        private static void AnalyzeDecalCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var name = GetStringArg(args, "name") ?? "Decal Projector";
            var materialPath = GetStringArg(args, "materialPath");
            if (!string.IsNullOrWhiteSpace(materialPath))
            {
                if (Validate.SafePath(materialPath, "materialPath") is object pathErr)
                    AddSemanticError(validation, "materialPath", ExtractError(pathErr));
                else if (AssetDatabase.LoadAssetAtPath<Material>(materialPath) == null)
                    AddSemanticError(validation, "materialPath", $"Material not found: {materialPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Create Decal Projector", ["target"] = name } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = "DecalProjector", ["name"] = name, ["materialPath"] = materialPath } });
            }
        }

        private static void AnalyzeDecalConfigureAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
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
                    AnalyzeDecalConfigureSingle(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var label = InferPrimaryTarget(item);
                    ctx.AddItemPlan(i, label, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0) modifies.Add(new Dictionary<string, object> { ["target"] = label });
                }
                ctx.EmitPlan("Configure Decal Projectors (batch)", modify: modifies);
                return;
            }

            var ensureFeature = args != null && args.TryGetValue("ensureRendererFeature", StringComparison.OrdinalIgnoreCase, out var tok) && tok.Type == JTokenType.Boolean && tok.Value<bool>();
            bool hasTarget = !string.IsNullOrWhiteSpace(GetStringArg(args, "name", "path", "entityId")) || GetIntArg(args, "instanceId") != 0;
            if (ensureFeature && !hasTarget)
            {
                if (plan != null)
                {
                    MarkSemantic(plan);
                    SetPlanDetails(plan,
                        new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Ensure DecalRendererFeature", ["target"] = GetStringArg(args, "rendererDataPath", "assetPath") ?? "(active URP renderer)" } },
                        modify: new List<object> { new Dictionary<string, object> { ["feature"] = "DecalRendererFeature" } });
                }
                return;
            }

            AnalyzeDecalConfigureSingle(validation, plan);
        }

        private static void AnalyzeDecalConfigureSingle(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var target = ResolveTarget(args);
            if (target.Error != null)
                AddSemanticError(validation, "gameObject", ExtractError(target.Error));

            var materialPath = GetStringArg(args, "materialPath");
            if (!string.IsNullOrWhiteSpace(materialPath))
            {
                if (Validate.SafePath(materialPath, "materialPath") is object pathErr)
                    AddSemanticError(validation, "materialPath", ExtractError(pathErr));
                else if (AssetDatabase.LoadAssetAtPath<Material>(materialPath) == null)
                    AddSemanticError(validation, "materialPath", $"Material not found: {materialPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var label = target.Error == null ? target.Path : InferPrimaryTarget(args);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Configure Decal Projector", ["target"] = label } },
                    modify: new List<object> { new Dictionary<string, object> { ["target"] = label } });
            }
        }

        private static void AnalyzeDecalDeleteAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            if (HasBatchItemsArg(args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var deletes = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var target = ResolveTarget(item);
                    var errors = target.Error != null ? new List<string> { ExtractError(target.Error) } : new List<string>();
                    ctx.ReportItemErrors(i, errors);
                    var label = target.Error == null ? target.Path : InferPrimaryTarget(item);
                    ctx.AddItemPlan(i, label, errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0) deletes.Add(new Dictionary<string, object> { ["type"] = "DecalProjector", ["target"] = label });
                }
                ctx.EmitPlan("Delete Decal Projectors (batch)", delete: deletes);
                return;
            }

            var single = ResolveTarget(args);
            if (single.Error != null)
                AddSemanticError(validation, "gameObject", ExtractError(single.Error));

            if (plan != null)
            {
                MarkSemantic(plan);
                var label = single.Error == null ? single.Path : InferPrimaryTarget(args);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Delete Decal Projector", ["target"] = label } },
                    delete: new List<object> { new Dictionary<string, object> { ["type"] = "DecalProjector", ["target"] = label } });
            }
        }

        #endregion
    }
}

// Producer:Betsy
