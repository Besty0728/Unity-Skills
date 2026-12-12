using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;
using UnitySkills.Internal;


namespace UnitySkills
{
    public static partial class ClientProcessResolver
    {
        // ===== Windows =====

        private sealed class WindowsConnectionTableReader : IConnectionTableReader
        {
            private const int AF_INET = 2;
            private const int AF_INET6 = 23;
            private const int TCP_TABLE_OWNER_PID_ALL = 5;

            [DllImport("iphlpapi.dll", SetLastError = true)]
            private static extern int GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tcpTableClass, int reserved);

            [StructLayout(LayoutKind.Sequential)]
            private struct MIB_TCPROW_OWNER_PID
            {
                public uint state;
                public uint localAddr;
                public uint localPort;  // only the low 2 bytes are used, in network byte order
                public uint remoteAddr;
                public uint remotePort; // ditto
                public uint owningPid;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct MIB_TCP6ROW_OWNER_PID
            {
                [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] localAddr;
                public uint localScopeId;
                public uint localPort;
                [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] remoteAddr;
                public uint remoteScopeId;
                public uint remotePort;
                public uint state;
                public uint owningPid;
            }

            public bool TryFindClientPid(int remotePort, int serverPort, out int pid)
            {
                return ReadTable(AF_INET, remotePort, serverPort, out pid) || ReadTable(AF_INET6, remotePort, serverPort, out pid);
            }

            private static bool ReadTable(int ipVersion, int remotePort, int serverPort, out int pid)
            {
                pid = 0;
                int bufSize = 0;
                GetExtendedTcpTable(IntPtr.Zero, ref bufSize, false, ipVersion, TCP_TABLE_OWNER_PID_ALL, 0);
                if (bufSize <= 0) return false;

                IntPtr buffer = Marshal.AllocHGlobal(bufSize);
                try
                {
                    int rc = GetExtendedTcpTable(buffer, ref bufSize, false, ipVersion, TCP_TABLE_OWNER_PID_ALL, 0);
                    if (rc != 0) return false;

                    int numEntries = Marshal.ReadInt32(buffer);
                    IntPtr rowPtr = IntPtr.Add(buffer, 4);

                    if (ipVersion == AF_INET)
                    {
                        int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();
                        for (int i = 0; i < numEntries; i++)
                        {
                            var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(IntPtr.Add(rowPtr, i * rowSize));
                            if (SwapPort(row.remotePort) == serverPort && SwapPort(row.localPort) == remotePort)
                            {
                                pid = (int)row.owningPid;
                                return true;
                            }
                        }
                    }
                    else
                    {
                        int rowSize = Marshal.SizeOf<MIB_TCP6ROW_OWNER_PID>();
                        for (int i = 0; i < numEntries; i++)
                        {
                            var row = Marshal.PtrToStructure<MIB_TCP6ROW_OWNER_PID>(IntPtr.Add(rowPtr, i * rowSize));
                            if (SwapPort(row.remotePort) == serverPort && SwapPort(row.localPort) == remotePort)
                            {
                                pid = (int)row.owningPid;
                                return true;
                            }
                        }
                    }
                    return false;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }

            // Ports are packed in the low 16 bits, network (big-endian) byte order.
            private static int SwapPort(uint raw) => ((int)(raw & 0xFF) << 8) | (int)((raw >> 8) & 0xFF);
        }

        private sealed class WindowsProcessTableReader : IProcessTableReader
        {
            private const int TH32CS_SNAPPROCESS = 0x00000002;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            private struct PROCESSENTRY32
            {
                public uint dwSize;
                public uint cntUsage;
                public uint th32ProcessID;
                public IntPtr th32DefaultHeapID;
                public uint th32ModuleID;
                public uint cntThreads;
                public uint th32ParentProcessID;
                public int pcPriClassBase;
                public uint dwFlags;
                [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
            }

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);
            // Explicit W entry points + CharSet.Unicode: without CharSet the runtime defaults to Ansi,
            // binds Process32FirstA, and writes single-byte names into the struct's UTF-16 szExeFile
            // buffer -- every name comes back as byte-pair garbage, which SanitizeForTelemetry then
            // strips to a stray ASCII character (observed: agent "e" for a claude.exe ancestry).
            [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)]
            private static extern bool Process32First(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);
            [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)]
            private static extern bool Process32Next(IntPtr hSnapshot, ref PROCESSENTRY32 lppe);
            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool CloseHandle(IntPtr hObject);

            public IReadOnlyDictionary<int, ProcessInfo> ReadAll()
            {
                IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
                if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return null;

                try
                {
                    var result = new Dictionary<int, ProcessInfo>();
                    var entry = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
                    if (!Process32First(snapshot, ref entry)) return null;

                    do
                    {
                        result[(int)entry.th32ProcessID] = new ProcessInfo
                        {
                            Ppid = (int)entry.th32ParentProcessID,
                            Name = entry.szExeFile,
                            Args = null, // Toolhelp32 doesn't expose the command line; fetched lazily via TryGetCommandLine
                        };
                    } while (Process32Next(snapshot, ref entry));

                    return result;
                }
                finally { CloseHandle(snapshot); }
            }

            /// <summary>
            /// Toolhelp32 has no single-pid query, only a full-snapshot enumeration -- same underlying cost as
            /// ReadAll(), just stopping as soon as our pid turns up. Still no-fork/native, so acceptable to
            /// call synchronously from the accept thread for the leaf client pid.
            /// </summary>
            public bool TryGetSingle(int pid, out ProcessInfo info)
            {
                info = default;
                IntPtr snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
                if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return false;

                try
                {
                    var entry = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
                    if (!Process32First(snapshot, ref entry)) return false;

                    do
                    {
                        if ((int)entry.th32ProcessID != pid) continue;
                        info = new ProcessInfo { Ppid = (int)entry.th32ParentProcessID, Name = entry.szExeFile, Args = null };
                        return true;
                    } while (Process32Next(snapshot, ref entry));

                    return false;
                }
                finally { CloseHandle(snapshot); }
            }

