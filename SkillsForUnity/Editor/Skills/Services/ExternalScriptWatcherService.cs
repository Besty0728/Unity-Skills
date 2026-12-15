using System;
using System.Collections.Generic;
using System.Threading;
using UnityEditor;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>Detects external script-domain file changes without calling Unity from watcher threads or interrupting multi-file edits.</summary>
    [InitializeOnLoad]
    internal static partial class ExternalScriptWatcherService
    {
        private const int EventCapacity = 128;
        private const int SuppressedPathCapacity = 256;
        private const int WatchRetrySeconds = 10;
        private const int SuppressionSeconds = 10;
        private const string EnabledPref = "UnitySkills_ExternalScriptWatcherEnabled";
        private static readonly ExternalScriptWatcherState Tracker = new ExternalScriptWatcherState(EventCapacity);
        private static readonly Dictionary<string, SuppressedFile> SuppressedFiles = new Dictionary<string, SuppressedFile>(StringComparer.OrdinalIgnoreCase);
        private static readonly List<WatchRoot> Roots = new List<WatchRoot>();
        private static string _projectRoot;
        private static int _enabled;
        private static int _watcherFailed;
        private static int _quitting;

        static ExternalScriptWatcherService()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;
            _enabled = EditorPrefs.GetBool(EnabledPref, true) ? 1 : 0;
            if (_enabled != 0) ConfigureRoots();
            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload += StopWatchers;
            EditorApplication.quitting += OnQuitting;
        }

        /// <summary>Lock-free status used by health snapshots and HTTP-thread probes.</summary>
        public static bool PendingScriptChanges => Volatile.Read(ref _enabled) != 0 && Volatile.Read(ref _quitting) == 0 && Tracker.Pending;
        internal static long PendingSequence => Tracker.Sequence;
        internal static long LastDirtyUtcTicks => Tracker.LastDirtyUtcTicks;
        internal static bool Enabled => Volatile.Read(ref _enabled) != 0;

        internal static bool WatcherEnabled
        {
            get => Enabled;
            set
            {
                if (Enabled == value) return;
                EditorPrefs.SetBool(EnabledPref, value);
                Volatile.Write(ref _enabled, value ? 1 : 0);
                if (value) ConfigureRoots();
                else StopWatchers();
            }
        }

        /// <summary>Marks an explicit script import's final file versions so delayed watcher events are ignored.</summary>
        internal static void ConsumeExplicitChanges(IEnumerable<string> paths)
        {
            if (!Enabled || paths == null || string.IsNullOrWhiteSpace(_projectRoot)) return;
            long now = DateTime.UtcNow.Ticks;
            long expiry = now + TimeSpan.FromSeconds(SuppressionSeconds).Ticks;
            var expired = new List<string>();
            foreach (var entry in SuppressedFiles)
                if (entry.Value.ExpiresAtTicks < now) expired.Add(entry.Key);
            foreach (string key in expired) SuppressedFiles.Remove(key);
            foreach (string path in paths)
            {
                if (!TryCanonicalPath(path, out string canonical)) continue;
                if (!SuppressedFiles.ContainsKey(canonical) && SuppressedFiles.Count >= SuppressedPathCapacity) continue;
                if (!TryReadStamp(canonical, out var stamp)) continue;
                SuppressedFiles[canonical] = new SuppressedFile(stamp, expiry);
            }
        }

        /// <summary>Called after the main-thread refresh captured this sequence; later watcher events remain pending.</summary>
        internal static void ConsumeThrough(long sequence) => Tracker.ConsumeThrough(sequence);

        /// <summary>Drains leading suppressed explicit-import events on the main thread before preflight checks.</summary>
        internal static void FlushSuppressedEvents()
        {
            if (!Enabled || Volatile.Read(ref _quitting) != 0) return;
            ConsumeSuppressedEvents(DateTime.UtcNow.Ticks);
        }

        private static void Update()
        {
            if (!Enabled || Volatile.Read(ref _quitting) != 0) return;
            long now = DateTime.UtcNow.Ticks;
            if (Interlocked.Exchange(ref _watcherFailed, 0) != 0)
            {
                SkillsLogger.LogWarning("External script watcher reported an OS notification failure; pending script changes remain flagged and the watcher will retry.");
                foreach (var root in Roots)
                {
                    DisposeWatcher(root);
                    root.RetryAtTicks = now + TimeSpan.FromSeconds(WatchRetrySeconds).Ticks;
                    root.FailureLogged = true;
                }
            }
            foreach (var root in Roots)
                if (root.Watcher == null && now >= root.RetryAtTicks) TryCreateWatcher(root);

            ConsumeSuppressedEvents(now);
        }

        private static void ConsumeSuppressedEvents(long nowTicks)
        {
            long next = Tracker.ConsumedSequence + 1;
            long end = Tracker.Sequence;
            if (end - next >= EventCapacity) return;
            while (next <= end && Tracker.TryRead(next, out string path))
            {
                if (path == null || !TryCanonicalPath(path, out string canonical) || !SuppressedFiles.TryGetValue(canonical, out var suppression))
                    return;
                if (suppression.ExpiresAtTicks < nowTicks)
                {
                    SuppressedFiles.Remove(canonical);
                    return;
                }
                if (!TryReadStamp(canonical, out var current) || !suppression.Stamp.Equals(current))
                {
                    SuppressedFiles.Remove(canonical);
                    return;
                }
                Tracker.ConsumeThrough(next++);
            }
        }

        private static void StopWatchers()
        {
            foreach (var root in Roots) DisposeWatcher(root);
            Tracker.ConsumeThrough(Tracker.Sequence);
            SuppressedFiles.Clear();
        }

        private static void OnQuitting()
        {
            Volatile.Write(ref _quitting, 1);
            StopWatchers();
        }
    }
}

// Producer:Betsy
