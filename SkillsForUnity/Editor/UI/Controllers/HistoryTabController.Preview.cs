using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;
using UnitySkills.Internal;

namespace UnitySkills
{
    public partial class HistoryTabController
    {
        private VisualElement BuildGroup(HistoryGroup group, bool placePreview)
        {
            string key = group.Key;
            bool open = placePreview || _openGroups.Contains(key);

            var root = new VisualElement();
            root.AddToClassList("history-group");
            root.EnableInClassList("history-group--pre", group.Checkpoint == null);
            root.EnableInClassList("history-group--open", open);

            var body = new VisualElement();
            body.AddToClassList("history-group__body");
            UiVisibility.SetVisible(body, open);

            var button = BuildGroupButton(group);
            var header = BuildGroupHeader(group, button, open);
            header.RegisterCallback<ClickEvent>(evt =>
            {
                // The header toggles the group; its own button keeps its action.
                if (button != null && IsWithin(evt.target as VisualElement, button))
                    return;
                Guard(() => ToggleGroup(key, root, body));
            });
            root.Add(header);

            if (placePreview)
            {
                body.Add(_restorePreview);
                _restorePreview.SetVisible(true);
            }
            if (group.Steps.Count == 0)
                body.Add(StyledLabel(SkillsLocalization.Get("history_group_no_steps"), "history-group__empty"));
            foreach (var step in group.Steps)
                body.Add(BuildStepRow(step));

            root.Add(body);
            return root;
        }

        /// <summary>The header row: chevron, title with its chips, the summary line, the step count, then the group's action.</summary>
        private static VisualElement BuildGroupHeader(HistoryGroup group, Button button, bool open)
        {
            var header = new VisualElement();
            header.AddToClassList("history-group__header");

            header.Add(VectorGlyphs.Disclosure(open, "history-group-chevron"));

            var text = new VisualElement();
            text.AddToClassList("history-group__text");
            var line = new VisualElement();
            line.AddToClassList("history-group__line");
            line.Add(StyledLabel(TitleText(group), "history-group__title"));
            if (group.Id != null)
                line.Add(StyledLabel(group.Id, "history-group__chip"));
            if (group.RestoredHere)
                line.Add(StyledLabel(SkillsLocalization.Get("history_restored_here"), "history-group__chip", "history-group__chip--restored"));
            int undone = group.Steps.Count(step => step.IsReverted);
            if (undone > 0)
                line.Add(StyledLabel(string.Format(SkillsLocalization.Get("history_group_undone_fmt"), undone),
                    "history-group__chip", "history-group__chip--undone"));
            text.Add(line);

            string meta = JoinWith(Separator, FormatTime(group.FirstTimeSeconds), string.Join(", ", group.Agents),
                string.Join(Separator, group.SummaryParts));
            text.Add(StyledLabel(meta, "history-group__summary"));
            header.Add(text);

            header.Add(StyledLabel(string.Format(SkillsLocalization.Get("history_group_steps_fmt"), group.StepCount), "history-group__count"));
            if (button != null)
                header.Add(button);
            return header;
        }

        private static string TitleText(HistoryGroup group)
        {
            switch (group.TitleKind)
            {
                case HistoryTitleKind.Label: return group.Label;
                case HistoryTitleKind.Auto: return SkillsLocalization.Get("history_checkpoint_auto_title");
                case HistoryTitleKind.Guard: return SkillsLocalization.Get("history_checkpoint_guard");
                case HistoryTitleKind.Unnamed: return SkillsLocalization.Get("history_checkpoint_unnamed");
                default: return SkillsLocalization.Get("history_group_before_first");
            }
        }

        /// <summary>The group's action: Undo restore when a restore went back to it, else Preview restore. Null for the steps before the first checkpoint.</summary>
        private Button BuildGroupButton(HistoryGroup group)
        {
            if (group.Checkpoint == null)
                return null;

            var button = new Button();
            button.AddToClassList("mini-btn");
            if (group.RestoredHere)
            {
                string taskId = group.UndoRestoreTaskId;
                string groupKey = group.Key;
                button.text = SkillsLocalization.Get("history_group_undo_btn");
                button.AddToClassList("history-group__undo-btn");
                button.clicked += () => Guard(() => ShowUndoPreview(taskId, groupKey));
            }
            else
            {
                string checkpointId = group.Id;
                button.text = SkillsLocalization.Get("history_preview_btn");
                button.AddToClassList("history-group__preview-btn");
                button.clicked += () => Guard(() => ShowPreview(checkpointId));
            }
            return button;
        }