            /// <summary>
            /// One Toolhelp32 snapshot (the same full enumeration TryGetSingle already pays for) plus an
            /// in-memory ppid-link walk -- the whole ancestor chain for the price of a single-pid lookup.
            /// Interpreter and language-server host links additionally get their PEB command line read EAGERLY:
            /// Toolhelp32 has no command line and a dead process's PEB is gone, so a node/python-hosted CLI
            /// (or language_server host carrying --override_ide_name) whose process exits together with its
            /// curl child would otherwise become unidentifiable before the async round.
            /// Only interpreter and language-server host links pay the ~1ms PEB read; a typical chain has zero or one.
            /// </summary>
            public bool TryCaptureAncestors(int leafPid, int maxDepth, out List<KeyValuePair<int, ProcessInfo>> chain)
            {
                var table = ReadAll();
                if (table == null) { chain = null; return false; }
                bool ok = CaptureAncestorsCore(leafPid, maxDepth, pid => table.TryGetValue(pid, out var info) ? info : (ProcessInfo?)null, out chain);
                if (ok && chain != null)
                {
                    for (int i = 0; i < chain.Count; i++)
                    {
                        var normalizedName = NormalizeProcessName(chain[i].Value.Name);
                        if (!IsInterpreter(normalizedName) && !IsLanguageServerHost(normalizedName)) continue;
                        var args = TryGetCommandLine(chain[i].Key);
                        if (args == null) continue;
                        var enriched = chain[i].Value;
                        enriched.Args = args;
                        chain[i] = new KeyValuePair<int, ProcessInfo>(chain[i].Key, enriched);
                    }
                }
                return ok;
            }

            // ---- Lazy PEB command-line read (mandatory for correctly naming node/python-hosted agent CLIs on
            // Windows -- Toolhelp32 only ever gives "node.exe"). Undocumented internals, x64-only (Unity's
            // Windows Editor is x64-only), wrapped end-to-end in try/catch: any failure (access denied, PEB
            // layout mismatch, process already exited) silently falls back to the bare process name. ----

            private const int PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
            private const int PROCESS_VM_READ = 0x0010;

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);
            [DllImport("kernel32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int dwSize, out IntPtr lpNumberOfBytesRead);
            [DllImport("ntdll.dll")]
            private static extern int NtQueryInformationProcess(IntPtr processHandle, int processInformationClass, ref PROCESS_BASIC_INFORMATION processInformation, int processInformationLength, out int returnLength);

            [StructLayout(LayoutKind.Sequential)]
            private struct PROCESS_BASIC_INFORMATION
            {
                public IntPtr ExitStatus;
                public IntPtr PebBaseAddress;
                public IntPtr AffinityMask;
                public IntPtr BasePriority;
                public IntPtr UniqueProcessId;
                public IntPtr InheritedFromUniqueProcessId;
            }

            // Well-known (undocumented) x64 offsets: PEB.ProcessParameters at +0x20; RTL_USER_PROCESS_PARAMETERS.CommandLine (a UNICODE_STRING) at +0x70.
            private const int PebProcessParametersOffset = 0x20;
            private const int CommandLineOffset = 0x70;

            public string TryGetCommandLine(int pid)
            {
                if (IntPtr.Size != 8) return null; // 32-bit host process reading a 64-bit target (or vice versa) needs WOW64 handling this doesn't implement -- degrade instead of misreading.

                IntPtr hProcess = IntPtr.Zero;
                try
                {
                    hProcess = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ, false, pid);
                    if (hProcess == IntPtr.Zero) return null;

                    var pbi = new PROCESS_BASIC_INFORMATION();
                    if (NtQueryInformationProcess(hProcess, 0, ref pbi, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out _) != 0)
                        return null;
                    if (pbi.PebBaseAddress == IntPtr.Zero) return null;

                    var ptrBuf = new byte[8];
                    if (!ReadProcessMemory(hProcess, IntPtr.Add(pbi.PebBaseAddress, PebProcessParametersOffset), ptrBuf, 8, out _))
                        return null;
                    IntPtr processParameters = new IntPtr(BitConverter.ToInt64(ptrBuf, 0));
                    if (processParameters == IntPtr.Zero) return null;

                    // UNICODE_STRING { ushort Length; ushort MaximumLength; (4 bytes padding on x64); IntPtr Buffer; }
                    var unicodeStringBuf = new byte[16];
                    if (!ReadProcessMemory(hProcess, IntPtr.Add(processParameters, CommandLineOffset), unicodeStringBuf, unicodeStringBuf.Length, out _))
                        return null;
                    ushort length = BitConverter.ToUInt16(unicodeStringBuf, 0);
                    IntPtr bufferPtr = new IntPtr(BitConverter.ToInt64(unicodeStringBuf, 8));
                    if (length <= 0 || bufferPtr == IntPtr.Zero) return null;

                    var commandLineBytes = new byte[length];
                    if (!ReadProcessMemory(hProcess, bufferPtr, commandLineBytes, length, out _))
                        return null;

                    return Encoding.Unicode.GetString(commandLineBytes);
                }
                catch { return null; }
                finally { if (hProcess != IntPtr.Zero) CloseHandle(hProcess); }
            }
        }

    }
}

// Producer:Betsy
