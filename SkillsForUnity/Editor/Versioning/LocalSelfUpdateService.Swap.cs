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
        internal sealed class SwapReport
        {
            /// <summary>Where the replaced package now lives; null only if it could not be kept anywhere.</summary>
            public string BackupPath;
            public readonly List<string> Warnings = new List<string>();
        }

        /// <summary>
        /// Replaces <paramref name="targetDir"/> with <paramref name="stagingDir"/> so that at every moment either the old
        /// or the new package is complete at the target path. The new tree first moves next to the target (same volume),
        /// then two renames swap them; a failed second rename renames the original back. Nothing is ever copied over or
        /// deleted out of the live folder, and leftovers of earlier runs are never touched. Throws only while the target
        /// is still (or again) the original. Afterwards the replaced tree becomes the one-generation backup at
        /// <paramref name="backupDir"/>; that part never throws and never deletes the only copy of anything.
        /// </summary>
        internal static SwapReport SwapDirectories(string targetDir, string stagingDir, string backupDir)
        {
            var target = Path.GetFullPath(targetDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var parent = Path.GetDirectoryName(target);
            var token = Guid.NewGuid().ToString("N").Substring(0, 8);
            var sibling = Path.Combine(parent, ".unityskills-new-" + token);
            var old = Path.Combine(parent, ".unityskills-old-" + token);

            try
            {
                MoveOrCopy(stagingDir, sibling);
            }
            catch
            {
                TryDeleteDirectory(sibling);
                throw;
            }

            try
            {
                RenameWithRetry(target, old);
            }
            catch
            {
                TryDeleteDirectory(sibling);
                throw;
            }

            try
            {
                RenameWithRetry(sibling, target);
            }
            catch (Exception swapError)
            {
                try
                {
                    RenameWithRetry(old, target);
                }
                catch (Exception rollbackError)
                {
                    throw new IOException(
                        $"could not move the new package into {target} ({swapError.Message}) nor move the original back " +
                        $"({rollbackError.Message}). The original package is intact at {old}: rename {old} back to {target}.",
                        swapError);
                }
                TryDeleteDirectory(sibling);
                throw;
            }

            var report = new SwapReport();
            report.BackupPath = KeepPreviousVersion(old, backupDir, token, report.Warnings);
            return report;
        }

        private static string KeepPreviousVersion(string old, string backupDir, string token, List<string> warnings)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(backupDir));
                if (Directory.Exists(backupDir))
                {
                    // One generation only; the rename is instant and frees the name even if deleting then stalls.
                    var stale = Path.Combine(Path.GetDirectoryName(backupDir), StaleBackupPrefix + token);
                    MoveDirectory(backupDir, stale);
                    TryDeleteDirectory(stale);
                }

                try
                {
                    MoveDirectory(old, backupDir);
                    return backupDir;
                }
                catch (IOException)
                {
                    // Another volume (a file: package outside the project). Copy, and let the original go only once the
                    // copy is complete.
                    try { CopyDirectory(old, backupDir); }
                    catch { TryDeleteDirectory(backupDir); throw; }
                }

                if (!TryDeleteDirectory(old))
                {
                    NeutralizeManifest(old, warnings);
                    warnings.Add($"Self-update kept the previous version at {backupDir} but could not remove {old}; delete it once the editor is idle.");
                }
                return backupDir;
            }
            catch (Exception ex)
            {
                // Still on disk next to the package; never delete the only copy of the previous version.
                NeutralizeManifest(old, warnings);
                warnings.Add($"Self-update could not move the previous version to {backupDir} ({ex.Message}); it stays at {old}.");
                return old;
            }
        }

        /// <summary>
        /// A leftover folder next to an embedded package would still read as a second copy of this package to the
        /// Package Manager; renaming its manifest takes it out of resolution without deleting anything.
        /// </summary>
        private static void NeutralizeManifest(string dir, List<string> warnings)
        {
            var manifest = Path.Combine(dir, "package.json");
            try
            {
                if (File.Exists(manifest)) File.Move(manifest, Path.Combine(dir, NeutralizedManifestName));
            }
            catch (Exception ex)
            {
                warnings.Add($"Self-update could not rename {manifest} ({ex.Message}); remove the folder {dir} by hand.");
            }
        }

        private static void MoveOrCopy(string from, string to)
        {
            try
            {
                MoveDirectory(from, to);
            }
            catch (IOException)
            {
                // Library/ may sit on another volume than a file: package; the swap itself stays on one volume.
                CopyDirectory(from, to);
            }
        }

        /// <summary>
        /// Directory.Move with backoff (100/200/400/800 ms) for the transient locks antivirus and indexers take on
        /// Windows. Never falls back to copy + delete: that is how a live package used to end up half deleted.
        /// </summary>
        private static void RenameWithRetry(string from, string to)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    MoveDirectory(from, to);
                    return;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < RenameAttempts)
                {
                    Thread.Sleep(100 << (attempt - 1));
                }
            }
        }

        private static void MoveDirectory(string from, string to)
        {
            MoveDirectoryHookForTests?.Invoke(from, to);
            Directory.Move(from, to);
        }

        private static void CopyDirectory(string sourceDir, string destDir)
        {
            var source = Path.GetFullPath(sourceDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(destDir);
            foreach (var dir in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(destDir, dir.Substring(source.Length + 1)));
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(destDir, file.Substring(source.Length + 1)), overwrite: true);
        }

        private static bool TryDeleteDirectory(string dir)
        {
            try
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }

        internal sealed class ArchiveMigrationPlan
        {
            public readonly List<string> PreservedFiles = new List<string>();
            public readonly List<string> Conflicts = new List<string>();
        }

        internal static Dictionary<string, string> CollectFileHashes(string rootDir)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(rootDir) || !Directory.Exists(rootDir)) return result;

            var root = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (var full in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                var rel = full.Substring(root.Length + 1).Replace('\\', '/');
                if (IsIgnoredBaselineEntry(rel)) continue;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(full))
                    result[rel] = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
            }
            return result;
        }

        private static bool IsIgnoredBaselineEntry(string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return true;
            var parts = relativePath.Split('/');
            foreach (var part in parts)
            {
                if (string.Equals(part, "__pycache__", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(part, ".DS_Store", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return relativePath.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase);
        }

        internal static ArchiveMigrationPlan PlanArchiveMigration(
            string currentDir,
            IReadOnlyDictionary<string, string> baseManifest,
            IReadOnlyDictionary<string, string> nextOfficialManifest)
        {
            var plan = new ArchiveMigrationPlan();
            if (baseManifest == null || nextOfficialManifest == null) return plan;

            var currentHashes = CollectFileHashes(currentDir);
            foreach (var pair in currentHashes.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var rel = pair.Key;
                var curHash = pair.Value;
                if (!baseManifest.TryGetValue(rel, out var baseHash))
                {
                    if (!nextOfficialManifest.TryGetValue(rel, out var nextHash))
                        plan.PreservedFiles.Add(rel);
                    else if (!string.Equals(nextHash, curHash, StringComparison.OrdinalIgnoreCase))
                        plan.Conflicts.Add(rel);
                    continue;
                }

                if (string.Equals(curHash, baseHash, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (nextOfficialManifest.TryGetValue(rel, out var updatedHash) &&
                    string.Equals(updatedHash, baseHash, StringComparison.OrdinalIgnoreCase))
                {
                    plan.PreservedFiles.Add(rel);
                }
                else
                {
                    plan.Conflicts.Add(rel);
                }
            }
            return plan;
        }

        internal static void ApplyPreservedFiles(string currentDir, string stagingDir, IEnumerable<string> preservedFiles)
        {
            foreach (var rel in preservedFiles)
            {
                var src = Path.Combine(currentDir, rel.Replace('/', Path.DirectorySeparatorChar));
                var dst = Path.Combine(stagingDir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(src)) continue;
                var dstDir = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(dstDir)) Directory.CreateDirectory(dstDir);
                File.Copy(src, dst, overwrite: true);
            }
        }

        internal static void WriteBaseManifest(string packageDir, string version, IReadOnlyDictionary<string, string> files, string manifestPath)
        {
            try
            {
                var dir = Path.GetDirectoryName(manifestPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var filesObj = new JObject();
                foreach (var pair in files.OrderBy(p => p.Key, StringComparer.Ordinal))
                    filesObj[pair.Key] = pair.Value;

                var payload = new JObject
                {
                    ["packageDir"] = Path.GetFullPath(packageDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    ["version"] = version ?? string.Empty,
                    ["files"] = filesObj,
                };
                File.WriteAllText(manifestPath, payload.ToString(Newtonsoft.Json.Formatting.None));
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Failed to write archive self-update baseline manifest: " + ex.Message);
            }
        }

        internal static Dictionary<string, string> ReadBaseManifest(string packageDir, string manifestPath)
        {
            try
            {
                if (!File.Exists(manifestPath)) return null;
                var json = JObject.Parse(File.ReadAllText(manifestPath));
                var savedDir = json.Value<string>("packageDir");
                var filesObj = json["files"] as JObject;
                if (string.IsNullOrEmpty(savedDir) || filesObj == null) return null;

                var currentDir = Path.GetFullPath(packageDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var comparison = GitCliRunner.IsWindows || GitCliRunner.IsMac
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;
                if (!string.Equals(savedDir, currentDir, comparison)) return null;

                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var prop in filesObj.Properties())
                    dict[prop.Name] = prop.Value?.ToString() ?? string.Empty;
                return dict;
            }
            catch
            {
                return null;
            }
        }

        private static void WriteDoneMarker(JObject marker)
        {
            try
            {
                marker["utc"] = DateTime.UtcNow.ToString("o");
                File.WriteAllText(DoneFilePath, marker.ToString(Newtonsoft.Json.Formatting.None));
            }
            catch (Exception ex)
            {
                // The update already succeeded; a missing marker only loses the success log line.
                SkillsLogger.LogWarning("Failed to write self-update marker: " + ex.Message);
            }
        }

        private static LocalUpdateResult Outcome(LocalUpdateOutcome outcome) =>
            new LocalUpdateResult { Outcome = outcome, Probe = _probe };

        private static void Finish(LocalUpdateResult result)
        {
            var isUpdate = _isUpdate;
            var probe = result.Probe ?? _probe;
            IsRunning = false;
            _activeRequest = null;
            _targetVersion = null;
            _targetDir = null;
            _probe = null;
            EditorApplication.update -= TrackDownloadProgress;
            EditorApplication.update -= PumpWorker;
            EditorUtility.ClearProgressBar();
            if (isUpdate) CleanupWorkDir();
            FlushGitLog();
            _git = null;

            if (result.Probe == null) result.Probe = probe;
            if (isUpdate && LocalGitSync.IsRefusal(result.Outcome))
            {
                var count = result.EntryCount > 0 ? result.EntryCount : probe?.EntryCount ?? 0;
                SkillsLogger.LogWarning($"Self-update refused: {result.Outcome}" +
                    (count > 0 ? $" ({count} entries)" : string.Empty) +
                    $" in {probe?.RepoRoot ?? probe?.MarkerRoot ?? probe?.PackageDir}");
            }

            // UnityWebRequest.completed and EditorApplication.update both run on the main thread; no delayCall needed.
            var callback = _callback;
            _callback = null;
            callback?.Invoke(result);
        }

        /// <summary>Removes the download and staging leftovers; the one-generation backup stays.</summary>
        private static void CleanupWorkDir()
        {
            try
            {
                if (File.Exists(ZipPath)) File.Delete(ZipPath);
                if (Directory.Exists(StagingDir)) Directory.Delete(StagingDir, recursive: true);
                if (Directory.Exists(WorkDir))
                {
                    foreach (var stale in Directory.GetDirectories(WorkDir, StaleBackupPrefix + "*"))
                        Directory.Delete(stale, recursive: true);
                }
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Failed to clean self-update work dir: " + ex.Message);
            }
        }

        private static void CancelActiveRequest()
        {
            _cancelRequested = true;
            GitCliRunner.KillActive();
            var request = _activeRequest;
            _activeRequest = null;
            EditorApplication.update -= TrackDownloadProgress;
            if (!IsRunning) return;

            if (request != null)
            {
                _cancelled = true;
                try { request.Abort(); }
                catch { }
                request.Dispose();
            }

            // Domain is unloading or quitting; the callback only matters for the live UI case.
            Finish(Outcome(LocalUpdateOutcome.Cancelled));
        }
    }
}

// Producer:Betsy
