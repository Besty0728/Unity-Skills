using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;

namespace UnitySkills
{
    /// <summary>
    /// Skills Tab - master-detail.
    /// Left:  search + refresh/validate + category foldouts + per-skill row + collapsible action rows
    ///        with independent Read/Write/HighRisk badges and whole-skill or action-level allowlist toggles.
    /// Right: selected skill/action detail + JSON param editor + execute/dryRun + result.
    /// </summary>
    public partial class SkillsTabController
    {
        private const string TabUxmlPath = "Packages/com.besty.unity-skills/Editor/UI/Tabs/SkillsTab.uxml";

        private enum ListItemKind { Category, Skill, Action }
        private enum RiskTier { Read, Write, HighRisk }

        private readonly VisualElement _root;
        private readonly UnitySkillsWindow _window;

        // Left pane
        private TextField     _searchField;
        private Button        _refreshBtn;
        private Button        _validateBtn;
        private Label         _countBar;
        private ListView      _skillsList;

        private sealed class SkillsListItem
        {
            public ListItemKind Kind;
            public string CategoryName;
            public int SkillCount;
            public UnitySkillsWindow.SkillInfo Skill;
            public SkillRouter.SkillInfo RouterSkill;
            public SkillActionInfo ActionInfo;
            public SkillActionInfo[] VisibleActions;
            public string FoldKey;
        }

        // Right pane
        private Label         _emptyLabel;
        private VisualElement _detailContent;
        private Label         _skillTitle;
        private VisualElement _skillMeta;
        private Label         _skillDesc;
        private Label         _paramsLabel;
        private TextField     _paramsField;
        private Button        _execBtn;
        private Button        _dryRunBtn;
        private Button        _clearBtn;
        private Label         _resultLabel;
        private TextField     _resultField;
        private TokenLevelSliderWidget _tokenLevelWidget;

        private string _selectedSkillName;
        private string _selectedActionName;
        private string _filterText = "";
        private bool _allowlistRefreshQueued;
        private IVisualElementScheduledItem _allowlistRefreshItem;

        public SkillsTabController(VisualElement root, UnitySkillsWindow window)
        {
            _root = root;
            _window = window;

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(TabUxmlPath);
            if (uxml == null)
            {
                SkillsLogger.LogError($"Failed to load SkillsTab UXML: {TabUxmlPath}");
                return;
            }
            uxml.CloneTree(_root);

            CacheUiReferences();
            _tokenLevelWidget = new TokenLevelSliderWidget(_root, _window);
            BindEvents();
            SkillsModeManager.OnChanged += OnAllowlistChanged;
            RebuildList();
            ShowEmpty();
        }

        private void CacheUiReferences()
        {
            _searchField  = _root.Q<TextField>("search-field");
            _refreshBtn   = _root.Q<Button>("refresh-btn");
            _validateBtn  = _root.Q<Button>("validate-btn");
            _countBar     = _root.Q<Label>("skills-count-bar");
            _skillsList   = _root.Q<ListView>("skills-list");

            if (_skillsList != null)
            {
                _skillsList.fixedItemHeight = 24f;
                _skillsList.virtualizationMethod = CollectionVirtualizationMethod.FixedHeight;
                _skillsList.selectionType = SelectionType.None;
                _skillsList.makeItem = MakeSkillsListItem;
                _skillsList.bindItem = BindSkillsListItem;
            }

            _emptyLabel    = _root.Q<Label>("detail-empty");
            _detailContent = _root.Q<VisualElement>("detail-content");
            _skillTitle    = _root.Q<Label>("skill-title");
            _skillMeta     = _root.Q<VisualElement>("skill-meta");
            _skillDesc     = _root.Q<Label>("skill-desc");
            _paramsLabel   = _root.Q<Label>("detail-params-label");
            _paramsField   = _root.Q<TextField>("detail-params-field");
            _execBtn       = _root.Q<Button>("detail-execute-btn");
            _dryRunBtn     = _root.Q<Button>("detail-dryrun-btn");
            _clearBtn      = _root.Q<Button>("detail-clear-btn");
            _resultLabel   = _root.Q<Label>("detail-result-label");
            _resultField   = _root.Q<TextField>("detail-result-field");

            VectorGlyphs.SetIcon(_refreshBtn, VectorGlyph.Refresh);
            VectorGlyphs.SetIcon(_validateBtn, VectorGlyph.Check);
        }

