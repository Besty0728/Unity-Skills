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
    public static partial class ScriptSkills
    {
        #region Preserved Internal Helpers (Tested Directly & Called by AsyncJobService / Planners)

        /// <summary>
        /// Writes a new script file (UTF-8, no BOM) and returns the source written: content verbatim when given,
        /// otherwise the filled template. Warnings about verbatim content are added to warnings.
        /// </summary>
        internal static string WriteNewScriptFile(string path, string scriptName, string template, string namespaceName,
            string content, List<string> warnings)
        {
            string source;
            if (string.IsNullOrEmpty(content))
            {
                if (!TryResolveTemplate(template, namespaceName, out var templateSource, out var templateErr))
                    throw new ArgumentException(SkillResultHelper.TryGetError(templateErr, out var message) ? message : "Unknown template");
                source = templateSource
                    .Replace("{CLASS}", scriptName)
                    .Replace("{NAMESPACE}", string.IsNullOrEmpty(namespaceName) ? "DefaultNamespace" : namespaceName);
            }
            else
            {
                source = content;
                warnings?.AddRange(CheckVerbatimContent(content, scriptName, template, namespaceName));
            }

            File.WriteAllText(path, source, SkillsCommon.Utf8NoBom);
            return source;
        }

        internal static List<string> CheckVerbatimContent(string content, string scriptName, string template, string namespaceName)
        {
            var warnings = new List<string>();
            if (!string.IsNullOrEmpty(template) || !string.IsNullOrEmpty(namespaceName))
                warnings.Add("content was written verbatim, so template and namespaceName were ignored.");
            if (!DeclaresTypeNamed(content, scriptName))
                warnings.Add($"content declares no type named '{scriptName}'. Unity attaches a MonoBehaviour or ScriptableObject only when its class name equals the file name ({scriptName}.cs); rename the class or the file (script action='rename') if this one is meant to be one.");
            return warnings;
        }

        internal static bool DeclaresTypeNamed(string source, string typeName)
        {
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(typeName))
                return false;
            return Regex.IsMatch(source, @"\b(?:class|struct|interface|enum|record)\s+" + Regex.Escape(typeName) + @"\b",
                RegexOptions.None, TimeSpan.FromSeconds(1));
        }

        private static string DeclaredNamespace(string source)
        {
            var match = Regex.Match(source ?? string.Empty, @"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline, TimeSpan.FromSeconds(1));
            return match.Success ? match.Groups[1].Value : null;
        }

        internal readonly struct AppendPlacement
        {
            public readonly int Index;
            public readonly string Scope;
            public readonly string Warning;

            public AppendPlacement(int index, string scope, string warning = null)
            {
                Index = index;
                Scope = scope;
                Warning = warning;
            }
        }

        internal static AppendPlacement PlanAppend(IReadOnlyList<string> lines, string content, int atLine)
        {
            if (atLine >= 0 && atLine < lines.Count)
                return new AppendPlacement(atLine, "atLine");
            if (atLine == lines.Count)
                return new AppendPlacement(lines.Count, "endOfFile");

            int lastBrace = -1;
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                if ((lines[i] ?? string.Empty).Trim() == "}")
                {
                    lastBrace = i;
                    break;
                }
            }
            if (lastBrace <= 0)
                return new AppendPlacement(lines.Count, "endOfFile");

            var blocks = ScanBraceBlocks(lines);
            var closing = blocks?.FirstOrDefault(b => b.CloseLine == lastBrace);
            if (closing == null)
                return new AppendPlacement(lastBrace, "legacy", "Could not read the brace structure; inserted before the last '}' line as before.");

            bool namespaceLevelContent = IsNamespaceLevelDeclaration(content);
            if (closing.Namespace != null)
            {
                if (namespaceLevelContent)
                    return new AppendPlacement(lastBrace, "namespace:" + closing.Namespace);

                var type = LastTypeBody(closing, blocks, lines);
                if (type != null)
                    return new AppendPlacement(type.CloseLine, "type:" + type.TypeName,
                        $"Inserted into '{type.TypeName}' instead of namespace '{closing.Namespace}': a member cannot be declared directly in a namespace. Pass atLine to choose the line.");

                return new AppendPlacement(lastBrace, "namespace:" + closing.Namespace,
                    $"No class body was found in namespace '{closing.Namespace}', so the content went directly into the namespace, where only types can be declared. Pass atLine to choose the line.");
            }

            if (closing.TypeName != null)
                return new AppendPlacement(lastBrace, "type:" + closing.TypeName,
                    namespaceLevelContent ? $"content declares a type; it was nested inside '{closing.TypeName}'. Use atLine to place it elsewhere." : null);

            return new AppendPlacement(lastBrace, "block");
        }

        private static readonly Regex TypeHeaderRegex = new Regex(
            @"^(?:\[[^\]]*\]\s*)*(?:(?:public|internal|private|protected|static|sealed|abstract|partial|readonly|unsafe|new|ref|file)\s+)*(?<kind>record\s+struct|record\s+class|record|class|struct|interface|enum|delegate)\b\s*(?<name>@?[A-Za-z_]\w*)?",
            RegexOptions.Compiled);

        private static readonly Regex NamespaceHeaderRegex = new Regex(@"^namespace\s+(?<name>[\w.@]+)\s*$", RegexOptions.Compiled);

        private static readonly Regex UsingDirectiveRegex = new Regex(@"^(?:global\s+)?using\s+(?:static\s+)?[\w.@]+\s*(?:=\s*[^;(]+)?;", RegexOptions.Compiled);

        internal static bool IsNamespaceLevelDeclaration(string content)
        {
            foreach (var raw in (content ?? string.Empty).Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("/*") || line.StartsWith("*") ||
                    line.StartsWith("#") || (line.StartsWith("[") && line.EndsWith("]")))
                    continue;
                return TypeHeaderRegex.IsMatch(line) || line.StartsWith("namespace ") || UsingDirectiveRegex.IsMatch(line);
            }
            return false;
        }

        private sealed class BraceBlock
        {
            public int OpenLine;
            public int CloseLine;
            public int CloseColumn;
            public BraceBlock Parent;
            public string Namespace;
            public string TypeName;
            public bool HoldsMembers;
        }

        private static BraceBlock LastTypeBody(BraceBlock ns, List<BraceBlock> blocks, IReadOnlyList<string> lines)
        {
            var children = blocks.Where(b => b.Parent == ns).OrderBy(b => b.CloseLine).ToList();
            var type = children.LastOrDefault(b => b.HoldsMembers && b.OpenLine < b.CloseLine &&
                                                   lines[b.CloseLine].Length - lines[b.CloseLine].TrimStart().Length == b.CloseColumn);
            if (type != null)
                return type;
            var nested = children.LastOrDefault(b => b.Namespace != null);
            return nested != null ? LastTypeBody(nested, blocks, lines) : null;
        }

        private static List<BraceBlock> ScanBraceBlocks(IReadOnlyList<string> lines)
        {
            var blocks = new List<BraceBlock>();
            var open = new Stack<BraceBlock>();
            var header = new StringBuilder();
            var holes = new Stack<(int depth, bool verbatim)>();
            var mode = LexMode.Code;

            for (int lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                var line = lines[lineIndex] ?? string.Empty;
                if (mode == LexMode.Code && holes.Count == 0 && line.TrimStart().StartsWith("#"))
                    continue;

                int i = 0;
                while (i < line.Length)
                {
                    char c = line[i];
                    char next = i + 1 < line.Length ? line[i + 1] : '\0';
                    switch (mode)
                    {
                        case LexMode.BlockComment:
                            if (c == '*' && next == '/') { mode = LexMode.Code; i += 2; }
                            else i++;
                            continue;

                        case LexMode.String:
                        case LexMode.InterpolatedString:
                            if (c == '\\') { i += 2; continue; }
                            if (c == '"') { mode = LexMode.Code; i++; continue; }
                            if (mode == LexMode.InterpolatedString && c == '{')
                            {
                                if (next == '{') { i += 2; continue; }
                                holes.Push((0, false));
                                mode = LexMode.Code;
                            }
                            i++;
                            continue;

                        case LexMode.VerbatimString:
                        case LexMode.InterpolatedVerbatimString:
                            if (c == '"')
                            {
                                if (next == '"') { i += 2; continue; }
                                mode = LexMode.Code;
                                i++;
                                continue;
                            }
                            if (mode == LexMode.InterpolatedVerbatimString && c == '{')
                            {
                                if (next == '{') { i += 2; continue; }
                                holes.Push((0, true));
                                mode = LexMode.Code;
                            }
                            i++;
                            continue;
                    }

                    if (c == '/' && next == '/')
                        break;
                    if (c == '/' && next == '*') { mode = LexMode.BlockComment; i += 2; continue; }
                    if (c == '"') { mode = LexMode.String; i++; continue; }
                    if (c == '@' && next == '"') { mode = LexMode.VerbatimString; i += 2; continue; }
                    if (c == '$' && next == '"') { mode = LexMode.InterpolatedString; i += 2; continue; }
                    if ((c == '$' && next == '@' || c == '@' && next == '$') && i + 2 < line.Length && line[i + 2] == '"')
                    {
                        mode = LexMode.InterpolatedVerbatimString;
                        i += 3;
                        continue;
                    }
                    if (c == '\'')
                    {
                        int j = i + 1;
                        while (j < line.Length && line[j] != '\'')
                            j += line[j] == '\\' ? 2 : 1;
                        if (j >= line.Length)
                            return null;
                        i = j + 1;
                        continue;
                    }

                    if (holes.Count > 0)
                    {
                        var hole = holes.Pop();
                        if (c == '{') holes.Push((hole.depth + 1, hole.verbatim));
                        else if (c == '}' && hole.depth > 0) holes.Push((hole.depth - 1, hole.verbatim));
                        else if (c == '}') mode = hole.verbatim ? LexMode.InterpolatedVerbatimString : LexMode.InterpolatedString;
                        else holes.Push(hole);
                        i++;
                        continue;
                    }

                    if (c == '{')
                    {
                        var block = new BraceBlock { OpenLine = lineIndex, Parent = open.Count > 0 ? open.Peek() : null };
                        DescribeBlockHeader(block, Regex.Replace(header.ToString(), @"\s+", " ").Trim());
                        open.Push(block);
                        header.Clear();
                    }
                    else if (c == '}')
                    {
                        if (open.Count == 0)
                            return null;
                        var block = open.Pop();
                        block.CloseLine = lineIndex;
                        block.CloseColumn = i;
                        blocks.Add(block);
                        header.Clear();
                    }
                    else if (c == ';')
                    {
                        header.Clear();
                    }
                    else
                    {
                        header.Append(c);
                    }
                    i++;
                }

                if (mode == LexMode.String || mode == LexMode.InterpolatedString)
                    return null;
                header.Append(' ');
            }

            return open.Count == 0 && holes.Count == 0 && mode == LexMode.Code ? blocks : null;
        }

        private enum LexMode { Code, BlockComment, String, InterpolatedString, VerbatimString, InterpolatedVerbatimString }

        private static void DescribeBlockHeader(BraceBlock block, string header)
        {
            var ns = NamespaceHeaderRegex.Match(header);
            if (ns.Success)
            {
                block.Namespace = ns.Groups["name"].Value;
                return;
            }

            var type = TypeHeaderRegex.Match(header);
            if (!type.Success || !type.Groups["name"].Success)
                return;
            block.TypeName = type.Groups["name"].Value;
            var kind = type.Groups["kind"].Value;
            block.HoldsMembers = kind.StartsWith("class") || kind.StartsWith("struct") || kind.StartsWith("record");
        }

        private static Dictionary<string, object> CreateScriptMutationResult(string scriptPath, string operation, bool checkCompile, int diagnosticLimit, long requestStartedUtcTicks, int compilationStartsBefore)
        {
            EditorBackgroundKeepAlive.PulseMainThread();
            var normalizedPath = NormalizePath(scriptPath);
            var job = AsyncJobService.StartScriptMutationJob(operation, normalizedPath, checkCompile, diagnosticLimit,
                requestStartedUtcTicks: requestStartedUtcTicks, compilationStartsBefore: compilationStartsBefore);
            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["status"] = "accepted",
                ["path"] = normalizedPath,
                ["jobId"] = job.jobId,
                ["waitUrl"] = AsyncJobService.BuildWaitUrl(job.jobId)
            };
            if (ScriptDomainRefreshDriver.TryGetCompileDeferralNotice(out string nextAction, normalizedPath))
            {
                result["compileDeferredByPlayMode"] = true;
                result["nextAction"] = nextAction;
            }

            ServerAvailabilityHelper.AttachTransientUnavailableNotice(
                result,
                $"Script asset changed: {normalizedPath}. Unity may briefly reload the script domain.",
                alwaysInclude: true);

            return result;
        }

        internal static Dictionary<string, object> GetCompilationFeedbackSnapshot(string scriptPath, int limit)
        {
            string normalizedPath = NormalizePath(scriptPath);
            string fileName = Path.GetFileName(normalizedPath);
            string className = Path.GetFileNameWithoutExtension(normalizedPath);
            bool isCompiling = EditorApplication.isCompiling || EditorApplication.isUpdating;

            var diagnostics = FindRelevantCompileErrors(normalizedPath, fileName, className, limit)
                .Select(log => new
                {
                    type = log.type,
                    message = log.message,
                    file = NormalizePath(log.file),
                    line = log.line
                })
                .ToArray();

            var snapshot = new Dictionary<string, object>
            {
                ["scriptPath"] = normalizedPath,
                ["isCompiling"] = isCompiling,
                ["hasErrors"] = diagnostics.Length > 0,
                ["errorCount"] = diagnostics.Length,
                ["errors"] = diagnostics,
                ["nextAction"] = isCompiling
                    ? "Unity is still compiling. Call script (action='analyze') again after compilation finishes."
                    : diagnostics.Length > 0
                        ? "Fix the script based on the reported errors, then call script (action='analyze') again."
                        : "No compile errors were found for this script."
            };
            if (diagnostics.Length > 0)
            {
                var suggested = AdvisoryRouter.SuggestDocsForConsoleErrors(diagnostics.Select(d => d.message));
                if (suggested != null && suggested.Count > 0)
                    snapshot["suggestedDocs"] = suggested;
            }
            return snapshot;
        }

        internal static void AttachSuggestedDocs(IDictionary<string, object> result, string source)
        {
            if (result == null || string.IsNullOrWhiteSpace(source))
                return;

            var suggested = AdvisoryRouter.SuggestDocsForScript(source);
            if (suggested != null && suggested.Count > 0)
                result["suggestedDocs"] = suggested;
        }

        private static IEnumerable<DebugSkills.LogEntryInfo> FindRelevantCompileErrors(string normalizedPath, string fileName, string className, int limit)
        {
            int searchLimit = Mathf.Max(Mathf.Max(limit, DefaultDiagnosticLimit), 1) * 5;
            var logs = DebugSkills.ReadLogEntries(DebugSkills.ErrorModeMask, null, searchLimit);
            return logs
                .Where(log => IsRelevantCompileError(log, normalizedPath, fileName, className))
                .Take(Mathf.Max(limit, 1));
        }

        private static bool IsRelevantCompileError(DebugSkills.LogEntryInfo log, string normalizedPath, string fileName, string className)
        {
            if (log == null) return false;

            string logFile = NormalizePath(log.file);
            if (!string.IsNullOrEmpty(logFile))
            {
                if (logFile.EndsWith(normalizedPath, StringComparison.OrdinalIgnoreCase) ||
                    logFile.EndsWith("/" + fileName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(logFile), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            string message = log.message ?? "";
            return message.IndexOf(fileName, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   (!string.IsNullOrEmpty(className) && message.IndexOf(className, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool HasPathSeparators(string value)
        {
            return value.Contains("/") || value.Contains("\\") || value.Contains("..");
        }

        internal static readonly string[] TemplateNames = { "MonoBehaviour", "ScriptableObject", "Editor", "EditorWindow" };

        private static readonly Regex BareTemplateNameRegex = new Regex(@"^[\p{L}_][\p{L}\p{Nd}_ \t.\-]*\z", RegexOptions.Compiled);

        internal static bool TryResolveTemplate(string template, string namespaceName, out string source, out object error)
        {
            error = null;
            var canonical = CanonicalTemplateName(template);
            if (canonical != null)
            {
                source = TemplateSource(canonical, namespaceName);
                return true;
            }

            var trimmed = template.Trim();
            if (BareTemplateNameRegex.IsMatch(trimmed))
            {
                source = null;
                var closest = SkillsCommon.ClosestMatch(trimmed.Replace(" ", string.Empty), TemplateNames);
                var fixes = new List<object>();
                if (closest != null)
                    fixes.Add(new { action = "fix_param", args = new { template = closest }, reason = "Closest known template." });
                fixes.Add(new { action = "fix_param", args = new { content = "<complete C# source>" }, reason = "Plain C# classes, interfaces, NetworkBehaviour etc. go in content." });
                error = new
                {
                    error = $"Invalid value '{template}' for parameter 'template': not a known template. Valid values: {string.Join(", ", TemplateNames)}. Custom source goes in content (verbatim) or in template as text containing code.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    parameter = "template",
                    validValues = TemplateNames,
                    suggestedFixes = fixes.ToArray()
                };
                return false;
            }

            source = template;
            return true;
        }

        private static string CanonicalTemplateName(string template)
        {
            if (string.IsNullOrWhiteSpace(template))
                return "MonoBehaviour";
            var compact = template.Replace(" ", string.Empty);
            return TemplateNames.FirstOrDefault(known => string.Equals(known, compact, StringComparison.OrdinalIgnoreCase));
        }

        private static string TemplateSource(string canonicalName, string namespaceName)
        {
            switch (canonicalName)
            {
                case "ScriptableObject":
                    return WrapInNamespace(namespaceName, @"using UnityEngine;

[CreateAssetMenu(fileName = ""{CLASS}"", menuName = ""Game/{CLASS}"")]
public class {CLASS} : ScriptableObject
{
}
");
                case "Editor":
                    return WrapInNamespace(namespaceName, @"using UnityEditor;

public class {CLASS} : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
    }
}
");
                case "EditorWindow":
                    return WrapInNamespace(namespaceName, @"using UnityEditor;

public class {CLASS} : EditorWindow
{
    [MenuItem(""Window/{CLASS}"")]
    public static void ShowWindow()
    {
        GetWindow<{CLASS}>(""{CLASS}"");
    }
}
");
                default:
                    return WrapInNamespace(namespaceName, @"using UnityEngine;

public class {CLASS} : MonoBehaviour
{
}
");
            }
        }

        internal static bool IsEditorOnlyTemplate(string template)
        {
            var canonical = CanonicalTemplateName(template);
            return canonical == "Editor" || canonical == "EditorWindow";
        }

        private static string WrapInNamespace(string namespaceName, string content)
        {
            if (string.IsNullOrEmpty(namespaceName))
                return content;

            return $@"namespace {{NAMESPACE}}
{{
{IndentContent(content, 1)}
}}";
        }

        private static string IndentContent(string content, int level)
        {
            string indent = new string(' ', level * 4);
            var normalized = content.Replace("\r\n", "\n").TrimEnd('\n');
            return string.Join("\n", normalized.Split('\n').Select(line =>
                string.IsNullOrEmpty(line) ? string.Empty : indent + line)) + "\n";
        }

        private static string NormalizePath(string path)
        {
            return string.IsNullOrEmpty(path) ? path : path.Replace("\\", "/");
        }

        #endregion
    }
}

// Producer:Betsy
