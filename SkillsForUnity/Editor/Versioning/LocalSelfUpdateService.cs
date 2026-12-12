using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine.Networking;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// In-place self-update for local installs (file: or embedded), on one of two tracks that
    /// <see cref="LocalGitSync.Probe"/> picks on every run:
    /// Track A, an official git clone: on main or detached at an official release tag, move to the target release tag
    /// v{targetVersion} (staying on main via fast-forward or safe alignment across official main / Star History
    /// divergence); on beta, fast-forward to the official branch head. Reads, network and fetch run on a worker thread;
    /// the single write runs synchronously on the main thread inside LockReloadAssemblies, so no import or skill can
    /// interleave with git writing files.
    /// Track B, no repository or a clean copy inside another one: download the release archive of the target tag,
    /// extract the SkillsForUnity subtree, validate it, swap it in by same-volume renames with rollback, and keep the
    /// replaced version as a one-generation backup under Library/UnitySkills/selfupdate/previous.
    /// System.IO.Compression stays fully qualified (no using), same as the GZipStream usage in SkillsHttpServer.
    /// </summary>
    internal static partial class LocalSelfUpdateService
    {
        private const string DownloadUrlFormat =
            "https://codeload.github.com/Besty0728/Unity-Skills/zip/refs/tags/v{0}";
        private const string ExpectedPackageName = "com.besty.unity-skills";
        private const string SelfUpdateDirName = "selfupdate";
        private const string BackupDirName = "previous";
        private const string StaleBackupPrefix = BackupDirName + ".stale-";
        private const string DoneFileName = "selfupdate_done.json";
        private const string NeutralizedManifestName = "package.json.unityskills-old";
        private const int RenameAttempts = 5;

        private static string LibraryRoot =>
            Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..", "Library"));
        private static string UnitySkillsLibraryDir => Path.Combine(LibraryRoot, "UnitySkills");
        private static string WorkDir => Path.Combine(UnitySkillsLibraryDir, SelfUpdateDirName);
        private static string ZipPath => Path.Combine(WorkDir, "pkg.zip");
        // Staging dir itself is the new package root (contains package.json / Editor/ / unity-skills~/).
        private static string StagingDir => Path.Combine(WorkDir, "staging");
        // Survives CleanupWorkDir on purpose: the package folder this update replaced.
        private static string BackupDir => Path.Combine(WorkDir, BackupDirName);
        private static string BaseManifestPath => Path.Combine(WorkDir, "base_manifest.json");
        private static string DoneFilePath => Path.Combine(UnitySkillsLibraryDir, DoneFileName);

        private static UnityWebRequest _activeRequest;
        private static Action<LocalUpdateResult> _callback;
        private static string _targetVersion;
        private static string _targetDir;
        private static LocalUpdateProbe _probe;
        private static GitSyncContext _git;
        private static bool _isUpdate;
        private static bool _cancelled;
        private static volatile bool _cancelRequested;

        /// <summary>Test seam: called before every directory move of the swap; throw from it to simulate a failing rename.</summary>
        internal static Action<string, string> MoveDirectoryHookForTests;

        private static LocalUpdateResult _workerResult;
        private static volatile bool _workerDone;
        private static Action<LocalUpdateResult> _workerContinuation;
        private static bool _workerShowsProgress;
        private static double _workerStartedAt;

        internal static bool IsRunning { get; private set; }

        private static bool IsBusy =>
            IsRunning || PackageManagerHelper.HasPendingOperation ||
            EditorApplication.isCompiling || EditorApplication.isUpdating;

        /// <summary>
        /// Hooks the cancellation paths, and after a domain reload lets the fresh domain read the marker written by the
        /// pre-reload update, log one success line and remove it.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RegisterHooks()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            AssemblyReloadEvents.beforeAssemblyReload += CancelActiveRequest;
            EditorApplication.quitting += CancelActiveRequest;
            EditorApplication.delayCall += CheckDoneMarker;
        }

        private static void CheckDoneMarker()
        {
            try
            {
                if (!File.Exists(DoneFilePath)) return;

                JObject marker = null;
                try { marker = JObject.Parse(File.ReadAllText(DoneFilePath)); }
                catch { /* marker is best-effort; log even if it cannot be parsed */ }

                File.Delete(DoneFilePath);
                SkillsLogger.Log(DescribeDoneMarker(marker));
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Failed to read self-update marker: " + ex.Message);
            }
        }

        /// <summary>The one success line printed after the post-update reload. Pure for tests.</summary>
        internal static string DescribeDoneMarker(JObject marker)
        {
            var version = marker?.Value<string>("version");
            var versionSuffix = string.IsNullOrEmpty(version) ? string.Empty : ", " + version;
            if (marker?.Value<string>("mode") == "git")
            {
                var tag = marker.Value<string>("tag");
                var branch = marker.Value<string>("branch");
                var from = marker.Value<string>("from");
                var to = marker.Value<string>("to");
                string span;
                if (!string.IsNullOrEmpty(tag) && !string.IsNullOrEmpty(branch))
                    span = $"{branch} {from}..{tag}";
                else if (!string.IsNullOrEmpty(tag))
                    span = $"{from}..{tag}";
                else
                    span = $"{branch} {from}..{to}";
                var line = $"Self-update via local Git sync ({span}{versionSuffix}) completed successfully.";
                return marker.Value<bool?>("stashed") == true
                    ? line + " Previous working-tree changes were saved in git stash (unity-skills-selfupdate-backup)."
                    : line;
            }

            var archiveLine = string.IsNullOrEmpty(version)
                ? "Self-update completed successfully."
                : $"Self-update to {version} completed successfully.";
            var backup = marker?.Value<string>("backup");
            return string.IsNullOrEmpty(backup) ? archiveLine : archiveLine + " The previous version was kept at " + backup + ".";
        }

        // With Check / Start and the LocalUpdate* result types, the UI's whole surface: SelfUpdateFeedback formats
        // results through these instead of reaching into LocalGitSync (see SelfUpdateBoundaryTests).
        internal const int MaxListedEntries = LocalGitSync.MaxListedEntries;

        internal static string ShortSha(string sha) => LocalGitSync.ShortSha(sha);

        /// <summary>
        /// What an update would do, without writing anything: beta clones ask the official remote for their branch head;
        /// main, detached release-tag, and archive installs answer <see cref="LocalUpdateOutcome.ReleaseCheckRequired"/>
        /// and the caller compares against the latest stable release. The callback runs on the main thread.
        /// </summary>
        internal static void Check(Action<LocalUpdateResult> callback)
        {
            if (IsRunning)
            {
                callback?.Invoke(new LocalUpdateResult { Outcome = LocalUpdateOutcome.Busy });
                return;
            }
            if (!PackageManagerHelper.TryGetSelfPackageRoot(out var packageDir))
            {
                callback?.Invoke(new LocalUpdateResult { Outcome = LocalUpdateOutcome.PackageRootNotFound });
                return;
            }

            BeginRun(callback, packageDir, null, isUpdate: false);
            var ctx = _git;
            RunWorker(showProgress: false, work: () =>
            {
                ResolveGit(ctx);
                return LocalGitSync.CheckRemote(ctx, LocalGitSync.Probe(ctx));
            }, then: Finish);
        }

        /// <summary>
        /// Runs the update. Track A updates main and detached release-tag clones to v{targetVersion}, while beta clones
        /// ignore <paramref name="targetVersion"/> and fast-forward the official beta branch head. Track B downloads
        /// v{targetVersion}. The callback runs on the main thread exactly once.
        /// </summary>
        internal static void Start(string targetVersion, Action<LocalUpdateResult> callback)
        {
            if (IsBusy)
            {
                callback?.Invoke(new LocalUpdateResult { Outcome = LocalUpdateOutcome.Busy });
                return;
            }
            if (!PackageManagerHelper.TryGetSelfPackageRoot(out var packageDir))
            {
                callback?.Invoke(new LocalUpdateResult { Outcome = LocalUpdateOutcome.PackageRootNotFound });
                return;
            }

            BeginRun(callback, packageDir, targetVersion, isUpdate: true);
            var ctx = _git;
            // Re-probe instead of trusting an earlier check: the user may have switched branch or edited files since.
            RunWorker(showProgress: true, work: () =>
            {
                ResolveGit(ctx);
                return LocalGitSync.Prepare(ctx, LocalGitSync.Probe(ctx));
            }, then: OnPrepared);
        }

        private static void BeginRun(Action<LocalUpdateResult> callback, string packageDir, string targetVersion, bool isUpdate)
        {
            IsRunning = true;
            _callback = callback;
            _targetDir = packageDir;
            _targetVersion = targetVersion;
            _isUpdate = isUpdate;
            _cancelled = false;
            _cancelRequested = false;
            _probe = null;
            _git = new GitSyncContext
            {
                PackageDir = packageDir,
                OfficialUrl = LocalGitSync.OfficialUrlOverrideForTesting ?? LocalGitSync.OfficialRepoHttpsUrl,
                TargetVersion = targetVersion,
                CurrentVersion = SkillsLogger.Version,
                IsCancelled = () => _cancelRequested,
            };
        }

        // Worker thread: only process and file-system work, no Unity API.
        private static void ResolveGit(GitSyncContext ctx)
        {
            if (GitCliRunner.TryResolveGit(out var gitPath, out var version))
            {
                ctx.GitPath = gitPath;
                ctx.GitVersion = version;
                return;
            }
            ctx.GitVersion = version;
            if (version != null)
                ctx.Add(GitLogLevel.Warning, $"Self-update: the git at {gitPath} is {version}; {GitCliRunner.MinimumVersion} or newer is required.");
        }

        private static void OnPrepared(LocalUpdateResult prepared)
        {
            _probe = prepared.Probe;
            var track = prepared.Probe?.Track;
            if (prepared.Outcome == LocalUpdateOutcome.UpdateAvailable &&
                (track == LocalUpdateTrack.GitSync || track == LocalUpdateTrack.GitTag))
            {
                ApplyGitUpdate(prepared, stashFirst: false);
                return;
            }
            if (prepared.Outcome == LocalUpdateOutcome.WouldOverwriteLocalFiles && prepared.CanStashAndSync)
            {
                bool confirmed = prepared.IsLegacyArchiveClone
                    ? SelfUpdateFeedback.ConfirmLegacyCloneStashSync(prepared)
                    : SelfUpdateFeedback.ConfirmConflictStashSync(prepared);
                if (confirmed)
                {
                    ApplyGitUpdate(prepared, stashFirst: true);
                    return;
                }
                Finish(Outcome(LocalUpdateOutcome.Cancelled));
                return;
            }
            if (prepared.Outcome == LocalUpdateOutcome.ReleaseCheckRequired)
            {
                BeginArchiveUpdate();
                return;
            }
            Finish(prepared);
        }

        // ===== Worker plumbing =====

        private static void RunWorker(bool showProgress, Func<LocalUpdateResult> work, Action<LocalUpdateResult> then)
        {
            var ctx = _git;
            _workerDone = false;
            _workerResult = null;
            _workerContinuation = then;
            _workerShowsProgress = showProgress;
            _workerStartedAt = EditorApplication.timeSinceStartup;

            var thread = new Thread(() =>
            {
                LocalUpdateResult result;
                try { result = work(); }
                catch (Exception ex)
                {
                    ctx.Add(GitLogLevel.Error, "Self-update failed unexpectedly: " + ex);
                    result = new LocalUpdateResult { Outcome = LocalUpdateOutcome.GitCommandFailed };
                }
                _workerResult = result;
                _workerDone = true;
            })
            {
                IsBackground = true,
                Name = "UnitySkills-SelfUpdate",
            };
            EditorApplication.update += PumpWorker;
            thread.Start();
        }

        private static void PumpWorker()
        {
            if (_workerDone)
            {
                EditorApplication.update -= PumpWorker;
                if (_workerShowsProgress) EditorUtility.ClearProgressBar();
                var result = _workerResult;
                var then = _workerContinuation;
                _workerResult = null;
                _workerContinuation = null;
                FlushGitLog();
                if (_cancelRequested && result.Outcome != LocalUpdateOutcome.Updated)
                    result = new LocalUpdateResult { Outcome = LocalUpdateOutcome.Cancelled, Probe = result.Probe };
                then?.Invoke(result);
                return;
            }
            if (!_workerShowsProgress || _git == null) return;

            // The worker cannot report real progress, so the bar creeps toward 90% and stays cancelable.
            var elapsed = EditorApplication.timeSinceStartup - _workerStartedAt;
            var progress = (float)(0.9 * (1.0 - Math.Exp(-elapsed / 20.0)));
            var info = _git.Phase == GitSyncPhase.Fetching
                ? SkillsLocalization.Get(
                    _git.PhaseTargetIsTag ? "update_git_fetching_tag_fmt" : "update_git_fetching_fmt",
                    _git.PhaseTarget ?? string.Empty)
                : SkillsLocalization.Get("update_check_checking");
            if (EditorUtility.DisplayCancelableProgressBar(SkillsLocalization.Get("drawer_update_check_label"), info, progress))
                _cancelRequested = true;
        }

        private static void FlushGitLog()
        {
            if (_git == null) return;
            foreach (var line in _git.DrainLog())
            {
                switch (line.Level)
                {
                    case GitLogLevel.Error: SkillsLogger.LogError(line.Message); break;
                    case GitLogLevel.Warning: SkillsLogger.LogWarning(line.Message); break;
                    default: SkillsLogger.LogVerbose(line.Message); break;
                }
            }
        }

        // ===== Track A: the one write, on the main thread =====

        private static void ApplyGitUpdate(LocalUpdateResult prepared, bool stashFirst)
        {
            var oldDependencies = ReadDependencies(_targetDir);
            LocalUpdateResult result;

            // LockReloadAssemblies keeps Unity from compiling a half-written tree; being synchronous keeps imports and
            // REST skills from interleaving with the files git writes.
            EditorApplication.LockReloadAssemblies();
            try
            {
                var progressMessage = prepared.Probe.IsDetachedTag
                    ? SkillsLocalization.Get("update_git_switching_fmt", prepared.TargetLabel)
                    : prepared.Probe.IsBranchTag
                        ? SkillsLocalization.Get("update_git_updating_branch_tag_fmt", prepared.Probe.Branch, prepared.TargetLabel)
                        : SkillsLocalization.Get("update_git_merging_fmt", prepared.Probe.Branch);
                EditorUtility.DisplayProgressBar(SkillsLocalization.Get("drawer_update_check_label"), progressMessage, 1f);
                result = stashFirst ? LocalGitSync.StashAndApply(_git, prepared) : LocalGitSync.Apply(_git, prepared);
                FlushGitLog();
                if (result.Outcome == LocalUpdateOutcome.Updated)
                {
                    result.Version = ReadPackageVersion(_targetDir);
                    AfterPackageChanged(oldDependencies);
                }
            }
            catch (Exception ex)
            {
                FlushGitLog();
                SkillsLogger.LogError("Self-update via local Git sync failed: " + ex.Message);
                result = new LocalUpdateResult { Outcome = LocalUpdateOutcome.GitCommandFailed, Probe = prepared.Probe };
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                EditorApplication.UnlockReloadAssemblies();
            }

            if (!stashFirst &&
                result.Outcome == LocalUpdateOutcome.WouldOverwriteLocalFiles &&
                result.CanStashAndSync)
            {
                bool confirmed = result.IsLegacyArchiveClone
                    ? SelfUpdateFeedback.ConfirmLegacyCloneStashSync(result)
                    : SelfUpdateFeedback.ConfirmConflictStashSync(result);
                if (confirmed)
                {
                    ApplyGitUpdate(result, stashFirst: true);
                    return;
                }
                Finish(Outcome(LocalUpdateOutcome.Cancelled));
                return;
            }

            if (result.Outcome == LocalUpdateOutcome.Updated)
            {
                var marker = new JObject
                {
                    ["version"] = result.Version,
                    ["mode"] = "git",
                    ["to"] = LocalGitSync.ShortSha(result.ToSha),
                };
                if (prepared.Probe.IsDetachedTag)
                {
                    marker["from"] = prepared.Probe.HeadLabel;
                    marker["tag"] = prepared.TargetLabel;
                }
                else if (prepared.Probe.IsBranchTag)
                {
                    marker["from"] = LocalGitSync.ShortSha(result.FromSha);
                    marker["branch"] = prepared.Probe.Branch;
                    marker["tag"] = prepared.TargetLabel;
                }
                else
                {
                    marker["from"] = LocalGitSync.ShortSha(result.FromSha);
                    marker["branch"] = prepared.Probe.Branch;
                }
                if (stashFirst) marker["stashed"] = true;
                WriteDoneMarker(marker);
            }
            Finish(result);
        }
    }
}

// Producer:Betsy
