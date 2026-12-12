using UnityEngine;
using System;
using System.Collections.Generic;
using System.IO;

namespace UnitySkills
{
    public static partial class SkillInstaller
    {
        // Open Agent Skills standard shared path (.agents/skills / ~/.agents/skills):
        // discovered automatically by Codex, Antigravity, Cursor, GitHub Copilot, Gemini CLI,
        // OpenCode, Kimi Code, Windsurf, Cline, Roo Code, Kiro, and Goose.
        public static string StandardProjectPath => Path.Combine(Application.dataPath, "..", ".agents", "skills", SkillFolderName);
        public static string StandardGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".agents", "skills", SkillFolderName);

        // Claude Code path: Claude accepts any folder name
        public static string ClaudeProjectPath => Path.Combine(Application.dataPath, "..", ".claude", "skills", SkillFolderName);
        public static string ClaudeGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "skills", SkillFolderName);

        // Antigravity paths - https://antigravity.google/docs/skills
        // The workspace path is shared with Codex via .agents/skills (the open Agent Skills standard).
        // ~/.gemini/config/skills is shared by Antigravity App, CLI and IDE. The legacy global path is
        // still discovered by the standalone IDE, but not by the App or CLI.
        public static string AntigravityProjectPath => StandardProjectPath;
        public static string AntigravityGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "config", "skills", SkillFolderName);
        internal static string LegacyAntigravityGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "antigravity", "skills", SkillFolderName);

        // Codex path - https://developers.openai.com/codex/skills
        // Both project and global scopes follow the open .agents/skills standard.
        public static string CodexProjectPath => StandardProjectPath;
        public static string CodexGlobalPath => StandardGlobalPath;

        // Cursor path - https://cursor.com/docs/context/skills
        public static string CursorProjectPath => Path.Combine(Application.dataPath, "..", ".cursor", "skills", SkillFolderName);
        public static string CursorGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cursor", "skills", SkillFolderName);

        // GitHub Copilot (VS Code) path - https://code.visualstudio.com/docs/copilot/customization/agent-skills
        public static string CopilotProjectPath => Path.Combine(Application.dataPath, "..", ".github", "skills", SkillFolderName);
        public static string CopilotGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot", "skills", SkillFolderName);

        // Gemini CLI path - https://geminicli.com
        public static string GeminiCliProjectPath => Path.Combine(Application.dataPath, "..", ".gemini", "skills", SkillFolderName);
        public static string GeminiCliGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini", "skills", SkillFolderName);

        // OpenCode path - https://opencode.ai/docs/skills
        public static string OpenCodeProjectPath => Path.Combine(Application.dataPath, "..", ".opencode", "skills", SkillFolderName);
        public static string OpenCodeGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "opencode", "skills", SkillFolderName);

        // Kimi Code path - https://www.kimi.com/code/docs/kimi-code-cli/customization/skills.html
        // Current official Kimi Code brand paths are .kimi/skills (project) and ~/.kimi/skills (global, or $KIMI_CODE_HOME).
        // Legacy .kimi-code/skills copies are still detected and migrated cleanly on install/uninstall.
        public static string KimiCodeProjectPath => Path.Combine(Application.dataPath, "..", ".kimi", "skills", SkillFolderName);
        public static string KimiCodeGlobalPath => Path.Combine(KimiCodeHome, "skills", SkillFolderName);
        internal static string LegacyKimiCodeProjectPath => Path.Combine(Application.dataPath, "..", ".kimi-code", "skills", SkillFolderName);
        internal static string LegacyKimiCodeGlobalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".kimi-code", "skills", SkillFolderName);

        /// <summary>
        /// Resolves $KIMI_CODE_HOME (default ~/.kimi). Only visible when Unity was launched
        /// from a shell that exported this variable; otherwise falls back to the documented default.
        /// Internal so AgentInstructionService can point at the same home for the AGENTS.md guide line.
        /// </summary>
        internal static string KimiCodeHome
        {
            get
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var configured = Environment.GetEnvironmentVariable("KIMI_CODE_HOME");
                if (string.IsNullOrWhiteSpace(configured))
                    return Path.Combine(home, ".kimi");

                configured = configured.Trim();
                // A shell doesn't expand a leading "~" when it's inside quotes, so it's handled here manually,
                // otherwise a directory literally named "~" would get created next to the project.
                if (configured == "~")
                    return home;
                if (configured.StartsWith("~/", StringComparison.Ordinal) || configured.StartsWith("~\\", StringComparison.Ordinal))
                    return Path.Combine(home, configured.Substring(2));

                return configured;
            }
        }

        public static bool IsStandardProjectInstalled => HasSkill(StandardProjectPath);
        public static bool IsStandardGlobalInstalled => HasSkill(StandardGlobalPath);
        public static bool IsClaudeProjectInstalled => HasSkill(ClaudeProjectPath);
        public static bool IsClaudeGlobalInstalled => HasSkill(ClaudeGlobalPath);
        public static bool IsAntigravityProjectInstalled => HasSkill(AntigravityProjectPath);
        public static bool IsAntigravityGlobalInstalled => IsAntigravityGlobalInstalledAt(AntigravityGlobalPath, LegacyAntigravityGlobalPath);
        public static bool IsCodexProjectInstalled => HasSkill(CodexProjectPath);
        public static bool IsCodexGlobalInstalled => HasSkill(CodexGlobalPath);
        public static bool IsCursorProjectInstalled => HasSkill(CursorProjectPath);
        public static bool IsCursorGlobalInstalled => HasSkill(CursorGlobalPath);
        public static bool IsCopilotProjectInstalled => HasSkill(CopilotProjectPath);
        public static bool IsCopilotGlobalInstalled => HasSkill(CopilotGlobalPath);
        public static bool IsGeminiCliProjectInstalled => HasSkill(GeminiCliProjectPath);
        public static bool IsGeminiCliGlobalInstalled => HasSkill(GeminiCliGlobalPath);
        public static bool IsOpenCodeProjectInstalled => HasSkill(OpenCodeProjectPath);
        public static bool IsOpenCodeGlobalInstalled => HasSkill(OpenCodeGlobalPath);
        public static bool IsKimiCodeProjectInstalled => HasSkill(KimiCodeProjectPath) || HasSkill(LegacyKimiCodeProjectPath);
        public static bool IsKimiCodeGlobalInstalled => HasSkill(KimiCodeGlobalPath) || HasSkill(LegacyKimiCodeGlobalPath);

        private static bool HasSkill(string targetPath) =>
            Directory.Exists(targetPath) && File.Exists(Path.Combine(targetPath, "SKILL.md"));

        internal static bool IsAntigravityGlobalInstalledAt(string targetPath, string legacyPath) =>
            HasSkill(targetPath) || HasSkill(legacyPath);

        internal static string ReadAntigravityGlobalInstalledVersion() =>
            ReadAntigravityGlobalInstalledVersionAt(AntigravityGlobalPath, LegacyAntigravityGlobalPath);

        internal static string ReadAntigravityGlobalInstalledVersionAt(string targetPath, string legacyPath)
        {
            if (!HasSkill(targetPath) || HasSkill(legacyPath))
                return null;
            return ReadInstalledVersion(targetPath);
        }

        internal static string ReadKimiCodeInstalledVersion(bool global)
        {
            var target = global ? KimiCodeGlobalPath : KimiCodeProjectPath;
            var legacy = global ? LegacyKimiCodeGlobalPath : LegacyKimiCodeProjectPath;
            return ReadAntigravityGlobalInstalledVersionAt(target, legacy);
        }

        public static (bool success, string message) InstallStandard(bool global) =>
            RunInstall(global ? StandardGlobalPath : StandardProjectPath, "Standard (.agents/skills)", AgentInstructionService.AgentStandard, global);

        public static (bool success, string message) UninstallStandard(bool global) =>
            RunUninstall(global ? StandardGlobalPath : StandardProjectPath, "Standard (.agents/skills)");

        public static (bool success, string message) InstallClaude(bool global) =>
            RunInstall(global ? ClaudeGlobalPath : ClaudeProjectPath, "Claude Code", AgentInstructionService.AgentClaudeCode, global);

        public static (bool success, string message) UninstallClaude(bool global) =>
            RunUninstall(global ? ClaudeGlobalPath : ClaudeProjectPath, "Claude Code");

        public static (bool success, string message) InstallAntigravity(bool global)
        {
            try
            {
                var targetPath = global ? AntigravityGlobalPath : AntigravityProjectPath;
                (bool success, string message) Install() => InstallSkill(targetPath, "Antigravity", AgentInstructionService.AgentAntigravity,
                    AgentInstructionService.GetInstructionFilePath(AgentInstructionService.AgentAntigravity, global));
                return global
                    ? MigrateLegacyAntigravityGlobal(targetPath, LegacyAntigravityGlobalPath, Install)
                    : Install();
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static (bool success, string message) UninstallAntigravity(bool global)
        {
            try
            {
                var targetPath = global ? AntigravityGlobalPath : AntigravityProjectPath;
                return global
                    ? UninstallAntigravityGlobal(targetPath, LegacyAntigravityGlobalPath)
                    : UninstallSkill(targetPath, "Antigravity");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        internal static (bool success, string message) MigrateLegacyAntigravityGlobal(
            string targetPath, string legacyPath, Func<(bool success, string message)> install) =>
            MigrateLegacyInstall(targetPath, legacyPath, "Antigravity (legacy)", install);

        internal static (bool success, string message) UninstallAntigravityGlobal(string targetPath, string legacyPath) =>
            UninstallWithLegacy(targetPath, legacyPath, "Antigravity");

        public static (bool success, string message) InstallCodex(bool global) =>
            RunInstall(global ? CodexGlobalPath : CodexProjectPath, "Codex", AgentInstructionService.AgentCodex, global);

        public static (bool success, string message) UninstallCodex(bool global) =>
            RunUninstall(global ? CodexGlobalPath : CodexProjectPath, "Codex");

        public static (bool success, string message) InstallCursor(bool global) =>
            RunInstall(global ? CursorGlobalPath : CursorProjectPath, "Cursor", AgentInstructionService.AgentCursor, global);

        public static (bool success, string message) UninstallCursor(bool global) =>
            RunUninstall(global ? CursorGlobalPath : CursorProjectPath, "Cursor");

        public static (bool success, string message) InstallCopilot(bool global) =>
            RunInstall(global ? CopilotGlobalPath : CopilotProjectPath, "GitHub Copilot", AgentInstructionService.AgentCopilot, global);

        public static (bool success, string message) UninstallCopilot(bool global) =>
            RunUninstall(global ? CopilotGlobalPath : CopilotProjectPath, "GitHub Copilot");

        public static (bool success, string message) InstallGeminiCli(bool global) =>
            RunInstall(global ? GeminiCliGlobalPath : GeminiCliProjectPath, "Gemini CLI", AgentInstructionService.AgentGeminiCli, global);

        public static (bool success, string message) UninstallGeminiCli(bool global) =>
            RunUninstall(global ? GeminiCliGlobalPath : GeminiCliProjectPath, "Gemini CLI");

        public static (bool success, string message) InstallOpenCode(bool global) =>
            RunInstall(global ? OpenCodeGlobalPath : OpenCodeProjectPath, "OpenCode", AgentInstructionService.AgentOpenCode, global);

        public static (bool success, string message) UninstallOpenCode(bool global) =>
            RunUninstall(global ? OpenCodeGlobalPath : OpenCodeProjectPath, "OpenCode");

        public static (bool success, string message) InstallKimiCode(bool global)
        {
            try
            {
                var targetPath = global ? KimiCodeGlobalPath : KimiCodeProjectPath;
                var legacyPath = global ? LegacyKimiCodeGlobalPath : LegacyKimiCodeProjectPath;
                (bool success, string message) Install() => InstallSkill(targetPath, "Kimi Code", AgentInstructionService.AgentKimiCode,
                    AgentInstructionService.GetInstructionFilePath(AgentInstructionService.AgentKimiCode, global));
                return MigrateLegacyInstall(targetPath, legacyPath, "Kimi Code (legacy)", Install);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        public static (bool success, string message) UninstallKimiCode(bool global)
        {
            try
            {
                var targetPath = global ? KimiCodeGlobalPath : KimiCodeProjectPath;
                var legacyPath = global ? LegacyKimiCodeGlobalPath : LegacyKimiCodeProjectPath;
                return UninstallWithLegacy(targetPath, legacyPath, "Kimi Code");
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        private static (bool success, string message) RunInstall(string targetPath, string label, string agentId, bool global)
        {
            try
            {
                return InstallSkill(targetPath, label, agentId,
                    AgentInstructionService.GetInstructionFilePath(agentId, global));
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        private static (bool success, string message) RunUninstall(string targetPath, string label)
        {
            try
            {
                return UninstallSkill(targetPath, label);
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        private static (bool success, string message) MigrateLegacyInstall(
            string targetPath, string legacyPath, string legacyLabel, Func<(bool success, string message)> install)
        {
            if (!Directory.Exists(legacyPath) || SamePath(targetPath, legacyPath))
                return install();

            if (HasSkill(targetPath) &&
                CompareInstalledVersion(ReadInstalledVersion(targetPath), SkillsLogger.Version) == InstalledVersionState.Newer)
            {
                var cleanupOnly = UninstallSkill(legacyPath, legacyLabel);
                return cleanupOnly.success
                    ? (true, targetPath)
                    : (false, $"Kept newer copy at {targetPath}, but legacy cleanup failed: {cleanupOnly.message}");
            }

            var result = install();
            if (!result.success)
                return result;

            var cleanup = UninstallSkill(legacyPath, legacyLabel);
            return cleanup.success
                ? result
                : (false, $"Installed to {targetPath}, but legacy cleanup failed: {cleanup.message}");
        }

        private static (bool success, string message) UninstallWithLegacy(string targetPath, string legacyPath, string label)
        {
            bool removed = false;
            string removedPath = null;
            var paths = SamePath(targetPath, legacyPath) ? new[] { targetPath } : new[] { targetPath, legacyPath };
            foreach (var path in paths)
            {
                if (!Directory.Exists(path))
                    continue;
                var result = UninstallSkill(path, label);
                if (!result.success)
                    return result;
                removed = true;
                removedPath = path;
            }
            return removed
                ? (true, removedPath)
                : (false, $"{label} skill not installed at this location");
        }

        /// <summary>
        /// Runtime description of an install target (tool x scope). The panel and the auto-sync
        /// share this single detect/install entry point, avoiding two separate copies of the copy logic drifting apart.
        /// </summary>
        public sealed class InstallTarget
        {
            public string DisplayName;
            public string Path;
            /// <summary>Agent id understood by <see cref="AgentInstructionService"/> (e.g. "ClaudeCode").</summary>
            public string AgentId;
            /// <summary>Project scope installs sit under the project root; global ones under the user's home.</summary>
            public bool IsGlobal;
            public Func<bool> IsInstalled;
            /// <summary>Version stamped on the installed copy, or null when it can't be determined (see <see cref="ReadInstalledVersion"/>).</summary>
            public Func<string> InstalledVersion;
            public Func<(bool success, string message)> Install;
        }

        /// <summary>
        /// Enumerates all built-in install targets (9 entries x project/global scope).
        /// Note that Standard, Codex, and Antigravity's project-level paths share .agents/skills; callers that need to
        /// de-duplicate by path must handle that themselves.
        /// </summary>
        public static IEnumerable<InstallTarget> EnumerateTargets()
        {
            yield return MakeTarget(AgentInstructionService.AgentStandard, false, "Standard .agents/skills (Project)", StandardProjectPath, () => IsStandardProjectInstalled, () => InstallStandard(false));
            yield return MakeTarget(AgentInstructionService.AgentStandard, true, "Standard .agents/skills (Global)", StandardGlobalPath, () => IsStandardGlobalInstalled, () => InstallStandard(true));
            yield return MakeTarget(AgentInstructionService.AgentClaudeCode, false, "Claude Code (Project)", ClaudeProjectPath, () => IsClaudeProjectInstalled, () => InstallClaude(false));
            yield return MakeTarget(AgentInstructionService.AgentClaudeCode, true, "Claude Code (Global)", ClaudeGlobalPath, () => IsClaudeGlobalInstalled, () => InstallClaude(true));
            yield return MakeTarget(AgentInstructionService.AgentCodex, false, "Codex (Project)", CodexProjectPath, () => IsCodexProjectInstalled, () => InstallCodex(false));
            yield return MakeTarget(AgentInstructionService.AgentCodex, true, "Codex (Global)", CodexGlobalPath, () => IsCodexGlobalInstalled, () => InstallCodex(true));
            yield return MakeTarget(AgentInstructionService.AgentAntigravity, false, "Antigravity (Project)", AntigravityProjectPath, () => IsAntigravityProjectInstalled, () => InstallAntigravity(false));
            yield return MakeTarget(AgentInstructionService.AgentAntigravity, true, "Antigravity (Global)", AntigravityGlobalPath, () => IsAntigravityGlobalInstalled, () => InstallAntigravity(true), ReadAntigravityGlobalInstalledVersion);
            yield return MakeTarget(AgentInstructionService.AgentCursor, false, "Cursor (Project)", CursorProjectPath, () => IsCursorProjectInstalled, () => InstallCursor(false));
            yield return MakeTarget(AgentInstructionService.AgentCursor, true, "Cursor (Global)", CursorGlobalPath, () => IsCursorGlobalInstalled, () => InstallCursor(true));
            yield return MakeTarget(AgentInstructionService.AgentCopilot, false, "GitHub Copilot (Project)", CopilotProjectPath, () => IsCopilotProjectInstalled, () => InstallCopilot(false));
            yield return MakeTarget(AgentInstructionService.AgentCopilot, true, "GitHub Copilot (Global)", CopilotGlobalPath, () => IsCopilotGlobalInstalled, () => InstallCopilot(true));
            yield return MakeTarget(AgentInstructionService.AgentGeminiCli, false, "Gemini CLI (Project)", GeminiCliProjectPath, () => IsGeminiCliProjectInstalled, () => InstallGeminiCli(false));
            yield return MakeTarget(AgentInstructionService.AgentGeminiCli, true, "Gemini CLI (Global)", GeminiCliGlobalPath, () => IsGeminiCliGlobalInstalled, () => InstallGeminiCli(true));
            yield return MakeTarget(AgentInstructionService.AgentOpenCode, false, "OpenCode (Project)", OpenCodeProjectPath, () => IsOpenCodeProjectInstalled, () => InstallOpenCode(false));
            yield return MakeTarget(AgentInstructionService.AgentOpenCode, true, "OpenCode (Global)", OpenCodeGlobalPath, () => IsOpenCodeGlobalInstalled, () => InstallOpenCode(true));
            yield return MakeTarget(AgentInstructionService.AgentKimiCode, false, "Kimi Code (Project)", KimiCodeProjectPath, () => IsKimiCodeProjectInstalled, () => InstallKimiCode(false), () => ReadKimiCodeInstalledVersion(false));
            yield return MakeTarget(AgentInstructionService.AgentKimiCode, true, "Kimi Code (Global)", KimiCodeGlobalPath, () => IsKimiCodeGlobalInstalled, () => InstallKimiCode(true), () => ReadKimiCodeInstalledVersion(true));
        }

        private static InstallTarget MakeTarget(string agentId, bool isGlobal, string displayName, string path, Func<bool> isInstalled, Func<(bool, string)> install, Func<string> installedVersion = null)
        {
            return new InstallTarget
            {
                DisplayName = displayName,
                Path = path,
                AgentId = agentId,
                IsGlobal = isGlobal,
                IsInstalled = isInstalled,
                InstalledVersion = installedVersion ?? (() => ReadInstalledVersion(path)),
                Install = install
            };
        }
    }
}

// Producer:Betsy
