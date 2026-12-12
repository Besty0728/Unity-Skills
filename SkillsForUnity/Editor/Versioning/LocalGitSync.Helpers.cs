using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal static partial class LocalGitSync
    {
        // ===== Shared steps =====

        private static bool HasUnmergedEntries(GitSyncContext ctx, out LocalUpdateOutcome outcome)
        {
            outcome = LocalUpdateOutcome.GitCommandFailed;
            var unmerged = Git(ctx, ReadTimeoutMs, false, "diff", "--name-only", "-z", "--diff-filter=U");
            if (!unmerged.Succeeded)
            {
                LogFailure(ctx, "diff --diff-filter=U", unmerged);
                outcome = unmerged.Cancelled ? LocalUpdateOutcome.Cancelled : LocalUpdateOutcome.GitCommandFailed;
                return true;
            }
            if (!string.IsNullOrEmpty(unmerged.StdOut))
            {
                outcome = LocalUpdateOutcome.MergeInterrupted;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Allows non-conflicting local changes (modified, staged or untracked files untouched by <paramref name="headSha"/>..<paramref name="targetSha"/>)
        /// to stay in place across the fast-forward or tag switch. Only files overlapping with the update block and list themselves.
        /// </summary>
        private static LocalUpdateResult CheckOverlappingChanges(GitSyncContext ctx, LocalUpdateProbe probe,
            string headSha, string targetSha, string targetLabel, string targetRef, out bool needsThreeWayMerge, out List<string> overlappingEntries)
        {
            needsThreeWayMerge = false;
            overlappingEntries = new List<string>();
            var status = Git(ctx, StatusTimeoutMs, false, "--no-optional-locks", "status", "--porcelain=v1", "-z", "--untracked-files=normal");
            if (!status.Succeeded)
            {
                LogFailure(ctx, "status", status);
                return Result(status.Cancelled ? LocalUpdateOutcome.Cancelled : LocalUpdateOutcome.GitCommandFailed, probe);
            }
            var dirtyEntries = ParseStatusEntriesZ(status.StdOut);
            if (dirtyEntries.Count == 0) return null;

            var diff = Git(ctx, ReadTimeoutMs, false, "diff", "--name-only", "-z", headSha, targetSha);
            if (!diff.Succeeded)
            {
                LogFailure(ctx, "diff --name-only", diff);
                return Result(diff.Cancelled ? LocalUpdateOutcome.Cancelled : LocalUpdateOutcome.GitCommandFailed, probe);
            }
            var upstreamPaths = diff.StdOut.Split('\0')
                .Where(p => p.Length > 0)
                .Select(NormalizeGitPath)
                .ToList();
            if (upstreamPaths.Count == 0) return null;

            var overlapping = new List<string>();
            bool hasUntrackedOverlap = false;
            foreach (var entry in dirtyEntries)
            {
                if (upstreamPaths.Any(u => PathsOverlap(entry.Path1, u) ||
                                           (!string.IsNullOrEmpty(entry.Path2) && PathsOverlap(entry.Path2, u))))
                {
                    overlapping.Add(entry.Raw);
                    if (entry.Raw.StartsWith("??", StringComparison.Ordinal))
                        hasUntrackedOverlap = true;
                }
            }
            if (overlapping.Count == 0) return null;

            if (TryDetectLegacyOverwrittenClone(ctx, probe.PackageDir, out var headVer, out var diskVer))
            {
                var legacyBlocked = Result(LocalUpdateOutcome.WouldOverwriteLocalFiles, probe);
                legacyBlocked.FromSha = headSha;
                legacyBlocked.ToSha = targetSha;
                legacyBlocked.TargetLabel = targetLabel;
                legacyBlocked.TargetRef = targetRef;
                legacyBlocked.Entries = overlapping.Take(MaxListedEntries).ToList();
                legacyBlocked.EntryCount = overlapping.Count;
                legacyBlocked.IsLegacyArchiveClone = true;
                legacyBlocked.CanStashAndSync = true;
                legacyBlocked.HeadPackageVersion = headVer;
                legacyBlocked.DiskPackageVersion = diskVer;
                return legacyBlocked;
            }

            if (hasUntrackedOverlap)
            {
                var untrackedBlocked = Result(LocalUpdateOutcome.WouldOverwriteLocalFiles, probe);
                untrackedBlocked.FromSha = headSha;
                untrackedBlocked.ToSha = targetSha;
                untrackedBlocked.TargetLabel = targetLabel;
                untrackedBlocked.TargetRef = targetRef;
                untrackedBlocked.Entries = overlapping.Take(MaxListedEntries).ToList();
                untrackedBlocked.EntryCount = overlapping.Count;
                untrackedBlocked.CanStashAndSync = true;
                return untrackedBlocked;
            }

            // Tracked/staged edits overlapping with upstream files: Apply attempts an atomic 3-way merge
            // and rolls back cleanly if any line conflicts.
            needsThreeWayMerge = true;
            overlappingEntries = overlapping;
            return null;
        }

        private static bool TryDetectLegacyOverwrittenClone(GitSyncContext ctx, string packageDir, out string headVersion, out string diskVersion)
        {
            headVersion = null;
            diskVersion = null;
            var headPkg = Git(ctx, ReadTimeoutMs, false, "show", $"HEAD:{ClonePackageFolder}/package.json");
            if (!headPkg.Succeeded) return false;
            try
            {
                headVersion = JObject.Parse(headPkg.StdOut).Value<string>("version")?.Trim();
                var diskPath = Path.Combine(packageDir, "package.json");
                if (!File.Exists(diskPath)) return false;
                diskVersion = JObject.Parse(File.ReadAllText(diskPath)).Value<string>("version")?.Trim();
            }
            catch
            {
                return false;
            }

            if (!Version.TryParse(headVersion, out var headSemver) || !Version.TryParse(diskVersion, out var diskSemver))
                return false;
            return headSemver < diskSemver;
        }

        private readonly struct StatusEntry
        {
            public readonly string Raw;
            public readonly string Path1;
            public readonly string Path2;
            public StatusEntry(string raw, string path1, string path2) { Raw = raw; Path1 = path1; Path2 = path2; }
        }

        private static List<StatusEntry> ParseStatusEntriesZ(string output)
        {
            var entries = new List<StatusEntry>();
            if (string.IsNullOrEmpty(output)) return entries;
            var fields = output.Split('\0');
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field.Length < 4) continue;
                var path1 = NormalizeGitPath(field.Substring(3));
                string path2 = null;
                if (field[0] == 'R' || field[0] == 'C' || field[1] == 'R' || field[1] == 'C')
                {
                    if (i + 1 < fields.Length) path2 = NormalizeGitPath(fields[++i]);
                }
                entries.Add(new StatusEntry(field, path1, path2));
            }
            return entries;
        }

        private static string NormalizeGitPath(string path) =>
            (path ?? string.Empty).Replace('\\', '/').TrimEnd('/');

        internal static bool PathsOverlap(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            var na = NormalizeGitPath(a);
            var nb = NormalizeGitPath(b);
            return PathEquals(na, nb) || IsFolderPrefix(na, nb) || IsFolderPrefix(nb, na);
        }

        private static bool IsFolderPrefix(string folder, string path) =>
            path.Length > folder.Length &&
            path[folder.Length] == '/' &&
            PathEquals(path.Substring(0, folder.Length), folder);

        /// <summary>Null on success with the official head in <paramref name="sha"/>; otherwise the failure outcome.</summary>
        private static LocalUpdateOutcome? LsRemoteBranch(GitSyncContext ctx, string branch, out string sha)
        {
            sha = null;
            var refName = "refs/heads/" + branch;
            var run = Git(ctx, RemoteTimeoutMs, true, "ls-remote", "--exit-code", ctx.OfficialUrl, refName);
            if (run.Cancelled) return LocalUpdateOutcome.Cancelled;
            if (!run.Succeeded)
            {
                LogFailure(ctx, "ls-remote", run);
                return run.ExitCode == 2 ? LocalUpdateOutcome.GitCommandFailed : LocalUpdateOutcome.NetworkError;
            }
            if (TryParseLsRemote(run.StdOut, refName, out sha)) return null;
            LogFailure(ctx, "ls-remote (unexpected output)", run);
            return LocalUpdateOutcome.GitCommandFailed;
        }

        private static LocalUpdateOutcome? LsRemoteReleaseTag(GitSyncContext ctx, string tagName, out ReleaseTag tag)
        {
            tag = null;
            var refName = "refs/tags/" + tagName;
            var run = Git(ctx, RemoteTimeoutMs, true, "ls-remote", "--exit-code", "--tags", ctx.OfficialUrl, refName, refName + "^{}");
            if (run.Cancelled) return LocalUpdateOutcome.Cancelled;
            if (!run.Succeeded)
            {
                LogFailure(ctx, "ls-remote --tags", run);
                return run.ExitCode == 2 ? LocalUpdateOutcome.GitCommandFailed : LocalUpdateOutcome.NetworkError;
            }
            tag = ParseReleaseTags(run.StdOut).FirstOrDefault(t => string.Equals(t.Name, tagName, StringComparison.Ordinal));
            if (tag != null && !string.IsNullOrEmpty(tag.Commit)) return null;
            LogFailure(ctx, "ls-remote --tags (unexpected output)", run);
            return LocalUpdateOutcome.GitCommandFailed;
        }

        private static LocalUpdateOutcome? Fetch(GitSyncContext ctx, string refspec)
        {
            ctx.Phase = GitSyncPhase.Fetching;
            // No --quiet: it would also swallow the "[rejected]" line that explains a refused ref update.
            var run = Git(ctx, FetchTimeoutMs, true, "fetch", "--no-tags", "--no-recurse-submodules", ctx.OfficialUrl, refspec);
            if (run.Succeeded) return null;
            if (run.Cancelled) return LocalUpdateOutcome.Cancelled;
            LogFailure(ctx, "fetch", run);
            return Contains(run.StdErr, ".lock") ? LocalUpdateOutcome.GitRepositoryLocked : LocalUpdateOutcome.NetworkError;
        }

        /// <summary>0: ancestor; 1: not an ancestor; anything else: the command failed.</summary>
        private static int MergeBase(GitSyncContext ctx, string ancestor, string descendant)
        {
            var run = Git(ctx, ReadTimeoutMs, false, "merge-base", "--is-ancestor", ancestor, descendant);
            if (run.StartFailed || run.TimedOut || run.Cancelled) return -1;
            if (run.ExitCode != 0 && run.ExitCode != 1) LogFailure(ctx, "merge-base", run);
            return run.ExitCode;
        }

        private static bool IsLocalAncestor(GitSyncContext ctx, string ancestor, string descendant) =>
            HasCommit(ctx, ancestor) && MergeBase(ctx, ancestor, descendant) == 0;

        private static bool HasCommit(GitSyncContext ctx, string sha) =>
            !string.IsNullOrEmpty(sha) && Git(ctx, ReadTimeoutMs, false, "cat-file", "-e", sha + "^{commit}").Succeeded;

        private static bool HeadIs(GitSyncContext ctx, string sha)
        {
            var head = Git(ctx, ReadTimeoutMs, false, "rev-parse", "--verify", "-q", "HEAD^{commit}");
            return head.Succeeded && head.StdOut.Trim() == sha;
        }

        private static List<GitRemote> ReadRemotes(GitSyncContext ctx, out bool ok)
        {
            // Filtering by key happens in the parser: a regex with parentheses would be one more thing to trust Mono's
            // command-line splitting with.
            var run = Git(ctx, ReadTimeoutMs, false, "config", "-z", "--get-regexp", "^remote[.]");
            ok = run.Succeeded || (run.ExitCode == 1 && !run.StartFailed && !run.TimedOut && !run.Cancelled);
            if (!ok) LogFailure(ctx, "config", run);
            return run.Succeeded ? ParseRemoteConfig(run.StdOut) : new List<GitRemote>();
        }

        private static bool IsOfficialRemoteUrl(GitSyncContext ctx, string url) =>
            IsOfficialRepoUrl(url) || (!string.IsNullOrEmpty(ctx.OfficialUrl) && SameRepositoryUrl(url, ctx.OfficialUrl));

        private static ProcessRunResult Git(GitSyncContext ctx, int timeoutMs, bool isolated, params string[] args)
        {
            var run = GitCliRunner.RunGit(ctx.GitPath, ctx.PackageDir, args, timeoutMs, ctx.IsCancelled, isolated);
            ctx.Add(GitLogLevel.Verbose, $"git {string.Join(" ", args)} -> {DescribeRun(run)} in {run.ElapsedMs} ms");
            return run;
        }

        private static void LogFailure(GitSyncContext ctx, string what, ProcessRunResult run)
        {
            if (run.Cancelled) return;
            ctx.Add(GitLogLevel.Error, $"Self-update: git {what} failed in {ctx.PackageDir} ({DescribeRun(run)}): {Clip(run.StdErr)}");
        }

        private static LocalUpdateResult Result(LocalUpdateOutcome outcome, LocalUpdateProbe probe) =>
            new LocalUpdateResult { Outcome = outcome, Probe = probe };

        private static string DescribeRun(ProcessRunResult run) =>
            run.StartFailed ? "did not start" : run.TimedOut ? "timed out" : run.Cancelled ? "cancelled" : "exit " + run.ExitCode;

        private static string Clip(string text)
        {
            var trimmed = (text ?? string.Empty).Trim();
            return trimmed.Length <= MaxLoggedStderr ? trimmed : trimmed.Substring(0, MaxLoggedStderr) + "…";
        }

        private static bool Contains(string text, string fragment) =>
            text != null && text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Outcomes where the update deliberately left everything untouched (logged as a warning, not an error).</summary>
        internal static bool IsRefusal(LocalUpdateOutcome outcome)
        {
            switch (outcome)
            {
                case LocalUpdateOutcome.RecheckRequired:
                case LocalUpdateOutcome.GitMissingForRepository:
                case LocalUpdateOutcome.GitTooOld:
                case LocalUpdateOutcome.GitUnsafeRepository:
                case LocalUpdateOutcome.GitRepositoryLocked:
                case LocalUpdateOutcome.DirtyWorktree:
                case LocalUpdateOutcome.DetachedHead:
                case LocalUpdateOutcome.UnsupportedBranch:
                case LocalUpdateOutcome.Diverged:
                case LocalUpdateOutcome.WouldOverwriteLocalFiles:
                case LocalUpdateOutcome.VendoredSubtreeModified:
                case LocalUpdateOutcome.PackageDirIsRepository:
                case LocalUpdateOutcome.PackageDirIsLink:
                    return true;
                default:
                    return false;
            }
        }

        internal static string ShortSha(string sha) => string.IsNullOrEmpty(sha) || sha.Length <= 7 ? sha ?? string.Empty : sha.Substring(0, 7);

        internal static string BranchTargetLabel(string branch, string sha) => $"{branch} @ {ShortSha(sha)}";

        // ===== Pure helpers =====

        /// <summary>Nearest directory at or above <paramref name="startDir"/> holding a .git directory or file (worktrees, submodules).</summary>
        internal static bool TryFindGitMarker(string startDir, out string markerRoot, string ceiling = null)
        {
            markerRoot = null;
            if (string.IsNullOrEmpty(startDir)) return false;
            var ceilingFull = string.IsNullOrEmpty(ceiling) ? null : TrimSeparators(Path.GetFullPath(ceiling));
            for (var dir = new DirectoryInfo(Path.GetFullPath(startDir)); dir != null; dir = dir.Parent)
            {
                if (HasGitMarker(dir.FullName))
                {
                    markerRoot = TrimSeparators(dir.FullName);
                    return true;
                }
                if (ceilingFull != null && PathEquals(TrimSeparators(dir.FullName), ceilingFull)) break;
            }
            return false;
        }

        private static bool HasGitMarker(string dir)
        {
            var marker = Path.Combine(dir, ".git");
            return Directory.Exists(marker) || File.Exists(marker);
        }

        /// <summary>A package folder named SkillsForUnity directly under the repository root: the layout of a clone.</summary>
        internal static bool IsCloneShaped(string packageDir, string markerRoot)
        {
            if (string.IsNullOrEmpty(packageDir) || string.IsNullOrEmpty(markerRoot)) return false;
            var full = TrimSeparators(Path.GetFullPath(packageDir));
            var parent = Path.GetDirectoryName(full);
            return PathEquals(Path.GetFileName(full), ClonePackageFolder) &&
                   parent != null && PathEquals(TrimSeparators(parent), TrimSeparators(Path.GetFullPath(markerRoot)));
        }

        /// <summary>
        /// Guards shared by every archive track: a package folder that is itself a repository (the swap would delete its
        /// .git), or a symbolic link / junction (the swap would replace the link with a real folder). Null when safe.
        /// </summary>
        internal static LocalUpdateOutcome? CheckArchiveGuards(string packageDir)
        {
            if (HasGitMarker(packageDir)) return LocalUpdateOutcome.PackageDirIsRepository;
            try
            {
                if ((File.GetAttributes(TrimSeparators(packageDir)) & FileAttributes.ReparsePoint) != 0)
                    return LocalUpdateOutcome.PackageDirIsLink;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return LocalUpdateOutcome.DiskError;
            }
            return null;
        }

        /// <summary>
        /// Strict recognition of the official GitHub repository in any URL form git accepts (https/http/ssh/git, scp-like),
        /// credentials and ports ignored. A substring test would also accept forks such as Unity-Skills-Fork or look-alike
        /// hosts, so the host and the exact owner/name path are parsed out and compared.
        /// </summary>
        internal static bool IsOfficialRepoUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            var text = url.Trim().TrimEnd('/');
            if (text.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) text = text.Substring(0, text.Length - 4);
            text = text.TrimEnd('/');

            string host;
            string path;
            var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd >= 0)
            {
                var scheme = text.Substring(0, schemeEnd);
                if (!UrlSchemes.Contains(scheme, StringComparer.OrdinalIgnoreCase)) return false;
                var rest = text.Substring(schemeEnd + 3);
                var slash = rest.IndexOf('/');
                if (slash <= 0) return false;
                host = rest.Substring(0, slash);
                path = rest.Substring(slash + 1);
                var at = host.LastIndexOf('@');
                if (at >= 0) host = host.Substring(at + 1);
                var port = host.IndexOf(':');
                if (port >= 0) host = host.Substring(0, port);
                if (!OfficialHttpHosts.Contains(host, StringComparer.OrdinalIgnoreCase)) return false;
            }
            else
            {
                var colon = text.IndexOf(':');
                if (colon <= 0) return false;
                host = text.Substring(0, colon);
                // A slash before the colon means a local path; a single letter is a Windows drive (C:/...).
                if (host.IndexOf('/') >= 0 || host.IndexOf('\\') >= 0) return false;
                var at = host.LastIndexOf('@');
                if (at >= 0) host = host.Substring(at + 1);
                if (host.Length <= 1 || !OfficialScpHosts.Contains(host, StringComparer.OrdinalIgnoreCase)) return false;
                path = text.Substring(colon + 1).TrimStart('/');
            }
            return string.Equals(path, OfficialRepoPath, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Test-injected official URLs (local bare repositories): file:// and trailing slashes do not matter.</summary>
        internal static bool SameRepositoryUrl(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            return PathEquals(NormalizeLocalUrl(a), NormalizeLocalUrl(b));
        }

        private static string NormalizeLocalUrl(string url)
        {
            var text = url.Trim();
            if (text.StartsWith("file://", StringComparison.OrdinalIgnoreCase)) text = text.Substring("file://".Length);
            return TrimSeparators(text.Replace('\\', '/'));
        }

        /// <summary>Parses <c>git config -z --get-regexp ^remote[.]</c> (records "key\nvalue\0") into remotes in first-seen order.</summary>
        internal static List<GitRemote> ParseRemoteConfig(string output)
        {
            var remotes = new List<GitRemote>();
            if (string.IsNullOrEmpty(output)) return remotes;
            foreach (var record in output.Split('\0'))
            {
                if (record.Length == 0) continue;
                var newline = record.IndexOf('\n');
                var key = newline >= 0 ? record.Substring(0, newline) : record;
                var value = newline >= 0 ? record.Substring(newline + 1) : null;
                if (value == null || !key.StartsWith("remote.", StringComparison.OrdinalIgnoreCase)) continue;
                var lastDot = key.LastIndexOf('.');
                if (lastDot <= "remote.".Length) continue;
                var name = key.Substring("remote.".Length, lastDot - "remote.".Length);
                var variable = key.Substring(lastDot + 1);
                var isUrl = variable.Equals("url", StringComparison.OrdinalIgnoreCase);
                var isFetch = variable.Equals("fetch", StringComparison.OrdinalIgnoreCase);
                if (!isUrl && !isFetch) continue;

                var remote = remotes.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.Ordinal));
                if (remote == null)
                {
                    remote = new GitRemote { Name = name };
                    remotes.Add(remote);
                }
                (isUrl ? remote.Urls : remote.FetchRefspecs).Add(value);
            }
            return remotes;
        }

        /// <summary>
        /// Among remotes whose (first) URL is official: origin, then upstream, then the ordinal first. The tracking ref is
        /// only reported for the default mapping of that remote, so refreshing it matches what the user's own fetch does.
        /// </summary>
        internal static bool SelectOfficialRemote(IReadOnlyList<GitRemote> remotes, Func<string, bool> isOfficial, string branch,
            out string remoteName, out string trackingRef)
        {
            remoteName = null;
            trackingRef = null;
            var official = remotes.Where(r => r.Urls.Count > 0 && isOfficial(r.Urls[0])).ToList();
            if (official.Count == 0) return false;

            var chosen = official.FirstOrDefault(r => r.Name == "origin")
                ?? official.FirstOrDefault(r => r.Name == "upstream")
                ?? official.OrderBy(r => r.Name, StringComparer.Ordinal).First();
            remoteName = chosen.Name;

            if (string.IsNullOrEmpty(branch) || !SafeRemoteName.IsMatch(chosen.Name)) return true;
            var wildcard = $"refs/heads/*:refs/remotes/{chosen.Name}/*";
            var single = $"refs/heads/{branch}:refs/remotes/{chosen.Name}/{branch}";
            foreach (var spec in chosen.FetchRefspecs)
            {
                var plain = spec.Trim().TrimStart('+');
                if (plain == wildcard || plain == single)
                {
                    trackingRef = $"refs/remotes/{chosen.Name}/{branch}";
                    break;
                }
            }
            return true;
        }

        /// <summary>From <c>git symbolic-ref -q --short HEAD</c>: exit 1 is a detached HEAD; only main and beta may update.</summary>
        internal static BranchVerdict EvaluateBranch(int exitCode, string stdout, out string branch)
        {
            branch = null;
            if (exitCode == 1) return BranchVerdict.Detached;
            if (exitCode != 0) return BranchVerdict.Failed;
            branch = (stdout ?? string.Empty).Trim();
            if (branch.Length == 0) return BranchVerdict.Failed;
            return AllowedBranches.Contains(branch, StringComparer.Ordinal) ? BranchVerdict.Allowed : BranchVerdict.Unsupported;
        }

        internal static PrefixKind ClassifyPrefix(string prefix)
        {
            var trimmed = (prefix ?? string.Empty).Trim();
            if (trimmed.Length == 0) return PrefixKind.PackageIsRepoRoot;
            return string.Equals(trimmed, ClonePackageFolder + "/", StringComparison.OrdinalIgnoreCase)
                ? PrefixKind.Clone
                : PrefixKind.Foreign;
        }

        /// <summary>
        /// Entries of <c>status --porcelain=v1 -z</c> as "XY path" for display. Rename and copy records carry the original
        /// path as an extra NUL field, which is consumed. Any non-empty output is dirty, even if it does not parse.
        /// </summary>
        internal static List<string> ParsePorcelainZ(string output, out int count)
        {
            var entries = new List<string>();
            count = 0;
            if (string.IsNullOrEmpty(output)) return entries;
            var fields = output.Split('\0');
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field.Length == 0) continue;
                entries.Add(field);
                if (field.Length >= 2 && (field[0] == 'R' || field[0] == 'C' || field[1] == 'R' || field[1] == 'C'))
                    i++;
            }
            count = entries.Count;
            return entries;
        }

        /// <summary>The SHA of exactly <paramref name="refName"/> in ls-remote output (40 or 64 hex digits).</summary>
        internal static bool TryParseLsRemote(string output, string refName, out string sha)
        {
            sha = null;
            if (string.IsNullOrEmpty(output) || string.IsNullOrEmpty(refName)) return false;
            foreach (var raw in output.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var tab = line.IndexOf('\t');
                if (tab <= 0 || line.Substring(tab + 1) != refName) continue;
                var candidate = line.Substring(0, tab).Trim();
                if (!HexSha.IsMatch(candidate)) continue;
                sha = candidate;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Release tags (vX.Y.Z only) from <c>ls-remote --tags</c>, each resolved to its commit: an annotated tag's peeled
        /// "^{}" line wins over the tag object line.
        /// </summary>
        internal static List<ReleaseTag> ParseReleaseTags(string output)
        {
            var byName = new Dictionary<string, ReleaseTag>(StringComparer.Ordinal);
            var peeled = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in (output ?? string.Empty).Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                var sha = line.Substring(0, tab).Trim();
                var refName = line.Substring(tab + 1);
                if (!HexSha.IsMatch(sha) || !refName.StartsWith("refs/tags/", StringComparison.Ordinal)) continue;

                var name = refName.Substring("refs/tags/".Length);
                var isPeeled = name.EndsWith("^{}", StringComparison.Ordinal);
                if (isPeeled) name = name.Substring(0, name.Length - 3);
                if (!TryParseReleaseTag(name, out var version)) continue;

                if (!byName.TryGetValue(name, out var tag))
                {
                    tag = new ReleaseTag { Name = name, Version = version };
                    byName[name] = tag;
                }
                if (isPeeled)
                {
                    tag.Commit = sha;
                    peeled.Add(name);
                }
                else if (!peeled.Contains(name))
                {
                    tag.Commit = sha;
                }
            }
            return byName.Values.ToList();
        }

        internal static bool TryParseReleaseTag(string name, out Version version)
        {
            version = null;
            var match = ReleaseTagName.Match(name ?? string.Empty);
            if (!match.Success) return false;
            if (!int.TryParse(match.Groups[1].Value, out var major) ||
                !int.TryParse(match.Groups[2].Value, out var minor) ||
                !int.TryParse(match.Groups[3].Value, out var patch))
                return false;
            version = new Version(major, minor, patch);
            return true;
        }

        internal static bool TryNormalizeReleaseTag(string versionOrTag, out string tagName, out Version version)
        {
            tagName = null;
            version = null;
            if (string.IsNullOrWhiteSpace(versionOrTag)) return false;
            var trimmed = versionOrTag.Trim();
            var candidate = trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase)
                ? "v" + trimmed.Substring(1)
                : "v" + trimmed;
            if (!TryParseReleaseTag(candidate, out version)) return false;
            tagName = candidate;
            return true;
        }

        internal static bool IsStarHistoryCommitRecord(string author, string subject) =>
            string.Equals(author, "github-actions[bot]", StringComparison.Ordinal) &&
            string.Equals(subject, "docs: update Star History charts", StringComparison.Ordinal);

        internal static bool IsStarHistoryPath(string path) =>
            string.Equals(path, "docs/star-history-light.svg", StringComparison.Ordinal) ||
            string.Equals(path, "docs/star-history-dark.svg", StringComparison.Ordinal);

        /// <summary>
        /// Paths git lists under "…would be overwritten by merge/checkout:" (tab-indented, repository-relative, UTF-8
        /// verbatim with core.quotePath=false).
        /// </summary>
        internal static List<string> ParseOverwrittenPaths(string stderr)
        {
            var paths = new List<string>();
            var inList = false;
            foreach (var raw in (stderr ?? string.Empty).Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.IndexOf("would be overwritten by", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    inList = true;
                    continue;
                }
                if (!inList) continue;
                if (line.StartsWith("\t", StringComparison.Ordinal))
                {
                    var path = line.Trim();
                    if (path.Length > 0) paths.Add(path);
                }
                else
                {
                    inList = false;
                }
            }
            return paths;
        }

        private static string TrimSeparators(string path) =>
            path.Length > 1 ? path.TrimEnd('/', '\\') : path;

        // Windows and macOS file systems are case-insensitive by default.
        private static bool PathEquals(string a, string b) =>
            string.Equals(a, b, GitCliRunner.IsWindows || GitCliRunner.IsMac ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}

// Producer:Betsy
