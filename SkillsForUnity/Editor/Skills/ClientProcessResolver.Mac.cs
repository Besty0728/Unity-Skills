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
        // ===== macOS =====

        /// <summary>
        /// Tries the no-fork libproc path first (see <see cref="MacLibProcConnectionTableReader"/>); falls back
        /// to shelling out to lsof only if that throws or comes back null (e.g. a future macOS kernel changes
        /// the proc_info layout this depends on). The libproc path exists because forking Unity Editor's own
        /// (large, GB-scale) address space to spawn lsof measured at 50-90ms in this same process -- long
        /// enough that a short-lived, one-shot `curl` invocation (no keep-alive) can fully exit and be reaped
        /// before lsof ever gets to read its socket, even started immediately at accept time. libproc reads the
        /// kernel's per-process fd/socket info directly via syscalls, with no fork at all.
        /// </summary>
        /// <summary>
        /// Reads TCP socket ownership directly via libproc (proc_listpids + proc_pidinfo/PROC_PIDLISTFDS +
        /// proc_pidfdinfo/PROC_PIDFDSOCKETINFO) -- no subprocess, no fork, safe to call from the accept
        /// thread. Field offsets below were computed by hand from &lt;sys/proc_info.h&gt; (struct socket_fdinfo
        /// = proc_fileinfo[24 bytes] + socket_info; socket_info.soi_kind at +232, soi_proto union at +240;
        /// tcp_sockinfo starts with in_sockinfo, whose first two int fields are insi_fport/insi_lport) --
        /// giving absolute offsets 256/264/268 within socket_fdinfo. This is undocumented-ish kernel ABI, so
        /// every buffer is allocated far larger than the struct actually needs and every read is guarded by
        /// the byte count the kernel actually wrote: a wrong offset can only ever produce a wrong (harmless,
        /// fails to match) number, never an out-of-bounds read.
        ///
        /// Deliberately no lsof fallback: this is called synchronously from the accept thread (see
        /// ClientProcessResolver.BeginResolve), and forking Unity Editor's own multi-GB address space to spawn
        /// lsof measured 50-90ms in this same process -- far too slow to run on that thread. A libproc failure
        /// here just means "no answer, degrade to the header/UA guess," same as any other failure mode.
        /// </summary>
        private sealed class MacLibProcConnectionTableReader : IConnectionTableReader
        {
            private const uint ProcAllPids = 1;
            private const int ProcPidListFds = 1;
            private const int ProcPidFdSocketInfo = 3;
            private const int ProxFdTypeSocket = 2;
            private const int SockInfoTcp = 2;
            private const int ProcFdInfoSize = 8; // int32 fd + uint32 fdtype, per struct proc_fdinfo

            // Absolute byte offsets within struct socket_fdinfo -- see class doc for the derivation.
            private const int SoiKindOffset = 256;
            private const int TcpFportOffset = 264;
            private const int TcpLportOffset = 268;
            // Deliberately far larger than sizeof(struct socket_fdinfo) (a few hundred bytes at most):
            // memory-safety margin, not a size we expect the kernel to ever actually fill.
            private const int SocketFdInfoBufferSize = 2048;

            [DllImport("libproc.dylib", SetLastError = true)]
            private static extern int proc_listpids(uint type, uint typeinfo, IntPtr buffer, int buffersize);

            [DllImport("libproc.dylib", SetLastError = true)]
            private static extern int proc_pidinfo(int pid, int flavor, ulong arg, IntPtr buffer, int buffersize);

            [DllImport("libproc.dylib", SetLastError = true)]
            private static extern int proc_pidfdinfo(int pid, int fd, int flavor, IntPtr buffer, int buffersize);

            /// <summary>
            /// Targeted, early-exit lookup for exactly one client port. Scans pids in descending order (a
            /// just-created client process is very likely among the highest currently running), returning as
            /// soon as a match is found. Worst case (not found -- connection already closed) still has to walk
            /// every pid, same cost as a full scan; that was empirically ~4-5ms for ~740 processes on the dev
            /// machine, which is the actual bound on this method's accept-thread blocking time.
            /// </summary>
            public bool TryFindClientPid(int remotePort, int serverPort, out int pid)
            {
                pid = 0;
                int[] pids = ListAllPids();
                if (pids == null) return false;

                Array.Sort(pids);
                for (int i = pids.Length - 1; i >= 0; i--)
                {
                    try
                    {
                        if (SocketMatches(pids[i], remotePort, serverPort))
                        {
                            pid = pids[i];
                            return true;
                        }
                    }
                    catch { /* one pid's fd table failing (permission, exited mid-scan) must not abort the whole scan */ }
                }
                return false;
            }

            private static int[] ListAllPids()
            {
                int bytesNeeded = proc_listpids(ProcAllPids, 0, IntPtr.Zero, 0);
                if (bytesNeeded <= 0) return null;
                int bufSize = bytesNeeded + 4096; // headroom -- the process count can grow between the two calls
                IntPtr buffer = Marshal.AllocHGlobal(bufSize);
                try
                {
                    int written = proc_listpids(ProcAllPids, 0, buffer, bufSize);
                    if (written <= 0) return null;
                    int count = written / sizeof(int);
                    var pids = new int[count];
                    Marshal.Copy(buffer, pids, 0, count);
                    return pids;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }

            /// <summary>True if this pid owns a TCP socket local:remotePort -> foreign:serverPort (i.e. the client side of our connection).</summary>
            private static bool SocketMatches(int pid, int remotePort, int serverPort)
            {
                int fdBytesNeeded = proc_pidinfo(pid, ProcPidListFds, 0, IntPtr.Zero, 0);
                if (fdBytesNeeded <= 0) return false;

                int fdBufSize = fdBytesNeeded + 256;
                IntPtr fdBuffer = Marshal.AllocHGlobal(fdBufSize);
                try
                {
                    int fdWritten = proc_pidinfo(pid, ProcPidListFds, 0, fdBuffer, fdBufSize);
                    if (fdWritten <= 0) return false;
                    int fdCount = fdWritten / ProcFdInfoSize;

                    IntPtr socketBuffer = Marshal.AllocHGlobal(SocketFdInfoBufferSize);
                    try
                    {
                        for (int i = 0; i < fdCount; i++)
                        {
                            IntPtr entry = IntPtr.Add(fdBuffer, i * ProcFdInfoSize);
                            int fd = Marshal.ReadInt32(entry, 0);
                            uint fdType = unchecked((uint)Marshal.ReadInt32(entry, 4));
                            if (fdType != ProxFdTypeSocket) continue;

                            int siWritten = proc_pidfdinfo(pid, fd, ProcPidFdSocketInfo, socketBuffer, SocketFdInfoBufferSize);
                            // Too small to safely contain the fields we're about to read -- not a TCP socket_fdinfo (or the pid/fd raced shut).
                            if (siWritten < TcpLportOffset + 4) continue;

                            if (Marshal.ReadInt32(socketBuffer, SoiKindOffset) != SockInfoTcp) continue;
                            // insi_fport/insi_lport are packed in the low 16 bits, network (big-endian) byte order
                            // -- confirmed empirically against a live connection, same convention as Windows'
                            // MIB_TCPROW_OWNER_PID port fields (see WindowsConnectionTableReader.SwapPort).
                            int fport = SwapPort(Marshal.ReadInt32(socketBuffer, TcpFportOffset));
                            int lport = SwapPort(Marshal.ReadInt32(socketBuffer, TcpLportOffset));
                            if (fport == serverPort && lport == remotePort)
                                return true;
                        }
                    }
                    finally { Marshal.FreeHGlobal(socketBuffer); }
                }
                finally { Marshal.FreeHGlobal(fdBuffer); }
                return false;
            }

            // Ports are packed in the low 16 bits, network (big-endian) byte order.
            private static int SwapPort(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);
        }


        // ===== Shared process-spawn helper (macOS) =====

        private static string ResolveTool(string absolutePath, string fallbackName)
        {
            try { return File.Exists(absolutePath) ? absolutePath : fallbackName; }
            catch { return fallbackName; }
        }

        /// <summary>Runs an external tool and captures stdout, silently degrading (returns null) on any failure, timeout, or non-zero exit. Only used by the lsof/ps fallback path -- the primary mac/Linux readers never fork.</summary>
        private static string RunProcessCapturingStdout(string fileName, string arguments, int timeoutMs)
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                };
                using (var p = System.Diagnostics.Process.Start(psi))
                {
                    p.BeginErrorReadLine(); // drain stderr to avoid a full-pipe deadlock
                    string stdout = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return null; }
                    return stdout;
                }
            }
            catch { return null; }
        }

        /// <summary>
        /// Tries the no-fork libproc path first (see <see cref="MacLibProcProcessTableReader"/>); falls back to
        /// shelling out to `ps` only if that throws or returns null. Same rationale as
        /// <see cref="MacConnectionTableReader"/>: forking Unity Editor's large address space to run `ps`
        /// measured at 50-90ms in this same process, long enough for a short-lived ancestor lookup (right after
        /// the fast libproc connection read finds a leaf pid) to miss a leaf process that's already exited.
        /// </summary>
        private sealed class MacProcessTableReader : IProcessTableReader
        {
            private readonly MacLibProcProcessTableReader _libproc = new MacLibProcProcessTableReader();
            private readonly MacPsProcessTableReader _psFallback = new MacPsProcessTableReader(psPath: "/bin/ps");

            public IReadOnlyDictionary<int, ProcessInfo> ReadAll()
            {
                try
                {
                    var result = _libproc.ReadAll();
                    if (result != null) return result;
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogVerbose("ClientProcessResolver: libproc process-table read failed, falling back to ps: " + ex.Message);
                }
                return _psFallback.ReadAll();
            }

            public string TryGetCommandLine(int pid)
            {
                try
                {
                    var result = _libproc.TryGetCommandLine(pid);
                    if (result != null) return result;
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogVerbose("ClientProcessResolver: libproc command-line read failed, falling back to ps: " + ex.Message);
                }
                return _psFallback.TryGetCommandLine(pid);
            }

            /// <summary>
            /// Sync-only, no ps fallback: this runs on the accept thread (see ClientProcessResolver.BeginResolve),
            /// where forking to shell out to ps is never acceptable. A libproc failure just means "no answer,
            /// degrade to the header/UA guess" -- exactly like every other synchronous failure mode.
            /// </summary>
            public bool TryGetSingle(int pid, out ProcessInfo info)
            {
                try { return _libproc.TryGetSingle(pid, out info); }
                catch (Exception ex)
                {
                    SkillsLogger.LogVerbose("ClientProcessResolver: libproc single-pid read failed (accept-thread sync path, no ps fallback): " + ex.Message);
                    info = default;
                    return false;
                }
            }

            /// <summary>Same accept-thread rule as TryGetSingle: libproc only, never the ps fork fallback.</summary>
            public bool TryCaptureAncestors(int leafPid, int maxDepth, out List<KeyValuePair<int, ProcessInfo>> chain)
            {
                try { return _libproc.TryCaptureAncestors(leafPid, maxDepth, out chain); }
                catch (Exception ex)
                {
                    SkillsLogger.LogVerbose("ClientProcessResolver: libproc ancestor-chain capture failed (accept-thread sync path, no ps fallback): " + ex.Message);
                    chain = null;
                    return false;
                }
            }
        }

        /// <summary>
        /// Reads ppid+name directly via libproc -- no fork. ppid comes from proc_pidinfo/PROC_PIDTBSDINFO
        /// (struct proc_bsdinfo; offset computed by hand from &lt;sys/proc_info.h&gt;: four leading uint32_t
        /// fields put pbi_ppid at +16). Name comes from argv[0] via sysctl(KERN_PROCARGS2) (see
        /// MacSysctlArgs), fetched eagerly for every pid, NOT from proc_bsdinfo's own pbi_comm field --
        /// confirmed empirically that pbi_comm (the kernel's "accounting name", independently settable at
        /// runtime e.g. via pthread_setname_np) can legitimately diverge from a process's actual identity: a
        /// live Node-hosted agent CLI's pbi_comm showed an internal embedder version string instead of its own
        /// name, while its argv[0] was correct. pbi_comm is used only as the last-resort fallback when args
        /// aren't available at all (permission-denied, kernel threads). Same memory-safety approach as
        /// MacLibProcConnectionTableReader: buffers are allocated far larger than the struct needs, and every
        /// read is bounds-checked against the byte count the kernel actually wrote.
        /// </summary>
        private sealed class MacLibProcProcessTableReader : IProcessTableReader
        {
            private const uint ProcAllPids = 1;
            private const int ProcPidTBsdInfo = 3;
            private const int PpidOffset = 16;
            private const int CommOffset = 48;
            private const int CommMaxLen = 16; // MAXCOMLEN
            private const int BsdInfoBufferSize = 2048; // generously oversized -- see class doc

            [DllImport("libproc.dylib", SetLastError = true)]
            private static extern int proc_listpids(uint type, uint typeinfo, IntPtr buffer, int buffersize);
            [DllImport("libproc.dylib", SetLastError = true)]
            private static extern int proc_pidinfo(int pid, int flavor, ulong arg, IntPtr buffer, int buffersize);

            public IReadOnlyDictionary<int, ProcessInfo> ReadAll()
            {
                int[] pids = ListAllPids();
                if (pids == null) return null;

                var result = new Dictionary<int, ProcessInfo>();
                IntPtr buffer = Marshal.AllocHGlobal(BsdInfoBufferSize);
                try
                {
                    foreach (var pid in pids)
                    {
                        try
                        {
                            if (TryReadOne(pid, buffer, out var info))
                                result[pid] = info;
                        }
                        catch { /* one pid failing must not abort the whole scan */ }
                    }
                }
                finally { Marshal.FreeHGlobal(buffer); }
                return result;
            }

            /// <summary>Single-pid ppid+name lookup: one proc_pidinfo call + one sysctl call, no fork -- safe to call synchronously from the accept thread for the leaf client pid.</summary>
            public bool TryGetSingle(int pid, out ProcessInfo info)
            {
                info = default;
                IntPtr buffer = Marshal.AllocHGlobal(BsdInfoBufferSize);
                try { return TryReadOne(pid, buffer, out info); }
                catch { info = default; return false; }
                finally { Marshal.FreeHGlobal(buffer); }
            }

            /// <summary>Per-pid libproc reads (one proc_pidinfo + one sysctl per link, no fork) -- accept-thread safe.</summary>
            public bool TryCaptureAncestors(int leafPid, int maxDepth, out List<KeyValuePair<int, ProcessInfo>> chain)
                => CaptureAncestorsCore(leafPid, maxDepth, pid => TryGetSingle(pid, out var info) ? info : (ProcessInfo?)null, out chain);

            /// <summary>Shared by ReadAll (buffer reused across every pid) and TryGetSingle (its own throwaway buffer).</summary>
            private static bool TryReadOne(int pid, IntPtr buffer, out ProcessInfo info)
            {
                info = default;
                int written = proc_pidinfo(pid, ProcPidTBsdInfo, 0, buffer, BsdInfoBufferSize);
                if (written < PpidOffset + 4) return false; // exited mid-scan / permission denied
                int ppid = Marshal.ReadInt32(buffer, PpidOffset);

                // argv[0] (via sysctl, see MacSysctlArgs) is the name source, not pbi_comm: the kernel's
                // "comm" accounting name is independently settable at runtime (e.g. via pthread_setname_np)
                // and can legitimately diverge from the executable identity -- confirmed empirically for
                // Node-hosted CLIs, whose pbi_comm showed an internal embedder version string instead of the
                // process's actual name. Falls back to pbi_comm only when args aren't available at all
                // (permission-denied, kernel threads).
                //
                // Name comes from TryGetArgv0 (the kernel's own argv[0], never re-split from the joined
                // command line): argv[0] can itself contain a literal space -- e.g. a VS Code-hosted agent's
                // helper process at "/Applications/Visual Studio Code.app/.../Code Helper (Plugin)" -- and
                // splitting the joined string on the first space would cut that in the wrong place (confirmed
                // live: it named the process "Visual"). Args (for interpreter arg extraction, which scans for
                // a path-like token rather than caring about argv[0] specifically) still uses the joined form.
                string name = MacSysctlArgs.TryGetArgv0(pid);
                string args = MacSysctlArgs.TryGetCommandLine(pid);
                if (string.IsNullOrEmpty(name)) name = ReadFixedString(buffer, CommOffset, CommMaxLen);
                if (string.IsNullOrEmpty(name)) return false;

                info = new ProcessInfo { Ppid = ppid, Name = name, Args = args };
                return true;
            }

            public string TryGetCommandLine(int pid) => MacSysctlArgs.TryGetCommandLine(pid);

            private static int[] ListAllPids()
            {
                int bytesNeeded = proc_listpids(ProcAllPids, 0, IntPtr.Zero, 0);
                if (bytesNeeded <= 0) return null;
                int bufSize = bytesNeeded + 4096;
                IntPtr buffer = Marshal.AllocHGlobal(bufSize);
                try
                {
                    int written = proc_listpids(ProcAllPids, 0, buffer, bufSize);
                    if (written <= 0) return null;
                    int count = written / sizeof(int);
                    var pids = new int[count];
                    Marshal.Copy(buffer, pids, 0, count);
                    return pids;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }

            private static string ReadFixedString(IntPtr buffer, int offset, int maxLen)
            {
                var bytes = new byte[maxLen];
                Marshal.Copy(IntPtr.Add(buffer, offset), bytes, 0, maxLen);
                int len = Array.IndexOf(bytes, (byte)0);
                if (len < 0) len = maxLen;
                return len == 0 ? null : Encoding.UTF8.GetString(bytes, 0, len);
            }
        }

        /// <summary>
        /// Lazy, no-fork command-line fetch for one pid via sysctl(CTL_KERN, KERN_PROCARGS2, pid) -- only ever
        /// called for interpreter hits (node/python/...) during a chain walk, which by definition are ancestors
        /// that outlived their descendant, so this isn't on the same tight timing budget as the leaf lookup.
        /// Layout (standard, used by ps/many OSS diagnostic tools): a leading int32 argc, then the exec path
        /// (NUL-terminated) plus NUL padding, then argc NUL-terminated argv strings, then envp (ignored).
        /// </summary>
        private static class MacSysctlArgs
        {
            private const int CtlKern = 1;
            private const int KernProcArgs2 = 49;

            [DllImport("libc", SetLastError = true)]
            private static extern int sysctl(int[] name, uint namelen, IntPtr oldp, ref IntPtr oldlenp, IntPtr newp, IntPtr newlen);

            /// <summary>Full command line, argv joined with spaces -- fine for interpreter arg extraction (which scans for a path-like token, not argv[0] itself), never for deriving a process's name (see TryGetArgv0).</summary>
            public static string TryGetCommandLine(int pid)
            {
                var argv = TryGetArgv(pid);
                return argv == null ? null : JoinArgv(argv);
            }

            /// <summary>
            /// argv[0] alone, exactly as the kernel split it -- not "the first space-delimited token of the
            /// joined command line". argv[0] can itself contain a literal space (e.g.
            /// "/Applications/Visual Studio Code.app/Contents/MacOS/Code Helper (Plugin)"), which is exactly
            /// what re-splitting the joined string on whitespace gets wrong (confirmed live: it named the
            /// process "Visual"). This is the only correct source for ProcessInfo.Name.
            /// </summary>
            public static string TryGetArgv0(int pid)
            {
                var argv = TryGetArgv(pid);
                return argv != null && argv.Count > 0 ? argv[0] : null;
            }

            private static List<string> TryGetArgv(int pid)
            {
                try
                {
                    var mib = new[] { CtlKern, KernProcArgs2, pid };
                    IntPtr len = IntPtr.Zero;
                    if (sysctl(mib, 3, IntPtr.Zero, ref len, IntPtr.Zero, IntPtr.Zero) != 0) return null;
                    int size = len.ToInt32();
                    if (size <= 4) return null;

                    IntPtr buffer = Marshal.AllocHGlobal(size);
                    try
                    {
                        IntPtr actualLen = new IntPtr(size);
                        if (sysctl(mib, 3, buffer, ref actualLen, IntPtr.Zero, IntPtr.Zero) != 0) return null;
                        int total = actualLen.ToInt32();
                        if (total < 4) return null;

                        int argc = Marshal.ReadInt32(buffer, 0);
                        if (argc <= 0) return null;

                        int offset = 4;
                        while (offset < total && Marshal.ReadByte(buffer, offset) != 0) offset++; // skip exec_path
                        while (offset < total && Marshal.ReadByte(buffer, offset) == 0) offset++;  // skip NUL padding

                        var argv = new List<string>(argc);
                        for (int i = 0; i < argc && offset < total; i++)
                        {
                            int start = offset;
                            while (offset < total && Marshal.ReadByte(buffer, offset) != 0) offset++;
                            int strLen = offset - start;
                            if (strLen > 0)
                            {
                                var bytes = new byte[strLen];
                                Marshal.Copy(IntPtr.Add(buffer, start), bytes, 0, strLen);
                                argv.Add(Encoding.UTF8.GetString(bytes));
                            }
                            offset++; // skip the NUL terminator
                        }
                        return argv.Count == 0 ? null : argv;
                    }
                    finally { Marshal.FreeHGlobal(buffer); }
                }
                catch { return null; }
            }
        }

        /// <summary>Fallback only (see MacProcessTableReader): shells out to `ps`.</summary>
        private sealed class MacPsProcessTableReader : IProcessTableReader
        {
            private static readonly Regex PsNameLinePattern = new Regex(@"^\s*(\d+)\s+(\d+)\s+(.*)$", RegexOptions.Compiled);
            private static readonly Regex PsArgsLinePattern = new Regex(@"^\s*(\d+)\s+(.*)$", RegexOptions.Compiled);
            private readonly string _psPath;

            public MacPsProcessTableReader(string psPath) { _psPath = psPath; }

            /// <summary>
            /// Two separate `ps` invocations, not one: `comm` and `args` can each contain literal spaces, and
            /// there's no way to tell where a free-form `comm` column ends and a free-form `args` column
            /// begins if they're printed on the same line. Splitting the *joined* args string on whitespace to
            /// derive a name (the previous approach) breaks exactly when argv[0] itself has a space -- e.g. a
            /// VS Code-hosted agent's helper process at ".../Visual Studio Code.app/.../Code Helper (Plugin)"
            /// got named "Visual" (confirmed live). `ps`'s own `comm` column doesn't have this problem (it's
            /// its own free-form "rest of line" match) and, unlike libproc's raw pbi_comm, was confirmed
            /// live to correctly report a process whose pbi_comm had been overridden (e.g. Node's
            /// pthread_setname_np) -- `ps` resolves comm from the executable path, not the kernel accounting name.
            /// </summary>
            public IReadOnlyDictionary<int, ProcessInfo> ReadAll()
            {
                var nameOutput = RunProcessCapturingStdout(ResolveTool(_psPath, "ps"), "-axo pid,ppid,comm", 3000);
                if (nameOutput == null) return null;

                var argsByPid = new Dictionary<int, string>();
                var argsOutput = RunProcessCapturingStdout(ResolveTool(_psPath, "ps"), "-axo pid,args", 3000);
                if (argsOutput != null)
                {
                    foreach (var line in argsOutput.Split('\n'))
                    {
                        var m = PsArgsLinePattern.Match(line);
                        if (!m.Success) continue;
                        if (!int.TryParse(m.Groups[1].Value, out int argsPid)) continue;
                        var args = m.Groups[2].Value.Trim();
                        if (args.Length > 0) argsByPid[argsPid] = args;
                    }
                }

                var result = new Dictionary<int, ProcessInfo>();
                foreach (var line in nameOutput.Split('\n'))
                {
                    var m = PsNameLinePattern.Match(line);
                    if (!m.Success) continue;
                    if (!int.TryParse(m.Groups[1].Value, out int pid)) continue;
                    if (!int.TryParse(m.Groups[2].Value, out int ppid)) continue;

                    var name = m.Groups[3].Value.Trim();
                    if (name.Length == 0) continue;

                    argsByPid.TryGetValue(pid, out var args);
                    result[pid] = new ProcessInfo { Ppid = ppid, Name = name, Args = args };
                }
                return result;
            }

            public string TryGetCommandLine(int pid)
            {
                // Defensive fallback only -- ReadAll() above already fills Args for every pid in one shot, so
                // WalkChain should never actually need this. Kept for interface completeness / test injection.
                var output = RunProcessCapturingStdout(ResolveTool(_psPath, "ps"), $"-o args= -p {pid}", 2000);
                var trimmed = output?.Trim();
                return string.IsNullOrEmpty(trimmed) ? null : trimmed;
            }

            /// <summary>
            /// Never implemented here: this reader only exists as the async ReadAll/TryGetCommandLine fork
            /// fallback. A sync, no-fork caller (the accept thread) must never reach this -- MacProcessTableReader
            /// routes TryGetSingle to libproc only and fails closed rather than falling back to this class.
            /// </summary>
            public bool TryGetSingle(int pid, out ProcessInfo info) { info = default; return false; }

            /// <summary>Same accept-thread constraint as TryGetSingle: never fork from the accept thread, so no chain capture here either.</summary>
            public bool TryCaptureAncestors(int leafPid, int maxDepth, out List<KeyValuePair<int, ProcessInfo>> chain) { chain = null; return false; }
        }
    }
}

// Producer:Betsy
