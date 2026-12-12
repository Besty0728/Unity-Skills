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
        // ===== Linux =====

        /// <summary>Pure /proc/net/tcp(+tcp6) parsing + fd inode reverse-lookup -- no forking, per AGENTS.md's zero-Unity-API/zero-blocking-syscall preference for the accept-thread-adjacent worker.</summary>
        private sealed class LinuxConnectionTableReader : IConnectionTableReader
        {
            public bool TryFindClientPid(int remotePort, int serverPort, out int pid)
            {
                pid = 0;
                long inode = FindClientInode("/proc/net/tcp", remotePort, serverPort);
                if (inode < 0) inode = FindClientInode("/proc/net/tcp6", remotePort, serverPort);
                if (inode < 0) return false; // connection already closed, or never existed

                string[] procDirs;
                try { procDirs = Directory.GetDirectories("/proc"); }
                catch { return false; }

                foreach (var dir in procDirs)
                {
                    var pidStr = Path.GetFileName(dir);
                    if (!int.TryParse(pidStr, out int candidatePid)) continue;

                    string[] fds;
                    try { fds = Directory.GetFiles(Path.Combine(dir, "fd")); }
                    catch { continue; } // permission denied / process exited mid-scan

                    foreach (var fd in fds)
                    {
                        string target;
                        try { target = ResolveSymlink(fd); }
                        catch { continue; }
                        if (target == null || !target.StartsWith("socket:[", StringComparison.Ordinal)) continue;

                        var inodeStr = target.Substring(8, target.Length - 9);
                        if (long.TryParse(inodeStr, out long fdInode) && fdInode == inode)
                        {
                            pid = candidatePid;
                            return true;
                        }
                    }
                }
                return false;
            }

            /// <summary>Finds the inode of the row whose local port is remotePort and remote port is serverPort -- the client's own socket. -1 if not found.</summary>
            private static long FindClientInode(string path, int remotePort, int serverPort)
            {
                string[] lines;
                try { lines = File.ReadAllLines(path); }
                catch { return -1; }

                for (int i = 1; i < lines.Length; i++) // line 0 is the header
                {
                    var fields = lines[i].Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length < 10) continue;

                    var localParts = fields[1].Split(':');
                    var remParts = fields[2].Split(':');
                    if (localParts.Length != 2 || remParts.Length != 2) continue;
                    if (fields[3] != "01") continue; // TCP_ESTABLISHED

                    if (!int.TryParse(localParts[1], System.Globalization.NumberStyles.HexNumber, null, out int localPort)) continue;
                    if (localPort != remotePort) continue;
                    if (!int.TryParse(remParts[1], System.Globalization.NumberStyles.HexNumber, null, out int remPort)) continue;
                    if (remPort != serverPort) continue;
                    if (!long.TryParse(fields[9], out long inode)) continue;

                    return inode;
                }
                return -1;
            }

            [DllImport("libc", SetLastError = true)]
            private static extern int readlink(string path, byte[] buffer, int bufferSize);

            private static string ResolveSymlink(string path)
            {
                // .NET Core's FileSystemInfo.LinkTarget would be the natural fit, but the Unity-bundled Mono
                // runtime doesn't expose it -- P/Invoke readlink(2) directly instead (still zero forking).
                try
                {
                    var buffer = new byte[4096];
                    int len = readlink(path, buffer, buffer.Length);
                    return len > 0 ? Encoding.UTF8.GetString(buffer, 0, len) : null;
                }
                catch { return null; }
            }
        }

        private sealed class LinuxProcessTableReader : IProcessTableReader
        {
            public IReadOnlyDictionary<int, ProcessInfo> ReadAll()
            {
                string[] procDirs;
                try { procDirs = Directory.GetDirectories("/proc"); }
                catch { return null; }

                var result = new Dictionary<int, ProcessInfo>();
                foreach (var dir in procDirs)
                {
                    var pidStr = Path.GetFileName(dir);
                    if (!int.TryParse(pidStr, out int pid)) continue;

                    int ppid = ReadPpid(pid);
                    if (ppid < 0) continue; // process already gone

                    if (!TryReadNameAndArgs(pid, out var name, out var args)) continue;
                    result[pid] = new ProcessInfo { Ppid = ppid, Name = name, Args = args };
                }
                return result;
            }

            public string TryGetCommandLine(int pid)
            {
                var argv = ReadArgv(pid);
                return argv == null ? null : JoinArgv(argv);
            }

            /// <summary>Single-pid read (a few small file opens, no fork) -- safe to call synchronously from the accept thread for the leaf client pid.</summary>
            public bool TryGetSingle(int pid, out ProcessInfo info)
            {
                info = default;
                int ppid = ReadPpid(pid);
                if (ppid < 0) return false;
                if (!TryReadNameAndArgs(pid, out var name, out var args)) return false;

                info = new ProcessInfo { Ppid = ppid, Name = name, Args = args };
                return true;
            }

            /// <summary>Per-pid /proc reads (a few small file opens per link, no fork) -- accept-thread safe.</summary>
            public bool TryCaptureAncestors(int leafPid, int maxDepth, out List<KeyValuePair<int, ProcessInfo>> chain)
                => CaptureAncestorsCore(leafPid, maxDepth, pid => TryGetSingle(pid, out var info) ? info : (ProcessInfo?)null, out chain);

            /// <summary>
            /// Name comes from argv[0] straight out of the NUL-split array, never from re-splitting the
            /// space-joined Args on whitespace: argv[0] can itself contain a literal space (e.g.
            /// "/opt/Visual Studio Code/code"), which a naive first-space split would cut in the wrong place.
            /// argv[0] from cmdline (unbounded) is preferred over comm/status Name: (both truncated to
            /// TASK_COMM_LEN=15 chars); ReadComm is only reached when cmdline is empty (e.g. a kernel thread),
            /// where there's no argv[0] to prefer over it anyway.
            /// </summary>
            private static bool TryReadNameAndArgs(int pid, out string name, out string args)
            {
                var argv = ReadArgv(pid);
                if (argv != null)
                {
                    name = argv[0];
                    args = JoinArgv(argv);
                    return true;
                }
                name = ReadComm(pid);
                args = null;
                return name != null;
            }

            /// <summary>Raw NUL-separated argv, split before anything joins the pieces back together. Null on failure/empty (e.g. a kernel thread).</summary>
            private static string[] ReadArgv(int pid)
            {
                try
                {
                    var bytes = File.ReadAllBytes($"/proc/{pid}/cmdline");
                    if (bytes.Length == 0) return null;
                    var argv = Encoding.UTF8.GetString(bytes).Split('\0').Where(s => s.Length > 0).ToArray();
                    return argv.Length == 0 ? null : argv;
                }
                catch { return null; }
            }

            private static int ReadPpid(int pid)
            {
                try
                {
                    foreach (var line in File.ReadLines($"/proc/{pid}/status"))
                    {
                        if (!line.StartsWith("PPid:", StringComparison.Ordinal)) continue;
                        var value = line.Substring(5).Trim();
                        return int.TryParse(value, out int ppid) ? ppid : -1;
                    }
                }
                catch { /* process exited mid-read */ }
                return -1;
            }

            private static string ReadComm(int pid)
            {
                try { return File.ReadAllText($"/proc/{pid}/comm").Trim(); }
                catch { return null; }
            }
        }

    }
}

// Producer:Betsy
