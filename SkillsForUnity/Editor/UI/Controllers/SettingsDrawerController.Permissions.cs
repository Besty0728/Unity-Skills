using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;


namespace UnitySkills
{
    public partial class SettingsDrawerController
    {
        // ===== Permissions group helpers =====

        private void SyncModeDropdownValue(SkillsOperatingMode mode)
        {
            if (_modeDropdown == null) return;
            int idx = Array.IndexOf(_modeOrder, mode);
            if (idx < 0 || idx >= _modeDropdown.choices.Count) return;
            _modeDropdown.SetValueWithoutNotify(_modeDropdown.choices[idx]);
        }

        // The index is looked up back into the enum via _dryRunPolicyOrder, not through the localized text.
        private void ApplyDryRunPolicyChoice(string choice)
        {
            if (_dryRunPolicyDropdown == null) return;
            int idx = _dryRunPolicyDropdown.choices.IndexOf(choice);
            if (idx < 0 || idx >= _dryRunPolicyOrder.Length) return;
            var target = _dryRunPolicyOrder[idx];
            if (DryRunPolicyService.Current != target)
                DryRunPolicyService.Current = target; // The setter raises OnChanged -> RefreshDryRunPolicyUi
        }

        private void RefreshDryRunPolicyUi()
        {
            var policy = DryRunPolicyService.Current;
            int idx = Array.IndexOf(_dryRunPolicyOrder, policy);
            if (_dryRunPolicyDropdown != null && idx >= 0 && idx < _dryRunPolicyDropdown.choices.Count)
                _dryRunPolicyDropdown.SetValueWithoutNotify(_dryRunPolicyDropdown.choices[idx]);
            if (_dryRunPolicyHint == null) return;
            switch (policy)
            {
                case DryRunPolicy.HighRisk:
                    _dryRunPolicyHint.text = SkillsLocalization.Get("dryrun_policy_high_risk_hint");
                    break;
                case DryRunPolicy.AllWrites:
                    _dryRunPolicyHint.text = SkillsLocalization.Get("dryrun_policy_all_writes_hint");
                    break;
                default:
                    _dryRunPolicyHint.text = SkillsLocalization.Get("dryrun_policy_off_hint");
                    break;
            }
        }

        private void ApplyModeHintText(SkillsOperatingMode mode)
        {
            if (_modeHint == null) return;
            switch (mode)
            {
                case SkillsOperatingMode.Approval:
                    _modeHint.text = SkillsLocalization.Get("perm_mode_approval_hint");
                    break;
                case SkillsOperatingMode.Auto:
                    _modeHint.text = SkillsLocalization.Get("perm_mode_auto_hint");
                    break;
                case SkillsOperatingMode.Bypass:
                    _modeHint.text = SkillsLocalization.Get("perm_mode_bypass_hint");
                    break;
                default:
                    _modeHint.text = string.Empty;
                    break;
            }
        }

        /// <summary>
        /// Unity CLI group: title/button text + binding-status hint. Binding happens in
        /// UnityCliWindow; the drawer only needs to fetch the latest state once per localization


