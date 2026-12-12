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
        // ===== Prepare (worker thread; reads, network, fetch -- never touches the working tree) =====

        /// <summary>
        /// Everything before the single write: whole-repository clean check, the official head or release tag by ls-remote,
        /// fetch, and the ancestry test. UpdateAvailable here means "ready": <see cref="Apply"/> moves to ToSha.
        /// </summary>
        internal static LocalUpdateResult Prepare(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            if (probe.Track == LocalUpdateTrack.GitSync) return PrepareBranch(ctx, probe);
            if (probe.IsBranchTag) return PrepareMainTag(ctx, probe);
            if (probe.Track == LocalUpdateTrack.Blocked && probe.Blocker == LocalUpdateOutcome.DetachedHead && probe.HeadAtReleaseTag)
                return PrepareDetachedTag(ctx, probe);
            return Result(probe.Track == LocalUpdateTrack.Blocked ? probe.Blocker : LocalUpdateOutcome.ReleaseCheckRequired, probe);
        }

        private static LocalUpdateResult PrepareBranch(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            if (HasUnmergedEntries(ctx, out var conflictOutcome))
                return Result(conflictOutcome, probe);

            var remote = LsRemoteBranch(ctx, probe.Branch, out var target);
            if (remote != null) return Result(remote.Value, probe);
            if (target == probe.HeadSha) return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);

            var refspec = probe.TrackingRef != null
                ? $"+refs/heads/{probe.Branch}:{probe.TrackingRef}"
                : $"refs/heads/{probe.Branch}";
            ctx.PhaseTarget = probe.Branch;
            ctx.PhaseTargetIsTag = false;
            var fetched = Fetch(ctx, refspec);
            if (fetched != null) return Result(fetched.Value, probe);

            if (!HasCommit(ctx, target))
            {
                ctx.Add(GitLogLevel.Error, $"Self-update: the fetched official {probe.Branch} head {target} is missing from {probe.RepoRoot}.");
                return Result(LocalUpdateOutcome.GitCommandFailed, probe);
            }

            var forward = MergeBase(ctx, probe.HeadSha, target);
            if (forward == 1)
            {
                var behind = MergeBase(ctx, target, probe.HeadSha);
                if (behind == 0) return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);
                return Result(behind == 1 ? LocalUpdateOutcome.Diverged : LocalUpdateOutcome.GitCommandFailed, probe);
            }
            if (forward != 0) return Result(LocalUpdateOutcome.GitCommandFailed, probe);

            var targetLabel = BranchTargetLabel(probe.Branch, target);
            var overlap = CheckOverlappingChanges(ctx, probe, probe.HeadSha, target, targetLabel, null, out var needsThreeWay, out _);
            if (overlap != null) return overlap;

            var ready = Result(LocalUpdateOutcome.UpdateAvailable, probe);
            ready.FromSha = probe.HeadSha;
            ready.ToSha = target;
            ready.TargetLabel = targetLabel;
            ready.NeedsThreeWayMerge = needsThreeWay;
            return ready;
        }

        private static LocalUpdateResult PrepareMainTag(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            if (HasUnmergedEntries(ctx, out var conflictOutcome))
                return Result(conflictOutcome, probe);

            if (!TryNormalizeReleaseTag(ctx.TargetVersion, out var tagName, out var targetVer))
                return Result(LocalUpdateOutcome.RecheckRequired, probe);

            if (TryNormalizeReleaseTag(ctx.CurrentVersion, out _, out var curVer) && targetVer <= curVer)
                return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);

            var remote = LsRemoteReleaseTag(ctx, tagName, out var targetTag);
            if (remote != null) return Result(remote.Value, probe);
            if (targetTag.Commit == probe.HeadSha) return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);

            var tagRef = "refs/tags/" + targetTag.Name;
            ctx.PhaseTarget = targetTag.Name;
            ctx.PhaseTargetIsTag = true;
            var fetched = Fetch(ctx, tagRef + ":" + tagRef);
            if (fetched == LocalUpdateOutcome.Cancelled) return Result(LocalUpdateOutcome.Cancelled, probe);

            var local = Git(ctx, ReadTimeoutMs, false, "rev-parse", "--verify", "-q", tagRef + "^{commit}");
            if (!local.Succeeded)
                return Result(fetched ?? LocalUpdateOutcome.GitCommandFailed, probe);
            if (local.StdOut.Trim() != targetTag.Commit)
            {
                ctx.Add(GitLogLevel.Error,
                    $"Self-update: the local tag {targetTag.Name} in {probe.RepoRoot} points at {ShortSha(local.StdOut.Trim())}, not at the official release {ShortSha(targetTag.Commit)}; it was left untouched.");
                return Result(LocalUpdateOutcome.GitCommandFailed, probe);
            }

            var transition = EvaluateMainBranchTransition(ctx, probe, probe.HeadSha, targetTag.Commit, out var needsBranchAlign);
            if (transition != null) return transition;

            var overlap = CheckOverlappingChanges(ctx, probe, probe.HeadSha, targetTag.Commit, targetTag.Name, tagRef, out var needsThreeWay, out _);
            if (overlap != null)
            {
                overlap.NeedsBranchAlign = needsBranchAlign;
                return overlap;
            }

            var ready = Result(LocalUpdateOutcome.UpdateAvailable, probe);
            ready.FromSha = probe.HeadSha;
            ready.ToSha = targetTag.Commit;
            ready.TargetLabel = targetTag.Name;
            ready.TargetRef = tagRef;
            ready.NeedsThreeWayMerge = needsThreeWay;
            ready.NeedsBranchAlign = needsBranchAlign;
            return ready;
        }

        private static LocalUpdateResult PrepareDetachedTag(GitSyncContext ctx, LocalUpdateProbe probe)
        {
            if (HasUnmergedEntries(ctx, out var conflictOutcome))
                return Result(conflictOutcome, probe);

            if (!TryNormalizeReleaseTag(ctx.TargetVersion, out var tagName, out _))
                return Result(LocalUpdateOutcome.RecheckRequired, probe);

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

            var targetTag = tags.FirstOrDefault(tag => string.Equals(tag.Name, tagName, StringComparison.Ordinal));
            if (targetTag == null) return Result(LocalUpdateOutcome.GitCommandFailed, probe);

            if (targetTag.Version <= current.Version ||
                (TryNormalizeReleaseTag(ctx.CurrentVersion, out _, out var curVer) && targetTag.Version <= curVer))
                return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);

            // Non-forcing refspec: a local tag of that name pointing elsewhere is never overwritten; fetch refuses.
            var tagRef = "refs/tags/" + targetTag.Name;
            ctx.PhaseTarget = targetTag.Name;
            ctx.PhaseTargetIsTag = true;
            var fetched = Fetch(ctx, tagRef + ":" + tagRef);
            if (fetched == LocalUpdateOutcome.Cancelled) return Result(LocalUpdateOutcome.Cancelled, probe);

            // A tag already present locally at the official commit works even when the fetch itself failed.
            var local = Git(ctx, ReadTimeoutMs, false, "rev-parse", "--verify", "-q", tagRef + "^{commit}");
            if (local.Succeeded && local.StdOut.Trim() == targetTag.Commit)
            {
                var overlap = CheckOverlappingChanges(ctx, probe, probe.HeadSha, targetTag.Commit, targetTag.Name, tagRef, out var needsThreeWay, out _);
                if (overlap != null) return overlap;

                var ready = Result(LocalUpdateOutcome.UpdateAvailable, probe);
                ready.FromSha = probe.HeadSha;
                ready.ToSha = targetTag.Commit;
                ready.TargetLabel = targetTag.Name;
                ready.TargetRef = tagRef;
                ready.NeedsThreeWayMerge = needsThreeWay;
                return ready;
            }
            if (local.Succeeded)
            {
                ctx.Add(GitLogLevel.Error,
                    $"Self-update: the local tag {targetTag.Name} in {probe.RepoRoot} points at {ShortSha(local.StdOut.Trim())}, not at the official release {ShortSha(targetTag.Commit)}; it was left untouched.");
                return Result(LocalUpdateOutcome.GitCommandFailed, probe);
            }
            return Result(fetched ?? LocalUpdateOutcome.GitCommandFailed, probe);
        }

        private static LocalUpdateResult EvaluateMainBranchTransition(GitSyncContext ctx, LocalUpdateProbe probe,
            string headSha, string targetCommit, out bool needsBranchAlign)
        {
            needsBranchAlign = false;
            var forward = MergeBase(ctx, headSha, targetCommit);
            if (forward == 0)
            {
                needsBranchAlign = false;
                return null;
            }
            if (forward != 1) return Result(LocalUpdateOutcome.GitCommandFailed, probe);

            var behind = MergeBase(ctx, targetCommit, headSha);
            if (behind == 0) return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);
            if (behind != 1) return Result(LocalUpdateOutcome.GitCommandFailed, probe);

            if (!string.IsNullOrEmpty(probe.TrackingRef) && HasCommit(ctx, probe.TrackingRef) &&
                MergeBase(ctx, headSha, probe.TrackingRef) == 0)
            {
                needsBranchAlign = true;
                return null;
            }

            if (IsStarHistoryOnlyDivergence(ctx, targetCommit, headSha))
            {
                needsBranchAlign = true;
                return null;
            }

            return Result(LocalUpdateOutcome.Diverged, probe);
        }

        /// <summary>Parses `git cherry` output ("+ sha" / "- sha"), returning unmatched "+" commit SHAs and total valid lines.</summary>
        internal static List<string> ParseCherryAddedCommits(string output, out int totalCommits)
        {
            var added = new List<string>();
            totalCommits = 0;
            foreach (var raw in (output ?? string.Empty).Split('\n'))
            {
                var line = raw.TrimEnd('\r').Trim();
                if (line.Length < 3 || line[1] != ' ' || (line[0] != '+' && line[0] != '-')) continue;
                var sha = line.Substring(2).Trim();
                if (!HexSha.IsMatch(sha)) continue;
                totalCommits++;
                if (line[0] == '+') added.Add(sha);
            }
            return added;
        }

        private static bool IsStarHistoryCommit(GitSyncContext ctx, string sha)
        {
            var showRun = Git(ctx, ReadTimeoutMs, false, "show", "-s", "--format=%an%x09%s", sha);
            if (!showRun.Succeeded) return false;

            var line = (showRun.StdOut ?? string.Empty).TrimEnd('\r', '\n');
            var tab = line.IndexOf('\t');
            if (tab <= 0) return false;

            var author = line.Substring(0, tab);
            var subject = line.Substring(tab + 1);
            if (!IsStarHistoryCommitRecord(author, subject)) return false;

            var diffRun = Git(ctx, ReadTimeoutMs, false, "diff-tree", "--no-commit-id", "--name-only", "-r", "-z", sha);
            if (!diffRun.Succeeded) return false;

            var paths = diffRun.StdOut.Split('\0').Where(p => p.Length > 0).ToList();
            return paths.Count > 0 && paths.All(IsStarHistoryPath);
        }

        private static bool IsStarHistoryOnlyDivergence(GitSyncContext ctx, string targetCommit, string headSha)
        {
            var cherryRun = Git(ctx, ReadTimeoutMs, false, "cherry", targetCommit, headSha);
            if (cherryRun.Succeeded)
            {
                var added = ParseCherryAddedCommits(cherryRun.StdOut, out var totalCommits);
                if (totalCommits > 0)
                    return added.All(sha => IsStarHistoryCommit(ctx, sha));
            }

            var logRun = Git(ctx, ReadTimeoutMs, false, "log", "--format=%H%x09%an%x09%s", "-z", $"{targetCommit}..{headSha}");
            if (!logRun.Succeeded) return false;

            var records = logRun.StdOut.Split('\0').Where(r => r.Length > 0).ToList();
            if (records.Count == 0) return false;

            foreach (var record in records)
            {
                var firstTab = record.IndexOf('\t');
                var secondTab = firstTab >= 0 ? record.IndexOf('\t', firstTab + 1) : -1;
                if (firstTab <= 0 || secondTab <= firstTab) return false;

                var sha = record.Substring(0, firstTab).Trim();
                var author = record.Substring(firstTab + 1, secondTab - firstTab - 1);
                var subject = record.Substring(secondTab + 1);
                if (!HexSha.IsMatch(sha) || !IsStarHistoryCommitRecord(author, subject))
                    return false;

                var diffRun = Git(ctx, ReadTimeoutMs, false, "diff-tree", "--no-commit-id", "--name-only", "-r", "-z", sha);
                if (!diffRun.Succeeded) return false;

                var paths = diffRun.StdOut.Split('\0').Where(p => p.Length > 0).ToList();
                if (paths.Count == 0 || !paths.All(IsStarHistoryPath))
                    return false;
            }
            return true;
        }

        // ===== Apply (main thread, inside LockReloadAssemblies) =====

        /// <summary>
        /// The only step that writes the working tree. Re-verifies branch, HEAD and cleanliness first (the user may have
        /// used git in between); if anything moved it re-classifies rather than continuing. Then one fast-forward (or,
        /// for GitTag, one detached switch), neither of which overwrites ignored files.
        /// </summary>
        internal static LocalUpdateResult Apply(GitSyncContext ctx, LocalUpdateResult prepared)
        {
            ctx.Phase = GitSyncPhase.Applying;
            var probe = prepared.Probe;
            var target = prepared.ToSha;

            var symbolic = Git(ctx, ReadTimeoutMs, false, "symbolic-ref", "-q", "--short", "HEAD");
            var head = Git(ctx, ReadTimeoutMs, false, "rev-parse", "--verify", "-q", "HEAD^{commit}");
            if (!head.Succeeded)
            {
                LogFailure(ctx, "rev-parse HEAD", head);
                return Result(LocalUpdateOutcome.GitCommandFailed, probe);
            }
            var headNow = head.StdOut.Trim();
            string branchNow = null;
            var verdict = symbolic.StartFailed || symbolic.TimedOut
                ? BranchVerdict.Failed
                : EvaluateBranch(symbolic.ExitCode, symbolic.StdOut, out branchNow);

            var needsBranchAlign = false;
            if (probe.IsDetachedTag)
            {
                if (verdict != BranchVerdict.Detached || headNow != probe.HeadSha)
                    return Result(LocalUpdateOutcome.RecheckRequired, probe);
            }
            else if (probe.IsBranchTag)
            {
                if (verdict == BranchVerdict.Detached) return Result(LocalUpdateOutcome.DetachedHead, probe);
                if (verdict == BranchVerdict.Failed) return Result(LocalUpdateOutcome.GitCommandFailed, probe);
                if (!string.Equals(branchNow, probe.Branch, StringComparison.Ordinal))
                    return Result(verdict == BranchVerdict.Unsupported ? LocalUpdateOutcome.UnsupportedBranch : LocalUpdateOutcome.RecheckRequired, probe);

                var transition = EvaluateMainBranchTransition(ctx, probe, headNow, target, out needsBranchAlign);
                if (transition != null) return transition;
            }
            else
            {
                if (verdict == BranchVerdict.Detached) return Result(LocalUpdateOutcome.DetachedHead, probe);
                if (verdict == BranchVerdict.Failed) return Result(LocalUpdateOutcome.GitCommandFailed, probe);
                // Another branch now: the fetched head belongs to the old one, so it must never be merged here.
                if (!string.Equals(branchNow, probe.Branch, StringComparison.Ordinal))
                    return Result(verdict == BranchVerdict.Unsupported ? LocalUpdateOutcome.UnsupportedBranch : LocalUpdateOutcome.RecheckRequired, probe);
                // Same branch, moved since Prepare (a commit, a pull): still fine if it is a fast-forward to target.
                if (headNow != probe.HeadSha)
                {
                    var forward = MergeBase(ctx, headNow, target);
                    if (forward == 1)
                    {
                        var behind = MergeBase(ctx, target, headNow);
                        if (behind == 0) return Result(LocalUpdateOutcome.AlreadyUpToDate, probe);
                        return Result(behind == 1 ? LocalUpdateOutcome.Diverged : LocalUpdateOutcome.GitCommandFailed, probe);
                    }
                    if (forward != 0) return Result(LocalUpdateOutcome.GitCommandFailed, probe);
                }
            }

            if (HasUnmergedEntries(ctx, out var conflictOutcome))
                return Result(conflictOutcome, probe);

            var overlap = CheckOverlappingChanges(ctx, probe, headNow, target, prepared.TargetLabel, prepared.TargetRef, out var needsThreeWay, out var overlappingEntries);
            if (overlap != null)
            {
                overlap.NeedsBranchAlign = needsBranchAlign;
                return overlap;
            }

            if (needsThreeWay)
                return ApplyWithThreeWayMerge(ctx, probe, headNow, target, prepared.TargetLabel, prepared.TargetRef, needsBranchAlign, overlappingEntries);

            return RunDirectWrite(ctx, probe, headNow, target, prepared.TargetLabel, prepared.TargetRef, needsBranchAlign);
        }

        private static LocalUpdateResult RunDirectWrite(GitSyncContext ctx, LocalUpdateProbe probe,
            string headNow, string target, string targetLabel, string targetRef, bool needsBranchAlign)
        {
            var preStatus = Git(ctx, StatusTimeoutMs, false, "--no-optional-locks", "status", "--porcelain=v1", "-z", "--untracked-files=normal");
            if (!preStatus.Succeeded)
            {
                LogFailure(ctx, "status", preStatus);
                return Result(preStatus.Cancelled ? LocalUpdateOutcome.Cancelled : LocalUpdateOutcome.GitCommandFailed, probe);
            }

            var write = ExecuteWriteCommand(ctx, probe, target, targetRef, needsBranchAlign);
            var outcome = ClassifyWrite(ctx, probe, write, target, preStatus.StdOut, out var entries, out var count);
            var result = Result(outcome, probe);
            result.FromSha = headNow;
            result.ToSha = target;
            result.TargetLabel = targetLabel;
            result.TargetRef = targetRef;
            result.NeedsBranchAlign = needsBranchAlign;
            result.Entries = entries;
            result.EntryCount = count;
            if (outcome == LocalUpdateOutcome.WouldOverwriteLocalFiles &&
                TryDetectLegacyOverwrittenClone(ctx, probe.PackageDir, out var headVer, out var diskVer))
            {
                result.IsLegacyArchiveClone = true;
                result.CanStashAndSync = true;
                result.HeadPackageVersion = headVer;
                result.DiskPackageVersion = diskVer;
            }
            return result;
        }

        private static ProcessRunResult ExecuteWriteCommand(GitSyncContext ctx, LocalUpdateProbe probe,
            string target, string targetRef, bool needsBranchAlign)
        {
            if (probe.IsDetachedTag)
            {
                return ctx.GitVersion != null && ctx.GitVersion < SwitchVersion
                    ? Git(ctx, WriteTimeoutMs, true, "checkout", "--detach", "--no-overwrite-ignore", "--quiet", targetRef)
                    : Git(ctx, WriteTimeoutMs, true, "switch", "--detach", "--no-overwrite-ignore", "--quiet", targetRef);
            }
            if (probe.IsBranchTag && needsBranchAlign)
            {
                return ctx.GitVersion != null && ctx.GitVersion < SwitchVersion
                    ? Git(ctx, WriteTimeoutMs, true, "checkout", "-B", probe.Branch, "--no-overwrite-ignore", "--quiet", target)
                    : Git(ctx, WriteTimeoutMs, true, "switch", "-C", probe.Branch, "--no-overwrite-ignore", "--quiet", target);
            }
            return Git(ctx, WriteTimeoutMs, true, "merge", "--ff-only", "--no-overwrite-ignore", "--quiet", target);
        }

        /// <summary>
        /// Attempts a clean 3-way merge of tracked/staged local edits across a fast-forward or tag switch.
        /// If any line conflicts, rolls HEAD, index and working tree back byte-for-byte before returning WouldOverwriteLocalFiles.
        /// </summary>
        private static LocalUpdateResult ApplyWithThreeWayMerge(GitSyncContext ctx, LocalUpdateProbe probe,
            string headNow, string target, string targetLabel, string targetRef, bool needsBranchAlign, IReadOnlyList<string> overlappingEntries)
        {
            var stashPush = Git(ctx, WriteTimeoutMs, true,
                "-c", "user.name=UnitySkills",
                "-c", "user.email=unity-skills@local",
                "stash", "push", "-m", "unity-skills-selfupdate-merge");
            if (!stashPush.Succeeded)
            {
                if (stashPush.Cancelled) return Result(LocalUpdateOutcome.Cancelled, probe);
                LogFailure(ctx, "stash push (3-way)", stashPush);
                return Result(Contains(stashPush.StdErr, "index.lock")
                    ? LocalUpdateOutcome.GitRepositoryLocked
                    : LocalUpdateOutcome.GitCommandFailed, probe);
            }

            if (Contains(stashPush.StdOut, "No local changes to save"))
                return RunDirectWrite(ctx, probe, headNow, target, targetLabel, targetRef, needsBranchAlign);

            var write = ExecuteWriteCommand(ctx, probe, target, targetRef, needsBranchAlign);
            if (!write.Succeeded && !HeadIs(ctx, target))
            {
                RollbackToHeadWithPop(ctx, headNow);
                var outcome = ClassifyWrite(ctx, probe, write, target, string.Empty, out var entries, out var count);
                var failed = Result(outcome, probe);
                failed.FromSha = headNow;
                failed.ToSha = target;
                failed.TargetLabel = targetLabel;
                failed.TargetRef = targetRef;
                failed.NeedsBranchAlign = needsBranchAlign;
                failed.Entries = entries;
                failed.EntryCount = count;
                return failed;
            }

            var apply = Git(ctx, WriteTimeoutMs, true, "stash", "apply", "--index", "--quiet");
            if (apply.Succeeded)
            {
                Git(ctx, WriteTimeoutMs, true, "stash", "drop", "--quiet");
                var updated = Result(LocalUpdateOutcome.Updated, probe);
                updated.FromSha = headNow;
                updated.ToSha = target;
                updated.TargetLabel = targetLabel;
                updated.TargetRef = targetRef;
                updated.NeedsBranchAlign = needsBranchAlign;
                return updated;
            }

            var conflicts = ReadConflictingPaths(ctx);
            if (conflicts.Count == 0)
                conflicts = ParseOverwrittenPaths(apply.StdErr);
            if (conflicts.Count == 0 && overlappingEntries != null)
                conflicts = overlappingEntries.ToList();
            RollbackToHeadWithPop(ctx, headNow);

            var conflictResult = Result(LocalUpdateOutcome.WouldOverwriteLocalFiles, probe);
            conflictResult.FromSha = headNow;
            conflictResult.ToSha = target;
            conflictResult.TargetLabel = targetLabel;
            conflictResult.TargetRef = targetRef;
            conflictResult.NeedsBranchAlign = needsBranchAlign;
            conflictResult.CanStashAndSync = true;
            conflictResult.Entries = conflicts.Take(MaxListedEntries).ToList();
            conflictResult.EntryCount = conflicts.Count;
            return conflictResult;
        }

        private static List<string> ReadConflictingPaths(GitSyncContext ctx)
        {
            var run = Git(ctx, ReadTimeoutMs, false, "diff", "--name-only", "-z", "--diff-filter=U");
            if (!run.Succeeded || string.IsNullOrEmpty(run.StdOut))
                return new List<string>();
            return run.StdOut.Split('\0').Where(p => p.Length > 0).ToList();
        }

        private static void RollbackToHeadWithPop(GitSyncContext ctx, string headNow)
        {
            var reset = Git(ctx, WriteTimeoutMs, true, "reset", "--hard", "--quiet", headNow);
            if (!reset.Succeeded)
                LogFailure(ctx, "reset --hard (rollback)", reset);

            var popIndex = Git(ctx, WriteTimeoutMs, true, "stash", "pop", "--index", "--quiet");
            if (!popIndex.Succeeded)
            {
                var popPlain = Git(ctx, WriteTimeoutMs, true, "stash", "pop", "--quiet");
                if (!popPlain.Succeeded)
                    LogFailure(ctx, "stash pop (rollback)", popPlain);
            }
        }

        /// <summary>
        /// Saves the entire dirty tree (tracked, staged and untracked) to git stash before running <see cref="Apply"/>.
        /// Only called after explicit user confirmation for a legacy archive-overwritten clone or conflict fallback; never pops afterwards.
        /// </summary>
        internal static LocalUpdateResult StashAndApply(GitSyncContext ctx, LocalUpdateResult prepared)
        {
            var probe = prepared.Probe;
            var stash = Git(ctx, WriteTimeoutMs, true,
                "-c", "user.name=UnitySkills",
                "-c", "user.email=unity-skills@local",
                "stash", "push", "-u", "-m", "unity-skills-selfupdate-backup");
            if (!stash.Succeeded)
            {
                if (stash.Cancelled) return Result(LocalUpdateOutcome.Cancelled, probe);
                LogFailure(ctx, "stash push", stash);
                return Result(Contains(stash.StdErr, "index.lock")
                    ? LocalUpdateOutcome.GitRepositoryLocked
                    : LocalUpdateOutcome.GitCommandFailed, probe);
            }

            ctx.Add(GitLogLevel.Warning,
                "Self-update: saved the previous working tree to git stash (unity-skills-selfupdate-backup) before syncing.");
            return Apply(ctx, prepared);
        }

        private static LocalUpdateOutcome ClassifyWrite(GitSyncContext ctx, LocalUpdateProbe probe, ProcessRunResult write,
            string target, string preWriteStatus, out IReadOnlyList<string> entries, out int count)
        {
            entries = Array.Empty<string>();
            count = 0;
            // Exit 0 is trusted: HEAD was verified against the prepared state just before, so the move went to target.
            if (write.Succeeded) return LocalUpdateOutcome.Updated;

            if (Contains(write.StdErr, "would be overwritten by"))
            {
                var paths = ParseOverwrittenPaths(write.StdErr);
                count = paths.Count;
                entries = paths.Take(MaxListedEntries).ToList();
                return LocalUpdateOutcome.WouldOverwriteLocalFiles;
            }
            if (Contains(write.StdErr, "index.lock"))
            {
                LogFailure(ctx, "fast-forward", write);
                return LocalUpdateOutcome.GitRepositoryLocked;
            }

            if (HeadIs(ctx, target))
            {
                // Noise after a successful move (a post-merge / post-checkout hook failing, say).
                ctx.Add(GitLogLevel.Warning, $"Self-update: git reported {DescribeRun(write)} but HEAD reached {ShortSha(target)}: {Clip(write.StdErr)}");
                return LocalUpdateOutcome.Updated;
            }

            LogFailure(ctx, "fast-forward", write);
            var status = Git(ctx, StatusTimeoutMs, false, "--no-optional-locks", "status", "--porcelain=v1", "-z", "--untracked-files=normal");
            if (status.Succeeded && string.Equals(status.StdOut, preWriteStatus, StringComparison.Ordinal))
                return LocalUpdateOutcome.GitCommandFailed;
            ctx.Add(GitLogLevel.Error,
                $"Self-update: the working tree of {probe.RepoRoot} may hold part of the update. If git still has an index.lock there after the editor is idle, remove it; then run git status.");
            return LocalUpdateOutcome.MergeInterrupted;
        }
    }
}

// Producer:Betsy
