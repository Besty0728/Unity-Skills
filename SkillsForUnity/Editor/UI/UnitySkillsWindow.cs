using System;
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
    /// Unity Editor Window — UnitySkills layout.
    /// Topbar (server status + URL + toggle + settings) — persistent.
    /// 6 tabs: Skills / AI Config / Unity CLI / History / Analytics / Evaluation.
    /// Footer: version + live stats pill + segmented language switch.
    /// Settings panel: slide-in drawer from the right.
    /// </summary>
    public class UnitySkillsWindow : EditorWindow
    {
        private const string UxmlPath = "Packages/com.besty.unity-skills/Editor/UI/UnitySkillsWindow.uxml";
        private const string UssPath  = "Packages/com.besty.unity-skills/Editor/UI/UnitySkillsWindow.uss";

        // One-time first-run toast flag.
        // Only shown for "fresh install + OperatingMode never set", to avoid disturbing existing/configured users.
        private const string PrefKeyFirstRunToast = "UnitySkills_FirstRunToastShown";

        [SerializeField] private int _selectedTab = 0;
        [SerializeField] private int _selectedTabLayoutVersion;
        private const int CurrentTabLayoutVersion = 1;

        // Main tab registry. Ordering is part of the serialized selection contract; add new tabs by
        // appending an entry and wiring its content/controller below rather than scattering indices.
        private enum MainTabId
        {
            Skills,
            AiConfig,
            UnityCli,
            History,
            Analytics,
            Evaluation,
        }

        private sealed class MainTabDefinition
        {
            public readonly MainTabId Id;
            public readonly string ButtonName;
            public readonly string WrapName;
            public readonly string ContentName;
            public readonly string UnderlineName;
            public readonly string LocalizationKey;

            public MainTabDefinition(MainTabId id, string buttonName, string wrapName, string contentName,
                string underlineName, string localizationKey)
            {
                Id = id;
                ButtonName = buttonName;
                WrapName = wrapName;
                ContentName = contentName;
                UnderlineName = underlineName;
                LocalizationKey = localizationKey;
            }
        }

        private static readonly MainTabDefinition[] MainTabs =
        {
            new MainTabDefinition(MainTabId.Skills, "tab-btn-skills", "tab-wrap-skills", "tab-content-skills", "tab-underline-skills", "tab_skills"),
            new MainTabDefinition(MainTabId.AiConfig, "tab-btn-ai-config", "tab-wrap-ai-config", "tab-content-ai-config", "tab-underline-ai-config", "tab_ai_config"),
            new MainTabDefinition(MainTabId.UnityCli, "tab-btn-unity-cli", "tab-wrap-unity-cli", "tab-content-unity-cli", "tab-underline-unity-cli", "tab_unity_cli"),
            new MainTabDefinition(MainTabId.History, "tab-btn-history", "tab-wrap-history", "tab-content-history", "tab-underline-history", "tab_history"),
            new MainTabDefinition(MainTabId.Analytics, "tab-btn-analytics", "tab-wrap-analytics", "tab-content-analytics", "tab-underline-analytics", "tab_analytics"),
            new MainTabDefinition(MainTabId.Evaluation, "tab-btn-evaluation", "tab-wrap-evaluation", "tab-content-evaluation", "tab-underline-evaluation", "tab_evaluation"),
        };

        private const float FixedTabWidth = 120f;

        // ----- Skill catalog (unchanged data contract — Controllers consume it) -----
        public class SkillInfo
        {
            public string Name;
            public string Description;
            public MethodInfo Method;
        }
        private Dictionary<string, List<SkillInfo>> _skillsByCategory;
        public Dictionary<string, List<SkillInfo>> SkillsByCategory => _skillsByCategory;

        // Coalesces surface-profile switches into one deferred catalog rebuild.
        private bool _catalogRebuildQueued;

        // ----- Sub-controllers -----
        private TopbarController         _topbar;
        private FooterController         _footer;
        private SettingsDrawerController _drawer;
        private PendingApprovalBannerController _pendingBanner;
        private VersionUpdateBannerController _versionUpdateBanner;
        private VisualElement            _narrowWarningBanner;
        private Label                    _narrowWarningText;
        private Button                   _narrowWarningClose;
        private bool                     _narrowWarningDismissed = false;
        private SkillsTabController      _skillsController;
        private AIConfigTabController    _configController;
        private UnityCliTabController    _cliController;
        private HistoryTabController     _historyController;
        private AnalyticsTabController   _analyticsController;
        private EvaluationTabController  _evaluationController;

        // ----- Tab strip -----
        private VisualElement[] _tabContents;
        private Button[]        _tabButtons;
        private VisualElement[] _tabUnderlines;
        private VisualElement[]  _tabWraps;
        private ScrollView       _tabBarScroll;
        private VisualElement    _tabBarContent;

        // ----- Live tick — routed through EditorUiScheduler to avoid mutating the
        // visual tree during repaint/generateVisualContent (issue #44); paused on disable
        // so a closed window can't keep queuing refreshes. -----
        private IVisualElementScheduledItem _liveUpdateItem;

        // Single flat entry: clicking "Window ▸ UnitySkills" opens the main panel directly.
        // CONSTRAINT: a "Window/UnitySkills" leaf cannot coexist with any
        // "Window/UnitySkills/..." submenu item — Unity swallows the leaf.
        // Secondary panels (such as Audit Log) are therefore reachable only via in-panel buttons and
        // shortcuts (ShortcutActions); never add another [MenuItem] under this prefix.
        [MenuItem("Window/UnitySkills", false, 1)]
        public static void ShowWindow()
        {
            var window = GetWindow<UnitySkillsWindow>(SkillsLocalization.Get("window_title"));
            window.minSize = new Vector2(450, 420);
        }

        private void OnEnable()
        {
            minSize = new Vector2(450, 420);
            RefreshSkillsList();
            // Links a mode/authorization change to the topbar/footer's next repaint, avoiding subscribing separately in every sub-controller.
            SkillsModeManager.OnChanged += Repaint;
            // A profile switch changes the visible skill set, so the catalog needs rebuilding
            // rather than repainting — see OnSurfaceProfileChanged.
            SkillsSurfaceProfile.OnChanged += OnSurfaceProfileChanged;
            TabVisibilitySettings.OnChanged += RefreshTabVisibility;
            MaybeShowFirstRunToast();
        }

        private void OnDisable()
        {
            SkillsModeManager.OnChanged -= Repaint;
            SkillsSurfaceProfile.OnChanged -= OnSurfaceProfileChanged;
            SkillsLocalization.LanguageChanged -= RefreshLocalization;
            TabVisibilitySettings.OnChanged -= RefreshTabVisibility;
            _liveUpdateItem?.Pause();
            _liveUpdateItem = null;
            _skillsController?.Dispose();
            _skillsController = null;
            _cliController?.Dispose();
            _cliController = null;
            _evaluationController?.Dispose();
            _evaluationController = null;
            _drawer?.Dispose();
            _drawer = null;
        }

        public void CreateGUI()
        {
            SkillsLocalization.LanguageChanged -= RefreshLocalization;
            SkillsLocalization.LanguageChanged += RefreshLocalization;

            // Load USS first so :root variables resolve when UXML clones
            var uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (uss != null) rootVisualElement.styleSheets.Add(uss);
            else Debug.LogWarning($"[UnitySkills] Failed to load USS: {UssPath}");

            // Bundled CJK font — fixes the macOS shared-atlas glyph drop (see UISkillsFont).
            UISkillsFont.Apply(rootVisualElement);

            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(UxmlPath);
            if (uxml == null)
            {
                Debug.LogError($"[UnitySkills] Failed to load UXML: {UxmlPath}");
                return;
            }
            uxml.CloneTree(rootVisualElement);

            CacheTabReferences();

            // --- Sub-controllers ---
            _topbar         = new TopbarController(rootVisualElement, this);
            _footer         = new FooterController(rootVisualElement, this);
            _drawer         = new SettingsDrawerController(rootVisualElement, this);
            _pendingBanner  = new PendingApprovalBannerController(rootVisualElement, this);
            _versionUpdateBanner = new VersionUpdateBannerController(rootVisualElement);

            _narrowWarningBanner = rootVisualElement.Q<VisualElement>("narrow-warning-banner");
            _narrowWarningText   = rootVisualElement.Q<Label>("narrow-warning-text");
            _narrowWarningClose  = rootVisualElement.Q<Button>("narrow-warning-close");
            if (_narrowWarningClose != null)
            {
                _narrowWarningClose.clicked += () =>
                {
                    _narrowWarningDismissed = true;
                    if (_narrowWarningBanner != null)
                        _narrowWarningBanner.SetVisible(false);
                };
            }
            rootVisualElement.RegisterCallback<GeometryChangedEvent>(OnRootGeometryChanged);

            _skillsController  = new SkillsTabController(GetTabContent(MainTabId.Skills), this);
            _configController  = new AIConfigTabController(GetTabContent(MainTabId.AiConfig), this);
            _cliController = new UnityCliTabController(GetTabContent(MainTabId.UnityCli), this);
            _historyController = new HistoryTabController(GetTabContent(MainTabId.History), this);
            _analyticsController = new AnalyticsTabController(GetTabContent(MainTabId.Analytics), this);
            _evaluationController = new EvaluationTabController(GetTabContent(MainTabId.Evaluation), this);

            // --- Tab clicks ---
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                int idx = i;
                if (_tabButtons[i] != null)
                    _tabButtons[i].clicked += () => SwitchTab(idx);
            }

            RefreshTabVisibility();
            SwitchTab(_selectedTab);
            RefreshLocalization();

            // Live update tick — 500ms (server stats, status). Routed through
            // EditorUiScheduler.RepeatSafe so the actual mutation happens on delayCall,
            // outside repaint/generateVisualContent (issue #44).
            _liveUpdateItem = EditorUiScheduler.RepeatSafe(rootVisualElement, 500, OnLiveDataUpdate);
        }

        private void OnRootGeometryChanged(GeometryChangedEvent evt)
        {
            float width = evt.newRect.width;
            if (width <= 0) return;

            if (width >= 360)
            {
                _narrowWarningDismissed = false;
                if (_narrowWarningBanner != null)
                    _narrowWarningBanner.SetVisible(false);
            }
            else if (!_narrowWarningDismissed)
            {
                if (_narrowWarningBanner != null)
                    _narrowWarningBanner.SetVisible(true);
            }
        }

        // ----- Tab scroll buttons -----
        private Button _tabScrollPrevBtn;
        private Button _tabScrollNextBtn;
        private VisualElement _tabScrollPrevIcon;
        private VisualElement _tabScrollNextIcon;

        private void CacheTabReferences()
        {
            _tabBarScroll = rootVisualElement.Q<ScrollView>("tab-bar-scroll");
            _tabBarContent = rootVisualElement.Q<VisualElement>("tab-bar-content");
            _tabScrollPrevBtn = rootVisualElement.Q<Button>("tab-scroll-prev-btn");
            _tabScrollNextBtn = rootVisualElement.Q<Button>("tab-scroll-next-btn");
            _tabScrollPrevIcon = rootVisualElement.Q<VisualElement>("tab-scroll-prev-icon");
            _tabScrollNextIcon = rootVisualElement.Q<VisualElement>("tab-scroll-next-icon");

            if (_tabScrollPrevIcon != null)
                _tabScrollPrevIcon.generateVisualContent += DrawLeftTriangle;
            if (_tabScrollNextIcon != null)
                _tabScrollNextIcon.generateVisualContent += DrawRightTriangle;

            if (_tabScrollPrevBtn != null)
                _tabScrollPrevBtn.clicked += () => ScrollTabBar(-FixedTabWidth);
            if (_tabScrollNextBtn != null)
                _tabScrollNextBtn.clicked += () => ScrollTabBar(FixedTabWidth);

            _tabButtons    = new Button[MainTabs.Length];
            _tabContents   = new VisualElement[MainTabs.Length];
            _tabUnderlines = new VisualElement[MainTabs.Length];
            _tabWraps      = new VisualElement[MainTabs.Length];
            for (int i = 0; i < MainTabs.Length; i++)
            {
                var tab = MainTabs[i];
                _tabButtons[i]    = rootVisualElement.Q<Button>(tab.ButtonName);
                _tabContents[i]   = rootVisualElement.Q<VisualElement>(tab.ContentName);
                _tabUnderlines[i] = rootVisualElement.Q<VisualElement>(tab.UnderlineName);
                _tabWraps[i]      = rootVisualElement.Q<VisualElement>(tab.WrapName);
            }

            if (_tabBarScroll != null)
            {
                _tabBarScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
                _tabBarScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
                _tabBarScroll.RegisterCallback<GeometryChangedEvent>(_ => RefreshTabLayout());
                _tabBarScroll.RegisterCallback<WheelEvent>(evt =>
                {
                    if (Mathf.Abs(evt.delta.y) > 0.01f || Mathf.Abs(evt.delta.x) > 0.01f)
                    {
                        float delta = Mathf.Abs(evt.delta.x) > 0.01f ? evt.delta.x : evt.delta.y;
                        ScrollTabBar(delta * 25f);
                        evt.StopPropagation();
                    }
                });
            }
            RefreshTabLayout();
        }

        private static void DrawLeftTriangle(MeshGenerationContext context)
        {
            var rect = context.visualElement.contentRect;
            if (rect.width <= 0f || rect.height <= 0f) return;
            var painter = context.painter2D;
            var enabled = context.visualElement.parent?.enabledSelf ?? true;
            painter.fillColor = enabled
                ? new Color(0.80f, 0.80f, 0.84f, 0.9f)
                : new Color(0.80f, 0.80f, 0.84f, 0.22f);
            painter.BeginPath();
            painter.MoveTo(new Vector2(rect.xMax - 1f, rect.yMin));
            painter.LineTo(new Vector2(rect.xMin + 1f, rect.center.y));
            painter.LineTo(new Vector2(rect.xMax - 1f, rect.yMax));
            painter.ClosePath();
            painter.Fill();
        }

        private static void DrawRightTriangle(MeshGenerationContext context)
        {
            var rect = context.visualElement.contentRect;
            if (rect.width <= 0f || rect.height <= 0f) return;
            var painter = context.painter2D;
            var enabled = context.visualElement.parent?.enabledSelf ?? true;
            painter.fillColor = enabled
                ? new Color(0.80f, 0.80f, 0.84f, 0.9f)
                : new Color(0.80f, 0.80f, 0.84f, 0.22f);
            painter.BeginPath();
            painter.MoveTo(new Vector2(rect.xMin + 1f, rect.yMin));
            painter.LineTo(new Vector2(rect.xMax - 1f, rect.center.y));
            painter.LineTo(new Vector2(rect.xMin + 1f, rect.yMax));
            painter.ClosePath();
            painter.Fill();
        }

        private void ScrollTabBar(float deltaX)
        {
            if (_tabBarScroll == null) return;
            var maxScroll = GetMaxTabScroll();
            var newX = Mathf.Clamp(_tabBarScroll.scrollOffset.x + deltaX, 0f, maxScroll);
            _tabBarScroll.scrollOffset = new Vector2(newX, 0f);
            UpdateTabScrollButtons();
        }

        private float GetMaxTabScroll()
        {
            if (_tabBarScroll == null) return 0f;
            int visibleCount = 0;
            for (int i = 0; i < MainTabs.Length; i++)
            {
                if (_tabWraps != null && i < _tabWraps.Length && _tabWraps[i] != null && _tabWraps[i].IsVisible())
                    visibleCount++;
            }
            if (visibleCount == 0) visibleCount = 1;
            var contentWidth = _tabBarContent != null ? _tabBarContent.layout.width : (FixedTabWidth * visibleCount);
            var viewportWidth = _tabBarScroll.contentViewport != null
                ? _tabBarScroll.contentViewport.layout.width
                : _tabBarScroll.layout.width;
            return Mathf.Max(0f, contentWidth - viewportWidth);
        }

        private void UpdateTabScrollButtons()
        {
            var maxScroll = GetMaxTabScroll();
            bool isScrollable = maxScroll > 2f;
            if (_tabScrollPrevBtn != null)
            {
                _tabScrollPrevBtn.SetVisible(isScrollable);
                _tabScrollPrevBtn.SetEnabled(_tabBarScroll != null && _tabBarScroll.scrollOffset.x > 1f);
                _tabScrollPrevIcon?.MarkDirtyRepaint();
            }
            if (_tabScrollNextBtn != null)
            {
                _tabScrollNextBtn.SetVisible(isScrollable);
                _tabScrollNextBtn.SetEnabled(_tabBarScroll != null && _tabBarScroll.scrollOffset.x < maxScroll - 1f);
                _tabScrollNextIcon?.MarkDirtyRepaint();
            }
        }

        private void SwitchTab(int index)
        {
            if (index < 0 || index >= _tabContents.Length) return;
            _selectedTab = index;

            for (int i = 0; i < _tabContents.Length; i++)
            {
                if (_tabContents[i] != null)
                    _tabContents[i].SetVisible(i == index);

                if (_tabButtons[i] != null)
                {
                    if (i == index) _tabButtons[i].AddToClassList("tab-active");
                    else            _tabButtons[i].RemoveFromClassList("tab-active");
                }

                if (_tabUnderlines[i] != null)
                {
                    if (i == index) _tabUnderlines[i].AddToClassList("active");
                    else            _tabUnderlines[i].RemoveFromClassList("active");
                }
            }

            if (_tabButtons[index] != null) _tabButtons[index].Blur();

            EnsureTabVisible(index);

            _skillsController?.OnTabVisibilityChanged(MainTabs[index].Id == MainTabId.Skills);
            // Analytics pulls aggregates on demand (30s cache in SkillTelemetryService),
            // so activating the tab is the natural refresh point — no live tick involved.
            if (MainTabs[index].Id == MainTabId.Analytics) _analyticsController?.OnTabSelected();
            // The Evaluation tab re-reads the runner's state files and consumes finished commands on activation.
            if (MainTabs[index].Id == MainTabId.Evaluation) _evaluationController?.OnTabSelected();
            // The timeline is rebuilt on activation; history changes while the tab is hidden only mark it dirty.
            if (MainTabs[index].Id == MainTabId.History) _historyController?.OnTabSelected();
        }

        private int GetTabIndex(MainTabId id)
        {
            for (int i = 0; i < MainTabs.Length; i++)
                if (MainTabs[i].Id == id) return i;
            return -1;
        }

        private VisualElement GetTabContent(MainTabId id)
        {
            var index = GetTabIndex(id);
            return index >= 0 && _tabContents != null && index < _tabContents.Length
                ? _tabContents[index]
                : null;
        }

        public void RefreshTabVisibility()
        {
            if (_tabWraps == null) return;
            int visibleCount = 0;
            int firstVisibleIndex = -1;
            bool currentTabVisible = false;

            for (int i = 0; i < MainTabs.Length; i++)
            {
                var tab = MainTabs[i];
                string key = tab.Id.ToString().ToLowerInvariant();
                bool isVisible = TabVisibilitySettings.IsTabVisible(key);
                if (_tabWraps[i] != null)
                    _tabWraps[i].SetVisible(isVisible);

                if (isVisible)
                {
                    visibleCount++;
                    if (firstVisibleIndex == -1) firstVisibleIndex = i;
                    if (i == _selectedTab) currentTabVisible = true;
                }
            }

            if (!currentTabVisible && firstVisibleIndex != -1)
            {
                SwitchTab(firstVisibleIndex);
            }
            else
            {
                RefreshTabLayout();
            }
        }

        private void RefreshTabLayout()
        {
            if (_tabBarScroll == null || _tabBarContent == null || _tabWraps == null || _tabWraps.Length == 0)
                return;

            var viewportWidth = _tabBarScroll.contentViewport != null
                ? _tabBarScroll.contentViewport.layout.width
                : _tabBarScroll.layout.width;
            if (viewportWidth <= 0f) return;

            int visibleCount = 0;
            for (int i = 0; i < MainTabs.Length; i++)
            {
                if (_tabWraps[i] != null && _tabWraps[i].IsVisible())
                    visibleCount++;
            }
            if (visibleCount == 0) visibleCount = 1;

            var equalWidth = viewportWidth >= FixedTabWidth * visibleCount;
            var tabWidth = equalWidth ? viewportWidth / visibleCount : FixedTabWidth;
            _tabBarContent.style.width = tabWidth * visibleCount;
            _tabBarContent.style.flexGrow = 0f;

            foreach (var wrap in _tabWraps)
            {
                if (wrap == null) continue;
                wrap.style.width = tabWidth;
                wrap.style.flexGrow = 0f;
                wrap.style.flexShrink = 0f;
            }
            UpdateTabScrollButtons();
        }

        private void EnsureTabVisible(int index)
        {
            if (_tabBarScroll == null || index < 0 || index >= _tabWraps.Length || _tabWraps[index] == null)
                return;

            var target = _tabWraps[index];
            _tabBarScroll.schedule.Execute(() =>
            {
                if (this && _tabBarScroll != null && target != null)
                {
                    _tabBarScroll.ScrollTo(target);
                    UpdateTabScrollButtons();
                }
            });
        }

        /// <summary>
        /// Called when user clicks a skill in Skills Tab. Stays within the
        /// Skills tab (master-detail) rather than a separate "Test" tab.
        /// Tab switch ensured here so external callers (legacy code paths) still work.
        /// </summary>
        public void SelectTestSkill(string skillName, string defaultParams)
        {
            SwitchTab(GetTabIndex(MainTabId.Skills));
            _skillsController?.SelectSkillByName(skillName, defaultParams);
        }

        public void OpenSettings()  => _drawer?.Open();
        public void CloseSettings() => _drawer?.Close();

        /// <summary>Opens the Settings drawer where permissions are configured.</summary>
        public void OpenPermissionsTab() => OpenSettings();

        /// <summary>Switches to the top-level Unity CLI tab.</summary>
        public void OpenUnityCliTab()
        {
            int index = GetTabIndex(MainTabId.UnityCli);
            if (index >= 0) SwitchTab(index);
        }

        // ----- Live tick — fanned out to controllers that care -----
        private void OnLiveDataUpdate()
        {
            _topbar?.UpdateLiveData();
            _footer?.UpdateLiveData();
            _versionUpdateBanner?.UpdateLiveData();
        }

        // ----- Language switch (called by FooterController) -----
        public void SetLanguage(SkillsLocalization.Language lang)
        {
            if (SkillsLocalization.Current == lang) return;
            SkillsLocalization.Current = lang;
        }

        public void RefreshLocalization()
        {
            UISkillsFont.Apply(rootVisualElement);

            // Main tabs
            for (int i = 0; i < MainTabs.Length; i++)
            {
                if (_tabButtons != null && i < _tabButtons.Length && _tabButtons[i] != null)
                    _tabButtons[i].text = SkillsLocalization.Get(MainTabs[i].LocalizationKey);
            }

            _topbar?.RefreshLocalization();
            _footer?.RefreshLocalization();
            _drawer?.RefreshLocalization();
            _pendingBanner?.RefreshLocalization();
            _versionUpdateBanner?.RefreshLocalization();
            if (_narrowWarningText != null)
                _narrowWarningText.text = SkillsLocalization.Get("narrow_screen_tip") ?? string.Empty;
            _skillsController?.RefreshLocalization();
            _configController?.RefreshLocalization();
            _cliController?.RefreshLocalization();
            _historyController?.RefreshLocalization();
            _analyticsController?.RefreshLocalization();
            _evaluationController?.RefreshLocalization();
        }

        // ===== Skill catalog (preserved API for controllers) =====

        public void RefreshSkillsList()
        {
            _skillsByCategory = new Dictionary<string, List<SkillInfo>>();

            // Must go through the router's PROFILE-FILTERED snapshot, not a raw TypeCache sweep.
            // The surface profile is the user's statement about which skills may be offered at all;
            // enumerating types directly ignores it, so under the guide profile the panel would
            // still list gameobject_create, let the user select it and press Run, and answer with a
            // SURFACE_EXCLUDED rejection whose wording is addressed to an AI agent. Same source and
            // same reasoning as AllowlistPickerWindow.
            SkillRouter.SkillInfo[] snapshot;
            try
            {
                snapshot = SkillRouter.GetAllSkillsSnapshot();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[UnitySkills] Skill snapshot failed; Skills tab left empty: {ex.Message}");
                return;
            }

            foreach (var skill in snapshot ?? Array.Empty<SkillRouter.SkillInfo>())
            {
                if (skill == null || string.IsNullOrEmpty(skill.Name) || skill.Method == null)
                    continue;

                // Group by the declared category rather than the declaring type's file name: the
                // two agree for most modules but not all (skills split across helper files landed
                // in their own bogus group), and the category is what the rest of the product uses.
                var category = skill.Category.ToString();
                if (!_skillsByCategory.TryGetValue(category, out var list))
                    _skillsByCategory[category] = list = new List<SkillInfo>();

                list.Add(new SkillInfo
                {
                    Name = skill.Name,
                    Description = skill.Description ?? "",
                    Method = skill.Method
                });
            }
        }

        /// <summary>
        /// The surface profile decides which skills exist at all, so a switch has to rebuild the
        /// catalog and the rows, not merely repaint. Deferred through EditorUiScheduler because
        /// OnChanged can arrive mid-layout and rebuilding the tree there throws (issue #44); the
        /// flag coalesces a burst of switches into a single rebuild.
        /// </summary>
        private void OnSurfaceProfileChanged()
        {
            if (_catalogRebuildQueued) return;
            _catalogRebuildQueued = true;

            // Routed through EditorUiScheduler.RepeatSafe rather than a bare delayCall: the
            // rebuild below mutates the visual tree, and a hand-written delayCall has none of
            // RepeatSafe's InvalidOperationException/MissingReferenceException guard for a
            // deferred callback that lands mid-render (issue #44). RepeatSafe's item is a
            // recurring schedule, so it is paused from inside its own first firing to keep this a
            // one-shot coalesced rebuild rather than a real repeating tick.
            IVisualElementScheduledItem rebuildItem = null;
            rebuildItem = EditorUiScheduler.RepeatSafe(rootVisualElement, 1, () =>
            {
                rebuildItem?.Pause();
                _catalogRebuildQueued = false;
                if (!this) return; // window closed while the rebuild was queued
                RefreshSkillsList();
                _skillsController?.RefreshCatalog();
                Repaint();
            });
        }

        public string BuildDefaultParams(MethodInfo method)
        {
            var ps = method.GetParameters();
            if (ps.Length == 0) return "{}";

            var parts = ps.Select(p =>
            {
                var defaultVal = p.HasDefaultValue ? p.DefaultValue : GetDefaultForType(p.ParameterType);
                var valStr = defaultVal == null ? "null" :
                    p.ParameterType == typeof(string) ? $"\"{defaultVal}\"" :
                    defaultVal.ToString().ToLower();
                return $"\"{p.Name}\": {valStr}";
            });

            return "{\n  " + string.Join(",\n  ", parts) + "\n}";
        }

        private object GetDefaultForType(System.Type t)
        {
            if (t == typeof(string)) return "";
            if (t == typeof(int) || t == typeof(float)) return 0;
            if (t == typeof(bool)) return false;
            return null;
        }

        // ===== first-run permission toast =====

        private void MaybeShowFirstRunToast()
        {
            if (EditorPrefs.HasKey(PrefKeyFirstRunToast)) return;
            // A mode has already been explicitly chosen (in this project, or machine-wide before 3.0) -> this isn't a
            // fresh install's first launch, no need to prompt.
            if (ProjectPrefs.HasKey("UnitySkills_OperatingMode")) return;
            if (PermissionUiHelpers.IsExistingInstall()) return;

            // Set the flag before showing the dialog: the dialog runs inside delayCall, and the user might close the window in the meantime; writing the pref immediately guarantees
            // this won't re-trigger "regardless of whether the dialog actually appeared."
            EditorPrefs.SetBool(PrefKeyFirstRunToast, true);

            EditorApplication.delayCall += () =>
            {
                string title = SkillsLocalization.Get("perm_first_run_toast_title");
                string msg = SkillsLocalization.Get("perm_first_run_toast_msg");
                string openBtn = SkillsLocalization.Get("perm_first_run_toast_open");
                string okBtn = SkillsLocalization.Get("perm_first_run_toast_dismiss");

                if (EditorUtility.DisplayDialog(title, msg, openBtn, okBtn))
                {
                    // The main window + Settings drawer is the single entry point for permission UI.
                    // delayCall lets CreateGUI finish first, so OpenSettings can obtain the drawer reference.
                    var window = GetWindow<UnitySkillsWindow>(SkillsLocalization.Get("window_title"));
                    window.minSize = new Vector2(420, 480);
                    EditorApplication.delayCall += () => window.OpenSettings();
                }
            };
        }
    }
}

// Producer:Betsy