        private void BindEvents()
        {
            if (_refreshBtn != null)
                _refreshBtn.clicked += () =>
                {
                    _window.RefreshSkillsList();
                    SkillRouter.Refresh();
                    RebuildList();
                };

            if (_validateBtn != null) _validateBtn.clicked += ValidateSkills;

            if (_searchField != null)
                _searchField.RegisterValueChangedCallback(evt =>
                {
                    _filterText = (evt.newValue ?? "").Trim().ToLowerInvariant();
                    RebuildList();
                });

            if (_execBtn   != null) _execBtn.clicked   += () => Execute(dryRun: false);
            if (_dryRunBtn != null) _dryRunBtn.clicked += () => Execute(dryRun: true);
            if (_clearBtn  != null) _clearBtn.clicked  += () =>
            {
                if (_paramsField != null) _paramsField.value = "";
                if (_resultField != null) _resultField.value = "";
            };
        }

        private void OnAllowlistChanged()
        {
            if (_allowlistRefreshQueued || _root == null) return;
            _allowlistRefreshQueued = true;

            _allowlistRefreshItem?.Pause();
            _allowlistRefreshItem = EditorUiScheduler.RepeatSafe(_root, 1, () =>
            {
                _allowlistRefreshItem?.Pause();
                _allowlistRefreshItem = null;
                _allowlistRefreshQueued = false;
                _skillsList?.RefreshItems();
                if (!string.IsNullOrEmpty(_selectedSkillName))
                {
                    var skill = FindSkill(_selectedSkillName);
                    if (skill != null)
                        RelocalizeDetail(skill, ResolveSelectedAction(_selectedSkillName, _selectedActionName));
                }
            });
        }

        private void ValidateSkills()
        {
            var issues = SkillRouter.ValidateMetadata();
            if (issues.Count == 0)
            {
                SkillsLogger.Log(SkillsLocalization.Get("metadata_validation_passed"));
            }
            else
            {
                SkillsLogger.Log(string.Format(SkillsLocalization.Get("metadata_validation_found"), issues.Count));
                foreach (var msg in issues)
                {
                    if (msg.StartsWith("[ERROR]")) SkillsLogger.LogError(msg);
                    else                           SkillsLogger.LogWarning(msg);
                }
            }
        }

        private void RebuildList()
        {
            if (_skillsList == null) return;

            var dict = _window.SkillsByCategory;
            if (dict == null) return;

            if (!string.IsNullOrEmpty(_selectedSkillName))
            {
                var found = FindSkill(_selectedSkillName);
                if (found == null)
                {
                    _selectedSkillName = null;
                    _selectedActionName = null;
                    ShowEmpty();
                }
                else if (!string.IsNullOrEmpty(_selectedActionName) &&
                         ResolveSelectedAction(_selectedSkillName, _selectedActionName) == null)
                {
                    _selectedActionName = null;
                }
            }

            var items = new List<SkillsListItem>();
            int totalShown = 0;
            int categoriesShown = 0;
            bool hasFilter = !string.IsNullOrEmpty(_filterText);

            foreach (var kvp in dict.OrderBy(k => k.Key))
            {
                var matchedSkills = new List<(UnitySkillsWindow.SkillInfo Skill, SkillRouter.SkillInfo RouterSkill, SkillActionInfo[] VisibleActions, SkillActionInfo[] FilteredActions, bool DirectMatch)>();

                foreach (var skill in kvp.Value)
                {
                    SkillRouter.TryGetSkill(skill.Name, out var routerSkill);
                    var visibleActions = routerSkill != null && routerSkill.HasActions
                        ? (SkillsSurfaceProfile.VisibleActions(routerSkill) ?? Array.Empty<SkillActionInfo>())
                        : Array.Empty<SkillActionInfo>();

                    bool directMatch = MatchesSkillFilter(skill);
                    SkillActionInfo[] filteredActions;
                    if (!hasFilter || directMatch)
                        filteredActions = visibleActions;
                    else
                        filteredActions = visibleActions.Where(MatchesActionFilter).ToArray();

                    if (directMatch || filteredActions.Length > 0)
                        matchedSkills.Add((skill, routerSkill, visibleActions, filteredActions, directMatch));
                }

                if (matchedSkills.Count == 0) continue;

                categoriesShown++;
                totalShown += matchedSkills.Count;

                string foldKey = $"UnitySkills_Foldout_{kvp.Key}";
                items.Add(new SkillsListItem
                {
                    Kind = ListItemKind.Category,
                    CategoryName = kvp.Key,
                    SkillCount = matchedSkills.Count,
                    FoldKey = foldKey,
                });

                if (hasFilter || EditorPrefs.GetBool(foldKey, false))
                {
                    foreach (var entry in matchedSkills)
                    {
                        string skillFoldKey = $"UnitySkills_SkillFoldout_{entry.Skill.Name}";
                        bool hasActions = entry.VisibleActions.Length > 0;

                        items.Add(new SkillsListItem
                        {
                            Kind = ListItemKind.Skill,
                            Skill = entry.Skill,
                            RouterSkill = entry.RouterSkill,
                            VisibleActions = entry.VisibleActions,
                            FoldKey = skillFoldKey,
                        });

                        bool expandActions = hasActions && (
                            (hasFilter && !entry.DirectMatch) ||
                            EditorPrefs.GetBool(skillFoldKey, false));
                        if (expandActions)
                        {
                            foreach (var action in entry.FilteredActions)
                            {
                                items.Add(new SkillsListItem
                                {
                                    Kind = ListItemKind.Action,
                                    Skill = entry.Skill,
                                    RouterSkill = entry.RouterSkill,
                                    ActionInfo = action,
                                    VisibleActions = entry.VisibleActions,
                                });
                            }
                        }
                    }
                }
            }

            _skillsList.itemsSource = items;
            _skillsList.Rebuild();

            if (_countBar != null)
            {
                _countBar.text = string.Format(
                    SkillsLocalization.Get("skills_count_format"),
                    totalShown, categoriesShown);
            }
        }

