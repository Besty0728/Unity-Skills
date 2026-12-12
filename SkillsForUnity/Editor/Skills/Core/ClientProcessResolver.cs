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
    /// <summary>
    /// Identifies which AI agent CLI is behind an HTTP request by walking the client process's parent chain,
    /// for the (common) case where the agent shells out to curl/a Python script instead of going through
    /// unity_skills.py -- the request then carries no X-Agent-Id header and a generic User-Agent, so
    /// SkillsHttpServer.DetectAgent alone always reports "curl"/"Unknown".
    ///
    /// Threading model (relaxed from the usual "accept thread never blocks" rule -- see AGENTS.md and the
    /// project-lead decision recorded in <see cref="BeginResolve"/>'s doc comment): the HTTP accept thread
    /// calls <see cref="BeginResolve"/>, which *synchronously* resolves the client's TCP port to its pid and
    /// captures its ancestor chain (names + ppids + interpreter command lines, up to MaxWalkDepth; a few ms,
    /// no-fork syscalls only) -- captured up front because short-lived intermediates (Codex's
    /// codex-command-runner.exe, `cmd /c` wrappers, MSYS fork shims) routinely exit together with the client
    /// and would be reaped before any async round -- and then walks the captured chain in-memory *right
    /// there*, so the resolved identity is usually in the cache before the request even leaves the accept
    /// thread. A single dedicated background thread remains only as the fallback for walks that run past the
    /// captured depth.
    /// The synchronous part exists because a short-lived, one-shot client process (bare `curl`, no keep-alive)
    /// can fully exit and be reaped before any purely-async worker gets a chance to look it up -- once it's
    /// gone, its ppid is unrecoverable. Results land in a short-TTL cache that any thread can read back via
    /// <see cref="TryGetAgentId"/> -- in particular, the main thread re-checks it right before writing
    /// audit/telemetry (well after the skill has executed), as a second safety net on top of the synchronous capture.
    ///
    /// Approach: a denylist, not an allowlist. Walking up from the client pid, any ancestor whose name is a
    /// shell/terminal-host/system-process/curl-like tool is skipped; the first ancestor NOT on that list is
    /// reported as the agent. This means a brand-new agent CLI nobody has heard of is still correctly
    /// identified without a code change -- only the (small, stable) exclusion set needs maintaining, not a
    /// growing list of every agent that exists. Node/Python-hosted CLIs are special-cased: the interpreter's
    /// own process name (e.g. "node") is useless, so its command line is inspected instead to find the actual
    /// script/package.
    ///
    /// Every step degrades silently: an unsupported OS, a failed syscall, a permission error, or exhausting
    /// the parent chain without leaving the denylist all just mean "no answer" -- the caller keeps whatever
    /// DetectAgent (header/User-Agent) already produced. This is a best-effort analytics enrichment, never a
    /// correctness dependency.
    /// </summary>
    public static partial class ClientProcessResolver
    {
        // ===== Configuration =====

        private static string _prefEnabled;

        // Same key pattern as SkillsHttpServer/SkillInstallSyncService: includes InstanceId, so multiple
        // projects on one machine don't stomp on each other's EditorPrefs.
        internal static string PrefEnabled =>
            _prefEnabled ??= $"UnitySkills_{RegistryService.InstanceId}_ProcessAgentDetection";

        // Read by any thread (including the accept thread and the background worker) without ever touching
        // EditorPrefs off the main thread. Warmed from EditorPrefs on domain reload; the setter (main-thread
        // only -- there's no UI for it yet, see AGENTS.md task notes) keeps it in sync.
        private static volatile bool _enabledCache = true;

        [InitializeOnLoadMethod]
        private static void WarmEnabledCache()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            try { _enabledCache = EditorPrefs.GetBool(PrefEnabled, true); }
            catch { _enabledCache = true; }
        }

        /// <summary>Whether process-chain agent attribution runs. Defaults to on. Get is thread-safe; set is main-thread only.</summary>
        public static bool Enabled
        {
            get => _enabledCache;
            set
            {
                try { EditorPrefs.SetBool(PrefEnabled, value); } catch { /* best-effort */ }
                _enabledCache = value;
            }
        }

        // ===== Cache =====

        /// <summary>
        /// A tiny fixed-capacity, TTL'd, FIFO-evicted key/value cache. Pulled out as its own class (rather than
        /// inlined dictionary+queue pairs) so tests can exercise TTL expiry and eviction against a throwaway
        /// instance with an injected clock, instead of reaching into ClientProcessResolver's shared production
        /// caches (which a real, concurrently-running server may be actively reading/writing).
        /// </summary>
        internal sealed class TtlCache
        {
            private struct Entry
            {
                public string Value;
                public long ExpiresAtTicks;
            }

            private readonly ConcurrentDictionary<int, Entry> _map = new ConcurrentDictionary<int, Entry>();
            private readonly ConcurrentQueue<int> _insertionOrder = new ConcurrentQueue<int>();
            private readonly int _cap;
            private readonly long _ttlTicks;

            /// <summary>Test hook: defaults to the real clock. Swap to a fake for deterministic TTL-expiry tests.</summary>
            internal Func<long> NowTicks = () => DateTime.UtcNow.Ticks;

            public TtlCache(int cap, int ttlSeconds)
            {
                _cap = cap;
                _ttlTicks = TimeSpan.FromSeconds(ttlSeconds).Ticks;
            }

            internal int Count => _map.Count;

            public void Put(int key, string value)
            {
                var entry = new Entry { Value = value, ExpiresAtTicks = NowTicks() + _ttlTicks };
                if (_map.TryAdd(key, entry))
                {
                    _insertionOrder.Enqueue(key);
                    while (_map.Count > _cap && _insertionOrder.TryDequeue(out var oldest))
                        _map.TryRemove(oldest, out _);
                }
                else
                {
                    _map[key] = entry; // refresh value/expiry in place; eviction order keeps the original insertion slot
                }
            }

            public bool TryGet(int key, out string value)
            {
                if (_map.TryGetValue(key, out var entry) && entry.ExpiresAtTicks > NowTicks())
                {
                    value = entry.Value;
                    return true;
                }
                value = null;
                _map.TryRemove(key, out _); // lazy cleanup; harmless if another thread already removed/replaced it
                return false;
            }
        }

        private const int CacheTtlSeconds = 60;
        private const int PortCacheCap = 256;
        private const int PidCacheCap = 128;

        private static readonly TtlCache _portCache = new TtlCache(PortCacheCap, CacheTtlSeconds);

        // Backfilled with every pid walked on a successful resolution (not just the leaf), so a recurring
        // intermediate ancestor (e.g. the same long-lived agent process spawning many short curl calls) or a
        // recurring leaf (a client that reconnects with a new port each time but is the same OS process)
        // resolves instantly next time, without a fresh syscall round or -- on Windows -- a repeat PEB read.
        // Keyed by pid alone (no start-time): the 60s TTL already bounds PID-reuse risk to a small window, and
        // this is a best-effort analytics field, not worth extra P/Invoke plumbing to close that window entirely.
        private static readonly TtlCache _pidCache = new TtlCache(PidCacheCap, CacheTtlSeconds);

        /// <summary>Non-blocking cache lookup, safe from any thread. Used both as an early hint and as the final attribution check right before a telemetry/audit write.</summary>
        public static bool TryGetAgentId(int remotePort, out string agentId) => _portCache.TryGet(remotePort, out agentId);

        // ===== Background worker =====

        // A short window to batch near-simultaneous BeginResolve async-continuation calls into one round --
        // matters most for the ps fallback (a real fork per round); the primary libproc ancestor-table read
        // is fast enough that this barely matters either way. Only affects the *async* remainder of the walk
        // (ancestors, which are long-lived) -- the time-critical leaf capture is synchronous, see BeginResolve.
        private const int CoalesceDelayMs = 3;
        private const int IdleSweepMs = 1000;    // periodic wake even without new work, so Shutdown is noticed promptly
        internal const int MaxWalkDepth = 8;

        /// <summary>An async continuation queued by BeginResolve after it has already (synchronously) captured the leaf pid and its ancestor chain.</summary>
        private readonly struct PendingWalk
        {
            public readonly int LeafPid;
            public readonly int LeafPpid;
            /// <summary>
            /// The leaf's ancestor chain (parent, grandparent, ...; pid -> name/ppid[/args]) captured
            /// synchronously at accept time. Short-lived intermediates (Codex's codex-command-runner.exe,
            /// `cmd /c` wrappers, MSYS fork shims) routinely exit together with a one-shot curl client, so by
            /// the async round -- even a few ms later -- they can already be reaped and an un-captured walk
            /// dead-ends into "no answer". ResolveRound overlays these onto the fresh table before walking.
            /// Null when the capture was unavailable (platform unsupported, or the leaf had no parent).
            /// </summary>
            public readonly List<KeyValuePair<int, ProcessInfo>> CapturedChain;
            public PendingWalk(int leafPid, int leafPpid, List<KeyValuePair<int, ProcessInfo>> capturedChain) { LeafPid = leafPid; LeafPpid = leafPpid; CapturedChain = capturedChain; }
        }

        private static readonly ConcurrentDictionary<int, PendingWalk> _pendingWalks = new ConcurrentDictionary<int, PendingWalk>();
        private static readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private static Thread _worker;
        private static readonly object _workerLock = new object();
        private static volatile bool _shutdown;

        /// <summary>
        /// Accept-thread entry point. Synchronously resolves remotePort -> client pid -> that pid's own
        /// ppid+name, and -- if the leaf alone can't classify the agent -- captures the ancestor chain
        /// (bounded, no-fork) and walks it in-memory, still synchronously. Only a walk that runs past the
        /// captured depth is queued to the background worker.
        ///
        /// The synchronous part is not optional: a short-lived, one-shot client process (bare `curl`, no
        /// keep-alive) can fully exit and be reaped within single-digit ms, well before an async background
        /// worker (even one with zero coalescing delay) would get to read the connection/process tables. Once
        /// the process is gone, its ppid is unrecoverable -- there's no "try again later." So remotePort -> pid
        /// -> ppid has to happen right here, before returning to the caller.
        ///
        /// Bounded to the no-fork platform readers only (empirically ~4-5ms worst case for the connection scan
        /// on the dev machine, plus one or two syscalls for the leaf's own info; the unclassified-leaf path
        /// additionally pays one ancestor-chain capture -- a single Toolhelp32 snapshot on Windows, cheap
        /// per-pid reads on mac/Linux, plus ~1ms per interpreter ancestor for the eager command-line read) --
        /// IConnectionTableReader/IProcessTableReader's sync methods never fall back to spawning lsof/ps
        /// (that would cost 50-90ms of fork overhead from Unity Editor's own large address space, blowing the
        /// accept thread's budget many times over). Any failure or unavailability degrades immediately and
        /// silently to the header/UA guess.
        /// </summary>
        public static void BeginResolve(int remotePort, int serverPort)
        {
            if (!_enabledCache || remotePort <= 0 || serverPort <= 0)
                return;
            if (_portCache.TryGet(remotePort, out _))
                return; // keep-alive reuse (e.g. a Python client's requests.Session) -- already known

            try
            {
                // Timed at Verbose level only -- silent by default, but the number that matters if this ever
                // needs re-diagnosing: empirically 1-4ms end to end on the dev machine (mac, libproc), well
                // under the accept thread's relaxed-but-still-real budget (see class doc).
                var sw = System.Diagnostics.Stopwatch.StartNew();
                if (!ConnectionReader.TryFindClientPid(remotePort, serverPort, out int leafPid))
                {
                    SkillsLogger.LogVerbose($"ClientProcessResolver: sync connection lookup miss after {sw.ElapsedMilliseconds}ms");
                    return; // connection already closed, or platform unsupported -- no retry, keep the header/UA guess
                }
                if (leafPid == CurrentProcessId)
                {
                    _portCache.Put(remotePort, SelfTestAgentId);
                    return;
                }
                if (_pidCache.TryGet(leafPid, out var cachedLeaf))
                {
                    _portCache.Put(remotePort, cachedLeaf);
                    return;
                }

                if (!ProcessReader.TryGetSingle(leafPid, out var leafInfo))
                {
                    SkillsLogger.LogVerbose($"ClientProcessResolver: sync single-pid lookup miss after {sw.ElapsedMilliseconds}ms");
                    return; // pid exited between the two syscalls, or platform unsupported
                }

                // A one-entry table makes WalkChain evaluate exactly the leaf (self-pid/pid-cache/interpreter/
                // denylist checks, all already-tested logic) and naturally return null the moment it needs an
                // ancestor this table doesn't have -- no separate leaf-classification logic to duplicate or drift.
                var leafOnlyTable = new Dictionary<int, ProcessInfo> { [leafPid] = leafInfo };
                var immediate = WalkChainCore(leafPid, leafOnlyTable, ProcessReader.TryGetCommandLine, _pidCache.TryGet).Confident;
                if (immediate != null)
                {
                    _portCache.Put(remotePort, immediate);
                    _pidCache.Put(leafPid, immediate);
                    SkillsLogger.LogVerbose($"ClientProcessResolver: sync capture resolved '{immediate}' in {sw.ElapsedMilliseconds}ms");
                    return;
                }

                // Leaf alone didn't resolve (denylisted, or an interpreter whose args didn't extract) -- the
                // rest of the chain is long-lived and safe to walk asynchronously without racing an exit.
                if (leafInfo.Ppid <= 0 || leafInfo.Ppid == leafPid)
                {
                    return; // no parent to continue to -- dead end
                }

                // Capture the whole ancestor chain NOW, on the accept thread: intermediates like Codex's
                // codex-command-runner.exe or a `cmd /c curl` wrapper exit together with the short-lived
                // client, so by the async round (a few ms later) entire links of the chain can already be
                // reaped. One bounded read (single snapshot on Windows, cheap per-pid reads on mac/Linux),
                // only on this unclassified-leaf path -- leaves that classify immediately never pay for it.
                List<KeyValuePair<int, ProcessInfo>> capturedChain = null;
                try { ProcessReader.TryCaptureAncestors(leafPid, MaxWalkDepth, out capturedChain); }
                catch { capturedChain = null; /* best-effort: the async walk simply starts blind, as before */ }

                // The captured chain is fully in-memory, so walk it RIGHT HERE (microseconds, no syscalls):
                // resolving before returning to the accept loop means the request job's early RefineAgentId,
                // the console line, and the audit entry all see the real agent instead of racing the
                // background worker and printing the header/UA guess for single-digit-ms skills. The async
                // round below remains as the fallback for a walk that ran past the captured depth.
                if (capturedChain != null && capturedChain.Count > 0)
                {
                    var syncTable = new Dictionary<int, ProcessInfo>(capturedChain.Count + 1) { [leafPid] = leafInfo };
                    foreach (var c in capturedChain)
                        syncTable[c.Key] = c.Value;
                    var walked = WalkChainCore(leafPid, syncTable, ProcessReader.TryGetCommandLine, _pidCache.TryGet);
                    var resolvedSync = walked.Confident ?? walked.Tentative;
                    if (resolvedSync != null)
                    {
                        _portCache.Put(remotePort, resolvedSync);
                        // A tentative (script-stem) identity is only pinned to the leaf: caching it on the shell
                        // above would relabel every later request from that shell after the script.
                        if (walked.Confident != null)
                            foreach (var vp in walked.VisitedPids) _pidCache.Put(vp, resolvedSync);
                        else
                            _pidCache.Put(leafPid, resolvedSync);
                        SkillsLogger.LogVerbose($"ClientProcessResolver: chain-walk resolved '{resolvedSync}' synchronously in {sw.ElapsedMilliseconds}ms");
                        return;
                    }
                }

                SkillsLogger.LogVerbose($"ClientProcessResolver: sync capture done in {sw.ElapsedMilliseconds}ms, queuing async continuation from ppid={leafInfo.Ppid}");
                if (_pendingWalks.TryAdd(remotePort, new PendingWalk(leafPid, leafInfo.Ppid, capturedChain)))
                {
                    EnsureWorkerStarted();
                    _wake.Set();
                }
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose("ClientProcessResolver: synchronous leaf capture failed: " + ex.Message);
                // degrade silently -- caller keeps the header/UA fallback
            }
        }

        private static void EnsureWorkerStarted()
        {
            if (_worker != null && _worker.IsAlive)
                return;
            lock (_workerLock)
            {
                if (_worker != null && _worker.IsAlive)
                    return;
                _shutdown = false;
                _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "UnitySkills-ProcessResolver" };
                _worker.Start();
            }
        }

        private static void WorkerLoop()
        {
            while (!_shutdown)
            {
                _wake.WaitOne(IdleSweepMs);
                if (_shutdown) break;
                if (_pendingWalks.IsEmpty) continue;

                Thread.Sleep(CoalesceDelayMs);
                if (_shutdown) break;

                try { ResolveRound(); }
                catch { /* never let a bad round kill the worker; next round starts clean */ }
            }
        }

        /// <summary>
        /// Walks the *remainder* of each pending chain, from the leaf's already-captured ppid upward. No
        /// connection-table read here at all -- BeginResolve already did the only time-critical lookup
        /// synchronously; every pid this round touches is a long-lived ancestor, so the ps/Toolhelp32 fork
        /// fallback inside ProcessReader.ReadAll() is an acceptable cost here (unlike on the accept thread).
        /// </summary>
        private static void ResolveRound()
        {
            var pending = new List<KeyValuePair<int, PendingWalk>>(_pendingWalks);
            if (pending.Count == 0) return;

            IReadOnlyDictionary<int, ProcessInfo> processTable;
            try { processTable = ProcessReader.ReadAll(); }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose("ClientProcessResolver: process table read failed: " + ex.Message);
                processTable = null;
            }


            foreach (var kv in pending)
            {
                int remotePort = kv.Key;
                var walk = kv.Value;
                _pendingWalks.TryRemove(remotePort, out _);
                if (processTable == null) continue; // degrade -- caller keeps the header/UA fallback

                // Overlay the accept-time ancestor capture onto the fresh table: any link that has since
                // exited (short-lived intermediates die with the client) still resolves from its captured
                // name/ppid, while live entries (fresher, and the only source the lazy command-line fetcher
                // can work with) cover everything else. Captured entries win on ancestry -- ppid/name are
                // immutable post-accept, and the capture predates any PID reuse.
                IReadOnlyDictionary<int, ProcessInfo> tableForWalk = processTable;
                if (walk.CapturedChain != null && walk.CapturedChain.Count > 0)
                {
                    var merged = new Dictionary<int, ProcessInfo>(processTable.Count + walk.CapturedChain.Count);
                    foreach (var captured in walk.CapturedChain)
                        merged[captured.Key] = captured.Value;
                    foreach (var live in processTable)
                        if (!merged.ContainsKey(live.Key))
                            merged[live.Key] = live.Value;
                    tableForWalk = merged;
                }

                var walked = WalkChainCore(walk.LeafPpid, tableForWalk, ProcessReader.TryGetCommandLine, _pidCache.TryGet);
                var agentId = walked.Confident ?? walked.Tentative;
                if (agentId == null) continue;

                _portCache.Put(remotePort, agentId);
                _pidCache.Put(walk.LeafPid, agentId); // backfill the original leaf too, in case it recurs
                if (walked.Confident != null)
                    foreach (var vp in walked.VisitedPids)
                        _pidCache.Put(vp, agentId);
            }
        }

        /// <summary>Stops the background worker before a domain reload. Cache state is allowed to be lost -- it's cheap to rebuild.</summary>
        internal static void Shutdown()
        {
            _shutdown = true;
            _wake.Set();
            try { _worker?.Join(200); } catch { /* best-effort */ }
        }

        // ===== Chain walk =====

        /// <summary>Signature for a pid->agentId cache lookup, injected into <see cref="WalkChain"/> so tests can supply an isolated fake instead of touching the shared production pid cache.</summary>
        internal delegate bool PidLookup(int pid, out string agentId);

        /// <summary>
        /// Fixed identity for SkillsHttpServer's own loopback self-test probe (UA "UnitySkills-SelfTest"), which
        /// connects to the server FROM the Unity Editor process itself. Without this short-circuit, WalkChain
        /// would see the client pid == Unity's own pid, and -- since "Unity" isn't on the denylist -- report the
        /// agent as "Unity", which is misleading noise in analytics for a liveness probe that isn't an AI agent at all.
        /// </summary>
        internal const string SelfTestAgentId = "UnitySelfTest";

        /// <summary>The running Unity Editor's own pid, computed once. Exposed so WalkChain's optional override can be tested without touching this.</summary>
        internal static readonly int CurrentProcessId = System.Diagnostics.Process.GetCurrentProcess().Id;

        /// <summary>
        /// Walks from the client's own pid up its parent chain (denylist-driven, see class docs), returning the
        /// resolved display agentId, or null if the chain was exhausted (root/depth cap) without leaving the
        /// denylist -- callers must keep whatever header/User-Agent guess they already had in that case.
        /// <paramref name="pidCacheLookup"/> is optional; production passes the shared pid cache, tests can pass
        /// a fake (or omit it) to exercise the walk in isolation. <paramref name="selfPid"/> defaults to the real
        /// Unity process id; tests override it to exercise the self-test short-circuit without needing to fake the
        /// actual current pid.
        /// </summary>
        internal static string WalkChain(int leafPid, IReadOnlyDictionary<int, ProcessInfo> table, Func<int, string> commandLineFetcher, out List<int> visitedPids, PidLookup pidCacheLookup = null, int? selfPid = null)
        {
            var result = WalkChainCore(leafPid, table, commandLineFetcher, pidCacheLookup, selfPid);
            visitedPids = result.VisitedPids;
            return result.Confident ?? result.Tentative;
        }

        /// <summary>
        /// Outcome of one chain walk. <see cref="Confident"/> is an identity the walk is sure of: a plain
        /// non-denylisted process, a node_modules package, or a script whose stem is in the display map.
        /// <see cref="Tentative"/> is the stem of an unrecognized script an interpreter was running -- kept
        /// only as a last resort, because the tool that launched the interpreter (Claude Code running
        /// `python3 my_tool.py`) is the real agent, not the script. It is reported however the walk ended --
        /// including a chain that breaks at an unreadable/stale ancestor, which on Windows is the normal case
        /// (explorer.exe's ppid is a long-gone userinit) -- and the leaf-only sync probe in BeginResolve,
        /// which cannot see the launcher yet, simply ignores it.
        /// </summary>
        internal struct WalkResult
        {
            public string Confident;
            public string Tentative;
            public List<int> VisitedPids;
        }

        internal static WalkResult WalkChainCore(int leafPid, IReadOnlyDictionary<int, ProcessInfo> table, Func<int, string> commandLineFetcher, PidLookup pidCacheLookup = null, int? selfPid = null)
        {
            var result = new WalkResult { VisitedPids = new List<int>() };
            var visitedPids = result.VisitedPids;

            if (leafPid == (selfPid ?? CurrentProcessId))
            {
                result.Confident = SelfTestAgentId;
                return result;
            }

            if (table == null) return result;

            var seen = new HashSet<int>();
            int current = leafPid;
            string tentative = null;

            for (int depth = 0; depth < MaxWalkDepth; depth++)
            {
                if (!table.TryGetValue(current, out var info)) break;
                if (!seen.Add(current)) break; // cycle guard
                visitedPids.Add(current);

                // A previously-resolved ancestor (or the leaf itself, for a client that reconnects with a new
                // port each time but is the same long-lived process) short-circuits the rest of the walk.
                if (pidCacheLookup != null && pidCacheLookup(current, out var cachedAgent))
                {
                    result.Confident = cachedAgent;
                    return result;
                }

                var name = NormalizeProcessName(info.Name);
                if (IsInterpreter(name))
                {
                    var args = info.Args ?? commandLineFetcher?.Invoke(current);
                    var extracted = TryExtractFromArgs(args, out var isPackage);
                    // NormalizeDisplayName also sanitizes for telemetry -- a token that survives extraction but
                    // sanitizes down to nothing (garbage/non-ASCII process name) is treated the same as a failed
                    // extraction: keep climbing rather than reporting a hollow identity.
                    var normalized = extracted != null ? NormalizeDisplayName(extracted) : null;
                    if (normalized != null)
                    {
                        if (isPackage || IsMappedDisplayName(extracted))
                        {
                            result.Confident = normalized;
                            return result;
                        }
                        // An unrecognized script stem: remember the outermost one and keep climbing for the
                        // tool that launched it.
                        tentative = normalized;
                    }
                }
                else if (IsLanguageServerHost(name))
                {
                    if (tentative == null)
                    {
                        var args = info.Args ?? commandLineFetcher?.Invoke(current);
                        var ideHint = TryExtractLanguageServerIdeName(args);
                        if (ideHint != null)
                            tentative = ideHint;
                    }
                }
                else if (!IsDenylisted(name))
                {
                    var normalized = NormalizeDisplayName(name);
                    if (normalized != null)
                    {
                        result.Confident = normalized;
                        return result;
                    }
                    // Sanitize wiped an otherwise-plausible agent name -- inconclusive, not "found nothing at all"; keep climbing.
                }

                if (info.Ppid <= 0 || info.Ppid == current)
                    break;
                current = info.Ppid;
            }

            result.Tentative = tentative;
            return result;
        }

        /// <summary>
        /// Shared core for the platform readers' TryCaptureAncestors: walks ppid links upward from
        /// <paramref name="leafPid"/> via <paramref name="lookup"/> (a snapshot-table lookup on Windows, a
        /// per-pid read on mac/Linux), collecting up to <paramref name="maxDepth"/> ancestors. Cycle-safe;
        /// stops at the first unreadable/parent-less link. Returns false only when even the leaf can't be
        /// read -- an empty-but-valid chain (leaf has no ancestors) still returns true with an empty list.
        /// </summary>
        private static bool CaptureAncestorsCore(int leafPid, int maxDepth, Func<int, ProcessInfo?> lookup, out List<KeyValuePair<int, ProcessInfo>> chain)
        {
            chain = null;
            var leaf = lookup(leafPid);
            if (leaf == null) return false;

            var result = new List<KeyValuePair<int, ProcessInfo>>();
            var seen = new HashSet<int> { leafPid };
            int current = leaf.Value.Ppid;
            while (current > 0 && seen.Add(current) && result.Count < maxDepth)
            {
                var info = lookup(current);
                if (info == null) break;
                result.Add(new KeyValuePair<int, ProcessInfo>(current, info.Value));
                if (info.Value.Ppid <= 0 || info.Value.Ppid == current) break;
                current = info.Value.Ppid;
            }

            chain = result;
            return true;
        }


        // ===== Static lookup tables (kept in main partial for deterministic static init) =====

        // is deliberately NOT a list of known agents: any CLI not on this list is assumed to be the agent, so a
        // brand-new tool is recognized without touching this file. Case-insensitive, matched after stripping
        // any path/extension/leading "-" (login shells report as "-zsh").
        private static readonly HashSet<string> _denylistExact = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // shells
            "sh", "bash", "zsh", "fish", "dash", "csh", "tcsh", "ksh", "cmd", "powershell", "pwsh", "conhost", "windowsterminal", "openconsole",
            // HTTP / process-launching tools
            "curl", "wget", "httpie", "http", "xargs", "env", "sudo", "timeout", "script",
            // terminal hosts -- these sit *above* the agent in the chain in the normal case, so the walk stops
            // at the agent and never reaches them; they only matter when a user runs curl by hand with no
            // agent in the chain at all, where excluding them lets the walk run out and fall back to the
            // header/UA guess instead of misreporting the terminal itself as an "agent" in /analytics.
            "terminal", "iterm2", "alacritty", "kitty", "wezterm", "hyper", "login", "screen",
            "warp", "ghostty", "tabby", "rio", "zellij", "konsole", "xterm",
            // system
            "launchd", "init", "systemd", "explorer", "services", "svchost", "winlogon", "userinit",
            // build tools / package managers / process-launching middlemen -- npm/npx/yarn/pnpm in particular
            // routinely wrap the actual agent CLI (`npx @some/agent-cli`), so excluding them and continuing
            // upward/downward the chain is exactly what surfaces the real wrapped tool.
            "make", "cmake", "npm", "npx", "yarn", "pnpm", "git", "ssh", "sshd", "nohup", "direnv", "watchexec", "just", "task", "uv", "uvx", "pipx",
            // Codeium-derived IDE agent hosts (newer builds drop the platform suffix and ship plain language_server.exe)
            "language_server", "language-server",
        };

        // Interpreters get special handling: their own process name is useless, so their command line is
        // inspected for a script/package path instead of being treated as a plain denylist skip.
        private static readonly HashSet<string> _interpreters = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "node", "python", "python3", "deno", "bun", "dotnet", "java", "ruby", "perl", "electron",
        };

        // `-p`/`--print` is inline code only for the JS runtimes; for `java -p <modulepath>` / `dotnet run -p` it is a path argument.
        private static readonly string[] _jsOnlyInlineCodeFlags = { "-p", "--print" };
        private static readonly HashSet<string> _jsRuntimes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "node", "bun", "deno" };

        // Cosmetic only -- maps a raw process/package token to the exact agentId strings
        // SkillsHttpServer._agentKeywords already uses, so the same agent doesn't split into two rows in
        // analytics. An entry missing here is harmless: the agent is still correctly detected, just shown
        // under its raw (capitalized) name instead of a friendly one -- new agents need no code change here.
        internal static readonly (string token, string agentId)[] DisplayNameMap =
        {
            ("claude", "ClaudeCode"), ("claude-code", "ClaudeCode"),
            ("codex", "Codex"),
            // The Codex CLI (npm @openai/codex) and the standalone Codex app both run shell commands through
            // these bundled helper binaries instead of codex.exe directly -- the walk hits them first.
            ("codex-command-runner", "Codex"), ("codex-code-mode-host", "Codex"),
            ("cursor", "Cursor"),
            ("antigravity", "Antigravity"), ("agy", "Antigravity"), // agy = Antigravity CLI's actual binary name (Go/Mach-O, confirmed live)
            ("antigravity ide", "Antigravity"), // the Windows IDE's main exe is literally "Antigravity IDE.exe"
            ("opencode", "OpenCode"),
            ("kimi", "KimiCode"), ("kimi-code", "KimiCode"),
            ("windsurf", "Windsurf"),
            ("trae", "Trae"),
            ("cline", "Cline"),
            ("augment", "Augment"), ("auggie", "Augment"), // auggie = Augment CLI's actual binary name
            // "q" deliberately NOT mapped: a single-letter token is the highest-risk entry a denylist-driven
            // walk can have -- any unrelated process happening to be named "q" would get labeled AmazonQ. The
            // actual amazon-q-developer-cli binary name (q vs qchat) couldn't be confirmed against a
            // definitive source, so this drops to the safe (if unglamorous) "Q" capitalize fallback instead of
            // risking a wrong match. "amazon-q" (the unambiguous full name) stays mapped.
            ("amazon-q", "AmazonQ"),
            ("code", "VSCode"),
            ("gemini", "GeminiCLI"),
            ("aider", "Aider"),
            ("amp", "Amp"),
            ("goose", "Goose"),
            ("droid", "Droid"),
            ("qwen", "QwenCode"),
            ("crush", "Crush"), // charmbracelet/crush -- confirmed via GitHub releases
            ("plandex", "Plandex"), ("pdx", "Plandex"), // confirmed via repo README + releases (both names in real use)
            ("cn", "Continue"), // npm @continuedev/cli bin=["cn"] -- not "continue"
            ("copilot", "CopilotCLI"), // npm @github/copilot bin=["copilot"] -- not "gh copilot"
            ("cb", "Codebuff"), ("codebuff", "Codebuff"), // npm codebuff bin=["cb","codebuff"]
        };


        private static readonly Regex UnsafeTelemetryChars = new Regex(@"[^A-Za-z0-9\-_.]", RegexOptions.Compiled);

        // ===== Injectable platform layer =====

        internal struct ProcessInfo
        {
            public int Ppid;
            public string Name;
            // Full command line when cheaply available from the same batch read as the rest of the table
            // (mac/Linux); null on platforms where fetching it per-process is expensive (Windows), in which
            // case it's fetched lazily via IProcessTableReader.TryGetCommandLine only for interpreter hits.
            public string Args;
        }

        internal interface IConnectionTableReader
        {
            /// <summary>
            /// Synchronous, targeted lookup for exactly one client (remote) port -- called from the accept
            /// thread, so it must stay in the low single-digit ms. No-fork implementations only: never falls
            /// back to spawning lsof/ps (that would blow the accept-thread's budget). Returns false when
            /// unavailable (platform unsupported, syscall failure) or the port isn't found (connection
            /// already closed) -- either way the caller degrades straight to the header/UA guess, no retry.
            /// </summary>
            bool TryFindClientPid(int remotePort, int serverPort, out int pid);
        }

        internal interface IProcessTableReader
        {
            /// <summary>
            /// Snapshot of every process's parent pid + name (+ args, where cheaply available). Null on
            /// failure. Async-worker-only: a fork fallback (ps) is acceptable here, since by the time this
            /// runs the pids being looked up are long-lived ancestors, not the short-lived leaf.
            /// </summary>
            IReadOnlyDictionary<int, ProcessInfo> ReadAll();

            /// <summary>Lazy per-pid command-line fetch, for platforms where ReadAll() can't cheaply include it. Null on failure.</summary>
            string TryGetCommandLine(int pid);

            /// <summary>
            /// Synchronous, single-pid ppid+name lookup -- called from the accept thread for the leaf client
            /// pid only, so it must stay in the low single-digit ms. No-fork implementations only (same
            /// constraint as <see cref="IConnectionTableReader.TryFindClientPid"/>). Returns false when unavailable.
            /// </summary>
            bool TryGetSingle(int pid, out ProcessInfo info);

            /// <summary>
            /// Captures the leaf's ancestor chain (parent, grandparent, ... up to <paramref name="maxDepth"/>
            /// levels, excluding the leaf itself) in one pass, for accept-thread use when the leaf alone can't
            /// classify the client. This exists because short-lived intermediates (Codex's
            /// codex-command-runner.exe, `cmd /c` wrappers, MSYS fork shims) routinely exit together with a
            /// one-shot curl client -- every link captured here stays resolvable even after the process is
            /// reaped. Cost must stay in the same order as one <see cref="TryGetSingle"/> call: Windows does it
            /// with a single Toolhelp32 snapshot (its TryGetSingle pays a full enumeration anyway), mac/Linux
            /// with cheap per-pid no-fork reads. Returns false (chain null) when unavailable.
            /// </summary>
            bool TryCaptureAncestors(int leafPid, int maxDepth, out List<KeyValuePair<int, ProcessInfo>> chain);
        }

        internal static IConnectionTableReader ConnectionReader = CreateDefaultConnectionReader();
        internal static IProcessTableReader ProcessReader = CreateDefaultProcessReader();

        private static IConnectionTableReader CreateDefaultConnectionReader()
        {
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return new WindowsConnectionTableReader();
                if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return new MacLibProcConnectionTableReader();
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return new LinuxConnectionTableReader();
            }
            catch { /* fall through to the inert reader */ }
            return new NullConnectionTableReader();
        }

        private static IProcessTableReader CreateDefaultProcessReader()
        {
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return new WindowsProcessTableReader();
                if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return new MacProcessTableReader();
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return new LinuxProcessTableReader();
            }
            catch { /* fall through to the inert reader */ }
            return new NullProcessTableReader();
        }

        private sealed class NullConnectionTableReader : IConnectionTableReader
        {
            public bool TryFindClientPid(int remotePort, int serverPort, out int pid) { pid = 0; return false; }
        }

        private sealed class NullProcessTableReader : IProcessTableReader
        {
            public IReadOnlyDictionary<int, ProcessInfo> ReadAll() => null;
            public string TryGetCommandLine(int pid) => null;
            public bool TryGetSingle(int pid, out ProcessInfo info) { info = default; return false; }
            public bool TryCaptureAncestors(int leafPid, int maxDepth, out List<KeyValuePair<int, ProcessInfo>> chain) { chain = null; return false; }
        }

    }
}

// Producer:Betsy
