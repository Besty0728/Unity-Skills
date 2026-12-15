using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;

namespace UnitySkills
{
    /// <summary>
    /// Settings drawer — slide-in panel from the right edge.
    /// Hosts (in order): Permissions / Server / Runtime / Statistics.
    /// Permissions is first so users see it on opening the drawer.
    /// </summary>
    public partial class SettingsDrawerController
    {
        private const string DrawerUxmlPath = "Packages/com.besty.unity-skills/Editor/UI/Tabs/SettingsDrawer.uxml";

        // class marker on pending-row expires Label — used by the per-second countdown sweep.
        // No USS rule needed; only consumed by Query() in RefreshPendingExpiry.
        private const string PendingExpiresClass = "perm-pending-expires";

        // The dropdown choices correspond position-for-position to SkillsOperatingMode, to avoid depending on localized text for reverse lookup.
        private static readonly SkillsOperatingMode[] _modeOrder = new[]
        {
            SkillsOperatingMode.Approval,
            SkillsOperatingMode.Auto,
            SkillsOperatingMode.Bypass,
        };

        // Same position-for-position mapping for the dryRun policy dropdown, whose choices are localized.
        private static readonly DryRunPolicy[] _dryRunPolicyOrder = new[]
        {
            DryRunPolicy.Off,
            DryRunPolicy.HighRisk,
            DryRunPolicy.AllWrites,
        };

        private readonly VisualElement _root;
        private readonly UnitySkillsWindow _window;

        private Label _languagePinsTitle;
        private DropdownField _languagePinPrimary;
        private DropdownField _languagePinSecondary;

        private VisualElement _drawerContainer;
        private VisualElement _drawerMask;

        // Header
        private Label  _drawerTitle;
        private Button _closeBtn;

        // Permissions group
        private Label         _permGroupTitle;
        private Label         _modeLabel;
        private DropdownField _modeDropdown;
        private Label         _modeHint;
        private VisualElement _panelApprovalRow;
        private Toggle        _panelApprovalToggle;
        private Label         _panelApprovalHint;
        private VisualElement _confirmRow;
        private Label         _confirmLabel;
        private Toggle        _confirmToggle;
        private Label         _confirmHint;
        private Label         _dryRunPolicyLabel;
        private DropdownField _dryRunPolicyDropdown;
        private Label         _dryRunPolicyHint;
        private Label         _dryRunPolicyExplain;
        private VisualElement _pendingSection;
        private Label         _pendingTitle;
        private VisualElement _pendingList;
        private VisualElement _allowlistSection;
        private Foldout       _allowlistFoldout;
        private VisualElement _allowlistList;
        private Button        _allowlistClearBtn;
        private Button        _allowlistAddBtn;
        private Button        _viewAuditBtn;

        // Tab Display group
        private Label  _tabVisibilityTitle;
        private Label  _tabVisibilityHint;
        private Label  _tabVisibleSkillsLabel;
        private Toggle _tabVisibleSkillsToggle;
        private Label  _tabVisibleAiConfigLabel;
        private Toggle _tabVisibleAiConfigToggle;
        private Label  _tabVisibleUnityCliLabel;
        private Toggle _tabVisibleUnityCliToggle;
        private Label  _tabVisibleHistoryLabel;
        private Toggle _tabVisibleHistoryToggle;
        private Label         _tabVisibleAnalyticsLabel;
        private Toggle        _tabVisibleAnalyticsToggle;
        private VisualElement _rowTabVisibleAnalytics;
        private Label         _tabVisibleEvaluationLabel;
        private Toggle        _tabVisibleEvaluationToggle;

        // AI tools group
        private Label  _agentSyncGroupTitle;
        private Toggle _agentAutoSyncToggle;
        private Label  _agentAutoSyncHint;
        private Toggle _agentInstructionToggle;
        private Label  _agentInstructionHint;



        // Server group
        private Label           _serverGroupTitle;
        private Toggle          _autoStartToggle;
        private Label           _autoStartHint;
        private Toggle          _startOnLaunchToggle;
        private Label           _startOnLaunchHint;
        private Label           _portLabel;
        private DropdownField   _portDropdown;
        private Label           _timeoutLabel;
        private IntegerField    _timeoutField;
        private Label           _timeoutUnit;
        private Label           _keepaliveLabel;
        private IntegerField    _keepaliveField;
        private Label           _keepaliveUnit;
        private Label           _keepaliveHint;
        private Toggle          _backgroundKeepAliveToggle;
        private Label           _backgroundKeepAliveHint;
        private Toggle          _externalScriptWatcherToggle;
        private Label           _externalScriptWatcherHint;

