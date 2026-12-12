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
    internal sealed partial class EvaluationTabController
    {
        // ===== Commands =====

        private bool PythonReady => PythonLocator.Last != null && PythonLocator.Last.Found;
        private bool CanLaunch => !_disposed && _pending.Count == 0 && PythonReady;

        /// <summary>A session or an All-tasks run is in progress; step 1 is locked meanwhile.</summary>
        /// <summary>An All-tasks run whose sessions are not all reported yet.</summary>
        private bool GroupRunning => _group != null && (_groupProgress == null || !_groupProgress.Complete);

        /// <summary>A finished All-tasks run is the result, until the user opens a history session.</summary>
        private bool GroupResultShown => _group != null && _groupProgress != null && _groupProgress.Complete && !_groupResultHidden;

        private bool Working => _session?.Status == "active" || GroupRunning || IsPending("start");

        private void Launch(string command, List<string> args)
        {
            if (!CanLaunch) return;
            var result = EvaluationRunnerService.Launch(_projectRoot, PythonLocator.Last.Executable, command, args);
            if (result.Started)
            {
                _pending.Add(result.Command);
                _outcomes.Remove(command);
            }
            else
            {
                _outcomes[command] = result.Failure;
            }
            Refresh(false);
            UpdateTracking();
        }

        private void SetScope(string scope)
        {
            _config.Scope = scope;
            SaveConfig();
            Refresh(false);
        }

        /// <summary>Generate: Current tier and Pick tasks run <c>start</c>; All tasks only writes the group record.</summary>
        private void Generate()
        {
            _copiedKey = null;
            _copyFailedPath = null;
            ClearGroupRecord();
            if (_config.Scope == ScopeAll)
            {
                StartGroup();
                return;
            }

            var args = new List<string>
            {
                "--track", _config.Track, "--tier", _config.Tier, "--mode", SessionMode, "--lang", _promptLang,
            };
            if (_config.Scope == ScopePick) args.AddRange(new[] { "--tasks", string.Join(",", SelectedTasks()) });
            Launch("start", args);
        }

        /// <summary>All tasks: no runner command here. The record lets the progress follow the sessions the agent starts.</summary>
        private void StartGroup()
        {
            var record = new EvaluationState.GroupRecord
            {
                StartedUtc = DateTime.UtcNow,
                Lang = _promptLang,
                Combos = EvaluationState.AllCombos(_manifest, _pipeline),
            };
            try
            {
                EvaluationState.WritePanelGroup(_projectRoot, record);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _outcomes["start"] = EvaluationOutcome.Failure("start", null, null,
                    EvaluationProblem.Local("IO_ERROR", EvaluationState.PanelGroupFile(_projectRoot), ex.Message));
                Refresh(false);
                return;
            }
            _group = record;
            _groupProgress = null;
            Refresh(false);
            UpdateTracking();
        }

        /// <summary>Ends the All-tasks run and forgets its result; the sessions themselves stay in the history.</summary>
        private void ClearGroup()
        {
            ClearGroupRecord();
            _copiedKey = null;
            Refresh(true);
            UpdateTracking();
        }

        /// <summary>The record lives until Clear, a new Generate or an abort, so a finished run survives a domain reload.</summary>
        private void ClearGroupRecord()
        {
            EvaluationState.DeletePanelGroup(_projectRoot);
            _group = null;
            _groupProgress = null;
            _groupResultHidden = false;
        }

        /// <summary>Submits for the agent (contract 7.6): its answer file when present, otherwise --no-answer.</summary>
        private void SubmitForAgent()
        {
            if (_session == null || _attempt == null) return;
            var args = new List<string> { "--session", _session.SessionId, "--attempt", _attempt.AttemptId };
            if (_attempt.Phase == "pending_verification")
                args.Add("--retry-verify");
            else if (_attempt.Phase == "ready" && !string.IsNullOrEmpty(_attempt.AnswerPath) && File.Exists(_attempt.AnswerPath))
                args.AddRange(new[] { "--answer", _attempt.AnswerPath });
            else
                args.Add("--no-answer");
            Launch("submit", args);
        }

        private void SaveUsage(string sessionId, string attemptId, int input, int output)
        {
            Launch("usage", new List<string>
            {
                "--session", sessionId, "--attempt", attemptId, "--manual",
                "input=" + Math.Max(0, input).ToString(CultureInfo.InvariantCulture),
                "output=" + Math.Max(0, output).ToString(CultureInfo.InvariantCulture),
            });
        }

        private void DetectPython()
        {
            PythonLocator.LocateAsync(_ =>
            {
                if (!_disposed && _scroll != null) Refresh(false);
            });
            Refresh(false);
        }

        private void WriteMarker()
        {
            try
            {
                EvaluationMarker.Write(_projectRoot, DateTime.UtcNow);
                _markerConfirmOpen = false;
                _markerErrorText = null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _markerErrorText = SkillsLocalization.Get("tab_eval_marker_failed", ex.Message);
            }
            _marker = EvaluationMarker.Read(_projectRoot);
            RenderMarker();
        }

        private void SwitchToBypass()
        {
            _modeNote = ModeNote.None;
            EvaluationModeGuard.Arm(EvaluationModeGuard.Editor, DateTime.UtcNow);
            RenderMode();
        }

        /// <summary>Contract 7.5 check points: creation, activation, a session ending, finished commands, "restore now".</summary>
        private void CheckModeRestore(bool userForced)
        {
            var pending = EvaluationModeGuard.Pending(EvaluationModeGuard.Editor);
            switch (EvaluationModeGuard.Check(EvaluationModeGuard.Editor, _projectRoot, userForced))
            {
                case EvaluationModeGuard.CheckResult.Restored:
                    _modeNote = ModeNote.Restored;
                    _restoredMode = EvaluationModeGuard.ParseMode(pending?.PreviousMode);
                    SkillsLogger.LogVerbose($"Evaluation session over: operating mode restored to {_restoredMode}.");
                    break;
                case EvaluationModeGuard.CheckResult.KeyCleared:
                    _modeNote = ModeNote.KeyCleared;
                    break;
            }
            if (_scroll != null) RenderMode();
        }

        private void CopyPrompt()
        {
            _copiedKey = null;
            _copyFailedPath = null;
            if (GroupRunning)
            {
                var text = GroupPromptText();
                if (text == null) return;
                EditorGUIUtility.systemCopyBuffer = text;
                _copiedKey = GroupCopyKey;
                RenderPrompt();
                return;
            }

            var path = PromptFile(_session);
            if (path == null)
            {
                _copyFailedPath = _session != null
                    ? EvaluationState.SessionPromptFile(_projectRoot, _session.SessionId, PromptLanguageOf(_session))
                    : string.Empty;
            }
            else
            {
                try
                {
                    EditorGUIUtility.systemCopyBuffer = File.ReadAllText(path, Encoding.UTF8);
                    _copiedKey = _session.SessionId;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    _copyFailedPath = path;
                }
            }
            RenderPrompt();
        }

        /// <summary>The panel's copy of the session prompt (state dir), else the agent-facing one in the IO dir.</summary>
        private string PromptFile(EvaluationState.SessionInfo session)
        {
            if (session == null || session.Status != "active") return null;
            var statePath = EvaluationState.SessionPromptFile(_projectRoot, session.SessionId, PromptLanguageOf(session));
            if (File.Exists(statePath)) return statePath;
            var ioPath = EvaluationState.IoSessionPromptFile(_projectRoot, session.SessionId);
            return File.Exists(ioPath) ? ioPath : null;
        }

        /// <summary>The All-tasks prompt for the current run, rebuilt from the group record; null without Python.</summary>
        private string GroupPromptText()
        {
            if (_group == null || !PythonReady) return null;
            var runner = EvaluationRunnerService.ResolveRunnerPath(out _);
            if (runner == null) return null;
            var lang = Pick(PromptLanguages, _group.Lang, "en");
            return EvaluationState.BuildGroupPrompt(PythonLocator.Last.Executable, runner, _projectRoot, lang, _group.Combos,
                _manifest, _pipeline);
        }

        private static string PromptLanguageOf(EvaluationState.SessionInfo session)
        {
            return Array.IndexOf(PromptLanguages, session.Lang) >= 0 ? session.Lang : "en";
        }

        private static void OpenFile(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) EditorUtility.OpenWithDefaultApp(path);
        }

        /// <summary>The task ids the current scope runs: the tier's tasks, every tier's tasks, or the ticked ones.</summary>
        private List<string> SelectedTasks()
        {
            var ids = new List<string>();
            if (_config.Scope == ScopeAll)
            {
                foreach (var combo in EvaluationState.AllCombos(_manifest, _pipeline))
                    ids.AddRange(EvaluationState.ManifestTaskIds(_manifest, combo.Track, combo.Tier));
                return ids;
            }
            var tierIds = EvaluationState.ManifestTaskIds(_manifest, _config.Track, _config.Tier);
            if (_config.Scope != ScopePick || _picks == null) return tierIds;
            return tierIds.FindAll(id => _picks.Contains(id));
        }

        // ===== Tracking =====

        private void UpdateTracking()
        {
            bool wanted = !_disposed && (_pending.Count > 0 || GroupRunning) && _root.IsVisible();
            if (!wanted)
            {
                _tick?.Pause();
                return;
            }
            if (_tick == null) _tick = EditorUiScheduler.RepeatSafe(_root, TrackIntervalMs, Tick);
            else _tick.Resume();
        }

        private void Tick()
        {
            if (_disposed) return;
            if (!_root.IsVisible())
            {
                _tick?.Pause();
                return;
            }
            Refresh(PollPending() || GroupRunning);
            if (_pending.Count == 0 && !GroupRunning) _tick?.Pause();
        }

        /// <summary>Consumes every finished pending command; true when at least one finished.</summary>
        private bool PollPending()
        {
            var now = DateTime.UtcNow;
            bool consumed = false;
            for (int i = 0; i < _pending.Count; i++)
            {
                var record = _pending[i];
                var outcome = EvaluationRunnerService.Poll(record, now);
                if (outcome == null) continue;
                _pending.RemoveAt(i--);
                EvaluationRunnerService.Acknowledge(_projectRoot, record, now);
                Consume(outcome);
                consumed = true;
            }
            return consumed;
        }

        private void Consume(EvaluationOutcome outcome)
        {
            _outcomes[outcome.Command] = outcome;
            switch (outcome.Command)
            {
                case "start":
                    if (outcome.Ok) _viewedSessionId = null;
                    break;
                case "report":
                    var sessionId = outcome.Data?.Value<string>("sessionId");
                    if (EvaluationState.IsSessionId(sessionId)) _viewedSessionId = sessionId;
                    break;
                case "usage":
                    if (outcome.Ok) _usageEditorAttempt = null;
                    break;
            }
            CheckModeRestore(false);
        }

        // ===== State =====

        private void Refresh(bool full)
        {
            if (_disposed || _scroll == null) return;
            ReadState();
            if (full)
            {
                _marker = EvaluationMarker.Read(_projectRoot);
                _history = EvaluationState.ListSessions(_projectRoot, HistoryLimit);
            }
            RenderHeader();
            RenderEnvironment();
            RenderConfig();
            RenderPrompt();
            RenderProgress();
            RenderResult();
            if (full) RenderHistory();
        }

        private void ReadState()
        {
            _stateIssue = null;
            _session = null;
            _attempt = null;
            _current = EvaluationState.ReadCurrent(_projectRoot, out var currentRaw);
            NoteIssue(currentRaw);
            if (_current != null)
            {
                _session = EvaluationState.ReadSession(_projectRoot, _current.SessionId, out var sessionRaw);
                NoteIssue(sessionRaw);
                if (_session != null && _session.Status == "active" && _current.ActiveAttemptId != null)
                {
                    _attempt = EvaluationState.ReadAttempt(_projectRoot, _session.SessionId, _current.ActiveAttemptId, out var attemptRaw);
                    NoteIssue(attemptRaw);
                }
            }
            _runnerBusy = EvaluationRunnerService.IsRunnerBusy(_projectRoot, DateTime.UtcNow, out _lock);
            ReadGroup();

            var status = _session?.Status;
            if (_lastSessionStatus == "active" && status != null && status != "active") CheckModeRestore(false);
            _lastSessionStatus = status;

            // The result is shown only once nothing is in progress: a finished group, else the newest finished session.
            _resultSession = null;
            if (!Working && !GroupResultShown)
            {
                var viewed = ViewedSession();
                if (viewed != null && viewed.Status != "active") _resultSession = viewed;
            }
        }

        /// <summary>Maps the All-tasks run onto the sessions. Its record stays after completion, so the result re-renders after a reload.</summary>
        private void ReadGroup()
        {
            if (_group == null) return;
            var sessions = EvaluationState.ListSessions(_projectRoot, GroupSessionScan);
            _groupProgress = EvaluationState.MergeGroup(_group, sessions, ReportOf, _manifest);
        }

        private JObject ReportOf(EvaluationState.SessionInfo session)
        {
            var report = EvaluationState.ReadReport(_projectRoot, session);
            return report.Status == EvaluationState.ReadStatus.Ok ? report.Value : null;
        }

        private void NoteIssue(EvaluationState.ReadResult raw)
        {
            if (_stateIssue != null) return;
            if (raw.Status == EvaluationState.ReadStatus.Corrupt) _stateIssue = EvaluationProblem.Local("STATE_CORRUPT");
            else if (raw.Status == EvaluationState.ReadStatus.Unsupported) _stateIssue = EvaluationProblem.Local("SCHEMA_UNSUPPORTED");
        }

        private EvaluationState.SessionInfo ViewedSession()
        {
            if (_viewedSessionId != null)
            {
                if (_session != null && _session.SessionId == _viewedSessionId) return _session;
                return EvaluationState.ReadSession(_projectRoot, _viewedSessionId, out _);
            }
            if (_session != null && _session.Status != "active") return _session;
            foreach (var session in _history)
            {
                if (session.Status != "active") return session;
            }
            return null;
        }

        private bool IsPending(string command) => _pending.Exists(record => record.Command == command);

    }
}

// Producer:Betsy
