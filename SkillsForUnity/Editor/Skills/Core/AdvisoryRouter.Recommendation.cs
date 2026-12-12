using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;
using PkgInfo = UnityEditor.PackageManager.PackageInfo;

namespace UnitySkills
{
    public static partial class AdvisoryRouter
    {
        // ==================================================================================
        // Recommendation & Trigger Helpers
        // ==================================================================================

        private static IReadOnlyList<RecommendedDoc> RecommendDocsForSnapshot(string intent, int topN, ProjectSnapshot snap)
        {
            var intentLower = intent.Trim().ToLowerInvariant();
            var rawTokens = intentLower.Split(IntentSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (rawTokens.Length == 0)
                return Array.Empty<RecommendedDoc>();

            var scored = new List<(AdvisoryDocEntry entry, ActiveDesignDoc active, string docPath, int score)>();

            foreach (var entry in Entries)
            {
                bool isActive = snap.ActiveById.TryGetValue(entry.Id, out var activeDoc);
                string resolvedDoc = isActive ? activeDoc.Doc : entry.DocPath;

                if (string.IsNullOrEmpty(resolvedDoc) || !snap.DocExists(resolvedDoc))
                    continue;

                int score = 0;
                var idLower = entry.Id.ToLowerInvariant();
                var baseId = StripDesignSuffix(idLower);

                // Direct ID / library-name hit
                if (MatchesTokenOrPhrase(rawTokens, intentLower, idLower) ||
                    (baseId.Length >= 2 && MatchesTokenOrPhrase(rawTokens, intentLower, baseId)))
                {
                    score += 8;
                }

                // Package ID or namespace prefix hit
                foreach (var pkg in entry.PackageIds)
                {
                    if (intentLower.Contains(pkg.ToLowerInvariant()))
                    {
                        score += 6;
                        break;
                    }
                }

                foreach (var ns in entry.NamespacePrefixes)
                {
                    var nsLower = ns.ToLowerInvariant();
                    if (nsLower.Length >= 3 && MatchesTokenOrPhrase(rawTokens, intentLower, nsLower))
                    {
                        score += 6;
                        break;
                    }
                }

                // Intent keywords
                int keywordHits = 0;
                foreach (var kw in entry.IntentKeywords)
                {
                    if (string.IsNullOrWhiteSpace(kw)) continue;
                    var kwLower = kw.ToLowerInvariant();
                    if (MatchesTokenOrPhrase(rawTokens, intentLower, kwLower))
                    {
                        score += kwLower.IndexOf(' ') >= 0 ? 6 : 4;
                        keywordHits++;
                        if (keywordHits >= 4) break;
                    }
                }

                // Error/API symbol hints (e.g. "NetworkBehaviour", "DOMove", "PXR_Input")
                if (keywordHits == 0)
                {
                    foreach (var hint in entry.ErrorTypeHints)
                    {
                        if (string.IsNullOrWhiteSpace(hint) || hint.Length < 4) continue;
                        var hintLower = hint.ToLowerInvariant();
                        if (MatchesTokenOrPhrase(rawTokens, intentLower, hintLower))
                        {
                            score += 4;
                            break;
                        }
                    }
                }

                if (score <= 0)
                    continue;

                // Boost docs whose package/library is actively installed in the current project.
                if (isActive)
                    score += 6;

                scored.Add((entry, activeDoc, resolvedDoc, score));
            }

            if (scored.Count == 0)
                return Array.Empty<RecommendedDoc>();

            return scored
                .OrderByDescending(x => x.score)
                .ThenByDescending(x => x.active != null)
                .ThenByDescending(x => x.entry.IsDesignDoc)
                .ThenBy(x => x.entry.Id, StringComparer.Ordinal)
                .Take(topN)
                .Select(x => BuildRecommendedDoc(x.entry, x.active, x.docPath, BuildRecommendReason(x.entry, x.active)))
                .ToList();
        }

        private static IReadOnlyList<RecommendedDoc> SuggestDocsForScriptInSnapshot(string scriptContent, ProjectSnapshot snap)
        {
            var codeOnly = StripLineComments(scriptContent);
            var usingNamespaces = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in UsingDirectiveRegex.Matches(codeOnly))
            {
                var ns = m.Groups["ns"].Value;
                if (!string.IsNullOrEmpty(ns))
                    usingNamespaces.Add(ns);
            }

            var matches = new List<(AdvisoryDocEntry entry, ActiveDesignDoc active, string docPath, string matchedNamespace)>();

            foreach (var entry in Entries)
            {
                if (!entry.IsDesignDoc || entry.NamespacePrefixes.Length == 0)
                    continue;

                string matchedNs = FindMatchingScriptNamespace(entry.NamespacePrefixes, usingNamespaces, codeOnly);
                if (matchedNs == null)
                    continue;

                bool isActive = snap.ActiveById.TryGetValue(entry.Id, out var activeDoc);
                string resolvedDoc = isActive ? activeDoc.Doc : entry.DocPath;
                if (string.IsNullOrEmpty(resolvedDoc) || !snap.DocExists(resolvedDoc))
                    continue;

                matches.Add((entry, activeDoc, resolvedDoc, matchedNs));
            }

            if (matches.Count == 0)
                return Array.Empty<RecommendedDoc>();

            return matches
                .OrderByDescending(x => x.active != null)
                .ThenBy(x => x.entry.Id, StringComparer.Ordinal)
                .Select(x =>
                {
                    var verSuffix = x.active != null && !string.IsNullOrEmpty(x.active.InstalledVersion)
                        ? $" (project has {x.active.InstalledVersion})"
                        : string.Empty;
                    var reason = $"Script uses '{x.matchedNamespace}'{verSuffix} — check {x.entry.Id} API and lifetime rules.";
                    if (x.active != null && x.active.Drift && !string.IsNullOrEmpty(x.active.DriftNote))
                        reason += " " + x.active.DriftNote;
                    return BuildRecommendedDoc(x.entry, x.active, x.docPath, reason);
                })
                .ToList();
        }

