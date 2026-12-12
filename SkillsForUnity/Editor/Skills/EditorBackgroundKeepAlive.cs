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
    internal static class EditorBackgroundKeepAlive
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

        private static int _activeScopeCount;
        private static int _scopeGeneration;
        private static bool _hasSavedRunInBackground;
        private static bool _savedRunInBackground;

        // Test seams (avoid touching real OS / Application.runInBackground in pure unit tests):
        internal static Func<bool> GetRunInBackgroundForTests;
        internal static Action<bool> SetRunInBackgroundForTests;
        internal static bool SuppressOsCallsForTests;

        public static event Action OnChanged;

        static EditorBackgroundKeepAlive()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            _mainThreadId = Thread.CurrentThread.ManagedThreadId;
            _mainThreadSyncContext = SynchronizationContext.Current;
            _signalTick = ResolveSignalTick();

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
            bool runInBg = _cachedRunInBackground;
            if (CanReadRunInBackgroundOnCurrentThread())
                runInBg = ReadRunInBackground();

            return new BackgroundKeepAliveSnapshot(
                Enabled,
                OsProtectionActive,
                OsBackend,
                ActiveScopeCount,
                IsEditorFocused,
                runInBg);
        }

        internal static void ResetForTests()
        {
            lock (ScopeLock)
            {
                _scopeGeneration++;
                _activeScopeCount = 0;
                _serverRunning = false;
                _syncPending = false;
                RestoreRunInBackgroundLocked(clearSessionState: !SuppressOsCallsForTests);
                ReleaseOsProtectionLocked();
            }

            GetRunInBackgroundForTests = null;
            SetRunInBackgroundForTests = null;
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
            if (_syncPending)
            {
                _syncPending = false;
                SyncAllState();
                RaiseOnChanged();
            }

            if (Enabled && ActiveScopeCount > 0)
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

#if UNITY_EDITOR_OSX
        private static class MacOsAppNap
        {
            private const ulong NSActivityUserInitiatedAllowingIdleSystemSleep = 0x00EFFFFFUL;
            private const ulong NSActivityUserInitiated = 0x00FFFFFFUL;

            private static IntPtr _activityToken = IntPtr.Zero;
            private static int _currentTier; // 0 = none, 1 = idle, 2 = active
            private static bool _selectorsResolved;
            private static IntPtr _selProcessInfo;
            private static IntPtr _selBeginActivity;
            private static IntPtr _selEndActivity;
            private static IntPtr _selStringWithUtf8;
            private static IntPtr _selRetain;
            private static IntPtr _selRelease;

            [DllImport("/usr/lib/libobjc.A.dylib")]
            private static extern IntPtr objc_getClass(string name);

            [DllImport("/usr/lib/libobjc.A.dylib")]
            private static extern IntPtr sel_registerName(string name);

            [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
            private static extern IntPtr objc_msgSend_IntPtr(IntPtr receiver, IntPtr selector);

            [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
            private static extern IntPtr objc_msgSend_IntPtr_IntPtr(IntPtr receiver, IntPtr selector, IntPtr arg1);

            [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
            private static extern IntPtr objc_msgSend_IntPtr_UInt64_IntPtr(IntPtr receiver, IntPtr selector, ulong arg1, IntPtr arg2);

            [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
            private static extern void objc_msgSend_Void_IntPtr(IntPtr receiver, IntPtr selector, IntPtr arg1);

            [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
            private static extern void objc_msgSend_Void(IntPtr receiver, IntPtr selector);

            private static void EnsureSelectors()
            {
                if (_selectorsResolved) return;
                _selProcessInfo = sel_registerName("processInfo");
                _selBeginActivity = sel_registerName("beginActivityWithOptions:reason:");
                _selEndActivity = sel_registerName("endActivity:");
                _selStringWithUtf8 = sel_registerName("stringWithUTF8String:");
                _selRetain = sel_registerName("retain");
                _selRelease = sel_registerName("release");
                _selectorsResolved = true;
            }

            public static bool Sync(bool wantProtection, bool activeScope)
            {
                if (!wantProtection)
                {
                    Release();
                    return false;
                }

                int desiredTier = activeScope ? 2 : 1;
                if (_currentTier == desiredTier && _activityToken != IntPtr.Zero)
                    return true;

                try
                {
                    EnsureSelectors();
                    IntPtr processInfoCls = objc_getClass("NSProcessInfo");
                    IntPtr nsStringCls = objc_getClass("NSString");
                    if (processInfoCls == IntPtr.Zero || nsStringCls == IntPtr.Zero)
                        return false;

                    IntPtr processInfo = objc_msgSend_IntPtr(processInfoCls, _selProcessInfo);
                    if (processInfo == IntPtr.Zero)
                        return false;

                    ulong options = activeScope
                        ? NSActivityUserInitiated
                        : NSActivityUserInitiatedAllowingIdleSystemSleep;
                    string reason = activeScope
                        ? "UnitySkills active job execution"
                        : "UnitySkills REST server keep-alive";

                    IntPtr nsReason = CreateNsString(nsStringCls, reason);
                    if (nsReason == IntPtr.Zero)
                        return _activityToken != IntPtr.Zero;

                    IntPtr newToken = objc_msgSend_IntPtr_UInt64_IntPtr(processInfo, _selBeginActivity, options, nsReason);
                    if (newToken == IntPtr.Zero)
                        return _activityToken != IntPtr.Zero;

                    objc_msgSend_IntPtr(newToken, _selRetain);
                    Release();
                    _activityToken = newToken;
                    _currentTier = desiredTier;
                    return true;
                }
                catch
                {
                    return _activityToken != IntPtr.Zero;
                }
            }

            public static void Release()
            {
                IntPtr token = _activityToken;
                _activityToken = IntPtr.Zero;
                _currentTier = 0;
                if (token == IntPtr.Zero)
                    return;

                try
                {
                    EnsureSelectors();
                    IntPtr processInfoCls = objc_getClass("NSProcessInfo");
                    if (processInfoCls != IntPtr.Zero)
                    {
                        IntPtr processInfo = objc_msgSend_IntPtr(processInfoCls, _selProcessInfo);
                        if (processInfo != IntPtr.Zero)
                            objc_msgSend_Void_IntPtr(processInfo, _selEndActivity, token);
                    }
                }
                catch { }

                try
                {
                    objc_msgSend_Void(token, _selRelease);
                }
                catch { }
            }

            private static IntPtr CreateNsString(IntPtr nsStringCls, string text)
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(text ?? string.Empty);
                IntPtr unmanaged = Marshal.AllocHGlobal(utf8.Length + 1);
                try
                {
                    Marshal.Copy(utf8, 0, unmanaged, utf8.Length);
                    Marshal.WriteByte(unmanaged, utf8.Length, 0);
                    return objc_msgSend_IntPtr_IntPtr(nsStringCls, _selStringWithUtf8, unmanaged);
                }
                finally
                {
                    Marshal.FreeHGlobal(unmanaged);
                }
            }
        }
#elif UNITY_EDITOR_WIN
        private static class WindowsEcoQos
        {
            private const uint ProcessPowerThrottlingCurrentVersion = 1;
            private const int ProcessPowerThrottling = 4;
            private const uint ProcessPowerThrottlingExecutionSpeed = 0x1u;
            private const uint EsContinuous = 0x80000000u;
            private const uint EsSystemRequired = 0x00000001u;

            [StructLayout(LayoutKind.Sequential)]
            private struct PROCESS_POWER_THROTTLING_STATE
            {
                public uint Version;
                public uint ControlMask;
                public uint StateMask;
            }

            [UnmanagedFunctionPointer(CallingConvention.Winapi)]
            private delegate int SetProcessInformationDelegate(
                IntPtr hProcess,
                int processInformationClass,
                ref PROCESS_POWER_THROTTLING_STATE processInformation,
                uint processInformationSize);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern IntPtr GetModuleHandle(string lpModuleName);

            [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
            private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern IntPtr GetCurrentProcess();

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern uint SetThreadExecutionState(uint esFlags);

            private static bool _apiProbed;
            private static SetProcessInformationDelegate _setProcessInformation;
            private static bool _ecoQosDisabled;
            private static bool _systemSleepPrevented;

            private static void EnsureApi()
            {
                if (_apiProbed) return;
                _apiProbed = true;
                try
                {
                    IntPtr hKernel32 = GetModuleHandle("kernel32.dll");
                    if (hKernel32 != IntPtr.Zero)
                    {
                        IntPtr proc = GetProcAddress(hKernel32, "SetProcessInformation");
                        if (proc != IntPtr.Zero)
                            _setProcessInformation = Marshal.GetDelegateForFunctionPointer<SetProcessInformationDelegate>(proc);
                    }
                }
                catch
                {
                    _setProcessInformation = null;
                }
            }

            public static bool Sync(bool wantProtection, bool activeScope)
            {
                if (!wantProtection)
                {
                    Release();
                    return false;
                }

                EnsureApi();
                bool ecoActive = _ecoQosDisabled;
                if (!_ecoQosDisabled && _setProcessInformation != null)
                {
                    try
                    {
                        var state = new PROCESS_POWER_THROTTLING_STATE
                        {
                            Version = ProcessPowerThrottlingCurrentVersion,
                            ControlMask = ProcessPowerThrottlingExecutionSpeed,
                            StateMask = 0u
                        };
                        int ok = _setProcessInformation(
                            GetCurrentProcess(),
                            ProcessPowerThrottling,
                            ref state,
                            (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
                        if (ok != 0)
                        {
                            _ecoQosDisabled = true;
                            ecoActive = true;
                        }
                    }
                    catch { }
                }

                if (activeScope && !_systemSleepPrevented)
                {
                    try
                    {
                        if (SetThreadExecutionState(EsContinuous | EsSystemRequired) != 0)
                            _systemSleepPrevented = true;
                    }
                    catch { }
                }
                else if (!activeScope && _systemSleepPrevented)
                {
                    try { SetThreadExecutionState(EsContinuous); } catch { }
                    _systemSleepPrevented = false;
                }

                return ecoActive || _systemSleepPrevented;
            }

            public static void Release()
            {
                if (_systemSleepPrevented)
                {
                    try { SetThreadExecutionState(EsContinuous); } catch { }
                    _systemSleepPrevented = false;
                }

                if (_ecoQosDisabled && _setProcessInformation != null)
                {
                    try
                    {
                        var state = new PROCESS_POWER_THROTTLING_STATE
                        {
                            Version = ProcessPowerThrottlingCurrentVersion,
                            ControlMask = 0u,
                            StateMask = 0u
                        };
                        _setProcessInformation(
                            GetCurrentProcess(),
                            ProcessPowerThrottling,
                            ref state,
                            (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
                    }
                    catch { }
                    _ecoQosDisabled = false;
                }
            }
        }
#endif
    }
}

// Producer:Betsy
