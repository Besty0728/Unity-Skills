using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using UnityEditor;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace UnitySkills
{
    internal static partial class ExternalScriptWatcherService
    {
        private static void ConfigureRoots()
        {
            if (string.IsNullOrWhiteSpace(_projectRoot))
            {
                try { _projectRoot = Path.GetFullPath(Path.Combine(UnityEngine.Application.dataPath, "..")); }
                catch (Exception ex) { SkillsLogger.LogWarning($"External script watcher could not resolve the project root: {ex.GetType().Name}"); return; }
                AddRoot(Path.Combine(_projectRoot, "Assets"));
                AddRoot(Path.Combine(_projectRoot, "Packages"));
                AddLocalPackageRoots();
            }
            foreach (var root in Roots)
                if (root.Watcher == null) TryCreateWatcher(root);
        }

        private static void AddRoot(string path)
        {
            if (!Directory.Exists(path)) return;
            string fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalized = fullPath.Replace('\\', '/');
            if (normalized.IndexOf("/Library/PackageCache/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalized.EndsWith("/Library/PackageCache", StringComparison.OrdinalIgnoreCase)) return;
            foreach (var existing in Roots)
                if (string.Equals(existing.Path, fullPath, StringComparison.OrdinalIgnoreCase) || IsWithin(fullPath, existing.Path)) return;
            Roots.Add(new WatchRoot(fullPath));
        }

        private static void AddLocalPackageRoots()
        {
            PackageInfo[] packages;
            try { packages = PackageInfo.GetAllRegisteredPackages(); }
            catch (Exception ex) { SkillsLogger.LogVerbose($"Local package watcher roots unavailable ({ex.GetType().Name})."); return; }
            if (packages == null) return;
            foreach (var package in packages)
            {
                if (package == null || package.source != PackageSource.Local || string.IsNullOrWhiteSpace(package.resolvedPath)) continue;
                string path;
                try { path = Path.GetFullPath(package.resolvedPath); }
                catch (Exception) { continue; }
                if (!IsWithin(path, Path.Combine(_projectRoot, "Packages")) && !IsReadOnlyDirectory(path)) AddRoot(path);
            }
        }

        private static bool IsReadOnlyDirectory(string path)
        {
            try { return (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0; }
            catch (Exception) { return true; }
        }

        private static bool IsWithin(string path, string root)
        {
            string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static void TryCreateWatcher(WatchRoot root)
        {
            FileSystemWatcher watcher = null;
            try
            {
                watcher = new FileSystemWatcher(root.Path, "*")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024,
                };
                watcher.Changed += OnFileChanged;
                watcher.Created += OnFileChanged;
                watcher.Deleted += OnFileChanged;
                watcher.Renamed += OnFileRenamed;
                watcher.Error += OnWatcherError;
                watcher.EnableRaisingEvents = true;
                root.Watcher = watcher;
                root.RetryAtTicks = 0;
                root.FailureLogged = false;
            }
            catch (Exception ex)
            {
                if (watcher != null)
                {
                    try { watcher.Dispose(); }
                    catch (Exception) { }
                }
                root.Watcher = null;
                root.RetryAtTicks = DateTime.UtcNow.AddSeconds(WatchRetrySeconds).Ticks;
                LogWatcherFailure(root, ex);
            }
        }

        private static void OnFileChanged(object sender, FileSystemEventArgs args) =>
            RecordFileChange(args.FullPath, (sender as FileSystemWatcher)?.Path);

        private static void OnFileRenamed(object sender, RenamedEventArgs args)
        {
            string rootPath = (sender as FileSystemWatcher)?.Path;
            RecordFileChange(args.OldFullPath, rootPath);
            RecordFileChange(args.FullPath, rootPath);
        }

        // FileSystemWatcher callbacks only record immutable path data and atomics. They never call Unity APIs.
        private static void OnWatcherError(object sender, ErrorEventArgs args)
        {
            RecordUnknownChange();
            Interlocked.Exchange(ref _watcherFailed, 1);
        }

        private static void RecordFileChange(string path, string rootPath = null)
        {
            if (!ExternalScriptWatcherState.IsScriptDomainPath(path, rootPath)) return;
            string normalized;
            try { normalized = Path.GetFullPath(path).Replace('\\', '/'); }
            catch (Exception) { RecordUnknownChange(); return; }
            Tracker.Record(normalized, DateTime.UtcNow.Ticks);
        }

        private static void RecordUnknownChange() => Tracker.Record(null, DateTime.UtcNow.Ticks);

        private static bool TryCanonicalPath(string path, out string canonical)
        {
            canonical = null;
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                string full = Path.IsPathRooted(path) ? path : Path.Combine(_projectRoot, path);
                canonical = Path.GetFullPath(full).Replace('\\', '/');
                return true;
            }
            catch (Exception) { return false; }
        }

        private static bool TryReadStamp(string path, out FileStamp stamp)
        {
            stamp = default;
            try
            {
                if (!File.Exists(path)) { stamp = new FileStamp(false, 0, null); return true; }
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var sha = SHA256.Create())
                    stamp = new FileStamp(true, stream.Length, Convert.ToBase64String(sha.ComputeHash(stream)));
                return true;
            }
            catch (Exception) { return false; }
        }

        private static void LogWatcherFailure(WatchRoot root, Exception ex)
        {
            if (root.FailureLogged) return;
            root.FailureLogged = true;
            SkillsLogger.LogWarning($"External script watcher could not monitor '{root.Path}' ({ex.GetType().Name}); retrying.");
        }

        private static void DisposeWatcher(WatchRoot root)
        {
            var watcher = root.Watcher;
            root.Watcher = null;
            if (watcher == null) return;
            try { watcher.EnableRaisingEvents = false; }
            catch (Exception) { }
            try { watcher.Dispose(); }
            catch (Exception) { }
        }

        private sealed class WatchRoot
        {
            internal readonly string Path;
            internal FileSystemWatcher Watcher;
            internal long RetryAtTicks;
            internal bool FailureLogged;
            internal WatchRoot(string path) { Path = path; }
        }

        private sealed class SuppressedFile
        {
            internal readonly FileStamp Stamp;
            internal readonly long ExpiresAtTicks;
            internal SuppressedFile(FileStamp stamp, long expiresAtTicks) { Stamp = stamp; ExpiresAtTicks = expiresAtTicks; }
        }

        private struct FileStamp : IEquatable<FileStamp>
        {
            private readonly bool _exists;
            private readonly long _length;
            private readonly string _hash;
            internal FileStamp(bool exists, long length, string hash) { _exists = exists; _length = length; _hash = hash; }
            public bool Equals(FileStamp other) => _exists == other._exists && _length == other._length && string.Equals(_hash, other._hash, StringComparison.Ordinal);
        }
    }
}

// Producer:Betsy