        private bool MatchesSkillFilter(UnitySkillsWindow.SkillInfo skill)
        {
            if (string.IsNullOrEmpty(_filterText)) return true;
            if (!string.IsNullOrEmpty(skill.Name) &&
                skill.Name.ToLowerInvariant().Contains(_filterText)) return true;
            if (!string.IsNullOrEmpty(skill.Description) &&
                skill.Description.ToLowerInvariant().Contains(_filterText)) return true;
            var localized = SkillsLocalization.GetSkillDescription(skill.Name, skill.Description);
            if (!string.IsNullOrEmpty(localized) &&
                localized.ToLowerInvariant().Contains(_filterText)) return true;
            return false;
        }

        private bool MatchesActionFilter(SkillActionInfo action)
        {
            if (action == null) return false;
            if (string.IsNullOrEmpty(_filterText)) return true;
            if (!string.IsNullOrEmpty(action.Action) &&
                action.Action.ToLowerInvariant().Contains(_filterText)) return true;
            if (!string.IsNullOrEmpty(action.PermissionKey) &&
                action.PermissionKey.ToLowerInvariant().Contains(_filterText)) return true;
            if (!string.IsNullOrEmpty(action.Description) &&
                action.Description.ToLowerInvariant().Contains(_filterText)) return true;
            var localized = SkillsLocalization.GetActionDescription(action);
            if (!string.IsNullOrEmpty(localized) &&
                localized.ToLowerInvariant().Contains(_filterText)) return true;
            return false;
        }

        private VisualElement MakeSkillsListItem()
        {
            var item = new VisualElement();
            item.AddToClassList("skills-list-item");

            var header = new VisualElement { name = "skills-list-category" };
            header.AddToClassList("category-header");
            header.RegisterCallback<ClickEvent>(_ => ToggleCategory(header.userData as SkillsListItem));

            header.Add(VectorGlyphs.Disclosure(false, "category-chevron"));

            var nameLabel = new Label { name = "category-name" };
            nameLabel.AddToClassList("flex-grow");
            header.Add(nameLabel);

            var countLabel = new Label { name = "category-count" };
            countLabel.AddToClassList("cat-count");
            header.Add(countLabel);
            item.Add(header);

            var row = new VisualElement { name = "skills-list-skill" };
            row.AddToClassList("skill-row");
            row.RegisterCallback<ClickEvent>(_ =>
            {
                var listItem = row.userData as SkillsListItem;
                if (listItem == null || listItem.Skill == null) return;
                if (listItem.Kind == ListItemKind.Action && listItem.ActionInfo != null)
                    OnActionSelected(listItem.Skill, listItem.RouterSkill, listItem.ActionInfo);
                else
                    OnSkillSelected(listItem.Skill, listItem.RouterSkill);
            });

            var chevronBtn = new Button { name = "skill-chevron-btn" };
            chevronBtn.AddToClassList("skill-row__chevron-btn");
            chevronBtn.Add(VectorGlyphs.Disclosure(false, "skill-chevron"));
            chevronBtn.RegisterCallback<ClickEvent>(evt =>
            {
                evt.StopPropagation();
                ToggleSkillFoldout(row.userData as SkillsListItem);
            });
            row.Add(chevronBtn);

            var chevronSpacer = new VisualElement { name = "skill-chevron-spacer" };
            chevronSpacer.AddToClassList("skill-row__chevron-spacer");
            row.Add(chevronSpacer);

            var allowToggle = new Toggle { name = "skill-allow-toggle" };
            allowToggle.AddToClassList("skill-allow-toggle");
            allowToggle.RegisterCallback<ClickEvent>(evt => evt.StopPropagation());
            allowToggle.RegisterValueChangedCallback(evt =>
            {
                OnAllowlistToggleChanged(row.userData as SkillsListItem, allowToggle, evt.newValue);
            });
            row.Add(allowToggle);

            var skillName = new Label { name = "skill-name" };
            skillName.AddToClassList("skill-row__name");
            row.Add(skillName);

            var actionCount = new Label { name = "skill-action-count" };
            actionCount.AddToClassList("skill-row__count");
            row.Add(actionCount);

            var badge = new Label { name = "skill-risk-badge" };
            badge.AddToClassList("risk-badge");
            row.Add(badge);
            item.Add(row);

            return item;
        }

