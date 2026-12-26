using System;
using System.IO;
using UnityEngine;
using UnityEditor;
using UnitySkills.Internal;
using UnityEngine.UIElements;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

namespace UnitySkills
{
    /// <summary>
    /// Shared helpers for the permission/audit panels.
    /// Centralizes Localization fallback and "existing install" detection, keeping the EditorWindow implementations thin.
    /// </summary>
    internal static class PermissionUiHelpers
    {
        /// <summary>
        /// The "existing install" probe <c>SkillsModeManager</c> uses for its upgrade defaults, used here to decide
        /// whether to hide the first-run toast for existing users.
        /// </summary>
        public static bool IsExistingInstall() => SkillsModeManager.IsExistingInstallForDefaults();

        public static string FormatCountdown(DateTime expiresAtUtc)
        {
            var remaining = expiresAtUtc - DateTime.UtcNow;
            if (remaining.TotalSeconds <= 0) return "expired";
            if (remaining.TotalMinutes >= 1)
                return $"{(int)remaining.TotalMinutes}m{remaining.Seconds:00}s";
            return $"{(int)remaining.TotalSeconds}s";
        }

        public static string ShortToken(string token)
        {
            if (string.IsNullOrEmpty(token)) return "";
            return token.Length <= 6 ? token : token.Substring(0, 6);
        }
    }

    /// <summary>
    /// Audit log viewer -- a console-style list implemented with UI Toolkit / UXML.
    /// Toolbar (path + Reveal + Refresh) -> Filter (search + type dropdown + count) -> ListView (icon+time+badge+summary) -> Detail (raw JSON).
    /// Entry point: main window -> gear -> Settings Drawer -> Permissions group -> [View Audit Log].
    /// Not mounted as its own menu item, to avoid Window/UnitySkills submenu sprawl.
    /// </summary>
    public sealed class UnitySkillsAuditWindow : EditorWindow
    {
        private const string UxmlPath = "Packages/com.besty.unity-skills/Editor/UI/AuditLogWindow.uxml";
        private const string UssPath  = "Packages/com.besty.unity-skills/Editor/UI/AuditLogWindow.uss";
        // Single source of theme variables (--color-*): the main window's USS loads before this window's USS (same pattern as UnityCliWindow).
        private const string ThemeUssPath = "Packages/com.besty.unity-skills/Editor/UI/UnitySkillsWindow.uss";
        private const int MaxEntries = 500;

        // Type-filter dropdown options; "All" means no filtering. New event types get appended here after being added to AuditLog.
        // revoke / revoke_all are kept for compatibility with old logs.
        private static readonly string[] _typeOptions = new[]
        {
            "All",
            "call", "mode_restricted_hit", "mode_changed",
            "grant", "grant_executed", "approve", "deny",
            "allowlist_add", "allowlist_remove", "allowlist_clear", "allowlist_migrated",
            "audit_deleted", "audit_cleared",
            "dryrun_passed", "dryrun_policy_changed",
            "visual_evidence",
            "revoke", "revoke_all",
        };

        private TextField     _pathField;
        private TextField     _searchField;
        private DropdownField _typeFilter;
        private Label         _countLabel;
        private ListView      _list;
        private VisualElement _detailPane;
        private Label         _detailTitle;
        private VisualElement _visualStrip;
        private Label         _visualHint;
        private VisualElement _visualThumbs;
        private TextField     _detailJson;

        private string _logPath = "";
        private readonly List<AuditEntry> _all = new List<AuditEntry>();
        private List<AuditEntry> _filtered = new List<AuditEntry>();
        private readonly List<Texture2D> _previewTextures = new List<Texture2D>();

        public static void ShowWindow()
        {
            var w = GetWindow<UnitySkillsAuditWindow>(
                SkillsLocalization.Get("perm_audit_window_title"));
            w.minSize = new Vector2(720, 480);
            w.Focus();
        }

        // ----- Language follow: the whole tree rebuilds (including the window title) when the main panel switches language -----

        private void OnEnable() => SkillsLocalization.LanguageChanged += RebuildForLanguage;
        private void OnDisable()
        {
            SkillsLocalization.LanguageChanged -= RebuildForLanguage;
            DisposePreviewTextures();
        }
        private void OnDestroy() => DisposePreviewTextures();

