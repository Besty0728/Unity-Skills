using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.PackageManager;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class SkillDocumentationConsistencyTests
    {
        private static readonly Regex SkillHeadingRegex =
            new Regex(@"^###\s+`?(?<name>[a-z][a-z0-9_]*(?::[a-z][a-z0-9_]*)?)`?\s*$", RegexOptions.Compiled);

        private static readonly Regex ActionSubHeadingRegex =
            new Regex(@"^####\s+`?(?:(?<skill>[a-z][a-z0-9_]*):)?(?<action>[a-z][a-z0-9_]*)`?\s*$", RegexOptions.Compiled);

        /// <summary>
        /// Any ATX heading whose text looks like a skill name, at any level. Only exactly three '#' open a skill
        /// section for <see cref="ParseDocumentedSkills"/>; a section written as '####' or '##' silently drops out of
        /// every comparison, which is how a whole module once left this check while the test stayed green.
        /// </summary>
        private static readonly Regex AnyLevelSkillHeadingRegex =
            new Regex(@"^(?<hashes>#{1,6})\s+`?(?<name>[a-z][a-z0-9_]*)`?\s*$", RegexOptions.Compiled);

        /// <summary>
        /// A complete code-span in the top-level SKILL.md that looks like a skill name (or skill:action pair).
        /// Requires backticks on both sides, so a wildcard pattern like `workflow_session_*` doesn't match as a whole.
        /// </summary>
        private static readonly Regex RootDocSkillTokenRegex =
            new Regex(@"`(?<name>[a-z0-9]+(?:_[a-z0-9]+)+)`", RegexOptions.Compiled);

        private static readonly Regex RootDocSkillActionTokenRegex =
            new Regex(@"`(?<skill>[a-z][a-z0-9_]*):(?<action>[a-z][a-z0-9_]*)`", RegexOptions.Compiled);

        /// <summary>Module-level public functions in unity_skills.py (zero indentation, not starting with _).</summary>
        private static readonly Regex PythonModuleDefRegex =
            new Regex(@"^def (?<name>[a-z][a-z0-9_]*)\(", RegexOptions.Compiled | RegexOptions.Multiline);

        /// <summary>Relative links in skills/INDEX.md pointing to sibling module docs: `(./&lt;module&gt;/MODULE.md)`.</summary>
        private static readonly Regex ModuleLinkRegex =
            new Regex(@"\(\./(?<module>[A-Za-z0-9._-]+)/MODULE\.md\)", RegexOptions.Compiled);

        /// <summary>Any inline markdown link, with the optional title form `[text](target "title")`.</summary>
        private static readonly Regex MarkdownLinkRegex =
            new Regex(@"\[(?<text>[^\]\n]*)\]\((?<target>[^)\s]+)(?:\s+""[^""]*"")?\)", RegexOptions.Compiled);

        /// <summary>An ATX heading; the captured text is what the anchor slug is derived from.</summary>
        private static readonly Regex MarkdownHeadingRegex =
            new Regex(@"^#{1,6}\s+(?<text>.*?)\s*$", RegexOptions.Compiled);

        /// <summary>Explicit heading anchor `{#custom-id}`, honoured in addition to the derived slug.</summary>
        private static readonly Regex ExplicitAnchorRegex =
            new Regex(@"\{#(?<id>[A-Za-z0-9._-]+)\}\s*$", RegexOptions.Compiled);

        /// <summary>
        /// Underscore tokens allowed in the top-level SKILL.md that were never skill names to begin with. New
        /// exceptions must be explicitly registered - this list is exactly what stops ghost skill names from leaking.
        /// </summary>
        private static readonly HashSet<string> RootDocNonSkillTokens = new HashSet<string>(StringComparer.Ordinal)
        {
            // errorCode / retryStrategy values
            "fix_and_retry", "find_target_and_retry", "install_and_retry",
            // GET /events event types
            "compilation_started", "compilation_finished", "before_domain_reload", "after_domain_reload",
            "server_restored", "playmode_changed", "console_error", "job_completed", "job_failed",
            // Response field / body wording
            "rolled_back", "module_verb",
            // play_scenario:run step kinds
            "wait_frames", "wait_seconds", "wait_condition", "ui_interact", "capture_frame",
        };

        private static readonly HashSet<string> AdvisoryModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "architecture",
            "patterns",
            "performance",
            "asmdef",
            "async",
            "inspector",
            "blueprints",
            "adr",
            "project-scout",
            "scene-contracts",
            "script-roles",
            "scriptdesign",
            "testability",
            "shadergraph-design",
            // The following *-design entries are all pure design guides (0 ### skill endpoint definitions), same
            // as shadergraph-design - uniformly exempt from schema-first validation to avoid false positives.
            "addressables-design",
            "dotween-design",
            "primetween-design",
            "netcode-design",
            "unitask-design",
            "yooasset-design",
            "pico-design",
            "qframework-design",
            "hybridclr-design",
            "cinemachine-design",
            "inputsystem-design",
            "uitoolkit-design",
            "luban-design",
            "spine-design",
            "r3-design",
            "vcontainer-design",
            "fmod-design",
            "yaml-editing",
            // Added in v2.6.0: manual-* are pure manual-operation guides (0 REST skill endpoints), same as adr, likewise exempted.
            "manual-gameobject",
            "manual-component",
            "manual-material",
            "manual-scene",
            // skills/INDEX.md's index already states unity-cli belongs to the same category as manual-* /
            // *-design: "pure doc modules defining no REST skills."
            "unity-cli",
            // Pure authoring guide for extending the plugin itself (0 REST skills), added with the
            // skill-creator module — same exemption family as adr / unity-cli.
            "skill-creator",
            // How to drive the evaluation runner that ships with the package (scripts/unity_eval.py), 0 REST skills.
            "evaluation"
        };

        /// <summary>
        /// Module doc directories whose name is not simply a <see cref="SkillCategory"/> name. Every entry is
        /// derived from the actual [UnitySkill] declarations, never guessed:
        ///   batch    -> BatchSkills.cs, whose skills belong to Workflow.
        ///   bookmark -> Scene View bookmark actions in Camera.
        ///   history  -> Native Undo and redo actions in Workflow.
        ///   cleaner  -> Asset cleanup actions in Validation.
        ///   importer -> one doc covering the four import-settings categories, declared by
        ///               AssetImportSkills.cs / AudioSkills.cs / TextureSkills.cs / ModelSkills.cs.
        /// Debug deliberately has no entry: DiagnoseSkills.cs registers into SkillCategory.Debug, which the
        /// debug/ directory already matches by name - there is no diagnose/ directory to map.
        /// </summary>
        private static readonly Dictionary<string, SkillCategory[]> ModuleCategoryExceptions =
            new Dictionary<string, SkillCategory[]>(StringComparer.OrdinalIgnoreCase)
            {
                { "batch", new[] { SkillCategory.Workflow } },
                { "bookmark", new[] { SkillCategory.Camera } },
                { "history", new[] { SkillCategory.Workflow } },
                { "input_actions", new[] { SkillCategory.InputActions } },
                { "unity_2d", new[] { SkillCategory.Unity2D } },
                { "cleaner", new[] { SkillCategory.Cleaner, SkillCategory.Validation } },
                { "graphics", new[] { SkillCategory.Graphics, SkillCategory.URP } },
                { "volume", new[] { SkillCategory.Volume, SkillCategory.PostProcess } },
                {
                    "importer",
                    new[]
                    {
                        SkillCategory.AssetImport, SkillCategory.Audio, SkillCategory.Texture, SkillCategory.Model
                    }
                },
            };

        /// <summary>
        /// REST modules that intentionally define no `### skill_name` sections at all - schema-first modules whose
        /// entry routes to GET /skills/schema instead. Registration is explicit so that a module silently dropping
        /// to zero documented skills (for instance a botched entry/reference split) still fails; see
        /// <see cref="AssertEveryRestModuleDocumentsSomething"/>. An entry here that does document skills is stale
        /// and must be removed, so the list cannot rot into a blanket exemption.
        /// </summary>
        private static readonly HashSet<string> SchemaOnlyModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bookmark",
            "cleaner",
            "history",
            "hybridclr",
            "netcode",
            "probuilder",
            "xr",
            "yooasset"
        };

        /// <summary>
        /// Skills deliberately documented under more than one module directory.
        /// </summary>
        private static readonly HashSet<string> KnownCrossModuleDuplicates = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// Relative doc links that are known to be broken and predate the link check, keyed exactly as
        /// <see cref="SkillDocLinks_ShouldResolve"/> reports them. Kept so the new check can land without also
        /// rewriting docs owned by someone else; each entry is a real defect that should be fixed and deleted, and
        /// an entry whose link resolves again is reported as stale.
        /// </summary>
        private static readonly HashSet<string> KnownBrokenDocLinks = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>
        /// The doc-split pilots and the skills each one owns: an entry MODULE.md with the module's shared rules plus
        /// one reference/&lt;skill_name&gt;.md per skill. Ownership is resolved per pilot rather than by directory
        /// name. BatchSkills and WorkflowSkills share a category, so their modules use the declaring type.
        /// </summary>
        private static readonly (string Module, Func<CodeSkill, bool> Owns)[] PilotModules =
        {
            ("batch", skill => skill.Method.DeclaringType?.Name == "BatchSkills"),
            ("cinemachine", skill => skill.Attribute.Category == SkillCategory.Cinemachine),
            ("workflow", skill => skill.Method.DeclaringType?.Name == "WorkflowSkills"),
            ("addressables", skill => skill.Attribute.Category == SkillCategory.Addressables),
            ("behavior", skill => skill.Attribute.Category == SkillCategory.Behavior),
            ("qframework", skill => skill.Attribute.Category == SkillCategory.QFramework),
        };

        /// <summary>
        /// Byte budget per pilot module entry, same measurement as <see cref="RootSkillDoc_ShouldStayWithinByteBudget"/>:
        /// LF-normalised UTF-8 over the whole entry file. The entry is what an agent reads before
        /// every call to the module, so its size is a recurring cost; reference/*.md files are read on demand and are
        /// deliberately not budgeted.
        ///
        /// A value of -1 means "budget not decided yet" and fails the test on purpose: the real numbers come from
        /// the benchmark comparison, and a missing budget must never read as a pass.
        /// </summary>
        private static readonly Dictionary<string, int> PilotEntryByteBudgets = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            // round4 benchmark candidate entries plus ~4% headroom.
            { "batch", 8448 },
            // 3.0 split pilots: entry size at the split plus ~4% headroom, rounded up to 64 bytes.
            { "cinemachine", 6464 },
            // 3.0 checkpoint-first rewrite (design cap 6 KB): entry size at the rewrite plus ~4% headroom, rounded up to 64 bytes.
            { "workflow", 6144 },
            // 3.0 module doc overhaul (entries capped at 6 KB): entry size at the split plus ~4% headroom, rounded up to 64 bytes.
            { "addressables", 4672 },
            { "behavior", 4736 },
            { "qframework", 6400 },
        };

        // Non-pilot module entries: default 8192 bytes, same measurement. Over-default entries are listed here with
        // measured size plus ~4% headroom, rounded up to 64 bytes. New modules get the default; do not raise a value to go green.
        private const int ModuleEntryDefaultByteBudget = 8192;

        private static readonly Dictionary<string, int> ModuleEntryByteBudgetExceptions = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "console", 8832 },
            { "skill-creator", 8768 }
        };

        [Test]
        public void SkillDocumentation_ShouldMatchCodeDefinitions()
        {
            var codeSkills = LoadCodeSkills();
            var docSkills = LoadDocumentedSkills();
            var issues = new List<string>();

            AssertSchemaFirstDocumentation(GetDocsRoot(), issues);
            AssertNoDuplicateDefinitions(docSkills, issues);
            AssertEveryRestModuleDocumentsSomething(docSkills, issues);

            foreach (var ghost in docSkills
                         .Where(doc => !codeSkills.ContainsKey(doc.Name))
                         .OrderBy(doc => doc.Name, StringComparer.Ordinal)
                         .ThenBy(doc => doc.RelativePath, StringComparer.Ordinal))
            {
                issues.Add($"幽灵 Skill: {ghost.RelativePath}:{ghost.Line} -> `{ghost.Name}`");
            }

            // Every occurrence is compared, not just one per name: after the entry/reference split the same skill
            // may be described in two files, and checking only the last one read would silently drop the other.
            foreach (var doc in docSkills
                         .OrderBy(x => x.Name, StringComparer.Ordinal)
                         .ThenBy(x => x.Action ?? string.Empty, StringComparer.Ordinal)
                         .ThenBy(x => x.RelativePath, StringComparer.Ordinal))
            {
                if (codeSkills.TryGetValue(doc.Name, out var codeSkill))
                {
                    if (!string.IsNullOrEmpty(doc.Action))
                    {
                        if (!codeSkill.Actions.ContainsKey(doc.Action))
                        {
                            issues.Add($"幽灵 Action: {doc.RelativePath}:{doc.Line} -> `{doc.Name}:{doc.Action}`");
                            continue;
                        }
                    }

                    CompareParameters(doc.Name, codeSkill, doc, issues);
                }
            }

            AssertNoIssues(issues, "Skill 文档与 schema-first 约束不一致");
        }

        /// <summary>
        /// A registered skill's section heading at the wrong level is invisible to <see cref="ParseDocumentedSkills"/>,
        /// so its parameter table, ghost check and duplicate check all stop running without any test going red.
        /// </summary>
        [Test]
        public void SkillHeadings_UseExactlyThreeHashes()
        {
            var skillNames = new HashSet<string>(LoadCodeSkills().Keys, StringComparer.Ordinal);
            var docsRoot = GetDocsRoot();
            var issues = new List<string>();
            var filesScanned = 0;
            var sectionsFound = 0;

            var restModules = Directory.GetDirectories(docsRoot)
                .Where(path => IsRestModule(Path.GetFileName(path)))
                .OrderBy(path => path, StringComparer.Ordinal).ToArray();
            foreach (var moduleDir in restModules)
            {
                if (!IsRestModule(Path.GetFileName(moduleDir)))
                {
                    continue;
                }

                foreach (var docPath in EnumerateModuleDocs(moduleDir))
                {
                    filesScanned++;
                    var lines = File.ReadAllLines(docPath);
                    sectionsFound += lines.Count(line => SkillHeadingRegex.IsMatch(line));
                    var relative = docPath.Substring(docsRoot.Length).TrimStart(Path.DirectorySeparatorChar, '/');
                    foreach (var (line, name, level) in FindMisleveledSkillHeadings(lines, skillNames))
                    {
                        issues.Add($"{relative}:{line}: `{new string('#', level)} {name}` 必须写成 `### {name}`，" +
                                   "否则这一节不参与任何一致性比对");
                    }
                }
            }

            Assert.That(filesScanned, Is.GreaterThanOrEqualTo(restModules.Length),
                $"只扫描到 {filesScanned} 个模块文档 —— 文档目录解析多半坏了，空跑的绿色毫无意义。");
            var modulesWithSections = restModules.Count(path => !SchemaOnlyModules.Contains(Path.GetFileName(path)));
            Assert.That(sectionsFound, Is.GreaterThanOrEqualTo(modulesWithSections),
                $"只找到 {sectionsFound} 个 `### skill_name` 段 —— 标题解析多半坏了。");
            AssertNoIssues(issues, "技能段标题级别错误");
        }

        /// <summary>The canary for <see cref="SkillHeadings_UseExactlyThreeHashes"/>: it must flag what it exists to catch.</summary>
        [Test]
        public void MisleveledHeadingCheck_FlagsWrongLevelsButNotCodeFences()
        {
            var names = new HashSet<string>(StringComparer.Ordinal) { "gameobject_create", "component_add" };
            var sample = new[]
            {
                "## Overview",
                "### gameobject_create",
                "#### component_add",
                "```bash",
                "# gameobject_create",
                "```",
                "## `gameobject_create`",
                "#### not_a_registered_skill",
            };

            var found = FindMisleveledSkillHeadings(sample, names);

            Assert.That(found, Is.EqualTo(new[] { (3, "component_add", 4), (7, "gameobject_create", 2) }),
                "The check must flag '####' and '##' skill headings, and ignore fenced code and unregistered names.");
        }

        [Test]
        public void ParameterTableParser_DistinguishesActionOverviews()
        {
            var lines = new[]
            {
                "| Action | Mode | Batch | Key Parameters |",
                "| `create` | FullAuto | Yes | `name` |",
                "| Parameter | Type | Required | Description |",
                "| `name` | string | Yes | Object name |"
            };
            var parameters = new Dictionary<string, DocParameter>(StringComparer.Ordinal);
            Assert.That(TryParseParameterTable(lines, 0, parameters), Is.EqualTo(-1));
            Assert.That(TryParseParameterTable(lines, 1, parameters), Is.EqualTo(-1));
            Assert.That(parameters, Is.Empty);
            Assert.That(TryParseParameterTable(lines, 2, parameters), Is.EqualTo(3));
            Assert.That(parameters.Keys, Is.EquivalentTo(new[] { "name" }));
        }

        /// <summary>
        /// (1-based line, skill name, heading level) for every heading outside fenced code whose text is a registered
        /// skill name but whose level is not three.
        /// </summary>
        private static List<(int Line, string Name, int Level)> FindMisleveledSkillHeadings(
            IReadOnlyList<string> lines, ISet<string> skillNames)
        {
            var result = new List<(int Line, string Name, int Level)>();
            var inFence = false;
            for (var i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal))
                {
                    inFence = !inFence;
                    continue;
                }

                if (inFence)
                {
                    continue;
                }

                var match = AnyLevelSkillHeadingRegex.Match(lines[i]);
                if (!match.Success)
                {
                    continue;
                }

                var level = match.Groups["hashes"].Value.Length;
                var name = match.Groups["name"].Value;
                if (level != 3 && skillNames.Contains(name))
                {
                    result.Add((i + 1, name, level));
                }
            }

            return result;
        }

        [Test]
        public void UnitySkillMetadata_ShouldBeComplete()
        {
            var issues = new List<string>();

            foreach (var skill in LoadCodeSkills().Values.OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                var attr = skill.Attribute;
                var owner = $"{skill.Method.DeclaringType?.Name}.{skill.Method.Name}";
                var actions = skill.ActionAttributes;
                bool hasActions = actions != null && actions.Length > 0;

                if (attr.Category == SkillCategory.Uncategorized)
                {
                    issues.Add($"缺少 Category: `{skill.Name}` ({owner})");
                }

                if (attr.Operation == 0 && !(hasActions && actions.All(a => a.Operation != 0)))
                {
                    issues.Add($"缺少 Operation: `{skill.Name}` ({owner})");
                }

                if (attr.Tags == null || attr.Tags.Length == 0)
                {
                    issues.Add($"缺少 Tags: `{skill.Name}` ({owner})");
                }

                if (hasActions)
                {
                    foreach (var action in actions)
                    {
                        if (string.IsNullOrWhiteSpace(action.Action))
                        {
                            issues.Add($"[SkillAction] 缺少 Action 名称: `{skill.Name}` ({owner})");
                            continue;
                        }

                        if (action.Operation == 0)
                        {
                            issues.Add($"[SkillAction] 缺少 Operation: `{skill.Name}:{action.Action}` ({owner})");
                        }

                        if (skill.Method.ReturnType != typeof(void)
                            && (attr.Outputs == null || attr.Outputs.Length == 0)
                            && (action.Outputs == null || action.Outputs.Length == 0))
                        {
                            issues.Add($"[SkillAction] 缺少 Outputs: `{skill.Name}:{action.Action}` ({owner})");
                        }
                    }
                }
                else if (skill.Method.ReturnType != typeof(void) && (attr.Outputs == null || attr.Outputs.Length == 0))
                {
                    issues.Add($"缺少 Outputs: `{skill.Name}` ({owner})");
                }
            }

            AssertNoIssues(issues, "UnitySkill 元数据不完整");
        }

        [Test]
        public void YooAssetSkills_ShouldHaveEnglishAndChineseLocalization()
        {
            var yooAssetSkillNames = LoadCodeSkills()
                .Keys
                .Where(name => name == "yooasset" || name.StartsWith("yooasset_", StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.That(yooAssetSkillNames, Is.Not.Empty, "未发现 YooAsset Skill。");

            SkillsLocalization.Reload();
            var english = GetLocalizationDictionary("_english");
            var chinese = GetLocalizationDictionary("_chinese");
            var issues = new List<string>();

            foreach (var skillName in yooAssetSkillNames)
            {
                if (!english.TryGetValue(skillName, out var englishText) || string.IsNullOrWhiteSpace(englishText))
                {
                    issues.Add($"缺少英文翻译: `{skillName}`");
                }

                if (!chinese.TryGetValue(skillName, out var chineseText) || string.IsNullOrWhiteSpace(chineseText))
                {
                    issues.Add($"缺少中文翻译: `{skillName}`");
                }
            }

            AssertNoIssues(issues, "YooAsset Skill 本地化不完整");
        }

        // ============================================================
        // Reference consistency for the top-level unity-skills~/SKILL.md (issue #52)
        //
        // The other tests only traverse skills/*/MODULE.md via GetDocsRoot(), giving zero coverage of the
        // top-level SKILL.md - 25 ghost skill names and one bare helper name lurked undetected, eventually
        // causing the agent to repeatedly call the nonexistent `get_skill_schema` / `health_check`. The following three tests close this blind spot.
        // ============================================================

        [Test]
        public void RootSkillDoc_ShouldNotReferenceUnregisteredSkillNames()
        {
            var codeSkills = LoadCodeSkills();
            var registered = codeSkills.Keys.ToHashSet(StringComparer.Ordinal);
            var registeredActionNames = codeSkills.Values
                .Where(s => s.ActionAttributes != null)
                .SelectMany(s => s.ActionAttributes)
                .Select(a => a.Action)
                .Where(a => !string.IsNullOrEmpty(a))
                .ToHashSet(StringComparer.Ordinal);

            var doc = ReadRootSkillDoc(out var docPath);
            var issues = new List<string>();

            foreach (Match match in RootDocSkillTokenRegex.Matches(doc))
            {
                var token = match.Groups["name"].Value;
                if (registered.Contains(token) || registeredActionNames.Contains(token) || RootDocNonSkillTokens.Contains(token))
                {
                    continue;
                }

                issues.Add($"幽灵 Skill: SKILL.md -> `{token}`（不在已注册 skill 中；" +
                           "若它本就不是 skill 名，登记到 RootDocNonSkillTokens）");
            }

            foreach (Match match in RootDocSkillActionTokenRegex.Matches(doc))
            {
                var skillName = match.Groups["skill"].Value;
                var actionName = match.Groups["action"].Value;
                if (!codeSkills.TryGetValue(skillName, out var skill))
                {
                    continue;
                }

                if (!skill.Actions.ContainsKey(actionName))
                {
                    issues.Add($"幽灵 Action: SKILL.md -> `{skillName}:{actionName}`（`{skillName}` 没有此 [SkillAction]）");
                }
            }

            AssertNoIssues(issues, $"顶层 SKILL.md 引用了未注册的 skill 名: {docPath}");
        }

        [Test]
        public void RootSkillDoc_ShouldQualifyPythonHelperCalls()
        {
            var doc = ReadRootSkillDoc(out var docPath);
            AssertNoIssues(UnqualifiedPythonHelperCalls(doc), $"Unqualified Python helper calls in {docPath}");
        }

        [Test]
        public void PythonHelperQualification_RequiresTheModuleOrAnActualClientMethod()
        {
            const string doc = "execute_batch([])\n" +
                "unbound.execute_batch([])\n" +
                "unknown.unity_skills.execute_batch([])\n" +
                "unity_skills.execute_batch([])\n" +
                "from unity_skills import UnitySkills\n" +
                "editor = UnitySkills(port=8090)\n" +
                "editor.execute_batch([])\n" +
                "editor.search_skills('light')\n" + // A module helper, not a client method.
                "editor = other\n" +
                "editor.execute_batch([])\n" +
                "second = unity_skills.UnitySkills(port=8091)\n" +
                "second.execute_batch([])";
            Assert.That(UnqualifiedPythonHelperCalls(doc), Is.EqualTo(new[]
            {
                "execute_batch", "unbound.execute_batch", "unknown.unity_skills.execute_batch",
                "editor.search_skills", "editor.execute_batch"
            }));
        }

        private static List<string> UnqualifiedPythonHelperCalls(string doc)
        {
            var source = File.ReadAllText(Path.Combine(GetPackageRoot(), "scripts", "unity_skills.py"));
            var classBody = Regex.Match(source, @"(?ms)^class UnitySkills:[^\r\n]*\r?\n(.*?)(?=^\S|\z)").Groups[1].Value;
            var clientMethods = new HashSet<string>(
                Regex.Matches(classBody, @"(?m)^    def ([a-z][a-z0-9_]*)\(self\b").Cast<Match>()
                    .Select(match => match.Groups[1].Value), StringComparer.Ordinal);
            Assert.That(clientMethods, Is.Not.Empty, "No public UnitySkills instance methods found.");

            var helpers = LoadPythonHelperNames();
            var call = new Regex(@"(?:(?<owner>[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*)\.)?\b(?<name>" +
                string.Join("|", helpers.Select(Regex.Escape)) + @")\s*\(");
            var assignment = new Regex(@"^\s*(?<var>[A-Za-z_]\w*)\s*=(?!=)\s*(?:(?<ctor>(?:unity_skills\.)?UnitySkills)\s*\()?");
            var clients = new HashSet<string>(StringComparer.Ordinal);
            var issues = new List<string>();
            bool importedClient = false;
            foreach (var line in doc.Split('\n'))
            {
                if (Regex.IsMatch(line, @"^\s*from\s+unity_skills\s+import\s+UnitySkills\s*(?:#.*)?$"))
                    importedClient = true;

                var binding = assignment.Match(line);
                if (binding.Success)
                {
                    string variable = binding.Groups["var"].Value;
                    string constructor = binding.Groups["ctor"].Value;
                    if (constructor == "unity_skills.UnitySkills" || (importedClient && constructor == "UnitySkills"))
                        clients.Add(variable);
                    else
                        clients.Remove(variable);
                }
                foreach (Match match in call.Matches(line))
                {
                    string owner = match.Groups["owner"].Value;
                    string name = match.Groups["name"].Value;
                    if (owner != "unity_skills" && !(clients.Contains(owner) && clientMethods.Contains(name)))
                        issues.Add(owner.Length == 0 ? name : owner + "." + name);
                }
            }
            return issues;
        }

        [Test]
        public void ClientHelperRestEquivalents_ShouldMapRealHelpersThatAreNotSkills()
        {
            var field = typeof(SkillRouter).GetField(
                "k_ClientHelperRestEquivalents", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null, "未找到 SkillRouter.k_ClientHelperRestEquivalents");

            var table = field.GetValue(null) as Dictionary<string, string>;
            Assert.That(table, Is.Not.Null, "k_ClientHelperRestEquivalents 类型不是 Dictionary<string, string>");
            Assert.That(table, Is.Not.Empty, "k_ClientHelperRestEquivalents 为空");

            var helpers = LoadPythonHelperNames();
            var registered = LoadCodeSkills().Keys;
            var issues = new List<string>();

            foreach (var entry in table.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (!helpers.Contains(entry.Key))
                {
                    issues.Add($"表键不是 unity_skills.py 的模块级 helper: `{entry.Key}`" +
                               "（拼错的键永远命中不了，是静默失效）");
                }

                if (registered.Contains(entry.Key))
                {
                    issues.Add($"表键与已注册 skill 同名: `{entry.Key}`" +
                               "（该名会走正常执行路径，定向纠正永远不触发）");
                }

                if (string.IsNullOrWhiteSpace(entry.Value))
                {
                    issues.Add($"表值为空: `{entry.Key}`");
                }
            }

            AssertNoIssues(issues, "SkillRouter.k_ClientHelperRestEquivalents 与 Python 客户端脱钩");
        }

        // ============================================================
        // Doc-tree reachability and budget (v2.7)
        // ============================================================

        /// <summary>
        /// Module directories and skills/INDEX.md index links must be bidirectionally flush, no exemptions.
        ///
        /// The index is the agent's only entry point for finding module docs: a directory that exists but isn't
        /// registered is effectively invisible, and an index entry pointing at a nonexistent directory sends the
        /// agent to read a 404. Both directions must have an empty set difference - the AdvisoryModules exemption doesn't apply here, since pure design guides must be findable too.
        /// </summary>
        [Test]
        public void SkillsIndexDoc_ShouldLinkEveryModuleDirectory_BothWays()
        {
            var docsRoot = GetDocsRoot();
            var indexPath = Path.Combine(docsRoot, "INDEX.md");
            Assert.That(File.Exists(indexPath), Is.True, $"模块索引不存在: {indexPath}");
            var index = File.ReadAllText(indexPath);

            var directories = Directory.GetDirectories(docsRoot)
                .Select(Path.GetFileName)
                .ToHashSet(StringComparer.Ordinal);
            Assert.That(directories, Is.Not.Empty, $"{docsRoot} 下没有任何模块目录。");

            var linked = ModuleLinkRegex.Matches(index)
                .Cast<Match>()
                .Select(m => m.Groups["module"].Value)
                .ToHashSet(StringComparer.Ordinal);

            var issues = new List<string>();
            foreach (var missing in directories.Except(linked).OrderBy(x => x, StringComparer.Ordinal))
            {
                issues.Add($"模块目录未登记进索引: {missing}/MODULE.md" +
                           "（agent 只从 skills/INDEX.md 找模块，没登记等于这份文档不存在）");
            }

            foreach (var dangling in linked.Except(directories).OrderBy(x => x, StringComparer.Ordinal))
            {
                issues.Add($"索引指向不存在的模块目录: {dangling}");
            }

            AssertNoIssues(issues, $"模块索引与目录树不齐平: {indexPath}");
        }

        /// <summary>
        /// Every module doc directory must resolve to a verdict: REST (owns at least one SkillCategory) or advisory
        /// (owns none and is registered as documentation-only). Anything else is an error.
        ///
        /// The old heuristic - "a module with no `### skill_name` heading is advisory" - cannot survive the
        /// entry/reference doc split, because a migrated REST entry legitimately has no such heading any more. It was
        /// already unsafe for a different reason: an optional-package module reports zero skills on a machine without
        /// the package, so "no skills found" never proves "advisory". Ownership therefore comes from the
        /// <see cref="SkillCategory"/> enum plus <see cref="ModuleCategoryExceptions"/>, which are both independent of
        /// what happens to be installed.
        /// </summary>
        [Test]
        public void SkillDocModules_ShouldMapToCategoriesOrBeRegisteredAdvisory()
        {
            var docsRoot = GetDocsRoot();
            Assert.That(Directory.Exists(docsRoot), Is.True, $"技能文档目录不存在: {docsRoot}");
            var issues = new List<string>();
            var directories = Directory.GetDirectories(docsRoot)
                .Select(Path.GetFileName)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            Assert.That(directories, Is.Not.Empty, $"{docsRoot} 下没有任何模块目录。");

            var claimed = new HashSet<SkillCategory>();
            foreach (var moduleName in directories)
            {
                var isRest = TryMapModuleToCategories(moduleName, out var categories);
                var isAdvisory = AdvisoryModules.Contains(moduleName);

                if (isRest && isAdvisory)
                {
                    issues.Add($"归属矛盾: {moduleName} 既映射到 SkillCategory " +
                               $"[{string.Join(", ", categories)}]，又登记在 AdvisoryModules 中。" +
                               "Advisory 模块不得拥有任何 Category；二者只能保留其一");
                    continue;
                }

                if (isRest)
                {
                    foreach (var category in categories)
                    {
                        claimed.Add(category);
                    }

                    continue;
                }

                if (!isAdvisory)
                {
                    issues.Add($"模块归属未知: {moduleName} 既不对应任何 SkillCategory，也未登记在 AdvisoryModules 中。" +
                               "若它是新的 REST 模块，补 SkillCategory 或在 ModuleCategoryExceptions 中登记映射；" +
                               "若它是纯指导文档，登记到 AdvisoryModules");
                }
            }

            foreach (var stale in AdvisoryModules
                         .Except(directories, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(x => x, StringComparer.Ordinal))
            {
                issues.Add($"AdvisoryModules 登记已失效: 不存在名为 {stale} 的模块目录");
            }

            foreach (var key in ModuleCategoryExceptions.Keys
                         .Except(directories, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(x => x, StringComparer.Ordinal))
            {
                issues.Add($"ModuleCategoryExceptions 登记已失效: 不存在名为 {key} 的模块目录");
            }

            // A category nobody documents is invisible to the agent: it can only be reached by guessing skill names.
            foreach (var orphan in AllSkillCategories.Except(claimed).OrderBy(x => x.ToString(), StringComparer.Ordinal))
            {
                issues.Add($"SkillCategory {orphan} 没有任何模块目录承载文档。" +
                           "新增 Category 时要么建同名目录，要么在 ModuleCategoryExceptions 中把它挂到现有目录");
            }

            AssertNoIssues(issues, "模块目录与 SkillCategory 归属不齐平");
        }

        /// <summary>
        /// The doc-split pilots (<see cref="PilotModules"/>) must document every skill their module owns, and nothing
        /// else. This is the guard against a migration silently losing skills: moving sections between files is
        /// exactly the kind of edit where a section can be dropped with nothing left to compare against.
        /// </summary>
        [Test]
        public void PilotSkillDocs_ShouldDocumentEverySkillOfTheirModule()
        {
            var codeSkills = LoadCodeSkills();
            var docSkills = LoadDocumentedSkills();
            var issues = new List<string>();

            foreach (var pilot in PilotModules)
            {
                AssertPilotCoverage(pilot.Module, codeSkills.Values.Where(pilot.Owns), docSkills, issues);
            }

            AssertNoIssues(issues, "试点模块的文档技能集合与代码不一致");
        }

        /// <summary>
        /// A pilot keeps each skill's section in reference/&lt;skill_name&gt;.md, one file per skill, so the entry can
        /// route by name alone ("details live in reference/&lt;skill&gt;.md") without a link per row. That addressing
        /// only works if the file name is the skill name and every owned skill has its file: each reference file must
        /// define exactly one `### skill_name` section whose name equals the file name, and no owned skill may lack one
        /// (a section left in the entry or in a topic file is not addressable that way).
        /// </summary>
        [Test]
        public void PilotReferenceFiles_ShouldEachDefineTheSkillTheyAreNamedAfter()
        {
            var codeSkills = LoadCodeSkills();
            var docsRoot = GetDocsRoot();
            var issues = new List<string>();

            foreach (var pilot in PilotModules)
            {
                var moduleDir = Path.Combine(docsRoot, pilot.Module);
                var referenceDir = Path.Combine(moduleDir, "reference");
                if (!Directory.Exists(referenceDir))
                {
                    issues.Add($"{pilot.Module}: 缺少 reference/ 目录（试点模块的逐技能章节放在 reference/<skill_name>.md）");
                    continue;
                }

                var referenceFiles = Directory
                    .GetFiles(referenceDir, "*.md", SearchOption.TopDirectoryOnly)
                    .OrderBy(x => x, StringComparer.Ordinal)
                    .ToList();

                foreach (var file in referenceFiles)
                {
                    var expected = Path.GetFileNameWithoutExtension(file);
                    var defined = ParseDocumentedSkills(file, pilot.Module, moduleDir, codeSkills)
                        .Where(doc => doc.Action == null)
                        .ToList();
                    var where = $"{pilot.Module}/reference/{Path.GetFileName(file)}";

                    if (defined.Count != 1)
                    {
                        issues.Add($"{where}: 定义了 {defined.Count} 个 `### skill_name` 段" +
                                   (defined.Count > 0 ? $"（{string.Join(", ", defined.Select(doc => $"`{doc.Name}`"))}）" : string.Empty) +
                                   $"，应恰好一个 `### {expected}`（一个文件一个技能，专题内容并入相关技能的文件）");
                    }
                    else if (!string.Equals(defined[0].Name, expected, StringComparison.Ordinal))
                    {
                        issues.Add($"{where}:{defined[0].Line}: 定义的是 `### {defined[0].Name}`，与文件名不符；" +
                                   $"文件名必须等于技能名（改名为 {defined[0].Name}.md）");
                    }
                }

                var fileNames = referenceFiles
                    .Select(Path.GetFileNameWithoutExtension)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var missing in codeSkills.Values
                             .Where(pilot.Owns)
                             .Select(skill => skill.Name)
                             .Where(name => !fileNames.Contains(name))
                             .OrderBy(name => name, StringComparer.Ordinal))
                {
                    issues.Add($"{pilot.Module}: 代码中的 `{missing}` 没有 reference/{missing}.md");
                }
            }

            AssertNoIssues(issues, "试点模块的 reference/<skill_name>.md 与技能不一一对应");
        }

        /// <summary>
        /// Every relative markdown link in the shipped docs must resolve - both the file and, when present, the
        /// anchor. A broken link costs the agent a wasted read and a guess, which is precisely what the entry /
        /// reference split is supposed to avoid. http(s) links are out of scope (no network in tests).
        /// </summary>
        [Test]
        public void SkillDocLinks_ShouldResolve()
        {
            var packageRoot = GetPackageRoot();
            var anchorCache = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var issues = new List<string>();
            var reported = new HashSet<string>(StringComparer.Ordinal);
            var checkedLinks = 0;

            foreach (var sourcePath in GetLinkCheckSources())
            {
                var sourceRelative = ToPackageRelativePath(packageRoot, sourcePath);
                var sourceDirectory = Path.GetDirectoryName(sourcePath);
                var text = File.ReadAllText(sourcePath);

                foreach (Match match in MarkdownLinkRegex.Matches(text))
                {
                    var target = match.Groups["target"].Value;
                    if (!IsRelativeDocLink(target))
                    {
                        continue;
                    }

                    checkedLinks++;
                    var hashIndex = target.IndexOf('#');
                    var filePart = hashIndex < 0 ? target : target.Substring(0, hashIndex);
                    var anchor = hashIndex < 0 ? null : target.Substring(hashIndex + 1);
                    var key = $"{sourceRelative} -> {target}";

                    string resolved;
                    try
                    {
                        resolved = filePart.Length == 0
                            ? sourcePath
                            : Path.GetFullPath(Path.Combine(sourceDirectory, filePart));
                    }
                    catch (Exception)
                    {
                        resolved = null;
                    }

                    if (resolved == null || (!File.Exists(resolved) && !Directory.Exists(resolved)))
                    {
                        AddLinkIssue(issues, reported, key, "链接指向的文件不存在");
                        continue;
                    }

                    if (Directory.Exists(resolved) || string.IsNullOrEmpty(anchor))
                    {
                        continue;
                    }

                    if (!anchorCache.TryGetValue(resolved, out var anchors))
                    {
                        anchors = ReadHeadingAnchors(resolved);
                        anchorCache[resolved] = anchors;
                    }

                    if (!anchors.Contains(anchor.ToLowerInvariant()))
                    {
                        AddLinkIssue(issues, reported, key,
                            $"目标文件中没有匹配的标题锚点（该文件共 {anchors.Count} 个锚点）");
                    }
                }
            }

            Assert.That(checkedLinks, Is.GreaterThan(0), "未扫描到任何相对文档链接，链接检查形同虚设。");

            foreach (var stale in KnownBrokenDocLinks.Except(reported).OrderBy(x => x, StringComparer.Ordinal))
            {
                issues.Add($"KnownBrokenDocLinks 登记已失效: `{stale}` 现在能正常解析，删除该条目");
            }

            AssertNoIssues(issues, "文档中的相对链接无法解析");
        }

        /// <summary>
        /// Per-module entry byte budget for the doc-split pilots, measured exactly like
        /// <see cref="RootSkillDoc_ShouldStayWithinByteBudget"/>. See <see cref="PilotEntryByteBudgets"/> for why an
        /// undecided budget fails instead of passing.
        /// </summary>
        [Test]
        public void PilotSkillDoc_ShouldStayWithinByteBudget()
        {
            var docsRoot = GetDocsRoot();
            var issues = new List<string>();

            foreach (var budget in PilotEntryByteBudgets.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var entryPath = Path.Combine(docsRoot, budget.Key, "MODULE.md");
                if (!File.Exists(entryPath))
                {
                    issues.Add($"试点入口不存在: {budget.Key}/MODULE.md ({entryPath})");
                    continue;
                }

                var normalised = File.ReadAllText(entryPath).Replace("\r\n", "\n").Replace("\r", "\n");
                var actual = Encoding.UTF8.GetByteCount(normalised);

                if (budget.Value < 0)
                {
                    issues.Add($"{budget.Key}/MODULE.md 预算尚未确定（登记值 {budget.Value}），当前实测 {actual} 字节。" +
                               "预算数值应在基准对比通过后由 lead 填入 PilotEntryByteBudgets；" +
                               "在此之前本测试故意失败，避免\"没有预算\"被当成\"通过预算\"。" +
                               "do not raise the budget without regression evidence; move content to reference/");
                    continue;
                }

                if (actual > budget.Value)
                {
                    issues.Add($"{budget.Key}/MODULE.md 为 {actual} 字节，超出 {budget.Value} 字节预算 " +
                               $"{actual - budget.Value} 字节。入口在每次调用该模块前都会被读取，体积是重复成本；" +
                               "do not raise the budget without regression evidence; move content to reference/");
                }
            }

            AssertNoIssues(issues, "试点模块入口超出字节预算（口径：LF 归一化 UTF-8，全文）");
        }

        /// <summary>
        /// Byte budget for every non-pilot module entry: <see cref="ModuleEntryDefaultByteBudget"/> unless the module
        /// is explicitly listed in <see cref="ModuleEntryByteBudgetExceptions"/>. Same measurement as
        /// <see cref="PilotSkillDoc_ShouldStayWithinByteBudget"/>.
        /// </summary>
        [Test]
        public void ModuleEntryDoc_ShouldStayWithinByteBudget()
        {
            var docsRoot = GetDocsRoot();
            var issues = new List<string>();
            var modules = Directory.GetDirectories(docsRoot)
                .Where(dir => File.Exists(Path.Combine(dir, "MODULE.md")))
                .Select(dir => Path.GetFileName(dir))
                .ToList();

            foreach (var exception in ModuleEntryByteBudgetExceptions.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (PilotEntryByteBudgets.ContainsKey(exception.Key))
                {
                    issues.Add($"{exception.Key} 同时登记在 PilotEntryByteBudgets 与 ModuleEntryByteBudgetExceptions，只能保留其一。");
                }

                if (!modules.Contains(exception.Key))
                {
                    issues.Add($"ModuleEntryByteBudgetExceptions 登记的模块不存在: {exception.Key}");
                }
            }

            foreach (var module in modules.OrderBy(x => x, StringComparer.Ordinal))
            {
                if (PilotEntryByteBudgets.ContainsKey(module))
                {
                    continue;
                }

                var entryPath = Path.Combine(docsRoot, module, "MODULE.md");
                var normalised = File.ReadAllText(entryPath).Replace("\r\n", "\n").Replace("\r", "\n");
                var actual = Encoding.UTF8.GetByteCount(normalised);
                var budget = ModuleEntryByteBudgetExceptions.TryGetValue(module, out var explicitBudget)
                    ? explicitBudget
                    : ModuleEntryDefaultByteBudget;

                if (actual > budget)
                {
                    issues.Add($"{module}/MODULE.md 为 {actual} 字节，超出 {budget} 字节预算 {actual - budget} 字节。" +
                               "默认预算 8192 字节；确需更大请在 ModuleEntryByteBudgetExceptions 显式登记实测值加约 4% 余量，" +
                               "不要为了变绿而抬预算，把内容下沉到 reference/。");
                }
            }

            AssertNoIssues(issues, "模块入口超出字节预算（口径：LF 归一化 UTF-8，全文）");
        }

        /// <summary>
        /// The manual-* docs referenced in the SURFACE_EXCLUDED payload must genuinely exist.
        ///
        /// That path is the entire basis for making the rejection actionable: the agent is told "read this doc,
        /// then walk the user through it manually" - a broken path turns an actionable rejection into a dead end.
        /// <see cref="SkillsSurfaceProfile.ManualDocFor"/> returns a path relative to the package root, checked against disk one by one here.
        /// </summary>
        [Test]
        public void ManualDocsReferencedBySurfaceProfile_ShouldExistOnDisk()
        {
            var packageRoot = GetPackageRoot();
            var issues = new List<string>();

            foreach (SkillCategory category in Enum.GetValues(typeof(SkillCategory)))
            {
                var relativePath = SkillsSurfaceProfile.ManualDocFor(category);
                if (string.IsNullOrEmpty(relativePath))
                {
                    continue;
                }

                var absolutePath = Path.Combine(packageRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(absolutePath))
                {
                    issues.Add($"{category} 指向的 manual 文档不存在: {relativePath}" +
                               "（SURFACE_EXCLUDED 会把这条路径交给 agent，失效即拒绝无法执行）");
                }
            }

            AssertNoIssues(issues, "SkillsSurfaceProfile.ManualDocFor 指向了不存在的文档");
        }

        /// <summary>
        /// The byte budget for the top-level SKILL.md. This doc is read into context in full every session, so its
        /// size is a fixed cost every user pays together - the cap exists to force new content down into references/.
        /// Measured on LF-normalised UTF-8 content, not the on-disk file: a Windows checkout with core.autocrlf=true
        /// rewrites every line break to CRLF, which inflated the same document past the budget (issue #59).
        /// </summary>
        [Test]
        public void RootSkillDoc_ShouldStayWithinByteBudget()
        {
            const int budgetBytes = 8192;

            var normalised = ReadRootSkillDoc(out _).Replace("\r\n", "\n").Replace("\r", "\n");
            var actual = Encoding.UTF8.GetByteCount(normalised);

            Assert.That(actual, Is.LessThanOrEqualTo(budgetBytes),
                $"顶层 SKILL.md 为 {actual} 字节，超出 {budgetBytes} 字节预算 {actual - budgetBytes} 字节。" +
                "这份文档每次会话都全量入上下文；要加内容请先把等量内容下沉到 references/ " +
                "或模块文档（见 references/README.md），不要抬预算。");
        }

        private static void CompareParameters(string skillName, CodeSkill codeSkill, DocSkill docSkill, List<string> issues)
        {
            var codeParams = codeSkill.Parameters;
            var docParams = docSkill.Parameters;
            var isBatchEnvelope =
                skillName.EndsWith("_batch", StringComparison.Ordinal) &&
                codeParams.ContainsKey("items") &&
                docParams.ContainsKey("items");

            SkillActionAttribute actionAttr = null;
            HashSet<string> actionAllowed = null;
            HashSet<string> actionRequired = null;
            if (!string.IsNullOrEmpty(docSkill.Action) && codeSkill.Actions.TryGetValue(docSkill.Action, out actionAttr))
            {
                actionRequired = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "action" };
                if (actionAttr.RequiredParams != null)
                {
                    foreach (var r in actionAttr.RequiredParams)
                        actionRequired.Add(r);
                }
                if (actionAttr.RequiresInput != null)
                {
                    foreach (var r in actionAttr.RequiresInput)
                        actionRequired.Add(r);
                }

                if ((actionAttr.Params != null && actionAttr.Params.Length > 0) ||
                    (actionAttr.RequiredParams != null && actionAttr.RequiredParams.Length > 0) ||
                    (codeSkill.Attribute.SharedParams != null && codeSkill.Attribute.SharedParams.Length > 0))
                {
                    actionAllowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "action" };
                    if (codeSkill.Attribute.SharedParams != null)
                        foreach (var p in codeSkill.Attribute.SharedParams) actionAllowed.Add(p);
                    if (actionAttr.Params != null)
                        foreach (var p in actionAttr.Params) actionAllowed.Add(p);
                    if (actionAttr.RequiredParams != null)
                        foreach (var p in actionAttr.RequiredParams) actionAllowed.Add(p);
                    if (actionAttr.SupportsBatchItems)
                        actionAllowed.Add("items");
                }
            }

            var label = string.IsNullOrEmpty(docSkill.Action) ? skillName : $"{skillName}:{docSkill.Action}";

            foreach (var docParam in docParams.Values.OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                if (isBatchEnvelope && !string.Equals(docParam.Name, "items", StringComparison.Ordinal))
                {
                    continue;
                }

                if (IsLooseParameterShorthand(docParam.Name))
                {
                    continue;
                }

                if (!codeParams.TryGetValue(docParam.Name, out var codeParam))
                {
                    issues.Add($"文档多出参数: `{label}.{docParam.Name}` ({docSkill.RelativePath})");
                    continue;
                }

                if (actionAllowed != null && !actionAllowed.Contains(docParam.Name))
                {
                    issues.Add($"文档多出参数: `{label}.{docParam.Name}` 不在该 action 允许参数集中 ({docSkill.RelativePath})");
                    continue;
                }

                if (docParam.Source != DocParameterSource.Table)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(docParam.Type) && !TypesMatch(docParam.Type, codeParam.Type))
                {
                    issues.Add($"参数类型不符: `{label}.{docParam.Name}` 文档写 `{docParam.Type}`，代码是 `{codeParam.Type}` ({docSkill.RelativePath})");
                }

                bool expectedRequired = actionRequired != null
                    ? actionRequired.Contains(docParam.Name)
                    : codeParam.Required;

                if (docParam.Required != expectedRequired)
                {
                    issues.Add($"参数必填标记不符: `{label}.{docParam.Name}` 文档写 Required={docParam.Required}，代码是 Required={expectedRequired} ({docSkill.RelativePath})");
                }
            }
        }

        /// <summary>All real categories; Uncategorized is the "not set" sentinel and never owns a module.</summary>
        private static readonly SkillCategory[] AllSkillCategories = Enum
            .GetValues(typeof(SkillCategory))
            .Cast<SkillCategory>()
            .Where(category => category != SkillCategory.Uncategorized)
            .ToArray();

        /// <summary>
        /// Maps a module doc directory to the categories it documents: the like-named SkillCategory, or an explicit
        /// entry in <see cref="ModuleCategoryExceptions"/>. Returning false means the directory owns no REST skills.
        /// </summary>
        private static bool TryMapModuleToCategories(string moduleName, out SkillCategory[] categories)
        {
            if (ModuleCategoryExceptions.TryGetValue(moduleName, out categories))
            {
                return true;
            }

            foreach (var category in AllSkillCategories)
            {
                if (string.Equals(category.ToString(), moduleName, StringComparison.OrdinalIgnoreCase))
                {
                    categories = new[] { category };
                    return true;
                }
            }

            categories = Array.Empty<SkillCategory>();
            return false;
        }

        private static bool IsRestModule(string moduleName)
        {
            return TryMapModuleToCategories(moduleName, out _);
        }

        /// <summary>
        /// A skill must be defined once. Twice in one module - whether in one file or split across the entry and its
        /// reference - means two parameter tables that can drift apart with nothing comparing them.
        /// </summary>
        private static void AssertNoDuplicateDefinitions(List<DocSkill> docSkills, List<string> issues)
        {
            var actualCrossModule = new HashSet<string>(StringComparer.Ordinal);

            foreach (var group in docSkills
                         .GroupBy(doc => string.IsNullOrEmpty(doc.Action) ? doc.Name : $"{doc.Name}:{doc.Action}", StringComparer.Ordinal)
                         .OrderBy(group => group.Key, StringComparer.Ordinal))
            {
                var occurrences = group
                    .OrderBy(doc => doc.RelativePath, StringComparer.Ordinal)
                    .ThenBy(doc => doc.Line)
                    .ToList();
                if (occurrences.Count == 1)
                {
                    continue;
                }

                var where = string.Join(", ", occurrences.Select(doc => $"{doc.RelativePath}:{doc.Line}"));

                foreach (var perModule in occurrences
                             .GroupBy(doc => doc.Module, StringComparer.Ordinal)
                             .Where(moduleGroup => moduleGroup.Count() > 1)
                             .OrderBy(moduleGroup => moduleGroup.Key, StringComparer.Ordinal))
                {
                    issues.Add($"模块内重复定义: `{group.Key}` 在 {perModule.Key} 中出现 {perModule.Count()} 次" +
                               $"（{string.Join(", ", perModule.Select(doc => $"{doc.ModuleFile}:{doc.Line}"))}）——" +
                               "一个 skill 只能在模块的一个文件里定义一次");
                }

                var modules = occurrences
                    .Select(doc => doc.Module)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();
                if (modules.Count < 2)
                {
                    continue;
                }

                actualCrossModule.Add(group.Key);
                if (!KnownCrossModuleDuplicates.Contains(group.Key))
                {
                    issues.Add($"跨模块重复定义: `{group.Key}`（{where}）——" +
                               "若确属有意的路由冗余，登记到 KnownCrossModuleDuplicates；否则删掉其中一处");
                }
            }

            foreach (var stale in KnownCrossModuleDuplicates
                         .Except(actualCrossModule)
                         .OrderBy(x => x, StringComparer.Ordinal))
            {
                issues.Add($"KnownCrossModuleDuplicates 登记已失效: `{stale}` 已不再跨模块重复，删除该条目");
            }
        }

        /// <summary>
        /// Guards against the silent zero comparison: a REST module whose `*.md` files together define no skill at
        /// all is compared against nothing and passes for the wrong reason. Genuinely schema-first modules are
        /// registered in <see cref="SchemaOnlyModules"/>, and that registration is itself checked for staleness.
        /// </summary>
        private static void AssertEveryRestModuleDocumentsSomething(List<DocSkill> docSkills, List<string> issues)
        {
            var documentedModules = docSkills
                .Select(doc => doc.Module)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var moduleDir in Directory.GetDirectories(GetDocsRoot()).OrderBy(x => x, StringComparer.Ordinal))
            {
                var moduleName = Path.GetFileName(moduleDir);
                if (!IsRestModule(moduleName))
                {
                    continue;
                }

                var documentsSkills = documentedModules.Contains(moduleName);
                var registeredSchemaOnly = SchemaOnlyModules.Contains(moduleName);

                if (!documentsSkills && !registeredSchemaOnly)
                {
                    issues.Add($"静默零比对: REST 模块 {moduleName} 的所有 *.md 加起来定义了 0 个 `### skill_name` 段，" +
                               "该模块因此不参与任何一致性比对。若这是有意的 schema-first 模块，登记到 SchemaOnlyModules；" +
                               "若是迁移时丢了内容，把逐技能章节补回模块的 *.md（试点模块为 reference/<skill_name>.md）");
                }
                else if (documentsSkills && registeredSchemaOnly)
                {
                    issues.Add($"SchemaOnlyModules 登记已失效: {moduleName} 现在定义了 `### skill_name` 段，删除该条目");
                }
            }
        }

        private static void AssertPilotCoverage(
            string module, IEnumerable<CodeSkill> ownedSkills, List<DocSkill> docSkills, List<string> issues)
        {
            var code = ownedSkills.Select(skill => skill.Name).ToHashSet(StringComparer.Ordinal);
            Assert.That(code, Is.Not.Empty,
                $"试点模块 {module} 在代码中没有匹配到任何 skill —— 归属规则已经失效，" +
                "别让空集合比空集合比出一个通过。");

            var documented = docSkills
                .Where(doc => string.Equals(doc.Module, module, StringComparison.OrdinalIgnoreCase))
                .Select(doc => doc.Name)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var missing in code.Except(documented).OrderBy(x => x, StringComparer.Ordinal))
            {
                issues.Add($"{module}: 代码中有 `{missing}`，但模块的 *.md 里没有对应的 `### {missing}` 段 —— " +
                           $"迁移不得丢技能，把它的章节补进 reference/{missing}.md");
            }

            foreach (var extra in documented.Except(code).OrderBy(x => x, StringComparer.Ordinal))
            {
                issues.Add($"{module}: 文档定义了 `{extra}`，但它不属于该模块");
            }
        }

        /// <summary>Docs whose relative links are checked: the root entry, references/ and every module `*.md`.</summary>
        private static List<string> GetLinkCheckSources()
        {
            var packageRoot = GetPackageRoot();
            var docsRoot = GetDocsRoot();
            var sources = new List<string>();

            var rootDoc = Path.Combine(packageRoot, "SKILL.md");
            if (File.Exists(rootDoc))
            {
                sources.Add(rootDoc);
            }

            var referencesDir = Path.Combine(packageRoot, "references");
            if (Directory.Exists(referencesDir))
            {
                sources.AddRange(Directory
                    .GetFiles(referencesDir, "*.md", SearchOption.TopDirectoryOnly)
                    .OrderBy(x => x, StringComparer.Ordinal));
            }

            var indexDoc = Path.Combine(docsRoot, "INDEX.md");
            if (File.Exists(indexDoc))
            {
                sources.Add(indexDoc);
            }

            if (!Directory.Exists(docsRoot))
            {
                return sources;
            }

            foreach (var moduleDir in Directory.GetDirectories(docsRoot).OrderBy(x => x, StringComparer.Ordinal))
            {
                sources.AddRange(EnumerateModuleDocs(moduleDir));
            }

            return sources;
        }

        /// <summary>
        /// Every markdown file that documents a module: the files directly inside skills/&lt;module&gt;/ plus the
        /// per-skill detail files in its optional reference/ sub-directory (one level, nothing deeper). Both
        /// LoadDocumentedSkills and the link check use this so a skill defined in reference/ can never fall out of
        /// the consistency comparison.
        /// </summary>
        private static IEnumerable<string> EnumerateModuleDocs(string moduleDir)
        {
            var files = Directory.GetFiles(moduleDir, "*.md", SearchOption.TopDirectoryOnly).ToList();
            var referenceDir = Path.Combine(moduleDir, "reference");
            if (Directory.Exists(referenceDir))
            {
                files.AddRange(Directory.GetFiles(referenceDir, "*.md", SearchOption.TopDirectoryOnly));
            }

            return files.OrderBy(x => x, StringComparer.Ordinal);
        }

        /// <summary>
        /// True for targets that are meant to address a document. Anything without a slash, a `.md` suffix or a
        /// leading `#` is not a doc path - `[Camera](Overlay)` inside an ASCII diagram is markdown link syntax but
        /// was never a link to anything.
        /// </summary>
        private static bool IsRelativeDocLink(string target)
        {
            if (string.IsNullOrEmpty(target) ||
                target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (target.StartsWith("#", StringComparison.Ordinal))
            {
                return true;
            }

            var hashIndex = target.IndexOf('#');
            var filePart = hashIndex < 0 ? target : target.Substring(0, hashIndex);
            return filePart.Length == 0 ||
                   filePart.IndexOf('/') >= 0 ||
                   filePart.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
        }

        private static void AddLinkIssue(List<string> issues, HashSet<string> reported, string key, string reason)
        {
            reported.Add(key);
            if (KnownBrokenDocLinks.Contains(key))
            {
                return;
            }

            issues.Add($"链接无法解析: {key} —— {reason}");
        }

        /// <summary>
        /// All anchors a heading in the file can be addressed by: the GitHub-style slug plus, when the heading ends
        /// with an explicit `{#custom-id}`, that id. Repeated slugs get GitHub's `-1`, `-2` ... suffixes.
        /// </summary>
        private static HashSet<string> ReadHeadingAnchors(string path)
        {
            var anchors = new HashSet<string>(StringComparer.Ordinal);
            var slugCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var line in File.ReadAllLines(path))
            {
                var match = MarkdownHeadingRegex.Match(line);
                if (!match.Success)
                {
                    continue;
                }

                var text = match.Groups["text"].Value;
                var explicitAnchor = ExplicitAnchorRegex.Match(text);
                if (explicitAnchor.Success)
                {
                    anchors.Add(explicitAnchor.Groups["id"].Value.ToLowerInvariant());
                    text = text.Substring(0, explicitAnchor.Index).TrimEnd();
                }

                var slug = ToGitHubSlug(text);
                if (slug.Length == 0)
                {
                    continue;
                }

                if (slugCounts.TryGetValue(slug, out var seen))
                {
                    slugCounts[slug] = seen + 1;
                    anchors.Add($"{slug}-{seen + 1}");
                }
                else
                {
                    slugCounts[slug] = 0;
                    anchors.Add(slug);
                }
            }

            return anchors;
        }

        /// <summary>Lowercase, spaces to hyphens, everything but letters/digits/`-`/`_` dropped.</summary>
        private static string ToGitHubSlug(string headingText)
        {
            var builder = new StringBuilder();
            foreach (var character in headingText.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(character) || character == '-' || character == '_')
                {
                    builder.Append(character);
                }
                else if (character == ' ')
                {
                    builder.Append('-');
                }
            }

            return builder.ToString();
        }

        private static string ToPackageRelativePath(string packageRoot, string path)
        {
            var relative = path.StartsWith(packageRoot, StringComparison.Ordinal)
                ? path.Substring(packageRoot.Length).TrimStart(Path.DirectorySeparatorChar, '/')
                : path;
            return relative.Replace(Path.DirectorySeparatorChar, '/');
        }

        private static void AssertSchemaFirstDocumentation(string docsRoot, List<string> issues)
        {
            foreach (var moduleDir in Directory.GetDirectories(docsRoot).OrderBy(x => x, StringComparer.Ordinal))
            {
                var moduleName = Path.GetFileName(moduleDir);
                if (!IsRestModule(moduleName))
                {
                    continue;
                }

                var skillDocPath = Path.Combine(moduleDir, "MODULE.md");
                if (!File.Exists(skillDocPath))
                {
                    continue;
                }

                var content = File.ReadAllText(skillDocPath);
                foreach (var retired in new[] { "## Canonical Signatures", "## Exact Signatures" })
                {
                    if (content.IndexOf(retired, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        issues.Add($"残留 {retired.Substring(3)}: {moduleName}/MODULE.md");
                    }
                }

                // The entry's one-line schema pointer replaced the per-module Exact Signatures closer.
                if (content.IndexOf("/skills/schema", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    issues.Add($"缺少 schema-first 指引（入口需指向 GET /skills/schema）: {moduleName}/MODULE.md");
                }
            }
        }

        private static bool IsLooseParameterShorthand(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return true;
            }

            return name.IndexOf(',') >= 0 ||
                   name.IndexOf('/') >= 0 ||
                   name.IndexOf(' ') >= 0 ||
                   name.IndexOf('*') >= 0;
        }

        private static string StripParameterShorthand(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return name;

            var eqIdx = name.IndexOf('=');
            if (eqIdx >= 0)
                name = name.Substring(0, eqIdx);

            if (name.EndsWith("?", StringComparison.Ordinal))
                name = name.Substring(0, name.Length - 1);

            return name.Trim();
        }

        private static Dictionary<string, CodeSkill> LoadCodeSkills()
        {
            var result = new Dictionary<string, CodeSkill>(StringComparer.Ordinal);
            var assembly = typeof(UnitySkillAttribute).Assembly;
            // Unfiltered: this reasons about the registry itself, not "what the current surface profile offers".
            var registeredByName = SkillRouter.GetAllSkillsSnapshotUnfiltered()
                .ToDictionary(skill => skill.Name, skill => skill, StringComparer.Ordinal);

            foreach (var type in assembly.GetTypes())
            {
                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    var attr = method.GetCustomAttribute<UnitySkillAttribute>();
                    if (attr == null || string.IsNullOrWhiteSpace(attr.Name))
                    {
                        continue;
                    }

                    registeredByName.TryGetValue(attr.Name, out var registered);
                    var parameters = method
                        .GetParameters()
                        .Select(p => new CodeParameter
                        {
                            Name = p.Name,
                            Type = NormalizeCodeType(p.ParameterType),
                            Required = IsWireRequired(registered, p)
                        })
                        .ToDictionary(x => x.Name, x => x, StringComparer.Ordinal);

                    var actionAttrs = method.GetCustomAttributes<SkillActionAttribute>().ToArray();
                    var actionsByName = new Dictionary<string, SkillActionAttribute>(StringComparer.OrdinalIgnoreCase);
                    foreach (var actionAttr in actionAttrs)
                    {
                        if (!string.IsNullOrWhiteSpace(actionAttr.Action))
                            actionsByName[actionAttr.Action] = actionAttr;
                    }

                    result[attr.Name] = new CodeSkill
                    {
                        Name = attr.Name,
                        Method = method,
                        Attribute = attr,
                        ActionAttributes = actionAttrs,
                        Actions = actionsByName,
                        Parameters = parameters
                    };
                }
            }

            return result;
        }

        /// <summary>
        /// The same "required" rule <c>SkillRouter.IsParameterRequired</c> applies at the wire boundary: a literal
        /// <c>RequiredParams</c>/<c>RequiresInput</c> entry overrides an otherwise-optional CLR signature (round4
        /// added these to several dozen skills whose parameter keeps a CLR default only so a bad value can still
        /// reach the skill's own validation, e.g. for a friendlier error); short of that, a non-nullable value
        /// type with no default is required. Duplicated here rather than called into SkillRouter (which keeps the
        /// original private) because this is exactly the rule the docs' Required column is being checked against
        /// - the bare `!p.IsOptional` this replaces flagged every one of those round4 additions as a doc/code
        /// mismatch even when the doc correctly said "Required: Yes".
        /// </summary>
        private static bool IsWireRequired(SkillRouter.SkillInfo skill, ParameterInfo p)
        {
            bool NamesParameter(string[] tokens) =>
                tokens != null && tokens.Any(token => string.Equals(token, p.Name, StringComparison.OrdinalIgnoreCase));

            if (skill != null && (NamesParameter(skill.RequiredParams) || NamesParameter(skill.RequiresInput)))
            {
                return true;
            }

            if (p.HasDefaultValue)
            {
                return false;
            }

            return p.ParameterType.IsValueType && Nullable.GetUnderlyingType(p.ParameterType) == null;
        }

        /// <summary>
        /// Every `### skill_name` section in every `*.md` of a REST module (<see cref="EnumerateModuleDocs"/>: the files
        /// directly inside the module directory plus its reference/ sub-directory, one level deep), so detail moving out
        /// of the entry MODULE.md keeps its parameter tables, batch item lists and ghost-name checks under the same
        /// scrutiny.
        ///
        /// Occurrences are returned as a list rather than keyed by skill name, because "the same skill documented
        /// twice" is a finding in its own right - keying it away is how a duplicate stays invisible.
        /// </summary>
        private static List<DocSkill> LoadDocumentedSkills()
        {
            var docsRoot = GetDocsRoot();
            Assert.That(Directory.Exists(docsRoot), Is.True, $"技能文档目录不存在: {docsRoot}");

            var result = new List<DocSkill>();

            var codeSkills = LoadCodeSkills();
            foreach (var moduleDir in Directory.GetDirectories(docsRoot).OrderBy(x => x, StringComparer.Ordinal))
            {
                var moduleName = Path.GetFileName(moduleDir);
                if (!IsRestModule(moduleName))
                {
                    continue;
                }

                foreach (var docPath in EnumerateModuleDocs(moduleDir))
                {
                    result.AddRange(ParseDocumentedSkills(docPath, moduleName, moduleDir, codeSkills));
                }
            }

            return result;
        }

        private static List<DocSkill> ParseDocumentedSkills(
            string skillDocPath, string moduleName, string moduleDir,
            Dictionary<string, CodeSkill> codeSkills = null)
        {
            var result = new List<DocSkill>();
            var moduleFile = skillDocPath.StartsWith(moduleDir, StringComparison.Ordinal)
                ? skillDocPath.Substring(moduleDir.Length).TrimStart(Path.DirectorySeparatorChar, '/').Replace(Path.DirectorySeparatorChar, '/')
                : Path.GetFileName(skillDocPath);
            var lines = File.ReadAllLines(skillDocPath);
            codeSkills = codeSkills ?? LoadCodeSkills();
            for (var i = 0; i < lines.Length; i++)
            {
                var match = SkillHeadingRegex.Match(lines[i]);
                if (!match.Success)
                {
                    continue;
                }

                var rawName = match.Groups["name"].Value;
                string skillName = rawName;
                string explicitAction = null;
                int colonIdx = rawName.IndexOf(':');
                if (colonIdx > 0)
                {
                    skillName = rawName.Substring(0, colonIdx);
                    explicitAction = rawName.Substring(colonIdx + 1);
                }

                var parameters = new Dictionary<string, DocParameter>(StringComparer.Ordinal);
                var parsedParameterBlock = false;
                var h4Indices = new List<int>();
                var sectionEnd = lines.Length;

                for (var j = i + 1; j < lines.Length; j++)
                {
                    if (lines[j].StartsWith("### ", StringComparison.Ordinal) ||
                        lines[j].StartsWith("## ", StringComparison.Ordinal))
                    {
                        sectionEnd = j;
                        break;
                    }

                    if (explicitAction == null && lines[j].StartsWith("#### ", StringComparison.Ordinal))
                    {
                        h4Indices.Add(j);
                        continue;
                    }

                    if (!parsedParameterBlock && h4Indices.Count == 0)
                    {
                        var tableEndIndex = TryParseParameterTable(lines, j, parameters);
                        if (tableEndIndex >= j)
                        {
                            j = tableEndIndex;
                            parsedParameterBlock = true;
                            continue;
                        }

                        var inlineEndIndex = TryParseInlineParameters(lines, j, parameters);
                        if (inlineEndIndex >= j)
                        {
                            j = inlineEndIndex;
                            parsedParameterBlock = true;
                        }
                    }
                }

                result.Add(new DocSkill
                {
                    Name = skillName,
                    Action = explicitAction,
                    Module = moduleName,
                    ModuleFile = moduleFile,
                    FilePath = skillDocPath,
                    Line = i + 1,
                    Parameters = parameters
                });

                bool hasCodeActions = codeSkills.TryGetValue(skillName, out var cs) && cs.Actions.Count > 0;
                for (var h = 0; h < h4Indices.Count; h++)
                {
                    var startLine = h4Indices[h];
                    var h4Match = ActionSubHeadingRegex.Match(lines[startLine]);
                    if (!h4Match.Success) continue;

                    var prefixSkill = h4Match.Groups["skill"].Value;
                    var actName = h4Match.Groups["action"].Value;
                    if (string.IsNullOrEmpty(prefixSkill) && !hasCodeActions) continue;

                    var subEnd = h + 1 < h4Indices.Count ? h4Indices[h + 1] : sectionEnd;
                    var subParams = new Dictionary<string, DocParameter>(StringComparer.Ordinal);
                    var subParsed = false;
                    for (var k = startLine + 1; k < subEnd; k++)
                    {
                        if (!subParsed)
                        {
                            var tableEnd = TryParseParameterTable(lines, k, subParams);
                            if (tableEnd >= k) { k = tableEnd; subParsed = true; continue; }
                            var inlineEnd = TryParseInlineParameters(lines, k, subParams);
                            if (inlineEnd >= k) { k = inlineEnd; subParsed = true; }
                        }
                    }

                    result.Add(new DocSkill
                    {
                        Name = string.IsNullOrEmpty(prefixSkill) ? skillName : prefixSkill,
                        Action = actName,
                        Module = moduleName,
                        ModuleFile = moduleFile,
                        FilePath = skillDocPath,
                        Line = startLine + 1,
                        Parameters = subParams
                    });
                }
            }

            return result;
        }

        private static int TryParseParameterTable(string[] lines, int startIndex, Dictionary<string, DocParameter> parameters)
        {
            var line = lines[startIndex].TrimStart();
            if (!line.StartsWith("|", StringComparison.Ordinal))
            {
                return -1;
            }

            var header = line.Trim('|').Split('|').Select(cell => cell.Trim()).ToArray();
            if (header.Length < 3 || !header[0].Equals("Parameter", StringComparison.OrdinalIgnoreCase) ||
                !header[1].Equals("Type", StringComparison.OrdinalIgnoreCase) ||
                !header[2].Equals("Required", StringComparison.OrdinalIgnoreCase))
                return -1;

            var parsedAny = false;
            var endIndex = startIndex;

            for (var i = startIndex; i < lines.Length; i++)
            {
                var current = lines[i].TrimStart();
                if (!current.StartsWith("|", StringComparison.Ordinal))
                {
                    break;
                }

                endIndex = i;
                if (TryParseParameterRow(lines[i], out var parameter))
                {
                    parameters[parameter.Name] = parameter;
                    parsedAny = true;
                }
            }

            return parsedAny ? endIndex : -1;
        }

        private static int TryParseInlineParameters(string[] lines, int startIndex, Dictionary<string, DocParameter> parameters)
        {
            var trimmed = lines[startIndex].Trim();
            if (!trimmed.StartsWith("**Parameters:**", StringComparison.Ordinal))
            {
                return -1;
            }

            var remainder = trimmed.Substring("**Parameters:**".Length).Trim();
            if (remainder.StartsWith("None", StringComparison.OrdinalIgnoreCase))
            {
                return startIndex;
            }

            if (!string.IsNullOrEmpty(remainder))
            {
                foreach (Match match in Regex.Matches(remainder, @"`(?<name>[^`]+)`"))
                {
                    var name = match.Groups["name"].Value.Trim();
                    name = StripParameterShorthand(name);
                    if (!string.IsNullOrEmpty(name))
                    {
                        parameters[name] = new DocParameter { Name = name, Type = string.Empty, Required = true, Source = DocParameterSource.InlineList };
                    }
                }

                return parameters.Count > 0 ? startIndex : -1;
            }

            var parsedAny = false;
            var endIndex = startIndex;
            for (var i = startIndex + 1; i < lines.Length; i++)
            {
                var bullet = lines[i].Trim();
                if (!bullet.StartsWith("-", StringComparison.Ordinal))
                {
                    break;
                }

                endIndex = i;
                if (TryParseBulletParameterRow(bullet, out var parameter))
                {
                    parameters[parameter.Name] = parameter;
                    parsedAny = true;
                }
            }

            return parsedAny ? endIndex : -1;
        }

        private static bool TryParseParameterRow(string line, out DocParameter parameter)
        {
            parameter = null;
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("|", StringComparison.Ordinal) || trimmed.Length < 2)
            {
                return false;
            }

            var cells = trimmed
                .Trim('|')
                .Split('|')
                .Select(x => x.Trim())
                .ToArray();

            if (cells.Length < 3)
            {
                return false;
            }

            var name = StripInlineCode(cells[0]);
            if (string.IsNullOrWhiteSpace(name) || name == "-" || name == "Parameter" || name.StartsWith("---", StringComparison.Ordinal))
            {
                return false;
            }

            parameter = new DocParameter
            {
                Name = name,
                Type = NormalizeDocType(cells[1]),
                Required = NormalizeRequired(cells[2]),
                Source = DocParameterSource.Table
            };
            return true;
        }

        private static bool TryParseBulletParameterRow(string line, out DocParameter parameter)
        {
            parameter = null;
            var match = Regex.Match(line, @"^-\s*`(?<name>[^`]+)`\s*(?:\((?<type>[^)]+)\))?");
            if (!match.Success)
            {
                return false;
            }

            parameter = new DocParameter
            {
                Name = match.Groups["name"].Value.Trim(),
                Type = NormalizeDocType(match.Groups["type"].Value),
                Required = true,
                Source = DocParameterSource.Bullet
            };
            return true;
        }

        private static bool NormalizeRequired(string cell)
        {
            var value = StripInlineCode(cell).Trim();
            return value.Equals("Yes", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("Required", StringComparison.OrdinalIgnoreCase) ||
                   value.Equals("True", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeDocType(string raw)
        {
            var value = StripInlineCode(raw).Trim();
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            value = value.Replace(" ", string.Empty);
            value = ReplaceIgnoreCase(value, "integer", "int");
            value = ReplaceIgnoreCase(value, "boolean", "bool");
            value = ReplaceIgnoreCase(value, "number", "float");
            value = ReplaceIgnoreCase(value, "any", "object");
            // "jsonstring": a *_batch skill's `items` documented as "the content is a JSON string" - the code
            // parameter really is `string items` (the skill re-parses it internally), so this is not a distinct
            // type from the wire's point of view. Recognized before "any"/"number" etc. would matter, since
            // "jsonstring" does not contain any of those words as a substring.
            value = ReplaceIgnoreCase(value, "jsonstring", "string");
            if (value.EndsWith("?", StringComparison.Ordinal))
            {
                value = value.Substring(0, value.Length - 1);
            }

            return value;
        }

        private static string NormalizeCodeType(Type type)
        {
            var nullableType = Nullable.GetUnderlyingType(type);
            if (nullableType != null)
            {
                type = nullableType;
            }

            if (type.IsArray)
            {
                return NormalizeCodeType(type.GetElementType()) + "[]";
            }

            if (type == typeof(string)) return "string";
            if (type == typeof(int)) return "int";
            if (type == typeof(bool)) return "bool";
            if (type == typeof(float)) return "float";
            if (type == typeof(double)) return "double";
            if (type == typeof(long)) return "long";
            if (type == typeof(object)) return "object";
            // Less common CLR value types a skill parameter can still declare (type.Name would otherwise fall
            // through to the raw CLR name - "UInt32" for a `uint renderingLayerMask`, never matching a doc that
            // (correctly) writes the C# keyword alias).
            if (type == typeof(uint)) return "uint";
            if (type == typeof(short)) return "short";
            if (type == typeof(ushort)) return "ushort";
            if (type == typeof(byte)) return "byte";
            if (type == typeof(sbyte)) return "sbyte";
            if (type == typeof(ulong)) return "ulong";
            if (type == typeof(char)) return "char";
            if (type == typeof(decimal)) return "decimal";

            if (type.IsGenericType)
            {
                var genericType = type.GetGenericTypeDefinition();
                if (genericType == typeof(List<>))
                {
                    return NormalizeCodeType(type.GetGenericArguments()[0]) + "[]";
                }
            }

            return type.Name;
        }

        private static bool TypesMatch(string docType, string codeType)
        {
            if (string.Equals(docType, codeType, StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(docType, "array", StringComparison.OrdinalIgnoreCase) && codeType.EndsWith("[]", StringComparison.Ordinal))
            {
                return true;
            }

            return false;
        }

        private static string StripInlineCode(string value)
        {
            return value.Replace("`", string.Empty).Trim();
        }

        private static string ReplaceIgnoreCase(string input, string oldValue, string newValue)
        {
            var index = input.IndexOf(oldValue, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return input;
            }

            return input.Substring(0, index) + newValue + input.Substring(index + oldValue.Length);
        }

        private static string GetDocsRoot()
        {
            var projectDocsRoot = Path.Combine(
                Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("无法解析 Unity 项目根目录。"),
                "SkillsForUnity",
                "unity-skills~",
                "skills");

            if (Directory.Exists(projectDocsRoot))
            {
                return projectDocsRoot;
            }

            var packageInfo = PackageInfo.FindForAssembly(typeof(UnitySkillAttribute).Assembly)
                             ?? PackageInfo.FindForAssembly(typeof(SkillDocumentationConsistencyTests).Assembly);
            if (packageInfo != null)
            {
                var packageDocsRoot = Path.Combine(packageInfo.resolvedPath, "unity-skills~", "skills");
                if (Directory.Exists(packageDocsRoot))
                {
                    return packageDocsRoot;
                }
            }

            return projectDocsRoot;
        }

        /// <summary>The unity-skills~ package root (the parent of GetDocsRoot()).</summary>
        private static string GetPackageRoot()
        {
            return Directory.GetParent(GetDocsRoot())?.FullName
                   ?? throw new InvalidOperationException("无法解析 unity-skills~ 根目录。");
        }

        private static string ReadRootSkillDoc(out string path)
        {
            path = Path.Combine(GetPackageRoot(), "SKILL.md");
            Assert.That(File.Exists(path), Is.True, $"顶层 SKILL.md 不存在: {path}");
            return File.ReadAllText(path);
        }

        private static HashSet<string> LoadPythonHelperNames()
        {
            var scriptPath = Path.Combine(GetPackageRoot(), "scripts", "unity_skills.py");
            Assert.That(File.Exists(scriptPath), Is.True, $"Python 客户端不存在: {scriptPath}");

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match match in PythonModuleDefRegex.Matches(File.ReadAllText(scriptPath)))
            {
                names.Add(match.Groups["name"].Value);
            }

            Assert.That(names, Is.Not.Empty, $"未从 {scriptPath} 解析到任何模块级 helper");
            return names;
        }

        private static Dictionary<string, string> GetLocalizationDictionary(string fieldName)
        {
            var field = typeof(SkillsLocalization).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null, $"未找到 SkillsLocalization.{fieldName}");

            var dictionary = field.GetValue(null) as Dictionary<string, string>;
            Assert.That(dictionary, Is.Not.Null, $"SkillsLocalization.{fieldName} 类型不是 Dictionary<string, string>");
            return dictionary;
        }

        private static void AssertNoIssues(List<string> issues, string title)
        {
            if (issues.Count == 0)
            {
                return;
            }

            var builder = new StringBuilder();
            builder.AppendLine(title);
            foreach (var issue in issues.Take(100))
            {
                builder.AppendLine(issue);
            }

            if (issues.Count > 100)
            {
                builder.AppendLine($"... 还有 {issues.Count - 100} 条");
            }

            Assert.Fail(builder.ToString());
        }

        private sealed class CodeSkill
        {
            public string Name;
            public MethodInfo Method;
            public UnitySkillAttribute Attribute;
            public SkillActionAttribute[] ActionAttributes;
            public Dictionary<string, SkillActionAttribute> Actions;
            public Dictionary<string, CodeParameter> Parameters;
        }

        private sealed class DocSkill
        {
            public string Name;
            public string Action;
            public string Module;
            /// <summary>Path inside the module directory: `MODULE.md` or `reference/&lt;skill_name&gt;.md`.</summary>
            public string ModuleFile;
            public string FilePath;
            public int Line;
            public Dictionary<string, DocParameter> Parameters;

            /// <summary>`&lt;module&gt;/&lt;module file&gt;`, the form used in every issue message.</summary>
            public string RelativePath => $"{Module}/{ModuleFile}";
        }

        private sealed class CodeParameter
        {
            public string Name;
            public string Type;
            public bool Required;
        }

        /// <summary>Which of the three parameter-documentation shapes a <see cref="DocParameter"/> was read from.
        /// Bullet and inline-list rows cannot express "optional" (see DocParameter.Required), so
        /// <see cref="CompareParameters"/> only compares Type/Required for Table rows.</summary>
        private enum DocParameterSource { Table, Bullet, InlineList }

        private sealed class DocParameter
        {
            public string Name;
            public string Type;
            public bool Required;
            public DocParameterSource Source;
        }
    }
}

// Producer:Betsy
