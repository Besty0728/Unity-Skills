using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Immutable snapshot of background keep-alive state for lock-free HTTP /health reads.
    /// </summary>
    internal sealed class BackgroundKeepAliveSnapshot
    {
        public bool Enabled { get; }
        public bool OsProtectionActive { get; }
        public string OsBackend { get; } // "macos_app_nap" | "windows_ecoqos" | "none"
        public int ActiveScopes { get; }
        public bool EditorFocused { get; }
        public bool RunInBackground { get; }

        public BackgroundKeepAliveSnapshot(
            bool enabled,
            bool osProtectionActive,
            string osBackend,
            int activeScopes,
            bool editorFocused,
            bool runInBackground)
        {
            Enabled = enabled;
            OsProtectionActive = osProtectionActive;
            OsBackend = osBackend ?? "none";
            ActiveScopes = activeScopes;
            EditorFocused = editorFocused;
            RunInBackground = runInBackground;
        }
    }

    /// <summary>
    /// Keeps the Unity Editor responsive while unfocused during REST server idle and active async job scopes.
    /// Manages OS-level throttling exemptions (macOS App Nap / Windows EcoQoS &amp; sleep prevention),
    /// reference-counted <see cref="Application.runInBackground"/> overrides, and main-thread player loop pulses.
    /// </summary>
    [InitializeOnLoad]
    internal static partial class EditorBackgroundKeepAlive
    {
        public const string PrefEnabled = "UnitySkills_BackgroundKeepAlive";
        private const string SessionKeySavedRunInBackground = "UnitySkills_BgSavedRunInBackground";
        private const string SessionKeyHasSavedRunInBackground = "UnitySkills_BgHasSavedRunInBackground";

        private static readonly object ScopeLock = new object();
        private static int _mainThreadId;
        private static SynchronizationContext _mainThreadSyncContext;
        private static Action _signalTick;

        private static volatile bool _enabled = true;
        private static volatile bool _enabledInitialized;
        private static volatile bool _serverRunning;
        private static volatile bool _osProtectionActive;
        private static volatile bool _editorFocused = true;
        private static volatile bool _cachedRunInBackground;
        private static volatile bool _syncPending;
        private static volatile BackgroundKeepAliveSnapshot _cachedSnapshot;

        private static int _activeScopeCount;
        private static int _scopeGeneration;
        private static bool _hasSavedRunInBackground;
        private static bool _savedRunInBackground;

        // Test seams (avoid touching real OS / Application.runInBackground in pure unit tests):
        internal static Func<bool> GetRunInBackgroundForTests;
        internal static Action<bool> SetRunInBackgroundForTests;
        internal static Func<bool> EditorMinimizedForTests;
        internal static bool SuppressOsCallsForTests;

        public static event Action OnChanged;

        static EditorBackgroundKeepAlive()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            _mainThreadSyncContext = SynchronizationContext.Current;
            _signalTick = ResolveSignalTick();
            InitializeNativeWindowThread();

            try
            {
                _enabled = EditorPrefs.GetBool(PrefEnabled, true);
                _enabledInitialized = true;
            }
            catch
            {
                _enabled = true;
                _enabledInitialized = true;
            }

            // Restore Application.runInBackground if a previous domain reloaded while an execution scope was active.
            try
            {
                if (SessionState.GetBool(SessionKeyHasSavedRunInBackground, false))
                {
                    bool saved = SessionState.GetBool(SessionKeySavedRunInBackground, false);
                    Application.runInBackground = saved;
                    SessionState.SetBool(SessionKeyHasSavedRunInBackground, false);
                    SessionState.SetBool(SessionKeySavedRunInBackground, false);
                }
            }
            catch { }

            try { _editorFocused = EditorApplication.isFocused; } catch { _editorFocused = true; }
            try { _cachedRunInBackground = Application.runInBackground; } catch { _cachedRunInBackground = false; }

            EditorApplication.update += OnEditorUpdate;
            EditorApplication.focusChanged += OnEditorFocusChanged;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            EditorApplication.quitting += OnEditorQuitting;
        }

        private static bool IsMainThread => Thread.CurrentThread.ManagedThreadId == _mainThreadId;

        public static bool Enabled
        {
            get
            {
                if (!_enabledInitialized && IsMainThread)
                {
                    try { _enabled = EditorPrefs.GetBool(PrefEnabled, true); }
                    catch { _enabled = true; }
                    _enabledInitialized = true;
                }
                return _enabled;
            }
            set
            {
                bool wasEnabled = Enabled;
                _enabled = value;
                _enabledInitialized = true;
                if (!SuppressOsCallsForTests && IsMainThread)
                {
                    try { EditorPrefs.SetBool(PrefEnabled, value); } catch { }
                }

                if (CanRunStateSyncOnCurrentThread())
                {
                    SyncAllState();
                }
                else
                {
                    _syncPending = true;
                    PostMainThreadSync();
                }

                if (wasEnabled != value && IsMainThread)
                    RaiseOnChanged();
            }
        }

        public static int ActiveScopeCount => Volatile.Read(ref _activeScopeCount);

        public static bool IsActiveScope => ActiveScopeCount > 0;

        public static bool OsProtectionActive => _osProtectionActive;

        public static string OsBackend
        {
            get
            {
#if UNITY_EDITOR_OSX
                return "macos_app_nap";
#elif UNITY_EDITOR_WIN
                return "windows_ecoqos";
#else
                return "none";
#endif
            }
        }

        public static bool IsEditorFocused
        {
            get
            {
                if (IsMainThread && !SuppressOsCallsForTests)
                {
                    try { _editorFocused = EditorApplication.isFocused; }
                    catch { }
                }
                return _editorFocused;
            }
        }

        public static bool EditorMinimized
        {
            get
            {
                if (EditorMinimizedForTests != null)
                {
                    try { return EditorMinimizedForTests(); }
                    catch { return false; }
                }
                if (SuppressOsCallsForTests)
                    return false;
                try { return QueryEditorMinimized(allowWindowDiscovery: false); }
                catch { return false; }
            }
        }

        public static IDisposable AcquireExecutionScope(string reason)
        {
            int newCount;
            int generation;
            lock (ScopeLock)
            {
                newCount = ++_activeScopeCount;
                generation = _scopeGeneration;
            }

            if (CanRunStateSyncOnCurrentThread())
            {
                SyncAllState();
                if (newCount == 1 && IsMainThread)
                    RaiseOnChanged();
            }
            else
            {
                _syncPending = true;
                PostMainThreadSync();
            }

            return new ExecutionScopeToken(generation);
        }

        public static void SetServerRunning(bool running)
        {
            bool changed = _serverRunning != running;
            _serverRunning = running;

            if (CanRunStateSyncOnCurrentThread())
            {
                SyncAllState();
                if (changed && IsMainThread)
                    RaiseOnChanged();
            }
            else
            {
                _syncPending = true;
                PostMainThreadSync();
            }
        }

        public static void PulseMainThread()
        {
            if (SuppressOsCallsForTests || !IsMainThread)
                return;

            try { EditorApplication.QueuePlayerLoopUpdate(); } catch { }
            try { _signalTick?.Invoke(); } catch { }
        }

        internal static BackgroundKeepAliveSnapshot GetSnapshot()
        {
            bool isMainThread = IsMainThread;
            bool enabled = Enabled;
            bool osProtection = OsProtectionActive;
            string osBackend = OsBackend;
            int activeScopes = ActiveScopeCount;
            bool focused = IsEditorFocused;
            bool runInBg = _cachedRunInBackground;
            if (isMainThread)
                runInBg = ReadRunInBackground();
            else if (GetRunInBackgroundForTests != null)
                runInBg = GetRunInBackgroundForTests();

            var cached = _cachedSnapshot;
            if (cached != null &&
                cached.Enabled == enabled &&
                cached.OsProtectionActive == osProtection &&
                string.Equals(cached.OsBackend, osBackend, StringComparison.Ordinal) &&
                cached.ActiveScopes == activeScopes &&
                cached.EditorFocused == focused &&
                cached.RunInBackground == runInBg)
            {
                return cached;
            }

            var next = new BackgroundKeepAliveSnapshot(
                enabled,
                osProtection,
                osBackend,
                activeScopes,
                focused,
                runInBg);
            // Only the Unity main thread publishes _cachedSnapshot so a background reader can never
            // overwrite a newer main-thread snapshot with a stale fallback observation.
            if (isMainThread)
                _cachedSnapshot = next;
            return next;
        }

        internal static void ResetForTests()
        {
            lock (ScopeLock)
            {
                _scopeGeneration++;
                _activeScopeCount = 0;
                _serverRunning = false;
                _syncPending = false;
                _cachedSnapshot = null;
                RestoreRunInBackgroundLocked(clearSessionState: !SuppressOsCallsForTests);
                ReleaseOsProtectionLocked();
            }

            GetRunInBackgroundForTests = null;
            SetRunInBackgroundForTests = null;
            EditorMinimizedForTests = null;
            SuppressOsCallsForTests = false;

            if (IsMainThread)
            {
                _mainThreadId = Thread.CurrentThread.ManagedThreadId;
                try { _enabled = EditorPrefs.GetBool(PrefEnabled, true); }
                catch { _enabled = true; }
                _enabledInitialized = true;
                try { _editorFocused = EditorApplication.isFocused; } catch { _editorFocused = true; }
                try { _cachedRunInBackground = Application.runInBackground; } catch { _cachedRunInBackground = false; }
            }
            else
            {
                _enabled = true;
                _enabledInitialized = true;
            }
        }

        private static bool CanReadRunInBackgroundOnCurrentThread() =>
            GetRunInBackgroundForTests != null || IsMainThread;

        private static bool CanRunStateSyncOnCurrentThread() =>
            IsMainThread || (SuppressOsCallsForTests && GetRunInBackgroundForTests != null && SetRunInBackgroundForTests != null);

        private static bool ReadRunInBackground()
        {
            bool val = GetRunInBackgroundForTests != null
                ? GetRunInBackgroundForTests()
                : Application.runInBackground;
            _cachedRunInBackground = val;
            return val;
        }

        private static void WriteRunInBackground(bool value)
        {
            if (SetRunInBackgroundForTests != null)
                SetRunInBackgroundForTests(value);
            else
                Application.runInBackground = value;
            _cachedRunInBackground = value;
        }

        private static void PostMainThreadSync()
        {
            var ctx = _mainThreadSyncContext;
            if (ctx == null) return;
            try
            {
                ctx.Post(_ =>
                {
                    if (!IsMainThread) return;
                    bool hadPending = _syncPending;
                    _syncPending = false;
                    SyncAllState();
                    if (hadPending)
                        RaiseOnChanged();
                }, null);
            }
            catch { }
        }

        private static void OnEditorUpdate()
        {
            RefreshNativeWindowHandle();

            if (_syncPending)
            {
                _syncPending = false;
                SyncAllState();
                RaiseOnChanged();
            }

            if (Enabled && (ActiveScopeCount > 0 || BatchPersistence.HasActiveCompileJobs))
                PulseMainThread();
        }

        private static void OnEditorFocusChanged(bool focused)
        {
            _editorFocused = focused;
            RaiseOnChanged();
        }

        private static void OnBeforeAssemblyReload()
        {
            TeardownForShutdownOrReload();
        }

        private static void OnEditorQuitting()
        {
            TeardownForShutdownOrReload();
        }

        private static void TeardownForShutdownOrReload()
        {
            lock (ScopeLock)
            {
                _scopeGeneration++;
                _activeScopeCount = 0;
                _serverRunning = false;
                _syncPending = false;
                RestoreRunInBackgroundLocked(clearSessionState: true);
                ReleaseOsProtectionLocked();
            }
        }

        private static void SyncAllState()
        {
            lock (ScopeLock)
            {
                SyncRunInBackgroundStateLocked();
                SyncOsProtectionStateLocked();
            }
        }

        private static void SyncRunInBackgroundStateLocked()
        {
            bool wantRunInBackground = _enabled && _activeScopeCount > 0;
            if (wantRunInBackground)
            {
                if (!CanReadRunInBackgroundOnCurrentThread())
                    return;

                if (!_hasSavedRunInBackground)
                {
                    _savedRunInBackground = ReadRunInBackground();
                    _hasSavedRunInBackground = true;
                    if (!SuppressOsCallsForTests && IsMainThread)
                    {
                        try
                        {
                            SessionState.SetBool(SessionKeySavedRunInBackground, _savedRunInBackground);
                            SessionState.SetBool(SessionKeyHasSavedRunInBackground, true);
                        }
                        catch { }
                    }
                }

                if (!ReadRunInBackground())
                {
                    if (SetRunInBackgroundForTests != null || IsMainThread)
                        WriteRunInBackground(true);
                }
            }
            else
            {
                RestoreRunInBackgroundLocked(clearSessionState: !SuppressOsCallsForTests);
            }
        }

        private static void RestoreRunInBackgroundLocked(bool clearSessionState)
        {
            if (_hasSavedRunInBackground)
            {
                if (SetRunInBackgroundForTests != null || IsMainThread)
                {
                    try { WriteRunInBackground(_savedRunInBackground); } catch { }
                }
                _hasSavedRunInBackground = false;
                _savedRunInBackground = false;
            }

            if (clearSessionState && IsMainThread)
            {
                try
                {
                    SessionState.SetBool(SessionKeyHasSavedRunInBackground, false);
                    SessionState.SetBool(SessionKeySavedRunInBackground, false);
                }
                catch { }
            }
        }

        private static void SyncOsProtectionStateLocked()
        {
            if (SuppressOsCallsForTests || !IsMainThread)
            {
                if (SuppressOsCallsForTests)
                    _osProtectionActive = false;
                return;
            }

            bool wantProtection = _enabled && (_serverRunning || _activeScopeCount > 0);
            bool activeScope = _enabled && _activeScopeCount > 0;

            if (!wantProtection)
            {
                ReleaseOsProtectionLocked();
                return;
            }

#if UNITY_EDITOR_OSX
            _osProtectionActive = MacOsAppNap.Sync(wantProtection: true, activeScope: activeScope);
#elif UNITY_EDITOR_WIN
            _osProtectionActive = WindowsEcoQos.Sync(wantProtection: true, activeScope: activeScope);
#else
            _osProtectionActive = false;
#endif
        }

        private static void ReleaseOsProtectionLocked()
        {
            if (SuppressOsCallsForTests || !IsMainThread)
            {
                _osProtectionActive = false;
                return;
            }

#if UNITY_EDITOR_OSX
            MacOsAppNap.Release();
#elif UNITY_EDITOR_WIN
            WindowsEcoQos.Release();
#endif
            _osProtectionActive = false;
        }

        private static void RaiseOnChanged()
        {
            try { OnChanged?.Invoke(); }
            catch (Exception ex) { SkillsLogger.LogVerbose($"EditorBackgroundKeepAlive.OnChanged error: {ex.Message}"); }
        }

        private static Action ResolveSignalTick()
        {
            try
            {
                var method = typeof(EditorApplication).GetMethod(
                    "SignalTick",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (method != null && method.ReturnType == typeof(void) && method.GetParameters().Length == 0)
                    return (Action)Delegate.CreateDelegate(typeof(Action), method);
            }
            catch { }
            return null;
        }

        private sealed class ExecutionScopeToken : IDisposable
        {
            private readonly int _generation;
            private int _disposed;

            internal ExecutionScopeToken(int generation)
            {
                _generation = generation;
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;

                int newCount;
                bool matchedGeneration;
                lock (ScopeLock)
                {
                    matchedGeneration = _generation == _scopeGeneration;
                    if (matchedGeneration && _activeScopeCount > 0)
                        _activeScopeCount--;
                    newCount = _activeScopeCount;
                }

                if (!matchedGeneration)
                    return;

                if (CanRunStateSyncOnCurrentThread())
                {
                    SyncAllState();
                    if (newCount == 0 && IsMainThread)
                        RaiseOnChanged();
                }
                else
                {
                    _syncPending = true;
                    PostMainThreadSync();
                }
            }
        }
    }
}

// Producer:Betsy