        // Runtime group
        private Label         _runtimeGroupTitle;
        private Label         _loglevelLabel;
        private DropdownField _logDropdown;
        private Toggle        _updateNotificationsToggle;
        private Label         _updateNotificationsLabel;
        private Label         _updateNotificationsHint;
        private Label         _updateCheckLabel;
        private Button        _updateCheckBtn;
        private Label         _updateModeHint;
        private Label         _updateCheckStatus;
        private Toggle        _telemetryToggle;
        private Label         _telemetryLabel;
        private Label         _telemetryHint;
        private Toggle        _testablesToggle;
        private Label         _testablesLabel;
        private Label         _testablesHint;
        // Stats group
        private Label  _statsGroupTitle;
        private Label  _statsHint;
        private Button _statsResetBtn;

        // Shortcuts group — own controller (capture state machine + conflict detection).
        private ShortcutsSettingsController _shortcutsController;

        public SettingsDrawerController(VisualElement root, UnitySkillsWindow window)
        {
            _root = root;
            _window = window;

            _drawerContainer = _root.Q<VisualElement>("drawer");
            _drawerMask      = _root.Q<VisualElement>("drawer-mask");

            if (_drawerContainer == null)
            {
                Debug.LogError("[UnitySkills] Drawer container not found in main UXML.");
                return;
            }

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(DrawerUxmlPath);
            if (uxml == null)
            {
                Debug.LogError($"[UnitySkills] Failed to load drawer UXML: {DrawerUxmlPath}");
                return;
            }
            uxml.CloneTree(_drawerContainer);

            CacheUiReferences();
            ApplyCloseIcon();
            BindEvents();
            InitializeValues();
            RefreshLocalization();

            // Shortcuts section: a separate controller owns the capture state machine and
            // conflict detection; the drawer only assembles it and forwards lifecycle events.
            _shortcutsController = new ShortcutsSettingsController(_drawerContainer);

            if (_drawerMask != null)
            {
                _drawerMask.RegisterCallback<ClickEvent>(_ => Close());
            }

            _root.RegisterCallback<DetachFromPanelEvent>(OnRootDetached);
        }

        public void Dispose()
        {
            SkillsModeManager.OnChanged -= RefreshPermissionsUi;
            TabVisibilitySettings.OnChanged -= SyncTabVisibilityUi;
            SkillTelemetryService.OnChanged -= SyncTabVisibilityUi;
            DryRunPolicyService.OnChanged -= RefreshDryRunPolicyUi;
            VersionCheckService.CheckCompleted -= OnStableCheckCompleted;
            EditorBackgroundKeepAlive.OnChanged -= SyncSettingSwitches;
        }

        private void OnRootDetached(DetachFromPanelEvent _)
        {
        }

        private void ApplyCloseIcon()
        {
            if (_closeBtn == null) return;
            // Unity's built-in winbtn_win_close is named inconsistently across versions/platforms;
            // using the Unicode × directly is more reliable, avoiding the "Unable to load the icon" warning.
            _closeBtn.text = "✕";
        }