        private void BindSkillsListItem(VisualElement element, int index)
        {
            var items = _skillsList?.itemsSource as List<SkillsListItem>;
            if (items == null || index < 0 || index >= items.Count) return;

            var listItem = items[index];
            var header = element.Q<VisualElement>("skills-list-category");
            var row = element.Q<VisualElement>("skills-list-skill");
            if (header == null || row == null) return;

            bool isCategory = listItem.Kind == ListItemKind.Category;
            header.SetVisible(isCategory);
            row.SetVisible(!isCategory);

            if (isCategory)
            {
                header.userData = listItem;
                var chevron = header.Q("category-chevron");
                var nameLabel = header.Q<Label>("category-name");
                var countLabel = header.Q<Label>("category-count");
                bool expanded = !string.IsNullOrEmpty(_filterText) || EditorPrefs.GetBool(listItem.FoldKey, false);
                VectorGlyphs.SetOpen(chevron, expanded);
                if (nameLabel != null) nameLabel.text = listItem.CategoryName;
                if (countLabel != null) countLabel.text = listItem.SkillCount.ToString();
                return;
            }

            row.userData = listItem;
            var skill = listItem.Skill;
            var routerSkill = listItem.RouterSkill;
            var chevronBtn = row.Q<Button>("skill-chevron-btn");
            var chevronIcon = row.Q("skill-chevron");
            var chevronSpacer = row.Q<VisualElement>("skill-chevron-spacer");
            var allowToggle = row.Q<Toggle>("skill-allow-toggle");
            var skillName = row.Q<Label>("skill-name");
            var actionCount = row.Q<Label>("skill-action-count");
            var badge = row.Q<Label>("skill-risk-badge");

            bool isActionRow = listItem.Kind == ListItemKind.Action && listItem.ActionInfo != null;
            bool isMultiActionParent = !isActionRow && listItem.VisibleActions != null && listItem.VisibleActions.Length > 0;

            row.EnableInClassList("skill-row--action", isActionRow);
            chevronBtn?.SetVisible(isMultiActionParent);
            chevronSpacer?.SetVisible(!isMultiActionParent && !isActionRow);

            if (isMultiActionParent)
            {
                bool expanded = EditorPrefs.GetBool(listItem.FoldKey, false);
                VectorGlyphs.SetOpen(chevronIcon, expanded);
            }

            if (isActionRow)
            {
                var action = listItem.ActionInfo;
                if (skillName != null)
                {
                    skillName.text = action.Action;
                    skillName.tooltip = SkillsLocalization.GetActionDescription(action);
                }
                actionCount?.SetVisible(false);
                ApplyRiskBadge(badge, ClassifyActionRisk(action));

                if (allowToggle != null)
                {
                    bool wholeAllowed = SkillsModeManager.IsExactInAllowlist(skill.Name);
                    bool exactAllowed = SkillsModeManager.IsExactInAllowlist(action.PermissionKey);
                    allowToggle.SetValueWithoutNotify(wholeAllowed || exactAllowed);
                    allowToggle.SetEnabled(!wholeAllowed);
                    allowToggle.tooltip = wholeAllowed
                        ? string.Format(SkillsLocalization.Get("skills_allowlist_whole_skill_tip"), skill.Name)
                        : string.Format(SkillsLocalization.Get("skills_allowlist_toggle_tip"), action.PermissionKey);
                }

                bool selected = string.Equals(skill.Name, _selectedSkillName, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(action.Action, _selectedActionName, StringComparison.OrdinalIgnoreCase);
                row.EnableInClassList("selected", selected);
            }
            else
            {
                if (skillName != null)
                {
                    skillName.text = skill.Name;
                    skillName.tooltip = SkillsLocalization.GetSkillDescription(skill.Name, skill.Description);
                }
                if (actionCount != null)
                {
                    actionCount.SetVisible(isMultiActionParent);
                    if (isMultiActionParent)
                        actionCount.text = string.Format(
                            SkillsLocalization.Get("skills_actions_count_fmt"),
                            listItem.VisibleActions.Length);
                }

                RiskTier tier = isMultiActionParent
                    ? ClassifyMaxActionRisk(listItem.VisibleActions)
                    : ClassifySkillRisk(skill, routerSkill);
                ApplyRiskBadge(badge, tier);

                if (allowToggle != null)
                {
                    bool wholeAllowed = SkillsModeManager.IsExactInAllowlist(skill.Name);
                    allowToggle.SetValueWithoutNotify(wholeAllowed);
                    allowToggle.SetEnabled(true);
                    allowToggle.tooltip = string.Format(SkillsLocalization.Get("skills_allowlist_toggle_tip"), skill.Name);
                }

                bool selected = string.Equals(skill.Name, _selectedSkillName, StringComparison.OrdinalIgnoreCase) &&
                                string.IsNullOrEmpty(_selectedActionName);
                row.EnableInClassList("selected", selected);
            }
        }

        private void OnAllowlistToggleChanged(SkillsListItem item, Toggle toggle, bool newValue)
        {
            if (item == null || item.Skill == null) return;

            bool isActionRow = item.Kind == ListItemKind.Action && item.ActionInfo != null;
            string permissionKey = isActionRow ? item.ActionInfo.PermissionKey : item.Skill.Name;

            if (isActionRow && SkillsModeManager.IsExactInAllowlist(item.Skill.Name))
            {
                toggle.SetValueWithoutNotify(true);
                return;
            }

            if (newValue)
            {
                bool highRisk = isActionRow
                    ? SkillsModeManager.IsForbiddenInSemi(item.ActionInfo)
                    : (item.VisibleActions != null && item.VisibleActions.Length > 0
                        ? item.VisibleActions.Any(SkillsModeManager.IsForbiddenInSemi)
                        : (item.RouterSkill != null
                            ? SkillsModeManager.IsForbiddenInSemi(item.RouterSkill)
                            : IsHighRisk(item.Skill)));

                if (highRisk)
                {
                    string title = SkillsLocalization.Get("perm_picker_confirm_title");
                    string msg = string.Format(
                        SkillsLocalization.Get("perm_picker_confirm_msg"),
                        1, permissionKey, 1);
                    string ok = SkillsLocalization.Get("perm_picker_confirm_ok");
                    string cancel = SkillsLocalization.Get("perm_picker_confirm_cancel");
                    if (!EditorUtility.DisplayDialog(title, msg, ok, cancel))
                    {
                        toggle.SetValueWithoutNotify(false);
                        return;
                    }
                }

                if (isActionRow)
                    SkillsModeManager.AddToAllowlist(item.Skill.Name, item.ActionInfo.Action);
                else
                    SkillsModeManager.AddToAllowlist(item.Skill.Name);
            }
            else
            {
                if (isActionRow)
                    SkillsModeManager.RemoveFromAllowlist(item.Skill.Name, item.ActionInfo.Action);
                else
                    SkillsModeManager.RemoveFromAllowlist(item.Skill.Name);
            }
        }

        private void ToggleCategory(SkillsListItem category)
        {
            if (category == null || category.Kind != ListItemKind.Category) return;
            bool expanded = EditorPrefs.GetBool(category.FoldKey, false);
            EditorPrefs.SetBool(category.FoldKey, !expanded);
            RebuildList();
        }

        private void ToggleSkillFoldout(SkillsListItem item)
        {
            if (item == null || item.Kind != ListItemKind.Skill || string.IsNullOrEmpty(item.FoldKey)) return;
            bool expanded = EditorPrefs.GetBool(item.FoldKey, false);
            EditorPrefs.SetBool(item.FoldKey, !expanded);
            RebuildList();
        }
    }
}

// Producer:Betsy
