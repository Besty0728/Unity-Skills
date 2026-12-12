using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnitySkills.Internal;


namespace UnitySkills
{
    public static partial class ClientProcessResolver
    {
        // ===== Denylist / interpreter tables =====
        // Small and stable by design -- shells, terminal hosts, system processes, and HTTP-ish launchers. This

        // Prefix-matched denylist entries (versioned/suffixed process names). "language_server_" (paired with
        // exact "language_server" / "language-server" above) covers both the legacy platform-suffixed binaries
        // (language_server_windows_x64, language_server_macos_arm, language_server_linux_x64, ...) and newer
        // unsuffixed language_server binaries shared across Codeium-derived IDEs (Windsurf, Antigravity). Because
        // multiple products share these binary names, they cannot be name-mapped directly; skip them so the walk
        // reaches the IDE's own main process (or falls back to a tentative CLI --override_ide_name / --ide_name hint
        // in standalone/orphan mode).
        private static readonly string[] _denylistPrefixes = { "itermserver", "tmux", "language_server_" };


        internal static bool IsDenylisted(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (_denylistExact.Contains(name)) return true;
            foreach (var prefix in _denylistPrefixes)
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal static bool IsInterpreter(string name) => !string.IsNullOrEmpty(name) && _interpreters.Contains(name);

        internal static bool IsLanguageServerHost(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return string.Equals(name, "language_server", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "language-server", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("language_server_", StringComparison.OrdinalIgnoreCase);
        }

        // Matches a trailing Electron/Chromium helper-process suffix: "<AppName> Helper", optionally followed
        // by a parenthesized role such as " (Renderer)"/" (GPU)"/" (Plugin)". Every Electron app (VS Code,
        // Cursor, Hyper, ...) ships 3-4 of these as separate binaries sharing the app's own name -- without
        // stripping the suffix, the same app fragments into that many different rows in /analytics depending
        // on which helper process happened to make the request. This matters beyond cosmetics: Cline, Roo
        // Code, the Copilot extension, and the Continue extension have no CLI binary of their own at all --
        // they only ever run inside VS Code's extension host, so this suffix strip is the only thing that can
        // give that entire class of IDE-hosted agent a stable name.
        //
        // Deliberately an EXACT anchored suffix match (requires a preceding space before "Helper", anchored
        // to the end of the string), never a generic "cut at the first space" -- that was the argv[0] bug this
        // class was just fixed for. An app plainly named "My Agent" (no " Helper" suffix) must stay "My Agent"
        // whole; only "<Name> Helper[ (Role)]" gets shortened, and only its own trailing occurrence.
        private static readonly Regex ElectronHelperSuffixPattern =
            new Regex(@"\s+Helper(\s*\([^)]*\))?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        internal static string StripElectronHelperSuffix(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var stripped = ElectronHelperSuffixPattern.Replace(name, "");
            return stripped.Length > 0 ? stripped : name; // never strip down to nothing
        }

        /// <summary>
        /// Strips a leading "-" (login shells), any directory path, any extension, and a trailing Electron
        /// helper-process suffix (see <see cref="StripElectronHelperSuffix"/>), leaving a bare comparable name
        /// -- used for both the denylist/interpreter checks and the display-name lookup, so e.g. "Hyper Helper
        /// (Renderer)" correctly matches the "hyper" denylist entry the same as plain "Hyper" would.
        /// </summary>
        internal static string NormalizeProcessName(string rawName)
        {
            if (string.IsNullOrEmpty(rawName)) return rawName;
            var name = rawName;
            if (name[0] == '-') name = name.Substring(1);
            name = name.Replace('\\', '/');
            int slash = name.LastIndexOf('/');
            if (slash >= 0) name = name.Substring(slash + 1);
            var withoutExt = Path.GetFileNameWithoutExtension(name);
            var result = string.IsNullOrEmpty(withoutExt) ? name : withoutExt;
            return StripElectronHelperSuffix(result);
        }

        // ===== Interpreter command-line extraction =====

        private static readonly char[] _pathSeparatorChars = { '/', '\\' };
        private static readonly string[] _scriptExtensions = { ".js", ".mjs", ".cjs", ".py" };
        private static readonly string[] _genericEntryNames = { "index", "main", "cli", "bin", "app", "start" };
        private const string NodeModulesMarker = "node_modules/";
        // Flags whose next argument is inline source code rather than a script path (python -c, node/ruby/perl
        // -e, node -p/--eval/--print). Everything after them is program text: any '/' inside it is a URL or a
        // sys.path entry, not the identity of the tool that launched the interpreter.
        private static readonly string[] _inlineCodeFlags = { "-c", "-e", "--eval" };

        /// <summary>
        /// Whitespace tokenizer that treats a `"..."` run as a single token (quotes stripped), instead of
        /// naively splitting on every space -- Windows' PEB CommandLine is one string, not a pre-split argv
        /// array, and CreateProcess's own convention quotes any argument containing a space (most commonly
        /// argv[0] itself, e.g. `"C:\Program Files\nodejs\node.exe" C:\scripts\app.js`); a plain whitespace
        /// split would cut that at "Program" / "Files\nodejs\node.exe". mac/Linux argv is already split by the
        /// kernel before this ever runs, so there are no real quote characters to worry about there -- this
        /// tokenizer is a no-op for those platforms' inputs. Doesn't handle escaped quotes inside a quoted
        /// section (not needed here -- worst case a token with a literal embedded quote just fails the
        /// downstream "looks like a path" check and gets skipped, same as any other non-matching argument).
        /// </summary>
        /// <summary>
        /// Joins a kernel-provided argv array into the single string TryExtractFromArgs consumes, quoting any
        /// element that contains whitespace so TokenizeCommandLine hands it back as one token. A plain
        /// space-join shreds "/Users/x/My Project/tool.py" into "/Users/x/My" and "Project/tool.py", and the
        /// first fragment wins the path scan.
        /// </summary>
        internal static string JoinArgv(IReadOnlyList<string> argv)
        {
            if (argv == null) return null;
            var sb = new StringBuilder();
            for (int i = 0; i < argv.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                var element = argv[i] ?? string.Empty;
                bool needsQuotes = element.Length == 0 || element.Any(char.IsWhiteSpace);
                if (needsQuotes) sb.Append('"').Append(element).Append('"');
                else sb.Append(element);
            }
            return sb.ToString();
        }

        internal static List<string> TokenizeCommandLine(string args)
        {
            var tokens = new List<string>();
            int i = 0;
            int n = args.Length;
            while (i < n)
            {
                while (i < n && char.IsWhiteSpace(args[i])) i++;
                if (i >= n) break;

                if (args[i] == '"')
                {
                    int start = i + 1;
                    int end = args.IndexOf('"', start);
                    if (end < 0) end = n; // unterminated quote -- take the rest of the string
                    tokens.Add(args.Substring(start, end - start));
                    i = end + 1;
                }
                else
                {
                    int start = i;
                    while (i < n && !char.IsWhiteSpace(args[i])) i++;
                    tokens.Add(args.Substring(start, i - start));
                }
            }
            return tokens;
        }

        /// <summary>
        /// Finds the first non-flag, path-like argument in an interpreter's command line and extracts a raw
        /// tool/package token from it (handling scoped npm packages under node_modules), or null if no such
        /// argument exists -- e.g. `node -e "..."` or a bare REPL invocation.
        /// Inline-code invocations (`python3 -c "..."`, `node -e "..."`) return null outright so the walk
        /// climbs to the process that spawned the interpreter: the code text routinely contains URLs and
        /// sys.path entries, and scanning it for a "path-like" token produced agents named after the endpoint
        /// or the scripts directory it happened to mention (observed live: "Debug_get_errors", "Scripts").
        /// </summary>
        internal static string TryExtractFromArgs(string args) => TryExtractFromArgs(args, out _);

        /// <param name="isPackage">True when the token came from an installed tool rather than an arbitrary
        /// user script -- a node_modules package path, or an entry point living in a `bin` directory (npm's
        /// global symlinks under /opt/homebrew/bin, pip console scripts under venv/bin, ~/.local/bin). WalkChain
        /// treats those as a confident identity; a plain script elsewhere is only tentative.</param>
        internal static string TryExtractFromArgs(string args, out bool isPackage)
        {
            isPackage = false;
            if (string.IsNullOrWhiteSpace(args)) return null;
            var tokens = TokenizeCommandLine(args);

            // tokens[0] is the interpreter binary itself (already identified via comm); start from the first argument.
            bool isJsRuntime = tokens.Count > 0 && _jsRuntimes.Contains(NormalizeProcessName(tokens[0]) ?? string.Empty);
            for (int i = 1; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                if (tok.Length == 0) continue;
                if (tok[0] == '-')
                {
                    if (Array.IndexOf(_inlineCodeFlags, tok) >= 0) return null; // inline code, not a script
                    if (isJsRuntime && Array.IndexOf(_jsOnlyInlineCodeFlags, tok) >= 0) return null;
                    continue; // flag
                }

                bool looksLikePath = tok.IndexOfAny(_pathSeparatorChars) >= 0 ||
                    _scriptExtensions.Any(ext => tok.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
                if (!looksLikePath) continue;

                var normalized = tok.Replace('\\', '/');

                int nodeModulesIdx = normalized.IndexOf(NodeModulesMarker, StringComparison.OrdinalIgnoreCase);
                if (nodeModulesIdx >= 0)
                {
                    var rest = normalized.Substring(nodeModulesIdx + NodeModulesMarker.Length).TrimStart('/');
                    var segs = rest.Split('/');
                    if (segs.Length > 0 && segs[0].Length > 0)
                    {
                        isPackage = true;
                        return segs[0].StartsWith("@") && segs.Length > 1 ? segs[1] : segs[0];
                    }
                    continue; // malformed node_modules path -- try the next argument
                }

                int lastSlash = normalized.LastIndexOf('/');
                var fileName = lastSlash >= 0 ? normalized.Substring(lastSlash + 1) : normalized;
                if (lastSlash >= 0)
                {
                    var dirPath = normalized.Substring(0, lastSlash);
                    int dirSlash = dirPath.LastIndexOf('/');
                    var dirName = dirSlash >= 0 ? dirPath.Substring(dirSlash + 1) : dirPath;
                    isPackage = string.Equals(dirName, "bin", StringComparison.OrdinalIgnoreCase);
                }
                // Not Path.GetFileNameWithoutExtension: on Windows/Mono it throws for '<' '>' '|' '"' in the
                // token, which a shell redirection inside a PEB command line can legitimately contain.
                int lastDot = fileName.LastIndexOf('.');
                var stem = lastDot >= 0 ? fileName.Substring(0, lastDot) : fileName;

                if (!string.IsNullOrEmpty(stem) && _genericEntryNames.Contains(stem, StringComparer.OrdinalIgnoreCase))
                {
                    var dir = lastSlash >= 0 ? normalized.Substring(0, lastSlash) : "";
                    int parentSlash = dir.LastIndexOf('/');
                    var parentName = parentSlash >= 0 ? dir.Substring(parentSlash + 1) : dir;
                    if (!string.IsNullOrEmpty(parentName)) return parentName;
                }

                if (!string.IsNullOrEmpty(stem)) return stem;
            }

            return null;
        }

        /// <summary>
        /// Extracts a known IDE display name from a language_server command line (<c>--override_ide_name</c> or
        /// <c>--ide_name</c>), returning only values present in <see cref="DisplayNameMap"/> so unknown flags or
        /// arbitrary strings never become fabricated agent identities.
        /// </summary>
        internal static string TryExtractLanguageServerIdeName(string args)
        {
            if (string.IsNullOrWhiteSpace(args)) return null;
            var tokens = TokenizeCommandLine(args);
            string fallbackIde = null;
            for (int i = 1; i < tokens.Count; i++)
            {
                var tok = tokens[i];
                if (string.IsNullOrEmpty(tok)) continue;

                if (TryMatchFlagValue(tokens, ref i, "--override_ide_name", out var overrideVal))
                {
                    var mapped = MapIdeCandidate(overrideVal);
                    if (mapped != null) return mapped;
                }
                else if (fallbackIde == null && TryMatchFlagValue(tokens, ref i, "--ide_name", out var ideVal))
                {
                    fallbackIde = MapIdeCandidate(ideVal);
                }
            }
            return fallbackIde;
        }

        private static bool TryMatchFlagValue(List<string> tokens, ref int index, string flagName, out string value)
        {
            var tok = tokens[index];
            if (string.Equals(tok, flagName, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 < tokens.Count && !string.IsNullOrWhiteSpace(tokens[index + 1]))
                {
                    value = tokens[++index];
                    return true;
                }
                value = null;
                return false;
            }

            var prefix = flagName + "=";
            if (tok.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                value = tok.Substring(prefix.Length);
                return !string.IsNullOrWhiteSpace(value);
            }

            value = null;
            return false;
        }

        private static string MapIdeCandidate(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var candidate = raw.Trim();
            if (candidate.Length >= 2 &&
                ((candidate[0] == '"' && candidate[candidate.Length - 1] == '"') ||
                 (candidate[0] == '\'' && candidate[candidate.Length - 1] == '\'')))
            {
                candidate = candidate.Substring(1, candidate.Length - 2).Trim();
            }
            if (string.IsNullOrEmpty(candidate) || !IsMappedDisplayName(candidate)) return null;
            return NormalizeDisplayName(candidate);
        }

        // ===== Display-name normalization =====


        /// <summary>True when the token (after Electron-suffix stripping) has an entry in <see cref="DisplayNameMap"/>.</summary>
        internal static bool IsMappedDisplayName(string rawToken)
        {
            if (string.IsNullOrEmpty(rawToken)) return false;
            var stripped = StripElectronHelperSuffix(rawToken);
            foreach (var (mapped, _) in DisplayNameMap)
                if (string.Equals(mapped, stripped, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// Folds an explicit X-Agent-Id onto the same spelling the process walk produces, so a caller that
        /// sends "claude-code" and one resolved from the chain as "ClaudeCode" land in one analytics row.
        /// Anything not in the display map is returned verbatim -- a custom id stays the caller's own.
        /// </summary>
        internal static string CanonicalizeExplicitAgentId(string explicitId)
        {
            if (string.IsNullOrEmpty(explicitId)) return explicitId;
            foreach (var (mapped, agentId) in DisplayNameMap)
                if (string.Equals(mapped, explicitId, StringComparison.OrdinalIgnoreCase)) return agentId;
            return explicitId;
        }

        internal static string NormalizeDisplayName(string rawToken)
        {
            if (string.IsNullOrEmpty(rawToken)) return null;
            // Strip an Electron helper-process suffix here too (WalkChain's caller already goes through
            // NormalizeProcessName, which strips it -- but NormalizeDisplayName is also called directly with
            // extracted interpreter-arg tokens and in tests, and must give the same collapsed-to-the-host-app
            // answer either way; StripElectronHelperSuffix is a no-op on anything that doesn't end in the
            // exact "<Name> Helper[ (Role)]" pattern, so this never changes an already-bare token.
            var stripped = StripElectronHelperSuffix(rawToken);
            foreach (var (mapped, agentId) in DisplayNameMap)
            {
                if (string.Equals(mapped, stripped, StringComparison.OrdinalIgnoreCase))
                    return agentId; // hardcoded constants -- already telemetry-safe, no need to run through Sanitize
            }
            // Unmapped but real -- capitalize rather than ever reporting "Unknown".
            var capitalized = stripped.Length == 1
                ? stripped.ToUpperInvariant()
                : char.ToUpperInvariant(stripped[0]) + stripped.Substring(1);
            return SanitizeForTelemetry(capitalized);
        }
        private const int MaxTelemetryNameLength = 32;

        /// <summary>
        /// This value lands in the audit/telemetry JSONL and the /analytics aggregation, both fed by real (if
        /// unusual) process names -- restrict to a safe character set and length before it's written anywhere,
        /// same spirit as sanitizing any other externally-influenced string before logging it. An all-unsafe
        /// input (non-ASCII garbage, pure punctuation) sanitizes to empty, which callers treat as "no usable
        /// identity found" rather than caching a blank agentId.
        /// </summary>
        internal static string SanitizeForTelemetry(string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            var cleaned = UnsafeTelemetryChars.Replace(value, "");
            if (cleaned.Length > MaxTelemetryNameLength)
                cleaned = cleaned.Substring(0, MaxTelemetryNameLength);
            return cleaned.Length == 0 ? null : cleaned;
        }
    }
}

// Producer:Betsy
