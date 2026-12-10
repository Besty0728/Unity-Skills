using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    internal static partial class SkillPlanningService
    {
        static partial void RegisterScriptPlanners()
        {
            // script
            RegisterPlanner("script", "create", AnalyzeScriptCreateAction);
            RegisterPlanner("script", "replace", AnalyzeScriptReplaceAction);
            RegisterPlanner("script", "append", AnalyzeScriptAppendAction);
            RegisterPlanner("script", "rename", AnalyzeScriptRename);
            RegisterPlanner("script", "move", AnalyzeScriptMove);
            RegisterPlanner("script", "delete", AnalyzeScriptDeleteAction);

            // scriptable_object
            RegisterPlanner("scriptable_object", "create", AnalyzeScriptableObjectCreateAction);
            RegisterPlanner("scriptable_object", "set", AnalyzeScriptableObjectSetAction);
            RegisterPlanner("scriptable_object", "set_serialized", AnalyzeScriptableObjectSetSerializedAction);
            RegisterPlanner("scriptable_object", "export_json", AnalyzeScriptableObjectExportJson);
            RegisterPlanner("scriptable_object", "import_json", AnalyzeScriptableObjectImportJson);
            RegisterPlanner("scriptable_object", "delete", AnalyzeScriptableObjectDeleteAction);
        }

        #region script planners

        private static void AnalyzeScriptCreateAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
                AnalyzeScriptCreateBatch(validation, plan);
            else
                AnalyzeScriptCreate(validation, plan);
        }

        private static void AnalyzeScriptCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var scriptName = GetStringArg(args, "scriptName", "name");
            var folder = GetStringArg(args, "folder");
            if (string.IsNullOrEmpty(folder)) folder = "Assets/Scripts";
            var template = GetStringArg(args, "template");
            bool fromTemplate = string.IsNullOrEmpty(GetStringArg(args, "content"));

            if (string.IsNullOrWhiteSpace(scriptName))
                AddSemanticError(validation, "scriptName", "scriptName or name is required.");

            // Same template rules and default-folder switch as script:create itself.
            if (fromTemplate)
            {
                if (!ScriptSkills.TryResolveTemplate(template, GetStringArg(args, "namespaceName", "namespace"), out _, out var templateErr))
                    AddSemanticError(validation, "template", ExtractError(templateErr));
                else if (ScriptSkills.IsEditorOnlyTemplate(template) && string.Equals(folder, "Assets/Scripts", StringComparison.OrdinalIgnoreCase))
                    folder = "Assets/Editor";
            }

            if (!string.IsNullOrWhiteSpace(folder) && Validate.SafePath(folder, "folder") is object folderErr)
                AddSemanticError(validation, "folder", ExtractError(folderErr));

            if (!string.IsNullOrWhiteSpace(scriptName))
            {
                if (!Regex.IsMatch(scriptName, @"^[A-Za-z_][A-Za-z0-9_]*$"))
                    AddSemanticError(validation, "scriptName", $"'{scriptName}' is not a valid C# class name.");

                var predictedPath = Path.Combine(folder, scriptName + ".cs").Replace('\\', '/');
                if (File.Exists(predictedPath))
                    AddSemanticError(validation, "scriptName",
                        $"Script already exists at '{predictedPath}'; script (action='create') never overwrites. Edit it with script (action='replace' or 'append') or choose another scriptName/folder.");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var predictedPath = !string.IsNullOrWhiteSpace(scriptName)
                    ? Path.Combine(folder, scriptName + ".cs").Replace('\\', '/')
                    : "(unresolved)";

                SetPlanDetails(plan,
                    new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["index"] = 1,
                            ["action"] = "Create C# Script",
                            ["target"] = predictedPath
                        }
                    },
                    create: new List<object>
                    {
                        new Dictionary<string, object>
                        {
                            ["type"] = "Script",
                            ["path"] = predictedPath,
                            ["className"] = scriptName
                        }
                    });

                plan["serverAvailability"] = ServerAvailabilityHelper.CreateTransientUnavailableNotice(
                    "Creating a C# script triggers compilation and Domain Reload. The REST server will be briefly unavailable.",
                    alwaysInclude: true, retryAfterSeconds: 10);
            }
        }

        private static void AnalyzeScriptCreateBatch(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var ctx = TryBeginBatchAnalyze(validation, plan);
            if (ctx == null) return;

            var creates = new List<object>();
            for (int i = 0; i < ctx.Items.Count; i++)
            {
                var item = ctx.GetItem(i);
                var iv = new SkillRouter.ParameterValidationResult { Args = item };
                AnalyzeScriptCreate(iv, null);
                ctx.ReportDelegatedErrors(i, iv);

                var scriptName = GetStringArg(item, "scriptName", "name");
                var folder = GetStringArg(item, "folder") ?? "Assets/Scripts";
                ctx.AddItemPlan(i, scriptName, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                if (iv.SemanticErrors.Count == 0)
                    creates.Add(new Dictionary<string, object> { ["type"] = "Script", ["className"] = scriptName, ["path"] = Path.Combine(folder, scriptName + ".cs").Replace('\\', '/') });
            }
            ctx.EmitPlan("Create C# Scripts (batch)", create: creates);
        }

        private static void AnalyzeScriptReplaceAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var modifies = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeScriptReplace(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var path = GetStringArg(item, "scriptPath");
                    ctx.AddItemPlan(i, path, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0) modifies.Add(new Dictionary<string, object> { ["path"] = path });
                }
                ctx.EmitPlan("Replace in Scripts (batch)", modify: modifies);
            }
            else
            {
                AnalyzeScriptReplace(validation, plan);
            }
        }

        private static void AnalyzeScriptReplace(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var scriptPath = GetStringArg(args, "scriptPath");
            var find = GetStringArg(args, "find");
            AddErrorFromValidation(validation, Validate.Required(scriptPath, "scriptPath"), "scriptPath");
            AddErrorFromValidation(validation, Validate.Required(find, "find"), "find");

            if (!string.IsNullOrEmpty(scriptPath))
            {
                if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr)
                    AddSemanticError(validation, "scriptPath", ExtractError(pathErr));
                else if (!File.Exists(scriptPath))
                    AddSemanticError(validation, "scriptPath", $"Script not found: {scriptPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Replace in C# Script", ["target"] = scriptPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["type"] = "Script", ["path"] = scriptPath } });
            }
        }

        private static void AnalyzeScriptAppendAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var modifies = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeScriptAppend(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var path = GetStringArg(item, "scriptPath");
                    ctx.AddItemPlan(i, path, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0) modifies.Add(new Dictionary<string, object> { ["path"] = path });
                }
                ctx.EmitPlan("Append to Scripts (batch)", modify: modifies);
            }
            else
            {
                AnalyzeScriptAppend(validation, plan);
            }
        }

        private static void AnalyzeScriptAppend(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var scriptPath = GetStringArg(args, "scriptPath");
            var content = GetStringArg(args, "content");
            AddErrorFromValidation(validation, Validate.Required(scriptPath, "scriptPath"), "scriptPath");
            AddErrorFromValidation(validation, Validate.Required(content, "content"), "content");

            if (!string.IsNullOrEmpty(scriptPath))
            {
                if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr)
                    AddSemanticError(validation, "scriptPath", ExtractError(pathErr));
                else if (!File.Exists(scriptPath))
                    AddSemanticError(validation, "scriptPath", $"Script not found: {scriptPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Append to C# Script", ["target"] = scriptPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["type"] = "Script", ["path"] = scriptPath } });
            }
        }

        private static void AnalyzeScriptRename(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var scriptPath = GetStringArg(args, "scriptPath");
            var newName = GetStringArg(args, "newName");
            AddErrorFromValidation(validation, Validate.Required(scriptPath, "scriptPath"), "scriptPath");
            AddErrorFromValidation(validation, Validate.Required(newName, "newName"), "newName");

            if (!string.IsNullOrEmpty(scriptPath))
            {
                if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr)
                    AddSemanticError(validation, "scriptPath", ExtractError(pathErr));
                else if (!File.Exists(scriptPath))
                    AddSemanticError(validation, "scriptPath", $"Script not found: {scriptPath}");
            }
            if (!string.IsNullOrEmpty(newName) && (newName.Contains("/") || newName.Contains("\\") || newName.Contains("..")))
                AddSemanticError(validation, "newName", "newName must not contain path separators");

            if (plan != null)
            {
                MarkSemantic(plan);
                var renamed = !string.IsNullOrEmpty(scriptPath) && !string.IsNullOrEmpty(newName)
                    ? Path.Combine(Path.GetDirectoryName(scriptPath) ?? "", newName + ".cs").Replace('\\', '/')
                    : "(unresolved)";
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Rename C# Script", ["target"] = scriptPath, ["newPath"] = renamed } },
                    modify: new List<object> { new Dictionary<string, object> { ["from"] = scriptPath, ["to"] = renamed } });
            }
        }

        private static void AnalyzeScriptMove(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var scriptPath = GetStringArg(args, "scriptPath");
            var newFolder = GetStringArg(args, "newFolder");
            AddErrorFromValidation(validation, Validate.Required(scriptPath, "scriptPath"), "scriptPath");
            AddErrorFromValidation(validation, Validate.Required(newFolder, "newFolder"), "newFolder");

            if (!string.IsNullOrEmpty(scriptPath))
            {
                if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr)
                    AddSemanticError(validation, "scriptPath", ExtractError(pathErr));
                else if (!File.Exists(scriptPath))
                    AddSemanticError(validation, "scriptPath", $"Script not found: {scriptPath}");
            }
            if (!string.IsNullOrEmpty(newFolder) && Validate.SafePath(newFolder, "newFolder") is object folderErr)
                AddSemanticError(validation, "newFolder", ExtractError(folderErr));

            if (plan != null)
            {
                MarkSemantic(plan);
                var dest = !string.IsNullOrEmpty(scriptPath) && !string.IsNullOrEmpty(newFolder)
                    ? Path.Combine(newFolder, Path.GetFileName(scriptPath)).Replace('\\', '/')
                    : "(unresolved)";
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Move C# Script", ["target"] = scriptPath, ["destinationPath"] = dest } },
                    modify: new List<object> { new Dictionary<string, object> { ["from"] = scriptPath, ["to"] = dest } });
            }
        }

        private static void AnalyzeScriptDeleteAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var deletes = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeScriptDelete(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var path = GetStringArg(item, "scriptPath");
                    ctx.AddItemPlan(i, path, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0) deletes.Add(new Dictionary<string, object> { ["type"] = "Script", ["path"] = path });
                }
                ctx.EmitPlan("Delete C# Scripts (batch)", delete: deletes);
            }
            else
            {
                AnalyzeScriptDelete(validation, plan);
            }
        }

        private static void AnalyzeScriptDelete(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var scriptPath = GetStringArg(validation.Args, "scriptPath");
            AddErrorFromValidation(validation, Validate.Required(scriptPath, "scriptPath"), "scriptPath");
            if (!string.IsNullOrEmpty(scriptPath))
            {
                if (Validate.SafePath(scriptPath, "scriptPath", isDelete: true) is object pathErr)
                    AddSemanticError(validation, "scriptPath", ExtractError(pathErr));
                else if (!File.Exists(scriptPath))
                    AddSemanticError(validation, "scriptPath", $"Script not found: {scriptPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Delete C# Script", ["target"] = scriptPath } },
                    delete: new List<object> { new Dictionary<string, object> { ["type"] = "Script", ["path"] = scriptPath } });
            }
        }

        #endregion

        #region scriptable_object planners

        private static void AnalyzeScriptableObjectCreateAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var creates = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeScriptableObjectCreate(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var target = GetStringArg(item, "savePath", "sourcePath");
                    ctx.AddItemPlan(i, target, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0) creates.Add(new Dictionary<string, object> { ["path"] = target, ["type"] = GetStringArg(item, "typeName") });
                }
                ctx.EmitPlan("Create ScriptableObjects (batch)", create: creates);
            }
            else
            {
                AnalyzeScriptableObjectCreate(validation, plan);
            }
        }

        private static void AnalyzeScriptableObjectCreate(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var sourcePath = GetStringArg(args, "sourcePath");
            var typeName = GetStringArg(args, "typeName");
            var savePath = GetStringArg(args, "savePath");

            if (!string.IsNullOrWhiteSpace(sourcePath))
            {
                if (Validate.SafePath(sourcePath, "sourcePath") is object srcErr)
                    AddSemanticError(validation, "sourcePath", ExtractError(srcErr));
                else if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(sourcePath) == null)
                    AddSemanticError(validation, "sourcePath", $"ScriptableObject not found: {sourcePath}");
                if (!string.IsNullOrWhiteSpace(savePath) && Validate.SafePath(savePath, "savePath") is object dstErr)
                    AddSemanticError(validation, "savePath", ExtractError(dstErr));
            }
            else
            {
                AddErrorFromValidation(validation, Validate.Required(typeName, "typeName"), "typeName");
                AddErrorFromValidation(validation, Validate.Required(savePath, "savePath"), "savePath");
                if (!string.IsNullOrEmpty(savePath) && Validate.SafePath(savePath, "savePath") is object pathErr)
                    AddSemanticError(validation, "savePath", ExtractError(pathErr));
                if (!string.IsNullOrEmpty(typeName) && ScriptableObjectSkills.FindScriptableObjectType(typeName) == null)
                    AddSemanticError(validation, "typeName", $"ScriptableObject type not found: {typeName}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                var target = savePath ?? sourcePath ?? "(unresolved)";
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = string.IsNullOrWhiteSpace(sourcePath) ? "Create ScriptableObject" : "Duplicate ScriptableObject", ["target"] = target } },
                    create: new List<object> { new Dictionary<string, object> { ["type"] = typeName ?? "ScriptableObject", ["path"] = target } });
            }
        }

        private static void AnalyzeScriptableObjectSetAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            if (HasBatchItemsArg(args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var defaultPath = GetStringArg(args, "assetPath");
                var modifies = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var targetPath = GetStringArg(item, "assetPath") ?? defaultPath;
                    var errors = new List<string>();
                    if (string.IsNullOrEmpty(targetPath)) errors.Add("assetPath is required");
                    else if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(targetPath) == null) errors.Add($"ScriptableObject not found: {targetPath}");
                    ctx.ReportItemErrors(i, errors);
                    ctx.AddItemPlan(i, targetPath, errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0) modifies.Add(new Dictionary<string, object> { ["assetPath"] = targetPath, ["fieldName"] = GetStringArg(item, "fieldName") });
                }
                ctx.EmitPlan("Set ScriptableObject Fields (batch)", modify: modifies);
                return;
            }

            var assetPath = GetStringArg(args, "assetPath");
            var fields = GetStringArg(args, "fields");
            var fieldName = GetStringArg(args, "fieldName");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            if (!string.IsNullOrEmpty(assetPath) && AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath) == null)
                AddSemanticError(validation, "assetPath", $"ScriptableObject not found: {assetPath}");
            if (string.IsNullOrEmpty(fields) && string.IsNullOrEmpty(fieldName))
                AddSemanticError(validation, "fieldName", "Provide fieldName or fields JSON object.");
            if (!string.IsNullOrEmpty(fields))
            {
                try { JObject.Parse(fields); }
                catch (Exception ex) { AddSemanticError(validation, "fields", $"Invalid fields JSON: {ex.Message}"); }
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Set ScriptableObject Field(s)", ["target"] = assetPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["fieldName"] = fieldName } });
            }
        }

        private static void AnalyzeScriptableObjectSetSerializedAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            if (HasBatchItemsArg(args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var defaultPath = GetStringArg(args, "assetPath");
                var modifies = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var targetPath = GetStringArg(item, "assetPath") ?? defaultPath;
                    var propPath = GetStringArg(item, "propertyPath");
                    var errors = new List<string>();
                    if (string.IsNullOrEmpty(targetPath)) errors.Add("assetPath is required");
                    else if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(targetPath) == null) errors.Add($"Asset not found: {targetPath}");
                    if (string.IsNullOrEmpty(propPath)) errors.Add("propertyPath is required");
                    ctx.ReportItemErrors(i, errors);
                    ctx.AddItemPlan(i, propPath ?? targetPath, errors.Count == 0, errors.ToArray());
                    if (errors.Count == 0) modifies.Add(new Dictionary<string, object> { ["assetPath"] = targetPath, ["propertyPath"] = propPath });
                }
                ctx.EmitPlan("Set ScriptableObject SerializedProperties (batch)", modify: modifies);
                return;
            }

            var assetPath = GetStringArg(args, "assetPath");
            var propertyPath = GetStringArg(args, "propertyPath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            AddErrorFromValidation(validation, Validate.Required(propertyPath, "propertyPath"), "propertyPath");
            if (!string.IsNullOrEmpty(assetPath))
            {
                var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
                if (asset == null)
                    AddSemanticError(validation, "assetPath", $"Asset not found: {assetPath}");
                else if (!string.IsNullOrEmpty(propertyPath))
                {
                    var so = new SerializedObject(asset);
                    if (SerializedPropertySkillUtility.FindProperty(so, propertyPath) == null)
                        AddSemanticError(validation, "propertyPath", $"Serialized property not found: {propertyPath}");
                }
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Set ScriptableObject SerializedProperty", ["target"] = assetPath, ["propertyPath"] = propertyPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath, ["propertyPath"] = propertyPath } });
            }
        }

        private static void AnalyzeScriptableObjectExportJson(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var savePath = GetStringArg(args, "savePath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            if (!string.IsNullOrEmpty(assetPath) && AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath) == null)
                AddSemanticError(validation, "assetPath", $"ScriptableObject not found: {assetPath}");
            AddErrorFromValidation(validation, Validate.Required(savePath, "savePath"), "savePath");
            if (!string.IsNullOrEmpty(savePath) && Validate.SafePath(savePath, "savePath") is object pathErr)
                AddSemanticError(validation, "savePath", ExtractError(pathErr));

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Export ScriptableObject JSON", ["target"] = assetPath, ["savePath"] = savePath } },
                    create: !string.IsNullOrEmpty(savePath) ? new List<object> { new Dictionary<string, object> { ["type"] = "File", ["path"] = savePath } } : null);
            }
        }

        private static void AnalyzeScriptableObjectImportJson(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var args = validation.Args;
            var assetPath = GetStringArg(args, "assetPath");
            var json = GetStringArg(args, "json");
            var jsonFilePath = GetStringArg(args, "jsonFilePath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            if (!string.IsNullOrEmpty(assetPath) && AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath) == null)
                AddSemanticError(validation, "assetPath", $"ScriptableObject not found: {assetPath}");
            if (string.IsNullOrEmpty(json) && string.IsNullOrEmpty(jsonFilePath))
                AddSemanticError(validation, "json", "Provide json or jsonFilePath.");
            if (!string.IsNullOrEmpty(json))
            {
                try { JObject.Parse(json); }
                catch (Exception ex) { AddSemanticError(validation, "json", $"Invalid JSON: {ex.Message}"); }
            }
            else if (!string.IsNullOrEmpty(jsonFilePath))
            {
                if (Validate.SafePath(jsonFilePath, "jsonFilePath") is object fileErr)
                    AddSemanticError(validation, "jsonFilePath", ExtractError(fileErr));
                else if (!File.Exists(jsonFilePath))
                    AddSemanticError(validation, "jsonFilePath", $"JSON file not found: {jsonFilePath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Import JSON to ScriptableObject", ["target"] = assetPath } },
                    modify: new List<object> { new Dictionary<string, object> { ["assetPath"] = assetPath } });
            }
        }

        private static void AnalyzeScriptableObjectDeleteAction(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            if (HasBatchItemsArg(validation?.Args))
            {
                var ctx = TryBeginBatchAnalyze(validation, plan);
                if (ctx == null) return;
                var deletes = new List<object>();
                for (int i = 0; i < ctx.Items.Count; i++)
                {
                    var item = ctx.GetItem(i);
                    var iv = new SkillRouter.ParameterValidationResult { Args = item };
                    AnalyzeScriptableObjectDelete(iv, null);
                    ctx.ReportDelegatedErrors(i, iv);
                    var path = GetStringArg(item, "assetPath");
                    ctx.AddItemPlan(i, path, iv.SemanticErrors.Count == 0, iv.SemanticErrors.Select(ExtractSemanticMessage).ToArray());
                    if (iv.SemanticErrors.Count == 0) deletes.Add(new Dictionary<string, object> { ["type"] = "ScriptableObject", ["path"] = path });
                }
                ctx.EmitPlan("Delete ScriptableObjects (batch)", delete: deletes);
            }
            else
            {
                AnalyzeScriptableObjectDelete(validation, plan);
            }
        }

        private static void AnalyzeScriptableObjectDelete(SkillRouter.ParameterValidationResult validation, IDictionary<string, object> plan)
        {
            var assetPath = GetStringArg(validation.Args, "assetPath");
            AddErrorFromValidation(validation, Validate.Required(assetPath, "assetPath"), "assetPath");
            if (!string.IsNullOrEmpty(assetPath))
            {
                if (Validate.SafePath(assetPath, "assetPath", isDelete: true) is object pathErr)
                    AddSemanticError(validation, "assetPath", ExtractError(pathErr));
                else if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath) == null)
                    AddSemanticError(validation, "assetPath", $"ScriptableObject not found: {assetPath}");
            }

            if (plan != null)
            {
                MarkSemantic(plan);
                SetPlanDetails(plan,
                    new List<object> { new Dictionary<string, object> { ["index"] = 1, ["action"] = "Delete ScriptableObject", ["target"] = assetPath } },
                    delete: new List<object> { new Dictionary<string, object> { ["type"] = "ScriptableObject", ["path"] = assetPath } });
            }
        }

        #endregion
    }
}

// Producer:Betsy
