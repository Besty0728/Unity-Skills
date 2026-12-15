using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using UnityEditor;
using UnitySkills.Internal;
using UnityEditor.Compilation;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    public static partial class SkillsHttpServer
    {
        public static void Start(int preferredPort = 0, bool fallbackToAuto = false)
        {
            if (_isRunning)
            {
                SkillsLogger.LogVerbose($"Server already running at {_prefix}");
                return;
            }

            try
            {
                HookUpdateLoop();
                _mainThreadContext = SynchronizationContext.Current;
                Interlocked.Exchange(ref _wakePostPending, 0);
                RefreshTimeoutCache();
                // Cache the keep-alive interval, for thread-safe reads by the KeepAliveLoop thread
                Volatile.Write(ref _cachedKeepAliveIntervalTicks, (long)KeepAliveIntervalSeconds * TimeSpan.TicksPerSecond);

                // Port probing: 8090 -> 8100
                int startPort = 8090;
                int endPort = 8100;
                bool started = false;
                bool preferredPortBusy = false;

                // Try the preferred port first if a valid one was given
                if (preferredPort >= startPort && preferredPort <= endPort)
                {
                    try
                    {
                        _listener = new HttpListener();
                        _listener.Prefixes.Add($"{_prefixBase}{preferredPort}/");
                        _listener.Prefixes.Add($"http://127.0.0.1:{preferredPort}/");
                        _listener.Start();

                        _port = preferredPort;
                        _prefix = $"{_prefixBase}{_port}/";
                        started = true;
                    }
                    catch
                    {
                        try { _listener?.Close(); } catch { }
                        if (!fallbackToAuto)
                        {
                            SkillsLogger.LogError($"Port {preferredPort} is in use. Try another port or use Auto.");
                            return;
                        }
                        preferredPortBusy = true;
                    }
                }

                if (!started)
                {
                    // Auto mode: scan ports one by one
                    for (int p = startPort; p <= endPort; p++)
                    {
                        try
                        {
                            _listener = new HttpListener();
                            _listener.Prefixes.Add($"{_prefixBase}{p}/");
                            _listener.Prefixes.Add($"http://127.0.0.1:{p}/");
                            _listener.Start();

                            _port = p;
                            _prefix = $"{_prefixBase}{_port}/";
                            started = true;
                            break;
                        }
                        catch
                        {
                            // Port is taken, try the next one
                            try { _listener?.Close(); } catch { }
                        }
                    }
                }

                if (!started)
                {
                    SkillsLogger.LogError($"Failed to find open port between {startPort} and {endPort}");
                    return;
                }

                _draining = false;
                _isRunning = true;

                // Persist state, for use in domain-reload recovery
                EditorPrefs.SetBool(PREF_SERVER_SHOULD_RUN, true);
                EditorPrefs.SetInt(PREF_CONSECUTIVE_FAILURES, 0); // Started successfully, clear the failure count

                // Register with the global registry
                RegistryService.Register(_port);

                // Engage background keep-alive protection before capturing the initial /health snapshot.
                EditorBackgroundKeepAlive.SetServerRunning(true);

                // Populate the /health snapshot before the listener starts accepting, so HTTP-thread identity headers
                // and expected-instance checks have real values immediately. The Register() call above must run first — instanceId/projectName come from it.
                RefreshHealthSnapshot(full: true);
                if (!_modeHookInstalled)
                {
                    SkillsModeManager.OnChanged += OnPermissionStateChanged;
                    SkillsSurfaceProfile.OnChanged += OnPermissionStateChanged;
                    SkillRouter.SummarySettingsChanged += OnPermissionStateChanged;
                    DryRunPolicyService.OnChanged += OnPermissionStateChanged;
                    UnityCliService.OnConfigChanged += OnPermissionStateChanged;
                    EditorBackgroundKeepAlive.OnChanged += OnPermissionStateChanged;
                    _modeHookInstalled = true;
                }

                // Start the listener thread (producer — only enqueues, never touches the Unity API)
                _listenerThread = new Thread(ListenLoop) { IsBackground = true, Name = "UnitySkills-Listener" };
                _listenerThread.Start();

                // Start the keep-alive thread (forces Unity to keep updating while unfocused)
                _keepAliveThread = new Thread(KeepAliveLoop) { IsBackground = true, Name = "UnitySkills-KeepAlive" };
                _keepAliveThread.Start();

                // These calls are safe here because Start() is called from the main thread
                var skillCount = SkillRouter.SkillCount;
                // The one line a normal start prints. Port fallback is the only startup condition worth a warning:
                // the user's preferred port was taken and clients pointed at it will not find this instance.
                if (preferredPortBusy)
                    SkillsLogger.LogWarning($"Port {preferredPort} is in use, started on {_port} instead");
                SkillsLogger.Log($"REST Server started at {_prefix} · {skillCount} skills · {RegistryService.InstanceId}");
                SkillsLogger.LogVerbose($"Domain Reload Recovery: ENABLED (AutoStart={AutoStart})");

                // Initialize the heartbeat timer, so it doesn't fire immediately during startup
                _lastHeartbeatTime = EditorApplication.timeSinceStartup;
                _lastWatchdogCheck = EditorApplication.timeSinceStartup;

                // Start the diagnostic counter used for self-test
                _pjqTicksSinceStart = 0;

                // Force an immediate update so ProcessJobQueue starts processing as soon as possible
                EditorApplication.QueuePlayerLoopUpdate();

                // Self-test: wait a bit for the update loop to settle before verifying reachability
                ScheduleDelayedCall(1.5, RunSelfTest);

                // Reconnection anchor for /events clients: carries the previous compilation summary,
                // since compilation_finished (the success one) disappears along with the old domain.
                EventChannelService.PublishServerRestored(_port);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError($"Failed to start: {ex.Message}");
                _isRunning = false;
                // Don't clear PREF_SERVER_SHOULD_RUN — preserve the restart intent so the next Reload tries again
            }
        }

        public static void Stop(bool permanent = false)
        {
            if (!_isRunning) return;
            // Wake any long-pollers waiting on job snapshots so DrainInFlightRequests settles immediately.
            _draining = true;
            BatchPersistence.PulseSnapshotWaiters();
            EditorBackgroundKeepAlive.SetServerRunning(false);
            // Answer every request still held while its socket can still be written (see DrainInFlightRequests).
            DrainInFlightRequests();
            _isRunning = false;
            Interlocked.Increment(ref _listenerGeneration);

            // Clear the auto-restart flag on a permanent stop
            if (permanent)
            {
                EditorPrefs.SetBool(PREF_SERVER_SHOULD_RUN, false);
                EditorPrefs.SetInt(PREF_CONSECUTIVE_FAILURES, 0);
            }

            // A permanent stop leaves the global registry; any other stop (watchdog restart, editor quit before its own
            // unregister) keeps the entry and marks it stopped, since this Editor may serve again.
            if (permanent)
                RegistryService.Unregister();
            else
                RegistryService.MarkStopped(_port);

            try { _listener?.Stop(); } catch { /* Best-effort cleanup on shutdown */ }
            try { _listener?.Close(); } catch { /* Best-effort cleanup on shutdown */ }

            // Wait for the threads to finish
            try { _listenerThread?.Join(2000); } catch { }
            try { _keepAliveThread?.Join(2000); } catch { }
            _listenerThread = null;
            _keepAliveThread = null;

            // The admission counter can't carry over a stop/restart: an in-flight responder might never reach its
            // own release logic, and a leftover count would eat into the next server instance's quota.
            // ReleasePendingSlot() clamps at 0, so a late release is still safe.
            Interlocked.Exchange(ref _pendingRequests, 0);

            // Release the responder of a job queued in the drain's last instant; its socket is already closed. The
            // listener thread is joined above, so both lanes are quiescent.
            FailQueuedJobs(_lightQueue, ref _lightQueued);
            FailQueuedJobs(_heavyQueue, ref _heavyQueued);

            if (permanent)
                SkillsLogger.Log($"Server stopped (permanent)");
            else
                SkillsLogger.LogVerbose($"Server stopped (will auto-restart after reload)");
        }
        
        /// <summary>
        /// Permanently stops the server; it will no longer auto-restart.
        /// </summary>
        public static void StopPermanent()
        {
            Stop(permanent: true);
        }

        /// <summary>Managed wake dispatcher. Unity APIs run only in the captured main-thread context.</summary>
        private static void KeepAliveLoop()
        {
            while (_isRunning)
            {
                try
                {
                    Thread.Sleep(KeepAlivePollingMs);
                    long nowTicks = DateTime.UtcNow.Ticks;
                    int queued = QueuedRequests;
                    bool fastMode = queued > 0 || EditorBackgroundKeepAlive.IsActiveScope ||
                        _snapHasActiveJobs || BatchPersistence.HasActiveCompileJobs;
                    long intervalTicks = fastMode
                        ? Math.Min(FastKeepAliveIntervalTicks, Volatile.Read(ref _cachedKeepAliveIntervalTicks))
                        : Volatile.Read(ref _cachedKeepAliveIntervalTicks);
                    if (queued == 0 && nowTicks - _lastForceWakeTicks <= intervalTicks)
                        continue;
                    _lastForceWakeTicks = nowTicks;
                    RequestMainThreadWake();
                }
                catch (ThreadAbortException) { break; }
                catch (Exception ex)
                {
                    // Retain a managed diagnostic; SkillsLogger also touches Unity and cannot run here.
                    Volatile.Write(ref _wakeDispatchError, ex.GetType().Name + ": " + ex.Message);
                }
            }
        }

        // HTTP responders and self-check workers retain diagnostics without touching Unity's logger.
        private static void QueueBackgroundLog(string level, string message) =>
            _backgroundLogs.Enqueue(new KeyValuePair<string, string>(level, message));

        private static void DrainBackgroundLogs()
        {
            for (int i = 0; i < 20 && _backgroundLogs.TryDequeue(out var entry); i++)
            {
                switch (entry.Key)
                {
                    case "warning": SkillsLogger.LogWarning(entry.Value); break;
                    case "error": SkillsLogger.LogError(entry.Value); break;
                    default: SkillsLogger.LogVerbose(entry.Value); break;
                }
            }
        }

        private static void RequestMainThreadWake()
        {
            var context = _mainThreadContext;
            if (context == null || Interlocked.CompareExchange(ref _wakePostPending, 1, 0) != 0)
                return;
            try
            {
                Interlocked.Increment(ref _wakePostedCount);
                context.Post(_ =>
                {
                    Interlocked.Exchange(ref _wakePostPending, 0);
                    if (!_isRunning) return;
                    Interlocked.Increment(ref _wakeCompletedCount);
                    EditorBackgroundKeepAlive.PulseMainThread();
                }, null);
                EditorBackgroundKeepAlive.PostNativeWakeMessage();
            }
            catch
            {
                Interlocked.Exchange(ref _wakePostPending, 0);
                throw;
            }
        }
    }
}

// Producer:Betsy