        private static bool IsWithin(VisualElement element, VisualElement ancestor)
        {
            for (var current = element; current != null; current = current.parent)
            {
                if (current == ancestor)
                    return true;
            }
            return false;
        }

        private VisualElement BuildStepRow(HistoryStep step)
        {
            var row = new VisualElement();
            row.AddToClassList("history-step");
            row.EnableInClassList("history-step--reverted", step.IsReverted);

            var dot = new VisualElement();
            dot.AddToClassList("history-step__dot");
            row.Add(dot);
            row.Add(StyledLabel(VerbText(step.Verb), "history-step__verb"));

            var target = StyledLabel(ShortName(step.Target), "history-step__target");
            target.tooltip = step.Target ?? string.Empty;
            row.Add(target);
            row.Add(StyledLabel(JoinParts(step.Label, step.Id), "history-step__tag"));

            if (step.IsOtherAgent)
                row.Add(StyledLabel("@" + step.Agent, "history-step__agent"));
            if (step.IsReverted)
                row.Add(StyledLabel(SkillsLocalization.Get("history_step_undone"), "history-step__undone"));
            row.Add(StyledLabel(FormatTime(step.TimeSeconds), "history-step__time"));
            return row;
        }

        private static string ShortName(string target) =>
            string.IsNullOrEmpty(target) ? string.Empty : target.Substring(target.LastIndexOf('/') + 1);

        private Button BuildShowEarlierButton(int remaining)
        {
            var button = new Button();
            button.AddToClassList("mini-btn");
            button.AddToClassList("history-show-earlier");
            button.text = string.Format(SkillsLocalization.Get("history_show_earlier_fmt"), Math.Min(GroupPageSize, remaining));
            button.clicked += () => Guard(() =>
            {
                _visibleGroups += GroupPageSize;
                RebuildTimeline();
            });
            return button;
        }

        /// <summary>Opens or closes a group in place; collapsing a group closes its preview, whose panel stays hidden inside it.</summary>
        private void ToggleGroup(string key, VisualElement root, VisualElement body)
        {
            bool open = !_openGroups.Contains(key);
            if (open)
                _openGroups.Add(key);
            else
                _openGroups.Remove(key);
            root.EnableInClassList("history-group--open", open);
            VectorGlyphs.SetOpen(root.Q("history-group-chevron"), open);
            UiVisibility.SetVisible(body, open);
            if (!open && _previewGroupKey == key)
                ClearPreview();
        }

        private static string JoinWith(string separator, params string[] parts) =>
            string.Join(separator, parts.Where(part => !string.IsNullOrEmpty(part)));

        private static string JoinParts(params string[] parts) =>
            string.Join(" ", parts.Where(part => !string.IsNullOrEmpty(part)));

        private static string FormatTime(long unixSeconds) =>
            DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime().ToString("HH:mm:ss");

        private static Label StyledLabel(string text, params string[] classNames)
        {
            var label = new Label(text ?? string.Empty);
            foreach (string className in classNames)
                label.AddToClassList(className);
            return label;
        }

        private void ShowPreview(string checkpointId)
        {
            var preview = WorkflowManager.PreviewTo(checkpointId, true, WorkflowManager.ResolveCallerAgent());
            OpenPreview(preview, PreviewKind.Restore, checkpointId, null);
        }

        private void ShowUndoPreview(string taskId, string groupKey)
        {
            var preview = WorkflowManager.PreviewRedo(taskId, WorkflowManager.ResolveCallerAgent());
            OpenPreview(preview, PreviewKind.Undo, groupKey, taskId);
        }

        private void OpenPreview(RestorePreview preview, PreviewKind kind, string groupKey, string taskId)
        {
            if (preview.error != null)
            {
                ClearPreview();
                ShowResultMessage(preview.error, true);
                RebuildTimeline();
                return;
            }

            _previewKind = kind;
            _previewGroupKey = groupKey;
            _previewTaskId = taskId;
            _openGroups.Add(groupKey);

            _summaryLabel.text = FormatRestoreSummary(preview.plan);
            BuildConflictRows(preview.conflicts);
            _coverageWarning.SetVisible(preview.coverage == "partial");
            _unresolvableLabel.SetVisible(preview.unresolvable.Count > 0);
            _unresolvableLabel.text = string.Format(
                SkillsLocalization.Get("history_unresolvable_fmt"), preview.unresolvable.Count);
            _previewRestoreBtn.text = SkillsLocalization.Get(kind == PreviewKind.Undo ? "history_group_undo_btn" : "history_restore_btn");
            RebuildTimeline();
        }

        private void ClearPreview()
        {
            _previewKind = PreviewKind.None;
            _previewGroupKey = null;
            _previewTaskId = null;
            _restorePreview.SetVisible(false);
        }