        private void RebuildForLanguage()
        {
            DisposePreviewTextures();
            titleContent = new GUIContent(
                SkillsLocalization.Get("perm_audit_window_title"));
            rootVisualElement.Clear();
            rootVisualElement.styleSheets.Clear();
            CreateGUI();
        }

        private void CreateGUI()
        {
            var themeUss = AssetDatabase.LoadAssetAtPath<StyleSheet>(ThemeUssPath);
            if (themeUss != null) rootVisualElement.styleSheets.Add(themeUss);
            else Debug.LogWarning($"[UnitySkills] Failed to load theme USS: {ThemeUssPath}");

            var uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (uss != null) rootVisualElement.styleSheets.Add(uss);
            else Debug.LogWarning($"[UnitySkills] Failed to load Audit USS: {UssPath}");

            // Bundled CJK font — fixes the macOS shared-atlas glyph drop (see UISkillsFont).
            UISkillsFont.Apply(rootVisualElement);

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null)
            {
                Debug.LogError($"[UnitySkills] Failed to load Audit UXML: {UxmlPath}");
                return;
            }
            uxml.CloneTree(rootVisualElement);

            _pathField    = rootVisualElement.Q<TextField>("audit-path-field");
            _searchField  = rootVisualElement.Q<TextField>("audit-search");
            _typeFilter   = rootVisualElement.Q<DropdownField>("audit-type-filter");
            _countLabel   = rootVisualElement.Q<Label>("audit-count-label");
            _list         = rootVisualElement.Q<ListView>("audit-list");
            _detailPane   = rootVisualElement.Q<VisualElement>("audit-detail-pane");
            _detailTitle  = rootVisualElement.Q<Label>("audit-detail-title");
            _visualStrip  = rootVisualElement.Q<VisualElement>("audit-visual-strip");
            _visualHint   = rootVisualElement.Q<Label>("audit-visual-hint");
            _visualThumbs = rootVisualElement.Q<VisualElement>("audit-visual-thumbs");
            _detailJson   = rootVisualElement.Q<TextField>("audit-detail-json");

            var revealBtn  = rootVisualElement.Q<Button>("audit-reveal-btn");
            var refreshBtn = rootVisualElement.Q<Button>("audit-refresh-btn");
            var clearBtn   = rootVisualElement.Q<Button>("audit-clear-btn");
            var pathLabel  = rootVisualElement.Q<Label>("audit-path-label");

            if (pathLabel != null)
                pathLabel.text = SkillsLocalization.Get("perm_log_path_label");
            if (revealBtn != null)
            {
                revealBtn.text = SkillsLocalization.Get("perm_open_in_explorer");
                revealBtn.clicked += () =>
                {
                    if (!string.IsNullOrEmpty(_logPath))
                        EditorUtility.RevealInFinder(_logPath);
                };
            }
            if (refreshBtn != null)
            {
                refreshBtn.text = SkillsLocalization.Get("perm_refresh");
                refreshBtn.clicked += Reload;
            }
            if (clearBtn != null)
            {
                clearBtn.text = SkillsLocalization.Get("perm_audit_clear_all");
                clearBtn.tooltip = SkillsLocalization.Get("perm_audit_clear_all_tip");
                clearBtn.clicked += OnClearAllClicked;
            }

            if (_searchField != null)
            {
                _searchField.tooltip = SkillsLocalization.Get("perm_audit_search_tip");
                _searchField.RegisterValueChangedCallback(_ => ApplyFilter());
            }

            if (_typeFilter != null)
            {
                _typeFilter.choices = new List<string>(_typeOptions);
                _typeFilter.SetValueWithoutNotify(_typeOptions[0]);
                _typeFilter.RegisterValueChangedCallback(_ => ApplyFilter());
            }

            if (_detailTitle != null)
                _detailTitle.text = SkillsLocalization.Get("perm_audit_select_hint");
            if (_visualHint != null)
                _visualHint.text = SkillsLocalization.Get("perm_audit_visual_hint");
            _visualStrip?.SetVisible(false);

            if (_detailJson != null)
            {
                _detailJson.multiline = true;
                _detailJson.isReadOnly = true;
            }

