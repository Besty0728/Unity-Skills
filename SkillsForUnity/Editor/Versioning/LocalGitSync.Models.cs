using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal enum LocalUpdateTrack
    {
        /// <summary>No repository around the package: the folder is replaced with the release archive.</summary>
        Archive,
        /// <summary>Copied into another repository and clean there: archive, which that repository then shows as a diff.</summary>
        ArchiveInRepository,
        /// <summary>Inside another repository but no git to prove the folder clean: archive only after the user confirms.</summary>
        ArchiveUnverified,
        /// <summary>An official clone on beta: fast-forward to the official branch head.</summary>
        GitSync,
        /// <summary>An official clone on main or detached at an official release tag: move to the target release tag.</summary>
        GitTag,
        /// <summary>Nothing may be written; <see cref="LocalUpdateProbe.Blocker"/> says why.</summary>
        Blocked,
    }

    /// <summary>Results of the local self-update. UI only: no REST skill starts a self-update, so none of these are wire codes.</summary>
    internal enum LocalUpdateOutcome
    {
        Updated,
        AlreadyUpToDate,
        UpdateAvailable,
        /// <summary>Archive and release-tag tracks: the caller compares against the latest stable release itself.</summary>
        ReleaseCheckRequired,
        /// <summary>The install changed between check and update (another branch, the repository went away); check again.</summary>
        RecheckRequired,
        Cancelled,
        Busy,
        PackageRootNotFound,
        NetworkError,
        DiskError,
        InvalidPackage,
        GitMissingForRepository,
        GitTooOld,
        GitUnsafeRepository,
        GitRepositoryLocked,
        GitCommandFailed,
        DirtyWorktree,
        DetachedHead,
        UnsupportedBranch,
        Diverged,
        WouldOverwriteLocalFiles,
        MergeInterrupted,
        VendoredSubtreeModified,
        PackageDirIsRepository,
        PackageDirIsLink,
    }

    internal sealed class LocalUpdateProbe
    {
        public LocalUpdateTrack Track;
        public LocalUpdateOutcome Blocker;
        public string PackageDir, RepoRoot, GitDir, MarkerRoot, Branch, HeadSha, HeadLabel, OfficialRemote, TrackingRef;
        public bool IsShallow;
        /// <summary>Detached with a local vX.Y.Z tag at HEAD; whether it is an official release is only known after ls-remote.</summary>
        public bool HeadAtReleaseTag;
        /// <summary>ArchiveInRepository: the package subtree has uncommitted changes in the host repository.</summary>
        public bool HasVendoredChanges;
        public IReadOnlyList<string> Entries = Array.Empty<string>();
        public int EntryCount;

        /// <summary>An official clone, whatever the verdict: the settings drawer shows its branch or tag.</summary>
        public bool IsOfficialClone => Track == LocalUpdateTrack.GitSync || Track == LocalUpdateTrack.GitTag ||
            (Track == LocalUpdateTrack.Blocked &&
             (Blocker == LocalUpdateOutcome.DetachedHead || Blocker == LocalUpdateOutcome.UnsupportedBranch));

        public bool IsBranchTag => Track == LocalUpdateTrack.GitTag && !string.IsNullOrEmpty(Branch);
        public bool IsDetachedTag => Track == LocalUpdateTrack.GitTag && string.IsNullOrEmpty(Branch);
    }

    internal sealed class LocalUpdateResult
    {
        public LocalUpdateOutcome Outcome;
        public LocalUpdateProbe Probe;
        public string FromSha, ToSha, Version, BackupPath;
        /// <summary>What the update moves to, language neutral: "main @ 1a2b3c4" or "v2.9.0".</summary>
        public string TargetLabel;
        /// <summary>GitTag: the verified local tag ref the switch checks out.</summary>
        public string TargetRef;
        /// <summary>True when a legacy ZIP update overwrote an official clone and left HEAD on an older version.</summary>
        public bool IsLegacyArchiveClone;
        /// <summary>True when Prepare expects a 3-way stash-apply merge for overlapping tracked/staged edits.</summary>
        public bool NeedsThreeWayMerge;
        /// <summary>True when main must be aligned to an official release tag (Star History / docs commits on main).</summary>
        public bool NeedsBranchAlign;
        /// <summary>True when offering "save changes to git stash and sync" is safe for this refusal.</summary>
        public bool CanStashAndSync;
        public string HeadPackageVersion, DiskPackageVersion;
        public IReadOnlyList<string> Entries = Array.Empty<string>();
        public int EntryCount;
    }

    internal enum GitLogLevel { Verbose, Warning, Error }

    internal readonly struct GitLogLine
    {
        public readonly GitLogLevel Level;
        public readonly string Message;
        public GitLogLine(GitLogLevel level, string message) { Level = level; Message = message; }
    }

    internal enum GitSyncPhase { Probing, Fetching, Applying }

    /// <summary>
    /// Inputs of one self-update run, captured on the main thread. Log lines are collected here and written through
    /// SkillsLogger by the main thread, so the worker thread never touches a Unity API.
    /// </summary>
    internal sealed class GitSyncContext
    {
        public string GitPath;
        public Version GitVersion;
        public string PackageDir;
        public string OfficialUrl = LocalGitSync.OfficialRepoHttpsUrl;
        public string OfficialRootCommit = LocalGitSync.OfficialRootCommitSha;
        public string TargetVersion;
        public string CurrentVersion;
        /// <summary>Tests only: the .git marker walk never climbs above this directory.</summary>
        public string MarkerCeiling;
        public Func<bool> IsCancelled;

        private volatile int _phase;
        private volatile string _phaseTarget;
        private volatile int _phaseTargetIsTag;
        private readonly List<GitLogLine> _log = new List<GitLogLine>();

        /// <summary>What the worker is doing, for the progress bar the main thread draws.</summary>
        public GitSyncPhase Phase
        {
            get => (GitSyncPhase)_phase;
            set => _phase = (int)value;
        }

        /// <summary>The branch or tag the current phase works on.</summary>
        public string PhaseTarget
        {
            get => _phaseTarget;
            set => _phaseTarget = value;
        }

        /// <summary>True when <see cref="PhaseTarget"/> is a release tag rather than a branch.</summary>
        public bool PhaseTargetIsTag
        {
            get => _phaseTargetIsTag != 0;
            set => _phaseTargetIsTag = value ? 1 : 0;
        }

        public void Add(GitLogLevel level, string message)
        {
            lock (_log) _log.Add(new GitLogLine(level, message));
        }

        public List<GitLogLine> DrainLog()
        {
            lock (_log)
            {
                var lines = new List<GitLogLine>(_log);
                _log.Clear();
                return lines;
            }
        }
    }

    internal sealed class GitRemote
    {
        public string Name;
        public readonly List<string> Urls = new List<string>();
        public readonly List<string> FetchRefspecs = new List<string>();
    }

    internal sealed class ReleaseTag
    {
        public string Name;
        public Version Version;
        public string Commit;
    }

    internal enum BranchVerdict { Allowed, Unsupported, Detached, Failed }

    internal enum PrefixKind { Clone, PackageIsRepoRoot, Foreign }

    /// <summary>
    /// Track A of the local self-update: an official git clone is fast-forwarded to the official branch head, never
    /// pulled (no merge commits, no rebase, user pull config ignored), and only when the whole repository is clean.
    /// Every step is synchronous and Unity-free, so the service runs it on a worker thread (the single write, the
}

// Producer:Betsy
