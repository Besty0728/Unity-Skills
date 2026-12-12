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
    internal static partial class EditorBackgroundKeepAlive
    {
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