        private static IReadOnlyList<RecommendedDoc> SuggestDocsForConsoleErrorsInSnapshot(IEnumerable<string> messages, ProjectSnapshot snap)
        {
            var hitsByEntryId = new Dictionary<string, (AdvisoryDocEntry entry, ActiveDesignDoc active, string docPath, string errorCode, string matchedSymbol)>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawMessage in messages)
            {
                if (string.IsNullOrWhiteSpace(rawMessage))
                    continue;

                var codeMatch = CompilerErrorCodeRegex.Match(rawMessage);
                if (!codeMatch.Success)
                    continue;

                var errorCode = codeMatch.Groups["code"].Value;

                foreach (var entry in Entries)
                {
                    if (!entry.IsDesignDoc || hitsByEntryId.ContainsKey(entry.Id))
                        continue;

                    string matchedSymbol = FindMatchingConsoleSymbol(entry, rawMessage);
                    if (matchedSymbol == null)
                        continue;

                    bool isActive = snap.ActiveById.TryGetValue(entry.Id, out var activeDoc);
                    string resolvedDoc = isActive ? activeDoc.Doc : entry.DocPath;
                    if (string.IsNullOrEmpty(resolvedDoc) || !snap.DocExists(resolvedDoc))
                        continue;

                    hitsByEntryId[entry.Id] = (entry, activeDoc, resolvedDoc, errorCode, matchedSymbol);
                }
            }

            if (hitsByEntryId.Count == 0)
                return Array.Empty<RecommendedDoc>();

            return hitsByEntryId.Values
                .OrderByDescending(x => x.active != null)
                .ThenBy(x => x.entry.Id, StringComparer.Ordinal)
                .Select(x =>
                {
                    var verSuffix = x.active != null && !string.IsNullOrEmpty(x.active.InstalledVersion)
                        ? $" (project has {x.active.InstalledVersion})"
                        : string.Empty;
                    var reason = $"{x.errorCode} references '{x.matchedSymbol}'{verSuffix} — check {x.entry.Id} for version/API rules.";
                    if (x.active != null && x.active.Drift && !string.IsNullOrEmpty(x.active.DriftNote))
                        reason += " " + x.active.DriftNote;
                    return BuildRecommendedDoc(x.entry, x.active, x.docPath, reason);
                })
                .ToList();
        }

