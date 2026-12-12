using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>How a local install gets updated; decided on every run by <see cref="LocalGitSync.Probe"/>.</summary>
    /// fast-forward, on the main thread) and tests run it directly against throwaway repositories.
    /// </summary>
    internal static partial class LocalGitSync
    {
        internal const string OfficialRepoHttpsUrl = "https://github.com/Besty0728/Unity-Skills.git";
        internal const string OfficialRootCommitSha = "3924526a1bc4636da03b550ad3c4fb9735f03eed";
        internal const string ClonePackageFolder = "SkillsForUnity";

        /// <summary>Manual verification only (set by reflection from a throwaway project): fetch from this URL instead.</summary>
        internal static string OfficialUrlOverrideForTesting;

        internal const int MaxListedEntries = 8;

        private const int ReadTimeoutMs = 15000;
        private const int StatusTimeoutMs = 60000;
        private const int RemoteTimeoutMs = 60000;
        private const int FetchTimeoutMs = 300000;
        private const int WriteTimeoutMs = 60000;
        private const int MaxLoggedStderr = 2000;

        // git switch arrived in 2.23; older supported versions use the equivalent checkout --detach.
        private static readonly Version SwitchVersion = new Version(2, 23);

        private static readonly string[] AllowedBranches = { "main", "beta" };
        private static readonly string[] OfficialHttpHosts = { "github.com", "www.github.com", "ssh.github.com" };
        private static readonly string[] OfficialScpHosts = { "github.com", "ssh.github.com" };
        private static readonly string[] UrlSchemes = { "https", "http", "ssh", "git", "git+ssh", "ssh+git" };
        private const string OfficialRepoPath = "Besty0728/Unity-Skills";

        // Refnames may contain a single quote, which the argument guard rejects; tracking refs are only derived for
        // remote names that stay safe.
        private static readonly Regex SafeRemoteName = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._/-]*$", RegexOptions.CultureInvariant);
        private static readonly Regex ReleaseTagName = new Regex(@"^v(\d+)\.(\d+)\.(\d+)$", RegexOptions.CultureInvariant);
        private static readonly Regex HexSha = new Regex(@"^(?:[0-9a-f]{40}|[0-9a-f]{64})$", RegexOptions.CultureInvariant);

        // ===== Probe =====

        /// <summary>
        /// Decides the track (see the decision table in the self-update spec), top to bottom, first match wins. Read-only:
        /// no network, no writes. Git decides clone versus copy; the filesystem walk for .git only backs it up when no
        /// usable git exists.
        /// </summary>
        internal static LocalUpdateProbe Probe(GitSyncContext ctx)
        {
            ctx.Phase = GitSyncPhase.Probing;
            var probe = new LocalUpdateProbe { PackageDir = ctx.PackageDir };
            TryFindGitMarker(ctx.PackageDir, out var markerRoot, ctx.MarkerCeiling);
            probe.MarkerRoot = markerRoot;

            // Replacing a folder that is itself a repository would delete its .git with it.
            if (HasGitMarker(ctx.PackageDir))
                return Block(probe, LocalUpdateOutcome.PackageDirIsRepository);

            if (string.IsNullOrEmpty(ctx.GitPath))
            {
                if (markerRoot == null) return ArchiveTrack(probe, LocalUpdateTrack.Archive);
                // Never cover a clone with an archive: that is exactly how HEAD and the working tree drift apart.
                if (IsCloneShaped(ctx.PackageDir, markerRoot))
                    return Block(probe, ctx.GitVersion != null ? LocalUpdateOutcome.GitTooOld : LocalUpdateOutcome.GitMissingForRepository);
                return ArchiveTrack(probe, LocalUpdateTrack.ArchiveUnverified);
            }

            var rev = Git(ctx, ReadTimeoutMs, false, "rev-parse", "--is-inside-work-tree", "--show-prefix",
                "--show-toplevel", "--absolute-git-dir", "--is-shallow-repository");
            if (!rev.Succeeded)
            {
                if (rev.Cancelled) return Block(probe, LocalUpdateOutcome.Cancelled);
                if (Contains(rev.StdErr, "dubious ownership"))
                {
                    LogFailure(ctx, "rev-parse", rev);
                    return Block(probe, LocalUpdateOutcome.GitUnsafeRepository);
                }
                if (rev.ExitCode == 128 && Contains(rev.StdErr, "not a git repository"))
                {
                    if (markerRoot == null) return ArchiveTrack(probe, LocalUpdateTrack.Archive);
                    // A .git on disk that git cannot read (stale worktree, filesystem boundary): stay conservative.
                    LogFailure(ctx, "rev-parse", rev);
                    return Block(probe, LocalUpdateOutcome.GitCommandFailed);
                }
                LogFailure(ctx, "rev-parse", rev);
                return Block(probe, LocalUpdateOutcome.GitCommandFailed);
            }

            var lines = rev.StdOut.Replace("\r", string.Empty).Split('\n');
            if (lines.Length < 5 || lines[0] != "true")
            {
                LogFailure(ctx, "rev-parse (unexpected output)", rev);
                return Block(probe, LocalUpdateOutcome.GitCommandFailed);
            }
            probe.RepoRoot = lines[2];
            probe.GitDir = lines[3];
            probe.IsShallow = lines[4] == "true";

            switch (ClassifyPrefix(lines[1]))
            {
                case PrefixKind.PackageIsRepoRoot:
                    return Block(probe, LocalUpdateOutcome.PackageDirIsRepository);
                case PrefixKind.Clone:
                    var remotes = ReadRemotes(ctx, out var remotesOk);
                    if (!remotesOk) return Block(probe, LocalUpdateOutcome.GitCommandFailed);
                    if (IsOfficialIdentity(ctx, probe, remotes))
                        return ProbeBranch(ctx, probe, remotes);
                    // A foreign repository that happens to have SkillsForUnity/ at its root: never fetch official
                    // history into it; treat it as a copy.
                    return ProbeVendored(ctx, probe);
                default:
                    return ProbeVendored(ctx, probe);
            }
        }

        private static bool IsOfficialIdentity(GitSyncContext ctx, LocalUpdateProbe probe, List<GitRemote> remotes)
        {
            if (remotes.Any(r => r.Urls.Count > 0 && IsOfficialRemoteUrl(ctx, r.Urls[0]))) return true;
            if (probe.IsShallow) return true;
            return HasCommit(ctx, ctx.OfficialRootCommit);
        }

        private static LocalUpdateProbe ProbeBranch(GitSyncContext ctx, LocalUpdateProbe probe, List<GitRemote> remotes)
        {
            var symbolic = Git(ctx, ReadTimeoutMs, false, "symbolic-ref", "-q", "--short", "HEAD");
            string branch = null;
            var verdict = symbolic.StartFailed || symbolic.TimedOut || symbolic.Cancelled
                ? BranchVerdict.Failed
                : EvaluateBranch(symbolic.ExitCode, symbolic.StdOut, out branch);

            var head = Git(ctx, ReadTimeoutMs, false, "rev-parse", "--verify", "-q", "HEAD^{commit}");
            if (!head.Succeeded)
            {
                // An unborn branch has no commit to fast-forward from.
                LogFailure(ctx, "rev-parse HEAD", head);
                return Block(probe, LocalUpdateOutcome.GitCommandFailed);
            }
            probe.HeadSha = head.StdOut.Trim();

            switch (verdict)
            {
                case BranchVerdict.Allowed:
                    probe.Branch = branch;
                    probe.HeadLabel = branch;
                    if (SelectOfficialRemote(remotes, url => IsOfficialRemoteUrl(ctx, url), branch,
                            out var remoteName, out var trackingRef))
                    {
                        probe.OfficialRemote = remoteName;
                        probe.TrackingRef = trackingRef;
                    }
                    probe.Track = string.Equals(branch, "main", StringComparison.Ordinal)
                        ? LocalUpdateTrack.GitTag
                        : LocalUpdateTrack.GitSync;
                    return probe;
                case BranchVerdict.Unsupported:
                    probe.Branch = branch;
                    probe.HeadLabel = branch;
                    return Block(probe, LocalUpdateOutcome.UnsupportedBranch);
                case BranchVerdict.Detached:
                    LabelDetachedHead(ctx, probe);
                    return Block(probe, LocalUpdateOutcome.DetachedHead);
                default:
                    LogFailure(ctx, "symbolic-ref", symbolic);
                    return Block(probe, LocalUpdateOutcome.GitCommandFailed);
            }
        }

        private static void LabelDetachedHead(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            var tags = Git(ctx, ReadTimeoutMs, false, "tag", "--points-at", "HEAD");
            if (tags.Succeeded)
            {
                var newest = tags.StdOut.Split('\n')
                    .Select(line => line.Trim())
                    .Select(name => TryParseReleaseTag(name, out var version) ? new ReleaseTag { Name = name, Version = version } : null)
                    .Where(tag => tag != null)
                    .OrderByDescending(tag => tag.Version)
                    .FirstOrDefault();
                if (newest != null)
                {
                    probe.HeadAtReleaseTag = true;
                    probe.HeadLabel = newest.Name;
                    return;
                }
            }

            var describe = Git(ctx, ReadTimeoutMs, false, "describe", "--tags", "--exact-match", "HEAD");
            probe.HeadLabel = describe.Succeeded && describe.StdOut.Trim().Length > 0
                ? describe.StdOut.Trim()
                : ShortSha(probe.HeadSha);
        }

        private static LocalUpdateProbe ProbeVendored(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            var tracked = Git(ctx, ReadTimeoutMs, false, "ls-files", "-z", "--", ".");
            if (!tracked.Succeeded)
            {
                LogFailure(ctx, "ls-files", tracked);
                return Block(probe, tracked.Cancelled ? LocalUpdateOutcome.Cancelled : LocalUpdateOutcome.GitCommandFailed);
            }
            // Untracked or ignored by the surrounding repository (a dotfiles repo in the home folder, say).
            if (tracked.StdOut.Split('\0').All(segment => segment.Length == 0))
                return ArchiveTrack(probe, LocalUpdateTrack.Archive);

            var verdict = CheckVendoredSubtree(ctx, out var entries, out var count);
            if (verdict != null)
            {
                probe.Entries = entries.Take(MaxListedEntries).ToList();
                probe.EntryCount = count;
                if (verdict == LocalUpdateOutcome.VendoredSubtreeModified)
                {
                    // Allow update checks (and unmodified previous self-update swaps) to proceed; Track B verifies
                    // fingerprint / asks before overwriting manual edits.
                    probe.HasVendoredChanges = true;
                    return ArchiveTrack(probe, LocalUpdateTrack.ArchiveInRepository);
                }
                return Block(probe, verdict.Value);
            }
            return ArchiveTrack(probe, LocalUpdateTrack.ArchiveInRepository);
        }

        /// <summary>
        /// A package tracked by another repository must be clean there, untracked files included, before the archive
        /// replaces it. Null when clean. The service reruns this on the main thread right before the swap.
        /// </summary>
        internal static LocalUpdateOutcome? CheckVendoredSubtree(GitSyncContext ctx, out IReadOnlyList<string> entries, out int count)
        {
            entries = Array.Empty<string>();
            count = 0;
            var status = Git(ctx, StatusTimeoutMs, false, "--no-optional-locks", "status", "--porcelain=v1", "-z",
                "--untracked-files=all", "--", ".");
            if (!status.Succeeded)
            {
                LogFailure(ctx, "status", status);
                return status.Cancelled ? LocalUpdateOutcome.Cancelled : LocalUpdateOutcome.GitCommandFailed;
            }
            entries = ParsePorcelainZ(status.StdOut, out count);
            return count > 0 ? LocalUpdateOutcome.VendoredSubtreeModified : (LocalUpdateOutcome?)null;
        }

        private static LocalUpdateProbe ArchiveTrack(LocalUpdateProbe probe, LocalUpdateTrack track)
        {
            var guard = CheckArchiveGuards(probe.PackageDir);
            if (guard != null) return Block(probe, guard.Value);
            probe.Track = track;
            return probe;
        }

        private static LocalUpdateProbe Block(LocalUpdateProbe probe, LocalUpdateOutcome blocker)
        {
            probe.Track = LocalUpdateTrack.Blocked;
            probe.Blocker = blocker;
            return probe;
        }

        // ===== Check (settings drawer: is there anything to update to) =====

        /// <summary>Asks the official remote what the probed install would move to. Writes nothing.</summary>
        internal static LocalUpdateResult CheckRemote(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            switch (probe.Track)
            {
                case LocalUpdateTrack.GitSync:
                {
                    var remote = LsRemoteBranch(ctx, probe.Branch, out var target);
                    if (remote != null) return Result(remote.Value, probe);
                    if (target == probe.HeadSha || IsLocalAncestor(ctx, target, probe.HeadSha))
                        return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);
                    var available = Result(LocalUpdateOutcome.UpdateAvailable, probe);
                    available.FromSha = probe.HeadSha;
                    available.ToSha = target;
                    available.TargetLabel = BranchTargetLabel(probe.Branch, target);
                    return available;
                }
                case LocalUpdateTrack.GitTag when probe.IsBranchTag:
                    return CheckRemoteMainTag(ctx, probe);
                case LocalUpdateTrack.Blocked when probe.Blocker == LocalUpdateOutcome.DetachedHead && probe.HeadAtReleaseTag:
                    return CheckRemoteDetachedTag(ctx, probe);
                case LocalUpdateTrack.Blocked:
                    return Result(probe.Blocker, probe);
                default:
                    return Result(LocalUpdateOutcome.ReleaseCheckRequired, probe);
            }
        }

        private static LocalUpdateResult CheckRemoteMainTag(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            if (string.IsNullOrWhiteSpace(ctx.TargetVersion))
                return Result(LocalUpdateOutcome.ReleaseCheckRequired, probe);
            if (!TryNormalizeReleaseTag(ctx.TargetVersion, out var tagName, out var targetVer))
                return Result(LocalUpdateOutcome.RecheckRequired, probe);
            if (TryNormalizeReleaseTag(ctx.CurrentVersion, out _, out var curVer) && targetVer <= curVer)
                return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);

            var remote = LsRemoteReleaseTag(ctx, tagName, out var tag);
            if (remote != null) return Result(remote.Value, probe);
            if (tag.Commit == probe.HeadSha || IsLocalAncestor(ctx, tag.Commit, probe.HeadSha))
                return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);

            var available = Result(LocalUpdateOutcome.UpdateAvailable, probe);
            available.FromSha = probe.HeadSha;
            available.ToSha = tag.Commit;
            available.TargetLabel = tag.Name;
            return available;
        }

        private static LocalUpdateResult CheckRemoteDetachedTag(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            var run = Git(ctx, RemoteTimeoutMs, true, "ls-remote", "--tags", ctx.OfficialUrl);
            if (!run.Succeeded)
            {
                LogFailure(ctx, "ls-remote --tags", run);
                return Result(run.Cancelled ? LocalUpdateOutcome.Cancelled : LocalUpdateOutcome.NetworkError, probe);
            }

            var tags = ParseReleaseTags(run.StdOut);
            var current = tags.Where(tag => tag.Commit == probe.HeadSha).OrderByDescending(tag => tag.Version).FirstOrDefault();
            if (current == null) return Result(LocalUpdateOutcome.DetachedHead, probe);

            probe.Track = LocalUpdateTrack.GitTag;
            probe.HeadLabel = current.Name;

            if (string.IsNullOrWhiteSpace(ctx.TargetVersion))
                return Result(LocalUpdateOutcome.ReleaseCheckRequired, probe);
            if (!TryNormalizeReleaseTag(ctx.TargetVersion, out var tagName, out _))
                return Result(LocalUpdateOutcome.RecheckRequired, probe);

            var targetTag = tags.FirstOrDefault(tag => string.Equals(tag.Name, tagName, StringComparison.Ordinal));
            if (targetTag == null) return Result(LocalUpdateOutcome.GitCommandFailed, probe);

            if (targetTag.Version <= current.Version ||
                (TryNormalizeReleaseTag(ctx.CurrentVersion, out _, out var curVer) && targetTag.Version <= curVer))
                return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);

            var available = Result(LocalUpdateOutcome.UpdateAvailable, probe);
            available.FromSha = probe.HeadSha;
            available.ToSha = targetTag.Commit;
            available.TargetLabel = targetTag.Name;
            return available;
        }
    }
}

// Producer:Betsy
