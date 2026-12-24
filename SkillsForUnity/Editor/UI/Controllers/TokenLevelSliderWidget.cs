using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnitySkills
{
    /// <summary>
    /// Encapsulates the Codex-faithful capsule Token consumption level slider widget, supporting
    /// deferred pointer drag, brake-prediction motion, angled energy sweep, 22-star low-discrepancy
    /// particle field, keyboard navigation, and advanced controls foldout.
    /// </summary>
    public sealed partial class TokenLevelSliderWidget : IDisposable
    {
        private static readonly SurfaceProfileKind[] SurfaceProfileOrder =
        {
            SurfaceProfileKind.Full,
            SurfaceProfileKind.Guide,
            SurfaceProfileKind.NoSceneAuthoring,
        };

        internal readonly struct CodexParticle
        {
            public readonly float Y;
            public readonly float Phase;
            public readonly float Duration;
            public readonly float JitterPhase;
            public readonly float Brightness;

            public CodexParticle(float y, float phase, float duration, float jitterPhase, float brightness)
            {
                Y = y;
                Phase = phase;
                Duration = duration;
                JitterPhase = jitterPhase;
                Brightness = brightness;
            }
        }

        internal struct CodexMotionState
        {
            public float X;
            public float V;
            public float A;
            public float Target;
        }

        internal const int TierCount = 4;
        internal const float CodexTrackHeight = 28f;
        internal const float CodexKnobSize = CodexTrackHeight;
        internal const float CodexKnobRadius = CodexKnobSize * 0.5f;
        internal const double CodexGoldenRatio = 0.6180339887498949;
        internal const int CodexMinHeightSlots = 3;
        internal const float CodexEnergyStart = 2f / 3f;
        internal const float CodexEnergyEnd = 1f;
        internal const int CodexStarCount = 22;
        internal const float CodexStarfieldDurationFixed = 2f;
        internal const float CodexStarfieldDurationSpread = 0.08f;
        internal const float CodexStarfieldMin = 0.5f;

        internal const float MotionK = 20f;
        internal const float MotionA = 120f;
        internal const float MotionSmallK = 40f;
        internal const float MotionAmax = 240f;
        internal const float MotionVmax = 6f;
        internal const float MotionEpsX = 0.0015f;
        internal const float MotionEpsV = 0.02f;

        internal const long AnimationIntervalMs = 1; // Every panel tick via EditorUiScheduler.AnimateVisual (no 150ms delayCall throttle or 20ms quantization)
        internal const int MaxVertexBudget = 2048;
        internal const int MaxIndexBudget = 6144;

        private const float DragThresholdPx = 3f;
        private const float HorizontalGlowPad = 10f;
        private const double IdleGraceSeconds = 4.0;
        private const long ResizeSettleDelayMs = 120;
        private const long ResizeQuietDelayMs = 300;
        private const float MaximumTrackSliceWidth = 12f;
        private const int MinimumMaximumTrackHorizontalSlices = 4;
        private const int MaximumMaximumTrackHorizontalSlices = 24;

        internal const int CapSegments = 20;
        internal const float CapsuleAaHalfWidth = 0.35f;
        private const int KnobSegments = 28;
        private const int StarSegments = 8;
        private const int TickSegments = 10;


        internal static readonly Color32 CodexCustomFill32 = TokenSliderCodexMath.CodexCustomFill32;
        internal static readonly Color32 CodexCustomTick32 = TokenSliderCodexMath.CodexCustomTick32;
        private static readonly Color CodexCustomFill = TokenSliderCodexMath.CodexCustomFill;

        private static readonly CodexParticle[] CodexParticles = CodexBuildParticles(CodexStarCount);
        internal static readonly Vector2[] CapTrig = TokenSliderCodexMath.BuildHalfArcTrig(CapSegments);
        private static readonly Vector2[] KnobTrig = TokenSliderCodexMath.BuildCircleTrig(KnobSegments);
        private static readonly Vector2[] StarTrig = TokenSliderCodexMath.BuildCircleTrig(StarSegments);
        private static readonly Vector2[] TickTrig = TokenSliderCodexMath.BuildCircleTrig(TickSegments);

        private readonly VisualElement _root;
        private readonly EditorWindow _ownerWindow;
        private readonly Label _tokenLevelLabel;
        private readonly Label _tokenLevelValue;
        private readonly SliderInt _tokenLevelSlider;
        private readonly VisualElement _tokenLevelTrack;
        private readonly Label _tokenLevelScaleMinimal;
        private readonly Label _tokenLevelScaleStandard;
        private readonly Label _tokenLevelScaleFull;
        private readonly Label _tokenLevelScaleMaximum;
        private readonly Label _tokenLevelHint;
        private readonly Foldout _tokenLevelAdvancedFoldout;
        private readonly Label _tokenLevelSurfaceProfileLabel;
        private readonly DropdownField _tokenLevelSurfaceProfile;
        private readonly Label _tokenLevelSurfaceProfileHint;
        private readonly Label _tokenLevelSummaryTruncateLabel;
        private readonly Toggle _tokenLevelSummaryTruncate;
        private readonly Label _tokenLevelSummaryTruncateHint;
        private readonly Label _tokenLevelSummaryPageSizeLabel;
        private readonly IntegerField _tokenLevelSummaryPageSize;
        private readonly Label _tokenLevelSummaryPageSizeHint;
        private readonly Label _tokenLevelSummaryPageSizeDisabledHint;
        private readonly VisualElement _tokenLevelMaximumEffect;

        private readonly Vertex[] _scratchVertices = new Vertex[MaxVertexBudget];
        private readonly ushort[] _scratchIndices = new ushort[MaxIndexBudget];
        private readonly float[] _fillStopUs = new float[12];
        private int _vertexCount;
        private int _indexCount;
        internal int LastSweepVertexStart { get; private set; }
        internal int LastSweepVertexCount { get; private set; }
        internal int LastStarfieldVertexStart { get; private set; }
        internal int LastStarfieldVertexCount { get; private set; }

        private CodexMotionState _motion;
        private bool _hasInitializedMotion;
        private bool _pointerActive;
        private int _activePointerId = -1;
        private bool _isDragging;
        private bool _isHovered;
        private bool _isTabVisible = true;
        private float _downLocalX;
        private int _snapTargetTier;
        private bool _tokenSettingsWriteInProgress;

        private string _lastBadgeText;
        private string _lastBadgeModifier;
        private bool _lastHasDynamicColor;
        private Color32 _lastDynamicColor;
        private int _lastActiveScaleTier = -2;

        private IVisualElementScheduledItem _animationItem;
        private IVisualElementScheduledItem _resizeSettleItem;
        private IVisualElementScheduledItem _resizeQuietItem;
        private float _animTime;
        private float _starFlowTime;
        private double _lastAnimTimestamp;
        private double _lastInteractionTime;
        private bool _isResizing;
        private bool _effectPausedForResize;
        private bool _badgeSyncQueued;
        private bool _disposed;

        public TokenLevelSliderWidget(VisualElement root, EditorWindow ownerWindow = null)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
            _ownerWindow = ownerWindow;

            _tokenLevelLabel = _root.Q<Label>("token-level-label");
            _tokenLevelValue = _root.Q<Label>("token-level-value");
            _tokenLevelSlider = _root.Q<SliderInt>("token-level-slider");
            _tokenLevelTrack = _root.Q<VisualElement>("token-level-track");
            _tokenLevelScaleMinimal = _root.Q<Label>("token-level-scale-minimal");
            _tokenLevelScaleStandard = _root.Q<Label>("token-level-scale-standard");
            _tokenLevelScaleFull = _root.Q<Label>("token-level-scale-full");
            _tokenLevelScaleMaximum = _root.Q<Label>("token-level-scale-maximum");
            _tokenLevelHint = _root.Q<Label>("token-level-hint");
            _tokenLevelAdvancedFoldout = _root.Q<Foldout>("token-level-advanced-foldout");
            _tokenLevelSurfaceProfileLabel = _root.Q<Label>("token-level-surface-profile-label");
            _tokenLevelSurfaceProfile = _root.Q<DropdownField>("token-level-surface-profile");
            _tokenLevelSurfaceProfileHint = _root.Q<Label>("token-level-surface-profile-hint");
            _tokenLevelSummaryTruncateLabel = _root.Q<Label>("token-level-summary-truncate-label");
            _tokenLevelSummaryTruncate = _root.Q<Toggle>("token-level-summary-truncate");
            _tokenLevelSummaryTruncateHint = _root.Q<Label>("token-level-summary-truncate-hint");
            _tokenLevelSummaryPageSizeLabel = _root.Q<Label>("token-level-summary-page-size-label");
            _tokenLevelSummaryPageSize = _root.Q<IntegerField>("token-level-summary-page-size");
            _tokenLevelSummaryPageSizeHint = _root.Q<Label>("token-level-summary-page-size-hint");
            _tokenLevelSummaryPageSizeDisabledHint = _root.Q<Label>("token-level-summary-page-size-disabled-hint");
            _tokenLevelMaximumEffect = _root.Q<VisualElement>("token-level-maximum-effect");

            _lastInteractionTime = EditorApplication.timeSinceStartup;

            BindEvents();
            RefreshTokenLevelLocalization();
            RefreshTokenLevelUi();

            SkillsTokenLevel.OnChanged += OnTokenLevelChanged;
            SkillsLocalization.LanguageChanged += RefreshTokenLevelLocalization;
            EditorApplication.focusChanged += OnEditorFocusChanged;
            _root.RegisterCallback<AttachToPanelEvent>(OnRootAttached);
            _root.RegisterCallback<DetachFromPanelEvent>(OnRootDetached);
        }

        public VisualElement Track => _tokenLevelTrack;

        private void BindEvents()
        {
            if (_tokenLevelTrack != null)
            {
                _tokenLevelTrack.RegisterCallback<PointerDownEvent>(OnTrackPointerDown);
                _tokenLevelTrack.RegisterCallback<PointerMoveEvent>(OnTrackPointerMove);
                _tokenLevelTrack.RegisterCallback<PointerUpEvent>(OnTrackPointerUp);
                _tokenLevelTrack.RegisterCallback<PointerCancelEvent>(OnTrackPointerCancel);
                _tokenLevelTrack.RegisterCallback<PointerCaptureOutEvent>(OnTrackPointerCaptureOut);
                _tokenLevelTrack.RegisterCallback<PointerEnterEvent>(OnTrackPointerEnter);
                _tokenLevelTrack.RegisterCallback<PointerLeaveEvent>(OnTrackPointerLeave);
                _tokenLevelTrack.RegisterCallback<KeyDownEvent>(OnTrackKeyDown);
                _tokenLevelTrack.RegisterCallback<FocusInEvent>(OnTrackFocusIn);
                _tokenLevelTrack.generateVisualContent += DrawTokenSlider;
                _tokenLevelTrack.RegisterCallback<GeometryChangedEvent>(OnTrackGeometryChanged);
            }

            if (_tokenLevelScaleMinimal != null)
            {
                _tokenLevelScaleMinimal.EnableInClassList("token-level-scale__label--minimal", true);
                _tokenLevelScaleMinimal.RegisterCallback<PointerDownEvent>(evt => OnScaleLabelPointerDown(evt, TokenLevel.Minimal));
            }
            if (_tokenLevelScaleStandard != null)
            {
                _tokenLevelScaleStandard.EnableInClassList("token-level-scale__label--standard", true);
                _tokenLevelScaleStandard.RegisterCallback<PointerDownEvent>(evt => OnScaleLabelPointerDown(evt, TokenLevel.Standard));
            }
            if (_tokenLevelScaleFull != null)
            {
                _tokenLevelScaleFull.EnableInClassList("token-level-scale__label--full", true);
                _tokenLevelScaleFull.RegisterCallback<PointerDownEvent>(evt => OnScaleLabelPointerDown(evt, TokenLevel.Full));
            }
            if (_tokenLevelScaleMaximum != null)
            {
                _tokenLevelScaleMaximum.EnableInClassList("token-level-scale__label--maximum", true);
                _tokenLevelScaleMaximum.RegisterCallback<PointerDownEvent>(evt => OnScaleLabelPointerDown(evt, TokenLevel.Maximum));
            }

            if (_tokenLevelSlider != null)
            {
                _tokenLevelSlider.lowValue = 0;
                _tokenLevelSlider.highValue = 3;
                _tokenLevelSlider.RegisterValueChangedCallback(evt =>
                {
                    var level = (TokenLevel)Mathf.Clamp(evt.newValue, 0, 3);
                    if (!SkillsTokenLevel.TryGetPreset(level, out _)) return;
                    ApplyTokenPreset(level);
                });
            }

            if (_tokenLevelSurfaceProfile != null)
            {
                _tokenLevelSurfaceProfile.RegisterValueChangedCallback(evt =>
                {
                    int index = _tokenLevelSurfaceProfile.choices.IndexOf(evt.newValue);
                    if (index < 0 || index >= SurfaceProfileOrder.Length) return;
                    var newProfile = SurfaceProfileOrder[index];
                    if (SkillsTokenLevel.SurfaceProfile != newProfile)
                        SkillsTokenLevel.SurfaceProfile = newProfile;
                    RefreshTokenLevelUi();
                });
            }

            if (_tokenLevelSummaryTruncate != null)
            {
                _tokenLevelSummaryTruncate.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue != SkillsTokenLevel.SummaryAutoTruncate)
                        SkillsTokenLevel.SummaryAutoTruncate = evt.newValue;
                    RefreshTokenLevelUi();
                });
            }

            if (_tokenLevelSummaryPageSize != null)
            {
                _tokenLevelSummaryPageSize.RegisterValueChangedCallback(evt =>
                {
                    int normalized = Math.Max(1, evt.newValue);
                    if (normalized != evt.newValue)
                        _tokenLevelSummaryPageSize.SetValueWithoutNotify(normalized);
                    if (normalized != SkillsTokenLevel.SummaryPageSize)
                        SkillsTokenLevel.SummaryPageSize = normalized;
                    RefreshTokenLevelUi();
                });
            }
        }

        public void RefreshTokenLevelLocalization()
        {
            if (_disposed) return;
            if (_tokenLevelLabel != null) _tokenLevelLabel.text = SkillsLocalization.Get("token_level");
            if (_tokenLevelScaleMinimal != null) _tokenLevelScaleMinimal.text = SkillsLocalization.Get("token_level_minimal");
            if (_tokenLevelScaleStandard != null) _tokenLevelScaleStandard.text = SkillsLocalization.Get("token_level_standard");
            if (_tokenLevelScaleFull != null) _tokenLevelScaleFull.text = SkillsLocalization.Get("token_level_full");
            if (_tokenLevelScaleMaximum != null) _tokenLevelScaleMaximum.text = SkillsLocalization.Get("token_level_maximum");
            if (_tokenLevelAdvancedFoldout != null) _tokenLevelAdvancedFoldout.text = SkillsLocalization.Get("token_level_advanced");
            if (_tokenLevelSurfaceProfileLabel != null) _tokenLevelSurfaceProfileLabel.text = SkillsLocalization.Get("token_level_surface_profile");
            ApplySurfaceProfileHint();
            if (_tokenLevelSummaryTruncateLabel != null) _tokenLevelSummaryTruncateLabel.text = SkillsLocalization.Get("token_level_summary_truncate");
            if (_tokenLevelSummaryTruncateHint != null) _tokenLevelSummaryTruncateHint.text = SkillsLocalization.Get("token_level_summary_truncate_hint");
            if (_tokenLevelSummaryPageSizeLabel != null) _tokenLevelSummaryPageSizeLabel.text = SkillsLocalization.Get("token_level_summary_page_size");
            if (_tokenLevelSummaryPageSizeHint != null) _tokenLevelSummaryPageSizeHint.text = SkillsLocalization.Get("token_level_summary_page_size_hint");
            if (_tokenLevelSummaryPageSizeDisabledHint != null) _tokenLevelSummaryPageSizeDisabledHint.text = SkillsLocalization.Get("token_level_maximum_page_size_hint");

            if (_tokenLevelSurfaceProfile != null)
            {
                var choices = new List<string>
                {
                    SkillsLocalization.Get("surface_profile_full"),
                    SkillsLocalization.Get("surface_profile_guide"),
                    SkillsLocalization.Get("surface_profile_no_scene_authoring")
                };
                _tokenLevelSurfaceProfile.choices = choices;
            }

            RefreshTokenLevelUi();
        }

        private void ApplySurfaceProfileHint()
        {
            if (_tokenLevelSurfaceProfileHint == null) return;
            switch (SkillsTokenLevel.SurfaceProfile)
            {
                case SurfaceProfileKind.Full:
                    _tokenLevelSurfaceProfileHint.text = SkillsLocalization.Get("surface_profile_full_hint");
                    break;
                case SurfaceProfileKind.Guide:
                    _tokenLevelSurfaceProfileHint.text = SkillsLocalization.Get("surface_profile_guide_hint");
                    break;
                case SurfaceProfileKind.NoSceneAuthoring:
                    _tokenLevelSurfaceProfileHint.text = SkillsLocalization.Get("surface_profile_no_scene_authoring_hint");
                    break;
                default:
                    _tokenLevelSurfaceProfileHint.text = SkillsLocalization.Get("surface_profile_tooltip");
                    break;
            }
        }

        public void RefreshTokenLevelUi()
        {
            if (_disposed) return;
            var level = SkillsTokenLevel.Current;
            int sliderValue = level == TokenLevel.Custom ? -1 : (int)level;

            if (_tokenLevelSlider != null && sliderValue >= 0)
                _tokenLevelSlider.SetValueWithoutNotify(sliderValue);

            int committedTier = level == TokenLevel.Custom ? 2 : Mathf.Clamp((int)level, 0, TierCount - 1);
            float targetPct = CodexPctFromIndex(committedTier, TierCount);

            if (!_hasInitializedMotion || _root.panel == null)
            {
                _motion.X = targetPct;
                _motion.Target = targetPct;
                _motion.V = 0f;
                _motion.A = 0f;
                _snapTargetTier = committedTier;
                _hasInitializedMotion = true;
            }
            else if (!_pointerActive)
            {
                _motion.Target = targetPct;
                _snapTargetTier = committedTier;
            }

            if (_tokenLevelHint != null)
            {
                _tokenLevelHint.text = level == TokenLevel.Custom
                    ? SkillsLocalization.Get("token_level_custom_hint")
                    : SkillsLocalization.Get("token_level_hint");
            }

            ApplySurfaceProfileHint();

            if (_tokenLevelSurfaceProfile != null)
            {
                int profileIndex = Array.IndexOf(SurfaceProfileOrder, SkillsTokenLevel.SurfaceProfile);
                if (profileIndex >= 0 && profileIndex < _tokenLevelSurfaceProfile.choices.Count)
                    _tokenLevelSurfaceProfile.SetValueWithoutNotify(_tokenLevelSurfaceProfile.choices[profileIndex]);
            }

            _tokenLevelSummaryTruncate?.SetValueWithoutNotify(SkillsTokenLevel.SummaryAutoTruncate);
            _tokenLevelSummaryPageSize?.SetValueWithoutNotify(SkillsTokenLevel.SummaryPageSize);

            bool maximum = level == TokenLevel.Maximum;
            _tokenLevelSummaryPageSize?.SetEnabled(!maximum);
            // .token-level-disabled-hint defaults to display:none; the --visible modifier
            // (already declared in UnitySkillsWindow.uss, previously unused) is the show state.
            _tokenLevelSummaryPageSizeDisabledHint?.EnableInClassList("token-level-disabled-hint--visible", maximum);

            UpdatePreviewVisuals();
            _tokenLevelTrack?.MarkDirtyRepaint();
            EnsureAnimationState();
        }

        internal void SetTabVisible(bool visible)
        {
            if (_disposed || _isTabVisible == visible) return;
            _isTabVisible = visible;
            if (visible)
            {
                MarkInteraction();
                _tokenLevelTrack?.MarkDirtyRepaint();
            }
            EnsureAnimationState();
        }

        private void UpdatePreviewVisuals()
        {
            bool isCustom = !_pointerActive && SkillsTokenLevel.Current == TokenLevel.Custom;
            int shownTier = _isDragging
                ? CodexIndexFromPct(_motion.X, TierCount)
                : (_pointerActive ? _snapTargetTier : (isCustom ? -1 : _snapTargetTier));

            TokenLevel shownLevel = isCustom ? TokenLevel.Custom : (TokenLevel)Mathf.Clamp(shownTier, 0, TierCount - 1);

            if (_tokenLevelValue != null)
            {
                string valueText;
                string badgeModifier;
                switch (shownLevel)
                {
                    case TokenLevel.Minimal:
                        valueText = SkillsLocalization.Get("token_level_minimal");
                        badgeModifier = "token-level-value--minimal";
                        break;
                    case TokenLevel.Standard:
                        valueText = SkillsLocalization.Get("token_level_standard");
                        badgeModifier = "token-level-value--standard";
                        break;
                    case TokenLevel.Full:
                        valueText = SkillsLocalization.Get("token_level_full");
                        badgeModifier = "token-level-value--full";
                        break;
                    case TokenLevel.Maximum:
                        valueText = SkillsLocalization.Get("token_level_maximum");
                        badgeModifier = "token-level-value--maximum";
                        break;
                    default:
                        valueText = SkillsLocalization.Get("token_level_custom");
                        badgeModifier = "token-level-value--custom";
                        break;
                }

                if (!string.Equals(_lastBadgeText, valueText, StringComparison.Ordinal))
                {
                    _lastBadgeText = valueText;
                    _tokenLevelValue.text = valueText;
                }

                if (!string.Equals(_lastBadgeModifier, badgeModifier, StringComparison.Ordinal))
                {
                    _lastBadgeModifier = badgeModifier;
                    _tokenLevelValue.EnableInClassList("token-level-value--minimal", badgeModifier == "token-level-value--minimal");
                    _tokenLevelValue.EnableInClassList("token-level-value--standard", badgeModifier == "token-level-value--standard");
                    _tokenLevelValue.EnableInClassList("token-level-value--full", badgeModifier == "token-level-value--full");
                    _tokenLevelValue.EnableInClassList("token-level-value--maximum", badgeModifier == "token-level-value--maximum");
                    _tokenLevelValue.EnableInClassList("token-level-value--custom", badgeModifier == "token-level-value--custom");
                }

                bool isDynamic = !isCustom && (_pointerActive || !CodexMotionSettled(_motion));
                if (isDynamic)
                {
                    Color32 dynamicCol = CodexValueColorFor(_motion.X, IsLightTheme());
                    if (!_lastHasDynamicColor ||
                        _lastDynamicColor.r != dynamicCol.r ||
                        _lastDynamicColor.g != dynamicCol.g ||
                        _lastDynamicColor.b != dynamicCol.b ||
                        _lastDynamicColor.a != dynamicCol.a)
                    {
                        _lastHasDynamicColor = true;
                        _lastDynamicColor = dynamicCol;
                        _tokenLevelValue.style.color = new StyleColor(dynamicCol);
                    }
                }
                else if (_lastHasDynamicColor)
                {
                    _lastHasDynamicColor = false;
                    _tokenLevelValue.style.color = StyleKeyword.Null;
                }
            }

            int activeScaleTier = isCustom ? -1 : shownTier;
            if (_lastActiveScaleTier != activeScaleTier)
            {
                _lastActiveScaleTier = activeScaleTier;
                _tokenLevelScaleMinimal?.EnableInClassList("token-level-scale__label--active", activeScaleTier == 0);
                _tokenLevelScaleStandard?.EnableInClassList("token-level-scale__label--active", activeScaleTier == 1);
                _tokenLevelScaleFull?.EnableInClassList("token-level-scale__label--active", activeScaleTier == 2);
                _tokenLevelScaleMaximum?.EnableInClassList("token-level-scale__label--active", activeScaleTier == 3);
            }
        }

        // ---------- Compatibility forwarders to pure TokenSliderCodexMath ----------

        internal static float CodexClamp01(float value) => TokenSliderCodexMath.Clamp01(value);
        internal static float CodexClampAbs(float value, float limit) => TokenSliderCodexMath.ClampAbs(value, limit);
        internal static int CodexIndexFromPct(float pct, int count) => TokenSliderCodexMath.IndexFromPct(pct, count);
        internal static float CodexPctFromIndex(int index, int count) => TokenSliderCodexMath.PctFromIndex(index, count);
        internal static float CodexStarHash01(int index, int salt) => TokenSliderCodexMath.StarHash01(index, salt);
        internal static Color32 CodexMixColor(Color32 from, Color32 to, float t) => TokenSliderCodexMath.MixColor(from, to, t);
        internal static float CodexEnergyFor(float pct) => TokenSliderCodexMath.EnergyFor(pct);
        internal static Color32 CodexFillColorFor(float pct) => TokenSliderCodexMath.FillColorFor(pct);
        internal static Color32 CodexValueColorFor(float pct, bool isLight = false) => TokenSliderCodexMath.ValueColorFor(pct, isLight);
        internal static float CodexSpeedFor(float pct) => TokenSliderCodexMath.SpeedFor(pct);
        internal static float CodexStarBrightnessFor(int index) => TokenSliderCodexMath.StarBrightnessFor(index);
        internal static float CodexStarDurationFor(int index) => TokenSliderCodexMath.StarDurationFor(index);
        internal static float CodexStarLayerOpacityFor(float pct) => TokenSliderCodexMath.StarLayerOpacityFor(pct);
        internal static float CodexStarProgressFor(float pct, int count) => TokenSliderCodexMath.StarProgressFor(pct, count);
        internal static float CodexParticleReveal(int index, float progress, int total = CodexStarCount) =>
            TokenSliderCodexMath.ParticleReveal(index, progress, total);
        internal static bool CodexMotionSettled(in CodexMotionState m) =>
            TokenSliderCodexMath.MotionSettled(m.X, m.V, m.Target);
        internal static void CodexMotionStep(ref CodexMotionState m, float dt) =>
            TokenSliderCodexMath.MotionStep(ref m.X, ref m.V, ref m.A, m.Target, dt);
        internal static int GetMaximumTrackHorizontalSliceCount(float straightWidth) =>
            TokenSliderCodexMath.GetMaximumTrackHorizontalSliceCount(straightWidth);

        internal static CodexParticle[] CodexBuildParticles(int count = CodexStarCount)
        {
            TokenSliderCodexMath.ComputeParticleLayout(
                count, out var ys, out var phases, out var durations, out var jitters, out var brightnesses);
            var particles = new CodexParticle[ys.Length];
            for (int i = 0; i < ys.Length; i++)
                particles[i] = new CodexParticle(ys[i], phases[i], durations[i], jitters[i], brightnesses[i]);
            return particles;
        }

        internal static float CodexStarDelayFor(int index, float duration, CodexParticle[] particles = null)
        {
            var source = particles ?? CodexParticles;
            float phase = (index >= 0 && index < source.Length) ? source[index].Phase : 0f;
            return TokenSliderCodexMath.StarDelayFor(index, duration, phase);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            SkillsTokenLevel.OnChanged -= OnTokenLevelChanged;
            SkillsLocalization.LanguageChanged -= RefreshTokenLevelLocalization;
            EditorApplication.focusChanged -= OnEditorFocusChanged;
            _root.UnregisterCallback<AttachToPanelEvent>(OnRootAttached);
            _root.UnregisterCallback<DetachFromPanelEvent>(OnRootDetached);
            if (_tokenLevelTrack != null)
            {
                _tokenLevelTrack.generateVisualContent -= DrawTokenSlider;
                _tokenLevelTrack.UnregisterCallback<GeometryChangedEvent>(OnTrackGeometryChanged);
            }
            _animationItem?.Pause();
            _resizeSettleItem?.Pause();
            _resizeQuietItem?.Pause();
            _animationItem = null;
            _resizeSettleItem = null;
            _resizeQuietItem = null;
            _effectPausedForResize = false;
            _badgeSyncQueued = false;
        }
    }
}

// Producer:Betsy
