using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;

namespace UnitySkills
{
    public partial class SkillsTabController
    {
        private static void ApplyRiskBadge(Label badge, RiskTier tier)
        {
            if (badge == null) return;
            badge.RemoveFromClassList("risk-badge--read");
            badge.RemoveFromClassList("risk-badge--write");
            badge.RemoveFromClassList("risk-badge--high");

            switch (tier)
            {
                case RiskTier.Read:
                    badge.text = SkillsLocalization.Get("skills_risk_read");
                    badge.AddToClassList("risk-badge--read");
                    break;
                case RiskTier.HighRisk:
                    badge.text = SkillsLocalization.Get("skills_risk_high");
                    badge.AddToClassList("risk-badge--high");
                    break;
                default:
                    badge.text = SkillsLocalization.Get("skills_risk_write");
                    badge.AddToClassList("risk-badge--write");
                    break;
            }
            badge.SetVisible(true);
        }

        private static RiskTier ClassifySkillRisk(UnitySkillsWindow.SkillInfo skill, SkillRouter.SkillInfo routerSkill)
        {
            if (routerSkill != null)
            {
                if (SkillsModeManager.IsForbiddenInSemi(routerSkill)) return RiskTier.HighRisk;
                if (routerSkill.ReadOnly || (routerSkill.Mode == SkillMode.SemiAuto && !routerSkill.MutatesScene && !routerSkill.MutatesAssets
                    && (routerSkill.Operation & (SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete)) == 0))
                    return RiskTier.Read;
                return RiskTier.Write;
            }

            var attr = skill?.Method?.GetCustomAttribute<UnitySkillAttribute>();
            if (attr == null) return RiskTier.Write;
            if (string.Equals(attr.RiskLevel, "high", StringComparison.OrdinalIgnoreCase)
                || (attr.Operation & SkillOperation.Delete) != 0
                || attr.MayEnterPlayMode || attr.MayTriggerReload)
                return RiskTier.HighRisk;
            if (attr.ReadOnly || (attr.Mode == SkillMode.SemiAuto && !attr.MutatesScene && !attr.MutatesAssets
                && (attr.Operation & (SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete)) == 0))
                return RiskTier.Read;
            return RiskTier.Write;
        }

