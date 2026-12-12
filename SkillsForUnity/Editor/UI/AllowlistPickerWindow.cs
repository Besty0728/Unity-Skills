using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnitySkills
{
    /// <summary>
    /// Multi-select popup: bulk-add skills or skill:action entries to the allowlist.
    /// UXML template driven, i18n copy, UI Toolkit only.
    /// Supports search filtering, foldout grouping by Category, collapsible action rows
    /// for multi-action skills with per-action Read/Write/HighRisk badges, and single-action
    /// or whole-skill selection with merged high-risk confirmation.
    /// </summary>
    public class AllowlistPickerWindow : EditorWindow
    {
        private const string UxmlPath      = "Packages/com.besty.unity-skills/Editor/UI/AllowlistPickerWindow.uxml";
        private const string UssPath       = "Packages/com.besty.unity-skills/Editor/UI/AllowlistPickerWindow.uss";
        private const string ThemeUssPath  = "Packages/com.besty.unity-skills/Editor/UI/UnitySkillsWindow.uss";

        private enum RiskTier { Read, Write, HighRisk }

        private string _search = string.Empty;
        private readonly HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _expandedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Candidates grouped by category; computed in CreateGUI, refreshed locally on demand when search/selection changes.
        private List<IGrouping<string, SkillRouter.SkillInfo>> _grouped;

        private ToolbarSearchField _searchField;
        private ScrollView _scroll;
        private Label _summaryLabel;
        private Button _addBtn;
        private Button _cancelBtn;

        public static void Open()
        {
            var w = GetWindow<AllowlistPickerWindow>(true, SkillsLocalization.Get("perm_picker_title"), true);
            w.minSize = new Vector2(480, 540);
            w.Show();
            w.Focus();
        }

        private void OnEnable() => SkillsLocalization.LanguageChanged += RebuildForLanguage;
        private void OnDisable() => SkillsLocalization.LanguageChanged -= RebuildForLanguage;

        private void RebuildForLanguage()
        {
            titleContent = new GUIContent(SkillsLocalization.Get("perm_picker_title"));
            if (rootVisualElement.childCount == 0) return;
            rootVisualElement.Clear();
            rootVisualElement.styleSheets.Clear();
            CreateGUI();
        }

        private void CreateGUI()
        {
            // Load candidates first so _grouped is ready before initial render.
            LoadCandidates();

            // Load theme stylesheet first so :root / .unity-theme-light tokens, .is-hidden and .disclosure resolve.
            var themeUss = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemeUssPath);
            if (themeUss != null) rootVisualElement.styleSheets.Add(themeUss);

            var uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (uss != null) rootVisualElement.styleSheets.Add(uss);

            // Bundled CJK font for macOS shared-atlas glyph rendering (see UISkillsFont).
            UISkillsFont.Apply(rootVisualElement);

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null)
            {
                SkillsLogger.LogError($"Failed to load AllowlistPicker UXML: {UxmlPath}");
                return;
            }
            uxml.CloneTree(rootVisualElement);

            _searchField  = rootVisualElement.Q<ToolbarSearchField>("picker-search");
            _scroll       = rootVisualElement.Q<ScrollView>("picker-scroll");
            _summaryLabel = rootVisualElement.Q<Label>("picker-summary");
            _addBtn       = rootVisualElement.Q<Button>("picker-add-btn");
            _cancelBtn    = rootVisualElement.Q<Button>("picker-cancel-btn");

            if (_cancelBtn != null)
            {
                _cancelBtn.text = SkillsLocalization.Get("perm_picker_cancel");
                _cancelBtn.clicked += Close;
            }
            if (_addBtn != null)
            {
                _addBtn.clicked += OnConfirmAdd;
            }
            if (_searchField != null)
            {
                _searchField.value = _search;
                _searchField.RegisterValueChangedCallback(evt =>
                {
                    _search = evt.newValue ?? string.Empty;
                    RebuildList();
                });
            }

            BuildPresetBar();
            RebuildList();
            UpdateFooter();
        }

        // Clicking pre-checks the preset items; the user can still add more on top, then submits through OnConfirmAdd.
        private void BuildPresetBar()
        {
            var root = rootVisualElement.Q<VisualElement>("picker-root");
            var searchBar = rootVisualElement.Q<VisualElement>("picker-search-bar");
            if (root == null || searchBar == null) return;

            var bar = new VisualElement();
            bar.AddToClassList("picker-preset-bar");

            var btn = new Button(SelectCodingAssistPreset)
            {
                text = string.Format(
                    SkillsLocalization.Get("perm_picker_preset_coding"),
                    AllowlistPresets.CodingAssist.Length),
                tooltip = SkillsLocalization.Get("perm_picker_preset_tip")
            };
            btn.AddToClassList("picker-btn");
            bar.Add(btn);

            root.Insert(root.IndexOf(searchBar) + 1, bar);
        }

        // Pre-fill the selection set with the currently available skills/actions from the Coding Assist preset bundle.
        private void SelectCodingAssistPreset()
        {
            var candidateKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var skill in (_grouped ?? new List<IGrouping<string, SkillRouter.SkillInfo>>()).SelectMany(g => g))
            {
                candidateKeys.Add(skill.Name);
                if (skill.HasActions)
                {
                    foreach (var action in SkillsSurfaceProfile.VisibleActions(skill))
                    {
                        if (!SkillsModeManager.IsInAllowlist(skill.Name, action.Action))
                            candidateKeys.Add(action.PermissionKey);
                    }
                }
            }

            int already = 0, missing = 0;
            foreach (var key in AllowlistPresets.CodingAssist)
            {
                SplitPermissionKey(key, out var skillPart, out var actionPart);
                if (SkillsModeManager.IsInAllowlist(skillPart, actionPart))
                {
                    already++;
                    continue;
                }

                if (candidateKeys.Contains(key))
                {
                    if (!string.IsNullOrEmpty(actionPart))
                    {
                        if (!_selected.Contains(skillPart))
                            _selected.Add(key);
                        _expandedSkills.Add(skillPart);
                    }
                    else
                    {
                        _selected.Add(key);
                    }
                }
                else
                {
                    missing++;
                }
            }

            RebuildList();
            UpdateFooter();

            if ((already > 0 || missing > 0) && _summaryLabel != null)
            {
                var extra = new List<string>();
                if (already > 0)
                    extra.Add(string.Format(SkillsLocalization.Get("perm_picker_preset_already"), already));
                if (missing > 0)
                    extra.Add(string.Format(SkillsLocalization.Get("perm_picker_preset_missing"), missing));
                _summaryLabel.text += "  (" + string.Join(", ", extra) + ")";
            }
        }

        private void LoadCandidates()
        {
            SkillRouter.SkillInfo[] all = null;
            try { all = SkillRouter.GetAllSkillsSnapshot(); }
            catch (Exception ex) { SkillsLogger.LogWarning($"Picker snapshot failed: {ex.Message}"); }
            all = all ?? Array.Empty<SkillRouter.SkillInfo>();

            _grouped = all
                .Where(HasUnallowlistedCandidate)
                .GroupBy(s => s.Category.ToString())
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool HasUnallowlistedCandidate(SkillRouter.SkillInfo skill)
        {
            if (skill == null || string.IsNullOrEmpty(skill.Name))
                return false;

            if (!skill.HasActions)
                return !SkillsModeManager.IsInAllowlist(skill.Name);

            if (SkillsModeManager.IsExactInAllowlist(skill.Name))
                return false;

            var visibleActions = SkillsSurfaceProfile.VisibleActions(skill);
            return visibleActions != null && visibleActions.Any(a => !SkillsModeManager.IsInAllowlist(skill.Name, a.Action));
        }

        private void RebuildList()
        {
            if (_scroll == null) return;
            _scroll.Clear();

            if (_grouped == null || _grouped.Count == 0)
            {
                AppendEmptyLabel(SkillsLocalization.Get("perm_picker_all_in_allowlist"));
                return;
            }

            string q = _search?.Trim() ?? string.Empty;
            bool hasFilter = q.Length > 0;
            int totalShown = 0;

            foreach (var group in _grouped)
            {
                var visible = group
                    .Where(s => MatchesSearch(s, group.Key, q, hasFilter))
                    .ToList();
                if (visible.Count == 0) continue;
                totalShown += visible.Count;

                int selectedInGroup = CountSelectedInGroup(visible);
                string headerSuffix = selectedInGroup > 0
                    ? string.Format(SkillsLocalization.Get("perm_picker_selected_suffix"), selectedInGroup)
                    : string.Empty;
                var foldout = new Foldout
                {
                    text = $"{group.Key}  ({visible.Count}){headerSuffix}",
                    value = hasFilter || selectedInGroup > 0,
                };
                foldout.AddToClassList("picker-group");

                var groupOps = new VisualElement();
                groupOps.AddToClassList("picker-group-ops");
                var allBtn = new Button(() => ToggleGroup(visible, true))
                {
                    text = SkillsLocalization.Get("perm_picker_select_all")
                };
                allBtn.AddToClassList("picker-group-btn");
                var noneBtn = new Button(() => ToggleGroup(visible, false))
                {
                    text = SkillsLocalization.Get("perm_picker_clear_group")
                };
                noneBtn.AddToClassList("picker-group-btn");
                groupOps.Add(allBtn);
                groupOps.Add(noneBtn);
                foldout.Add(groupOps);

                foreach (var skill in visible.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
                {
                    foldout.Add(skill.HasActions
                        ? BuildMultiActionSkillBlock(skill, q, hasFilter)
                        : BuildSingleSkillRow(skill));
                }
                _scroll.Add(foldout);
            }

            if (totalShown == 0)
            {
                AppendEmptyLabel(string.Format(
                    SkillsLocalization.Get("perm_picker_no_match"), q));
            }
        }

        private static bool MatchesSearch(SkillRouter.SkillInfo skill, string categoryKey, string q, bool hasFilter)
        {
            if (!hasFilter) return true;
            if (skill.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (categoryKey.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(skill.Description) &&
                skill.Description.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var localized = SkillsLocalization.GetSkillDescription(skill.Name, skill.Description);
            if (!string.IsNullOrEmpty(localized) &&
                localized.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!skill.HasActions) return false;

            var actions = SkillsSurfaceProfile.VisibleActions(skill);
            return actions != null && actions.Any(a => ActionMatchesQuery(a, q));
        }

        private static bool ActionMatchesQuery(SkillActionInfo action, string q)
        {
            if (action == null || string.IsNullOrEmpty(q)) return true;
            if (!string.IsNullOrEmpty(action.Action) &&
                action.Action.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(action.PermissionKey) &&
                action.PermissionKey.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(action.Description) &&
                action.Description.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var localized = SkillsLocalization.GetActionDescription(action);
            if (!string.IsNullOrEmpty(localized) &&
                localized.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private int CountSelectedInGroup(List<SkillRouter.SkillInfo> skills)
        {
            int count = 0;
            foreach (var s in skills)
            {
                if (_selected.Contains(s.Name))
                {
                    count++;
                    continue;
                }
                if (s.HasActions)
                {
                    var actions = SkillsSurfaceProfile.VisibleActions(s);
                    if (actions != null)
                        count += actions.Count(a => _selected.Contains(a.PermissionKey));
                }
            }
            return count;
        }

        private void AppendEmptyLabel(string text)
        {
            var lbl = new Label(text);
            lbl.AddToClassList("picker-empty");
            _scroll.Add(lbl);
        }

        private VisualElement BuildSingleSkillRow(SkillRouter.SkillInfo skill)
        {
            var row = new VisualElement();
            row.AddToClassList("picker-row");

            var toggle = new Toggle { value = _selected.Contains(skill.Name) };
            toggle.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue) _selected.Add(skill.Name);
                else _selected.Remove(skill.Name);
                UpdateFooter();
            });
            row.Add(toggle);

            var nameLabel = new Label(skill.Name) { tooltip = SkillsLocalization.GetSkillDescription(skill.Name, skill.Description) };
            nameLabel.AddToClassList("picker-row-name");
            row.Add(nameLabel);

            row.Add(BuildRiskBadge(ClassifySkillRisk(skill)));
            return row;
        }

        private VisualElement BuildMultiActionSkillBlock(SkillRouter.SkillInfo skill, string q, bool hasFilter)
        {
            var block = new VisualElement();
            block.AddToClassList("picker-skill-block");

            var allVisibleActions = SkillsSurfaceProfile.VisibleActions(skill) ?? Array.Empty<SkillActionInfo>();
            bool skillNameOrCatMatches = !hasFilter
                || skill.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0
                || skill.Category.ToString().IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
            var shownActions = skillNameOrCatMatches
                ? allVisibleActions
                : allVisibleActions.Where(a => ActionMatchesQuery(a, q)).ToArray();

            bool hasSelectedChild = allVisibleActions.Any(a => _selected.Contains(a.PermissionKey));
            bool expanded = _expandedSkills.Contains(skill.Name) || (hasFilter && !skillNameOrCatMatches) || hasSelectedChild;

            var parentRow = new VisualElement();
            parentRow.AddToClassList("picker-row");
            parentRow.AddToClassList("picker-row--parent");

            var chevron = VectorGlyphs.Disclosure(expanded);
            var chevronBtn = new Button { tooltip = skill.Name };
            chevronBtn.AddToClassList("picker-chevron-btn");
            chevronBtn.Add(chevron);
            parentRow.Add(chevronBtn);

            bool wholeSelected = _selected.Contains(skill.Name);
            var childToggles = new List<(Toggle Toggle, SkillActionInfo Action, bool AlreadyAllowed)>();

            var wholeToggle = new Toggle
            {
                value = wholeSelected,
                tooltip = string.Format(SkillsLocalization.Get("perm_picker_whole_skill"), allVisibleActions.Length)
            };
            wholeToggle.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue)
                {
                    _selected.Add(skill.Name);
                    foreach (var a in allVisibleActions)
                        _selected.Remove(a.PermissionKey);
                }
                else
                {
                    _selected.Remove(skill.Name);
                }

                string coveredTip = string.Format(SkillsLocalization.Get("skills_allowlist_whole_skill_tip"), skill.Name);
                foreach (var item in childToggles)
                {
                    if (item.AlreadyAllowed) continue;
                    item.Toggle.SetValueWithoutNotify(evt.newValue);
                    item.Toggle.SetEnabled(!evt.newValue);
                    item.Toggle.tooltip = evt.newValue ? coveredTip : SkillsLocalization.GetActionDescription(item.Action);
                }
                UpdateFooter();
            });
            parentRow.Add(wholeToggle);

            var nameLabel = new Label(skill.Name) { tooltip = SkillsLocalization.GetSkillDescription(skill.Name, skill.Description) };
            nameLabel.AddToClassList("picker-row-name");
            nameLabel.AddToClassList("picker-row-name--clickable");
            parentRow.Add(nameLabel);

            var countLabel = new Label(string.Format(
                SkillsLocalization.Get("skills_actions_count_fmt"), allVisibleActions.Length));
            countLabel.AddToClassList("picker-row-sub");
            parentRow.Add(countLabel);

            parentRow.Add(BuildRiskBadge(ClassifyMaxActionRisk(allVisibleActions)));
            block.Add(parentRow);

            var actionsContainer = new VisualElement();
            actionsContainer.AddToClassList("picker-actions");
            actionsContainer.SetVisible(expanded);

            void ToggleExpand()
            {
                bool next = !actionsContainer.IsVisible();
                if (next) _expandedSkills.Add(skill.Name);
                else _expandedSkills.Remove(skill.Name);
                actionsContainer.SetVisible(next);
                VectorGlyphs.SetOpen(chevron, next);
            }

            chevronBtn.clicked += ToggleExpand;
            nameLabel.RegisterCallback<ClickEvent>(_ => ToggleExpand());

            string wholeTip = string.Format(SkillsLocalization.Get("skills_allowlist_whole_skill_tip"), skill.Name);
            foreach (var action in shownActions)
            {
                var actionRow = new VisualElement();
                actionRow.AddToClassList("picker-action-row");

                bool alreadyAllowed = SkillsModeManager.IsInAllowlist(skill.Name, action.Action);
                bool checkedState = alreadyAllowed || wholeSelected || _selected.Contains(action.PermissionKey);

                var actionToggle = new Toggle
                {
                    value = checkedState,
                    tooltip = wholeSelected ? wholeTip : SkillsLocalization.GetActionDescription(action)
                };
                actionToggle.SetEnabled(!alreadyAllowed && !wholeSelected);
                if (!alreadyAllowed)
                {
                    var captured = action;
                    actionToggle.RegisterValueChangedCallback(evt =>
                    {
                        if (_selected.Contains(skill.Name)) return;
                        if (evt.newValue) _selected.Add(captured.PermissionKey);
                        else _selected.Remove(captured.PermissionKey);
                        UpdateFooter();
                    });
                }
                childToggles.Add((actionToggle, action, alreadyAllowed));
                actionRow.Add(actionToggle);

                var actionName = new Label(action.Action) { tooltip = SkillsLocalization.GetActionDescription(action) };
                actionName.AddToClassList("picker-row-name");
                actionRow.Add(actionName);

                if (alreadyAllowed)
                {
                    var allowedTag = new Label(SkillsLocalization.Get("perm_picker_in_allowlist_tag"));
                    allowedTag.AddToClassList("picker-row-allowed");
                    actionRow.Add(allowedTag);
                }

                actionRow.Add(BuildRiskBadge(ClassifyActionRisk(action)));
                actionsContainer.Add(actionRow);
            }

            block.Add(actionsContainer);
            return block;
        }

        private static Label BuildRiskBadge(RiskTier tier)
        {
            string key;
            string modifierClass;
            switch (tier)
            {
                case RiskTier.HighRisk:
                    key = "skills_risk_high";
                    modifierClass = "picker-row-risk--high";
                    break;
                case RiskTier.Read:
                    key = "skills_risk_read";
                    modifierClass = "picker-row-risk--read";
                    break;
                default:
                    key = "skills_risk_write";
                    modifierClass = "picker-row-risk--write";
                    break;
            }

            var tag = new Label(SkillsLocalization.Get(key));
            tag.AddToClassList("picker-row-risk");
            tag.AddToClassList(modifierClass);
            return tag;
        }

        private void ToggleGroup(List<SkillRouter.SkillInfo> skills, bool select)
        {
            foreach (var s in skills)
            {
                if (select)
                {
                    _selected.Add(s.Name);
                    if (s.HasActions)
                    {
                        foreach (var a in s.ActionList)
                            _selected.Remove(a.PermissionKey);
                    }
                }
                else
                {
                    _selected.Remove(s.Name);
                    if (s.HasActions)
                    {
                        foreach (var a in s.ActionList)
                            _selected.Remove(a.PermissionKey);
                    }
                }
            }
            RebuildList();
            UpdateFooter();
        }

        private void UpdateFooter()
        {
            if (_summaryLabel == null || _addBtn == null) return;
            int n = _selected.Count;
            _summaryLabel.text = n == 0
                ? SkillsLocalization.Get("perm_picker_none_selected")
                : string.Format(SkillsLocalization.Get("perm_picker_n_selected"), n);
            _addBtn.text = n == 0
                ? SkillsLocalization.Get("perm_picker_add_selected")
                : string.Format(SkillsLocalization.Get("perm_picker_add_selected_n"), n);
            _addBtn.SetEnabled(n > 0);
        }

        private void OnConfirmAdd()
        {
            if (_selected.Count == 0) return;

            var lookup = (_grouped ?? new List<IGrouping<string, SkillRouter.SkillInfo>>())
                .SelectMany(g => g)
                .ToDictionary(s => s.Name, s => s, StringComparer.OrdinalIgnoreCase);

            var highRiskNames = _selected
                .Where(key => IsHighRiskKey(key, lookup))
                .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (highRiskNames.Count > 0)
            {
                string list = string.Join("\n  - ", highRiskNames);
                string title = SkillsLocalization.Get("perm_picker_confirm_title");
                string msg = string.Format(
                    SkillsLocalization.Get("perm_picker_confirm_msg"),
                    highRiskNames.Count, list, _selected.Count);
                string ok = SkillsLocalization.Get("perm_picker_confirm_ok");
                string cancel = SkillsLocalization.Get("perm_picker_confirm_cancel");
                if (!EditorUtility.DisplayDialog(title, msg, ok, cancel))
                    return;
            }

            foreach (var key in _selected)
                SkillsModeManager.AddToAllowlist(key);

            Close();
        }

        private static bool IsHighRiskKey(string permissionKey, Dictionary<string, SkillRouter.SkillInfo> lookup)
        {
            SplitPermissionKey(permissionKey, out var skillName, out var actionName);
            if (!lookup.TryGetValue(skillName, out var skill))
                return false;

            if (!string.IsNullOrEmpty(actionName))
                return skill.TryGetAction(actionName, out var actionInfo) && SkillsModeManager.IsForbiddenInSemi(actionInfo);

            if (skill.HasActions)
            {
                var visible = SkillsSurfaceProfile.VisibleActions(skill);
                return visible != null && visible.Any(SkillsModeManager.IsForbiddenInSemi);
            }

            return SkillsModeManager.IsForbiddenInSemi(skill);
        }

        private static RiskTier ClassifySkillRisk(SkillRouter.SkillInfo s)
        {
            if (s == null) return RiskTier.Write;
            if (SkillsModeManager.IsForbiddenInSemi(s)) return RiskTier.HighRisk;
            if (s.ReadOnly || (s.Mode == SkillMode.SemiAuto && !s.MutatesScene && !s.MutatesAssets
                && (s.Operation & (SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete)) == 0))
                return RiskTier.Read;
            return RiskTier.Write;
        }

        private static RiskTier ClassifyActionRisk(SkillActionInfo a)
        {
            if (a == null) return RiskTier.Write;
            if (SkillsModeManager.IsForbiddenInSemi(a)) return RiskTier.HighRisk;
            if (a.ReadOnly || (a.Mode == SkillMode.SemiAuto && !a.MutatesScene && !a.MutatesAssets
                && (a.Operation & (SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete)) == 0))
                return RiskTier.Read;
            return RiskTier.Write;
        }

        private static RiskTier ClassifyMaxActionRisk(SkillActionInfo[] actions)
        {
            if (actions == null || actions.Length == 0) return RiskTier.Write;
            var max = RiskTier.Read;
            foreach (var a in actions)
            {
                var tier = ClassifyActionRisk(a);
                if (tier > max) max = tier;
                if (max == RiskTier.HighRisk) break;
            }
            return max;
        }

        private static void SplitPermissionKey(string key, out string skillName, out string actionName)
        {
            skillName = key ?? string.Empty;
            actionName = null;
            int sep = skillName.IndexOf(':');
            if (sep > 0)
            {
                actionName = skillName.Substring(sep + 1);
                skillName = skillName.Substring(0, sep);
            }
        }
    }
}

// Producer:Betsy
