using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Result of <see cref="SkillsModeManager.TryGrantDetailed"/>.
    /// Lets the HTTP handler distinguish "waiting for panel approval" (a normal state for the Panel channel) from "token invalid/expired" (an error).
    /// </summary>
    public enum GrantOutcome
    {
        Granted,
        PendingApproval,
        Invalid,
    }

    /// <summary>
    /// External (UI-visible) view of a pending grant request.
    /// Returned by <see cref="SkillsModeManager.PendingGrantRequests"/>;
    /// the UI panel renders these as cards with "Approve/Deny" buttons.
    /// </summary>
    public sealed class GrantRequest
    {
        public string Token;
        public string SkillName;
        public string ArgsSummary;
        public DateTime ExpiresAtUtc;
        /// <summary>True once the user has clicked "Approve" on the panel (Panel channel only).</summary>
        public bool ApprovedByPanel;
        /// <summary>"dialog" or "panel" — the wire string used in REST responses.</summary>
        public string Channel;
    }

    /// <summary>
    /// Core of the Skill mode permission system. Three operating modes (Approval / Auto / Bypass)
    /// + dual-channel approval (Dialog / Panel)
    /// + **Allowlist (a user-managed, persistent allowlist that can override IsForbiddenInSemi)**
    /// + **one-shot Approval** (grant/approve only clears the current invocation).
    ///
    /// Semantic split relative to the original Approval design:
    /// - **Allowlist channel**: managed manually by the user on the panel; a hit is allowed straight through,
    ///   **taking priority over IsForbiddenInSemi**, letting the user manually clear an otherwise high-risk-blocked skill.
    /// - **One-shot Approval**: grant/approve only clears the current invocation, no longer writes permanently to the allowlist.
    ///   The Granted branch uses the ThreadStatic <c>_currentOneShotSkill</c> so the subsequent CheckAccess
    ///   is let through exactly once, then immediately consumed and cleared.
    /// - **Grant Plan B (single-step execution)**: on Granted, <see cref="TryGrantAndReturnArgs"/> also returns
    ///   the cached original argsJson and marks it one-shot, so the HTTP endpoint can call SkillRouter.Execute directly.
    /// - **Allowlist migration**: the old key <c>UnitySkills_GrantedSkills</c> is auto-migrated on first launch to
    ///   the new key <c>UnitySkills_AllowlistSkills</c>; the migration is idempotent.
    ///
    /// State storage:
    /// - <c>CurrentMode</c> / <c>PanelApprovalRequired</c> / <c>AllowlistSkills</c>: per project and per user, in
    ///   <see cref="ProjectPrefs"/> (UserSettings/UnitySkills/settings.json); a project without its own value reads the
    ///   machine-wide EditorPrefs value a pre-3.0 version left behind
    /// - Pending grant tokens: in-memory only (TTL 5 minutes, at most 256 live)
    /// - One-shot bypass marker: in-memory ThreadStatic only
    ///
    /// Upgrade compatibility: if the machine already had any pre-v1.9 <c>UnitySkills_*</c> pref when this was first
    /// checked (e.g. <c>UnitySkills_PreferredPort</c>; the verdict is then kept in <c>UnitySkills_InstallEra</c>), a
    /// project that never chose a mode defaults to <see cref="SkillsOperatingMode.Bypass"/>,
    /// so existing users see zero behavior change; a fresh install defaults to <see cref="SkillsOperatingMode.Auto"/> —
    /// every skill not auto-classified as NeverInSemi (including FullAuto write skills) executes directly, and only
    /// NeverInSemi skills (Delete / MayEnterPlayMode / MayTriggerReload / RiskLevel=high) return MODE_FORBIDDEN.
    /// </summary>
    [InitializeOnLoad]
    public static partial class SkillsModeManager
    {
        public enum AccessResult { Allowed, NeedsGrant, Forbidden }
        public enum ApprovalChannel { Dialog, Panel }

        private const string PrefKeyMode = "UnitySkills_OperatingMode";
        private const string PrefKeyPanelApproval = "UnitySkills_PanelApprovalRequired";

        private const string PrefKeyActionAllowlist = "UnitySkills_AllowlistActionPermissions";
        private const string PrefKeyAllowlist = "UnitySkills_AllowlistSkills";
        /// <summary>Marks that the first-run migration has completed, to avoid re-running it.</summary>
        private const string PrefKeyMigrationDone = "UnitySkills_AllowlistMigratedFromGranted";
        /// <summary>The old GrantedSkills key (read only for the one-time migration; kept after migration to allow rollback).</summary>
        private const string PrefKeyLegacyGranted = "UnitySkills_GrantedSkills";

        // ResetForTests temporarily clears these per-project preferences. SessionState survives domain reloads,
        // so the user's original settings can still be restored if a test run gets interrupted. The settings file
        // they were captured from is recorded too: values captured from a test's temp store are never restored
        // into the real project, and an in-memory test store (gone after a reload anyway) is not captured at all.
        private const string TestRecoveryActiveKey = "UnitySkills.Tests.PreferenceRecovery.Active";
        private const string TestRecoverySettingsFileKey = "UnitySkills.Tests.PreferenceRecovery.SettingsFile";
        private const string TestRecoveryModeExistsKey = "UnitySkills.Tests.PreferenceRecovery.Mode.Exists";
        private const string TestRecoveryModeValueKey = "UnitySkills.Tests.PreferenceRecovery.Mode.Value";
        private const string TestRecoveryPanelApprovalExistsKey = "UnitySkills.Tests.PreferenceRecovery.PanelApproval.Exists";
        private const string TestRecoveryPanelApprovalValueKey = "UnitySkills.Tests.PreferenceRecovery.PanelApproval.Value";
        private const string TestRecoveryAllowlistExistsKey = "UnitySkills.Tests.PreferenceRecovery.Allowlist.Exists";
        private const string TestRecoveryAllowlistValueKey = "UnitySkills.Tests.PreferenceRecovery.Allowlist.Value";
        private const string TestRecoveryActionAllowlistExistsKey = "UnitySkills.Tests.PreferenceRecovery.ActionAllowlist.Exists";
        private const string TestRecoveryActionAllowlistValueKey = "UnitySkills.Tests.PreferenceRecovery.ActionAllowlist.Value";
        private const string TestRecoveryMigrationExistsKey = "UnitySkills.Tests.PreferenceRecovery.Migration.Exists";
        private const string TestRecoveryMigrationValueKey = "UnitySkills.Tests.PreferenceRecovery.Migration.Value";
        private const string TestRecoveryLegacyGrantedExistsKey = "UnitySkills.Tests.PreferenceRecovery.LegacyGranted.Exists";
        private const string TestRecoveryLegacyGrantedValueKey = "UnitySkills.Tests.PreferenceRecovery.LegacyGranted.Value";

        private const int DefaultGrantTtlSeconds = 300;
        private const int MaxLiveGrants = 256;
        private const int MaxArgsSummaryChars = 120;

        // NeverInSemi classification is driven entirely by metadata flags (Operation=Delete / MayEnterPlayMode /
        // MayTriggerReload / RiskLevel=high), checked in IsForbiddenInSemi — there is no hardcoded list.
        // If a future high-risk skill needs an exception outside of metadata, prefer annotating the skill itself
        // (RiskLevel="high" or an explicit operation flag); do not reintroduce a list.

        private sealed class GrantEntry
        {
            public string Token;
            public string SkillName;
            public string ArgsHash;
            public string ArgsSummary;
            /// <summary>The full original args text, replayed to SkillRouter by the HTTP endpoint during Plan B single-step execution.</summary>
            public string ArgsJson;
            public DateTime IssuedAtUtc;
            public DateTime ExpiresAtUtc;
            public ApprovalChannel Channel;
            public bool ApprovedByPanel;
            /// <summary>Plan B double-consumption guard flag (not currently triggered; reserved for a future grant-path branch).</summary>
            public bool OneShotConsumed;
        }

        private static readonly ConcurrentDictionary<string, GrantEntry> _grants =
            new ConcurrentDictionary<string, GrantEntry>(StringComparer.Ordinal);

        private static readonly object _allowlistLock = new object();
        private static HashSet<string> _allowlist;
        private static HashSet<string> _allowlistEntriesNeedingReview;
        internal static bool? ExistingInstallOverrideForTests;

        /// <summary>Machine-wide verdict of the install-era probe: "existing" or "fresh", decided once.</summary>
        private const string PrefKeyInstallEra = "UnitySkills_InstallEra";
        private const string InstallEraExisting = "existing";
        private const string InstallEraFresh = "fresh";

        /// <summary>
        /// Test seam: when set, stands in for the machine-wide EditorPrefs that the install-era decision reads (the
        /// legacy probe keys) and writes (the verdict), so a test can play a fresh or an upgraded machine.
        /// </summary>
        internal static Dictionary<string, string> InstallEraPrefsForTests;

        /// <summary>
        /// The "bypass token" for a one-shot grant. Set by <see cref="TryGrantAndReturnArgs"/>,
        /// consumed by <see cref="ConsumeOneShotBypass"/>. ThreadStatic ensures different request threads don't interfere.
        ///
        /// The setter **must** call <see cref="ClearOneShotBypass"/> in a finally block — the consumption point is not
        /// guaranteed to be reached; see that method's comment. <see cref="_oneShotDeadlineUtc"/> is the second safety net.
        /// </summary>
        [ThreadStatic] private static string _currentOneShotSkill;

        /// <summary>
        /// The moment the token expires. Only one SkillRouter.Execute parameter check (millisecond-scale) separates
        /// setting from consumption, so any token outliving <see cref="OneShotLifetime"/> is a leftover, discarded not honored.
        /// </summary>
        [ThreadStatic] private static DateTime _oneShotDeadlineUtc;

        private static readonly TimeSpan OneShotLifetime = TimeSpan.FromSeconds(30);

        public static event Action OnChanged;

        static SkillsModeManager()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            RestorePreferencesAfterTestDomainReload();
        }

        // ===== Properties =====

        /// <summary>
        /// The current operating mode, per project. The setter persists to <see cref="ProjectPrefs"/> and raises <see cref="OnChanged"/>.
        /// With no explicit pref set, the getter applies the factory-default rule: an existing install (pre-v1.9
        /// UnitySkills_* keys present, decided once per machine — see IsExistingInstall) → <see cref="SkillsOperatingMode.Bypass"/>;
        /// a fresh install → <see cref="SkillsOperatingMode.Auto"/>.
        /// Never defaults to Approval.
        /// </summary>
        public static SkillsOperatingMode CurrentMode
        {
            get
            {
                if (ProjectPrefs.HasKey(PrefKeyMode))
                {
                    var raw = ProjectPrefs.GetString(PrefKeyMode, string.Empty);
                    if (Enum.TryParse<SkillsOperatingMode>(raw, true, out var parsed))
                        return parsed;
                }
                return IsExistingInstall() ? SkillsOperatingMode.Bypass : SkillsOperatingMode.Auto;
            }
            set
            {
                ProjectPrefs.SetString(PrefKeyMode, value.ToString());
                SkillsAuditLog.Append("mode_changed", new { mode = value.ToString().ToLowerInvariant() });
                RaiseChanged();
            }
        }

        /// <summary>
        /// When true (Approval mode only), an AI-initiated authorization request must first be approved on the
        /// Unity panel before <see cref="TryGrant"/> can succeed. Defaults to false, i.e. the Dialog channel
        /// (the AI calls grant directly after obtaining the user's consent in conversation).
        /// </summary>
        public static bool PanelApprovalRequired
        {
            get => ProjectPrefs.GetBool(PrefKeyPanelApproval, false);
            set
            {
                ProjectPrefs.SetBool(PrefKeyPanelApproval, value);
                RaiseChanged();
            }
        }

        /// <summary>
        /// A user-managed allowlist. Skills on this list pass <see cref="CheckAccess"/> regardless of the current
        /// mode and regardless of <see cref="IsForbiddenInSemi"/>. Replaces v1.9's persistent "GrantedSkills" list.
        /// </summary>
        public static IReadOnlyCollection<string> AllowlistSkills
        {
            get
            {
                EnsureAllowlistLoaded();
                lock (_allowlistLock)
                {
                    return _allowlist.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
                }
            }
        }

        internal static IReadOnlyCollection<string> AllowlistEntriesNeedingReview
        {
            get
            {
                EnsureAllowlistLoaded();
                lock (_allowlistLock)
                {
                    return _allowlistEntriesNeedingReview.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
                }
            }
        }

        public static IReadOnlyList<GrantRequest> PendingGrantRequests
        {
            get
            {
                CleanupExpired();
                return _grants.Values
                    .OrderBy(e => e.IssuedAtUtc)
                    .Select(ToPublic)
                    .ToList();
            }
        }

        // ===== Public API: Allowlist =====

        /// <summary>Splits a permission key (<c>"skill:action"</c> or <c>"skill"</c>) into its base skill and nullable action.</summary>
        internal static (string skill, string action) SplitPermissionKey(string permissionKey)
        {
            if (string.IsNullOrEmpty(permissionKey))
                return (string.Empty, null);
            int colon = permissionKey.IndexOf(':');
            if (colon > 0 && colon < permissionKey.Length - 1)
                return (permissionKey.Substring(0, colon), permissionKey.Substring(colon + 1));
            return (permissionKey, null);
        }

        /// <summary>
        /// Returns true when <paramref name="skillName"/> is allowlisted. If <paramref name="skillName"/> has the form
        /// <c>"skill:action"</c>, matches the exact entry first and then falls back to the whole-skill wildcard <c>"skill"</c>.
        /// </summary>
        public static bool IsInAllowlist(string skillName) => IsInAllowlist(skillName, null);

        /// <summary>
        /// Returns true when the <c>(skillName, action)</c> pair is allowlisted: checks exact <c>"skill:action"</c> first,
        /// then falls back to the whole-skill wildcard <c>"skill"</c>.
        /// </summary>
        public static bool IsInAllowlist(string skillName, string action)
        {
            if (string.IsNullOrWhiteSpace(skillName)) return false;
            EnsureAllowlistLoaded();
            lock (_allowlistLock)
            {
                if (!string.IsNullOrWhiteSpace(action))
                {
                    if (_allowlist.Contains($"{skillName}:{action}"))
                        return true;
                    return _allowlist.Contains(skillName);
                }

                if (_allowlist.Contains(skillName))
                    return true;

                int colon = skillName.IndexOf(':');
                if (colon > 0)
                    return _allowlist.Contains(skillName.Substring(0, colon));

                return false;
            }
        }

        /// <summary>
        /// Returns true only when the exact <paramref name="permissionKey"/> (<c>"skill"</c> or <c>"skill:action"</c>)
        /// is explicitly stored in the allowlist (without whole-skill wildcard fallback). Used by UI toggle controls.
        /// </summary>
        public static bool IsExactInAllowlist(string permissionKey)
        {
            if (string.IsNullOrWhiteSpace(permissionKey)) return false;
            EnsureAllowlistLoaded();
            lock (_allowlistLock)
            {
                return _allowlist.Contains(permissionKey);
            }
        }

        /// <summary>
        /// Adds a skill or <c>skill:action</c> permission key to the user's allowlist.
        /// Returns true if newly added, false if it already existed.
        /// Logs the "allowlist_add" audit event on a successful add.
        /// </summary>
        public static bool AddToAllowlist(string skillName)
        {
            if (string.IsNullOrWhiteSpace(skillName)) return false;
            EnsureAllowlistLoaded();
            bool added;
            lock (_allowlistLock)
            {
                added = _allowlist.Add(skillName);
                if (added) SaveAllowlistUnlocked();
            }
            if (added)
            {
                var (baseSkill, actionName) = SplitPermissionKey(skillName);
                SkillsAuditLog.Append("allowlist_add", new
                {
                    skill = baseSkill,
                    action = actionName,
                    permissionKey = skillName,
                    source = "panel"
                });
                RaiseChanged();
            }
            return added;
        }

        /// <summary>Adds a <c>skill:action</c> entry (or <c>skill</c> when <paramref name="action"/> is null/empty) to the allowlist.</summary>
        public static bool AddToAllowlist(string skillName, string action)
        {
            if (string.IsNullOrWhiteSpace(skillName)) return false;
            var key = string.IsNullOrWhiteSpace(action) ? skillName : $"{skillName}:{action}";
            return AddToAllowlist(key);
        }

        /// <summary>
        /// Removes a skill or <c>skill:action</c> permission key from the user's allowlist.
        /// Returns true if it previously existed, false otherwise.
        /// Logs the "allowlist_remove" audit event on success.
        /// </summary>
        public static bool RemoveFromAllowlist(string skillName)
        {
            if (string.IsNullOrWhiteSpace(skillName)) return false;
            EnsureAllowlistLoaded();
            bool removed;
            lock (_allowlistLock)
            {
                bool removedCurrent = _allowlist.Remove(skillName);
                bool removedLegacy = _allowlistEntriesNeedingReview.Remove(skillName);
                removed = removedCurrent || removedLegacy;
                if (removed) SaveAllowlistUnlocked();
            }
            if (removed)
            {
                var (baseSkill, actionName) = SplitPermissionKey(skillName);
                SkillsAuditLog.Append("allowlist_remove", new
                {
                    skill = baseSkill,
                    action = actionName,
                    permissionKey = skillName,
                    source = "panel"
                });
                RaiseChanged();
            }
            return removed;
        }

        /// <summary>Removes a <c>skill:action</c> entry (or <c>skill</c> when <paramref name="action"/> is null/empty) from the allowlist.</summary>
        public static bool RemoveFromAllowlist(string skillName, string action)
        {
            if (string.IsNullOrWhiteSpace(skillName)) return false;
            var key = string.IsNullOrWhiteSpace(action) ? skillName : $"{skillName}:{action}";
            return RemoveFromAllowlist(key);
        }

        /// <summary>Clears the entire allowlist. Logs the "allowlist_clear" audit event only if it was non-empty.</summary>
        public static void ClearAllowlist()
        {
            EnsureAllowlistLoaded();
            int count;
            lock (_allowlistLock)
            {
                count = _allowlist.Count + _allowlistEntriesNeedingReview.Count;
                _allowlist.Clear();
                _allowlistEntriesNeedingReview.Clear();
                if (count > 0) SaveAllowlistUnlocked();
            }
            if (count > 0)
            {
                SkillsAuditLog.Append("allowlist_clear", new { count, source = "panel" });
                RaiseChanged();
            }
        }

        // ===== Public API: Authorization Lifecycle =====

        /// <summary>
        /// Issues a new authorization request token, bound to (permissionKey, argsHash, channel, TTL).
        /// For multi-action skills, <paramref name="permissionKey"/> has the form <c>"skill:action"</c>;
        /// for single-action skills it is <c>"skill"</c>.
        /// The AI later replays this token via <see cref="TryGrant"/>. On the Panel channel, this token also
        /// appears in <see cref="PendingGrantRequests"/> for the panel side to approve/deny.
        ///
        /// The full argsJson is also cached on the entry for Plan B single-step execution replay.
        /// </summary>
        public static (string token, int ttlSeconds, ApprovalChannel channel)
            IssueGrantRequest(string permissionKey, string argsJson)
        {
            CleanupExpired();
            EnforceCapacity();

            var channel = PanelApprovalRequired ? ApprovalChannel.Panel : ApprovalChannel.Dialog;
            var nowUtc = DateTime.UtcNow;
            var entry = new GrantEntry
            {
                Token = GenerateToken(),
                SkillName = permissionKey ?? string.Empty,
                ArgsHash = HashArgs(argsJson),
                ArgsSummary = SummarizeArgs(argsJson),
                ArgsJson = argsJson ?? string.Empty,
                IssuedAtUtc = nowUtc,
                ExpiresAtUtc = nowUtc.AddSeconds(DefaultGrantTtlSeconds),
                Channel = channel,
                ApprovedByPanel = false,
                OneShotConsumed = false,
            };
            _grants[entry.Token] = entry;

            var (baseSkill, actionName) = SplitPermissionKey(entry.SkillName);
            SkillsAuditLog.Append("mode_restricted_hit", new
            {
                skill = baseSkill,
                action = actionName,
                permissionKey = entry.SkillName,
                grantToken = entry.Token,
                channel = ChannelToWire(channel),
                argsSummary = entry.ArgsSummary,
            });
            RaiseChanged();
            return (entry.Token, DefaultGrantTtlSeconds, channel);
        }

        private static bool MatchesGrantSkillName(string entryPermissionKey, string requestedSkillOrKey)
        {
            if (string.IsNullOrEmpty(requestedSkillOrKey)) return false;
            if (string.Equals(entryPermissionKey, requestedSkillOrKey, StringComparison.OrdinalIgnoreCase))
                return true;
            var (baseSkill, actionName) = SplitPermissionKey(entryPermissionKey);
            return !string.IsNullOrEmpty(actionName) &&
                   string.Equals(baseSkill, requestedSkillOrKey, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Consumes an authorization token. Returns true only when the outcome is fully Granted.
        /// HTTP handlers that need to distinguish PendingApproval from Invalid should use <see cref="TryGrantDetailed"/> instead.
        /// </summary>
        public static bool TryGrant(string skillName, string token, string argsJson)
            => TryGrantDetailed(skillName, token, argsJson) == GrantOutcome.Granted;

        /// <summary>
        /// Same as <see cref="TryGrant"/>, but returns a finer-grained result so the caller can map
        /// PendingApproval to GRANT_PENDING_APPROVAL and Invalid to INVALID_TOKEN.
        ///
        /// The Granted branch **no longer** calls AddGranted/AddToAllowlist; a grant only clears the current call,
        /// the permanent allowlist is managed manually by the user on the panel. The entry is consumed and removed on Granted.
        /// </summary>
        public static GrantOutcome TryGrantDetailed(string skillName, string token, string argsJson)
        {
            if (string.IsNullOrWhiteSpace(token)) return GrantOutcome.Invalid;
            if (!_grants.TryGetValue(token, out var entry)) return GrantOutcome.Invalid;

            if (DateTime.UtcNow > entry.ExpiresAtUtc)
            {
                _grants.TryRemove(token, out _);
                RaiseChanged();
                return GrantOutcome.Invalid;
            }
            if (!MatchesGrantSkillName(entry.SkillName, skillName))
                return GrantOutcome.Invalid;
            if (!string.Equals(entry.ArgsHash, HashArgs(argsJson), StringComparison.Ordinal))
                return GrantOutcome.Invalid;

            if (entry.Channel == ApprovalChannel.Panel && !entry.ApprovedByPanel)
                return GrantOutcome.PendingApproval;

            // Granted — free the token slot and audit. One-shot semantics: no longer written to the permanent allowlist.
            _grants.TryRemove(token, out _);
            int tokenAgeSec = (int)Math.Max(0, (DateTime.UtcNow - entry.IssuedAtUtc).TotalSeconds);
            var (baseSkill, actionName) = SplitPermissionKey(entry.SkillName);
            SkillsAuditLog.Append("grant", new
            {
                skill = baseSkill,
                action = actionName,
                permissionKey = entry.SkillName,
                token,
                channel = ChannelToWire(entry.Channel),
                tokenAgeSec,
            });
            RaiseChanged();
            return GrantOutcome.Granted;
        }

        /// <summary>
        /// Panel-side approve. **No longer** writes the skill permanently to the allowlist; instead it just sets
        /// <c>entry.ApprovedByPanel = true</c>, keeping the entry so the AI's subsequent <see cref="TryGrant"/>
        /// (or Plan B's <see cref="TryGrantAndReturnArgs"/>) can take the Granted branch and trigger one-shot execution.
        /// </summary>
        public static bool Approve(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return false;
            if (!_grants.TryGetValue(token, out var entry)) return false;
            if (DateTime.UtcNow > entry.ExpiresAtUtc)
            {
                _grants.TryRemove(token, out _);
                RaiseChanged();
                return false;
            }
            // One-shot: only mark it, don't write the allowlist, and don't remove the entry — the entry is only removed after a subsequent TryGrant succeeds.
            entry.ApprovedByPanel = true;
            var (baseSkill, actionName) = SplitPermissionKey(entry.SkillName);
            SkillsAuditLog.Append("approve", new
            {
                skill = baseSkill,
                action = actionName,
                permissionKey = entry.SkillName,
                token,
                source = "panel"
            });
            RaiseChanged();
            return true;
        }

        /// <summary>Panel-side deny: removes the pending entry and does not grant access.</summary>
        public static bool Deny(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return false;
            if (!_grants.TryRemove(token, out var entry)) return false;
            var (baseSkill, actionName) = SplitPermissionKey(entry.SkillName);
            SkillsAuditLog.Append("deny", new
            {
                skill = baseSkill,
                action = actionName,
                permissionKey = entry.SkillName,
                token,
                source = "panel"
            });
            RaiseChanged();
            return true;
        }

        // ===== Obsolete forwarders (kept for one version until HTTP/UI switch over) =====

        /// <summary>
        /// Obsolete: use <see cref="AllowlistSkills"/>. Kept as an HTTP/UI compatibility forwarder for the v1.9 → v1.9.x split transition period.
        /// </summary>
        [Obsolete("Use AllowlistSkills. v1.9 'Granted' was renamed to 'Allowlist' with new semantics.")]
        public static IReadOnlyCollection<string> GrantedSkills => AllowlistSkills;

        /// <summary>
        /// Obsolete: use <see cref="RemoveFromAllowlist"/>. Kept as an HTTP/UI compatibility forwarder for the v1.9 → v1.9.x split transition period.
        /// </summary>
        [Obsolete("Use RemoveFromAllowlist. v1.9 'Revoke' was renamed to clarify the new Allowlist semantics.")]
        public static void Revoke(string skillName) => RemoveFromAllowlist(skillName);

        /// <summary>
        /// Obsolete: use <see cref="ClearAllowlist"/>. Kept as an HTTP/UI compatibility forwarder for the v1.9 → v1.9.x split transition period.
        /// </summary>
        [Obsolete("Use ClearAllowlist. v1.9 'RevokeAll' was renamed to clarify the new Allowlist semantics.")]
        public static void RevokeAll() => ClearAllowlist();
    }
}

// Producer:Betsy