        private static RiskTier ClassifyActionRisk(SkillActionInfo action)
        {
            if (action == null) return RiskTier.Write;
            if (SkillsModeManager.IsForbiddenInSemi(action)) return RiskTier.HighRisk;
            if (action.ReadOnly || (action.Mode == SkillMode.SemiAuto && !action.MutatesScene && !action.MutatesAssets
                && (action.Operation & (SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete)) == 0))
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

        private bool IsHighRisk(UnitySkillsWindow.SkillInfo skill)
        {
            var attr = skill.Method?.GetCustomAttribute<UnitySkillAttribute>();
            if (attr == null) return false;
            if (string.Equals(attr.RiskLevel, "high", StringComparison.OrdinalIgnoreCase)) return true;
            if ((attr.Operation & SkillOperation.Delete) != 0) return true;
            if (attr.MayEnterPlayMode || attr.MayTriggerReload) return true;
            return false;
        }

        private void OnSkillSelected(UnitySkillsWindow.SkillInfo skill, SkillRouter.SkillInfo routerSkill)
        {
            if (skill == null) return;
            _selectedSkillName = skill.Name;
            _selectedActionName = null;
            _skillsList?.RefreshItems();

            string defaultParams = routerSkill != null && routerSkill.HasActions
                ? BuildDefaultActionParams(routerSkill, SkillsSurfaceProfile.VisibleActions(routerSkill)?.FirstOrDefault())
                : _window.BuildDefaultParams(skill.Method);
            PopulateDetail(skill, null, defaultParams);
        }

        private void OnActionSelected(UnitySkillsWindow.SkillInfo skill, SkillRouter.SkillInfo routerSkill, SkillActionInfo actionInfo)
        {
            if (skill == null || actionInfo == null) return;
            _selectedSkillName = skill.Name;
            _selectedActionName = actionInfo.Action;
            _skillsList?.RefreshItems();

            string defaultParams = BuildDefaultActionParams(routerSkill, actionInfo);
            PopulateDetail(skill, actionInfo, defaultParams);
        }

        /// <summary>
        /// Redraws the rows from the window's catalog after the catalog itself changed underneath
        /// us (such as a surface-profile switch). The window rebuilds its catalog first, then calls this.
        /// </summary>
        public void RefreshCatalog() => RebuildList();

        /// <summary>External API - called by main window for SelectTestSkill.</summary>
        public void SelectSkillByName(string skillName, string defaultParams)
        {
            var skill = FindSkill(skillName);
            if (skill == null) return;
            _selectedSkillName = skillName;
            _selectedActionName = null;
            RebuildList();
            PopulateDetail(skill, null, defaultParams);
        }

        private UnitySkillsWindow.SkillInfo FindSkill(string name)
        {
            var dict = _window.SkillsByCategory;
            if (dict == null) return null;
            foreach (var list in dict.Values)
            foreach (var s in list)
                if (s.Name == name) return s;
            return null;
        }

        private static SkillActionInfo ResolveSelectedAction(string skillName, string actionName)
        {
            if (string.IsNullOrEmpty(skillName) || string.IsNullOrEmpty(actionName)) return null;
            if (!SkillRouter.TryGetSkill(skillName, out var routerSkill) || !routerSkill.HasActions) return null;
            if (!routerSkill.TryGetAction(actionName, out var actionInfo)) return null;
            return SkillsSurfaceProfile.IsActionExcluded(routerSkill, actionInfo) ? null : actionInfo;
        }

        private string BuildDefaultActionParams(SkillRouter.SkillInfo routerSkill, SkillActionInfo actionInfo)
        {
            if (routerSkill == null || routerSkill.Method == null)
                return "{}";
            if (actionInfo == null)
                return _window.BuildDefaultParams(routerSkill.Method);

            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (routerSkill.SharedParams != null)
            {
                foreach (var p in routerSkill.SharedParams)
                    if (!string.IsNullOrEmpty(p)) allowed.Add(p);
            }
            if (actionInfo.Params != null)
            {
                foreach (var p in actionInfo.Params)
                    if (!string.IsNullOrEmpty(p)) allowed.Add(p);
            }
            if (actionInfo.RequiredParams != null)
            {
                foreach (var p in actionInfo.RequiredParams)
                    if (!string.IsNullOrEmpty(p)) allowed.Add(p);
            }
            if (actionInfo.SupportsBatchItems)
                allowed.Add("items");

            bool filterByAllowed = allowed.Count > 0;
            var parts = new List<string> { $"\"action\": \"{actionInfo.Action}\"" };
            foreach (var p in routerSkill.Parameters ?? routerSkill.Method.GetParameters())
            {
                if (string.Equals(p.Name, "action", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (filterByAllowed && !allowed.Contains(p.Name))
                    continue;

                var defaultVal = p.HasDefaultValue ? p.DefaultValue : GetDefaultForType(p.ParameterType);
                var valStr = defaultVal == null ? "null" :
                    p.ParameterType == typeof(string) ? $"\"{defaultVal}\"" :
                    defaultVal.ToString().ToLowerInvariant();
                parts.Add($"\"{p.Name}\": {valStr}");
            }

            return "{\n  " + string.Join(",\n  ", parts) + "\n}";
        }

        private static object GetDefaultForType(Type t)
        {
            if (t == typeof(string)) return "";
            if (t == typeof(int) || t == typeof(float)) return 0;
            if (t == typeof(bool)) return false;
            return null;
        }

        private void PopulateDetail(UnitySkillsWindow.SkillInfo skill, SkillActionInfo actionInfo, string defaultParams)
        {
            _emptyLabel.SetVisible(false);
            _detailContent.SetVisible(true);

            if (_skillTitle != null)
                _skillTitle.text = actionInfo != null ? actionInfo.PermissionKey : skill.Name;
            RelocalizeDetail(skill, actionInfo);

            if (_paramsField != null) _paramsField.value = defaultParams ?? "{}";
            if (_resultField != null) _resultField.value = "";
            ClearResultError();

            if (_dryRunBtn != null)
            {
                if (actionInfo != null)
                {
                    _dryRunBtn.SetEnabled(actionInfo.SupportsDryRun);
                }
                else
                {
                    var attr = skill.Method?.GetCustomAttribute<UnitySkillAttribute>();
                    _dryRunBtn.SetEnabled(attr == null || attr.SupportsDryRun);
                }
            }
        }

        /// <summary>
        /// Re-resolves the description and tags for the currently displayed skill or action.
        /// Split out of <see cref="PopulateDetail"/> so a language or allowlist change refreshes
        /// metadata without touching the params field or a result the user has not cleared yet.
        /// </summary>
        private void RelocalizeDetail(UnitySkillsWindow.SkillInfo skill, SkillActionInfo actionInfo)
        {
            string desc = actionInfo != null
                ? SkillsLocalization.GetActionDescription(actionInfo)
                : SkillsLocalization.GetSkillDescription(skill.Name, skill.Description);
            if (_skillDesc != null) _skillDesc.text = desc;

            if (_skillMeta != null)
            {
                _skillMeta.Clear();
                SkillRouter.TryGetSkill(skill.Name, out var routerSkill);
                var attr = skill.Method?.GetCustomAttribute<UnitySkillAttribute>();
                if (attr != null)
                {
                    var catTag = new Label(attr.Category.ToString());
                    catTag.AddToClassList("tag");
                    _skillMeta.Add(catTag);
                }

                RiskTier tier = actionInfo != null
                    ? ClassifyActionRisk(actionInfo)
                    : (routerSkill != null && routerSkill.HasActions
                        ? ClassifyMaxActionRisk(SkillsSurfaceProfile.VisibleActions(routerSkill))
                        : ClassifySkillRisk(skill, routerSkill));

                var riskTag = new Label();
                riskTag.AddToClassList("tag");
                switch (tier)
                {
                    case RiskTier.Read:
                        riskTag.text = SkillsLocalization.Get("skills_risk_read");
                        riskTag.AddToClassList("tag-read");
                        break;
                    case RiskTier.HighRisk:
                        riskTag.text = SkillsLocalization.Get("skills_risk_high");
                        riskTag.AddToClassList("tag-danger");
                        break;
                    default:
                        riskTag.text = SkillsLocalization.Get("skills_risk_write");
                        riskTag.AddToClassList("tag-write");
                        break;
                }
                _skillMeta.Add(riskTag);

                bool isAllowed = actionInfo != null
                    ? SkillsModeManager.IsInAllowlist(skill.Name, actionInfo.Action)
                    : SkillsModeManager.IsInAllowlist(skill.Name);
                if (isAllowed)
                {
                    var allowedTag = new Label(SkillsLocalization.Get("skills_allowlist_allowed"));
                    allowedTag.AddToClassList("tag");
                    allowedTag.AddToClassList("tag-allowed");
                    _skillMeta.Add(allowedTag);
                }
            }
        }

        private void ShowEmpty()
        {
            _emptyLabel.SetVisible(true);
            _detailContent.SetVisible(false);
        }

        private void Execute(bool dryRun)
        {
            if (string.IsNullOrEmpty(_selectedSkillName) || _paramsField == null) return;

            string json = _paramsField.value ?? "{}";

            if (dryRun)
            {
                json = InjectDryRun(json);
            }

            string result = SkillRouter.Execute(_selectedSkillName, json);
            if (_resultField != null) _resultField.value = result ?? "";

            ClearResultError();
            if (!string.IsNullOrEmpty(result) &&
                (result.Contains("\"ok\": false") || result.Contains("\"error\"")))
            {
                if (_resultField != null) _resultField.AddToClassList("error");
            }
        }

        private void ClearResultError()
        {
            if (_resultField != null) _resultField.RemoveFromClassList("error");
        }

        private static string InjectDryRun(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return "{ \"dryRun\": true }";
            var trimmed = json.TrimEnd();
            int idx = trimmed.LastIndexOf('}');
            if (idx < 0) return json;

            string body = trimmed.Substring(0, idx).TrimEnd();
            bool needsComma = body.Length > 0 && body[body.Length - 1] != '{';
            string sep = needsComma ? "," : "";
            return body + sep + "\n  \"dryRun\": true\n}";
        }

        public void RefreshLocalization()
        {
            if (_searchField != null)
            {
                _searchField.tooltip = SkillsLocalization.Get("skills_search_placeholder");
            }
            if (_refreshBtn != null)  _refreshBtn.tooltip  = SkillsLocalization.Get("refresh");
            if (_validateBtn != null) _validateBtn.tooltip = SkillsLocalization.Get("validate");
            if (_paramsLabel != null) _paramsLabel.text = SkillsLocalization.Get("skills_detail_params_label");
            if (_execBtn != null)     _execBtn.text     = SkillsLocalization.Get("skills_detail_execute");
            if (_dryRunBtn != null)   _dryRunBtn.text   = SkillsLocalization.Get("skills_detail_dryrun");
            if (_clearBtn != null)    _clearBtn.text    = SkillsLocalization.Get("skills_detail_clear");
            if (_resultLabel != null) _resultLabel.text = SkillsLocalization.Get("skills_detail_result_label");
            if (_emptyLabel != null)  _emptyLabel.text  = SkillsLocalization.Get("skills_detail_empty");
            _tokenLevelWidget?.RefreshTokenLevelLocalization();

            RebuildList();

            if (!string.IsNullOrEmpty(_selectedSkillName))
            {
                var skill = FindSkill(_selectedSkillName);
                if (skill != null)
                    RelocalizeDetail(skill, ResolveSelectedAction(_selectedSkillName, _selectedActionName));
            }
        }

        internal void OnTabVisibilityChanged(bool visible)
        {
            _tokenLevelWidget?.SetTabVisible(visible);
        }

        public void Dispose()
        {
            SkillsModeManager.OnChanged -= OnAllowlistChanged;
            _allowlistRefreshItem?.Pause();
            _allowlistRefreshItem = null;
            _allowlistRefreshQueued = false;
            _tokenLevelWidget?.Dispose();
            _tokenLevelWidget = null;
        }
    }
}

// Producer:Betsy