        private static RecommendedDoc BuildRecommendedDoc(AdvisoryDocEntry entry, ActiveDesignDoc active, string docPath, string reason)
        {
            return new RecommendedDoc
            {
                Id = entry.Id,
                Doc = docPath,
                Reason = reason,
                ActiveInProject = active != null,
                InstalledVersion = active?.InstalledVersion,
                Drift = active != null && active.Drift,
                DriftNote = active != null && active.Drift ? active.DriftNote : null
            };
        }

        private static string BuildRecommendReason(AdvisoryDocEntry entry, ActiveDesignDoc active)
        {
            var summary = !string.IsNullOrEmpty(entry.Summary) ? entry.Summary : entry.Id;
            if (active != null)
            {
                var verPart = !string.IsNullOrEmpty(active.InstalledVersion) ? $" (installed {active.InstalledVersion})" : " (installed in project)";
                var driftPart = active.Drift ? " [version drift]" : string.Empty;
                return $"Active in project{verPart}{driftPart}: {summary}";
            }

            return summary;
        }

        private static string StripLineComments(string source)
        {
            if (string.IsNullOrEmpty(source) || source.IndexOf("//", StringComparison.Ordinal) < 0)
                return source;

            var sb = new StringBuilder(source.Length);
            var lines = source.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                bool inString = false;
                int cut = -1;
                for (int j = 0; j < line.Length; j++)
                {
                    char c = line[j];
                    if (c == '"' && (j == 0 || line[j - 1] != '\\'))
                    {
                        inString = !inString;
                    }
                    else if (!inString && c == '/' && j + 1 < line.Length && line[j + 1] == '/')
                    {
                        cut = j;
                        break;
                    }
                }
                sb.Append(cut >= 0 ? line.Substring(0, cut) : line);
                if (i + 1 < lines.Length)
                    sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string FindMatchingScriptNamespace(string[] prefixes, HashSet<string> usingNamespaces, string scriptContent)
        {
            foreach (var prefix in prefixes)
            {
                if (string.IsNullOrEmpty(prefix)) continue;

                // Check explicit `using` directives first.
                foreach (var ns in usingNamespaces)
                {
                    if (string.Equals(ns, prefix, StringComparison.Ordinal) ||
                        ns.StartsWith(prefix + ".", StringComparison.Ordinal))
                    {
                        return prefix;
                    }
                }

                // Also check qualified references (e.g. `DG.Tweening.DOTween` or `YooAsset.YooAssets`),
                // skipping short lowercase-only aliases to avoid matching local variable names.
                if (UsingOnlyPrefixes.Contains(prefix))
                    continue;

                if (ContainsQualifiedTypeReference(scriptContent, prefix))
                    return prefix;
            }

            return null;
        }

        private static bool ContainsQualifiedTypeReference(string source, string prefix)
        {
            int searchFrom = 0;
            while (searchFrom < source.Length)
            {
                int idx = source.IndexOf(prefix, searchFrom, StringComparison.Ordinal);
                if (idx < 0)
                    return false;

                int after = idx + prefix.Length;
                bool boundaryBefore = idx == 0 || !IsIdentifierChar(source[idx - 1]);
                bool dotAndTypeAfter = after + 1 < source.Length &&
                                       source[after] == '.' &&
                                       char.IsUpper(source[after + 1]);

                if (boundaryBefore && dotAndTypeAfter)
                    return true;

                searchFrom = after;
            }

            return false;
        }

        private static string FindMatchingConsoleSymbol(AdvisoryDocEntry entry, string message)
        {
            foreach (var prefix in entry.NamespacePrefixes)
            {
                if (string.IsNullOrEmpty(prefix) || UsingOnlyPrefixes.Contains(prefix))
                    continue;

                if (ContainsWholeIdentifier(message, prefix))
                    return prefix;
            }

            foreach (var hint in entry.ErrorTypeHints)
            {
                if (string.IsNullOrEmpty(hint))
                    continue;

                if (hint.EndsWith("_", StringComparison.Ordinal))
                {
                    if (ContainsIdentifierPrefix(message, hint))
                        return hint;
                }
                else if (ContainsWholeIdentifier(message, hint))
                {
                    return hint;
                }
            }

            return null;
        }

        private static bool ContainsWholeIdentifier(string text, string identifier)
        {
            int searchFrom = 0;
            while (searchFrom < text.Length)
            {
                int idx = text.IndexOf(identifier, searchFrom, StringComparison.Ordinal);
                if (idx < 0)
                    return false;

                int after = idx + identifier.Length;
                bool beforeOk = idx == 0 || !IsIdentifierChar(text[idx - 1]);
                bool afterOk = after == text.Length || !IsIdentifierChar(text[after]);
                if (beforeOk && afterOk)
                    return true;

                searchFrom = after;
            }
            return false;
        }

        private static bool ContainsIdentifierPrefix(string text, string prefix)
        {
            int searchFrom = 0;
            while (searchFrom < text.Length)
            {
                int idx = text.IndexOf(prefix, searchFrom, StringComparison.Ordinal);
                if (idx < 0)
                    return false;

                bool beforeOk = idx == 0 || !IsIdentifierChar(text[idx - 1]);
                if (beforeOk)
                    return true;

                searchFrom = idx + prefix.Length;
            }
            return false;
        }

        private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        private static bool MatchesTokenOrPhrase(string[] rawTokens, string intentLower, string keyLower)
        {
            if (string.IsNullOrEmpty(keyLower))
                return false;

            if (!IsAscii(keyLower))
                return keyLower.Length >= 2 && intentLower.IndexOf(keyLower, StringComparison.Ordinal) >= 0;

            if (keyLower.IndexOf(' ') >= 0 || keyLower.IndexOf('-') >= 0 || keyLower.IndexOf('.') >= 0)
                return intentLower.IndexOf(keyLower, StringComparison.Ordinal) >= 0;

            foreach (var token in rawTokens)
            {
                if (token.Equals(keyLower, StringComparison.Ordinal))
                    return true;

                if (keyLower.Length >= 5 &&
                    (token.StartsWith(keyLower, StringComparison.Ordinal) || token.EndsWith(keyLower, StringComparison.Ordinal)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsAscii(string s)
        {
            foreach (var c in s)
            {
                if (c > 127)
                    return false;
            }
            return true;
        }

        private static string StripDesignSuffix(string id)
        {
            const string suffix = "-design";
            return id != null && id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                ? id.Substring(0, id.Length - suffix.Length)
                : id;
        }

        // ==================================================================================
        // SemVer & Range Parsing
        // ==================================================================================

        private readonly struct ParsedSemVer : IComparable<ParsedSemVer>
        {
            public readonly int Major;
            public readonly int Minor;
            public readonly int Patch;
            public readonly string[] Prerelease;

            public ParsedSemVer(int major, int minor, int patch, string[] prerelease)
            {
                Major = major;
                Minor = minor;
                Patch = patch;
                Prerelease = prerelease ?? Array.Empty<string>();
            }

            public int CompareTo(ParsedSemVer other)
            {
                int cmp = Major.CompareTo(other.Major);
                if (cmp != 0) return cmp;
                cmp = Minor.CompareTo(other.Minor);
                if (cmp != 0) return cmp;
                cmp = Patch.CompareTo(other.Patch);
                if (cmp != 0) return cmp;

                bool aPre = Prerelease.Length > 0;
                bool bPre = other.Prerelease.Length > 0;
                if (!aPre && !bPre) return 0;
                if (aPre && !bPre) return -1;
                if (!aPre && bPre) return 1;

                int minLen = Math.Min(Prerelease.Length, other.Prerelease.Length);
                for (int i = 0; i < minLen; i++)
                {
                    var a = Prerelease[i];
                    var b = other.Prerelease[i];
                    if (string.Equals(a, b, StringComparison.Ordinal))
                        continue;

                    bool aNum = int.TryParse(a, out var aInt);
                    bool bNum = int.TryParse(b, out var bInt);
                    if (aNum && bNum) return aInt.CompareTo(bInt);
                    if (aNum) return -1;
                    if (bNum) return 1;
                    return string.CompareOrdinal(a, b);
                }

                return Prerelease.Length.CompareTo(other.Prerelease.Length);
            }
        }

        internal static string ExtractSemver(string rawSpec)
        {
            if (string.IsNullOrWhiteSpace(rawSpec))
                return null;

            var trimmed = rawSpec.Trim();
            if (TryParseSemVer(trimmed, out _))
                return trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? trimmed.Substring(1) : trimmed;

            // Git dependency URL with a semver tag fragment (e.g. https://...#v3.0.7 or #3.0.7)
            int hashIdx = trimmed.LastIndexOf('#');
            if (hashIdx >= 0 && hashIdx + 1 < trimmed.Length)
            {
                var fragment = trimmed.Substring(hashIdx + 1).Trim();
                if (TryParseSemVer(fragment, out _))
                    return fragment.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? fragment.Substring(1) : fragment;
            }

            return null;
        }

        /// <summary>
        /// Evaluates Unity asmdef / NuGet-style interval ranges with optional <c>||</c> union branches,
        /// e.g. <c>"[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)"</c>, <c>"[2.0.0,3.0.0-0)"</c>, or exact <c>"2.13.3"</c>.
        /// Prerelease ordering follows SemVer 2.0 (so <c>3.1.0-0</c> excludes <c>3.1.0-beta.1</c>).
        /// </summary>
        internal static bool IsVersionInRange(string version, string rangeExpression)
        {
            if (!TryParseSemVer(version, out var parsedVersion) || string.IsNullOrWhiteSpace(rangeExpression))
                return false;

            var branches = rangeExpression.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawBranch in branches)
            {
                var branch = rawBranch.Trim();
                if (branch.Length == 0)
                    continue;

                if (MatchesSingleRange(parsedVersion, branch))
                    return true;
            }

            return false;
        }

        private static bool MatchesSingleRange(ParsedSemVer v, string branch)
        {
            char first = branch[0];
            char last = branch[branch.Length - 1];
            bool isInterval = (first == '[' || first == '(') && (last == ']' || last == ')');

            if (!isInterval)
                return TryParseSemVer(branch, out var exact) && v.CompareTo(exact) == 0;

            bool minInclusive = first == '[';
            bool maxInclusive = last == ']';
            var inner = branch.Substring(1, branch.Length - 2);
            var comma = inner.IndexOf(',');

            if (comma < 0)
            {
                // Single-value interval like [2.13.3]
                return minInclusive && maxInclusive && TryParseSemVer(inner, out var single) && v.CompareTo(single) == 0;
            }

            var minText = inner.Substring(0, comma).Trim();
            var maxText = inner.Substring(comma + 1).Trim();

            if (!string.IsNullOrEmpty(minText))
            {
                if (!TryParseSemVer(minText, out var minVer))
                    return false;
                int cmp = v.CompareTo(minVer);
                if (minInclusive ? cmp < 0 : cmp <= 0)
                    return false;
            }

            if (!string.IsNullOrEmpty(maxText))
            {
                if (!TryParseSemVer(maxText, out var maxVer))
                    return false;
                int cmp = v.CompareTo(maxVer);
                if (maxInclusive ? cmp > 0 : cmp >= 0)
                    return false;
            }

            return true;
        }

        private static bool TryParseSemVer(string text, out ParsedSemVer result)
        {
            result = default;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var s = text.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(1);

            int plusIdx = s.IndexOf('+');
            if (plusIdx >= 0)
                s = s.Substring(0, plusIdx);

            string[] prerelease = Array.Empty<string>();
            int dashIdx = s.IndexOf('-');
            if (dashIdx >= 0)
            {
                var prePart = s.Substring(dashIdx + 1);
                if (string.IsNullOrEmpty(prePart))
                    return false;
                prerelease = prePart.Split('.');
                s = s.Substring(0, dashIdx);
            }

            var parts = s.Split('.');
            if (parts.Length < 2 || parts.Length > 3)
                return false;

            var nums = new int[3];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], out nums[i]) || nums[i] < 0)
                    return false;
            }

            result = new ParsedSemVer(nums[0], nums[1], nums[2], prerelease);
            return true;
        }
    }
}

// Producer:Betsy