        /// <summary>
        /// Syncs the three categories of permission UI: mode toggles, the Approval settings row,
        /// and the Pending/Granted lists.
        /// Called by the OnChanged event, this class's initialization, and localization switches.
        /// </summary>
        private void RefreshPermissionsUi()
        {
            if (_drawerContainer == null) return;
            var mode = SkillsModeManager.CurrentMode;

            // 1) Sync the dropdown to the current mode + refresh the hint
            SyncModeDropdownValue(mode);
            ApplyModeHintText(mode);

            // 2) The Panel Approval row is only visible in Approval mode
            _panelApprovalRow.SetVisible(mode == SkillsOperatingMode.Approval);
            if (_panelApprovalToggle != null)
                _panelApprovalToggle.SetValueWithoutNotify(SkillsModeManager.PanelApprovalRequired);
            if (_confirmToggle != null)
                _confirmToggle.SetValueWithoutNotify(ConfirmationTokenService.RequireConfirmation);

            _tabVisibleSkillsToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("skills"));
            _tabVisibleAiConfigToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("aiconfig"));
            _tabVisibleUnityCliToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("unitycli"));
            _tabVisibleHistoryToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("history"));
            _tabVisibleAnalyticsToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("analytics"));
            _tabVisibleEvaluationToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("evaluation"));

            // 3) The Pending list — shown only in Approval mode + when there are pending items
            var pending = SkillsModeManager.PendingGrantRequests;
            bool showPending = mode == SkillsOperatingMode.Approval && pending.Count > 0;
            _pendingSection.SetVisible(showPending);
            if (showPending)
            {
                if (_pendingTitle != null)
                    _pendingTitle.text = string.Format(
                        SkillsLocalization.Get("perm_pending_requests_fmt"),
                        pending.Count);
                RebuildPendingList(pending);
            }
            else if (_pendingList != null)
            {
                _pendingList.Clear();
            }

            // 4) The Allowlist list — shown in Approval/Auto (hidden in Bypass)
            var allowlist = SkillsModeManager.AllowlistSkills;
            bool showAllowlist = mode != SkillsOperatingMode.Bypass;
            _allowlistSection.SetVisible(showAllowlist);
            if (showAllowlist)
            {
                if (_allowlistFoldout != null)
                    _allowlistFoldout.text = string.Format(
                        SkillsLocalization.Get("perm_allowlist_skills_fmt"),
                        allowlist.Count);
                if (_allowlistAddBtn != null)
                    _allowlistAddBtn.SetEnabled(true);
                if (_allowlistClearBtn != null)
                    _allowlistClearBtn.SetEnabled(allowlist.Count > 0);
                RebuildAllowlistList(allowlist);
            }
            else if (_allowlistList != null)
            {
                _allowlistList.Clear();
            }
        }

        private void RebuildPendingList(IReadOnlyList<GrantRequest> pending)
        {
            if (_pendingList == null) return;
            _pendingList.Clear();
            foreach (var req in pending)
                _pendingList.Add(BuildPendingRow(req));
        }

        private static VisualElement BuildPendingRow(GrantRequest req)
        {
            var card = new VisualElement();
            card.AddToClassList("task-card");
            card.AddToClassList("built-card");

            var head = new VisualElement();
            head.AddToClassList("built-row");
            var title = new Label($"{req.SkillName}  ({req.Channel})  #{PermissionUiHelpers.ShortToken(req.Token)}");
            title.AddToClassList("bold-label");
            title.AddToClassList("card-row__title");
            head.Add(title);

            var expires = new Label(PermissionUiHelpers.FormatCountdown(req.ExpiresAtUtc));
            expires.AddToClassList("setting-hint");
            expires.AddToClassList(PendingExpiresClass); // marker for RefreshPendingExpiry sweep
            expires.AddToClassList("pending-row__expires");
            expires.userData = req.ExpiresAtUtc;
            head.Add(expires);
            card.Add(head);

            if (!string.IsNullOrEmpty(req.ArgsSummary))
            {
                var args = new Label($"args: {req.ArgsSummary}");
                args.AddToClassList("setting-hint");
                args.AddToClassList("pending-row__args");
                card.Add(args);
            }

            bool isPanel = req.Channel == "panel";

            // Channel-specific feedback: the panel channel goes through the panel's Approve; the
            // dialog channel's approval happens in the AI chat, the panel button doesn't apply
            // there, so give a clear pointer instead
            if (isPanel && req.ApprovedByPanel)
            {
                var status = new Label(SkillsLocalization.Get("perm_approved_waiting"));
                status.AddToClassList("setting-hint");
                status.AddToClassList("pending-row__note");
                card.Add(status);
            }
            else if (!isPanel)
            {
                var chatHint = new Label(SkillsLocalization.Get("perm_approve_in_chat"));
                chatHint.AddToClassList("setting-hint");
                chatHint.AddToClassList("pending-row__note");
                card.Add(chatHint);
            }

            var actions = new VisualElement();
            actions.AddToClassList("pending-row__actions");
            var approveBtn = new Button(() => SkillsModeManager.Approve(req.Token))
            {
                text = SkillsLocalization.Get("perm_approve")
            };
            approveBtn.AddToClassList("mini-btn");
            approveBtn.AddToClassList("mini-btn--right-gap");
            approveBtn.SetEnabled(isPanel && !req.ApprovedByPanel); // Clickable only when the panel channel hasn't approved yet
            actions.Add(approveBtn);

            var denyBtn = new Button(() => SkillsModeManager.Deny(req.Token))
            {
                text = SkillsLocalization.Get("perm_deny")
            };
            denyBtn.AddToClassList("mini-btn");
            denyBtn.AddToClassList("danger");
            actions.Add(denyBtn);

            card.Add(actions);
            return card;
        }

        /// <summary>
        /// Opens AllowlistPickerWindow — supports search, checkbox selection grouped by
        /// Category, select-all-in-group, and merges the high-risk confirmation on submit. The
        /// window handles calling AddToAllowlist itself; this controller auto-refreshes the list
        /// on the OnChanged chain.
        /// </summary>
        private void OnAddAllowlistClicked()
        {
            AllowlistPickerWindow.Open();
        }

        private void RebuildAllowlistList(IReadOnlyCollection<string> allowlist)
        {
            if (_allowlistList == null) return;
            _allowlistList.Clear();

            if (allowlist.Count == 0)
            {
                var empty = new Label(SkillsLocalization.Get("perm_no_allowlist"));
                empty.AddToClassList("setting-hint");
                _allowlistList.Add(empty);
                return;
            }

            // Resolve name → Category using the SkillRouter snapshot; an unregistered skill (e.g.
            // during the registry's refresh interval) is grouped into the special "(Unknown)"
            // bucket rather than dropped, so the user can at least see it and Remove it.
            // The unfiltered snapshot is required here: an allowlist can hold skill names the
            // current profile hides (switching profile does not clear the allowlist), and the
            // filtered snapshot would drop every one of them into "(Unknown)", leaving the user
            // unable to tell which module an entry belongs to.
            var nameToCategory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var s in SkillRouter.GetAllSkillsSnapshotUnfiltered() ?? Array.Empty<SkillRouter.SkillInfo>())
                {
                    if (s != null && !string.IsNullOrEmpty(s.Name))
                        nameToCategory[s.Name] = s.Category.ToString();
                }
            }
            catch { /* If the snapshot fails, group everything into Unknown */ }

            var grouped = allowlist
                .GroupBy(n => nameToCategory.TryGetValue(n, out var c) ? c : "(Unknown)")
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in grouped)
            {
                var items = group.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                var foldout = new Foldout
                {
                    text = $"{group.Key}  ({items.Count})",
                    value = false, // Collapsed by default to save space; the user expands it to view
                };
                foldout.AddToClassList("allowlist-foldout");

                foreach (var name in items)
                    foldout.Add(BuildAllowlistRow(name));

                _allowlistList.Add(foldout);
            }
        }

        private static VisualElement BuildAllowlistRow(string skillName)
        {
            var row = new VisualElement();
            row.AddToClassList("built-row");
            row.AddToClassList("allowlist-row");
            var label = new Label(skillName);
            label.AddToClassList("card-row__title");
            row.Add(label);

            var removeBtn = new Button(() => SkillsModeManager.RemoveFromAllowlist(skillName))
            {
                text = SkillsLocalization.Get("perm_remove_from_allowlist")
            };
            removeBtn.AddToClassList("mini-btn");
            row.Add(removeBtn);
            return row;
        }

        /// <summary>
        /// Runs once per second: first compares a pending+granted snapshot to decide whether the
        /// list needs rebuilding, otherwise just refreshes the countdown.
        /// If the OnChanged event chain is ever lost (background window, cross-domain calls,
        /// etc.), this polling is the fallback.
        /// </summary>
        private void TickPermissions()
        {
            var snapshot = ComputePermSnapshot();
            if (snapshot != _lastPermSnapshot)
            {
                _lastPermSnapshot = snapshot;
                RefreshPermissionsUi();
            }
            else
            {
                RefreshPendingExpiry();
            }
        }

        private static string ComputePermSnapshot()
        {
            var pending = SkillsModeManager.PendingGrantRequests;
            var allowlist = SkillsModeManager.AllowlistSkills;
            var sb = new System.Text.StringBuilder(64);
            sb.Append((int)SkillsModeManager.CurrentMode).Append('|');
            sb.Append(SkillsModeManager.PanelApprovalRequired ? '1' : '0').Append('|');
            sb.Append('p').Append(pending.Count).Append(':');
            for (int i = 0; i < pending.Count; i++)
                sb.Append(pending[i].Token).Append(pending[i].ApprovedByPanel ? '+' : '-').Append(',');
            sb.Append('|').Append('a').Append(allowlist.Count).Append(':');
            foreach (var s in allowlist)
                sb.Append(s).Append(',');
            return sb.ToString();
        }

        /// <summary>
        /// Scans the pending list's expires Labels once per second, recomputing the text from
        /// the UTC expiry time stored in userData.
        /// Doesn't rebuild the entries, to avoid disrupting any hover/focus in progress; once
        /// expiry reaches 0, the next OnChanged clears the entry.
        /// </summary>
        private void RefreshPendingExpiry()
        {
            if (_pendingList == null) return;
            // Skip when there's nothing pending — avoids iterating an empty list every second.
            if (SkillsModeManager.CurrentMode != SkillsOperatingMode.Approval) return;
            if (SkillsModeManager.PendingGrantRequests.Count == 0) return;

            _pendingList.Query<Label>(className: PendingExpiresClass).ForEach(label =>
            {
                if (label.userData is DateTime expiresUtc)
                    label.text = PermissionUiHelpers.FormatCountdown(expiresUtc);
            });
        }
    }
}

// Producer:Betsy
