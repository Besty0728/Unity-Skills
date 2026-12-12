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
        /// <summary>Step 4: the finished group's or the viewed session's result, with its per-task rows.</summary>
        private void RenderResult()
        {
            _reportTasks?.Clear();
            _resultTiers?.Clear();
            _reportUnofficial.SetVisible(false);
            _resultVerdict.SetVisible(false);
            _resultModels.SetVisible(false);

            bool shown = false;
            if (GroupResultShown)
            {
                RenderGroupResult(_groupProgress);
                shown = true;
            }
            else if (_resultSession != null)
            {
                RenderSessionResult(_resultSession);
                shown = true;
            }

            _result.SetVisible(shown);
            RenderMessages(_reportMessages, "report", "usage");
        }

        private void RenderSessionResult(EvaluationState.SessionInfo viewed)
        {
            SetText(_resultSessionLabel, SkillsLocalization.Get("tab_eval_report_session", viewed.SessionId,
                SessionStatusLabel(viewed.Status), FormatLocal(viewed.CreatedAt, "yyyy-MM-dd HH:mm")));
            var report = EvaluationState.ReadReport(_projectRoot, viewed);
            var markdown = EvaluationState.ReportMarkdownPath(_projectRoot, viewed);
            if (report.Status != EvaluationState.ReadStatus.Ok)
            {
                string text = report.Status == EvaluationState.ReadStatus.Missing
                    ? SkillsLocalization.Get("tab_eval_report_missing")
                    : LocalizeProblem(EvaluationProblem.Local(report.Status == EvaluationState.ReadStatus.Unsupported
                        ? "SCHEMA_UNSUPPORTED"
                        : "STATE_CORRUPT"));
                SetResultNumbers(string.Empty, text);
                SetGrade(null);
                SetFill(_resultFill, 0);
                SetText(_resultMeta, string.Empty);
                _resultMeta.SetVisible(false);
                _reportBtn.SetVisible(report.Status == EvaluationState.ReadStatus.Missing && viewed.Status != "active");
                _reportBtn.SetEnabled(CanLaunch && !_runnerBusy);
                _openReportBtn.SetVisible(false);
                _revealReportBtn.SetVisible(false);
                return;
            }

            var totals = report.Value["summary"] as JObject;
            int tasks = CountOf(totals, "tasks");
            int pass = CountOf(totals, "pass");
            int partial = CountOf(totals, "partial");
            int fail = CountOf(totals, "fail");
            var rate = pass + partial + fail > 0 ? (double)pass / (pass + partial + fail) : 0;
            var rows = new List<JObject>();
            if (report.Value["tasks"] is JArray taskRows)
            {
                foreach (var row in taskRows)
                {
                    if (row is JObject task)
                    {
                        rows.Add(task);
                        AddReportTask(task, viewed.SessionId);
                    }
                }
            }

            SetResultNumbers(pass.ToString(CultureInfo.InvariantCulture),
                SkillsLocalization.Get("tab_eval_result_den", tasks));
            SetGrade(report.Value.Value<string>("grade") ?? EvaluationState.GradeFor(pass, partial, fail));
            SetFill(_resultFill, rate);
            ShowMeta(rate, Number(totals?["meanCompletion"], "0"));

            var models = EvaluationState.ModelNames(rows);
            _resultModels.SetVisible(models.Count > 0);
            if (models.Count > 0) SetText(_resultModels, SkillsLocalization.Get("tab_eval_result_models", string.Join(", ", models)));

            var verdict = report.Value.Value<string>("verdict");
            _resultVerdict.SetVisible(!string.IsNullOrEmpty(verdict));
            if (!string.IsNullOrEmpty(verdict)) SetText(_resultVerdict, verdict);

            _reportUnofficial.SetVisible(report.Value["official"]?.Type == JTokenType.Boolean && !report.Value.Value<bool>("official"));
            _reportBtn.SetVisible(false);
            bool hasMarkdown = markdown != null && File.Exists(markdown);
            _openReportBtn.SetVisible(hasMarkdown);
            _revealReportBtn.SetVisible(hasMarkdown);
        }

        /// <summary>The All-tasks result: counts over all six sessions' tasks, the grade, and each tier's runner verdict.</summary>
        private void RenderGroupResult(EvaluationState.GroupProgress progress)
        {
            var summary = EvaluationState.SummarizeGroup(progress);
            SetText(_resultSessionLabel, SkillsLocalization.Get("tab_eval_result_group", progress.Combos.Count, summary.Tasks));
            SetResultNumbers(summary.Pass.ToString(CultureInfo.InvariantCulture),
                SkillsLocalization.Get("tab_eval_result_den", summary.Tasks));
            SetGrade(summary.Grade);
            var gradable = summary.Pass + summary.Partial + summary.Fail;
            SetFill(_resultFill, gradable > 0 ? (double)summary.Pass / gradable : 0);
            ShowMeta(gradable > 0 ? (double)summary.Pass / gradable : 0,
                summary.MeanCompletion?.ToString("0", CultureInfo.InvariantCulture) ?? "-");

            _resultModels.SetVisible(summary.Models.Count > 0);
            if (summary.Models.Count > 0) SetText(_resultModels, SkillsLocalization.Get("tab_eval_result_models", string.Join(", ", summary.Models)));
            _resultVerdict.SetVisible(false);
            _reportUnofficial.SetVisible(false);

            foreach (var combo in progress.Combos)
            {
                var verdict = combo.Report?.Value<string>("verdict");
                if (string.IsNullOrEmpty(verdict)) continue;
                var line = new Label(SkillsLocalization.Get("tab_eval_combo_verdict",
                    SkillsLocalization.Get("tab_eval_combo_label", combo.Combo.Track, combo.Combo.Tier), verdict));
                line.AddToClassList("ev-verdict");
                _resultTiers.Add(line);
            }

            foreach (var task in progress.Tasks)
            {
                var completion = task.Completion?.ToString("0.0", CultureInfo.InvariantCulture) ?? "-";
                var line = SkillsLocalization.Get("tab_eval_report_task", ResultLabel(task.Status), completion);
                AddListRow(_reportTasks, task.TaskId, line);
            }
            _reportBtn.SetVisible(false);
            _openReportBtn.SetVisible(false);
            _revealReportBtn.SetVisible(false);
        }

        private void SetResultNumbers(string score, string den)
        {
            SetText(_resultScore, score);
            _resultScore.SetVisible(!string.IsNullOrEmpty(score));
            SetText(_resultDen, den);
        }

        private void ShowMeta(double rate, string meanCompletion)
        {
            _resultMeta.SetVisible(true);
            SetText(_resultMeta, SkillsLocalization.Get("tab_eval_result_meta",
                rate.ToString("0%", CultureInfo.InvariantCulture), meanCompletion));
        }

        private void SetGrade(string grade)
        {
            var text = GradeLabel(grade);
            SetText(_resultGrade, text == null ? string.Empty : SkillsLocalization.Get("tab_eval_result_overall", text));
            _resultGrade.SetVisible(text != null);
            _resultGrade.EnableInClassList("ev-grade--excellent", grade == "excellent");
            _resultGrade.EnableInClassList("ev-grade--good", grade == "good");
            _resultGrade.EnableInClassList("ev-grade--pass", grade == "pass");
            _resultGrade.EnableInClassList("ev-grade--needs-work", grade == "needs_work");
        }

        private static string GradeLabel(string grade)
        {
            switch (grade)
            {
                case "excellent": return SkillsLocalization.Get("tab_eval_grade_excellent");
                case "good": return SkillsLocalization.Get("tab_eval_grade_good");
                case "pass": return SkillsLocalization.Get("tab_eval_grade_pass");
                case "needs_work": return SkillsLocalization.Get("tab_eval_grade_needs_work");
                default: return null;
            }
        }

        private static void SetFill(VisualElement fill, double fraction)
        {
            fill.style.width = new Length((float)(Math.Max(0, Math.Min(1, fraction)) * 100), LengthUnit.Percent);
        }

        private static int CountOf(JObject totals, string key)
        {
            var token = totals?[key];
            return token != null && token.Type == JTokenType.Integer ? token.Value<int>() : 0;
        }

        private void AddReportTask(JObject task, string sessionId)
        {
            var taskId = task.Value<string>("taskId") ?? "?";
            var attemptId = task.Value<string>("attemptId");
            var status = task.Value<string>("status");
            var completion = Number(task["completion"], "0.0");
            var line = SkillsLocalization.Get("tab_eval_report_task", ResultLabel(status), completion);
            var row = AddListRow(_reportTasks, taskId, line);

            var failed = task["requirementsFailed"] as JArray;
            if (failed != null && failed.Count > 0)
            {
                var ids = new List<string>();
                foreach (var id in failed) ids.Add(id.ToString());
                _reportTasks.Add(SubLine(SkillsLocalization.Get("tab_eval_report_failed_reqs", string.Join(", ", ids))));
            }

            var tokens = (task["usage"] as JObject)?["tokens"] as JObject;
            if (tokens != null)
            {
                var processed = Number(tokens["processed"], "N0");
                _reportTasks.Add(SubLine(SkillsLocalization.Get("tab_eval_report_tokens", processed)));
                return;
            }
            if (!EvaluationState.IsAttemptId(attemptId) || Array.IndexOf(ModelOutcomes, status) < 0) return;

            if (_usageEditorAttempt != attemptId)
            {
                var enter = new Button(() =>
                {
                    _usageEditorAttempt = attemptId;
                    RenderResult();
                }) { text = SkillsLocalization.Get("tab_eval_usage_btn") };
                enter.AddToClassList("mini-btn");
                enter.SetEnabled(CanLaunch && !_runnerBusy);
                row.Add(enter);
                return;
            }

            var editor = new VisualElement();
            editor.AddToClassList("eval-usage-editor");
            var input = UsageField(editor, SkillsLocalization.Get("tab_eval_usage_input"));
            var output = UsageField(editor, SkillsLocalization.Get("tab_eval_usage_output"));
            var save = new Button(() => SaveUsage(sessionId, attemptId, input.value, output.value))
            {
                text = SkillsLocalization.Get("tab_eval_usage_save"),
            };
            save.AddToClassList("mini-btn");
            save.AddToClassList("eval-btn-primary");
            save.SetEnabled(CanLaunch && !_runnerBusy);
            var cancel = new Button(() =>
            {
                _usageEditorAttempt = null;
                RenderResult();
            }) { text = SkillsLocalization.Get("tab_eval_cancel") };
            cancel.AddToClassList("mini-btn");
            editor.Add(save);
            editor.Add(cancel);
            _reportTasks.Add(editor);
        }

        private static IntegerField UsageField(VisualElement editor, string label)
        {
            var caption = new Label(label);
            caption.AddToClassList("eval-usage-editor__label");
            editor.Add(caption);
            var field = new IntegerField();
            field.AddToClassList("eval-usage-editor__field");
            editor.Add(field);
            return field;
        }

        private void RenderHistory()
        {
            if (_historyList == null) return;
            _historyList.Clear();
            if (_history.Count == 0)
            {
                _historyList.Add(SubLine(SkillsLocalization.Get("tab_eval_history_empty")));
                return;
            }
            var viewedId = _resultSession?.SessionId;
            foreach (var session in _history)
            {
                var row = AddListRow(_historyList, session.SessionId, SkillsLocalization.Get("tab_eval_history_row",
                    FormatLocal(session.CreatedAt, "yyyy-MM-dd HH:mm"), SessionStatusLabel(session.Status),
                    session.Track ?? "?", session.Tier ?? "?"));
                row.AddToClassList("eval-list-row--history");
                var id = session.SessionId;
                var view = new Button(() =>
                {
                    _viewedSessionId = id;
                    _groupResultHidden = true;
                    Refresh(false);
                }) { text = SkillsLocalization.Get("tab_eval_view_btn") };
                view.AddToClassList("mini-btn");
                view.SetEnabled(id != viewedId);
                row.Add(view);
            }
        }

        private void RenderMessages(VisualElement container, params string[] commands)
        {
            if (container == null) return;
            container.Clear();
            foreach (var command in commands)
            {
                if (IsPending(command))
                {
                    container.Add(MessageLabel(SkillsLocalization.Get("tab_eval_activity_running", CommandLabel(command)), "eval-message-head"));
                    continue;
                }
                if (_outcomes.TryGetValue(command, out var outcome)) AddOutcome(container, outcome);
            }
        }

        private void AddOutcome(VisualElement container, EvaluationOutcome outcome)
        {
            var head = new VisualElement();
            head.AddToClassList("eval-message-row");
            var title = new Label(SkillsLocalization.Get("tab_eval_finished_fmt", CommandLabel(outcome.Command),
                FormatLocal(outcome.FinishedAt, "HH:mm:ss")));
            title.AddToClassList("eval-message-head");
            head.Add(title);
            if (outcome.Problems.Count > 0 && !string.IsNullOrEmpty(outcome.LogFile) && File.Exists(outcome.LogFile))
            {
                var log = new Button(() => OpenFile(outcome.LogFile)) { text = SkillsLocalization.Get("tab_eval_open_log") };
                log.AddToClassList("mini-btn");
                head.Add(log);
            }
            container.Add(head);

            var summary = OutcomeSummary(outcome, out var summaryClass);
            if (summary != null) container.Add(MessageLabel(summary, summaryClass));
            foreach (var problem in outcome.Problems)
                container.Add(MessageLabel(LocalizeProblem(problem), "eval-message--problem"));
            foreach (var notice in outcome.Notices)
                container.Add(MessageLabel(LocalizeProblem(notice), "eval-message--notice"));
        }

        private static string OutcomeSummary(EvaluationOutcome outcome, out string cssClass)
        {
            cssClass = "eval-message--ok";
            var data = outcome.Data;
            // No data: the runner never answered (launch failure, crash); its problem says why.
            if (data == null && !outcome.Ok) return null;
            switch (outcome.Command)
            {
                case "check":
                    if (outcome.Ok) return SkillsLocalization.Get("tab_eval_check_ready");
                    cssClass = "eval-message--problem";
                    return SkillsLocalization.Get("tab_eval_check_blocked", outcome.Problems.Count);
                case "start":
                    if (!outcome.Ok || data == null) return null;
                    var sessionId = data.Value<string>("sessionId") ?? "?";
                    var taskCount = data.Value<int?>("n") ?? 0;
                    return data.Value<bool?>("created") == true
                        ? SkillsLocalization.Get("tab_eval_session_started", sessionId, taskCount)
                        : SkillsLocalization.Get("tab_eval_session_resumed", sessionId);
                case "submit":
                    if (!outcome.Ok || data == null) return null;
                    var remaining = data.Value<int?>("remaining") ?? 0;
                    return data.Value<bool?>("done") == true
                        ? SkillsLocalization.Get("tab_eval_session_done")
                        : SkillsLocalization.Get("tab_eval_submitted", remaining);
                case "abort":
                    return outcome.Ok ? SkillsLocalization.Get("tab_eval_aborted") : null;
                case "report":
                    return outcome.Ok ? SkillsLocalization.Get("tab_eval_report_built") : null;
                case "usage":
                    return outcome.Ok ? SkillsLocalization.Get("tab_eval_usage_saved", data?.Value<string>("attemptId") ?? "?") : null;
                case "cleanup":
                    if (!outcome.Ok || data == null) return null;
                    var removed = (data["removed"] as JArray)?.Count ?? 0;
                    var skipped = (data["skipped"] as JArray)?.Count ?? 0;
                    return SkillsLocalization.Get("tab_eval_cleanup_done", removed, skipped);
                default:
                    return null;
            }
        }

        // ===== Labels =====

        private static string CommandLabel(string command)
        {
            switch (command)
            {
                case "check": return SkillsLocalization.Get("tab_eval_cmd_check");
                case "start": return SkillsLocalization.Get("tab_eval_cmd_start");
                case "submit": return SkillsLocalization.Get("tab_eval_cmd_submit");
                case "abort": return SkillsLocalization.Get("tab_eval_cmd_abort");
                case "report": return SkillsLocalization.Get("tab_eval_cmd_report");
                case "usage": return SkillsLocalization.Get("tab_eval_cmd_usage");
                case "cleanup": return SkillsLocalization.Get("tab_eval_cmd_cleanup");
                default: return command ?? "?";
            }
        }

        private static string ModeName(SkillsOperatingMode mode)
        {
            switch (mode)
            {
                case SkillsOperatingMode.Approval: return SkillsLocalization.Get("perm_mode_approval_short");
                case SkillsOperatingMode.Auto: return SkillsLocalization.Get("perm_mode_auto_short");
                default: return SkillsLocalization.Get("perm_mode_bypass_short");
            }
        }

        private static string SessionStatusLabel(string status)
        {
            switch (status)
            {
                case "active": return SkillsLocalization.Get("tab_eval_status_active");
                case "completed": return SkillsLocalization.Get("tab_eval_status_completed");
                case "aborted": return SkillsLocalization.Get("tab_eval_status_aborted");
                default: return status ?? "?";
            }
        }

        private static string RunModeShort(string mode)
        {
            switch (mode)
            {
                case "suite": return SkillsLocalization.Get("tab_eval_run_mode_suite_short");
                case "strict": return SkillsLocalization.Get("tab_eval_run_mode_strict_short");
                default: return mode ?? "?";
            }
        }

        private static string PhaseLabel(string phase)
        {
            switch (phase)
            {
                case "building": return SkillsLocalization.Get("tab_eval_phase_building");
                case "ready": return SkillsLocalization.Get("tab_eval_phase_ready");
                case "submitted": return SkillsLocalization.Get("tab_eval_phase_submitted");
                case "verifying": return SkillsLocalization.Get("tab_eval_phase_verifying");
                case "pending_verification": return SkillsLocalization.Get("tab_eval_phase_pending_verification");
                case "scored": return SkillsLocalization.Get("tab_eval_phase_scored");
                case "torn_down": return SkillsLocalization.Get("tab_eval_phase_torn_down");
                default: return phase ?? "?";
            }
        }

        private static string TaskStateLabel(string state)
        {
            switch (state)
            {
                case "pending": return SkillsLocalization.Get("tab_eval_task_pending");
                case "issued": return SkillsLocalization.Get("tab_eval_task_issued");
                case "done": return SkillsLocalization.Get("tab_eval_task_done");
                case "invalid": return SkillsLocalization.Get("tab_eval_task_invalid");
                case "cancelled": return SkillsLocalization.Get("tab_eval_task_cancelled");
                default: return state ?? "?";
            }
        }

        private static string ResultLabel(string status)
        {
            switch (status)
            {
                case "pass": return SkillsLocalization.Get("tab_eval_result_pass");
                case "partial": return SkillsLocalization.Get("tab_eval_result_partial");
                case "fail": return SkillsLocalization.Get("tab_eval_result_fail");
                case "invalid": return SkillsLocalization.Get("tab_eval_result_invalid");
                case "contaminated": return SkillsLocalization.Get("tab_eval_result_contaminated");
                case "cancelled": return SkillsLocalization.Get("tab_eval_result_cancelled");
                default: return SkillsLocalization.Get("tab_eval_result_none");
            }
        }

        // ===== Small UI helpers =====

        private static void SetText(TextElement element, string text)
        {
            if (element != null && element.text != text) element.text = text;
        }

        private static void SetState(VisualElement element, string state)
        {
            if (element == null) return;
            element.EnableInClassList("eval-state--ok", state == "ok");
            element.EnableInClassList("eval-state--warn", state == "warn");
            element.EnableInClassList("eval-state--error", state == "error");
        }

        private static Label MessageLabel(string text, string modifier)
        {
            var label = new Label(text);
            label.AddToClassList(modifier == "eval-message-head" ? "eval-message-head" : "eval-message");
            if (modifier != "eval-message-head") label.AddToClassList(modifier);
            return label;
        }

        private static Label SubLine(string text)
        {
            var label = new Label(text);
            label.AddToClassList("eval-list-subline");
            return label;
        }

        private static VisualElement AddListRow(VisualElement container, string id, string text)
        {
            var row = new VisualElement();
            row.AddToClassList("eval-list-row");
            var idLabel = new Label(id);
            idLabel.AddToClassList("eval-list-row__id");
            row.Add(idLabel);
            var textLabel = new Label(text);
            textLabel.AddToClassList("eval-list-row__text");
            row.Add(textLabel);
            container?.Add(row);
            return row;
        }

        private static string Number(JToken token, string format)
        {
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)) return "-";
            return token.Value<double>().ToString(format, CultureInfo.InvariantCulture);
        }

        private static string FormatLocal(string iso, string format)
        {
            var parsed = EvaluationState.ParseIso(iso);
            return parsed.HasValue ? parsed.Value.ToLocalTime().ToString(format, CultureInfo.InvariantCulture) : "-";
        }
    }
}

// Producer:Betsy
