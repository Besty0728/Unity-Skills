using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// The Evaluation tab (contract 7.6) in four steps: choose tasks, hand the prompt to the user's own agent, follow
    /// progress, read the result. The panel never starts an agent. Current tier and Pick tasks run the runner's
    /// <c>start</c> here; All tasks writes a group record and gives the agent a prompt that starts the six sessions in
    /// order. Progress is read straight from the runner's state files and a score only appears from report.json.
    /// Prompt bodies are copied or opened, never rendered, except the English group prompt: the bundled CJK atlas
    /// cannot guarantee arbitrary text. Pending commands and a running group are followed by one
    /// <see cref="EditorUiScheduler.RepeatSafe"/> tick while the tab is visible; everything else refreshes on
    /// activation, a button or a result.
    /// </summary>
    internal sealed partial class EvaluationTabController
    {
        private const string TabUxmlPath = "Packages/com.besty.unity-skills/Editor/UI/Tabs/EvaluationTab.uxml";
        private const string ConfigPrefKey = "UnitySkills_EvalPanelConfig";
        internal const string ProblemKeyPrefix = "tab_eval_problem_";
        private const int TrackIntervalMs = 1000;
        private const int HistoryLimit = 10;
        private const int GroupSessionScan = 12;
        private const string SessionMode = "suite";
        private const string ScopeTier = "tier";
        private const string ScopeAll = "all";
        private const string ScopePick = "pick";
        private const string GroupCopyKey = "group";
        private const string ChipDone = "ev-chip--done";

        private static readonly string[] Tracks = EvaluationState.TrackIds;
        private static readonly string[] Tiers = EvaluationState.TierIds;
        private static readonly string[] Scopes = { ScopeTier, ScopeAll, ScopePick };
        private static readonly string[] PromptLanguages = { "zh-CN", "en" };
        private static readonly string[] ModelOutcomes = { "pass", "partial", "fail" };

        /// <summary>The remembered choices of step 1: a per-project setting (ProjectPrefs), prompt language excepted.</summary>
        internal sealed class PanelConfig
        {
            public string Track = "ops";
            public string Tier = "basic";
            public string Scope = ScopeTier;
        }

        private enum ModeNote { None, Restored, KeyCleared }

        private readonly VisualElement _root;
        private readonly string _projectRoot;
        private readonly JObject _manifest;
        private readonly string _pipeline;
        private readonly List<PanelCommand> _pending = new List<PanelCommand>();
        private readonly Dictionary<string, EvaluationOutcome> _outcomes = new Dictionary<string, EvaluationOutcome>(StringComparer.Ordinal);

        private IVisualElementScheduledItem _tick;
        private bool _disposed;
        private PanelConfig _config = new PanelConfig();
        private string _promptLang;
        private bool _promptLangChosen;

        private EvaluationState.CurrentInfo _current;
        private EvaluationState.SessionInfo _session;
        private EvaluationState.AttemptInfo _attempt;
        private EvaluationProblem _stateIssue;
        private EvaluationState.LockInfo _lock;
        private bool _runnerBusy;
        private string _lastSessionStatus;
        private List<EvaluationState.SessionInfo> _history = new List<EvaluationState.SessionInfo>();
        private EvaluationMarker.MarkerState _marker;

        private EvaluationState.GroupRecord _group;
        private EvaluationState.GroupProgress _groupProgress;
        private bool _groupResultHidden;
        private EvaluationState.SessionInfo _resultSession;

        private HashSet<string> _picks;
        private string _picksKey;

        private bool _markerConfirmOpen;
        private string _markerErrorText;
        private bool _abortConfirmOpen;
        private string _viewedSessionId;
        private string _copiedKey;
        private string _copyFailedPath;
        private string _usageEditorAttempt;
        private ModeNote _modeNote;
        private SkillsOperatingMode _restoredMode;

        private ScrollView _scroll;
        private Label _title, _state, _envLine, _activity;
        private Button _checkBtn;
        private VisualElement _envSection, _envMessages;
        private Label _markerLabel, _markerValue, _markerConfirmText, _markerError;
        private Button _markerBtn, _markerConfirmOk, _markerConfirmCancel;
        private VisualElement _markerConfirm;
        private Label _pythonLabel, _pythonValue, _pythonOverrideLabel;
        private TextField _pythonOverride;
        private Button _pythonDetectBtn, _pythonUseBtn, _pythonClearBtn;
        private Label _modeLabel, _modeValue, _modeNoteLabel;
        private Button _modeSwitchBtn, _modeRestoreBtn, _cleanupBtn;
        private Label _checkSummary;
        private VisualElement _intro;
        private Label _introPanelK, _introPanelV, _introAgentK, _introAgentV, _introBoth;

        private VisualElement _result, _resultTiers, _resultFill, _reportTasks, _reportMessages;
        private Label _resultTitle, _resultSessionLabel, _resultScore, _resultDen, _resultGrade, _resultMeta, _resultModels;
        private Label _resultVerdict, _reportUnofficial;
        private Button _reportBtn, _openReportBtn, _revealReportBtn;

        private VisualElement _trackRow, _tierRow, _picksBox, _startMessages;
        private Label _configTitle, _configCount, _trackLabel, _tierLabel, _langLabel, _allHint, _configLocked;
        private DropdownField _track, _tier, _lang;
        private readonly Dictionary<string, Button> _scopeButtons = new Dictionary<string, Button>(StringComparer.Ordinal);
        private Button _generateBtn, _clearBtn;

        private VisualElement _prompt, _promptScroll;
        private Label _promptTitle, _promptHint, _promptText, _promptNote, _copied;
        private Button _copyPromptBtn, _openPromptBtn;

        private VisualElement _progress, _progressFill, _taskList, _abortConfirm, _progressMessages;
        private Label _progressTitle, _progressCount, _sessionLine, _taskLine, _submitHint, _abortConfirmText;
        private Button _refreshBtn, _submitBtn, _abortBtn, _abortConfirmOk, _abortConfirmCancel;

        private Foldout _historyFoldout;
        private VisualElement _historyList;

        public EvaluationTabController(VisualElement root, UnitySkillsWindow window)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(TabUxmlPath);
            if (uxml == null)
            {
                SkillsLogger.LogError($"Failed to load Evaluation tab UXML: {TabUxmlPath}");
                return;
            }
            uxml.CloneTree(_root);

            _manifest = EvaluationState.ReadPackManifest();
            _pipeline = RenderPipelineSkillsCommon.DetectPipeline().ToString();
            CacheUiReferences();
            LoadConfig();
            _promptLang = DefaultPromptLanguage();
            BindEvents();
            SkillsModeManager.OnChanged += OnModeChanged;
            _pythonOverride?.SetValueWithoutNotify(PythonLocator.OverridePath);

            // A domain reload drops every Process object: re-attach to the commands whose result was not consumed.
            _pending.AddRange(EvaluationRunnerService.LoadPending(_projectRoot));
            foreach (var pair in EvaluationRunnerService.LoadLatestOutcomes(_projectRoot))
                _outcomes[pair.Key] = pair.Value;
            _group = EvaluationState.ReadPanelGroup(_projectRoot);

            CheckModeRestore(false);
            ApplyStaticTexts();
            ApplyChoices();
            Refresh(true);
            UpdateTracking();
        }

        /// <summary>Tab activation: detect Python once, consume finished commands, re-read everything.</summary>
        public void OnTabSelected()
        {
            if (_disposed || _scroll == null) return;
            if (PythonLocator.Last == null && !PythonLocator.IsLocating) DetectPython();
            CheckModeRestore(false);
            PollPending();
            Refresh(true);
            UpdateTracking();
        }

        public void RefreshLocalization()
        {
            if (_disposed || _scroll == null) return;
            if (!_promptLangChosen) _promptLang = DefaultPromptLanguage();
            ApplyStaticTexts();
            ApplyChoices();
            Refresh(true);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _tick?.Pause();
            _tick = null;
            SkillsModeManager.OnChanged -= OnModeChanged;
        }

        // ===== Problem localization (contract 3: tab_eval_problem_<code_lower>, args fill {0}{1}...) =====

        internal static string LocalizeProblem(EvaluationProblem problem)
        {
            if (problem == null) return string.Empty;
            if (string.IsNullOrEmpty(problem.Code)) return problem.Fix ?? string.Empty;
            var key = ProblemKeyPrefix + problem.Code.ToLowerInvariant();
            if (!SkillsLocalization.Has(key)) return string.IsNullOrEmpty(problem.Fix) ? problem.Code : problem.Fix;

            // string.Format throws on a placeholder past the array, so absent args become empty strings.
            var args = new object[Math.Max(4, problem.Args.Count)];
            for (int i = 0; i < args.Length; i++) args[i] = i < problem.Args.Count ? problem.Args[i] : string.Empty;
            return SkillsLocalization.Get(key, args);
        }

        // ===== Wiring =====

        private void CacheUiReferences()
        {
            _scroll = _root.Q<ScrollView>("eval-scroll");
            _title = _root.Q<Label>("eval-title");
            _state = _root.Q<Label>("eval-state");
            _envLine = _root.Q<Label>("eval-env-line");
            _checkBtn = _root.Q<Button>("eval-check-btn");
            _activity = _root.Q<Label>("eval-activity");

            _envSection = _root.Q<VisualElement>("eval-env-section");
            _markerLabel = _root.Q<Label>("eval-marker-label");
            _markerValue = _root.Q<Label>("eval-marker-value");
            _markerBtn = _root.Q<Button>("eval-marker-btn");
            _markerConfirm = _root.Q<VisualElement>("eval-marker-confirm");
            _markerConfirmText = _root.Q<Label>("eval-marker-confirm-text");
            _markerError = _root.Q<Label>("eval-marker-error");
            _markerConfirmOk = _root.Q<Button>("eval-marker-confirm-ok");
            _markerConfirmCancel = _root.Q<Button>("eval-marker-confirm-cancel");
            _pythonLabel = _root.Q<Label>("eval-python-label");
            _pythonValue = _root.Q<Label>("eval-python-value");
            _pythonDetectBtn = _root.Q<Button>("eval-python-detect-btn");
            _pythonOverrideLabel = _root.Q<Label>("eval-python-override-label");
            _pythonOverride = _root.Q<TextField>("eval-python-override");
            _pythonUseBtn = _root.Q<Button>("eval-python-use-btn");
            _pythonClearBtn = _root.Q<Button>("eval-python-clear-btn");
            _modeLabel = _root.Q<Label>("eval-mode-label");
            _modeValue = _root.Q<Label>("eval-mode-value");
            _modeSwitchBtn = _root.Q<Button>("eval-mode-switch-btn");
            _modeRestoreBtn = _root.Q<Button>("eval-mode-restore-btn");
            _modeNoteLabel = _root.Q<Label>("eval-mode-note");
            _cleanupBtn = _root.Q<Button>("eval-cleanup-btn");
            _checkSummary = _root.Q<Label>("eval-check-summary");
            _envMessages = _root.Q<VisualElement>("eval-env-messages");

            _intro = _root.Q<VisualElement>("eval-intro");
            _introPanelK = _root.Q<Label>("eval-intro-panel-k");
            _introPanelV = _root.Q<Label>("eval-intro-panel-v");
            _introAgentK = _root.Q<Label>("eval-intro-agent-k");
            _introAgentV = _root.Q<Label>("eval-intro-agent-v");
            _introBoth = _root.Q<Label>("eval-intro-both");

            _result = _root.Q<VisualElement>("eval-result");
            _resultTitle = _root.Q<Label>("eval-result-title");
            _resultSessionLabel = _root.Q<Label>("eval-result-session");
            _resultScore = _root.Q<Label>("eval-result-score");
            _resultDen = _root.Q<Label>("eval-result-den");
            _resultGrade = _root.Q<Label>("eval-result-grade");
            _resultFill = _root.Q<VisualElement>("eval-result-fill");
            _resultMeta = _root.Q<Label>("eval-result-meta");
            _resultModels = _root.Q<Label>("eval-result-models");
            _resultVerdict = _root.Q<Label>("eval-result-verdict");
            _resultTiers = _root.Q<VisualElement>("eval-result-tiers");
            _reportUnofficial = _root.Q<Label>("eval-report-unofficial");
            _reportTasks = _root.Q<VisualElement>("eval-report-tasks");
            _reportBtn = _root.Q<Button>("eval-report-btn");
            _openReportBtn = _root.Q<Button>("eval-open-report-btn");
            _revealReportBtn = _root.Q<Button>("eval-reveal-report-btn");
            _reportMessages = _root.Q<VisualElement>("eval-report-messages");

            _configTitle = _root.Q<Label>("eval-config-title");
            _configCount = _root.Q<Label>("eval-config-count");
            _scopeButtons[ScopeTier] = _root.Q<Button>("eval-scope-tier");
            _scopeButtons[ScopeAll] = _root.Q<Button>("eval-scope-all");
            _scopeButtons[ScopePick] = _root.Q<Button>("eval-scope-pick");
            _trackRow = _root.Q<VisualElement>("eval-track-row");
            _tierRow = _root.Q<VisualElement>("eval-tier-row");
            _trackLabel = _root.Q<Label>("eval-track-label");
            _tierLabel = _root.Q<Label>("eval-tier-label");
            _langLabel = _root.Q<Label>("eval-lang-label");
            _track = _root.Q<DropdownField>("eval-track");
            _tier = _root.Q<DropdownField>("eval-tier");
            _lang = _root.Q<DropdownField>("eval-lang");
            _allHint = _root.Q<Label>("eval-all-hint");
            _picksBox = _root.Q<VisualElement>("eval-picks");
            _generateBtn = _root.Q<Button>("eval-generate-btn");
            _clearBtn = _root.Q<Button>("eval-clear-btn");
            _configLocked = _root.Q<Label>("eval-config-locked");
            _startMessages = _root.Q<VisualElement>("eval-start-messages");

            _prompt = _root.Q<VisualElement>("eval-prompt");
            _promptTitle = _root.Q<Label>("eval-prompt-title");
            _promptHint = _root.Q<Label>("eval-prompt-hint");
            _promptScroll = _root.Q<VisualElement>("eval-prompt-scroll");
            _promptText = _root.Q<Label>("eval-prompt-text");
            _promptNote = _root.Q<Label>("eval-prompt-note");
            _copyPromptBtn = _root.Q<Button>("eval-copy-prompt-btn");
            _openPromptBtn = _root.Q<Button>("eval-open-prompt-btn");
            _copied = _root.Q<Label>("eval-copied");

            _progress = _root.Q<VisualElement>("eval-progress");
            _progressTitle = _root.Q<Label>("eval-progress-title");
            _refreshBtn = _root.Q<Button>("eval-refresh-btn");
            _progressCount = _root.Q<Label>("eval-progress-count");
            _progressFill = _root.Q<VisualElement>("eval-progress-fill");
            _sessionLine = _root.Q<Label>("eval-session-line");
            _taskLine = _root.Q<Label>("eval-task-line");
            _taskList = _root.Q<VisualElement>("eval-task-list");
            _submitHint = _root.Q<Label>("eval-submit-hint");
            _submitBtn = _root.Q<Button>("eval-submit-btn");
            _abortBtn = _root.Q<Button>("eval-abort-btn");
            _abortConfirm = _root.Q<VisualElement>("eval-abort-confirm");
            _abortConfirmText = _root.Q<Label>("eval-abort-confirm-text");
            _abortConfirmOk = _root.Q<Button>("eval-abort-confirm-ok");
            _abortConfirmCancel = _root.Q<Button>("eval-abort-confirm-cancel");
            _progressMessages = _root.Q<VisualElement>("eval-progress-messages");

            _historyFoldout = _root.Q<Foldout>("eval-history");
            _historyList = _root.Q<VisualElement>("eval-history-list");

            VectorGlyphs.SetIcon(_refreshBtn, VectorGlyph.Refresh);
        }

        private void BindEvents()
        {
            OnClick(_markerBtn, () =>
            {
                _markerConfirmOpen = true;
                _markerErrorText = null;
                RenderMarker();
            });
            OnClick(_markerConfirmOk, WriteMarker);
            OnClick(_markerConfirmCancel, () =>
            {
                _markerConfirmOpen = false;
                RenderMarker();
            });
            OnClick(_pythonDetectBtn, DetectPython);
            OnClick(_pythonUseBtn, () =>
            {
                PythonLocator.OverridePath = _pythonOverride?.value;
                DetectPython();
            });
            OnClick(_pythonClearBtn, () =>
            {
                PythonLocator.OverridePath = null;
                _pythonOverride?.SetValueWithoutNotify(string.Empty);
                DetectPython();
            });
            OnClick(_modeSwitchBtn, SwitchToBypass);
            OnClick(_modeRestoreBtn, () => CheckModeRestore(true));
            OnClick(_checkBtn, () => Launch("check", new List<string> { "--track", _config.Track, "--tier", _config.Tier }));
            OnClick(_cleanupBtn, () => Launch("cleanup", new List<string> { "--stale" }));

            OnChoice(_track, Tracks, value => _config.Track = value);
            OnChoice(_tier, Tiers, value => _config.Tier = value);
            _lang?.RegisterValueChangedCallback(evt =>
            {
                var value = ValueOf(_lang, PromptLanguages, evt.newValue);
                if (value == null) return;
                _promptLang = value;
                _promptLangChosen = true;
            });

            foreach (var pair in _scopeButtons)
            {
                var scope = pair.Key;
                OnClick(pair.Value, () => SetScope(scope));
            }
            OnClick(_generateBtn, Generate);
            OnClick(_clearBtn, ClearGroup);

            OnClick(_copyPromptBtn, CopyPrompt);
            OnClick(_openPromptBtn, () => OpenFile(PromptFile(_session)));
            OnClick(_refreshBtn, () =>
            {
                PollPending();
                Refresh(true);
            });
            OnClick(_submitBtn, SubmitForAgent);
            OnClick(_abortBtn, () =>
            {
                _abortConfirmOpen = true;
                RenderProgress();
            });
            OnClick(_abortConfirmOk, () =>
            {
                _abortConfirmOpen = false;
                if (_session == null) return;
                Launch("abort", new List<string> { "--session", _session.SessionId, "--reason", "user" });
                // Aborting ends the All-tasks run too: the agent's next session would start from the prompt otherwise.
                if (IsPending("abort") && _group != null) ClearGroup();
            });
            OnClick(_abortConfirmCancel, () =>
            {
                _abortConfirmOpen = false;
                RenderProgress();
            });
            OnClick(_reportBtn, () =>
            {
                var viewed = ViewedSession();
                if (viewed != null) Launch("report", new List<string> { "--session", viewed.SessionId });
            });
            OnClick(_openReportBtn, () => OpenFile(EvaluationState.ReportMarkdownPath(_projectRoot, ViewedSession())));
            OnClick(_revealReportBtn, () =>
            {
                var path = EvaluationState.ReportMarkdownPath(_projectRoot, ViewedSession());
                if (path != null && File.Exists(path)) EditorUtility.RevealInFinder(path);
            });
        }

        private static void OnClick(Button button, Action action)
        {
            if (button != null) button.clicked += action;
        }

        private void OnChoice(DropdownField field, string[] values, Action<string> apply)
        {
            field?.RegisterValueChangedCallback(evt =>
            {
                var value = ValueOf(field, values, evt.newValue);
                if (value == null) return;
                apply(value);
                SaveConfig();
                Refresh(false);
            });
        }

        private static string ValueOf(DropdownField field, string[] values, string label)
        {
            var index = field.choices?.IndexOf(label) ?? -1;
            return index >= 0 && index < values.Length ? values[index] : null;
        }

        private static void SetChoices(DropdownField field, string[] values, List<string> labels, string selected)
        {
            if (field == null) return;
            field.choices = labels;
            field.SetValueWithoutNotify(labels[Math.Max(0, Array.IndexOf(values, selected))]);
        }

        private static string DefaultPromptLanguage()
        {
            return SkillsLocalization.Current == SkillsLocalization.Language.Chinese ? "zh-CN" : "en";
        }

        private void OnModeChanged()
        {
            if (!_disposed && _scroll != null) RenderEnvironment();
        }

        // ===== Configuration persistence =====

        private void LoadConfig() => _config = ReadPanelConfig();

        private void SaveConfig() => WritePanelConfig(_config);

        /// <summary>Old panel settings may carry fields this version no longer has; they are ignored.</summary>
        internal static PanelConfig ReadPanelConfig()
        {
            var config = new PanelConfig();
            var json = ProjectPrefs.GetString(ConfigPrefKey, string.Empty);
            if (string.IsNullOrEmpty(json)) return config;
            try
            {
                var value = EvaluationState.ParseObject(json);
                config.Track = Pick(Tracks, value.Value<string>("track"), config.Track);
                config.Tier = Pick(Tiers, value.Value<string>("tier"), config.Tier);
                config.Scope = Pick(Scopes, value.Value<string>("scope"), config.Scope);
                return config;
            }
            catch (Exception ex) when (ex is JsonException || ex is FormatException || ex is InvalidCastException)
            {
                return new PanelConfig();
            }
        }

        internal static void WritePanelConfig(PanelConfig config)
        {
            ProjectPrefs.SetString(ConfigPrefKey, new JObject
            {
                ["track"] = config.Track,
                ["tier"] = config.Tier,
                ["scope"] = config.Scope,
            }.ToString(Formatting.None));
        }

        private static string Pick(string[] allowed, string value, string fallback)
        {
            return value != null && Array.IndexOf(allowed, value) >= 0 ? value : fallback;
        }
    }
}

// Producer:Betsy