        private void CacheUiReferences()
        {
            _drawerTitle = _drawerContainer.Q<Label>("drawer-title");
            _closeBtn    = _drawerContainer.Q<Button>("drawer-close-btn");

            // Permissions group
            _permGroupTitle      = _drawerContainer.Q<Label>("group-permissions-title");
            _modeLabel           = _drawerContainer.Q<Label>("perm-mode-label");
            _modeDropdown        = _drawerContainer.Q<DropdownField>("perm-mode-dropdown");
            _modeHint            = _drawerContainer.Q<Label>("perm-mode-hint");
            _panelApprovalRow    = _drawerContainer.Q<VisualElement>("row-panel-approval");
            _panelApprovalToggle = _drawerContainer.Q<Toggle>("perm-panel-approval-toggle");
            _panelApprovalHint   = _drawerContainer.Q<Label>("perm-panel-approval-hint");
            _confirmRow          = _drawerContainer.Q<VisualElement>("confirm-row");
            _confirmLabel        = _drawerContainer.Q<Label>("confirm-label");
            _confirmToggle       = _drawerContainer.Q<Toggle>("confirm-toggle");
            _confirmHint         = _drawerContainer.Q<Label>("confirm-hint");
            _dryRunPolicyLabel    = _drawerContainer.Q<Label>("dryrun-policy-label");
            _dryRunPolicyDropdown = _drawerContainer.Q<DropdownField>("dryrun-policy-dropdown");
            _dryRunPolicyHint     = _drawerContainer.Q<Label>("dryrun-policy-hint");
            _dryRunPolicyExplain  = _drawerContainer.Q<Label>("dryrun-policy-explain");
            _pendingSection      = _drawerContainer.Q<VisualElement>("perm-pending-section");
            _pendingTitle        = _drawerContainer.Q<Label>("perm-pending-title");
            _pendingList         = _drawerContainer.Q<VisualElement>("perm-pending-list");
            _allowlistSection    = _drawerContainer.Q<VisualElement>("perm-allowlist-section");
            _allowlistFoldout    = _drawerContainer.Q<Foldout>("perm-allowlist-foldout");
            _allowlistList       = _drawerContainer.Q<VisualElement>("perm-allowlist-list");
            _allowlistClearBtn   = _drawerContainer.Q<Button>("perm-allowlist-clear-btn");
            _allowlistAddBtn     = _drawerContainer.Q<Button>("perm-allowlist-add-btn");
            _viewAuditBtn        = _drawerContainer.Q<Button>("perm-view-audit-btn");

            // Tab Display group
            _tabVisibilityTitle       = _drawerContainer.Q<Label>("group-tab-visibility-title");
            _tabVisibilityHint        = _drawerContainer.Q<Label>("tab-visibility-hint");
            _tabVisibleSkillsLabel    = _drawerContainer.Q<Label>("tab-visible-skills-label");
            _tabVisibleSkillsToggle   = _drawerContainer.Q<Toggle>("tab-visible-skills-toggle");
            _tabVisibleAiConfigLabel  = _drawerContainer.Q<Label>("tab-visible-aiconfig-label");
            _tabVisibleAiConfigToggle = _drawerContainer.Q<Toggle>("tab-visible-aiconfig-toggle");
            _tabVisibleUnityCliLabel  = _drawerContainer.Q<Label>("tab-visible-unitycli-label");
            _tabVisibleUnityCliToggle = _drawerContainer.Q<Toggle>("tab-visible-unitycli-toggle");
            _tabVisibleHistoryLabel   = _drawerContainer.Q<Label>("tab-visible-history-label");
            _tabVisibleHistoryToggle  = _drawerContainer.Q<Toggle>("tab-visible-history-toggle");
            _tabVisibleAnalyticsLabel = _drawerContainer.Q<Label>("tab-visible-analytics-label");
            _tabVisibleAnalyticsToggle= _drawerContainer.Q<Toggle>("tab-visible-analytics-toggle");
            _rowTabVisibleAnalytics   = _drawerContainer.Q<VisualElement>("row-tab-visible-analytics");
            _tabVisibleEvaluationLabel = _drawerContainer.Q<Label>("tab-visible-evaluation-label");
            _tabVisibleEvaluationToggle = _drawerContainer.Q<Toggle>("tab-visible-evaluation-toggle");

            _agentSyncGroupTitle = _drawerContainer.Q<Label>("group-agent-sync-title");
            _agentAutoSyncToggle = _drawerContainer.Q<Toggle>("agent-autosync-toggle");
            _agentAutoSyncHint   = _drawerContainer.Q<Label>("agent-autosync-hint");
            _agentInstructionToggle = _drawerContainer.Q<Toggle>("agent-instruction-toggle");
            _agentInstructionHint   = _drawerContainer.Q<Label>("agent-instruction-hint");

            _serverGroupTitle = _drawerContainer.Q<Label>("group-server-title");
            _autoStartToggle  = _drawerContainer.Q<Toggle>("autostart-toggle");
            _autoStartHint    = _drawerContainer.Q<Label>("autostart-hint");
            _startOnLaunchToggle = _drawerContainer.Q<Toggle>("start-on-launch-toggle");
            _startOnLaunchHint   = _drawerContainer.Q<Label>("start-on-launch-hint");
            _portLabel        = _drawerContainer.Q<Label>("port-label");
            _portDropdown     = _drawerContainer.Q<DropdownField>("port-dropdown");
            _timeoutLabel     = _drawerContainer.Q<Label>("timeout-label");
            _timeoutField     = _drawerContainer.Q<IntegerField>("timeout-field");
            _timeoutUnit      = _drawerContainer.Q<Label>("timeout-unit");
            _keepaliveLabel   = _drawerContainer.Q<Label>("keepalive-label");
            _keepaliveField   = _drawerContainer.Q<IntegerField>("keepalive-field");
            _keepaliveUnit    = _drawerContainer.Q<Label>("keepalive-unit");
            _keepaliveHint    = _drawerContainer.Q<Label>("keepalive-hint");
            _backgroundKeepAliveToggle = _drawerContainer.Q<Toggle>("background-keepalive-toggle");
            _backgroundKeepAliveHint   = _drawerContainer.Q<Label>("background-keepalive-hint");
            _externalScriptWatcherToggle = _drawerContainer.Q<Toggle>("external-script-watcher-toggle");
            _externalScriptWatcherHint = _drawerContainer.Q<Label>("external-script-watcher-hint");

            _runtimeGroupTitle = _drawerContainer.Q<Label>("group-runtime-title");
            _loglevelLabel     = _drawerContainer.Q<Label>("loglevel-label");
            _logDropdown       = _drawerContainer.Q<DropdownField>("loglevel-dropdown");
            _updateNotificationsToggle = _drawerContainer.Q<Toggle>("update-notifications-toggle");
            _updateNotificationsLabel  = _drawerContainer.Q<Label>("update-notifications-label");
            _updateNotificationsHint   = _drawerContainer.Q<Label>("update-notifications-hint");
            _updateCheckLabel  = _drawerContainer.Q<Label>("update-check-label");
            _updateCheckBtn    = _drawerContainer.Q<Button>("update-check-btn");
            _updateModeHint    = _drawerContainer.Q<Label>("update-mode-hint");
            _updateCheckStatus = _drawerContainer.Q<Label>("update-check-status");
            _telemetryToggle   = _drawerContainer.Q<Toggle>("telemetry-toggle");
            _telemetryLabel    = _drawerContainer.Q<Label>("telemetry-label");
            _telemetryHint     = _drawerContainer.Q<Label>("telemetry-hint");
            _testablesToggle   = _drawerContainer.Q<Toggle>("testables-toggle");
            _testablesLabel    = _drawerContainer.Q<Label>("testables-label");
            _testablesHint     = _drawerContainer.Q<Label>("testables-hint");
            _statsGroupTitle = _drawerContainer.Q<Label>("group-stats-title");
            _statsHint       = _drawerContainer.Q<Label>("stats-hint");
            _statsResetBtn   = _drawerContainer.Q<Button>("stats-reset-btn");
            _languagePinsTitle = _drawerContainer.Q<Label>("language-pins-title");
            _languagePinPrimary = _drawerContainer.Q<DropdownField>("language-pin-primary");
            _languagePinSecondary = _drawerContainer.Q<DropdownField>("language-pin-secondary");
        }

