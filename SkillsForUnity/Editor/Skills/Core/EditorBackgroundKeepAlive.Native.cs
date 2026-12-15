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
    internal sealed class WindowsMainWindowHandleCache
    {
        private readonly object _gate = new object();
        private IntPtr _cachedHandle;

        internal IntPtr GetCached()
        {
            lock (_gate)
                return _cachedHandle;
        }

        internal IntPtr Resolve(Func<IntPtr, bool> isValid, Func<IntPtr> discover)
        {
            lock (_gate)
            {
                try
                {
                    if (_cachedHandle != IntPtr.Zero && isValid != null && isValid(_cachedHandle))
                        return _cachedHandle;
                }
                catch { }

                _cachedHandle = IntPtr.Zero;
                try
                {
                    var candidate = discover != null ? discover() : IntPtr.Zero;
                    if (candidate != IntPtr.Zero && isValid != null && isValid(candidate))
                        _cachedHandle = candidate;
                }
                catch { }
                return _cachedHandle;
            }
        }
    }

    internal static class WindowsNullWakeMessage
    {
        internal const uint WmNull = 0x0000u;

        internal static bool TryPost(IntPtr windowHandle, Func<IntPtr, uint, bool> postMessage)
        {
            if (windowHandle == IntPtr.Zero || postMessage == null)
                return false;
            try { return postMessage(windowHandle, WmNull); }
            catch { return false; }
        }
    }

    internal sealed class WindowsPowerThrottleMaskState
    {
        internal const uint ProcessPowerThrottlingExecutionSpeed = 0x1u;
        internal const uint ProcessPowerThrottlingIgnoreTimerResolution = 0x4u;
        internal const uint Windows11Mask = ProcessPowerThrottlingExecutionSpeed | ProcessPowerThrottlingIgnoreTimerResolution;

        internal uint ActiveControlMask { get; private set; }
        private bool _attempted;

        internal bool TryEnable(Func<uint, bool> applyControlMask)
        {
            if (ActiveControlMask != 0)
                return true;
            if (_attempted || applyControlMask == null)
                return false;
            _attempted = true;

            try
            {
                if (applyControlMask(Windows11Mask))
                {
                    ActiveControlMask = Windows11Mask;
                    return true;
                }
            }
            catch { }

            try
            {
                if (applyControlMask(ProcessPowerThrottlingExecutionSpeed))
                {
                    ActiveControlMask = ProcessPowerThrottlingExecutionSpeed;
                    return true;
                }
            }
            catch { }
            return false;
        }

        internal void Release(Action<uint, uint, uint> clearControlMask)
        {
            uint activeMask = ActiveControlMask;
            try
            {
                if (activeMask != 0)
                    clearControlMask?.Invoke(activeMask, 0u, 0u);
            }
            finally
            {
                ActiveControlMask = 0;
                _attempted = false;
            }
        }
    }

    internal static partial class EditorBackgroundKeepAlive
    {
        internal static void PostNativeWakeMessage()
        {
#if UNITY_EDITOR_WIN
            WindowsMainWindow.PostNullWakeMessage();
#endif
        }

        private static bool QueryEditorMinimized(bool allowWindowDiscovery)
        {
#if UNITY_EDITOR_WIN
            return WindowsMainWindow.IsMinimized(allowWindowDiscovery);
#else
            return false;
#endif
        }

        private static void InitializeNativeWindowThread()
        {
#if UNITY_EDITOR_WIN
            try { WindowsMainWindow.SetMainThreadId(); } catch { }
#endif
        }

        private static void RefreshNativeWindowHandle()
        {
#if UNITY_EDITOR_WIN
            try { WindowsMainWindow.RefreshHandle(); } catch { }
#endif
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
            private static readonly WindowsPowerThrottleMaskState ThrottleState = new WindowsPowerThrottleMaskState();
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
                bool ecoActive = ThrottleState.ActiveControlMask != 0;
                if (!ecoActive && _setProcessInformation != null)
                {
                    ecoActive = ThrottleState.TryEnable(controlMask => ApplyThrottleMask(controlMask));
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

            private static bool ApplyThrottleMask(uint controlMask)
            {
                var state = new PROCESS_POWER_THROTTLING_STATE
                {
                    Version = ProcessPowerThrottlingCurrentVersion,
                    ControlMask = controlMask,
                    StateMask = 0u
                };
                return _setProcessInformation(
                    GetCurrentProcess(),
                    ProcessPowerThrottling,
                    ref state,
                    (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE))) != 0;
            }

            public static void Release()
            {
                if (_systemSleepPrevented)
                {
                    try { SetThreadExecutionState(EsContinuous); } catch { }
                    _systemSleepPrevented = false;
                }

                try
                {
                    ThrottleState.Release((activeMask, controlMask, stateMask) =>
                    {
                        if (_setProcessInformation == null)
                            return;
                        var state = new PROCESS_POWER_THROTTLING_STATE
                        {
                            Version = ProcessPowerThrottlingCurrentVersion,
                            ControlMask = controlMask,
                            StateMask = stateMask
                        };
                        _setProcessInformation(
                            GetCurrentProcess(),
                            ProcessPowerThrottling,
                            ref state,
                            (uint)Marshal.SizeOf(typeof(PROCESS_POWER_THROTTLING_STATE)));
                    });
                }
                catch { }
            }
        }

        private static class WindowsMainWindow
        {
            private const uint GwOwner = 4u;
            private const int GwlExStyle = -20;
            private const int WsExToolWindow = 0x00000080;
            private const int WsExAppWindow = 0x00040000;
            private static readonly WindowsMainWindowHandleCache HandleCache = new WindowsMainWindowHandleCache();
            private static readonly Func<IntPtr, bool> IsValidHandle = IsCurrentProcessWindow;
            private static readonly Func<IntPtr> FindMainWindow = DiscoverMainWindow;
            private static readonly Func<IntPtr, uint, bool> PostNullMessage = PostNullMessageToWindow;
            private static readonly EnumWindowsCallback EnumerateCallback = EnumerateWindow;
            private static uint _discoveryProcessId;
            private static uint _mainThreadId;
            private static IntPtr _discoveredWindow;
            private static long _discoveredArea;
            private static bool _discoveredAppWindow;
            private static long _nextDiscoveryUtcTicks;

            private delegate bool EnumWindowsCallback(IntPtr windowHandle, IntPtr lParam);

            [StructLayout(LayoutKind.Sequential)]
            private struct RECT
            {
                public int Left;
                public int Top;
                public int Right;
                public int Bottom;
            }

            [DllImport("kernel32.dll")]
            private static extern uint GetCurrentProcessId();

            [DllImport("kernel32.dll")]
            private static extern uint GetCurrentThreadId();

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);

            [DllImport("user32.dll", SetLastError = true)]
            private static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool IsWindow(IntPtr windowHandle);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool IsWindowVisible(IntPtr windowHandle);

            [DllImport("user32.dll")]
            private static extern IntPtr GetWindow(IntPtr windowHandle, uint command);

            [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
            private static extern int GetWindowLong(IntPtr windowHandle, int index);

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool GetWindowRect(IntPtr windowHandle, out RECT rect);

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool IsIconic(IntPtr windowHandle);

            [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool PostMessage(IntPtr windowHandle, uint message, IntPtr wParam, IntPtr lParam);

            private static IntPtr ResolveMainWindow()
            {
                return HandleCache.Resolve(IsValidHandle, FindMainWindow);
            }

            internal static void SetMainThreadId() => _mainThreadId = GetCurrentThreadId();

            internal static void RefreshHandle()
            {
                long now = DateTime.UtcNow.Ticks;
                if (HandleCache.GetCached() == IntPtr.Zero && now < _nextDiscoveryUtcTicks)
                    return;
                _nextDiscoveryUtcTicks = now + TimeSpan.TicksPerSecond;
                ResolveMainWindow();
            }

            private static IntPtr DiscoverMainWindow()
            {
                _discoveryProcessId = GetCurrentProcessId();
                _discoveredWindow = IntPtr.Zero;
                _discoveredArea = 0;
                _discoveredAppWindow = false;
                EnumWindows(EnumerateCallback, IntPtr.Zero);
                return _discoveredWindow;
            }

            private static bool EnumerateWindow(IntPtr windowHandle, IntPtr lParam)
            {
                if (!IsCandidateMainWindow(windowHandle, _discoveryProcessId) || !GetWindowRect(windowHandle, out var rect))
                    return true;

                int extendedStyle = GetWindowLong(windowHandle, GwlExStyle);
                bool isAppWindow = (extendedStyle & WsExAppWindow) != 0;
                long area = Math.Max(0L, (long)rect.Right - rect.Left) * Math.Max(0L, (long)rect.Bottom - rect.Top);
                if (_discoveredWindow == IntPtr.Zero || (isAppWindow && !_discoveredAppWindow) ||
                    (isAppWindow == _discoveredAppWindow && area > _discoveredArea))
                {
                    _discoveredWindow = windowHandle;
                    _discoveredArea = area;
                    _discoveredAppWindow = isAppWindow;
                }
                return true;
            }

            private static bool IsCurrentProcessWindow(IntPtr windowHandle)
            {
                try
                {
                    if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle))
                        return false;
                    uint windowThreadId = GetWindowThreadProcessId(windowHandle, out uint processId);
                    return processId == GetCurrentProcessId() && windowThreadId == _mainThreadId;
                }
                catch { return false; }
            }

            private static bool IsCandidateMainWindow(IntPtr windowHandle, uint processId)
            {
                if (windowHandle == IntPtr.Zero || !IsWindow(windowHandle) || !IsWindowVisible(windowHandle) ||
                    GetWindow(windowHandle, GwOwner) != IntPtr.Zero ||
                    (GetWindowLong(windowHandle, GwlExStyle) & WsExToolWindow) != 0)
                    return false;
                uint windowThreadId = GetWindowThreadProcessId(windowHandle, out uint ownerProcessId);
                return ownerProcessId == processId && windowThreadId == _mainThreadId;
            }

            internal static void PostNullWakeMessage()
            {
                IntPtr windowHandle = HandleCache.GetCached();
                WindowsNullWakeMessage.TryPost(windowHandle, PostNullMessage);
            }

            private static bool PostNullMessageToWindow(IntPtr windowHandle, uint message) =>
                PostMessage(windowHandle, message, IntPtr.Zero, IntPtr.Zero);

            internal static bool IsMinimized(bool allowWindowDiscovery)
            {
                if (allowWindowDiscovery)
                    RefreshHandle();
                IntPtr windowHandle = HandleCache.GetCached();
                return windowHandle != IntPtr.Zero && IsIconic(windowHandle);
            }
        }
#endif
    }
}

// Producer:Betsy