        private void CancelPreview()
        {
            ClearPreview();
            RebuildTimeline();
        }

        private void ConfirmPreview()
        {
            if (_previewKind == PreviewKind.Restore)
                RestorePreviewed();
            else if (_previewKind == PreviewKind.Undo)
                UndoPreviewed();
        }

        private static string FormatRestoreSummary(RestorePlanCounts plan)
        {
            string summary = string.Format(SkillsLocalization.Get("history_restore_summary_fmt"),
                plan.modify, plan.delete, plan.recreate);

            var extras = new List<string>();
            if (plan.move > 0) extras.Add(string.Format(SkillsLocalization.Get("history_restore_move_fmt"), plan.move));
            if (plan.settings > 0) extras.Add(string.Format(SkillsLocalization.Get("history_restore_settings_fmt"), plan.settings));
            return extras.Count == 0 ? summary : $"{summary} [{string.Join(", ", extras)}]";
        }

        private void BuildConflictRows(List<RestoreConflict> conflicts)
        {
            _conflictList.Clear();
            _conflictToggles.Clear();
            _conflictsTitle.text = string.Format(SkillsLocalization.Get("history_conflicts_title"), conflicts.Count);

            if (conflicts.Count == 0)
            {
                var none = new Label(SkillsLocalization.Get("history_no_conflicts"));
                none.AddToClassList("muted-label");
                _conflictList.Add(none);
                return;
            }

            foreach (var conflict in conflicts)
            {
                var row = new VisualElement();
                row.AddToClassList("conflict-row");

                var overwrite = new Toggle(SkillsLocalization.Get("history_conflict_overwrite"));
                var target = new Label($"{conflict.target} — {ConflictOwner(conflict)}");
                target.AddToClassList("conflict-row__target");
                var at = new Label(conflict.at);
                at.AddToClassList("conflict-row__at");

                row.Add(overwrite);
                row.Add(target);
                row.Add(at);
                _conflictList.Add(row);
                _conflictToggles.Add((overwrite, conflict.id));
            }
        }

        private static string ConflictOwner(RestoreConflict conflict) => conflict.by == "user"
            ? SkillsLocalization.Get("history_conflict_by_user")
            : string.Format(SkillsLocalization.Get("history_conflict_by_agent"), conflict.by);

        /// <summary>The conflicts the user chose to overwrite: null when the preview had none, "keep" when none was chosen.</summary>
        private string SelectedConflicts()
        {
            if (_conflictToggles.Count == 0)
                return null;
            var chosen = _conflictToggles.Where(entry => entry.Overwrite.value).Select(entry => entry.Id).ToList();
            return chosen.Count == 0 ? "keep" : string.Join(",", chosen);
        }

        private void RestorePreviewed()
        {
            string checkpointId = _previewGroupKey;
            var outcome = WorkflowManager.RestoreTo(checkpointId, true, WorkflowManager.ResolveCallerAgent(), SelectedConflicts());
            if (outcome.error != null)
            {
                // Something changed since the preview (or the position is gone): show why and offer the fresh conflicts.
                ShowResultMessage(outcome.error, true);
                ShowPreview(checkpointId);
                return;
            }

            ClearPreview();
            int applied = outcome.restored + outcome.deleted + outcome.recreated;
            ShowResultMessage(string.Format(SkillsLocalization.Get("history_restore_done_fmt"),
                outcome.to, applied, applied + outcome.failed), outcome.failed > 0);
            foreach (string item in outcome.failedItems)
                SkillsLogger.LogWarning($"Restore failed for {item}");
            RefreshHistory();
        }

        private void UndoPreviewed()
        {
            string taskId = _previewTaskId;
            string groupKey = _previewGroupKey;
            var outcome = WorkflowManager.RedoRestore(taskId, SelectedConflicts());
            if (outcome.error != null)
            {
                ShowResultMessage(outcome.error, true);
                ShowUndoPreview(taskId, groupKey);
                return;
            }

            ClearPreview();
            int applied = outcome.restored + outcome.deleted + outcome.recreated;
            ShowResultMessage(string.Format(SkillsLocalization.Get("history_undo_done_fmt"),
                taskId, applied, applied + outcome.failed), outcome.failed > 0);
            foreach (string item in outcome.failedItems)
                SkillsLogger.LogWarning($"Undo restore failed for {item}");
            RefreshHistory();
        }

