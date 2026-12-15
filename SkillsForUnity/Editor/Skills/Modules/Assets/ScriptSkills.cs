using System;
using UnityEngine;
using UnityEditor;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated C# Script skill (<c>script</c>, v3.5.0): create, read, replace, append, list,
    /// info, rename, move, delete, and analyze (grep search or compile diagnostics).
    /// Preserves <see cref="AdvisoryRouter.SuggestDocsForScript"/> on create/replace/append and
    /// <see cref="GetCompilationFeedbackSnapshot"/> for <see cref="AsyncJobService"/>.
    /// </summary>
    public static partial class ScriptSkills
    {
        private const int DefaultDiagnosticLimit = 20;

        private static readonly string[] ValidActions =
        {
            "create", "read", "replace", "append", "list",
            "info", "rename", "move", "delete", "analyze"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("script",
            "Create, inspect, edit, refactor, delete, and analyze C# scripts via action (create, read, replace, append, list, info, rename, move, delete, analyze). Mutating actions return jobId and waitUrl (/jobs/<jobId>?wait=90) to await compilation and diagnostics. Before generating gameplay scripts, actively consider coupling, performance, and maintainability.",
            Category = SkillCategory.Script,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Analyze,
            Tags = new[] { "script", "csharp", "create", "read", "replace", "append", "rename", "move", "delete", "compile", "search" },
            Outputs = new[] { "path", "className", "namespaceName", "jobId", "waitUrl", "compileDeferredByPlayMode", "nextAction", "lines", "content", "replacements", "insertedAtLine", "insertionScope", "count", "scripts", "oldPath", "newName", "newPath", "deleted", "mode" },
            TracksWorkflow = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a C# script (supports items batch). content writes complete source verbatim (template/namespaceName ignored); without content, template fills MonoBehaviour (default), ScriptableObject, Editor, or EditorWindow. GET waitUrl (/jobs/<jobId>?wait=90) for compile diagnostics.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true, SupportsBatchItems = true, RiskLevel = "high",
            Params = new[] { "scriptName", "name", "folder", "template", "namespaceName", "namespace", "checkCompile", "diagnosticLimit", "content", "items" },
            Outputs = new[] { "path", "className", "namespaceName", "jobId", "waitUrl", "compileDeferredByPlayMode", "nextAction" })]
        [SkillAction("read",
            "Read the full UTF-8 contents and line count of a C# script file.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "scriptPath" },
            RequiredParams = new[] { "scriptPath" },
            RequiresInput = new[] { "scriptPath" },
            Outputs = new[] { "path", "lines", "content" })]
        [SkillAction("replace",
            "Find and replace text (literal or .NET regex) inside a C# script (supports items batch). Omitted replace deletes every match.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true, SupportsBatchItems = true, RiskLevel = "high",
            Params = new[] { "scriptPath", "find", "replace", "isRegex", "checkCompile", "diagnosticLimit", "items" },
            RequiredParams = new[] { "scriptPath", "find" },
            RequiresInput = new[] { "scriptPath" },
            Outputs = new[] { "path", "replacements", "jobId", "waitUrl", "compileDeferredByPlayMode", "nextAction" })]
        [SkillAction("append",
            "Insert/append C# code into a script with namespace-aware brace placement (supports items batch). Pass atLine for exact 0-based line insertion.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true, SupportsBatchItems = true, RiskLevel = "high",
            Params = new[] { "scriptPath", "content", "atLine", "checkCompile", "diagnosticLimit", "items" },
            RequiredParams = new[] { "scriptPath", "content" },
            RequiresInput = new[] { "scriptPath" },
            Outputs = new[] { "path", "jobId", "waitUrl", "insertedAtLine", "insertionScope", "compileDeferredByPlayMode", "nextAction" })]
        [SkillAction("list",
            "List C# MonoScript files in the project under folder, optionally filtered by substring.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "folder", "filter", "limit" },
            Outputs = new[] { "count", "scripts" })]
        [SkillAction("info",
            "Inspect a compiled MonoScript's class name, base class, namespace, public methods, and public fields.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "scriptPath" },
            RequiredParams = new[] { "scriptPath" },
            RequiresInput = new[] { "scriptPath" },
            Outputs = new[] { "path", "className", "baseClass", "publicMethods", "publicFields" })]
        [SkillAction("rename",
            "Rename a C# script file in place (file only, not the class declaration inside it).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true, RiskLevel = "high",
            Params = new[] { "scriptPath", "newName", "checkCompile", "diagnosticLimit" },
            RequiredParams = new[] { "scriptPath", "newName" },
            RequiresInput = new[] { "scriptPath" },
            Outputs = new[] { "path", "oldPath", "newName", "jobId", "waitUrl", "compileDeferredByPlayMode", "nextAction" })]
        [SkillAction("move",
            "Move a C# script to a destination folder (creating intermediate Unity folders as needed).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true, RiskLevel = "high",
            Params = new[] { "scriptPath", "newFolder", "checkCompile", "diagnosticLimit" },
            RequiredParams = new[] { "scriptPath", "newFolder" },
            RequiresInput = new[] { "scriptPath", "newFolder" },
            Outputs = new[] { "oldPath", "newPath", "jobId", "waitUrl", "compileDeferredByPlayMode", "nextAction" })]
        [SkillAction("delete",
            "Delete one or more C# script files to trash with workflow rollback snapshot (NeverInSemi; supports items batch).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, MayTriggerReload = true, SupportsBatchItems = true, RiskLevel = "high",
            Params = new[] { "scriptPath", "items" },
            RequiredParams = new[] { "scriptPath" },
            RequiresInput = new[] { "scriptPath" },
            Outputs = new[] { "deleted", "jobId", "waitUrl", "compileDeferredByPlayMode", "nextAction" })]
        [SkillAction("analyze",
            "Search for a substring/regex pattern across scripts (pass pattern, optional folder/isRegex/limit) OR get compile diagnostics for one script (pass scriptPath, optional limit).",
            Operation = SkillOperation.Query | SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "scriptPath", "pattern", "folder", "isRegex", "limit" },
            RequiresInput = new[] { "scriptPath|pattern" },
            Outputs = new[] { "mode", "pattern", "matchCount", "matches", "scriptPath", "isCompiling", "hasErrors", "errorCount", "errors" })]
        public static object ManageScript(
            [SkillParam("Action to perform: create, read, replace, append, list, info, rename, move, delete, or analyze.")]
            string action,
            [SkillParam("Project path to a .cs script (e.g. Assets/Scripts/Player.cs).")]
            string scriptPath = null,
            [SkillParam("File name without .cs and without path separators for create; template class gets the same name.")]
            string scriptName = null,
            [SkillParam("Alias of scriptName for create, used only when scriptName is omitted.")]
            string name = null,
            [SkillParam("Folder under Assets/ or Packages/ (default 'Assets/Scripts' on create, 'Assets' on list/analyze). Editor/EditorWindow templates switch default 'Assets/Scripts' to 'Assets/Editor'.")]
            string folder = null,
            [SkillParam("MonoBehaviour (default), ScriptableObject, Editor or EditorWindow (case/space-insensitive), or literal template text containing code ({CLASS}/{NAMESPACE} substituted). Ignored when content is given.")]
            string template = null,
            [SkillParam("Wraps the template class in this namespace; ignored when content is given.")]
            string namespaceName = null,
            [SkillParam("Complete C# source written verbatim on create (template/namespaceName ignored), or code snippet to insert on append.")]
            string content = null,
            [SkillParam("0-based line index to insert before on append; line count appends at end; -1 auto-places before the last closing brace (or last class brace inside a namespace).")]
            int atLine = -1,
            [SkillParam("Literal case-sensitive text (or .NET regex when isRegex=true) to search for on replace.")]
            string find = null,
            [SkillParam("Replacement text on replace (omitted/null deletes matches; with isRegex, $1/${name} substitutions apply).")]
            string replace = null,
            [SkillParam("Case-sensitive substring or .NET regex pattern to grep across scripts on analyze.")]
            string pattern = null,
            [SkillParam("Treat find (replace) or pattern (analyze) as a .NET regular expression.")]
            bool isRegex = false,
            [SkillParam("Substring path filter for list.")]
            string filter = null,
            [SkillParam("New file name without .cs for rename (renames the file only, not the class inside it).")]
            string newName = null,
            [SkillParam("Destination folder under Assets/ or Packages/ for move (created if missing).")]
            string newFolder = null,
            [SkillParam("Start async compile-check job after mutating a script (default true).")]
            bool checkCompile = true,
            [SkillParam("Max compile diagnostics attached to mutation jobs (default 20).")]
            int diagnosticLimit = DefaultDiagnosticLimit,
            [SkillParam("Max results returned (default 100 for list, 50 for analyze search, 20 for analyze compile feedback).")]
            int? limit = null,
            [SkillParam("JSON array of per-item objects for batch execution on create, replace, append, or delete.")]
            string items = null,
            [SkillParam("Legacy alias of namespaceName. namespaceName takes precedence if both are supplied.")]
            string @namespace = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return !string.IsNullOrEmpty(items)
                        ? CreateBatch(items)
                        : CreateSingle(scriptName, name, string.IsNullOrEmpty(folder) ? "Assets/Scripts" : folder,
                            template, namespaceName ?? @namespace, checkCompile, diagnosticLimit, content);
                case "read":
                    return ReadScript(scriptPath);
                case "replace":
                    return !string.IsNullOrEmpty(items)
                        ? ReplaceBatch(items, checkCompile, diagnosticLimit)
                        : ReplaceSingle(scriptPath, find, replace, isRegex, checkCompile, diagnosticLimit);
                case "append":
                    return !string.IsNullOrEmpty(items)
                        ? AppendBatch(items, checkCompile, diagnosticLimit)
                        : AppendSingle(scriptPath, content, atLine, checkCompile, diagnosticLimit);
                case "list":
                    return ListScripts(string.IsNullOrEmpty(folder) ? "Assets" : folder, filter, limit ?? 100);
                case "info":
                    return GetScriptInfo(scriptPath);
                case "rename":
                    return RenameScript(scriptPath, newName, checkCompile, diagnosticLimit);
                case "move":
                    return MoveScript(scriptPath, newFolder, checkCompile, diagnosticLimit);
                case "delete":
                    return !string.IsNullOrEmpty(items)
                        ? DeleteBatch(items)
                        : DeleteSingle(scriptPath);
                case "analyze":
                    return AnalyzeScripts(scriptPath, pattern, string.IsNullOrEmpty(folder) ? "Assets" : folder, isRegex, limit);
                default:
                    return new
                    {
                        error = $"Unknown script action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
        }

        #endregion

        #region Action: create

        private static object CreateSingle(
            string scriptName = null,
            string name = null,
            string folder = "Assets/Scripts",
            string template = null,
            string namespaceName = null,
            bool checkCompile = true,
            int diagnosticLimit = DefaultDiagnosticLimit,
            string content = null)
        {
            long compileRequestStartedUtcTicks = DateTime.UtcNow.Ticks;
            int compilationStartsBefore = CompilationResultService.CompilationStartCount;
            scriptName = scriptName ?? name;
            if (string.IsNullOrEmpty(scriptName))
                return new { error = "scriptName is required" };
            if (HasPathSeparators(scriptName))
                return new { error = "scriptName must not contain path separators" };

            bool fromTemplate = string.IsNullOrEmpty(content);
            // Rejected before any folder is created or file written: an unknown bare template name could never compile.
            if (fromTemplate && !TryResolveTemplate(template, namespaceName, out _, out var templateErr))
                return templateErr;

            if (fromTemplate && IsEditorOnlyTemplate(template) &&
                string.Equals(folder, "Assets/Scripts", StringComparison.OrdinalIgnoreCase))
            {
                folder = "Assets/Editor";
            }

            if (!string.IsNullOrEmpty(folder) && Validate.SafePath(folder, "folder") is object folderErr) return folderErr;

            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            var path = Path.Combine(folder, scriptName + ".cs");
            if (File.Exists(path))
                return new { error = $"Script already exists: {path}" };

            var warnings = new List<string>();
            string writtenSource;
            using (ScriptDomainRefreshDriver.BeginExplicitImport(path))
            {
                writtenSource = WriteNewScriptFile(path, scriptName, template, namespaceName, content, warnings);
                ScriptDomainRefreshDriver.ImportScript(path);
            }

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);

            var result = CreateScriptMutationResult(path, "script:create", checkCompile, diagnosticLimit, compileRequestStartedUtcTicks, compilationStartsBefore);
            result["className"] = scriptName;
            result["namespaceName"] = fromTemplate ? namespaceName : DeclaredNamespace(content);
            if (warnings.Count > 0)
                result["warnings"] = warnings;
            AttachSuggestedDocs(result, writtenSource);
            return result;
        }

        private static object CreateBatch(string items)
        {
            using (ScriptDomainRefreshDriver.BeginBatchMutation())
            {
                return BatchExecutor.Execute<BatchScriptCreateItem>(items, item =>
                {
                    var result = CreateSingle(
                        item.scriptName ?? item.name,
                        null,
                        item.folder ?? "Assets/Scripts",
                        item.template,
                        item.namespaceName ?? item.@namespace,
                        item.checkCompile ?? true,
                        item.diagnosticLimit ?? DefaultDiagnosticLimit,
                        content: item.content);
                    if (!SkillResultHelper.TryGetError(result, out _))
                        return result;

                    var failed = new JObject { ["target"] = item.scriptName ?? item.name, ["success"] = false };
                    foreach (var property in JObject.FromObject(result, JsonSerializer.Create(SkillsCommon.JsonSettings)).Properties())
                        failed[property.Name] = property.Value;
                    return failed;
                }, item => item.scriptName ?? item.name);
            }
        }

        private class BatchScriptCreateItem
        {
            public string scriptName { get; set; }
            public string name { get; set; }
            public string folder { get; set; }
            public string template { get; set; }
            public string namespaceName { get; set; }
            public string @namespace { get; set; }
            public string content { get; set; }
            public bool? checkCompile { get; set; }
            public int? diagnosticLimit { get; set; }
        }

        #endregion

        #region Action: read, delete, list, info, rename, move, analyze

        private static object ReadScript(string scriptPath)
        {
            if (Validate.Required(scriptPath, "scriptPath") is object reqErr) return reqErr;
            if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr) return pathErr;
            if (!File.Exists(scriptPath))
                return new { error = $"Script not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var content = File.ReadAllText(scriptPath, Encoding.UTF8);
            return new { success = true, path = NormalizePath(scriptPath), lines = content.Split('\n').Length, content };
        }

        private static object DeleteSingle(string scriptPath)
        {
            long compileRequestStartedUtcTicks = DateTime.UtcNow.Ticks;
            int compilationStartsBefore = CompilationResultService.CompilationStartCount;
            if (Validate.Required(scriptPath, "scriptPath") is object reqErr) return reqErr;
            if (Validate.SafePath(scriptPath, "scriptPath", isDelete: true) is object pathErr) return pathErr;
            if (!File.Exists(scriptPath))
                return new { error = $"Script not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            using (ScriptDomainRefreshDriver.BeginExplicitImport(scriptPath))
            {
                if (!WorkflowManager.DeleteAssetToTrash(scriptPath))
                    return new { error = $"Failed to delete script: {scriptPath}" };
                ScriptDomainRefreshDriver.RefreshAssets();
                ScriptDomainRefreshDriver.RequestCompilationIfNeeded(compilationStartsBefore,
                    scriptChanges: ServerAvailabilityHelper.AffectsScriptDomain(scriptPath));
            }

            var job = AsyncJobService.StartScriptMutationJob("script:delete", NormalizePath(scriptPath), checkCompile: false, diagnosticLimit: DefaultDiagnosticLimit, supportsDiagnostics: false, requestStartedUtcTicks: compileRequestStartedUtcTicks, compilationStartsBefore: compilationStartsBefore);
            EditorBackgroundKeepAlive.PulseMainThread();
            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["status"] = "accepted",
                ["deleted"] = NormalizePath(scriptPath),
                ["jobId"] = job.jobId,
                ["waitUrl"] = AsyncJobService.BuildWaitUrl(job.jobId)
            };
            if (ScriptDomainRefreshDriver.TryGetCompileDeferralNotice(out string nextAction, NormalizePath(scriptPath)))
            {
                result["compileDeferredByPlayMode"] = true;
                result["nextAction"] = nextAction;
            }
            ServerAvailabilityHelper.AttachTransientUnavailableNotice(
                result,
                $"Script asset deleted: {NormalizePath(scriptPath)}. Unity may briefly reload the script domain.",
                alwaysInclude: true);
            return result;
        }

        private static object DeleteBatch(string items)
        {
            using (ScriptDomainRefreshDriver.BeginBatchMutation())
                return BatchExecutor.Execute<BatchScriptDeleteItem>(items, item => DeleteSingle(item.scriptPath),
                    item => item.scriptPath);
        }

        private class BatchScriptDeleteItem
        {
            public string scriptPath { get; set; }
        }

        private static object ListScripts(string folder, string filter, int limit)
        {
            if (limit < 1)
                return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };
            if (!string.IsNullOrEmpty(folder) && Validate.SafePath(folder, "folder") is object folderErr) return folderErr;

            var guids = AssetDatabase.FindAssets("t:MonoScript", new[] { folder });
            var scripts = guids
                .Select(g => AssetDatabase.GUIDToAssetPath(g))
                .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .Where(p => string.IsNullOrEmpty(filter) || p.Contains(filter))
                .Take(limit)
                .Select(p => new { path = p, name = Path.GetFileNameWithoutExtension(p) })
                .ToArray();

            return new { success = true, count = scripts.Length, scripts };
        }

        private static object GetScriptInfo(string scriptPath)
        {
            if (Validate.Required(scriptPath, "scriptPath") is object reqErr) return reqErr;
            var monoScript = AssetDatabase.LoadAssetAtPath<MonoScript>(scriptPath);
            if (monoScript == null)
                return new { error = $"MonoScript not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var type = monoScript.GetClass();
            if (type == null)
                return new { success = true, path = NormalizePath(scriptPath), className = "(unknown)", note = "Class not yet compiled or abstract" };

            var methods = type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                .Select(m => m.Name)
                .ToArray();
            var fields = type.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
                .Select(f => new { name = f.Name, type = f.FieldType.Name })
                .ToArray();

            return new
            {
                success = true,
                path = NormalizePath(scriptPath),
                className = type.Name,
                baseClass = type.BaseType?.Name,
                namespaceName = type.Namespace,
                isMonoBehaviour = typeof(MonoBehaviour).IsAssignableFrom(type),
                publicMethods = methods,
                publicFields = fields
            };
        }

        private static object RenameScript(string scriptPath, string newName, bool checkCompile, int diagnosticLimit)
        {
            long compileRequestStartedUtcTicks = DateTime.UtcNow.Ticks;
            int compilationStartsBefore = CompilationResultService.CompilationStartCount;
            if (Validate.Required(scriptPath, "scriptPath") is object reqErr) return reqErr;
            if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr) return pathErr;
            if (!File.Exists(scriptPath))
                return new { error = $"Script not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            if (Validate.Required(newName, "newName") is object newNameErr) return newNameErr;
            if (HasPathSeparators(newName))
                return new { error = "newName must not contain path separators" };

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(scriptPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            var renamedPath = Path.Combine(Path.GetDirectoryName(scriptPath) ?? "", newName + ".cs");
            using (ScriptDomainRefreshDriver.BeginExplicitImport(scriptPath, renamedPath))
            {
                var renameResult = AssetDatabase.RenameAsset(scriptPath, newName);
                if (!string.IsNullOrEmpty(renameResult)) return new { error = renameResult };
                ScriptDomainRefreshDriver.RefreshAssets();
                ScriptDomainRefreshDriver.RequestCompilationIfNeeded(compilationStartsBefore,
                    scriptChanges: ServerAvailabilityHelper.AffectsScriptDomain(scriptPath) || ServerAvailabilityHelper.AffectsScriptDomain(renamedPath));
            }

            var result = CreateScriptMutationResult(renamedPath, "script:rename", checkCompile, diagnosticLimit, compileRequestStartedUtcTicks, compilationStartsBefore);
            result["oldPath"] = NormalizePath(scriptPath);
            result["newName"] = newName;
            return result;
        }

        private static object MoveScript(string scriptPath, string newFolder, bool checkCompile, int diagnosticLimit)
        {
            long compileRequestStartedUtcTicks = DateTime.UtcNow.Ticks;
            int compilationStartsBefore = CompilationResultService.CompilationStartCount;
            if (Validate.Required(scriptPath, "scriptPath") is object reqErr) return reqErr;
            if (Validate.Required(newFolder, "newFolder") is object folderReq) return folderReq;
            if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr) return pathErr;
            if (!File.Exists(scriptPath))
                return new { error = $"Script not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            if (Validate.SafePath(newFolder, "newFolder") is object folderErr) return folderErr;

            var fileName = Path.GetFileName(scriptPath);
            var newPath = Path.Combine(newFolder, fileName);
            // EnsureAssetFolderExists registers intermediate folders via AssetDatabase.CreateFolder.
            RenderPipelineSkillsCommon.EnsureAssetFolderExists(newPath);
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(scriptPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            using (ScriptDomainRefreshDriver.BeginExplicitImport(scriptPath, newPath))
            {
                var moveResult = AssetDatabase.MoveAsset(scriptPath, newPath);
                if (!string.IsNullOrEmpty(moveResult)) return new { error = moveResult };
                ScriptDomainRefreshDriver.RefreshAssets();
                ScriptDomainRefreshDriver.RequestCompilationIfNeeded(compilationStartsBefore,
                    scriptChanges: ServerAvailabilityHelper.AffectsScriptDomain(scriptPath) || ServerAvailabilityHelper.AffectsScriptDomain(newPath));
            }

            var result = CreateScriptMutationResult(newPath, "script:move", checkCompile, diagnosticLimit, compileRequestStartedUtcTicks, compilationStartsBefore);
            result["oldPath"] = NormalizePath(scriptPath);
            result["newPath"] = NormalizePath(newPath);
            return result;
        }

        private static object AnalyzeScripts(string scriptPath, string pattern, string folder, bool isRegex, int? limit)
        {
            if (!string.IsNullOrEmpty(pattern))
            {
                if (!string.IsNullOrEmpty(folder) && Validate.SafePath(folder, "folder") is object folderErr) return folderErr;
                int searchLimit = limit ?? 50;
                if (searchLimit < 1)
                    return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };

                if (!string.IsNullOrEmpty(scriptPath))
                {
                    if (Validate.SafePath(scriptPath, "scriptPath") is object spErr) return spErr;
                    if (!File.Exists(scriptPath))
                        return new { error = $"Script not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
                    return SearchPatternInFiles(new[] { scriptPath }, pattern, isRegex, searchLimit);
                }

                if (!Directory.Exists(folder))
                    return new { error = $"Directory not found: {folder}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

                var files = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories);
                return SearchPatternInFiles(files, pattern, isRegex, searchLimit);
            }

            if (!string.IsNullOrEmpty(scriptPath))
            {
                if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr) return pathErr;
                if (!File.Exists(scriptPath))
                    return new { error = $"Script not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
                var snapshot = GetCompilationFeedbackSnapshot(scriptPath, limit ?? DefaultDiagnosticLimit);
                snapshot["mode"] = "compile_feedback";
                return snapshot;
            }

            return new
            {
                error = "Provide 'pattern' to search scripts or 'scriptPath' to read compile feedback.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry
            };
        }

        private static object SearchPatternInFiles(IEnumerable<string> files, string pattern, bool isRegex, int limit)
        {
            var results = new List<object>();
            foreach (var file in files)
            {
                if (results.Count >= limit) break;

                var lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    bool match = isRegex
                        ? Regex.IsMatch(lines[i], pattern, RegexOptions.None, TimeSpan.FromSeconds(1))
                        : lines[i].Contains(pattern);

                    if (!match) continue;

                    results.Add(new
                    {
                        file = NormalizePath(file),
                        line = i + 1,
                        content = lines[i].Trim()
                    });

                    if (results.Count >= limit) break;
                }
            }

            return new { success = true, mode = "search", pattern, matchCount = results.Count, matches = results };
        }

        #endregion

        #region Action: append & replace

        private static object AppendSingle(string scriptPath, string content, int atLine = -1, bool checkCompile = true, int diagnosticLimit = DefaultDiagnosticLimit)
        {
            long compileRequestStartedUtcTicks = DateTime.UtcNow.Ticks;
            int compilationStartsBefore = CompilationResultService.CompilationStartCount;
            if (Validate.Required(scriptPath, "scriptPath") is object reqErr) return reqErr;
            if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr) return pathErr;
            if (!File.Exists(scriptPath))
                return new { error = $"Script not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(scriptPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            var lines = File.ReadAllLines(scriptPath).ToList();
            var placement = PlanAppend(lines, content, atLine);
            lines.Insert(placement.Index, content);

            using (ScriptDomainRefreshDriver.BeginExplicitImport(scriptPath))
            {
                File.WriteAllLines(scriptPath, lines, SkillsCommon.Utf8NoBom);
                ScriptDomainRefreshDriver.ImportScript(scriptPath);
            }
            var result = CreateScriptMutationResult(scriptPath, "script:append", checkCompile, diagnosticLimit, compileRequestStartedUtcTicks, compilationStartsBefore);
            result["insertedAtLine"] = placement.Index;
            result["insertionScope"] = placement.Scope;
            if (placement.Warning != null)
                result["warnings"] = new List<string> { placement.Warning };
            AttachSuggestedDocs(result, string.Join("\n", lines));
            return result;
        }

        private static object AppendBatch(string items, bool defaultCheckCompile, int defaultDiagnosticLimit)
        {
            using (ScriptDomainRefreshDriver.BeginBatchMutation())
                return BatchExecutor.Execute<BatchScriptAppendItem>(items, item =>
                    AppendSingle(item.scriptPath, item.content, item.atLine ?? -1, item.checkCompile ?? defaultCheckCompile, item.diagnosticLimit ?? defaultDiagnosticLimit),
                    item => item.scriptPath);
        }

        private class BatchScriptAppendItem
        {
            public string scriptPath { get; set; }
            public string content { get; set; }
            public int? atLine { get; set; }
            public bool? checkCompile { get; set; }
            public int? diagnosticLimit { get; set; }
        }

        internal static object ReplaceSingle(string scriptPath, string find, string replace, bool isRegex = false, bool checkCompile = true, int diagnosticLimit = DefaultDiagnosticLimit)
        {
            long compileRequestStartedUtcTicks = DateTime.UtcNow.Ticks;
            int compilationStartsBefore = CompilationResultService.CompilationStartCount;
            if (Validate.Required(scriptPath, "scriptPath") is object reqErr) return reqErr;
            if (Validate.SafePath(scriptPath, "scriptPath") is object pathErr) return pathErr;
            if (Validate.Required(find, "find") is object findErr) return findErr;
            // Omitted replace deletes every match; normalize null to "" so Regex.Replace doesn't throw.
            replace = replace ?? "";
            if (!File.Exists(scriptPath))
                return new { error = $"Script not found: {scriptPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var content = File.ReadAllText(scriptPath, Encoding.UTF8);
            string newContent = isRegex
                ? Regex.Replace(content, find, replace, RegexOptions.None, TimeSpan.FromSeconds(2))
                : content.Replace(find, replace);
            int changes = isRegex
                ? Regex.Matches(content, find, RegexOptions.None, TimeSpan.FromSeconds(2)).Count
                : (content.Length - content.Replace(find, "").Length) / (find.Length > 0 ? find.Length : 1);

            if (string.Equals(content, newContent, StringComparison.Ordinal))
                return new { success = true, path = NormalizePath(scriptPath), replacements = changes, message = "The replacement left the script unchanged." };

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(scriptPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            using (ScriptDomainRefreshDriver.BeginExplicitImport(scriptPath))
            {
                File.WriteAllText(scriptPath, newContent, SkillsCommon.Utf8NoBom);
                ScriptDomainRefreshDriver.ImportScript(scriptPath);
            }

            var result = CreateScriptMutationResult(scriptPath, "script:replace", checkCompile, diagnosticLimit, compileRequestStartedUtcTicks, compilationStartsBefore);
            result["replacements"] = changes;
            AttachSuggestedDocs(result, newContent);
            return result;
        }

        private static object ReplaceBatch(string items, bool defaultCheckCompile, int defaultDiagnosticLimit)
        {
            using (ScriptDomainRefreshDriver.BeginBatchMutation())
                return BatchExecutor.Execute<BatchScriptReplaceItem>(items, item =>
                    ReplaceSingle(item.scriptPath, item.find, item.replace, item.isRegex ?? false, item.checkCompile ?? defaultCheckCompile, item.diagnosticLimit ?? defaultDiagnosticLimit),
                    item => item.scriptPath);
        }

        private class BatchScriptReplaceItem
        {
            public string scriptPath { get; set; }
            public string find { get; set; }
            public string replace { get; set; }
            public bool? isRegex { get; set; }
            public bool? checkCompile { get; set; }
            public int? diagnosticLimit { get; set; }
        }

        #endregion
    }
}

// Producer:Betsy
