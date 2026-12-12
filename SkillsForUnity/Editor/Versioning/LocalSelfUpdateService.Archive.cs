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
    internal static partial class LocalSelfUpdateService
    {
        // ===== Track B: release archive =====

        private static void BeginArchiveUpdate()
        {
            // The check that produced the target version looked at a git clone; without a version there is no archive.
            if (string.IsNullOrEmpty(_targetVersion))
            {
                Finish(Outcome(LocalUpdateOutcome.RecheckRequired));
                return;
            }
            if (_probe.Track == LocalUpdateTrack.ArchiveUnverified && !SelfUpdateFeedback.ConfirmUnverifiedArchive(_probe))
            {
                Finish(Outcome(LocalUpdateOutcome.Cancelled));
                return;
            }

            CleanupWorkDir();
            try
            {
                Directory.CreateDirectory(WorkDir);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError("Failed to prepare self-update work dir: " + ex.Message);
                Finish(Outcome(LocalUpdateOutcome.DiskError));
                return;
            }

            BeginDownload();
        }

        private static void BeginDownload()
        {
            var url = string.Format(DownloadUrlFormat, _targetVersion);
            UnityWebRequest request = null;
            try
            {
                request = UnityWebRequest.Get(url);
                request.timeout = 300;
                request.downloadHandler = new DownloadHandlerFile(ZipPath);
                _activeRequest = request;

                var operation = request.SendWebRequest();
                operation.completed += _ => CompleteDownload(request);
                EditorApplication.update += TrackDownloadProgress;
            }
            catch (Exception ex)
            {
                if (ReferenceEquals(_activeRequest, request))
                    _activeRequest = null;
                request?.Dispose();
                SkillsLogger.LogError("Self-update download failed to start: " + ex.Message);
                Finish(Outcome(LocalUpdateOutcome.NetworkError));
            }
        }

        private static void TrackDownloadProgress()
        {
            var request = _activeRequest;
            if (request == null) return;

            var progress = request.downloadProgress;
            int percent = (int)(progress * 100f);
            bool cancel = EditorUtility.DisplayCancelableProgressBar(
                SkillsLocalization.Get("drawer_update_check_label"),
                SkillsLocalization.Get("update_check_downloading_fmt", percent + "%"),
                progress);
            if (cancel)
            {
                _cancelled = true;
                // Abort() makes the completed callback fire, which handles cleanup uniformly.
                request.Abort();
            }
        }

        private static void CompleteDownload(UnityWebRequest request)
        {
            if (!ReferenceEquals(_activeRequest, request))
                return;
            _activeRequest = null;
            EditorApplication.update -= TrackDownloadProgress;

            try
            {
                if (_cancelled)
                {
                    Finish(Outcome(LocalUpdateOutcome.Cancelled));
                    return;
                }

                if (request.result != UnityWebRequest.Result.Success)
                {
                    SkillsLogger.LogError("Self-update download failed: " + request.error);
                    Finish(Outcome(LocalUpdateOutcome.NetworkError));
                    return;
                }

                ExtractValidateAndSwap();
            }
            finally
            {
                request.Dispose();
            }
        }

        /// <summary>
        /// Synchronous disk stage after the download finished: extract the SkillsForUnity subtree, validate the staging
        /// dir, look at the live folder once more, swap, and trigger recompilation. Every failure maps to an outcome;
        /// nothing escapes to the caller.
        /// </summary>
        private static void ExtractValidateAndSwap()
        {
            try
            {
                Directory.CreateDirectory(StagingDir);
                ExtractPackageSubtree(ZipPath, StagingDir);
            }
            catch (InvalidDataException)
            {
                Finish(Outcome(LocalUpdateOutcome.InvalidPackage));
                return;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError("Self-update extraction failed: " + ex.Message);
                Finish(Outcome(LocalUpdateOutcome.DiskError));
                return;
            }

            if (!ValidateStagedPackage(StagingDir, _targetVersion))
            {
                Finish(Outcome(LocalUpdateOutcome.InvalidPackage));
                return;
            }

            // The download took a while; the folder may have become a link or a repository, or picked up edits.
            var guard = LocalGitSync.CheckArchiveGuards(_targetDir);
            if (guard != null)
            {
                Finish(Outcome(guard.Value));
                return;
            }
            var officialNextHashes = CollectFileHashes(StagingDir);
            var baseManifest = ReadBaseManifest(_targetDir, BaseManifestPath);
            ArchiveMigrationPlan migration = null;

            if (baseManifest != null)
            {
                migration = PlanArchiveMigration(_targetDir, baseManifest, officialNextHashes);
                if (migration.Conflicts.Count > 0 &&
                    !SelfUpdateFeedback.ConfirmArchiveConflictOverwrite(_targetDir, migration.Conflicts, migration.Conflicts.Count))
                {
                    Finish(Outcome(LocalUpdateOutcome.Cancelled));
                    return;
                }
            }
            else if (_probe.Track == LocalUpdateTrack.ArchiveInRepository)
            {
                var verdict = LocalGitSync.CheckVendoredSubtree(_git, out var entries, out var count);
                FlushGitLog();
                if (verdict == LocalUpdateOutcome.VendoredSubtreeModified)
                {
                    if (!SelfUpdateFeedback.ConfirmVendoredOverwrite(_targetDir, entries, count))
                    {
                        Finish(Outcome(LocalUpdateOutcome.Cancelled));
                        return;
                    }
                }
                else if (verdict != null)
                {
                    _probe.Entries = entries;
                    _probe.EntryCount = count;
                    var refused = Outcome(verdict.Value);
                    refused.Entries = entries;
                    refused.EntryCount = count;
                    Finish(refused);
                    return;
                }
            }

            if (migration != null && migration.PreservedFiles.Count > 0)
            {
                try
                {
                    ApplyPreservedFiles(_targetDir, StagingDir, migration.PreservedFiles);
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogError("Self-update custom-file migration failed: " + ex.Message);
                    Finish(Outcome(LocalUpdateOutcome.DiskError));
                    return;
                }
            }

            var oldDependencies = ReadDependencies(_targetDir);
            SwapReport report;
            // LockReloadAssemblies keeps Unity from compiling the half-swapped directory tree.
            EditorApplication.LockReloadAssemblies();
            try
            {
                try
                {
                    report = SwapDirectories(_targetDir, StagingDir, BackupDir);
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogError("Self-update directory swap failed: " + ex.Message);
                    Finish(Outcome(LocalUpdateOutcome.DiskError));
                    return;
                }
                foreach (var warning in report.Warnings)
                    SkillsLogger.LogWarning(warning);
                WriteBaseManifest(_targetDir, _targetVersion, officialNextHashes, BaseManifestPath);
                AfterPackageChanged(oldDependencies);
            }
            finally
            {
                EditorApplication.UnlockReloadAssemblies();
            }

            WriteDoneMarker(new JObject { ["version"] = _targetVersion, ["backup"] = report.BackupPath });
            var updated = Outcome(LocalUpdateOutcome.Updated);
            updated.Version = _targetVersion;
            updated.BackupPath = report.BackupPath;
            Finish(updated);
        }

        /// <summary>
        /// After either track changed the package on disk. Failures here only lose the automatic refresh (the files are
        /// already in place), so they are warnings. Package Manager only re-resolves when package.json dependencies moved.
        /// </summary>
        private static void AfterPackageChanged(JToken oldDependencies)
        {
            try { AssetDatabase.Refresh(); }
            catch (Exception ex) { SkillsLogger.LogWarning("Self-update: asset refresh failed: " + ex.Message); }
            try { CompilationPipeline.RequestScriptCompilation(); }
            catch { /* editor may refuse during certain lifecycle moments */ }

            if (JToken.DeepEquals(oldDependencies, ReadDependencies(_targetDir))) return;
            try { UnityEditor.PackageManager.Client.Resolve(); }
            catch (Exception ex) { SkillsLogger.LogWarning("Self-update: Package Manager resolve failed: " + ex.Message); }
        }

        private static JToken ReadDependencies(string packageDir)
        {
            try { return JObject.Parse(File.ReadAllText(Path.Combine(packageDir, "package.json")))["dependencies"]; }
            catch { return null; }
        }

        private static string ReadPackageVersion(string packageDir)
        {
            try { return JObject.Parse(File.ReadAllText(Path.Combine(packageDir, "package.json"))).Value<string>("version"); }
            catch { return null; }
        }

        /// <summary>
        /// Maps a repo-archive entry to the path of the file inside the package root. The archive
        /// always has a single top-level directory ({repo}-{tag}/); only entries below its
        /// SkillsForUnity/ subtree belong to the package, everything else is skipped. Pure
        /// function so the mapping is testable without a real archive.
        /// </summary>
        internal static bool TryMapArchiveEntry(string entryName, out string relativePath)
        {
            relativePath = null;
            if (string.IsNullOrEmpty(entryName)) return false;

            var normalized = entryName.Replace('\\', '/').TrimStart('/');
            var firstSlash = normalized.IndexOf('/');
            if (firstSlash < 0 || firstSlash == normalized.Length - 1) return false;

            var remainder = normalized.Substring(firstSlash + 1);
            const string prefix = "SkillsForUnity/";
            if (!remainder.StartsWith(prefix, StringComparison.Ordinal)) return false;

            relativePath = remainder.Substring(prefix.Length);
            if (relativePath.Length == 0) return false;

            // Zip Slip guard: no ".." segment may escape the package root.
            foreach (var segment in relativePath.Split('/'))
            {
                if (segment == "..")
                {
                    relativePath = null;
                    return false;
                }
            }
            return true;
        }

        // internal for tests: the real-archive extraction is exercised end-to-end against a temp dir.
        internal static void ExtractPackageSubtree(string zipPath, string stagingDir)
        {
            using (var fs = new FileStream(zipPath, FileMode.Open, FileAccess.Read))
            using (var archive = new System.IO.Compression.ZipArchive(
                fs, System.IO.Compression.ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    if (!TryMapArchiveEntry(entry.FullName, out var relPath)) continue;
                    // Directory entries carry no content; their files create the dirs on demand.
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal) ||
                        entry.FullName.EndsWith("\\", StringComparison.Ordinal)) continue;

                    // Zip Slip guard: no ".." segment may escape the staging dir.
                    foreach (var segment in relPath.Split('/'))
                    {
                        if (segment == "..")
                            throw new InvalidDataException("Unsafe path in archive: " + entry.FullName);
                    }

                    var destPath = Path.Combine(
                        stagingDir, relPath.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(destPath));

                    using (var input = entry.Open())
                    using (var output = new FileStream(destPath, FileMode.Create, FileAccess.Write))
                    {
                        input.CopyTo(output);
                    }
                }
            }
        }

        /// <summary>
        /// Validates the staging dir before it replaces the live package: package.json must name
        /// this package and match the requested version, and Editor/ plus unity-skills~/ must
        /// exist (a repo archive without them is not a usable package).
        /// </summary>
        internal static bool ValidateStagedPackage(string stagingDir, string expectedVersion)
        {
            try
            {
                var packageJsonPath = Path.Combine(stagingDir, "package.json");
                if (!File.Exists(packageJsonPath)) return false;

                var json = JObject.Parse(File.ReadAllText(packageJsonPath));
                if (!string.Equals(json.Value<string>("name"), ExpectedPackageName, StringComparison.Ordinal))
                    return false;
                if (!string.Equals(json.Value<string>("version"), expectedVersion, StringComparison.Ordinal))
                    return false;

                return Directory.Exists(Path.Combine(stagingDir, "Editor")) &&
                       Directory.Exists(Path.Combine(stagingDir, "unity-skills~"));
            }
            catch
            {
                return false;
            }
        }
    }
}

// Producer:Betsy
