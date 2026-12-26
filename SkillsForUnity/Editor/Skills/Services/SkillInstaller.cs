using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// One-click skill installer for mainstream AI IDEs and the open .agents/skills standard.
    /// Built-in target definitions live in <c>SkillInstaller.Targets.cs</c>.
    /// </summary>
    public static partial class SkillInstaller
    {
        // Every install writes these two template folders side by side into the same skills directory.
        internal const string SkillFolderName = "unity-skills";
        internal const string EvalSkillFolderName = "unity-skills-eval";

        /// <summary>How an installed copy's version relates to the current package.</summary>
        public enum InstalledVersionState
        {
            /// <summary>No readable version stamp; treated like an old copy.</summary>
            Unknown,
            Older,
            Current,
            Newer
        }

        /// <summary>
        /// Compares an installed copy's version stamp with the current package version. Both sides must parse as
        /// System.Version; otherwise the result is Unknown. Shared by the panel's Install/Update buttons and the
        /// post-upgrade auto-sync so both apply the same "never downgrade, never re-copy the same version" rule.
        /// </summary>
        public static InstalledVersionState CompareInstalledVersion(string installedVersion, string currentVersion)
        {
            if (string.IsNullOrWhiteSpace(installedVersion) ||
                !Version.TryParse(installedVersion.Trim(), out var installed) ||
                !Version.TryParse(currentVersion?.Trim(), out var current))
                return InstalledVersionState.Unknown;

            var order = installed.CompareTo(current);
            return order < 0 ? InstalledVersionState.Older
                 : order > 0 ? InstalledVersionState.Newer
                 : InstalledVersionState.Current;
        }

        private static readonly Regex PyVersionPattern =
            new Regex("^__version__\\s*=\\s*\"([^\"]+)\"", RegexOptions.Multiline | RegexOptions.Compiled);

        /// <summary>
        /// Reads the package version an installed copy was produced from. Primary source is the "version" field
        /// written to scripts/agent_config.json at install time; copies made by older packages lack that field,
        /// so it falls back to the __version__ constant in scripts/unity_skills.py, which every copy ships.
        /// Returns null when neither is readable — callers treat unknown as "old copy".
        /// </summary>
        public static string ReadInstalledVersion(string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath))
                return null;

            var scriptsPath = Path.Combine(targetPath, "scripts");
            try
            {
                var configPath = Path.Combine(scriptsPath, "agent_config.json");
                if (File.Exists(configPath))
                {
                    var version = JObject.Parse(File.ReadAllText(configPath, Encoding.UTF8))["version"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(version))
                        return version.Trim();
                }
            }
            catch
            {
                // Corrupt or hand-edited config: fall through to the script constant.
            }

            try
            {
                var scriptPath = Path.Combine(scriptsPath, "unity_skills.py");
                if (File.Exists(scriptPath))
                {
                    var match = PyVersionPattern.Match(File.ReadAllText(scriptPath, Encoding.UTF8));
                    if (match.Success)
                        return match.Groups[1].Value.Trim();
                }
            }
            catch
            {
                // Unreadable script: version unknown.
            }

            return null;
        }

        public static (bool success, string message) InstallCustom(string path, string agentName = "Custom")
        {
            try
            {
                if (string.IsNullOrEmpty(path))
                    return (false, "Path cannot be empty");

                return InstallSkill(path, "Custom Path", agentName, withEvalSkill: false);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        // Custom installs the panel lists and the post-upgrade sync refreshes. Global EditorPrefs, so every project on
        // this machine sees them; a custom path is absolute and belongs to no project. Only the AI Config tab adds
        // entries: InstallCustom itself never does, so tests and scripts installing into temp folders leave no trace.
        internal const string CustomTargetsPrefKey = "UnitySkills_CustomInstallTargets";

        internal sealed class CustomTarget
        {
            public string name;
            public string path;
            public string icon;  // Absolute path of the icon copy in the icon folder; null shows the name's first letter
        }

        // Icon copies live beside the instance registry, machine-wide like the list itself, so moving or deleting the
        // picked original never breaks a card.
        internal static readonly string CustomIconDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".unity_skills", "custom-icons");
        internal const long MaxIconBytes = 1024 * 1024;

        /// <summary>Null when <paramref name="file"/> can be an icon (a PNG or JPG of at most 1 MB), else a localization key.</summary>
        internal static string CheckIconFile(string file)
        {
            string ext = Path.GetExtension(file ?? string.Empty).ToLowerInvariant();
            bool image = ext == ".png" || ext == ".jpg" || ext == ".jpeg";
            return image && File.Exists(file) && new FileInfo(file).Length <= MaxIconBytes ? null : "agent_custom_icon_invalid";
        }

        /// <summary>
        /// Sets the icon of the remembered install at <paramref name="path"/> to a copy of <paramref name="iconSourceFile"/>,
        /// or back to the first letter when it is null. Returns null on success, else a localization key.
        /// </summary>
        internal static string SetCustomTargetIcon(string path, string iconSourceFile, string prefKey = CustomTargetsPrefKey, string iconDir = null)
        {
            iconDir ??= CustomIconDir;
            var targets = ReadCustomTargets(prefKey);
            var target = targets.FirstOrDefault(t => SamePath(t.path, path));
            if (target == null)
                return "agent_custom_icon_invalid";

            string copy = null;
            if (iconSourceFile != null)
            {
                if (CheckIconFile(iconSourceFile) is string error)
                    return error;
                byte[] bytes = File.ReadAllBytes(iconSourceFile);
                string hash;
                using (var sha1 = SHA1.Create())
                    hash = BitConverter.ToString(sha1.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
                Directory.CreateDirectory(iconDir);
                copy = Path.Combine(iconDir, hash + Path.GetExtension(iconSourceFile).ToLowerInvariant());
                if (!File.Exists(copy))
                    File.WriteAllBytes(copy, bytes);
            }

            string previous = target.icon;
            target.icon = copy;
            WriteCustomTargets(targets, prefKey);
            DeleteUnusedIcon(previous, targets, iconDir);
            return null;
        }

        /// <summary>Deletes an icon copy no remembered install uses any more; only files inside the icon folder are touched.</summary>
        private static void DeleteUnusedIcon(string icon, List<CustomTarget> targets, string iconDir)
        {
            if (string.IsNullOrEmpty(icon) || targets.Any(t => t.icon != null && SamePath(t.icon, icon)))
                return;
            if (!SamePath(Path.GetDirectoryName(icon), iconDir))
                return;
            try { File.Delete(icon); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static List<CustomTarget> ReadCustomTargets(string prefKey = CustomTargetsPrefKey)
        {
            try
            {
                return JsonConvert.DeserializeObject<List<CustomTarget>>(EditorPrefs.GetString(prefKey, "[]"), SkillsCommon.JsonSettings)?
                    .Where(t => t != null && !string.IsNullOrEmpty(t.path)).ToList() ?? new List<CustomTarget>();
            }
            catch (JsonException)
            {
                return new List<CustomTarget>();
            }
        }

        /// <summary>Adds the install at <paramref name="path"/>, or renames the existing entry for the same folder.</summary>
        internal static void RememberCustomTarget(string name, string path, string prefKey = CustomTargetsPrefKey)
        {
            var full = NormalizeTargetPath(path);
            var targets = ReadCustomTargets(prefKey);
            var existing = targets.FirstOrDefault(t => SamePath(t.path, full));
            if (existing != null)
                existing.name = name;
            else
                targets.Add(new CustomTarget { name = name, path = full });
            WriteCustomTargets(targets, prefKey);
        }

        /// <summary>Drops the entry for <paramref name="path"/> from the list; the installed files stay where they are.</summary>
        internal static void ForgetCustomTarget(string path, string prefKey = CustomTargetsPrefKey, string iconDir = null)
        {
            var targets = ReadCustomTargets(prefKey);
            var removed = targets.Where(t => SamePath(t.path, path)).ToList();
            if (removed.Count == 0)
                return;
            targets.RemoveAll(removed.Contains);
            WriteCustomTargets(targets, prefKey);
            foreach (var target in removed)
                DeleteUnusedIcon(target.icon, targets, iconDir ?? CustomIconDir);
        }

        /// <summary>One install target per remembered custom install; it installs the main skill only, like InstallCustom.</summary>
        public static IEnumerable<InstallTarget> EnumerateCustomTargets() => EnumerateCustomTargets(CustomTargetsPrefKey);

        internal static IEnumerable<InstallTarget> EnumerateCustomTargets(string prefKey)
        {
            foreach (var target in ReadCustomTargets(prefKey))
            {
                string path = target.path, name = target.name;
                yield return MakeTarget(name, true, name, path, () => File.Exists(Path.Combine(path, "SKILL.md")),
                    () => InstallSkill(path, "Custom Path", name, withEvalSkill: false));
            }
        }

        private static void WriteCustomTargets(List<CustomTarget> targets, string prefKey) =>
            EditorPrefs.SetString(prefKey, JsonConvert.SerializeObject(targets, SkillsCommon.JsonSettings));

        private static string NormalizeTargetPath(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        private static bool SamePath(string a, string b) =>
            string.Equals(NormalizeTargetPath(a), NormalizeTargetPath(b),
                Application.platform == RuntimePlatform.WindowsEditor ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        /// <summary>
        /// True when <paramref name="path"/> itself is a symlink or Windows directory junction (ReparsePoint).
        /// </summary>
        internal static bool IsSymbolicLink(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            try
            {
                if (!Directory.Exists(path) && !File.Exists(path))
                    return false;
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// True when an installed skill copy at <paramref name="targetPath"/> is managed externally (for example by
        /// <c>npx skills add</c>) rather than by the UnitySkills panel: either the folder itself is a symlink/junction,
        /// or it is a full shipped copy (<c>SKILL.md</c> + <c>scripts/unity_skills.py</c>) lacking both
        /// <c>scripts/install_manifest.json</c> and <c>scripts/agent_config.json</c>. Legacy 2.9.x panel installs carry
        /// <c>agent_config.json</c> and therefore remain panel-managed.
        /// </summary>
        internal static bool IsExternallyManaged(string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath))
                return false;
            if (IsSymbolicLink(targetPath))
                return true;
            if (!Directory.Exists(targetPath) || !File.Exists(Path.Combine(targetPath, "SKILL.md")))
                return false;

            string scriptsDir = Path.Combine(targetPath, "scripts");
            if (!File.Exists(Path.Combine(scriptsDir, "unity_skills.py")))
                return false;

            bool hasPanelStamp =
                File.Exists(Path.Combine(scriptsDir, InstallManifestFileName)) ||
                File.Exists(Path.Combine(scriptsDir, "agent_config.json"));
            return !hasPanelStamp;
        }

        // internal: the uninstall regression tests drive this against a temp target directly (tests are
        // InternalsVisibleTo this assembly), so the fixture never has to reach a real install location.
        internal static (bool success, string message) UninstallSkill(string targetPath, string name)
        {
            if (!Directory.Exists(targetPath) && !IsSymbolicLink(targetPath))
                return (false, $"{name} skill not installed at this location");

            UninstallFolder(targetPath, GetSkillTemplateRoot);
            UninstallFolder(EvalSkillFolderPath(targetPath), GetEvalSkillTemplateRoot);
            SkillsLogger.Log("Uninstalled skill from: " + targetPath);
            return (true, targetPath);
        }

        private static void UninstallFolder(string folderPath, Func<string> resolveTemplateRoot)
        {
            if (IsSymbolicLink(folderPath))
            {
                // Remove only the symlink/junction itself so external canonical skill stores stay intact.
                Directory.Delete(folderPath, recursive: false);
                return;
            }

            if (!Directory.Exists(folderPath))
                return;

            string templateRoot;
            try { templateRoot = resolveTemplateRoot(); }
            catch (DirectoryNotFoundException)
            {
                // Exotic setup without a resolvable template: fall back to removing the whole
                // destination directory, which may also take files the user added into it.
                SkillsLogger.LogWarning("Uninstalling via full directory delete because the skill template root could not be resolved; user-added files under " + folderPath + " may be removed.");
                Directory.Delete(folderPath, true);
                return;
            }

            DeleteInstalledTemplateTree(templateRoot, folderPath);
        }

        /// <summary>
        /// Removes only the paths the installed template owns: files an earlier template installed that the current
        /// one no longer ships (<see cref="RemoveRetiredFiles"/>), every template file mirrored under
        /// <paramref name="targetPath"/>, the installer-written scripts/agent_config.json and install manifest (not part
        /// of the template), then the now-empty directories of the template tree deepest-first. Files the
        /// user added keep their directories — and the destination root — alive.
        /// </summary>
        private static void DeleteInstalledTemplateTree(string templateRoot, string targetPath)
        {
            var templateFiles = Directory.GetFiles(templateRoot, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(templateRoot, file))
                .Where(relativePath => !ShouldSkipTemplatePath(relativePath))
                .Select(ToManifestPath);
            RemoveRetiredFiles(targetPath, ReadInstallManifest(targetPath), templateFiles);

            var templateDirectories = Directory.GetDirectories(templateRoot, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(templateRoot, path))
                .Where(relativePath => !ShouldSkipTemplatePath(relativePath))
                .ToList();

            var templateDirectoriesSet = new HashSet<string>(
                templateDirectories.Select(NormalizeRelativePath), StringComparer.OrdinalIgnoreCase);

            foreach (var file in Directory.GetFiles(templateRoot, "*", SearchOption.AllDirectories))
            {
                string relativePath = Path.GetRelativePath(templateRoot, file);
                if (ShouldSkipTemplatePath(relativePath))
                    continue;

                // A template file inside a skipped directory can never match the copy contract; it only
                // occurs when the template itself violates it, and the destination file may be user content.
                string parent = NormalizeRelativePath(Path.GetDirectoryName(relativePath));
                while (!string.IsNullOrEmpty(parent))
                {
                    if (!templateDirectoriesSet.Contains(parent))
                        goto NextFile;
                    parent = NormalizeRelativePath(Path.GetDirectoryName(parent));
                }

                string destination = Path.Combine(targetPath, relativePath);
                if (File.Exists(destination))
                    File.Delete(destination);

                NextFile:;
            }

            // Installer-written version stamp and manifest, skipped from the template copy itself.
            string agentConfig = Path.Combine(targetPath, "scripts", "agent_config.json");
            if (File.Exists(agentConfig))
                File.Delete(agentConfig);
            string manifest = InstallManifestPath(targetPath);
            if (File.Exists(manifest))
                File.Delete(manifest);

            foreach (var relativePath in templateDirectories
                .OrderByDescending(path => path.Count(c => c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar))
                .ThenByDescending(path => path.Length))
            {
                string directory = Path.Combine(targetPath, relativePath);
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    Directory.Delete(directory);
            }

            if (!Directory.EnumerateFileSystemEntries(targetPath).Any())
                Directory.Delete(targetPath);
        }

        private static string NormalizeRelativePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return string.Empty;
            return path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
                .TrimEnd(Path.DirectorySeparatorChar);
        }

        /// <summary>
        /// Installs the runtime skill into <paramref name="targetPath"/> and, when <paramref name="withEvalSkill"/> is set,
        /// the evaluation skill into its sibling folder in the same skills directory. Both templates resolve before either folder is written.
        /// A custom path is the skill folder the user picked, so it never gets a sibling.
        /// </summary>
        // internal: the installer tests seed a temp skills directory through it (tests are InternalsVisibleTo this assembly).
        internal static (bool success, string message) InstallSkill(string targetPath, string name, string agentId, string instructionFilePath = null, bool withEvalSkill = true)
        {
            var skillTemplate = GetSkillTemplateRoot();
            var evalTemplate = withEvalSkill ? GetEvalSkillTemplateRoot() : null;
            InstallFolder(targetPath, skillTemplate, agentId);
            if (withEvalSkill)
                InstallFolder(EvalSkillFolderPath(targetPath), evalTemplate, agentId);

            // Optional "prefer Unity Skills" guide line in the tool's root instruction file
            // (CLAUDE.md / AGENTS.md / GEMINI.md). Gated by the feature toggle inside the service.
            if (instructionFilePath != null)
                AgentInstructionService.UpsertIfEnabled(instructionFilePath);

            SkillsLogger.Log($"Installed skill to: {targetPath} (Agent: {agentId})");
            return (true, targetPath);
        }

        /// <summary>Copies one template folder into <paramref name="targetPath"/>, then writes its agent config and install manifest.</summary>
        private static void InstallFolder(string targetPath, string templateRoot, string agentId)
        {
            if (IsSymbolicLink(targetPath))
            {
                // Replace an externally managed symlink with a standalone copy when the user explicitly takes over.
                Directory.Delete(targetPath, recursive: false);
            }

            if (!Directory.Exists(targetPath))
                Directory.CreateDirectory(targetPath);

            // Must use UTF-8 without BOM: if a BOM (EF BB BF) appears before the leading `---`, some agents refuse to parse the YAML frontmatter.
            var utf8NoBom = SkillsCommon.Utf8NoBom;
            var previousManifest = ReadInstallManifest(targetPath);
            var installed = CopyTemplateDirectory(templateRoot, targetPath, utf8NoBom);

            // Write agent config for automatic agent identity detection
            var scriptsPath = Path.Combine(targetPath, "scripts");
            if (!Directory.Exists(scriptsPath))
                Directory.CreateDirectory(scriptsPath);
            // "version" lets SkillInstallSyncService tell whether a copy shared between projects (global scope) is
            // already newer than this project's package, so a lagging project never downgrades it.
            var agentConfig = $"{{\"agentId\": \"{agentId}\", \"version\": \"{SkillsLogger.Version}\", \"installedAt\": \"{DateTime.UtcNow:O}\"}}";
            File.WriteAllText(Path.Combine(scriptsPath, "agent_config.json"), agentConfig, utf8NoBom);

            RemoveRetiredFiles(targetPath, previousManifest, installed.Keys);
            var manifest = new InstallManifest { version = SkillsLogger.Version };
            foreach (var pair in installed.OrderBy(p => p.Key, StringComparer.Ordinal))
                manifest.files[pair.Key] = pair.Value;
            File.WriteAllText(InstallManifestPath(targetPath), JsonConvert.SerializeObject(manifest, Formatting.Indented), utf8NoBom);
        }

        /// <summary>The evaluation skill's folder beside the runtime skill's <paramref name="targetPath"/>, in the same skills directory.</summary>
        private static string EvalSkillFolderPath(string targetPath) =>
            Path.Combine(Path.GetDirectoryName(targetPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), EvalSkillFolderName);

        private static string GetSkillTemplateRoot() => GetTemplateRoot(SkillFolderName);

        private static string GetEvalSkillTemplateRoot() => GetTemplateRoot(EvalSkillFolderName);

        /// <summary>Finds the template folder <paramref name="folderName"/> in the project root, the package, or beside/inside the package.</summary>
        private static string GetTemplateRoot(string folderName)
        {
            string templateRoot;

            // 1. Project root (development / local clone)
            templateRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", folderName));
            if (Directory.Exists(templateRoot))
                return templateRoot;

            // 2. Inside the UPM package (<folderName>~ is the tilde hidden directory shipped with the package)
            PackageRootLocator.TryGet(out var resolvedPath);

            if (!string.IsNullOrEmpty(resolvedPath))
            {
                // Tilde hidden directory inside the package
                templateRoot = Path.GetFullPath(Path.Combine(resolvedPath, folderName + "~"));
                if (Directory.Exists(templateRoot))
                    return templateRoot;

                // Sibling of the package root (the case of a full-repo clone via git ?path=)
                templateRoot = Path.GetFullPath(Path.Combine(resolvedPath, "..", folderName));
                if (Directory.Exists(templateRoot))
                    return templateRoot;

                // Subdirectory of the package root
                templateRoot = Path.GetFullPath(Path.Combine(resolvedPath, folderName));
                if (Directory.Exists(templateRoot))
                    return templateRoot;
            }

            throw new DirectoryNotFoundException(
                $"{folderName} template folder not found. " +
                $"Checked: project root, package path ({resolvedPath ?? "N/A"}). " +
                $"Please reinstall the package.");
        }

        // Only run on a manual update. Shared installs can come from a different beta with the same version.
        internal static bool TemplateDiffers(string targetPath, bool withEvalSkill = true) =>
            FolderDiffers(GetSkillTemplateRoot(), targetPath) ||
            (withEvalSkill && FolderDiffers(GetEvalSkillTemplateRoot(), EvalSkillFolderPath(targetPath)));

        private static bool FolderDiffers(string sourceRoot, string targetRoot)
        {
            var previous = ReadInstallManifest(targetRoot);
            var shipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string relativePath = Path.GetRelativePath(sourceRoot, file);
                if (ShouldSkipTemplatePath(relativePath))
                    continue;

                shipped.Add(ToManifestPath(relativePath));
                string destination = Path.Combine(targetRoot, relativePath);
                if (!File.Exists(destination))
                    return true;

                // Compare the bytes the installer would write, including LF normalization and BOM removal.
                var expected = IsTextTemplate(file)
                    ? SkillsCommon.Utf8NoBom.GetBytes(ReadTemplateText(file))
                    : File.ReadAllBytes(file);
                if (!expected.SequenceEqual(File.ReadAllBytes(destination)))
                    return true;
            }

            // Retired entries trigger the normal hash-guarded cleanup. Untracked local files are irrelevant.
            return previous != null && previous.files.Keys.Any(key => !shipped.Contains(key));
        }

        /// <summary>Copies the template and returns each written file's manifest path and content hash.</summary>
        private static Dictionary<string, string> CopyTemplateDirectory(string sourceRoot, string targetRoot, Encoding encoding)
        {
            var installed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var directory in Directory.GetDirectories(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string relativePath = Path.GetRelativePath(sourceRoot, directory);
                if (ShouldSkipTemplatePath(relativePath))
                    continue;

                Directory.CreateDirectory(Path.Combine(targetRoot, relativePath));
            }

            foreach (var file in Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string relativePath = Path.GetRelativePath(sourceRoot, file);
                if (ShouldSkipTemplatePath(relativePath))
                    continue;

                string destination = Path.Combine(targetRoot, relativePath);
                string destinationDirectory = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(destinationDirectory) && !Directory.Exists(destinationDirectory))
                    Directory.CreateDirectory(destinationDirectory);

                WriteTemplateFile(file, destination, encoding);
                installed[ToManifestPath(relativePath)] = HashFile(destination);
            }
            return installed;
        }

        private static bool ShouldSkipTemplatePath(string relativePath)
        {
            string normalized = relativePath.Replace('\\', '/');
            return normalized.Contains("/__pycache__/") ||
                   normalized.EndsWith("/__pycache__", StringComparison.OrdinalIgnoreCase) ||
                   normalized.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase) ||
                   normalized.EndsWith("agent_config.json", StringComparison.OrdinalIgnoreCase) ||
                   normalized.EndsWith(InstallManifestFileName, StringComparison.OrdinalIgnoreCase);
        }

        internal const string InstallManifestFileName = "install_manifest.json";

        /// <summary>
        /// Template files removed before install manifests existed. Only copies without a manifest (2.9.x and earlier)
        /// rely on this list; copies with a manifest find removed files through it.
        /// </summary>
        private static readonly string[] LegacyRetiredTemplatePaths =
        {
            "references/SKILL_FULL.md",
            "references/getting_started.md",
            "skills/detailed_report.txt",
            "test_cinemachine_deep.py",
            "test_cinemachine_v16.py",
            "references/index.md",
            "references/2d.md",
            "references/3d.md",
            "references/animation.md",
            "references/assets.md",
            "references/audio.md",
            "references/editor.md",
            "references/networking.md",
            "references/optimization.md",
            "references/other.md",
            "references/physics.md",
            "references/platform.md",
            "references/rendering.md",
            "references/scene_management.md",
            "references/scripting.md",
            "references/services.md",
            "references/shaders.md",
            "references/ui.md",
            "references/xr.md",
        };

        /// <summary>
        /// Entry docs that were named SKILL.md before the rename to INDEX.md / MODULE.md. A copy without a manifest
        /// would otherwise keep them, and the discovery scan would register them again. Only the SKILL.md next to an
        /// installed MODULE.md (or the index) is returned, so user-made skill folders are never candidates.
        /// </summary>
        private static IEnumerable<string> LegacyRenamedEntryPaths(IEnumerable<string> keep)
        {
            foreach (string path in keep)
            {
                if (string.Equals(path, "skills/INDEX.md", StringComparison.OrdinalIgnoreCase))
                {
                    yield return "skills/SKILL.md";
                    continue;
                }

                string[] parts = path.Split('/');
                if (parts.Length == 3 && string.Equals(parts[0], "skills", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(parts[2], "MODULE.md", StringComparison.OrdinalIgnoreCase))
                    yield return $"skills/{parts[1]}/SKILL.md";
            }
        }

        /// <summary>What an install wrote: template paths (forward slashes) and the SHA256 of each installed file.</summary>
        private sealed class InstallManifest
        {
            public int schemaVersion = 1;
            public string version;
            public Dictionary<string, string> files = new Dictionary<string, string>();
        }

        private static string InstallManifestPath(string targetPath) =>
            Path.Combine(targetPath, "scripts", InstallManifestFileName);

        private static string ToManifestPath(string relativePath) => relativePath.Replace('\\', '/');

        /// <summary>The manifest of the copy at <paramref name="targetPath"/>, or null when it has none or it is unreadable.</summary>
        private static InstallManifest ReadInstallManifest(string targetPath)
        {
            try
            {
                string path = InstallManifestPath(targetPath);
                if (!File.Exists(path))
                    return null;
                var manifest = JsonConvert.DeserializeObject<InstallManifest>(File.ReadAllText(path, Encoding.UTF8));
                return manifest?.files != null ? manifest : null;
            }
            catch (Exception)
            {
                // A corrupt manifest is treated like a copy made before manifests existed.
                return null;
            }
        }

        /// <summary>
        /// Deletes files an earlier install wrote that are not in <paramref name="keep"/>, then the directories that
        /// leaves empty (never <paramref name="targetPath"/> itself). With a manifest, a file goes only while its
        /// content still matches what was installed, so a hand-edited retired file survives; a copy without one is
        /// cleaned by <see cref="LegacyRetiredTemplatePaths"/>. <paramref name="keep"/> is compared case-insensitively:
        /// on a case-insensitive file system a case-only rename names the file just written.
        /// </summary>
        private static void RemoveRetiredFiles(string targetPath, InstallManifest previous, IEnumerable<string> keep)
        {
            var kept = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
            var candidates = previous != null
                ? previous.files.Select(pair => (path: pair.Key, hash: pair.Value))
                : LegacyRetiredTemplatePaths.Concat(LegacyRenamedEntryPaths(kept)).Select(path => (path, hash: (string)null));

            foreach (var (relativePath, hash) in candidates)
            {
                if (string.IsNullOrEmpty(relativePath) || kept.Contains(relativePath) || !IsContainedRelativePath(relativePath))
                    continue;

                string file = Path.Combine(targetPath, relativePath);
                if (!File.Exists(file))
                    continue;
                if (previous != null && !string.Equals(HashFile(file), hash, StringComparison.OrdinalIgnoreCase))
                {
                    SkillsLogger.LogVerbose($"Kept a retired skill file changed since it was installed: {file}");
                    continue;
                }

                File.Delete(file);
                DeleteEmptyParents(Path.GetDirectoryName(file), targetPath);
            }
        }

        /// <summary>A manifest is a file in the user's folder: only relative paths that stay inside the copy are honoured.</summary>
        private static bool IsContainedRelativePath(string relativePath) =>
            !Path.IsPathRooted(relativePath) && !relativePath.Split('/', '\\').Contains("..");

        private static void DeleteEmptyParents(string directory, string targetPath)
        {
            string root = Path.GetFullPath(targetPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string current = Path.GetFullPath(directory);
            while (current.Length > root.Length &&
                   current.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                   Directory.Exists(current) && !Directory.EnumerateFileSystemEntries(current).Any())
            {
                Directory.Delete(current);
                current = Path.GetDirectoryName(current);
            }
        }

        private static string HashFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty);
        }

        private static bool IsTextTemplate(string sourceFile)
        {
            string extension = Path.GetExtension(sourceFile);
            return
                extension.Equals(".md", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".py", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".json", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".yaml", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".yml", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".txt", StringComparison.OrdinalIgnoreCase);
        }

        private static string ReadTemplateText(string file) =>
            File.ReadAllText(file, Encoding.UTF8).Replace("\r\n", "\n");

        private static void WriteTemplateFile(string sourceFile, string destinationFile, Encoding encoding)
        {
            if (!IsTextTemplate(sourceFile))
            {
                File.Copy(sourceFile, destinationFile, true);
                return;
            }

            File.WriteAllText(destinationFile, ReadTemplateText(sourceFile), encoding);
        }
    }
}

// Producer:Betsy
