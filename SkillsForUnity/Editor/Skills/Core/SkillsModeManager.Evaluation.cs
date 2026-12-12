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
    public static partial class SkillsModeManager
    {
        // ===== Internal (called by SkillRouter / SkillsHttpServer) =====

        /// <summary>
        /// Determines whether a resolved <see cref="EffectiveSkillPolicy"/> may execute under the current operating mode + allowlist state.
        /// Evaluates one-shot bypass, allowlist (<c>skill:action</c> then <c>skill</c> wildcard), and NeverInSemi on <paramref name="policy"/>.
        /// </summary>
        public static AccessResult CheckAccess(EffectiveSkillPolicy policy)
        {
            if (policy == null) return AccessResult.Allowed;
            var mode = CurrentMode;

            if (mode == SkillsOperatingMode.Bypass)
                return AccessResult.Allowed;

            // 2. One-shot bypass must precede IsForbiddenInSemi — otherwise grant Plan B re-entry would be blocked by the forbidden list.
            if (ConsumeOneShotBypass(policy.PermissionKey))
                return AccessResult.Allowed;

            // 3. Allowlist must precede IsForbiddenInSemi — the user's allowlist has the highest priority.
            if (IsInAllowlist(policy.SkillName, policy.Action))
                return AccessResult.Allowed;

            if (IsForbiddenInSemi(policy))
                return AccessResult.Forbidden;

            if (mode == SkillsOperatingMode.Auto)
                return AccessResult.Allowed;
            if (policy.Mode == SkillMode.SemiAuto) return AccessResult.Allowed;

            return AccessResult.NeedsGrant;
        }

        /// <summary>Backwards-compatible single-skill overload of <see cref="CheckAccess(EffectiveSkillPolicy)"/>.</summary>
        internal static AccessResult CheckAccess(SkillRouter.SkillInfo skill)
        {
            if (skill == null) return AccessResult.Allowed;
            return CheckAccess(skill.ResolvePolicy());
        }

        /// <summary>
        /// Plan B single-step execution entry point (HTTP endpoint only): attempts to consume the grant token; on
        /// success it returns the cached original argsJson and sets the ThreadStatic one-shot bypass token to the
        /// entry's permissionKey (<c>skill:action</c> or <c>skill</c>), while returning the base skill name so
        /// <c>SkillRouter.Execute(cachedSkill, cachedArgs)</c> dispatches directly.
        /// </summary>
        internal static (GrantOutcome outcome, string skillName, string cachedArgsJson)
            TryGrantAndReturnArgs(string skillName, string token, string argsJson)
        {
            if (string.IsNullOrWhiteSpace(token)) return (GrantOutcome.Invalid, null, null);
            if (!_grants.TryGetValue(token, out var entry)) return (GrantOutcome.Invalid, null, null);

            if (DateTime.UtcNow > entry.ExpiresAtUtc)
            {
                _grants.TryRemove(token, out _);
                RaiseChanged();
                return (GrantOutcome.Invalid, null, null);
            }
            if (!MatchesGrantSkillName(entry.SkillName, skillName))
                return (GrantOutcome.Invalid, null, null);
            if (!string.Equals(entry.ArgsHash, HashArgs(argsJson), StringComparison.Ordinal))
                return (GrantOutcome.Invalid, null, null);

            if (entry.Channel == ApprovalChannel.Panel && !entry.ApprovedByPanel)
                return (GrantOutcome.PendingApproval, null, null);

            // Granted — consume the entry, set one-shot on the full permissionKey, audit.
            _grants.TryRemove(token, out _);
            entry.OneShotConsumed = true;
            SetOneShotBypass(entry.SkillName);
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
                oneShot = true,
            });
            RaiseChanged();
            return (GrantOutcome.Granted, baseSkill, entry.ArgsJson);
        }

        /// <summary>
        /// Consumes the current thread's one-shot bypass token. On a hit (<c>_currentOneShotSkill</c> equals
        /// <paramref name="permissionKey"/>, case-insensitive, within its lifetime window), clears it and returns true;
        /// otherwise returns false. An expired token is discarded outright with a warning — it can only come from
        /// a path that missed <see cref="ClearOneShotBypass"/>, and honoring it would silently bypass the Approval gate.
        /// </summary>
        internal static bool ConsumeOneShotBypass(string permissionKey)
        {
            var current = _currentOneShotSkill;
            if (string.IsNullOrEmpty(current)) return false;

            if (DateTime.UtcNow > _oneShotDeadlineUtc)
            {
                ClearOneShotBypass();
                SkillsLogger.LogWarning(
                    $"Discarded a stale one-shot grant token for '{current}' (not consumed). " +
                    "Some grant path failed to clear it; the current request is re-checked against the operating mode.");
                return false;
            }

            if (string.IsNullOrEmpty(permissionKey)) return false;
            if (!string.Equals(current, permissionKey, StringComparison.OrdinalIgnoreCase)) return false;
            ClearOneShotBypass();
            return true;
        }

        private static void SetOneShotBypass(string permissionKey)
        {
            _currentOneShotSkill = permissionKey;
            _oneShotDeadlineUtc = DateTime.UtcNow + OneShotLifetime;
        }

        /// <summary>
        /// Unconditionally clears the current thread's one-shot bypass token. **The setter must call this in a
        /// finally block**: the consumption point <see cref="CheckAccess(EffectiveSkillPolicy)"/> sits after
        /// SkillRouter.Execute's four parameter checks (UnknownParam / MissingParam / TypeMismatch / SemanticInvalid).
        /// </summary>
        public static void ClearOneShotBypass()
        {
            _currentOneShotSkill = null;
            _oneShotDeadlineUtc = default;
        }

        /// <summary>
        /// Returns true when the resolved <see cref="EffectiveSkillPolicy"/> must be blocked in any non-Bypass mode
        /// unless allowlisted. Driven purely by metadata (Delete / MayEnterPlayMode / MayTriggerReload / RiskLevel="high").
        /// </summary>
        public static bool IsForbiddenInSemi(EffectiveSkillPolicy policy)
        {
            if (policy == null) return false;
            return policy.Operation.HasFlag(SkillOperation.Delete)
                || policy.MayEnterPlayMode
                || policy.MayTriggerReload
                || string.Equals(policy.RiskLevel, "high", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Returns true when a specific <see cref="SkillActionInfo"/> is classified as never-in-semi.</summary>
        public static bool IsForbiddenInSemi(SkillActionInfo action)
        {
            if (action == null) return false;
            return action.Operation.HasFlag(SkillOperation.Delete)
                || action.MayEnterPlayMode
                || action.MayTriggerReload
                || string.Equals(action.RiskLevel, "high", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Backwards-compatible single-skill overload of <see cref="IsForbiddenInSemi(EffectiveSkillPolicy)"/>.</summary>
        internal static bool IsForbiddenInSemi(SkillRouter.SkillInfo s)
        {
            if (s == null) return false;
            return s.Operation.HasFlag(SkillOperation.Delete)
                || s.MayEnterPlayMode
                || s.MayTriggerReload
                || string.Equals(s.RiskLevel, "high", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The wire string for the operating mode ("approval"|"auto"|"bypass").</summary>
        internal static string ModeToWire(SkillsOperatingMode mode) => mode.ToString().ToLowerInvariant();

        /// <summary>The wire string for the approval channel ("dialog"|"panel").</summary>
        internal static string ChannelToWire(ApprovalChannel channel) => channel.ToString().ToLowerInvariant();

        /// <summary>The wire string for SkillMode ("semi"|"full"), used by the /skills listing.</summary>
        internal static string SkillModeToWire(SkillMode mode) =>
            mode == SkillMode.SemiAuto ? "semi" : "full";

        /// <summary>Default approval-mode behavior ("forbid"|"grant"|"allow") for a resolved <see cref="EffectiveSkillPolicy"/>.</summary>
        public static string ApprovalBehaviorForPolicy(EffectiveSkillPolicy policy)
        {
            if (policy == null) return "allow";
            if (IsForbiddenInSemi(policy)) return "forbid";
            return policy.Mode == SkillMode.SemiAuto ? "allow" : "grant";
        }

        /// <summary>Default approval-mode behavior ("forbid"|"grant"|"allow") for a <see cref="SkillActionInfo"/>.</summary>
        public static string ApprovalBehaviorForAction(SkillActionInfo action)
        {
            if (action == null) return "allow";
            if (IsForbiddenInSemi(action)) return "forbid";
            return action.Mode == SkillMode.SemiAuto ? "allow" : "grant";
        }

        /// <summary>
        /// The wire string for a skill's default behavior under <see cref="SkillsOperatingMode.Approval"/> mode,
        /// ignoring the user allowlist and one-shot bypass state.
        /// </summary>
        internal static string ApprovalBehaviorForSkill(SkillRouter.SkillInfo skill)
        {
            if (skill == null) return "allow";
            if (IsForbiddenInSemi(skill)) return "forbid";
            return skill.Mode == SkillMode.SemiAuto ? "allow" : "grant";
        }

        /// <summary>Test-only: resets all state (allowlist, pending items, prefs, migration marker) to a clean initial state.</summary>
        internal static void ResetForTests()
        {
            CapturePreferencesForTestRecovery();
            _grants.Clear();
            lock (_allowlistLock)
            {
                _allowlistEntriesNeedingReview = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _allowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }
            ClearOneShotBypass();
            ProjectPrefs.DeleteKey(PrefKeyMode);
            ProjectPrefs.DeleteKey(PrefKeyPanelApproval);
            ProjectPrefs.DeleteKey(PrefKeyAllowlist);
            ProjectPrefs.DeleteKey(PrefKeyActionAllowlist);
            ProjectPrefs.DeleteKey(PrefKeyMigrationDone);
            ProjectPrefs.DeleteKey(PrefKeyLegacyGranted);
            RaiseChanged();
        }

        /// <summary>
        /// Test-only: drops the cached allowlist after a test switched the settings store (or rewrote its values), so the
        /// next read loads it — and runs the one-time migration check — from the store now in use; notifies subscribers.
        /// </summary>
        internal static void ReloadPreferencesForTests()
        {
            lock (_allowlistLock)
            {
                _allowlist = null;
            }
            RaiseChanged();
        }

        /// <summary>Test-only: clears the recovery data after the fixture has restored the original preferences.</summary>
        internal static void CompleteTestPreferenceRecovery()
        {
            ClearTestPreferenceRecovery();
        }

        /// <summary>Test-only: simulates the recovery process the static constructor runs after a domain reload.</summary>
        internal static void RestorePreferencesAfterTestDomainReload()
        {
            if (!SessionState.GetBool(TestRecoveryActiveKey, false)) return;

            if (string.Equals(SessionState.GetString(TestRecoverySettingsFileKey, string.Empty),
                    ProjectPrefs.SettingsFilePath, StringComparison.Ordinal))
            {
                RestoreStringPreference(PrefKeyMode, TestRecoveryModeExistsKey, TestRecoveryModeValueKey);
                RestoreBoolPreference(PrefKeyPanelApproval, TestRecoveryPanelApprovalExistsKey,
                    TestRecoveryPanelApprovalValueKey);
                RestoreStringPreference(PrefKeyAllowlist, TestRecoveryAllowlistExistsKey,
                    TestRecoveryAllowlistValueKey);
                RestoreStringPreference(PrefKeyActionAllowlist, TestRecoveryActionAllowlistExistsKey,
                    TestRecoveryActionAllowlistValueKey);
                RestoreBoolPreference(PrefKeyMigrationDone, TestRecoveryMigrationExistsKey,
                    TestRecoveryMigrationValueKey);
                RestoreStringPreference(PrefKeyLegacyGranted, TestRecoveryLegacyGrantedExistsKey,
                    TestRecoveryLegacyGrantedValueKey);
            }
            ClearTestPreferenceRecovery();
        }

        /// <summary>Looks up a pending authorization entry by token (internal use — SkillRouter uses this to expose argsSummary).</summary>
        internal static GrantRequest PeekPending(string token)
        {
            if (string.IsNullOrEmpty(token)) return null;
            return _grants.TryGetValue(token, out var entry) ? ToPublic(entry) : null;
        }

        /// <summary>
        /// Returns the entry's cached original argsJson for this token, so the Plan B single-step execution endpoint
        /// can backfill it when the client doesn't pass args. Returns null if the token is missing/expired. Does not consume the entry.
        /// </summary>
        internal static string TryPeekArgsJson(string token)
        {
            if (string.IsNullOrEmpty(token)) return null;
            if (!_grants.TryGetValue(token, out var entry)) return null;
            if (DateTime.UtcNow > entry.ExpiresAtUtc) return null;
            return entry.ArgsJson;
        }

        /// <summary>Test-only: peeks at a pending entry by token.</summary>
        internal static GrantRequest PeekPendingForTests(string token) => PeekPending(token);

        // ===== Helper methods =====

        private static GrantRequest ToPublic(GrantEntry e) => new GrantRequest
        {
            Token = e.Token,
            SkillName = e.SkillName,
            ArgsSummary = e.ArgsSummary,
            ExpiresAtUtc = e.ExpiresAtUtc,
            ApprovedByPanel = e.ApprovedByPanel,
            Channel = ChannelToWire(e.Channel),
        };

        private static void RaiseChanged()
        {
            try { OnChanged?.Invoke(); }
            catch (Exception ex) { SkillsLogger.LogWarning($"ModeManager OnChanged handler threw: {ex.Message}"); }
        }

        private static void EnsureAllowlistLoaded()
        {
            if (_allowlist != null) return;
            lock (_allowlistLock)
            {
                if (_allowlist != null) return;
                _allowlistEntriesNeedingReview = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _allowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (ProjectPrefs.HasKey(PrefKeyActionAllowlist))
                {
                    try
                    {
                        var state = JObject.Parse(ProjectPrefs.GetString(PrefKeyActionAllowlist));
                        _allowlist.UnionWith(ReadEntries(state["active"] as JArray));
                        _allowlistEntriesNeedingReview.UnionWith(ReadEntries(state["needsReview"] as JArray));
                    }
                    catch (JsonException)
                    {
                        // A corrupt new-format preference must not reactivate previously revoked legacy grants.
                    }
                    return;
                }

                _allowlist.UnionWith(ReadLegacyEntries(PrefKeyAllowlist));
                MigrateLegacyGrantedToAllowlist();
                MigrateActionPermissions();
            }
        }

        /// <summary>
        /// One-time migration of old <c>UnitySkills_GrantedSkills</c> data to the new
        /// <c>UnitySkills_AllowlistSkills</c>. Idempotency is guaranteed via <see cref="PrefKeyMigrationDone"/>.
        /// The old key is intentionally not deleted, kept as a rollback marker.
        ///
        /// Must be called while holding <see cref="_allowlistLock"/> (guaranteed by <see cref="EnsureAllowlistLoaded"/>).
        /// </summary>
        private static void MigrateLegacyGrantedToAllowlist()
        {
            if (ProjectPrefs.GetBool(PrefKeyMigrationDone, false)) return;

            int previouslyAllowed = _allowlist.Count;
            _allowlist.UnionWith(ReadLegacyEntries(PrefKeyLegacyGranted));
            int migrated = _allowlist.Count - previouslyAllowed;
            if (migrated > 0)
                ProjectPrefs.SetString(PrefKeyAllowlist, WriteEntries(_allowlist).ToString(Formatting.None));
            ProjectPrefs.SetBool(PrefKeyMigrationDone, true);
            SkillsAuditLog.Append("allowlist_migrated", new { count = migrated, source = "v1.9_granted" });
        }

        private static void MigrateActionPermissions()
        {
            int restored = 0;
            foreach (var legacyName in _allowlist.ToArray())
            {
                if (SkillMisnomers.EquivalentPermissionKeys.TryGetValue(legacyName, out var permissionKey))
                {
                    _allowlist.Remove(legacyName);
                    _allowlist.Add(permissionKey);
                    restored++;
                }
                else if (SkillMisnomers.TryGetCorrection(legacyName, out _))
                {
                    _allowlist.Remove(legacyName);
                    _allowlistEntriesNeedingReview.Add(legacyName);
                }
            }

            // Save active permissions and review entries together. The preference also distinguishes future,
            // explicit resource grants from legacy standalone names even after a domain reload.
            SaveAllowlistUnlocked();
            if (restored > 0 || _allowlistEntriesNeedingReview.Count > 0)
                SkillsAuditLog.Append("allowlist_migrated", new
                {
                    count = restored,
                    needsReview = _allowlistEntriesNeedingReview.Count,
                    source = "action_permissions"
                });
        }

        private static IEnumerable<string> ReadLegacyEntries(string key)
        {
            var raw = ProjectPrefs.GetString(key, string.Empty);
            if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
            try { return ReadEntries(JArray.Parse(raw)); }
            catch (JsonException) { return Array.Empty<string>(); }
        }

        private static IEnumerable<string> ReadEntries(JArray entries) => entries == null
            ? Enumerable.Empty<string>()
            : entries.Where(entry => entry.Type == JTokenType.String).Select(entry => entry.Value<string>())
                .Where(value => !string.IsNullOrWhiteSpace(value));

        private static JArray WriteEntries(IEnumerable<string> entries) =>
            new JArray(entries.OrderBy(entry => entry, StringComparer.OrdinalIgnoreCase));

        private static void SaveAllowlistUnlocked()
        {
            var state = new JObject
            {
                ["active"] = WriteEntries(_allowlist),
                ["needsReview"] = WriteEntries(_allowlistEntriesNeedingReview)
            };
            ProjectPrefs.SetString(PrefKeyActionAllowlist, state.ToString(Formatting.None));
        }

        private static void CleanupExpired()
        {
            var nowUtc = DateTime.UtcNow;
            bool any = false;
            foreach (var kv in _grants)
            {
                if (nowUtc > kv.Value.ExpiresAtUtc && _grants.TryRemove(kv.Key, out _))
                    any = true;
            }
            if (any) RaiseChanged();
        }

        private static void EnforceCapacity()
        {
            if (_grants.Count < MaxLiveGrants) return;
            foreach (var key in _grants.Keys)
            {
                if (_grants.Count < MaxLiveGrants) break;
                _grants.TryRemove(key, out _);
            }
        }

        private static string GenerateToken()
        {
            var bytes = new byte[16];
            using (var rng = RandomNumberGenerator.Create())
                rng.GetBytes(bytes);
            return Convert.ToBase64String(bytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
        }

        private static string HashArgs(string argsJson)
        {
            var normalized = (argsJson ?? string.Empty).Trim();
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(normalized));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static void CapturePreferencesForTestRecovery()
        {
            if (SessionState.GetBool(TestRecoveryActiveKey, false)) return;
            var settingsFile = ProjectPrefs.SettingsFilePath;
            if (settingsFile == null) return;

            StoreStringPreference(PrefKeyMode, TestRecoveryModeExistsKey, TestRecoveryModeValueKey);
            StoreBoolPreference(PrefKeyPanelApproval, TestRecoveryPanelApprovalExistsKey,
                TestRecoveryPanelApprovalValueKey);
            StoreStringPreference(PrefKeyAllowlist, TestRecoveryAllowlistExistsKey,
                TestRecoveryAllowlistValueKey);
            StoreStringPreference(PrefKeyActionAllowlist, TestRecoveryActionAllowlistExistsKey,
                TestRecoveryActionAllowlistValueKey);
            StoreBoolPreference(PrefKeyMigrationDone, TestRecoveryMigrationExistsKey,
                TestRecoveryMigrationValueKey);
            StoreStringPreference(PrefKeyLegacyGranted, TestRecoveryLegacyGrantedExistsKey,
                TestRecoveryLegacyGrantedValueKey);
            SessionState.SetString(TestRecoverySettingsFileKey, settingsFile);
            SessionState.SetBool(TestRecoveryActiveKey, true);
        }

        private static void StoreStringPreference(string preferenceKey, string existsKey, string valueKey)
        {
            var exists = ProjectPrefs.HasKey(preferenceKey);
            SessionState.SetBool(existsKey, exists);
            SessionState.SetString(valueKey, exists ? ProjectPrefs.GetString(preferenceKey) : string.Empty);
        }

        private static void StoreBoolPreference(string preferenceKey, string existsKey, string valueKey)
        {
            var exists = ProjectPrefs.HasKey(preferenceKey);
            SessionState.SetBool(existsKey, exists);
            SessionState.SetBool(valueKey, exists && ProjectPrefs.GetBool(preferenceKey));
        }

        private static void RestoreStringPreference(string preferenceKey, string existsKey, string valueKey)
        {
            if (SessionState.GetBool(existsKey, false))
                ProjectPrefs.SetString(preferenceKey, SessionState.GetString(valueKey, string.Empty));
            else
                ProjectPrefs.DeleteKey(preferenceKey);
        }

        private static void RestoreBoolPreference(string preferenceKey, string existsKey, string valueKey)
        {
            if (SessionState.GetBool(existsKey, false))
                ProjectPrefs.SetBool(preferenceKey, SessionState.GetBool(valueKey, false));
            else
                ProjectPrefs.DeleteKey(preferenceKey);
        }

        private static void ClearTestPreferenceRecovery()
        {
            SessionState.EraseBool(TestRecoveryActiveKey);
            SessionState.EraseString(TestRecoverySettingsFileKey);
            SessionState.EraseBool(TestRecoveryModeExistsKey);
            SessionState.EraseString(TestRecoveryModeValueKey);
            SessionState.EraseBool(TestRecoveryPanelApprovalExistsKey);
            SessionState.EraseBool(TestRecoveryPanelApprovalValueKey);
            SessionState.EraseBool(TestRecoveryAllowlistExistsKey);
            SessionState.EraseString(TestRecoveryAllowlistValueKey);
            SessionState.EraseBool(TestRecoveryActionAllowlistExistsKey);
            SessionState.EraseString(TestRecoveryActionAllowlistValueKey);
            SessionState.EraseBool(TestRecoveryMigrationExistsKey);
            SessionState.EraseBool(TestRecoveryMigrationValueKey);
            SessionState.EraseBool(TestRecoveryLegacyGrantedExistsKey);
            SessionState.EraseString(TestRecoveryLegacyGrantedValueKey);
        }

        /// <summary>
        /// Generates a short, readable args summary for the panel and audit log.
        /// Keeps top-level scalar key=value pairs; nested objects are always replaced with "{...}".
        /// </summary>
        internal static string SummarizeArgs(string argsJson)
        {
            if (string.IsNullOrWhiteSpace(argsJson)) return string.Empty;
            try
            {
                var obj = JObject.Parse(argsJson);
                var parts = new List<string>();
                foreach (var prop in obj.Properties())
                {
                    string val;
                    switch (prop.Value.Type)
                    {
                        case JTokenType.Object: val = "{...}"; break;
                        case JTokenType.Array:  val = $"[{((JArray)prop.Value).Count}]"; break;
                        case JTokenType.String: val = prop.Value.ToString(); break;
                        default: val = prop.Value.ToString(Formatting.None); break;
                    }
                    if (val.Length > 32) val = val.Substring(0, 29) + "...";
                    parts.Add($"{prop.Name}={val}");
                    if (parts.Count >= 6) break;
                }
                var joined = string.Join(", ", parts);
                if (joined.Length > MaxArgsSummaryChars)
                    joined = joined.Substring(0, MaxArgsSummaryChars - 3) + "...";
                return joined;
            }
            catch
            {
                var s = argsJson.Trim();
                return s.Length > MaxArgsSummaryChars ? s.Substring(0, MaxArgsSummaryChars - 3) + "..." : s;
            }
        }

        /// <summary>
        /// Whether this machine used the package before the mode system existed (pre-v1.9) → default to Bypass so the
        /// upgrade is behavior-neutral. Decided once per machine: the first evaluation runs the legacy probe and stores
        /// the verdict in the machine-wide <c>UnitySkills_InstallEra</c> EditorPrefs key, and every later evaluation
        /// returns it. Otherwise a fresh install would turn "existing" as soon as the user changed a machine-wide
        /// setting (language, log level, keep-alive), and every project that never chose a mode would fall back to Bypass.
        /// </summary>
        private static bool IsExistingInstall()
        {
            if (ExistingInstallOverrideForTests.HasValue)
                return ExistingInstallOverrideForTests.Value;

            var stored = InstallEraPrefsForTests != null
                ? (InstallEraPrefsForTests.TryGetValue(PrefKeyInstallEra, out var value) ? value : string.Empty)
                : EditorPrefs.GetString(PrefKeyInstallEra, string.Empty);
            if (stored == InstallEraExisting) return true;
            if (stored == InstallEraFresh) return false;

            bool existing = HasPreModeSystemPrefs();
            var verdict = existing ? InstallEraExisting : InstallEraFresh;
            if (InstallEraPrefsForTests != null) InstallEraPrefsForTests[PrefKeyInstallEra] = verdict;
            else EditorPrefs.SetString(PrefKeyInstallEra, verdict);
            return existing;
        }

        /// <summary>
        /// The legacy probe: any of these machine-wide UnitySkills_* EditorPrefs keys means the package was in use
        /// before the mode system. Only EditorPrefs counts — the settings 3.0 keeps per project never write these keys
        /// there, so they cannot change the verdict.
        /// </summary>
        private static bool HasPreModeSystemPrefs()
        {
            return HasMachinePref("UnitySkills_RequireConfirmation")
                || HasMachinePref("UnitySkills_PreferredPort")
                || HasMachinePref("UnitySkills_LogLevel")
                || HasMachinePref("UnitySkills_TelemetryEnabled")
                || HasMachinePref("UnitySkills_Language")
                || HasMachinePref("UnitySkills_GuideMode")
                || HasMachinePref("UnitySkills_RequestTimeoutMinutes")
                || HasMachinePref("UnitySkills_KeepAliveIntervalSeconds")
                || HasMachinePref("UnitySkills_AutoInstallPackagesOnStartup");
        }

        private static bool HasMachinePref(string key) =>
            InstallEraPrefsForTests != null ? InstallEraPrefsForTests.ContainsKey(key) : EditorPrefs.HasKey(key);

        /// <summary>
        /// Shared upgrade-default probe for settings that were introduced after the initial
        /// package release; the permission panel's <c>PermissionUiHelpers.IsExistingInstall</c>
        /// delegates here. Callers must not infer installation age from the presence of a setting
        /// that was introduced in the current release.
        /// </summary>
        internal static bool IsExistingInstallForDefaults() => IsExistingInstall();
    }
}

// Producer:Betsy
