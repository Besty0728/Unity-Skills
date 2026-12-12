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
        // ===== Rendering =====

        private void ApplyStaticTexts()
        {
            SetText(_title, SkillsLocalization.Get("tab_eval_title"));
            SetText(_checkBtn, SkillsLocalization.Get("tab_eval_recheck_btn"));
            SetText(_introPanelK, SkillsLocalization.Get("tab_eval_intro_panel_k"));
            SetText(_introPanelV, SkillsLocalization.Get("tab_eval_intro_panel_v"));
            SetText(_introAgentK, SkillsLocalization.Get("tab_eval_intro_agent_k"));
            SetText(_introAgentV, SkillsLocalization.Get("tab_eval_intro_agent_v"));
            SetText(_introBoth, SkillsLocalization.Get("tab_eval_intro_both"));

            SetText(_markerLabel, SkillsLocalization.Get("tab_eval_marker_label"));
            SetText(_markerBtn, SkillsLocalization.Get("tab_eval_marker_btn"));
            SetText(_markerConfirmText, SkillsLocalization.Get("tab_eval_marker_confirm_text"));
            SetText(_markerConfirmOk, SkillsLocalization.Get("tab_eval_marker_confirm_ok"));
            SetText(_markerConfirmCancel, SkillsLocalization.Get("tab_eval_cancel"));
            SetText(_pythonLabel, SkillsLocalization.Get("tab_eval_python_label"));
            SetText(_pythonDetectBtn, SkillsLocalization.Get("tab_eval_python_detect_btn"));
            SetText(_pythonOverrideLabel, SkillsLocalization.Get("tab_eval_python_override_label"));
            if (_pythonOverride != null) _pythonOverride.tooltip = SkillsLocalization.Get("tab_eval_python_override_tip");
            SetText(_pythonUseBtn, SkillsLocalization.Get("tab_eval_python_use_btn"));
            SetText(_pythonClearBtn, SkillsLocalization.Get("tab_eval_python_clear_btn"));
            SetText(_modeLabel, SkillsLocalization.Get("tab_eval_mode_label"));
            SetText(_modeSwitchBtn, SkillsLocalization.Get("tab_eval_mode_switch_btn"));
            SetText(_modeRestoreBtn, SkillsLocalization.Get("tab_eval_mode_restore_btn"));
            SetText(_cleanupBtn, SkillsLocalization.Get("tab_eval_cleanup_btn"));

            SetText(_configTitle, SkillsLocalization.Get("tab_eval_step_choose"));
            SetText(_scopeButtons[ScopeTier], SkillsLocalization.Get("tab_eval_scope_tier"));
            SetText(_scopeButtons[ScopeAll], SkillsLocalization.Get("tab_eval_scope_all"));
            SetText(_scopeButtons[ScopePick], SkillsLocalization.Get("tab_eval_scope_pick"));
            SetText(_trackLabel, SkillsLocalization.Get("tab_eval_track_label"));
            SetText(_tierLabel, SkillsLocalization.Get("tab_eval_tier_label"));
            SetText(_langLabel, SkillsLocalization.Get("tab_eval_lang_label"));
            SetText(_generateBtn, SkillsLocalization.Get("tab_eval_generate_btn"));
            SetText(_clearBtn, SkillsLocalization.Get("tab_eval_clear_btn"));

            SetText(_promptTitle, SkillsLocalization.Get("tab_eval_step_hand"));
            SetText(_copyPromptBtn, SkillsLocalization.Get("tab_eval_copy_btn"));
            SetText(_openPromptBtn, SkillsLocalization.Get("tab_eval_open_prompt_btn"));

            SetText(_progressTitle, SkillsLocalization.Get("tab_eval_progress_title"));
            if (_refreshBtn != null) _refreshBtn.tooltip = SkillsLocalization.Get("tab_eval_refresh");
            SetText(_abortBtn, SkillsLocalization.Get("tab_eval_abort_btn"));
            SetText(_submitHint, SkillsLocalization.Get("tab_eval_submit_hint"));
            SetText(_abortConfirmText, SkillsLocalization.Get("tab_eval_abort_confirm_text"));
            SetText(_abortConfirmOk, SkillsLocalization.Get("tab_eval_abort_confirm_ok"));
            SetText(_abortConfirmCancel, SkillsLocalization.Get("tab_eval_cancel"));

            SetText(_resultTitle, SkillsLocalization.Get("tab_eval_step_result"));
            SetText(_reportBtn, SkillsLocalization.Get("tab_eval_report_btn"));
            SetText(_openReportBtn, SkillsLocalization.Get("tab_eval_open_report_btn"));
            SetText(_revealReportBtn, SkillsLocalization.Get("tab_eval_reveal_btn"));
            SetText(_reportUnofficial, SkillsLocalization.Get("tab_eval_report_unofficial"));
            if (_historyFoldout != null) _historyFoldout.text = SkillsLocalization.Get("tab_eval_history_title");
        }

        private void ApplyChoices()
        {
            SetChoices(_track, Tracks, new List<string>
            {
                SkillsLocalization.Get("tab_eval_track_ops"), SkillsLocalization.Get("tab_eval_track_dev"),
            }, _config.Track);
            SetChoices(_tier, Tiers, new List<string>
            {
                SkillsLocalization.Get("tab_eval_tier_basic"), SkillsLocalization.Get("tab_eval_tier_standard"),
                SkillsLocalization.Get("tab_eval_tier_challenge"),
            }, _config.Tier);
            SetChoices(_lang, PromptLanguages, new List<string>
            {
                SkillsLocalization.Get("tab_eval_lang_zh"), SkillsLocalization.Get("tab_eval_lang_en"),
            }, _promptLang);
        }

        private void RenderHeader()
        {
            string text = null;
            if (_pending.Count > 0)
                text = SkillsLocalization.Get("tab_eval_activity_running", CommandLabel(_pending[0].Command));
            else if (_runnerBusy)
                text = SkillsLocalization.Get("tab_eval_activity_busy", _lock?.Command ?? "?",
                    _lock?.Pid?.ToString(CultureInfo.InvariantCulture) ?? "?");
            SetText(_activity, text ?? string.Empty);
            _activity.SetVisible(text != null);

            string state = null;
            if (Working) state = SkillsLocalization.Get("tab_eval_state_running");
            else if (GroupResultShown || _resultSession != null) state = SkillsLocalization.Get("tab_eval_state_done");
            else state = SkillsLocalization.Get("tab_eval_state_none");
            SetText(_state, state);
            _state.EnableInClassList("ev-state--active", Working);
            _state.EnableInClassList("ev-state--done", !Working && (GroupResultShown || _resultSession != null));
            _intro.SetVisible(_session == null && _group == null);
        }

        private void RenderEnvironment()
        {
            RenderMarker();
            RenderPython();
            RenderMode();
            _checkBtn?.SetEnabled(CanLaunch);
            _cleanupBtn?.SetEnabled(CanLaunch && !_runnerBusy);

            string summary = null;
            if (!IsPending("check") && _outcomes.TryGetValue("check", out var check) && check.Data?["instance"] is JObject instance)
            {
                var plugin = instance.Value<string>("pluginVersion") ?? "?";
                var runner = (check.Data["package"] as JObject)?.Value<string>("runnerVersion") ?? "?";
                var pipeline = (check.Data["pipeline"] as JObject)?.Value<string>("type") ?? "?";
                var taskCount = ((check.Data["selection"] as JObject)?["tasks"] as JArray)?.Count ?? 0;
                summary = SkillsLocalization.Get("tab_eval_check_summary", plugin, runner, pipeline, taskCount);
            }
            SetText(_checkSummary, summary ?? string.Empty);
            _checkSummary.SetVisible(summary != null);
            RenderMessages(_envMessages, "check", "cleanup");
            RenderEnvLine();
        }

        /// <summary>The one-line environment state; the detail rows show only when something needs attention.</summary>
        private void RenderEnvLine()
        {
            var pythonFailed = PythonLocator.Last != null && !PythonLocator.Last.Found;
            var modeWrong = SkillsModeManager.CurrentMode != SkillsOperatingMode.Bypass;
            _outcomes.TryGetValue("check", out var check);
            bool checkFailed = check != null && !check.Ok && !IsPending("check");
            bool attention = pythonFailed || modeWrong || checkFailed;
            bool ready = !attention && check != null && check.Ok && !IsPending("check");

            string key = attention ? "tab_eval_env_attention" : ready ? "tab_eval_env_ready" : "tab_eval_env_unchecked";
            SetText(_envLine, SkillsLocalization.Get(key));
            _envLine.EnableInClassList("ev-env--ok", ready);
            _envLine.EnableInClassList("ev-env--warn", attention);

            _envSection.SetVisible(attention || IsPending("cleanup") || _outcomes.ContainsKey("cleanup"));
        }

        private void RenderMarker()
        {
            switch (_marker)
            {
                case EvaluationMarker.MarkerState.Valid:
                    SetText(_markerValue, SkillsLocalization.Get("tab_eval_marker_yes"));
                    SetState(_markerValue, "ok");
                    break;
                case EvaluationMarker.MarkerState.Invalid:
                    SetText(_markerValue, SkillsLocalization.Get("tab_eval_marker_invalid"));
                    SetState(_markerValue, "warn");
                    break;
                default:
                    SetText(_markerValue, SkillsLocalization.Get("tab_eval_marker_no"));
                    SetState(_markerValue, null);
                    break;
            }
            _markerBtn.SetVisible(_marker != EvaluationMarker.MarkerState.Valid && !_markerConfirmOpen);
            _markerConfirm.SetVisible(_markerConfirmOpen);
            SetText(_markerError, _markerErrorText ?? string.Empty);
            _markerError.SetVisible(_markerErrorText != null);
        }

        private void RenderPython()
        {
            var last = PythonLocator.Last;
            string text = string.Empty;
            string state = null;
            if (PythonLocator.IsLocating)
            {
                text = SkillsLocalization.Get("tab_eval_python_detecting");
            }
            else if (last != null && last.Found)
            {
                text = SkillsLocalization.Get("tab_eval_python_found", last.Version, last.Executable);
                state = "ok";
            }
            else if (last != null && last.FromOverride)
            {
                text = SkillsLocalization.Get("tab_eval_python_override_failed", last.Candidate ?? string.Empty, last.Error ?? string.Empty);
                state = "error";
            }
            else if (last != null)
            {
                text = SkillsLocalization.Get("tab_eval_python_missing");
                state = "error";
            }
            SetText(_pythonValue, text);
            SetState(_pythonValue, state);
            _pythonDetectBtn?.SetEnabled(!PythonLocator.IsLocating);
        }

        private void RenderMode()
        {
            var mode = SkillsModeManager.CurrentMode;
            bool bypass = mode == SkillsOperatingMode.Bypass;
            SetText(_modeValue, bypass
                ? SkillsLocalization.Get("tab_eval_mode_ok", ModeName(mode))
                : SkillsLocalization.Get("tab_eval_mode_needs_bypass", ModeName(mode)));
            SetState(_modeValue, bypass ? "ok" : "warn");

            var pending = EvaluationModeGuard.Pending(EvaluationModeGuard.Editor);
            bool active = Working;
            _modeSwitchBtn.SetVisible(!bypass);
            _modeRestoreBtn.SetVisible(pending != null);
            _modeRestoreBtn?.SetEnabled(!active);
            if (_modeRestoreBtn != null)
                _modeRestoreBtn.tooltip = active ? SkillsLocalization.Get("tab_eval_mode_restore_blocked") : string.Empty;

            string note = null;
            if (pending != null)
                note = SkillsLocalization.Get("tab_eval_mode_restore_pending", ModeName(EvaluationModeGuard.ParseMode(pending.PreviousMode)));
            else if (_modeNote == ModeNote.Restored)
                note = SkillsLocalization.Get("tab_eval_mode_restored", ModeName(_restoredMode));
            else if (_modeNote == ModeNote.KeyCleared)
                note = SkillsLocalization.Get("tab_eval_mode_key_cleared");
            SetText(_modeNoteLabel, note ?? string.Empty);
            _modeNoteLabel.SetVisible(note != null);
        }

        /// <summary>Step 1: scope, fields, picks, the Generate and Clear buttons, and the lock while work runs.</summary>
        private void RenderConfig()
        {
            bool locked = Working;
            bool all = _config.Scope == ScopeAll;
            bool pick = _config.Scope == ScopePick;

            foreach (var pair in _scopeButtons)
            {
                pair.Value.EnableInClassList("is-selected", pair.Key == _config.Scope);
                pair.Value.SetEnabled(!locked);
            }
            _trackRow.SetVisible(!all);
            _tierRow.SetVisible(!all);
            _track?.SetEnabled(!locked);
            _tier?.SetEnabled(!locked);
            _lang?.SetEnabled(!locked);
            _allHint.SetVisible(all);
            if (all) RenderAllHint();
            if (pick) RenderPicks();
            _picksBox.SetVisible(pick);
            foreach (var child in _picksBox.Children()) child.SetEnabled(!locked);

            var count = SelectedTasks().Count;
            SetText(_configCount, SkillsLocalization.Get("tab_eval_task_count", count));

            bool canGenerate = !locked && (all ? PythonReady && !_disposed : CanLaunch && !_runnerBusy);
            if ((pick || all) && count == 0) canGenerate = false;
            _generateBtn.SetEnabled(canGenerate);
            _clearBtn.SetVisible(_group != null);
            _clearBtn.SetEnabled(!_disposed);

            SetText(_configLocked, locked ? SkillsLocalization.Get("tab_eval_config_locked") : string.Empty);
            _configLocked.SetVisible(locked);
            RenderMessages(_startMessages, "start");
        }

        /// <summary>The All-tasks scope names what this project's render pipeline runs, so the count shows before Generate.</summary>
        private void RenderAllHint()
        {
            var combos = EvaluationState.AllCombos(_manifest, _pipeline);
            if (combos.Count == 0)
            {
                SetText(_allHint, SkillsLocalization.Get("tab_eval_all_none", _pipeline));
                return;
            }
            var names = combos.ConvertAll(combo => combo.Track + " " + combo.Tier);
            var count = SelectedTasks().Count;
            var total = EvaluationState.PackTaskCount(_manifest);
            SetText(_allHint, total > count
                ? SkillsLocalization.Get("tab_eval_all_hint_partial", count, _pipeline, string.Join(", ", names), total, total - count)
                : SkillsLocalization.Get("tab_eval_all_hint", count, _pipeline, string.Join(", ", names)));
        }

        /// <summary>The ticked tasks of the chosen tier. Every task starts ticked; the list rebuilds when the tier changes.</summary>
        private void RenderPicks()
        {
            var key = _config.Track + "/" + _config.Tier;
            if (_picksKey == key) return;
            _picksKey = key;
            var ids = EvaluationState.ManifestTaskIds(_manifest, _config.Track, _config.Tier);
            _picks = new HashSet<string>(ids, StringComparer.Ordinal);
            _picksBox.Clear();
            foreach (var id in ids)
            {
                var taskId = id;
                var toggle = new Toggle(taskId) { value = true };
                toggle.AddToClassList("ev-pick");
                toggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue) _picks.Add(taskId);
                    else _picks.Remove(taskId);
                    RenderConfig();
                });
                _picksBox.Add(toggle);
            }
        }

        /// <summary>Step 2: the All-tasks prompt, or the session prompt copied or opened from its file.</summary>
        private void RenderPrompt()
        {
            bool group = GroupRunning;
            bool session = !group && _session?.Status == "active";
            _prompt.SetVisible(group || session);
            if (!group && !session) return;

            if (group)
            {
                var text = GroupPromptText();
                SetText(_promptHint, SkillsLocalization.Get("tab_eval_prompt_hint_group", _group.Combos.Count));
                SetText(_promptText, text ?? string.Empty);
                _promptScroll.SetVisible(text != null);
                SetText(_promptNote, text == null ? SkillsLocalization.Get("tab_eval_start_needs_python") : string.Empty);
                _promptNote.SetVisible(text == null);
                _copyPromptBtn.SetEnabled(text != null);
                _openPromptBtn.SetVisible(false);
            }
            else
            {
                var hasPrompt = PromptFile(_session) != null;
                SetText(_promptHint, SkillsLocalization.Get("tab_eval_prompt_hint_session"));
                _promptScroll.SetVisible(false);
                string note = null;
                if (_copyFailedPath != null) note = SkillsLocalization.Get("tab_eval_prompt_missing", _copyFailedPath);
                else if (hasPrompt) note = SkillsLocalization.Get("tab_eval_prompt_lang_note", LanguageLabel(PromptLanguageOf(_session)));
                else note = SkillsLocalization.Get("tab_eval_prompt_missing",
                    EvaluationState.SessionPromptFile(_projectRoot, _session.SessionId, PromptLanguageOf(_session)));
                SetText(_promptNote, note);
                _promptNote.SetVisible(true);
                _copyPromptBtn.SetEnabled(hasPrompt);
                _openPromptBtn.SetVisible(true);
                _openPromptBtn.SetEnabled(hasPrompt);
            }

            var copiedNow = _copiedKey != null && _copiedKey == (group ? GroupCopyKey : _session?.SessionId);
            SetText(_copied, copiedNow ? SkillsLocalization.Get("tab_eval_copied") : string.Empty);
            _copied.SetVisible(copiedNow);
        }

        private static string LanguageLabel(string lang)
        {
            return SkillsLocalization.Get(lang == PromptLanguages[0] ? "tab_eval_lang_zh" : "tab_eval_lang_en");
        }

        /// <summary>Step 3: the session's or the run's tasks as chips, one bar, the current task, submit and abort.</summary>
        private void RenderProgress()
        {
            _taskList?.Clear();
            bool group = _group != null && _groupProgress != null;
            bool session = _session != null;
            _progress.SetVisible(session || group);
            if (!session && !group)
            {
                _abortConfirmOpen = false;
                return;
            }

            bool active = _session?.Status == "active";
            List<EvaluationState.GroupTask> rows;
            if (group)
            {
                rows = _groupProgress.Tasks;
                SetText(_sessionLine, SkillsLocalization.Get("tab_eval_group_line",
                    _groupProgress.FinishedSessions, _groupProgress.Combos.Count));
            }
            else
            {
                rows = SessionRows(_session);
                SetText(_sessionLine, SkillsLocalization.Get("tab_eval_session_line", _session.SessionId,
                    SessionStatusLabel(_session.Status), CountFinished(rows), rows.Count, RunModeShort(_session.Mode),
                    _session.Track ?? "?", _session.Tier ?? "?"));
            }

            int finished = CountFinished(rows);
            SetText(_progressCount, SkillsLocalization.Get("tab_eval_progress_count", finished, rows.Count));
            _progressFill.style.width = new Length(rows.Count > 0 ? (float)(100.0 * finished / rows.Count) : 0f, LengthUnit.Percent);
            RenderTaskChips(rows, group);

            string taskText = null;
            if (active && _attempt != null)
            {
                var issued = EvaluationState.ParseIso(_attempt.IssuedAt);
                var elapsed = issued.HasValue ? Math.Max(0, (int)(DateTime.UtcNow - issued.Value).TotalMinutes) : 0;
                taskText = SkillsLocalization.Get("tab_eval_task_line", _attempt.TaskId ?? "?", _attempt.K, rows.Count,
                    PhaseLabel(_attempt.Phase), elapsed, _attempt.Minutes?.ToString(CultureInfo.InvariantCulture) ?? "?");
            }
            else if (active)
            {
                taskText = SkillsLocalization.Get("tab_eval_waiting_next");
            }
            SetText(_taskLine, taskText ?? string.Empty);
            _taskLine.SetVisible(taskText != null);

            var phase = active ? _attempt?.Phase : null;
            bool submittable = phase == "ready" || phase == "submitted" || phase == "verifying" || phase == "pending_verification";
            SetText(_submitBtn, phase == "pending_verification"
                ? SkillsLocalization.Get("tab_eval_retry_verify_btn")
                : SkillsLocalization.Get("tab_eval_submit_btn"));
            _submitBtn?.SetEnabled(submittable && CanLaunch && !_runnerBusy);
            _abortBtn?.SetEnabled(active && CanLaunch && !_runnerBusy);
            if (!active) _abortConfirmOpen = false;
            _abortConfirm.SetVisible(_abortConfirmOpen);

            RenderMessages(_progressMessages, "submit", "abort");
            if (_stateIssue != null && _progressMessages != null)
                _progressMessages.Insert(0, MessageLabel(LocalizeProblem(_stateIssue), "eval-message--problem"));
        }

        private static List<EvaluationState.GroupTask> SessionRows(EvaluationState.SessionInfo session)
        {
            var rows = new List<EvaluationState.GroupTask>();
            foreach (var taskId in session.Order)
            {
                var state = session.Tasks.TryGetValue(taskId, out var entry) ? entry.State : null;
                rows.Add(new EvaluationState.GroupTask { Track = session.Track, Tier = session.Tier, TaskId = taskId, State = state });
            }
            return rows;
        }

        private static int CountFinished(List<EvaluationState.GroupTask> rows)
        {
            int count = 0;
            foreach (var row in rows)
            {
                if (row.Status != null || row.State == "done" || row.State == "invalid" || row.State == "cancelled") count++;
            }
            return count;
        }

        /// <summary>One chip per task; an All-tasks run groups them under a heading per track and tier.</summary>
        private void RenderTaskChips(List<EvaluationState.GroupTask> rows, bool byCombo)
        {
            VisualElement line = null;
            string current = null;
            foreach (var row in rows)
            {
                var combo = row.Track + "/" + row.Tier;
                if (line == null || (byCombo && combo != current))
                {
                    current = combo;
                    if (byCombo)
                    {
                        var heading = new Label(SkillsLocalization.Get("tab_eval_combo_label", row.Track ?? "?", row.Tier ?? "?"));
                        heading.AddToClassList("ev-combo");
                        _taskList.Add(heading);
                    }
                    line = new VisualElement();
                    line.AddToClassList("ev-chips");
                    _taskList.Add(line);
                }

                var chip = new Label(row.TaskId);
                chip.AddToClassList("ev-chip");
                var chipClass = ChipClass(row);
                if (chipClass != null) chip.AddToClassList(chipClass);
                chip.tooltip = row.Status != null ? ResultLabel(row.Status) : TaskStateLabel(row.State);
                line.Add(chip);
            }
        }

        private static string ChipClass(EvaluationState.GroupTask row)
        {
            switch (row.Status)
            {
                case "pass": return "ev-chip--pass";
                case "partial": return "ev-chip--partial";
                case "fail": return "ev-chip--fail";
            }
            switch (row.State)
            {
                case "done": return ChipDone;
                case "issued": return "ev-chip--current";
                default: return null;
            }
        }
    }
}

// Producer:Betsy