            if (_list != null)
            {
                _list.fixedItemHeight = 22;
                _list.makeItem = MakeRow;
                _list.bindItem = BindRow;
                _list.selectionType = SelectionType.Single;
                // Unity 6 / 2022.2+ uses selectedIndicesChanged; the old API still works but is obsolete.
                _list.selectedIndicesChanged += _ => RefreshDetail();
            }

            Reload();
        }

        private void Reload()
        {
            try { _logPath = SkillsAuditLog.GetLogPath() ?? ""; }
            catch (Exception ex) { _logPath = $"<{ex.Message}>"; }
            if (_pathField != null) _pathField.SetValueWithoutNotify(_logPath);

            _all.Clear();
            try
            {
                var raw = SkillsAuditLog.ReadRecent(MaxEntries);
                if (raw != null)
                {
                    foreach (var item in raw)
                    {
                        var entry = ParseEntry(item as Newtonsoft.Json.Linq.JObject);
                        if (entry != null) _all.Add(entry);
                    }
                }
                // Newest on top
                _all.Reverse();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"AuditLog UI reload failed: {ex.Message}");
            }
            ApplyFilter();
        }

        private void ApplyFilter()
        {
            string q = (_searchField?.value ?? "").Trim();
            string type = _typeFilter?.value ?? "All";
            bool typeAll = string.Equals(type, "All", StringComparison.OrdinalIgnoreCase);

            if (string.IsNullOrEmpty(q) && typeAll)
            {
                _filtered = new List<AuditEntry>(_all);
            }
            else
            {
                var qLower = q.ToLowerInvariant();
                _filtered = _all.Where(e =>
                {
                    if (!typeAll && !string.Equals(e.Type, type, StringComparison.OrdinalIgnoreCase)) return false;
                    if (qLower.Length == 0) return true;
                    return ContainsIgnoreCase(e.Skill, qLower)
                        || ContainsIgnoreCase(e.GrantToken, qLower)
                        || ContainsIgnoreCase(e.Token, qLower)
                        || ContainsIgnoreCase(e.ArgsSummary, qLower)
                        || ContainsIgnoreCase(e.RawJson, qLower);
                }).ToList();
            }

            if (_list != null)
            {
                _list.itemsSource = _filtered;
                _list.Rebuild();
                _list.ClearSelection();
            }
            if (_countLabel != null)
            {
                _countLabel.text = string.Format(
                    SkillsLocalization.Get("perm_audit_count_fmt"),
                    _filtered.Count, _all.Count);
            }
            RefreshDetail();
        }

        private static bool ContainsIgnoreCase(string s, string qLower)
        {
            return !string.IsNullOrEmpty(s) && s.ToLowerInvariant().Contains(qLower);
        }

        private void RefreshDetail()
        {
            int idx = _list?.selectedIndex ?? -1;
            if (idx < 0 || idx >= _filtered.Count)
            {
                if (_detailTitle != null)
                    _detailTitle.text = SkillsLocalization.Get("perm_audit_select_hint");
                if (_detailJson != null) _detailJson.SetValueWithoutNotify("");
                RefreshVisualPreview(null);
                return;
            }
            var entry = _filtered[idx];
            if (_detailTitle != null)
                _detailTitle.text = $"[{entry.ShortTime}]  {entry.Type}";
            if (_detailJson != null)
                _detailJson.SetValueWithoutNotify(PrettifyJson(entry.RawJson));
            RefreshVisualPreview(entry);
        }

        private void DisposePreviewTextures()
        {
            for (int i = 0; i < _previewTextures.Count; i++)
            {
                if (_previewTextures[i] != null)
                    DestroyImmediate(_previewTextures[i]);
            }
            _previewTextures.Clear();
        }

        private void RefreshVisualPreview(AuditEntry entry)
        {
            DisposePreviewTextures();
            _visualThumbs?.Clear();

            if (_visualStrip == null || _visualThumbs == null || entry == null)
            {
                _visualStrip?.SetVisible(false);
                _detailPane?.RemoveFromClassList("audit-detail-pane--with-visual");
                return;
            }

            var paths = ExtractImagePaths(entry.RawJson);
            int shown = 0;
            for (int i = 0; i < paths.Count; i++)
            {
                string diskPath = ResolveDiskPath(paths[i]);
                if (string.IsNullOrEmpty(diskPath) || !File.Exists(diskPath))
                    continue;
                Texture2D tex = LoadPreviewTexture(diskPath);
                if (tex == null)
                    continue;
                _previewTextures.Add(tex);

                string capturedDiskPath = diskPath;
                var card = new Button(() => EditorUtility.RevealInFinder(capturedDiskPath));
                card.AddToClassList("audit-visual-card");
                card.tooltip = $"{paths[i]} ({tex.width}x{tex.height})";

                var thumb = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit };
                thumb.AddToClassList("audit-visual-thumb");
                card.Add(thumb);

                var caption = new Label(Path.GetFileName(diskPath));
                caption.AddToClassList("audit-visual-caption");
                card.Add(caption);

                _visualThumbs.Add(card);
                shown++;
            }

            bool hasVisual = shown > 0;
            _visualStrip.SetVisible(hasVisual);
            _detailPane?.EnableInClassList("audit-detail-pane--with-visual", hasVisual);
        }

        private static Texture2D LoadPreviewTexture(string diskPath)
        {
            try
            {
                var info = new FileInfo(diskPath);
                if (!info.Exists || info.Length == 0 || info.Length > 20 * 1024 * 1024)
                    return null;
                byte[] bytes = File.ReadAllBytes(diskPath);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.hideFlags = HideFlags.HideAndDontSave;
                if (!tex.LoadImage(bytes, markNonReadable: true))
                {
                    DestroyImmediate(tex);
                    return null;
                }
                return tex;
            }
            catch
            {
                return null;
            }
        }

        internal static string ResolveDiskPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                if (Path.IsPathRooted(path))
                    return Path.GetFullPath(path);
                string projectRoot = Path.GetDirectoryName(Application.dataPath);
                return string.IsNullOrEmpty(projectRoot)
                    ? Path.GetFullPath(path)
                    : Path.GetFullPath(Path.Combine(projectRoot, path));
            }
            catch
            {
                return null;
            }
        }

        internal static List<string> ExtractImagePaths(string rawJson)
        {
            var results = new List<string>();
            if (string.IsNullOrWhiteSpace(rawJson)) return results;
            try
            {
                var root = Newtonsoft.Json.Linq.JToken.Parse(rawJson);
                var seenResolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                CollectImagePaths(root, results, seenResolved);
            }
            catch { }
            return results;
        }

        private static void CollectImagePaths(Newtonsoft.Json.Linq.JToken token, List<string> results, HashSet<string> seenResolved)
        {
            if (token == null || results.Count >= 4) return;
            if (token.Type == Newtonsoft.Json.Linq.JTokenType.String)
            {
                string candidate = token.ToString();
                if (IsSupportedImagePath(candidate))
                {
                    string key = ResolveDiskPath(candidate) ?? candidate;
                    if (seenResolved.Add(key))
                        results.Add(candidate);
                }
                return;
            }
            if (token is Newtonsoft.Json.Linq.JObject obj)
            {
                foreach (var prop in obj.Properties())
                {
                    if (string.Equals(prop.Name, "image", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(prop.Name, "imageBase64", StringComparison.OrdinalIgnoreCase))
                        continue;
                    CollectImagePaths(prop.Value, results, seenResolved);
                    if (results.Count >= 4) return;
                }
            }
            else if (token is Newtonsoft.Json.Linq.JArray arr)
            {
                foreach (var item in arr)
                {
                    CollectImagePaths(item, results, seenResolved);
                    if (results.Count >= 4) return;
                }
            }
        }

        private static bool IsSupportedImagePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 512) return false;
            return value.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || value.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                || value.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
        }

        private static string PrettifyJson(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            try
            {
                var tok = Newtonsoft.Json.Linq.JToken.Parse(raw);
                return tok.ToString(Newtonsoft.Json.Formatting.Indented);
            }
            catch { return raw; }
        }

        // ===== ListView row rendering =====

        private VisualElement MakeRow()
        {
            var row = new VisualElement();
            row.AddToClassList("audit-row");

            var icon = new Label { name = "row-icon" };
            icon.AddToClassList("audit-row__icon");
            row.Add(icon);

            var time = new Label { name = "row-time" };
            time.AddToClassList("audit-row__time");
            row.Add(time);

            var badge = new Label { name = "row-badge" };
            badge.AddToClassList("audit-row__badge");
            row.Add(badge);

            var skill = new Label { name = "row-skill" };
            skill.AddToClassList("audit-row__skill");
            row.Add(skill);

            var suffix = new Label { name = "row-suffix" };
            suffix.AddToClassList("audit-row__suffix");
            row.Add(suffix);

            // Per-row delete button. ListView reuses row instances, so we register the
            // click handler ONCE here and resolve the current entry via the button's
            // userData (rebound on every BindRow). This avoids stacking duplicate
            // handlers on each rebind.
            var del = new Button { name = "row-delete", text = "X" };
            del.AddToClassList("audit-row__delete");
            del.tooltip = SkillsLocalization.Get("perm_audit_delete_row");
            del.clicked += () => OnDeleteRowClicked(del.userData as AuditEntry);
            row.Add(del);

            return row;
        }

        private void BindRow(VisualElement el, int index)
        {
            if (index < 0 || index >= _filtered.Count) return;
            var e = _filtered[index];

            var icon   = el.Q<Label>("row-icon");
            var time   = el.Q<Label>("row-time");
            var badge  = el.Q<Label>("row-badge");
            var skill  = el.Q<Label>("row-skill");
            var suffix = el.Q<Label>("row-suffix");
            var del    = el.Q<Button>("row-delete");

            if (icon != null   && icon.text   != e.Icon)    icon.text   = e.Icon;
            if (time != null   && time.text   != e.ShortTime) time.text = e.ShortTime;
            if (skill != null  && skill.text  != e.Summary) skill.text  = e.Summary;
            if (suffix != null && suffix.text != e.Suffix)  suffix.text = e.Suffix;
            if (badge != null)
            {
                if (badge.text != e.BadgeText) badge.text = e.BadgeText;
                ClearBadgeClass(badge);
                badge.AddToClassList(e.BadgeClass);
            }
            // Rebind the entry reference the row's delete handler reads via userData.
            if (del != null) del.userData = e;
        }

        private static void ClearBadgeClass(Label badge)
        {
            badge.RemoveFromClassList("badge-allow");
            badge.RemoveFromClassList("badge-restricted");
            badge.RemoveFromClassList("badge-forbidden");
            badge.RemoveFromClassList("badge-mode");
            badge.RemoveFromClassList("badge-grant");
            badge.RemoveFromClassList("badge-deny");
            badge.RemoveFromClassList("badge-revoke");
            badge.RemoveFromClassList("badge-visual");
            badge.RemoveFromClassList("badge-other");
        }

        // ===== Entry parsing =====

        /// <summary>A strongly-typed projection of each audit event; only the fields the UI displays are picked out, the raw JSON is still kept in RawJson.</summary>
        private sealed class AuditEntry
        {
            public string Ts;
            public string ShortTime;
            public string Type;
            public string Skill;
            public string Agent;
            public string Mode;
            public string SkillMode;
            public string Result;
            public string GrantToken;
            public string Token;
            public string Channel;
            public string Source;
            public string ArgsSummary;
            public string ImagePath;
            public string Policy;
            public string To;
            public int? TokenAgeSec;
            public int? Count;
            public string RawJson;

            public string Icon;
            public string BadgeText;
            public string BadgeClass;
            public string Summary;
            public string Suffix;
        }

        private static AuditEntry ParseEntry(Newtonsoft.Json.Linq.JObject obj)
        {
            if (obj == null) return null;
            var e = new AuditEntry
            {
                Ts          = obj["ts"]?.ToString(),
                Type        = obj["type"]?.ToString(),
                Skill       = obj["skill"]?.ToString(),
                Agent       = obj["agent"]?.ToString(),
                Mode        = obj["mode"]?.ToString(),
                SkillMode   = obj["skillMode"]?.ToString(),
                Result      = obj["result"]?.ToString(),
                GrantToken  = obj["grantToken"]?.ToString(),
                Token       = obj["token"]?.ToString(),
                Channel     = obj["channel"]?.ToString(),
                Source      = obj["source"]?.ToString(),
                ArgsSummary = obj["argsSummary"]?.ToString(),
                ImagePath   = obj["path"]?.ToString(),
                Policy      = obj["policy"]?.ToString(),
                To          = obj["to"]?.ToString(),
                TokenAgeSec = (int?)obj["tokenAgeSec"],
                Count       = (int?)obj["count"],
                RawJson     = obj.ToString(Newtonsoft.Json.Formatting.None),
            };
            e.ShortTime = FormatShortTime(e.Ts);
            ApplyTypeStyle(e);
            e.Summary = BuildSummary(e);
            e.Suffix  = BuildSuffix(e);
            return e;
        }

        private static string FormatShortTime(string isoTs)
        {
            if (string.IsNullOrEmpty(isoTs)) return "";
            if (DateTime.TryParse(isoTs, null,
                System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
            {
                return dt.ToLocalTime().ToString("HH:mm:ss");
            }
            // Fallback for a parse failure: the 8 characters after "T" in an ISO string are usually HH:mm:ss.
            return isoTs.Length >= 19 ? isoTs.Substring(11, 8) : isoTs;
        }

        private static void ApplyTypeStyle(AuditEntry e)
        {
            switch (e.Type)
            {
                case "call":
                    if (e.Result == "allowed")
                    { e.Icon = ">"; e.BadgeText = "CALL ALLOW";    e.BadgeClass = "badge-allow"; }
                    else if (e.Result == "restricted")
                    { e.Icon = "!"; e.BadgeText = "CALL RESTRICT"; e.BadgeClass = "badge-restricted"; }
                    else if (e.Result == "forbidden")
                    { e.Icon = "x"; e.BadgeText = "CALL FORBID";   e.BadgeClass = "badge-forbidden"; }
                    else if (e.Result == "dryRunRequired")
                    { e.Icon = "?"; e.BadgeText = "CALL DRYRUN";   e.BadgeClass = "badge-restricted"; }
                    else
                    { e.Icon = "*"; e.BadgeText = "CALL";          e.BadgeClass = "badge-other"; }
                    break;
                case "mode_restricted_hit": e.Icon = "!"; e.BadgeText = "RESTRICTED"; e.BadgeClass = "badge-restricted"; break;
                case "mode_changed":        e.Icon = "M"; e.BadgeText = "MODE";       e.BadgeClass = "badge-mode";       break;
                case "grant":               e.Icon = "+"; e.BadgeText = "GRANT";      e.BadgeClass = "badge-grant";      break;
                case "grant_executed":      e.Icon = ">"; e.BadgeText = "GRANT EXEC"; e.BadgeClass = "badge-grant";      break;
                case "approve":             e.Icon = "+"; e.BadgeText = "APPROVE";    e.BadgeClass = "badge-grant";      break;
                case "deny":                e.Icon = "x"; e.BadgeText = "DENY";       e.BadgeClass = "badge-deny";       break;
                case "allowlist_add":       e.Icon = "+"; e.BadgeText = "ALLOW +";    e.BadgeClass = "badge-allow";      break;
                case "allowlist_remove":    e.Icon = "-"; e.BadgeText = "ALLOW -";    e.BadgeClass = "badge-revoke";     break;
                case "allowlist_clear":     e.Icon = "C"; e.BadgeText = "ALLOW CLR";  e.BadgeClass = "badge-revoke";     break;
                case "allowlist_migrated":  e.Icon = "^"; e.BadgeText = "MIGRATED";   e.BadgeClass = "badge-mode";       break;
                case "audit_deleted":       e.Icon = "x"; e.BadgeText = "AUDIT DEL";  e.BadgeClass = "badge-revoke";     break;
                case "audit_cleared":       e.Icon = "X"; e.BadgeText = "AUDIT CLR";  e.BadgeClass = "badge-deny";       break;
                case "dryrun_passed":       e.Icon = ">"; e.BadgeText = "DRYRUN OK";  e.BadgeClass = "badge-allow";      break;
                case "dryrun_policy_changed": e.Icon = "M"; e.BadgeText = "DRYRUN POL"; e.BadgeClass = "badge-mode";     break;
                case "visual_evidence":     e.Icon = "V"; e.BadgeText = "VISUAL";     e.BadgeClass = "badge-visual";   break;
                case "revoke":              e.Icon = "<"; e.BadgeText = "REVOKE";     e.BadgeClass = "badge-revoke";     break;
                case "revoke_all":          e.Icon = "<<";e.BadgeText = "REVOKE ALL"; e.BadgeClass = "badge-revoke";     break;
                default:
                    e.Icon = "*";
                    e.BadgeText = e.Type?.ToUpperInvariant() ?? "?";
                    e.BadgeClass = "badge-other";
                    break;
            }
        }

        private static string BuildSummary(AuditEntry e)
        {
            switch (e.Type)
            {
                case "mode_changed": return $"-> {e.Mode ?? "?"}";
                case "dryrun_policy_changed": return $"-> {e.To ?? "?"}";
                case "revoke_all":   return $"{(e.Count?.ToString() ?? "?")} skills";
                default:             return string.IsNullOrEmpty(e.Skill) ? "" : e.Skill;
            }
        }

        private static string BuildSuffix(AuditEntry e)
        {
            var parts = new List<string>();
            if (e.Type == "call" && !string.IsNullOrEmpty(e.Mode))
                parts.Add($"{e.Mode}/{e.SkillMode ?? "?"}");
            if (e.Type == "call" && !string.IsNullOrEmpty(e.Policy))
                parts.Add($"dryRun:{e.Policy}");
            if (!string.IsNullOrEmpty(e.Agent))
                parts.Add(e.Agent);
            if (!string.IsNullOrEmpty(e.GrantToken))
                parts.Add($"#{ShortTokenLocal(e.GrantToken)}");
            if (!string.IsNullOrEmpty(e.Token))
                parts.Add($"#{ShortTokenLocal(e.Token)}");
            if (!string.IsNullOrEmpty(e.Channel))
                parts.Add(e.Channel);
            if (!string.IsNullOrEmpty(e.Source))
                parts.Add(e.Source);
            if (!string.IsNullOrEmpty(e.ImagePath))
                parts.Add(Path.GetFileName(e.ImagePath));
            if (e.TokenAgeSec.HasValue)
                parts.Add($"{e.TokenAgeSec}s");
            return string.Join(" · ", parts);
        }

        private static string ShortTokenLocal(string t)
        {
            if (string.IsNullOrEmpty(t)) return "";
            return t.Length <= 8 ? t : t.Substring(0, 8) + "…";
        }

        // ===== Delete actions =====

        private void OnDeleteRowClicked(AuditEntry entry)
        {
            if (entry == null) return;
            string ok = SkillsLocalization.Get("perm_audit_delete_ok");
            string cancel = SkillsLocalization.Get("perm_audit_delete_cancel");
            string title  = SkillsLocalization.Get("perm_audit_delete_row");
            string msg = string.Format(
                SkillsLocalization.Get("perm_audit_delete_row_confirm_fmt"),
                entry.ShortTime, entry.Type ?? "?", entry.Summary ?? "");
            if (!EditorUtility.DisplayDialog(title, msg, ok, cancel)) return;

            try
            {
                int removed = SkillsAuditLog.DeleteEntry(entry.Ts, entry.Type);
                if (removed <= 0)
                {
                    EditorUtility.DisplayDialog(title,
                        SkillsLocalization.Get("perm_audit_delete_not_found"),
                        SkillsLocalization.Get("dialog_ok"));
                }
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog(SkillsLocalization.Get("dialog_error"), ex.Message, SkillsLocalization.Get("dialog_ok"));
            }
            Reload();
        }

        private void OnClearAllClicked()
        {
            string title = SkillsLocalization.Get("perm_audit_clear_all");
            string msg = SkillsLocalization.Get("perm_audit_clear_all_confirm");
            if (!EditorUtility.DisplayDialog(title, msg,
                    SkillsLocalization.Get("perm_audit_clear_ok"),
                    SkillsLocalization.Get("perm_audit_delete_cancel")))
                return;

            try
            {
                SkillsAuditLog.ClearAll();
            }
            catch (Exception ex)
            {
                EditorUtility.DisplayDialog(SkillsLocalization.Get("dialog_error"), ex.Message, SkillsLocalization.Get("dialog_ok"));
            }
            Reload();
        }
    }
}

// Producer:Betsy