        private void BindEvents()
        {
            if (_closeBtn != null) _closeBtn.clicked += Close;

            // The index is looked up back into the enum via _modeOrder, to avoid depending on localized text.
            if (_modeDropdown != null)
                _modeDropdown.RegisterValueChangedCallback(evt =>
                {
                    int idx = _modeDropdown.choices.IndexOf(evt.newValue);
                    if (idx < 0 || idx >= _modeOrder.Length) return;
                    var target = _modeOrder[idx];
                    if (SkillsModeManager.CurrentMode != target)
                        SkillsModeManager.CurrentMode = target; // The setter triggers OnChanged → RefreshPermissionsUi
                });

            if (_panelApprovalToggle != null)
                _panelApprovalToggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue != SkillsModeManager.PanelApprovalRequired)
                        SkillsModeManager.PanelApprovalRequired = evt.newValue;
                });

            if (_confirmToggle != null)
                _confirmToggle.RegisterValueChangedCallback(evt =>
                {
                    ConfirmationTokenService.RequireConfirmation = evt.newValue;
                });

            if (_dryRunPolicyDropdown != null)
                _dryRunPolicyDropdown.RegisterValueChangedCallback(evt => ApplyDryRunPolicyChoice(evt.newValue));

            if (_tabVisibleSkillsToggle != null)
                _tabVisibleSkillsToggle.RegisterValueChangedCallback(evt => TabVisibilitySettings.SetUserPreference("skills", evt.newValue));
            if (_tabVisibleAiConfigToggle != null)
                _tabVisibleAiConfigToggle.RegisterValueChangedCallback(evt => TabVisibilitySettings.SetUserPreference("aiconfig", evt.newValue));
            if (_tabVisibleUnityCliToggle != null)
                _tabVisibleUnityCliToggle.RegisterValueChangedCallback(evt => TabVisibilitySettings.SetUserPreference("unitycli", evt.newValue));
            if (_tabVisibleHistoryToggle != null)
                _tabVisibleHistoryToggle.RegisterValueChangedCallback(evt => TabVisibilitySettings.SetUserPreference("history", evt.newValue));
            if (_tabVisibleAnalyticsToggle != null)
                _tabVisibleAnalyticsToggle.RegisterValueChangedCallback(evt => TabVisibilitySettings.SetUserPreference("analytics", evt.newValue));
            if (_tabVisibleEvaluationToggle != null)
                _tabVisibleEvaluationToggle.RegisterValueChangedCallback(evt => TabVisibilitySettings.SetUserPreference("evaluation", evt.newValue));

            SkillsModeManager.OnChanged += RefreshPermissionsUi;
            TabVisibilitySettings.OnChanged += SyncTabVisibilityUi;
            SkillTelemetryService.OnChanged += SyncTabVisibilityUi;
            DryRunPolicyService.OnChanged += RefreshDryRunPolicyUi;

            if (_allowlistClearBtn != null)
                _allowlistClearBtn.clicked += () => SkillsModeManager.ClearAllowlist();

            if (_allowlistAddBtn != null)
                _allowlistAddBtn.clicked += OnAddAllowlistClicked;

            if (_viewAuditBtn != null)
                _viewAuditBtn.clicked += () => UnitySkillsAuditWindow.ShowWindow();

            if (_agentAutoSyncToggle != null)
                _agentAutoSyncToggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue != SkillInstallSyncService.Enabled)
                        SkillInstallSyncService.Enabled = evt.newValue;
                });

            // Guide-line toggle: enabling writes the line to every installed tool right away,
            // disabling removes it from every known instruction file again.
            if (_agentInstructionToggle != null)
                _agentInstructionToggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue == AgentInstructionService.Enabled)
                        return;
                    AgentInstructionService.Enabled = evt.newValue;
                    if (evt.newValue)
                        AgentInstructionService.ApplyToAllInstalled();
                    else
                        AgentInstructionService.RemoveAll();
                });



            if (_autoStartToggle != null)
                _autoStartToggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue != SkillsHttpServer.AutoStart)
                        SkillsHttpServer.AutoStart = evt.newValue;
                });

            if (_startOnLaunchToggle != null)
                _startOnLaunchToggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue != SkillsHttpServer.StartOnEditorLaunch)
                        SkillsHttpServer.StartOnEditorLaunch = evt.newValue;
                });

            if (_portDropdown != null)
                _portDropdown.RegisterValueChangedCallback(evt =>
                {
                    int newIdx = _portDropdown.choices.IndexOf(evt.newValue);
                    int targetPort = (newIdx <= 0) ? 0 : 8089 + newIdx;
                    if (targetPort != SkillsHttpServer.PreferredPort)
                        SkillsHttpServer.PreferredPort = targetPort;
                });

            if (_timeoutField != null)
                _timeoutField.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue != SkillsHttpServer.RequestTimeoutMinutes)
                        SkillsHttpServer.RequestTimeoutMinutes = evt.newValue;
                });

            if (_keepaliveField != null)
                _keepaliveField.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue != SkillsHttpServer.KeepAliveIntervalSeconds)
                        SkillsHttpServer.KeepAliveIntervalSeconds = evt.newValue;
                });

            if (_backgroundKeepAliveToggle != null)
                _backgroundKeepAliveToggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue != EditorBackgroundKeepAlive.Enabled)
                        EditorBackgroundKeepAlive.Enabled = evt.newValue;
                });
            EditorBackgroundKeepAlive.OnChanged += SyncSettingSwitches;

            _externalScriptWatcherToggle?.RegisterValueChangedCallback(evt =>
                ExternalScriptWatcherService.WatcherEnabled = evt.newValue);

            if (_logDropdown != null)
                _logDropdown.RegisterValueChangedCallback(evt =>
                {
                    int idx = _logDropdown.choices.IndexOf(evt.newValue);
                    if (idx >= 0 && idx != (int)SkillsLogger.Level)
                        SkillsLogger.Level = (LogLevel)idx;
                });

            if (_updateNotificationsToggle != null)
                _updateNotificationsToggle.RegisterValueChangedCallback(evt =>
                {
                    VersionCheckService.NotificationsEnabled = evt.newValue;
                    SyncSettingSwitches();
                });

            if (_updateCheckBtn != null)
                _updateCheckBtn.clicked += OnUpdateCheckClicked;

            if (_telemetryToggle != null)
                _telemetryToggle.RegisterValueChangedCallback(evt =>
                {
                    SkillTelemetryService.Enabled = evt.newValue;
                    SyncSettingSwitches();
                    TabVisibilitySettings.NotifyChanged();
                });

            if (_testablesToggle != null)
                _testablesToggle.RegisterValueChangedCallback(evt =>
                {
                    PackageManagerHelper.SetExposeTestsInTestRunner(evt.newValue);
                    SyncSettingSwitches();
                });

            if (_statsResetBtn != null)
                _statsResetBtn.clicked += () =>
                {
                    SkillsHttpServer.ResetStatistics();
                };

            if (_languagePinPrimary != null)
                _languagePinPrimary.RegisterValueChangedCallback(evt =>
                    SkillsLocalization.PinnedPrimary = ParseLanguage(evt.newValue));
            if (_languagePinSecondary != null)
                _languagePinSecondary.RegisterValueChangedCallback(evt =>
                    SkillsLocalization.PinnedSecondary = ParseLanguage(evt.newValue));
        }

        private void InitializeValues()
        {
            // The dropdown's choices use the short English mode terms; not localized (matching Claude Code's docs).
            // RefreshPermissionsUi is responsible for the SetValue based on the current mode.
            if (_modeDropdown != null)
            {
                _modeDropdown.choices = new List<string> { "Approval", "Auto", "Bypass" };
            }

            if (_portDropdown != null)
            {
                _portDropdown.choices = new List<string>
                {
                    "Auto", "8090", "8091", "8092", "8093", "8094",
                    "8095", "8096", "8097", "8098", "8099", "8100"
                };
                int currentPort = SkillsHttpServer.PreferredPort;
                int idx = (currentPort == 0) ? 0 : currentPort - 8089;
                if (idx < 0 || idx >= _portDropdown.choices.Count) idx = 0;
                _portDropdown.value = _portDropdown.choices[idx];
            }

            if (_logDropdown != null)
            {
                _logDropdown.choices = new List<string>
                {
                    SkillsLocalization.Get("loglevel_off"),
                    SkillsLocalization.Get("loglevel_error"),
                    SkillsLocalization.Get("loglevel_warning"),
                    SkillsLocalization.Get("loglevel_info"),
                    SkillsLocalization.Get("loglevel_agent"),
                    SkillsLocalization.Get("loglevel_verbose")
                };
                int lvl = (int)SkillsLogger.Level;
                if (lvl < 0 || lvl >= _logDropdown.choices.Count) lvl = 0;
                _logDropdown.value = _logDropdown.choices[lvl];
            }

            if (_autoStartToggle != null) _autoStartToggle.value = SkillsHttpServer.AutoStart;
            if (_startOnLaunchToggle != null) _startOnLaunchToggle.value = SkillsHttpServer.StartOnEditorLaunch;
            if (_agentAutoSyncToggle != null) _agentAutoSyncToggle.value = SkillInstallSyncService.Enabled;
            if (_agentInstructionToggle != null) _agentInstructionToggle.value = AgentInstructionService.Enabled;
            if (_timeoutField   != null) _timeoutField.value     = SkillsHttpServer.RequestTimeoutMinutes;
            if (_keepaliveField != null) _keepaliveField.value   = SkillsHttpServer.KeepAliveIntervalSeconds;
            SyncSettingSwitches();
            RefreshLanguagePins();
            RefreshPermissionsUi();
            SyncTabVisibilityUi();
        }

        private void SyncTabVisibilityUi()
        {
            _rowTabVisibleAnalytics.SetVisible(SkillTelemetryService.Enabled);
            _tabVisibleSkillsToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("skills"));
            _tabVisibleAiConfigToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("aiconfig"));
            _tabVisibleUnityCliToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("unitycli"));
            _tabVisibleHistoryToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("history"));
            _tabVisibleAnalyticsToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("analytics"));
            _tabVisibleEvaluationToggle?.SetValueWithoutNotify(TabVisibilitySettings.GetUserPreference("evaluation"));
        }

        public void Open()
        {
            // Rebuild the Shortcuts row on every open, pulling the latest bindings (to reflect
            // changes made outside via Edit ▸ Shortcuts).
            _shortcutsController?.Refresh();
            RefreshPermissionsUi();
            SyncTabVisibilityUi();
            SyncSettingSwitches();
            RefreshLocalization();
            // The binding state may have just changed in UnityCliWindow, so fetch the latest when opening the drawer.


            if (_drawerContainer != null)
            {
                _drawerContainer.style.display = DisplayStyle.Flex;
                _drawerContainer.schedule.Execute(() => _drawerContainer.AddToClassList("open")).StartingIn(0);
            }
            if (_drawerMask != null)
            {
                _drawerMask.style.display = DisplayStyle.Flex;
                _drawerMask.RemoveFromClassList("hidden");
                _drawerMask.schedule.Execute(() => _drawerMask.AddToClassList("open")).StartingIn(0);
                _drawerMask.pickingMode = PickingMode.Position;
            }
        }

        public void Close()
        {
            if (_drawerContainer != null)
            {
                _drawerContainer.RemoveFromClassList("open");
                _drawerContainer.schedule.Execute(() =>
                {
                    if (_drawerContainer != null && !_drawerContainer.ClassListContains("open"))
                        _drawerContainer.style.display = DisplayStyle.None;
                }).StartingIn(220);
            }
            if (_drawerMask != null)
            {
                _drawerMask.RemoveFromClassList("open");
                _drawerMask.pickingMode = PickingMode.Ignore;
                _drawerMask.schedule.Execute(() =>
                {
                    if (_drawerMask != null && !_drawerMask.ClassListContains("open"))
                    {
                        _drawerMask.AddToClassList("hidden");
                        _drawerMask.style.display = DisplayStyle.None;
                    }
                }).StartingIn(200);
            }
        }

        public void RefreshLocalization()
        {
            if (_drawerTitle != null) _drawerTitle.text = SkillsLocalization.Get("drawer_settings_title");
            if (_closeBtn != null)    _closeBtn.tooltip = SkillsLocalization.Get("drawer_close_tooltip");

            // Permissions group
            if (_permGroupTitle != null)
                _permGroupTitle.text = SkillsLocalization.Get("drawer_section_permissions");

            if (_modeLabel != null)
                _modeLabel.text = SkillsLocalization.Get("perm_mode_label");
            ApplyModeHintText(SkillsModeManager.CurrentMode);

            if (_panelApprovalToggle != null)
                _panelApprovalToggle.label = SkillsLocalization.Get("perm_require_panel_approval");
            if (_panelApprovalHint != null)
                _panelApprovalHint.text = SkillsLocalization.Get("perm_require_panel_approval_hint");

            if (_allowlistClearBtn != null)
                _allowlistClearBtn.text = SkillsLocalization.Get("perm_allowlist_clear_all");
            if (_allowlistAddBtn != null)
                _allowlistAddBtn.text = SkillsLocalization.Get("perm_add_skill_btn");
            if (_viewAuditBtn != null)
                _viewAuditBtn.text = SkillsLocalization.Get("perm_view_audit_log");

            if (_permGroupTitle != null) _permGroupTitle.text = SkillsLocalization.Get("drawer_section_permissions");
            if (_modeLabel != null) _modeLabel.text = SkillsLocalization.Get("perm_mode_label");
            if (_panelApprovalToggle != null)
                _panelApprovalToggle.label = SkillsLocalization.Get("perm_require_panel_approval");
            if (_panelApprovalHint != null)
                _panelApprovalHint.text = SkillsLocalization.Get("perm_require_panel_approval_hint");
            if (_confirmLabel != null) _confirmLabel.text = SkillsLocalization.Get("drawer_confirm_label");
            if (_confirmHint != null) _confirmHint.text = SkillsLocalization.Get("drawer_confirm_hint");
            if (_dryRunPolicyLabel != null) _dryRunPolicyLabel.text = SkillsLocalization.Get("dryrun_policy_label");
            if (_dryRunPolicyDropdown != null)
            {
                _dryRunPolicyDropdown.choices = new List<string>
                {
                    SkillsLocalization.Get("dryrun_policy_off"),
                    SkillsLocalization.Get("dryrun_policy_high_risk"),
                    SkillsLocalization.Get("dryrun_policy_all_writes"),
                };
            }
            RefreshDryRunPolicyUi();
            if (_dryRunPolicyExplain != null) _dryRunPolicyExplain.text = SkillsLocalization.Get("dryrun_policy_explain");
            if (_allowlistClearBtn != null) _allowlistClearBtn.text = SkillsLocalization.Get("perm_allowlist_clear_all");
            if (_allowlistAddBtn != null) _allowlistAddBtn.text = SkillsLocalization.Get("perm_add_skill_btn");
            if (_viewAuditBtn != null) _viewAuditBtn.text = SkillsLocalization.Get("perm_view_audit_log");

            if (_tabVisibilityTitle != null) _tabVisibilityTitle.text = SkillsLocalization.Get("settings_tab_visibility_title");
            if (_tabVisibilityHint != null) _tabVisibilityHint.text = SkillsLocalization.Get("settings_tab_visibility_hint");
            if (_tabVisibleSkillsLabel != null) _tabVisibleSkillsLabel.text = SkillsLocalization.Get("tab_skills");
            if (_tabVisibleAiConfigLabel != null) _tabVisibleAiConfigLabel.text = SkillsLocalization.Get("tab_ai_config");
            if (_tabVisibleUnityCliLabel != null) _tabVisibleUnityCliLabel.text = SkillsLocalization.Get("tab_unity_cli");
            if (_tabVisibleHistoryLabel != null) _tabVisibleHistoryLabel.text = SkillsLocalization.Get("tab_history");
            if (_tabVisibleAnalyticsLabel != null) _tabVisibleAnalyticsLabel.text = SkillsLocalization.Get("tab_analytics");
            if (_tabVisibleEvaluationLabel != null) _tabVisibleEvaluationLabel.text = SkillsLocalization.Get("tab_evaluation");

            if (_agentSyncGroupTitle != null)
                _agentSyncGroupTitle.text = SkillsLocalization.Get("drawer_section_agent_sync");
            if (_agentAutoSyncToggle != null)
                _agentAutoSyncToggle.label = SkillsLocalization.Get("agent_autosync_label");
            if (_agentAutoSyncHint != null)
                _agentAutoSyncHint.text = SkillsLocalization.Get("agent_autosync_hint");
            if (_agentInstructionToggle != null)
                _agentInstructionToggle.label = SkillsLocalization.Get("agent_instruction_label");
            if (_agentInstructionHint != null)
                _agentInstructionHint.text = SkillsLocalization.Get("agent_instruction_hint");



            // Pending / Allowlist titles include counts, so rebuild via RefreshPermissionsUi
            // to pick up the new language strings together with the live data.

            if (_serverGroupTitle  != null) _serverGroupTitle.text  = SkillsLocalization.Get("drawer_section_server");
            if (_runtimeGroupTitle != null) _runtimeGroupTitle.text = SkillsLocalization.Get("drawer_section_runtime");
            if (_statsGroupTitle   != null) _statsGroupTitle.text   = SkillsLocalization.Get("drawer_section_stats");

            if (_autoStartToggle != null) _autoStartToggle.label = SkillsLocalization.Get("auto_restart");
            if (_autoStartHint   != null) _autoStartHint.text    = SkillsLocalization.Get("auto_restart_hint");
            if (_startOnLaunchToggle != null) _startOnLaunchToggle.label = SkillsLocalization.Get("start_on_editor_launch");
            if (_startOnLaunchHint   != null) _startOnLaunchHint.text    = SkillsLocalization.Get("start_on_editor_launch_hint");

            if (_portLabel       != null) _portLabel.text     = SkillsLocalization.Get("drawer_port_label");
            if (_timeoutLabel    != null) _timeoutLabel.text  = SkillsLocalization.Get("drawer_timeout_label");
            if (_timeoutUnit     != null) _timeoutUnit.text   = SkillsLocalization.Get("timeout_unit");
            if (_keepaliveLabel  != null) _keepaliveLabel.text = SkillsLocalization.Get("drawer_keepalive_label");
            if (_keepaliveUnit   != null) _keepaliveUnit.text  = SkillsLocalization.Get("keepalive_unit");
            if (_keepaliveHint   != null) _keepaliveHint.text  = SkillsLocalization.Get("keepalive_hint");
            if (_backgroundKeepAliveToggle != null)
                _backgroundKeepAliveToggle.label = SkillsLocalization.Get("settings_background_keepalive");
            if (_backgroundKeepAliveHint != null)
                _backgroundKeepAliveHint.text = SkillsLocalization.Get("settings_background_keepalive_hint");
            if (_externalScriptWatcherToggle != null)
                _externalScriptWatcherToggle.label = SkillsLocalization.Get("settings_external_script_watcher");
            if (_externalScriptWatcherHint != null)
                _externalScriptWatcherHint.text = SkillsLocalization.Get("settings_external_script_watcher_hint");

            if (_loglevelLabel != null) _loglevelLabel.text = SkillsLocalization.Get("drawer_loglevel_label");
            if (_updateNotificationsLabel != null)
                _updateNotificationsLabel.text = SkillsLocalization.Get("drawer_update_notifications_label");
            if (_updateNotificationsHint != null)
                _updateNotificationsHint.text = SkillsLocalization.Get("drawer_update_notifications_hint");

            if (_updateCheckLabel != null)
                _updateCheckLabel.text = SkillsLocalization.Get("drawer_update_check_label");
            // Status and button text are stored as localization keys, not resolved strings, so both
            // re-resolve here in every state -- including a check or update that is still in flight.
            ApplyUpdateCheckButtonText();
            ApplyUpdateCheckStatus();
            ApplyUpdateModeHint();

            if (_telemetryLabel != null)
                _telemetryLabel.text = SkillsLocalization.Get("drawer_telemetry_label");
            if (_telemetryHint != null)
                _telemetryHint.text = SkillsLocalization.Get("drawer_telemetry_hint");

            if (_testablesLabel != null)
                _testablesLabel.text = SkillsLocalization.Get("drawer_testables_label");
            if (_testablesHint != null)
                _testablesHint.text = SkillsLocalization.Get("drawer_testables_hint");

            if (_statsHint     != null) _statsHint.text     = SkillsLocalization.Get("drawer_stats_hint");
            if (_statsResetBtn != null) _statsResetBtn.text = SkillsLocalization.Get("drawer_reset_stats_btn");
            if (_languagePinsTitle != null) _languagePinsTitle.text = SkillsLocalization.Get("language_pins_title");
            RefreshLanguagePins();

            _shortcutsController?.RefreshLocalization();
        }

        private void RefreshLanguagePins()
        {
            var choices = new List<string> { "English", "Chinese", "Russian" };
            if (_languagePinPrimary != null)
            {
                _languagePinPrimary.choices = choices;
                _languagePinPrimary.SetValueWithoutNotify(SkillsLocalization.PinnedPrimary.ToString());
            }
            if (_languagePinSecondary != null)
            {
                _languagePinSecondary.choices = choices;
                _languagePinSecondary.SetValueWithoutNotify(SkillsLocalization.PinnedSecondary.ToString());
            }
        }

        private void SyncSettingSwitches()
        {
            _backgroundKeepAliveToggle?.SetValueWithoutNotify(EditorBackgroundKeepAlive.Enabled);
            _externalScriptWatcherToggle?.SetValueWithoutNotify(ExternalScriptWatcherService.WatcherEnabled);
            _updateNotificationsToggle?.SetValueWithoutNotify(VersionCheckService.NotificationsEnabled);
            _telemetryToggle?.SetValueWithoutNotify(SkillTelemetryService.Enabled);
            _testablesToggle?.SetValueWithoutNotify(PackageManagerHelper.IsExposedInTestRunner());
        }

        private enum UpdateCheckState { Idle, Checking, Ready, Updating }

        private UpdateCheckState _updateCheckState = UpdateCheckState.Idle;
        private PackageManagerHelper.SelfInstallKind _updateCheckKind;
        private string _updateCheckVersion;
        private string _updateCheckTargetKey;
        private string _updateCheckTargetLiteral;
        private string _updateCheckStatusKey;
        private string _updateCheckStatusArgKey;
        private string _updateCheckStatusArgText;
        private string _updateModeHintKey;
        private string _updateModeHintArg;
        private string _lastPermSnapshot = "";
    }
}

// Producer:Betsy
