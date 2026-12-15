using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class SkillsHttpServer
    {
        // ===== GET /health =====

        [Flags]
        internal enum EditorSignals
        {
            None = 0,
            PendingScriptChanges = 1,
            AssemblyReloadLocked = 2,
            EditorMinimized = 4
        }

        // Sample once on the main thread. Even ?summary=1 must never probe Unity or a native window on the reader.
        private static EditorSignals ReadEditorSignals()
        {
            var signals = EditorSignals.None;
            if (ExternalScriptWatcherService.PendingScriptChanges) signals |= EditorSignals.PendingScriptChanges;
            if (ScriptDomainRefreshDriver.AssemblyReloadLocked) signals |= EditorSignals.AssemblyReloadLocked;
            if (EditorBackgroundKeepAlive.EditorMinimized) signals |= EditorSignals.EditorMinimized;
            return signals;
        }

        /// <summary>
        /// Immutable /health snapshot swapped atomically on the main thread and read lock-free on HTTP threads.
        /// </summary>
        internal sealed class HealthSnapshot
        {
            public string UnityVersion { get; }
            public string InstanceId { get; }
            public string ProjectName { get; }
            public string ProjectPath { get; }
            public string CurrentMode { get; }
            public bool PanelApprovalRequired { get; }
            public string DryRunPolicy { get; }
            public string SurfaceProfile { get; }
            public int PendingCount { get; }
            public int AllowlistCount { get; }
            public bool AutoRestart { get; }
            public int RequestTimeoutMinutes { get; }
            public bool IsCompiling { get; }
            public bool IsUpdating { get; }
            public bool SummaryAutoTruncate { get; }
            public int SummaryPageSize { get; }
            public string TokenLevel { get; }
            public string PackageRoot { get; }
            public IReadOnlyList<AdvisoryRouter.ActiveDesignDoc> ActiveDesignDocs { get; }
            public UnityCliService.CliHealthSummary UnityCli { get; }
            public int ActiveJobCount { get; }
            public bool EditorFocused { get; }
            internal EditorSignals Signals { get; }
            public BackgroundKeepAliveSnapshot BackgroundKeepAlive { get; }

            internal HealthSnapshot(
                HealthVitals vitals,
                string projectPath)
            {
                UnityVersion = vitals.UnityVersion;
                InstanceId = vitals.InstanceId;
                ProjectName = vitals.ProjectName;
                ProjectPath = projectPath;
                CurrentMode = vitals.CurrentMode;
                PanelApprovalRequired = vitals.PanelApprovalRequired;
                DryRunPolicy = vitals.DryRunPolicy;
                SurfaceProfile = vitals.SurfaceProfile;
                PendingCount = vitals.PendingCount;
                AllowlistCount = vitals.AllowlistCount;
                AutoRestart = vitals.AutoRestart;
                RequestTimeoutMinutes = vitals.RequestTimeoutMinutes;
                IsCompiling = vitals.IsCompiling;
                IsUpdating = vitals.IsUpdating;
                SummaryAutoTruncate = vitals.SummaryAutoTruncate;
                SummaryPageSize = vitals.SummaryPageSize;
                TokenLevel = vitals.TokenLevel;
                PackageRoot = vitals.PackageRoot;
                ActiveDesignDocs = vitals.ActiveDesignDocs;
                UnityCli = vitals.UnityCli;
                ActiveJobCount = vitals.ActiveJobCount;
                EditorFocused = vitals.EditorFocused;
                Signals = vitals.Signals;
                BackgroundKeepAlive = vitals.BackgroundKeepAlive;
            }

            private HealthSnapshot(
                HealthSnapshot source,
                bool isCompiling,
                bool isUpdating,
                int activeJobCount,
                bool editorFocused,
                EditorSignals signals,
                BackgroundKeepAliveSnapshot backgroundKeepAlive)
            {
                UnityVersion = source.UnityVersion;
                InstanceId = source.InstanceId;
                ProjectName = source.ProjectName;
                ProjectPath = source.ProjectPath;
                CurrentMode = source.CurrentMode;
                PanelApprovalRequired = source.PanelApprovalRequired;
                DryRunPolicy = source.DryRunPolicy;
                SurfaceProfile = source.SurfaceProfile;
                PendingCount = source.PendingCount;
                AllowlistCount = source.AllowlistCount;
                AutoRestart = source.AutoRestart;
                RequestTimeoutMinutes = source.RequestTimeoutMinutes;
                IsCompiling = isCompiling;
                IsUpdating = isUpdating;
                SummaryAutoTruncate = source.SummaryAutoTruncate;
                SummaryPageSize = source.SummaryPageSize;
                TokenLevel = source.TokenLevel;
                PackageRoot = source.PackageRoot;
                ActiveDesignDocs = source.ActiveDesignDocs;
                UnityCli = source.UnityCli;
                ActiveJobCount = activeJobCount;
                EditorFocused = editorFocused;
                Signals = signals;
                BackgroundKeepAlive = backgroundKeepAlive;
            }

            internal bool FastEquals(
                bool isCompiling,
                bool isUpdating,
                int activeJobCount,
                bool editorFocused,
                EditorSignals signals,
                BackgroundKeepAliveSnapshot keepAlive)
            {
                if (IsCompiling != isCompiling ||
                    IsUpdating != isUpdating ||
                    ActiveJobCount != activeJobCount ||
                    EditorFocused != editorFocused || Signals != signals)
                    return false;

                var currentKa = BackgroundKeepAlive;
                if (currentKa == null && keepAlive == null)
                    return true;
                if (currentKa == null || keepAlive == null)
                    return false;

                return currentKa.Enabled == keepAlive.Enabled &&
                       currentKa.OsProtectionActive == keepAlive.OsProtectionActive &&
                       string.Equals(currentKa.OsBackend, keepAlive.OsBackend, StringComparison.Ordinal) &&
                       currentKa.ActiveScopes == keepAlive.ActiveScopes &&
                       currentKa.EditorFocused == keepAlive.EditorFocused &&
                       currentKa.RunInBackground == keepAlive.RunInBackground;
            }

            internal HealthSnapshot WithFastVitals(
                bool isCompiling,
                bool isUpdating,
                int activeJobCount,
                bool editorFocused,
                EditorSignals signals,
                BackgroundKeepAliveSnapshot backgroundKeepAlive) =>
                new HealthSnapshot(this, isCompiling, isUpdating, activeJobCount, editorFocused, signals, backgroundKeepAlive);
        }

        /// <summary>
        /// The part of the /health payload that comes from the Unity API or EditorPrefs.
        /// Live <c>GET /health?live=1</c> requests run through <c>_lightQueue</c> on the Unity main thread via
        /// <see cref="FromLive"/>; <see cref="FromSnapshot"/> reads the immutable <see cref="HealthSnapshot"/>
        /// for lock-free HTTP-thread answers and tests without touching Unity APIs.
        /// </summary>
        internal struct HealthVitals
        {
            public string UnityVersion;
            public string InstanceId;
            public string ProjectName;
            public string CurrentMode;
            public bool PanelApprovalRequired;
            // Wire value of DryRunPolicyService.Current ("off" / "highRisk" / "allWrites").
            public string DryRunPolicy;
            // Wire value of the user-exposed surface tier ("full" / "guide" / "noSceneAuthoring").
            // The deprecated guideMode boolean is derived from this in BuildHealthJson rather than mirrored
            // separately, so the two can never disagree.
            public string SurfaceProfile;
            public int PendingCount;
            public int AllowlistCount;
            public bool AutoRestart;
            public int RequestTimeoutMinutes;
            public bool IsCompiling;
            public bool IsUpdating;
            // Token-saving settings (see SkillsTokenLevel): whether Summary mode auto-truncates, the page size
            // it uses, and the derived preset name ("minimal"/"standard"/"full"/"maximum"/"custom").
            public bool SummaryAutoTruncate;
            public int SummaryPageSize;
            public string TokenLevel;
            // Where Unity resolved com.besty.unity-skills when this domain first refreshed the snapshot (see DomainPackageRoot).
            public string PackageRoot;
            // Active *-design docs for packages/libraries detected in the current project (domain-load cached).
            public IReadOnlyList<AdvisoryRouter.ActiveDesignDoc> ActiveDesignDocs;
            public UnityCliService.CliHealthSummary UnityCli;
            public bool Busy;
            public int ActiveJobCount;
            public bool EditorFocused;
            internal EditorSignals Signals;
            public BackgroundKeepAliveSnapshot BackgroundKeepAlive;

            /// <summary>Thread-safe snapshot reader: reads only the atomic HealthSnapshot reference, zero Unity API.</summary>
            public static HealthVitals FromSnapshot() => FromSnapshot(_healthSnapshot);

            internal static HealthVitals FromSnapshot(HealthSnapshot snap)
            {
                if (snap == null)
                {
                    return new HealthVitals
                    {
                        DryRunPolicy = DryRunPolicyService.WireOff,
                        SurfaceProfile = SkillsSurfaceProfile.WireFull,
                        AutoRestart = true,
                        RequestTimeoutMinutes = 15,
                        SummaryPageSize = SkillRouter.DefaultSummaryPageSize,
                        ActiveDesignDocs = AdvisoryRouter.GetActiveDesignDocsSnapshot(),
                        UnityCli = UnityCliService.GetCachedHealthSummary(),
                        Busy = _snapBusy,
                        ActiveJobCount = _snapActiveJobCount,
                        EditorFocused = _snapEditorFocused,
                        BackgroundKeepAlive = EditorBackgroundKeepAlive.GetSnapshot(),
                    };
                }

                return new HealthVitals
                {
                    UnityVersion = snap.UnityVersion,
                    InstanceId = snap.InstanceId,
                    ProjectName = snap.ProjectName,
                    CurrentMode = snap.CurrentMode,
                    PanelApprovalRequired = snap.PanelApprovalRequired,
                    DryRunPolicy = snap.DryRunPolicy,
                    SurfaceProfile = snap.SurfaceProfile,
                    PendingCount = snap.PendingCount,
                    AllowlistCount = snap.AllowlistCount,
                    AutoRestart = snap.AutoRestart,
                    RequestTimeoutMinutes = snap.RequestTimeoutMinutes,
                    IsCompiling = snap.IsCompiling,
                    IsUpdating = snap.IsUpdating,
                    SummaryAutoTruncate = snap.SummaryAutoTruncate,
                    SummaryPageSize = snap.SummaryPageSize,
                    TokenLevel = snap.TokenLevel,
                    PackageRoot = snap.PackageRoot,
                    ActiveDesignDocs = AdvisoryRouter.GetActiveDesignDocsSnapshot(),
                    UnityCli = snap.UnityCli ?? UnityCliService.GetCachedHealthSummary(),
                    Busy = _snapBusy,
                    ActiveJobCount = snap.ActiveJobCount,
                    EditorFocused = snap.EditorFocused,
                    Signals = snap.Signals,
                    BackgroundKeepAlive = snap.BackgroundKeepAlive ?? EditorBackgroundKeepAlive.GetSnapshot(),
                };
            }

            /// <summary>Main thread only — reads the Unity API, EditorPrefs, and permission sets.</summary>
            public static HealthVitals FromLive()
            {
                int activeJobs = BatchPersistence.HasSnapshot ? BatchPersistence.ActiveJobCount : 0;
                var keepAlive = EditorBackgroundKeepAlive.GetSnapshot();
                return new HealthVitals
                {
                    UnityVersion = Application.unityVersion,
                    InstanceId = RegistryService.InstanceId,
                    ProjectName = RegistryService.ProjectName,
                    CurrentMode = SkillsModeManager.ModeToWire(SkillsModeManager.CurrentMode),
                    PanelApprovalRequired = SkillsModeManager.PanelApprovalRequired,
                    DryRunPolicy = DryRunPolicyService.CurrentWire,
                    SurfaceProfile = SkillsSurfaceProfile.CurrentWire,
                    PendingCount = SkillsModeManager.PendingGrantRequests.Count,
                    AllowlistCount = SkillsModeManager.AllowlistSkills.Count,
                    // Fully qualified: inside this nested type, the fields below would shadow the outer class's same-named members.
                    AutoRestart = SkillsHttpServer.AutoStart,
                    RequestTimeoutMinutes = SkillsHttpServer.RequestTimeoutMinutes,
                    IsCompiling = EditorApplication.isCompiling,
                    IsUpdating = EditorApplication.isUpdating,
                    SummaryAutoTruncate = SkillRouter.SummaryAutoTruncate,
                    SummaryPageSize = SkillRouter.SummaryPageSize,
                    // Lowercase wire form, matching ModeToWire/CurrentWire's convention for other enum-backed fields.
                    TokenLevel = SkillsTokenLevel.Current.ToString().ToLowerInvariant(),
                    PackageRoot = DomainPackageRoot(),
                    ActiveDesignDocs = AdvisoryRouter.GetActiveDesignDocs(),
                    UnityCli = UnityCliService.GetHealthSummary(),
                    Busy = _snapBusy,
                    ActiveJobCount = activeJobs,
                    EditorFocused = keepAlive.EditorFocused,
                    Signals = ReadEditorSignals(),
                    BackgroundKeepAlive = keepAlive,
                };
            }
        }

        // Main thread only; resolved once per domain, then kept.
        private static string _domainPackageRoot;

        /// <summary>
        /// The package location the running assemblies were loaded with: resolved on this domain's first snapshot (when the
        /// server starts), then kept, so a manifest repointed to another checkout shows the old root until the next domain
        /// reload loads code from the new one. Main thread only.
        /// </summary>
        private static string DomainPackageRoot()
        {
            if (_domainPackageRoot == null && PackageRootLocator.TryGet(out var root))
                _domainPackageRoot = root;
            return _domainPackageRoot;
        }

        /// <summary>
        /// Main thread only. Swaps the immutable <see cref="HealthSnapshot"/> used by HTTP-thread
        /// identity headers, expected-instance checks, lock-free <c>GET /health</c>, and <see cref="HealthVitals.FromSnapshot"/>.
        ///
        /// full=false is the per-frame path, touching only cheap frame-to-frame vitals (compile flags, focus, active job count,
        /// keep-alive state) and avoiding allocation when nothing changed.
        /// </summary>
        private static void RefreshHealthSnapshot(bool full)
        {
            try
            {
                var current = _healthSnapshot;
                if (!full && current != null)
                {
                    bool isCompiling = EditorApplication.isCompiling;
                    bool isUpdating = EditorApplication.isUpdating;
                    int activeJobs = BatchPersistence.HasSnapshot ? BatchPersistence.ActiveJobCount : 0;
                    var keepAlive = EditorBackgroundKeepAlive.GetSnapshot();
                    bool editorFocused = keepAlive.EditorFocused;
                    var signals = ReadEditorSignals();

                    _snapActiveJobCount = activeJobs;
                    _snapEditorFocused = editorFocused;
                    _snapHasActiveJobs = activeJobs > 0;

                    if (!current.FastEquals(isCompiling, isUpdating, activeJobs, editorFocused, signals, keepAlive))
                    {
                        _healthSnapshot = current.WithFastVitals(
                            isCompiling, isUpdating, activeJobs, editorFocused, signals, keepAlive);
                    }
                    return;
                }

                var vitals = HealthVitals.FromLive();
                _snapActiveJobCount = vitals.ActiveJobCount;
                _snapEditorFocused = vitals.EditorFocused;
                _snapHasActiveJobs = vitals.ActiveJobCount > 0;
                _healthSnapshot = new HealthSnapshot(vitals, RegistryService.ProjectPath);
            }
            catch (Exception ex)
            {
                // A stale snapshot is strictly better than breaking the editor's update loop; the next frame retries.
                // Either way, mainThreadIdleMs still reports a truthful value.
                SkillsLogger.LogVerbose($"Health snapshot refresh failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Marks the "expensive half" of the health snapshot as needing a refresh on the next main-thread frame.
        /// Hooked onto <see cref="SkillsModeManager.OnChanged"/>, <see cref="SkillsSurfaceProfile.OnChanged"/>,
        /// <see cref="SkillRouter.SummarySettingsChanged"/> and <see cref="DryRunPolicyService.OnChanged"/>, so changes to mode /
        /// grants / allowlist / surface profile / summary settings / dryRun policy are reflected in /health immediately, instead of waiting out <see cref="HealthSnapshotInterval"/>.
        /// Setting a volatile flag (rather than refreshing in place) guarantees that no matter which thread raised
        /// the event, every Unity API read stays on the main thread.
        /// </summary>
        private static void OnPermissionStateChanged() => _healthSnapshotDirty = true;

        internal static HealthSnapshot CurrentHealthSnapshotForTests => _healthSnapshot;

        internal static void RefreshHealthSnapshotForTests(bool full) => RefreshHealthSnapshot(full);

        internal static string BuildHealthJsonFromSnapshot(HealthSnapshot snap, bool live) =>
            BuildHealthJson(HealthVitals.FromSnapshot(snap), live);

        internal static string BuildHealthSummaryFromSnapshot(HealthSnapshot snap, bool live) =>
            SerializeHealth(HealthVitals.FromSnapshot(snap), live, summary: true);

        private static string BuildHealthJson(HealthVitals v, bool live) =>
            SerializeHealth(v, live, summary: false);

        /// <summary>
        /// Serializes the /health payload from the supplied vitals and atomic queue/liveness counters.
        /// Live <c>GET /health</c> requests call this on the Unity main thread via <c>_lightQueue</c>; keeping the
        /// serializer pure allows snapshot-based callers and tests to reuse the exact same wire shape.
        /// </summary>
        private static string SerializeHealth(HealthVitals v, bool live, bool summary)
        {
            long tick = Interlocked.Read(ref _mainThreadTickUtc);
            long idleMs = tick == 0
                ? -1L // the update loop hasn't ticked yet — age is unknown here, not zero
                : Math.Max(0L, (DateTime.UtcNow.Ticks - tick) / TimeSpan.TicksPerMillisecond);

            int lightQueued = Volatile.Read(ref _lightQueued);
            int heavyQueued = Volatile.Read(ref _heavyQueued);
            int queued = lightQueued + heavyQueued;
            int allowlistCount = v.AllowlistCount;
            bool pendingScriptChanges = (v.Signals & EditorSignals.PendingScriptChanges) != 0;
            bool assemblyReloadLocked = (v.Signals & EditorSignals.AssemblyReloadLocked) != 0;
            bool editorMinimized = (v.Signals & EditorSignals.EditorMinimized) != 0;

            string profile = v.SurfaceProfile ?? SkillsSurfaceProfile.WireFull;
            bool isGuide = profile == SkillsSurfaceProfile.WireGuide;
            string surfaceProfileHint =
                isGuide ? "Guide profile: the write skills of GameObject / Component / Material / Scene (and the Sample primitives) are hidden and answer SURFACE_EXCLUDED. Read SKILL_GUIDE.md and instruct the user through the Editor steps; read-only skills there and every other module still work."
                : profile == SkillsSurfaceProfile.WireNoSceneAuthoring ? "noSceneAuthoring profile: scene-authoring write skills are hidden and answer SURFACE_EXCLUDED. Do the rest of the task normally; if it genuinely needs scene authoring, say so and let the user switch the profile back to full."
                : null;

            // Keep both paths on the same snapshot. Omit idle/disabled metadata while conditionally
            // surfacing active design docs, bound Unity CLI, pending approvals, allowlist and slow-reload warnings.
            if (summary)
            {
                var serializer = JsonSerializer.Create(_jsonSettings);
                var compact = JObject.FromObject(new
                {
                    status = "ok",
                    service = "UnitySkills",
                    version = SkillsLogger.Version,
                    unityVersion = v.UnityVersion,
                    instanceId = v.InstanceId,
                    projectName = v.ProjectName,
                    port = _port,
                    serverRunning = _isRunning,
                    currentMode = v.CurrentMode,
                    panelApprovalRequired = v.PanelApprovalRequired,
                    dryRunPolicy = v.DryRunPolicy,
                    surfaceProfile = v.SurfaceProfile,
                    surfaceProfileHint,
                    tokenLevel = v.TokenLevel,
                    summaryAutoTruncate = v.SummaryAutoTruncate,
                    summaryPageSize = v.SummaryPageSize,
                    compilation = new
                    {
                        isCompiling = v.IsCompiling,
                        isUpdating = v.IsUpdating,
                        domainReloadPending = _domainReloadPending
                    },
                    workflowRecoveryMode = WorkflowManager.IsHistoryRecoveryMode,
                    mainThreadIdleMs = idleMs,
                    busy = v.Busy || _snapBusy,
                    activeJobCount = v.ActiveJobCount,
                    editorFocused = v.EditorFocused,
                    live,
                    summaryOnly = true
                }, serializer);
                if (v.ActiveDesignDocs != null && v.ActiveDesignDocs.Count > 0)
                    compact["activeDesignDocs"] = JArray.FromObject(v.ActiveDesignDocs, serializer);
                if (pendingScriptChanges) compact["pendingScriptChanges"] = true;
                if (assemblyReloadLocked) compact["assemblyReloadLocked"] = true;
                if (editorMinimized) compact["editorMinimized"] = true;
                if (v.PendingCount > 0) compact["pendingCount"] = v.PendingCount;
                if (allowlistCount > 0) compact["allowlistCount"] = allowlistCount;
                var reload = DomainReloadStats.Current;
                if (reload != null && reload.restartRecommended)
                    compact["domainReload"] = JObject.FromObject(reload, serializer);
                var cli = v.UnityCli ?? UnityCliService.GetCachedHealthSummary();
                if (cli != null && cli.bound)
                    compact["unityCli"] = JObject.FromObject(cli, serializer);
                return JsonConvert.SerializeObject(compact, _jsonSettings);
            }

            var payload = new
            {
                status = "ok",
                service = "UnitySkills",
                version = SkillsLogger.Version,
                unityVersion = v.UnityVersion,
                instanceId = v.InstanceId,
                projectName = v.ProjectName,
                serverRunning = _isRunning,
                queuedRequests = queued,
                totalProcessed = Interlocked.Read(ref _totalRequestsProcessed),
                autoRestart = v.AutoRestart,
                requestTimeoutMinutes = v.RequestTimeoutMinutes,
                domainReloadRecovery = "enabled",
                architecture = "Producer-Consumer (Thread-Safe)",
                currentMode = v.CurrentMode,
                panelApprovalRequired = v.PanelApprovalRequired,
                // Whether gated writes must be previewed first (off / highRisk / allWrites). Only the panel changes it.
                dryRunPolicy = v.DryRunPolicy,
                pendingCount = v.PendingCount,
                allowlistCount,
                // Deprecated alias for allowlistCount, kept for backward compatibility
                // (mirrors the `granted` / `counts.granted` aliases on /permission/status).
                // Can be removed in some future major version once external consumers have migrated.
                grantedCount = allowlistCount,
                // The slice of the skill surface currently exposed to the user. Authoritative: the agent cannot
                // change it, and any skill it hides answers SURFACE_EXCLUDED at execution time.
                surfaceProfile = v.SurfaceProfile,
                // Deprecated alias for surfaceProfile == "guide", kept for pre-2.7 clients that only understand a
                // boolean switch. Such clients would read noSceneAuthoring as false, i.e. "nothing is hidden" —
                // which is exactly why the hint field below needs to spell out the tier explicitly.
                guideMode = isGuide,
                // Only carries text when the tier isn't full: there's nothing to say in the full tier, and an
                // unconditional "prefer manual steps" hint (which is what this field used to always say) would
                // push the agent away from automation the user has actually already enabled.
                surfaceProfileHint = surfaceProfileHint,
                // Token-saving settings (SkillsTokenLevel): whether Summary mode auto-truncates arrays over
                // summaryPageSize, the page size itself, and the derived preset name. "custom" means the current
                // tuple of (surfaceProfile, summaryAutoTruncate, summaryPageSize) doesn't match any of the four presets.
                summaryAutoTruncate = v.SummaryAutoTruncate,
                summaryPageSize = v.SummaryPageSize,
                tokenLevel = v.TokenLevel,
                threads = new
                {
                    listenerAlive = _listenerThread?.IsAlive ?? false,
                    keepAliveAlive = _keepAliveThread?.IsAlive ?? false,
                },
                compilation = new
                {
                    isCompiling = v.IsCompiling,
                    isUpdating = v.IsUpdating,
                    domainReloadPending = _domainReloadPending,
                },
                queueStats = new
                {
                    queued,
                    totalReceived = Interlocked.Read(ref _totalRequestsReceived),
                },

                // ---- 2.3 additions (purely incremental, doesn't change the semantics of any existing field) ----
                port = _port,
                // Milliseconds since the last EditorApplication.update tick reached us.
                // A single-digit value means the editor is idle and healthy; several seconds means "alive but Unity is busy"
                // (a long skill, a modal dialog, importing) rather than "the server is dead".
                mainThreadIdleMs = idleMs,
                updateTickCount = Interlocked.Read(ref _mainThreadTickCount),
                playerFrameCount = Volatile.Read(ref _snapPlayerFrameCount),
                playerFrameIdleMs = Interlocked.Read(ref _playerFrameTickUtc) == 0 ? -1L :
                    Math.Max(0L, (DateTime.UtcNow.Ticks - Interlocked.Read(ref _playerFrameTickUtc)) / TimeSpan.TicksPerMillisecond),
                wakePostedCount = Interlocked.Read(ref _wakePostedCount),
                wakeCompletedCount = Interlocked.Read(ref _wakeCompletedCount),
                wakeDispatchPending = Volatile.Read(ref _wakePostPending) != 0,
                wakeDispatcherAvailable = _mainThreadContext != null,
                wakeDispatchError = Volatile.Read(ref _wakeDispatchError),
                // Requests admitted but not yet answered (queue depth plus in-flight responders); the MaxPendingRequests admission cap.
                pendingRequests = Volatile.Read(ref _pendingRequests),
                // Depth of each of the two job-queue lanes; light is drained every frame.
                lightQueued,
                heavyQueued,
                domainReloadPending = _domainReloadPending,
                // This session's reload durations; restartRecommended means reloads have slowed down several times over
                // and only an editor restart resets them.
                domainReload = DomainReloadStats.Current,
                // True when this session's workflow history failed to load: rollback data is degraded, and
                // library cleanup stays paused until the history is cleared.
                workflowRecoveryMode = WorkflowManager.IsHistoryRecoveryMode,
                // Which plugin build answers, for maintainer tools: the package root this domain loaded from and when this
                // domain's assemblies were loaded (ISO-8601 UTC, the same clock compile jobs use for domainLoadedAtUtcTicks).
                packageRoot = v.PackageRoot,
                assembliesLoadedAtUtc = new DateTime(CompilationResultService.DomainLoadedUtcTicks, DateTimeKind.Utc)
                    .ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                // true  = answered from a live main-thread read (?live=1 via _lightQueue).
                // false = built from the atomic HealthSnapshot (HTTP-thread fast path or snapshot helper).
                live,
                busy = v.Busy || _snapBusy,
                activeJobCount = v.ActiveJobCount,
                editorFocused = v.EditorFocused,
                pendingScriptChanges,
                assemblyReloadLocked,
                editorMinimized,
                backgroundKeepAlive = BuildKeepAliveHealthPayload(v.BackgroundKeepAlive),
                unityCli = v.UnityCli ?? UnityCliService.GetCachedHealthSummary(),
                note = "If you get 'Connection Refused', Unity may be reloading scripts. Wait 2-3 seconds and retry."
            };

            if (v.ActiveDesignDocs != null && v.ActiveDesignDocs.Count > 0)
            {
                var serializer = JsonSerializer.Create(_jsonSettings);
                var obj = JObject.FromObject(payload, serializer);
                obj["activeDesignDocs"] = JArray.FromObject(v.ActiveDesignDocs, serializer);
                return JsonConvert.SerializeObject(obj, _jsonSettings);
            }

            return JsonConvert.SerializeObject(payload, _jsonSettings);
        }

        private static object BuildKeepAliveHealthPayload(BackgroundKeepAliveSnapshot ka)
        {
            var snap = ka ?? EditorBackgroundKeepAlive.GetSnapshot();
            return new
            {
                enabled = snap.Enabled,
                osProtectionActive = snap.OsProtectionActive,
                osBackend = snap.OsBackend,
                activeScopes = snap.ActiveScopes,
                editorFocused = snap.EditorFocused,
                runInBackground = snap.RunInBackground,
            };
        }

        /// <summary>
        /// Returns true for ?live=1 (or live=true), used to force a main-thread read instead of the lock-free snapshot path.
        /// </summary>
        private static bool WantsLiveHealth(string query)
        {
            if (string.IsNullOrEmpty(query))
                return false;

            var qs = SkillRouter.ParseQueryString(query);
            return qs.TryGetValue("live", out var value) &&
                   (value.Equals("1", StringComparison.Ordinal) ||
                    value.Equals("true", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Recognizes the AI agent from the User-Agent or X-Agent-Id header.
        /// </summary>
        private static string DetectAgent(HttpListenerRequest request)
        {
            // Priority 1: explicit X-Agent-Id header, folded onto the process walk's spelling ("claude-code" ->
            // "ClaudeCode") so one agent doesn't split into two analytics rows; unknown ids pass through verbatim.
            var explicitId = request.Headers["X-Agent-Id"];
            if (!string.IsNullOrEmpty(explicitId))
                return ClientProcessResolver.CanonicalizeExplicitAgentId(explicitId);

            // Priority 2: table lookup against User-Agent (using OrdinalIgnoreCase to avoid ToLowerInvariant's allocation)
            var ua = request.UserAgent ?? "";

            foreach (var (keyword, agentId) in _agentKeywords)
            {
                if (ua.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    return agentId;
            }

            // Unrecognized
            return string.IsNullOrEmpty(ua) ? "Unknown" : $"Unknown({ua.Substring(0, Math.Min(20, ua.Length))})";
        }
    }
}

// Producer:Betsy