        /// <summary>UI callbacks never throw into the editor loop; an unexpected failure is logged and the tab keeps working.</summary>
        private static void Guard(Action body)
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"History tab action failed: {ex}");
            }
        }

        private void ApplyAutoCleanLocalization()
        {
            if (_autoCleanFoldout != null) _autoCleanFoldout.text = SkillsLocalization.Get("autoclean_title");
            if (_autoCleanEnabled != null) _autoCleanEnabled.label = SkillsLocalization.Get("autoclean_enabled");

            SetFieldLabel(_autoCleanCapacityMb, "autoclean_capacity_mb", "autoclean_tip_capacity_mb");
            SetFieldLabel(_autoCleanMaxAge,     "autoclean_max_age",     "autoclean_tip_max_age");

            if (_idleGap != null) _idleGap.label = SkillsLocalization.Get("history_idle_gap_label");

            if (_autoCleanLegacyDeleteBtn != null) _autoCleanLegacyDeleteBtn.text = SkillsLocalization.Get("autoclean_legacy_delete");
            if (_autoCleanRunBtn          != null) _autoCleanRunBtn.text          = SkillsLocalization.Get("autoclean_run_now");
            if (_autoCleanResetBtn        != null) _autoCleanResetBtn.text        = SkillsLocalization.Get("autoclean_reset");
        }

        private void ApplyTimelineLocalization()
        {
            if (_autoCheckpointToggle != null)
            {
                _autoCheckpointToggle.label = SkillsLocalization.Get("history_auto_checkpoint_toggle");
                _autoCheckpointToggle.tooltip = SkillsLocalization.Get("history_auto_checkpoint_tip");
            }
            if (_previewCancelBtn != null) _previewCancelBtn.text = SkillsLocalization.Get("history_cancel_btn");
            if (_previewRestoreBtn != null) _previewRestoreBtn.text = SkillsLocalization.Get("history_restore_btn");
            if (_coverageWarning != null) _coverageWarning.text = SkillsLocalization.Get("history_coverage_partial");
        }

        private static void SetFieldLabel(IntegerField field, string labelKey, string tooltipKey)
        {
            if (field == null) return;
            field.label = SkillsLocalization.Get(labelKey);
            field.tooltip = SkillsLocalization.Get(tooltipKey);
        }

        public void RefreshLocalization()
        {
            if (_historyTitle != null)
                _historyTitle.text = SkillsLocalization.Get("history_tab_title");
            if (_refreshBtn != null) _refreshBtn.tooltip = SkillsLocalization.Get("refresh");
            if (_clearBtn   != null) _clearBtn.text      = SkillsLocalization.Get("history_clear_all");

            if (_cacheWarning != null)
            {
                _cacheWarning.text = SkillsLocalization.Get("history_cache_warning");
            }

            ApplyAutoCleanLocalization();
            ApplyTimelineLocalization();
            UpdateAutoCleanUsage();
            UpdateLegacyBackup();
            RebuildTimeline();
        }

        private void ShowResultMessage(string message, bool isError)
        {
            if (_resultHelpBox == null) return;
            _resultHelpBox.text = message;
            _resultHelpBox.messageType = isError ? HelpBoxMessageType.Warning : HelpBoxMessageType.Info;
            _resultHelpBox.SetVisible(true);
        }
    }

    internal enum HistoryTitleKind { BeforeFirstCheckpoint, Label, Auto, Guard, Unnamed }

    /// <summary>What a step did to one of its objects, or the skill's operation when the step recorded no object.</summary>
    internal enum HistoryVerb { Generic, Create, Modify, Delete, Move, Run }

    /// <summary>One group of the History tab: a checkpoint (null for the steps before the first one) and the steps it heads.</summary>
    internal sealed class HistoryGroup
    {
        public WorkflowCheckpoint Checkpoint;
        public HistoryTitleKind TitleKind;
        public string Label;
        public readonly List<HistoryStep> Steps = new List<HistoryStep>();
        public List<string> Agents = new List<string>();
        public readonly List<string> SummaryParts = new List<string>();
        public long FirstTimeSeconds;
        public long LastTimeSeconds;
        // The taskId (s<seq>) of the undoable restore that went back to this checkpoint; null when none is undoable.
        public string UndoRestoreTaskId;

        public string Key => Checkpoint?.id ?? HistoryTabController.PreGroupKey;
        public string Id => Checkpoint?.id;
        public int StepCount => Steps.Count;
        public bool RestoredHere => UndoRestoreTaskId != null;
    }

    /// <summary>One step of a group, as the History tab lists it.</summary>
    internal sealed class HistoryStep
    {
        public string Id;
        public string Label;
        public HistoryVerb Verb;
        public string Target;
        public string Agent;
        public bool IsOtherAgent;
        public bool IsReverted;
        public long TimeSeconds;
    }
}

// Producer:Betsy
