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
    public sealed class TokenLevelSliderWidget : IDisposable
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

        private const int CapSegments = 16;
        private const int KnobSegments = 28;
        private const int StarSegments = 8;
        private const int TickSegments = 10;

        // UnitySkills semantic palette (Minimal -> Standard -> Full) + Codex Violet Nebula at Maximum
        private static readonly Color32 MinimalColor32 = new Color32(16, 185, 129, 255);      // #10B981
        private static readonly Color32 StandardColor32 = new Color32(56, 189, 248, 255);     // #38BDF8
        private static readonly Color32 FullColor32 = new Color32(251, 146, 60, 255);         // #FB923C
        private static readonly Color32 CodexViolet32 = new Color32(147, 51, 234, 255);       // #9333EA
        private static readonly Color32 CodexMaxBadgeDark32 = new Color32(168, 85, 247, 255); // #A855F7
        private static readonly Color32 CodexMaxBadgeLight32 = new Color32(124, 58, 237, 255);// #7C3AED
        internal static readonly Color32 CodexCustomFill32 = new Color32(2, 133, 255, 255);   // #0285FF
        internal static readonly Color32 CodexCustomTick32 = new Color32(101, 169, 255, 255); // #65A9FF
        private static readonly Color32 MinimalLight32 = new Color32(5, 150, 105, 255);       // #059669
        private static readonly Color32 StandardLight32 = new Color32(2, 132, 199, 255);      // #0284C7
        private static readonly Color32 FullLight32 = new Color32(234, 88, 12, 255);          // #EA580C

        private static readonly Color MinimalColor = MinimalColor32;
        private static readonly Color StandardColor = StandardColor32;
        private static readonly Color FullColor = FullColor32;
        private static readonly Color CodexViolet = CodexViolet32;
        private static readonly Color CodexCustomFill = CodexCustomFill32;

        // 4-stop energy overlay gradient: #3b1178 (0%), #6d28d9 (30%), #9333ea (62%), #c084fc (100%)
        private static readonly Color EnergyStop0 = new Color32(59, 17, 120, 255);
        private static readonly Color EnergyStop1 = new Color32(109, 40, 217, 255);
        private static readonly Color EnergyStop2 = new Color32(147, 51, 234, 255);
        private static readonly Color EnergyStop3 = new Color32(192, 132, 252, 255);

        private static readonly CodexParticle[] CodexParticles = CodexBuildParticles(CodexStarCount);
        private static readonly Vector2[] CapTrig = BuildHalfArcTrig(CapSegments);
        private static readonly Vector2[] KnobTrig = BuildCircleTrig(KnobSegments);
        private static readonly Vector2[] StarTrig = BuildCircleTrig(StarSegments);
        private static readonly Vector2[] TickTrig = BuildCircleTrig(TickSegments);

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

        private void OnScaleLabelPointerDown(PointerDownEvent evt, TokenLevel level)
        {
            if (evt.button != 0) return;
            evt.StopPropagation();
            MarkInteraction();
            int idx = Mathf.Clamp((int)level, 0, TierCount - 1);
            SetTarget(CodexPctFromIndex(idx, TierCount), idx, commit: true);
        }

        private void OnTrackPointerEnter(PointerEnterEvent _)
        {
            _isHovered = true;
            MarkInteraction();
            _tokenLevelTrack?.MarkDirtyRepaint();
            EnsureAnimationState();
        }

        private void OnTrackPointerLeave(PointerLeaveEvent _)
        {
            _isHovered = false;
            _tokenLevelTrack?.MarkDirtyRepaint();
            EnsureAnimationState();
        }

        private void OnTrackFocusIn(FocusInEvent _)
        {
            MarkInteraction();
            EnsureAnimationState();
        }

        private void OnTrackPointerDown(PointerDownEvent evt)
        {
            if (evt.button != 0 || _tokenLevelTrack == null) return;
            evt.StopPropagation();
            MarkInteraction();

            _pointerActive = true;
            _activePointerId = evt.pointerId;
            _isDragging = false;
            _downLocalX = _tokenLevelTrack.WorldToLocal(evt.position).x;
            _tokenLevelTrack.CapturePointer(evt.pointerId);
            _tokenLevelTrack.Focus();

            float pct = PctFromWorldPointer(evt.position);
            int idx = CodexIndexFromPct(pct, TierCount);
            SetTarget(pct, idx, commit: false);
        }

        private void OnTrackPointerMove(PointerMoveEvent evt)
        {
            if (!_pointerActive || _tokenLevelTrack == null || evt.pointerId != _activePointerId) return;
            if (!_tokenLevelTrack.HasPointerCapture(evt.pointerId)) return;

            float localX = _tokenLevelTrack.WorldToLocal(evt.position).x;
            if (!_isDragging && Mathf.Abs(localX - _downLocalX) >= DragThresholdPx)
                _isDragging = true;

            if (!_isDragging) return;

            evt.StopPropagation();
            MarkInteraction();
            float pct = PctFromWorldPointer(evt.position);
            int idx = CodexIndexFromPct(pct, TierCount);
            SetTarget(pct, idx, commit: false);
        }

        private void OnTrackPointerUp(PointerUpEvent evt)
        {
            if (evt.button != 0 || _tokenLevelTrack == null) return;
            if (!_pointerActive || evt.pointerId != _activePointerId) return;
            evt.StopPropagation();
            FinishPointer(evt.position, evt.pointerId, commit: true);
        }

        private void OnTrackPointerCancel(PointerCancelEvent evt)
        {
            if (!_pointerActive || evt.pointerId != _activePointerId) return;
            FinishPointer(evt.position, evt.pointerId, commit: false);
        }

        private void OnTrackPointerCaptureOut(PointerCaptureOutEvent evt)
        {
            if (!_pointerActive || evt.pointerId != _activePointerId) return;
            _pointerActive = false;
            _activePointerId = -1;
            _isDragging = false;
            RestoreTargetToCommittedLevel();
        }

        private void FinishPointer(Vector2 worldPos, int pointerId, bool commit)
        {
            if (_tokenLevelTrack != null && _tokenLevelTrack.HasPointerCapture(pointerId))
                _tokenLevelTrack.ReleasePointer(pointerId);

            _pointerActive = false;
            _activePointerId = -1;
            _isDragging = false;
            MarkInteraction();

            if (commit)
            {
                float pct = PctFromWorldPointer(worldPos);
                int idx = CodexIndexFromPct(pct, TierCount);
                SetTarget(CodexPctFromIndex(idx, TierCount), idx, commit: true);
            }
            else
            {
                RestoreTargetToCommittedLevel();
            }
        }

        private void OnTrackKeyDown(KeyDownEvent evt)
        {
            if (_disposed || _tokenLevelTrack == null) return;

            var level = SkillsTokenLevel.Current;
            int currentIdx = level == TokenLevel.Custom ? 2 : Mathf.Clamp((int)level, 0, TierCount - 1);
            int next = -1;

            switch (evt.keyCode)
            {
                case KeyCode.RightArrow:
                case KeyCode.UpArrow:
                    next = Mathf.Min(TierCount - 1, currentIdx + 1);
                    break;
                case KeyCode.LeftArrow:
                case KeyCode.DownArrow:
                    next = Mathf.Max(0, currentIdx - 1);
                    break;
                case KeyCode.Home:
                    next = 0;
                    break;
                case KeyCode.End:
                    next = TierCount - 1;
                    break;
            }

            if (next < 0) return;

            evt.StopPropagation();
            evt.PreventDefault();
            MarkInteraction();
            SetTarget(CodexPctFromIndex(next, TierCount), next, commit: true);
        }

        private void RestoreTargetToCommittedLevel()
        {
            var level = SkillsTokenLevel.Current;
            int tier = level == TokenLevel.Custom ? 2 : Mathf.Clamp((int)level, 0, TierCount - 1);
            _snapTargetTier = tier;
            _motion.Target = CodexPctFromIndex(tier, TierCount);
            if (_root.panel == null)
            {
                _motion.X = _motion.Target;
                _motion.V = 0f;
                _motion.A = 0f;
            }
            UpdatePreviewVisuals();
            _tokenLevelTrack?.MarkDirtyRepaint();
            if (_root.panel != null && !_isResizing && !_effectPausedForResize)
                _ownerWindow?.Repaint();
            EnsureAnimationState();
        }

        private void SetTarget(float targetPct, int nextIdx, bool commit)
        {
            float clampedTarget = CodexClamp01(targetPct);
            int boundedIdx = Mathf.Clamp(nextIdx, 0, TierCount - 1);
            _snapTargetTier = boundedIdx;
            _motion.Target = clampedTarget;
            _hasInitializedMotion = true;

            if (commit)
                ApplyTokenPreset((TokenLevel)boundedIdx);

            if (_root.panel == null || _tokenLevelTrack == null || _tokenLevelTrack.contentRect.width <= 0f)
            {
                _motion.X = clampedTarget;
                _motion.V = 0f;
                _motion.A = 0f;
            }

            UpdatePreviewVisuals();
            _tokenLevelTrack?.MarkDirtyRepaint();
            if (_root.panel != null && !_isResizing && !_effectPausedForResize)
                _ownerWindow?.Repaint();
            EnsureAnimationState();
        }

        private float PctFromWorldPointer(Vector2 worldPos)
        {
            if (_tokenLevelTrack == null) return 0f;
            Rect rect = _tokenLevelTrack.contentRect;
            float localX = _tokenLevelTrack.WorldToLocal(worldPos).x;
            GetCapsuleGeometry(rect, out float xCenterLeft, out _, out float travel, out _, out _);
            return CodexClamp01((localX - xCenterLeft) / travel);
        }

        public void ApplyTokenPreset(TokenLevel level)
        {
            if (_tokenSettingsWriteInProgress) return;
            _tokenSettingsWriteInProgress = true;
            try
            {
                SkillsTokenLevel.TryApplyPreset(level);
            }
            finally
            {
                _tokenSettingsWriteInProgress = false;
                RefreshTokenLevelUi();
            }
        }

        private void OnTokenLevelChanged()
        {
            if (_disposed) return;
            MarkInteraction();
            RefreshTokenLevelUi();
        }

        private void OnEditorFocusChanged(bool _)
        {
            if (_disposed) return;
            if (EditorApplication.isFocused)
                MarkInteraction();
            EnsureAnimationState();
        }

        private void OnRootAttached(AttachToPanelEvent _)
        {
            if (_disposed) return;
            MarkInteraction();
            RefreshTokenLevelUi();
        }

        private void OnRootDetached(DetachFromPanelEvent _)
        {
            _pointerActive = false;
            _activePointerId = -1;
            _isDragging = false;
            _isHovered = false;
            _animationItem?.Pause();
            _resizeSettleItem?.Pause();
            _resizeSettleItem = null;
            _resizeQuietItem?.Pause();
            _resizeQuietItem = null;
            _isResizing = false;
            _effectPausedForResize = false;
            _badgeSyncQueued = false;
        }

        private void OnTrackGeometryChanged(GeometryChangedEvent evt)
        {
            if (_disposed || _tokenLevelTrack == null ||
                (Mathf.Approximately(evt.oldRect.width, evt.newRect.width) &&
                 Mathf.Approximately(evt.oldRect.height, evt.newRect.height)))
                return;

            // Initial layout or tab reveal from hidden (0 -> non-zero): resume without resize pause.
            if (evt.oldRect.width <= 0f || evt.oldRect.height <= 0f)
            {
                _isResizing = false;
                _effectPausedForResize = false;
                MarkInteraction();
                EnsureAnimationState();
                return;
            }

            bool hasActiveVisual = CodexEnergyFor(_motion.X) > 0.001f || !CodexMotionSettled(_motion);
            if (!hasActiveVisual)
            {
                _isResizing = false;
                return;
            }

            // EditorWindow resize sends a burst of geometry changes. Pause the periodic animation
            // until the resize quiet window drains so 6000.x does not race mesh generation (#60).
            _isResizing = true;
            if (!_effectPausedForResize)
            {
                _animationItem?.Pause();
                _effectPausedForResize = true;
            }

            _resizeSettleItem?.Pause();
            _resizeSettleItem = _tokenLevelTrack.schedule.Execute(() =>
            {
                _resizeSettleItem = null;
                _isResizing = false;
                _tokenLevelTrack?.MarkDirtyRepaint();
            }).StartingIn(ResizeSettleDelayMs);

            _resizeQuietItem?.Pause();
            _resizeQuietItem = _tokenLevelTrack.schedule.Execute(() =>
            {
                _resizeQuietItem = null;
                _effectPausedForResize = false;
                EnsureAnimationState();
            }).StartingIn(ResizeQuietDelayMs);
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

        private void MarkInteraction()
        {
            _lastInteractionTime = EditorApplication.timeSinceStartup;
        }

        internal void MarkInteractionAtForTest(double now)
        {
            _lastInteractionTime = now;
            _lastAnimTimestamp = now;
        }

        internal void SetHoveredForTest(bool hovered)
        {
            _isHovered = hovered;
        }

        internal static bool ShouldAnimateEnergyState(
            bool motionSettled,
            bool isCustom,
            float pct,
            bool isDragging,
            bool pointerActive,
            bool isHovered,
            double now,
            double lastInteractionTime)
        {
            if (!motionSettled)
                return true;

            if (isCustom || CodexEnergyFor(pct) <= 0.001f)
                return false;

            return isDragging || pointerActive || isHovered || (now - lastInteractionTime < IdleGraceSeconds);
        }

        private bool IsTrackEffectivelyVisible()
        {
            for (var el = _tokenLevelTrack; el != null; el = el.parent)
            {
                if (el.ClassListContains(UiVisibility.HiddenClass) || el.resolvedStyle.display == DisplayStyle.None)
                    return false;
            }
            return true;
        }

        private bool ShouldAnimateNow()
        {
            return ShouldAnimateAt(EditorApplication.timeSinceStartup, ignorePanelAttach: false);
        }

        internal bool ShouldAnimateAt(double now, bool ignorePanelAttach = false)
        {
            if (_disposed || !_isTabVisible || (!ignorePanelAttach && _root.panel == null) || _tokenLevelTrack == null || _isResizing || _effectPausedForResize)
                return false;

            if (!ignorePanelAttach && !IsTrackEffectivelyVisible())
                return false;

            bool isCustom = !_pointerActive && SkillsTokenLevel.Current == TokenLevel.Custom;
            return ShouldAnimateEnergyState(
                CodexMotionSettled(_motion),
                isCustom,
                _motion.X,
                _isDragging,
                _pointerActive,
                _isHovered,
                now,
                _lastInteractionTime);
        }

        private void EnsureAnimationState()
        {
            if (ShouldAnimateNow())
            {
                if (_animationItem == null)
                {
                    _lastAnimTimestamp = EditorApplication.timeSinceStartup;
                    _animationItem = EditorUiScheduler.AnimateVisual(_root, OnAnimationTick, AnimationIntervalMs);
                }
                else
                {
                    _lastAnimTimestamp = EditorApplication.timeSinceStartup;
                    _animationItem.Resume();
                }
            }
            else
            {
                _animationItem?.Pause();
            }
        }

        private bool OnAnimationTick()
        {
            return OnAnimationTickAt(EditorApplication.timeSinceStartup, ignorePanelAttach: false);
        }

        private void QueueBadgeSync()
        {
            if (_badgeSyncQueued || _disposed || _root.panel == null) return;
            _badgeSyncQueued = true;
            EditorUiScheduler.DelaySafe(_root, () =>
            {
                _badgeSyncQueued = false;
                if (_disposed) return;
                UpdatePreviewVisuals();
            });
        }

        internal bool OnAnimationTickAt(double now, bool ignorePanelAttach = false)
        {
            if (!ShouldAnimateAt(now, ignorePanelAttach))
            {
                _animationItem?.Pause();
                return false;
            }

            double rawDt = now - _lastAnimTimestamp;
            if (rawDt <= 0.0)
                return true;

            float dt = Mathf.Clamp((float)rawDt, 0f, 0.05f);
            _lastAnimTimestamp = now;

            bool wasMoving = !CodexMotionSettled(_motion);
            if (wasMoving)
            {
                CodexMotionStep(ref _motion, dt);
                // Mutating label text / class lists / inline color directly inside Every(...)
                // risks issue #44 mid-render exceptions; defer to delayCall when attached to a live panel.
                if (_root.panel != null)
                    QueueBadgeSync();
                else
                    UpdatePreviewVisuals();
            }

            bool isCustom = !_pointerActive && SkillsTokenLevel.Current == TokenLevel.Custom;
            float energy = isCustom ? 0f : CodexEnergyFor(_motion.X);
            if (energy > 0.001f)
            {
                _animTime += dt;
                _starFlowTime += dt * CodexSpeedFor(_motion.X);
            }

            if (wasMoving || energy > 0.001f)
                _tokenLevelTrack?.MarkDirtyRepaint();

            bool keepGoing = ShouldAnimateAt(now, ignorePanelAttach);
            if (!keepGoing)
                _animationItem?.Pause();

            return keepGoing;
        }

        private bool IsLightTheme()
        {
            for (var el = _tokenLevelTrack; el != null; el = el.parent)
            {
                if (el.ClassListContains("unity-theme-light"))
                    return true;
            }
            return !EditorGUIUtility.isProSkin;
        }

        private static void GetCapsuleGeometry(
            Rect rect,
            out float xCenterLeft,
            out float xCenterRight,
            out float travel,
            out float cy,
            out float r)
        {
            float capsuleH = Mathf.Min(CodexTrackHeight, rect.height);
            r = capsuleH * 0.5f;
            cy = rect.yMin + rect.height * 0.5f;
            float padX = rect.width > CodexTrackHeight + HorizontalGlowPad * 2f ? HorizontalGlowPad : 0f;
            float capsuleLeft = rect.xMin + padX;
            float capsuleRight = rect.xMax - padX;
            xCenterLeft = capsuleLeft + r;
            xCenterRight = Mathf.Max(xCenterLeft, capsuleRight - r);
            travel = Mathf.Max(1f, xCenterRight - xCenterLeft);
        }

        private void DrawTokenSlider(MeshGenerationContext mgc)
        {
            if (_tokenLevelTrack == null) return;
            Rect rect = _tokenLevelTrack.contentRect;
            if (rect.width <= 0f || rect.height <= 0f) return;

            bool isLight = IsLightTheme();
            bool isCustom = !_pointerActive && SkillsTokenLevel.Current == TokenLevel.Custom;
            float pct = CodexClamp01(_motion.X);
            float energy = isCustom ? 0f : CodexEnergyFor(pct);
            int displayTier = _isDragging
                ? CodexIndexFromPct(pct, TierCount)
                : (_pointerActive ? _snapTargetTier : (isCustom ? -1 : _snapTargetTier));

            BuildSliderMesh(rect, isLight, isCustom, pct, energy, displayTier, out int vertCount, out int idxCount);
            if (vertCount <= 0 || idxCount <= 0) return;

            MeshWriteData mwd = mgc.Allocate(vertCount, idxCount);
            if (mwd.vertexCount != vertCount || mwd.indexCount != idxCount) return;

            for (int i = 0; i < vertCount; i++)
                mwd.SetNextVertex(_scratchVertices[i]);
            for (int i = 0; i < idxCount; i++)
                mwd.SetNextIndex(_scratchIndices[i]);
        }

        internal void AdvanceAnimationClocksForTest(float dt, float pct)
        {
            _animTime += dt;
            _starFlowTime += dt * CodexSpeedFor(pct);
        }

        internal void BuildSliderMesh(
            Rect rect,
            bool isLight,
            bool isCustom,
            float pct,
            float energy,
            int displayTier,
            out int vertexCount,
            out int indexCount)
        {
            _vertexCount = 0;
            _indexCount = 0;

            if (rect.width <= 0f || rect.height <= 0f)
            {
                vertexCount = 0;
                indexCount = 0;
                return;
            }

            GetCapsuleGeometry(rect, out float xCenterLeft, out float xCenterRight, out float travel, out float cy, out float r);
            float capsuleLeft = xCenterLeft - r;
            float knobX = xCenterLeft + pct * travel;
            float straightW = Mathf.Max(0f, knobX - xCenterLeft);

            // Layer 1 (behind slot): Smooth vertex-colored purple outer glow
            if (energy > 0.001f)
                AddTrackGlow(xCenterLeft, xCenterRight, cy, r, energy, isLight);

            // Layer 2: Track slot + crisp 1px pill outline
            AddTrackSlot(xCenterLeft, xCenterRight, cy, r, isLight);

            // Layer 3: GPU vertex-colored fill gradient + Codex violet energy overlay + angled 100deg sweep
            AddFilledCapsule(capsuleLeft, xCenterLeft, cy, r, knobX, pct, energy, isCustom, straightW);

            // Layer 4: 22 low-discrepancy drifting star particles (radial-falloff fans, analytically clipped)
            if (energy > 0.001f)
                AddStarfield(capsuleLeft, xCenterLeft, cy, r, knobX, pct, isLight);

            // Layer 5: 3px tick dots & 28x28 pure white knob with smooth radial drop shadow
            AddTicksAndKnob(xCenterLeft, travel, cy, r, knobX, displayTier, isCustom, isLight);

            vertexCount = _vertexCount;
            indexCount = _indexCount;
        }

        private void AddTrackGlow(
            float xCenterLeft,
            float xCenterRight,
            float cy,
            float r,
            float energy,
            bool isLight)
        {
            float maxSpread = energy * 9.5f;
            float baseAlpha = energy * (isLight ? 0.34f : 0.44f);
            if (baseAlpha <= 0.004f || maxSpread <= 0.1f) return;

            byte innerA = (byte)Mathf.RoundToInt(Mathf.Clamp01(baseAlpha) * 255f);
            byte midA = (byte)Mathf.RoundToInt(Mathf.Clamp01(baseAlpha * 0.36f) * 255f);

            Color32 innerCol = new Color32(168, 85, 247, innerA);
            Color32 midCol = new Color32(168, 85, 247, midA);
            Color32 outerCol = new Color32(168, 85, 247, 0);

            float rInner = Mathf.Max(0.5f, r - 0.5f);
            float rMid = r + maxSpread * 0.40f;
            float rOuter = r + maxSpread;

            AddCapsuleThreeRingStrip(xCenterLeft, xCenterRight, cy, rInner, rMid, rOuter, innerCol, midCol, outerCol);
        }

        private void AddTrackSlot(
            float xCenterLeft,
            float xCenterRight,
            float cy,
            float r,
            bool isLight)
        {
            Color32 fillCol = isLight
                ? new Color32(15, 17, 21, 20)
                : new Color32(255, 255, 255, 26);

            // Non-overlapping column triangulation so translucent slot alpha never doubles on seams.
            int half = CapSegments / 2;
            EnsureCapacity(34, 192);

            // Leftmost tip
            ushort leftTip = AddVertex(xCenterLeft - r, cy, fillCol);
            ushort prevTop = 0;
            ushort prevBot = 0;

            for (int k = 1; k <= half; k++)
            {
                Vector2 topTrig = CapTrig[half - k];
                Vector2 botTrig = CapTrig[half + k];
                float x = xCenterLeft - r * topTrig.x;
                float yTop = cy + r * topTrig.y;
                float yBot = cy + r * botTrig.y;

                ushort curTop = AddVertex(x, yTop, fillCol);
                ushort curBot = AddVertex(x, yBot, fillCol);
                if (k == 1)
                    AddTriangle(leftTip, curTop, curBot);
                else
                    AddQuad(prevTop, curTop, curBot, prevBot);

                prevTop = curTop;
                prevBot = curBot;
            }

            // Straight center bridge + right cap
            for (int k = half; k >= 1; k--)
            {
                Vector2 topTrig = CapTrig[half - k];
                Vector2 botTrig = CapTrig[half + k];
                float x = xCenterRight + r * topTrig.x;
                float yTop = cy + r * topTrig.y;
                float yBot = cy + r * botTrig.y;

                ushort curTop = AddVertex(x, yTop, fillCol);
                ushort curBot = AddVertex(x, yBot, fillCol);
                AddQuad(prevTop, curTop, curBot, prevBot);

                prevTop = curTop;
                prevBot = curBot;
            }

            ushort rightTip = AddVertex(xCenterRight + r, cy, fillCol);
            AddTriangle(prevTop, rightTip, prevBot);

            // Crisp 1px pill outline
            Color32 strokeCol = isLight
                ? new Color32(15, 17, 21, 31)
                : new Color32(255, 255, 255, 26);
            AddCapsuleTwoRingStrip(xCenterLeft, xCenterRight, cy, r - 0.5f, r + 0.5f, strokeCol, strokeCol);
        }

        private void AddFilledCapsule(
            float capsuleLeft,
            float xCenterLeft,
            float cy,
            float r,
            float knobX,
            float pct,
            float energy,
            bool isCustom,
            float straightW)
        {
            float fillW = Mathf.Max(1f, knobX - capsuleLeft);
            int half = CapSegments / 2;

            // Left semicircular cap with per-column vertex-color gradient
            EnsureCapacity(half * 2 + 28, half * 6 + 72);

            Color32 tipCol = isCustom ? (Color32)CodexCustomFill : (Color32)EvaluateCombinedFillColor(0f, pct, energy);
            ushort leftTip = AddVertex(capsuleLeft, cy, tipCol);
            ushort prevTop = 0;
            ushort prevBot = 0;

            for (int k = 1; k <= half; k++)
            {
                Vector2 topTrig = CapTrig[half - k];
                Vector2 botTrig = CapTrig[half + k];
                float x = xCenterLeft - r * topTrig.x;
                float yTop = cy + r * topTrig.y;
                float yBot = cy + r * botTrig.y;
                float u = Mathf.Clamp01((x - capsuleLeft) / fillW);
                Color32 col = isCustom ? tipCol : (Color32)EvaluateCombinedFillColor(u, pct, energy);

                ushort curTop = AddVertex(x, yTop, col);
                ushort curBot = AddVertex(x, yBot, col);
                if (k == 1)
                    AddTriangle(leftTip, curTop, curBot);
                else
                    AddQuad(prevTop, curTop, curBot, prevBot);

                prevTop = curTop;
                prevBot = curBot;
            }

            // Straight fill segment using exact gradient stops for zero-banding GPU interpolation
            if (straightW > 0.01f)
            {
                float yTop = cy - r;
                float yBot = cy + r;

                if (isCustom || (pct <= 1f / 3f && energy <= 0.001f))
                {
                    Color32 endCol = isCustom ? tipCol : (Color32)EvaluateCombinedFillColor(1f, pct, energy);
                    ushort rightTop = AddVertex(knobX, yTop, endCol);
                    ushort rightBot = AddVertex(knobX, yBot, endCol);
                    AddQuad(prevTop, rightTop, rightBot, prevBot);
                }
                else
                {
                    float uStart = Mathf.Clamp01((xCenterLeft - capsuleLeft) / fillW);
                    int stopCount = CollectFillStops(uStart, pct, energy, straightW);
                    for (int s = 0; s < stopCount; s++)
                    {
                        float u = _fillStopUs[s];
                        float x = s == stopCount - 1 ? knobX : Mathf.Lerp(capsuleLeft, knobX, u);
                        Color32 col = (Color32)EvaluateCombinedFillColor(u, pct, energy);
                        ushort curTop = AddVertex(x, yTop, col);
                        ushort curBot = AddVertex(x, yBot, col);
                        AddQuad(prevTop, curTop, curBot, prevBot);
                        prevTop = curTop;
                        prevBot = curBot;
                    }
                }
            }

            // Angled 100deg light sweep gliding right-to-left over 2.4s (Maximum ramp only)
            if (energy > 0.001f)
                AddAngledSweep(capsuleLeft, xCenterLeft, cy, r, knobX, fillW, energy);
        }

        private int CollectFillStops(float uStart, float pct, float energy, float straightW)
        {
            int count = 0;

            if (pct > 1f / 3f && pct <= CodexEnergyStart)
            {
                float k = (pct - 1f / 3f) / (CodexEnergyStart - 1f / 3f);
                TryAddFillStop(_fillStopUs, ref count, uStart, 1f - 0.5f * k);
            }
            else if (energy > 0.001f)
            {
                TryAddFillStop(_fillStopUs, ref count, uStart, 0.30f);
                TryAddFillStop(_fillStopUs, ref count, uStart, 0.50f);
                TryAddFillStop(_fillStopUs, ref count, uStart, 0.62f);
                TryAddFillStop(_fillStopUs, ref count, uStart, 0.81f);
            }

            // Add coarse intermediate spans on wider tracks so blended transitions stay perfectly smooth
            int uniformBins = straightW > 80f ? 4 : 2;
            for (int b = 1; b < uniformBins; b++)
                TryAddFillStop(_fillStopUs, ref count, uStart, Mathf.Lerp(uStart, 1f, b / (float)uniformBins));

            // Insertion sort tiny stop list (<= 11 items)
            for (int i = 1; i < count; i++)
            {
                float key = _fillStopUs[i];
                int j = i - 1;
                while (j >= 0 && _fillStopUs[j] > key)
                {
                    _fillStopUs[j + 1] = _fillStopUs[j];
                    j--;
                }
                _fillStopUs[j + 1] = key;
            }

            _fillStopUs[count++] = 1f;
            return count;
        }

        private static void TryAddFillStop(float[] stops, ref int count, float uStart, float u)
        {
            if (u <= uStart + 0.004f || u >= 0.996f) return;
            for (int i = 0; i < count; i++)
            {
                if (Mathf.Abs(stops[i] - u) < 0.004f)
                    return;
            }
            if (count < stops.Length - 1)
                stops[count++] = u;
        }

        private void AddAngledSweep(
            float capsuleLeft,
            float xCenterLeft,
            float cy,
            float r,
            float knobX,
            float fillW,
            float energy)
        {
            const float sweepPeriod = 2.4f;
            const int cols = 9; // smooth C1 cosine bell sampling (-1..1 step 0.25)
            const int rows = 5; // ty = 0, 0.25, 0.5, 0.75, 1
            const float tan10Deg = 0.176327f;

            float cycle = Mathf.Repeat(_animTime / sweepPeriod, 1f);
            float centerX = capsuleLeft + (1.5f - 2.0f * cycle) * fillW;
            float halfW = 0.32f * fillW;
            float tilt = r * tan10Deg;

            if (centerX + halfW + tilt <= capsuleLeft || centerX - halfW - tilt >= knobX)
                return;

            float yTop = cy - r;
            float height = 2f * r;
            float peakAlpha = energy * 0.30f;
            if (peakAlpha <= 0.005f) return;

            EnsureCapacity(cols * rows, (cols - 1) * (rows - 1) * 6);
            int baseVert = _vertexCount;

            for (int row = 0; row < rows; row++)
            {
                float ty = row / (float)(rows - 1);
                float y = yTop + ty * height;
                float dy = y - cy;
                float pillMinX = xCenterLeft - Mathf.Sqrt(Mathf.Max(0f, r * r - dy * dy));
                float tiltOffset = (1f - 2f * ty) * tilt;

                for (int col = 0; col < cols; col++)
                {
                    float f = -1f + 2f * (col / (float)(cols - 1));
                    float bell = 0.5f * (1f + Mathf.Cos(f * Mathf.PI));
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(peakAlpha * bell) * 255f);
                    float x = Mathf.Clamp(centerX + f * halfW + tiltOffset, pillMinX, knobX);
                    AddVertex(x, y, new Color32(255, 255, 255, a));
                }
            }

            for (int row = 0; row < rows - 1; row++)
            {
                for (int col = 0; col < cols - 1; col++)
                {
                    ushort tl = (ushort)(baseVert + row * cols + col);
                    ushort tr = (ushort)(tl + 1);
                    ushort bl = (ushort)(tl + cols);
                    ushort br = (ushort)(bl + 1);

                    float minX = Mathf.Min(
                        Mathf.Min(_scratchVertices[tl].position.x, _scratchVertices[tr].position.x),
                        Mathf.Min(_scratchVertices[bl].position.x, _scratchVertices[br].position.x));
                    float maxX = Mathf.Max(
                        Mathf.Max(_scratchVertices[tl].position.x, _scratchVertices[tr].position.x),
                        Mathf.Max(_scratchVertices[bl].position.x, _scratchVertices[br].position.x));
                    if (maxX - minX <= 0.1f) continue;

                    if (_scratchVertices[tl].tint.a == 0 && _scratchVertices[tr].tint.a == 0 &&
                        _scratchVertices[bl].tint.a == 0 && _scratchVertices[br].tint.a == 0)
                        continue;

                    AddQuad(tl, tr, br, bl);
                }
            }
        }

        private void AddStarfield(
            float capsuleLeft,
            float xCenterLeft,
            float cy,
            float r,
            float knobX,
            float pct,
            bool isLight)
        {
            float layerOpacity = CodexStarLayerOpacityFor(pct);
            float progress = CodexStarProgressFor(pct, TierCount);
            float glow = 0.45f + 0.55f * progress;
            float yTop = cy - r;
            float yBot = cy + r;
            float capsuleH = 2f * r;

            for (int i = 0; i < CodexParticles.Length; i++)
            {
                float reveal = CodexParticleReveal(i, progress, CodexParticles.Length);
                if (reveal <= 0.005f) continue;

                CodexParticle p = CodexParticles[i];
                float u = Mathf.Repeat((_starFlowTime / p.Duration) + p.JitterPhase, 1f);
                float edgeFade = u < 0.06f ? (u / 0.06f) : (u > 0.94f ? ((1f - u) / 0.06f) : 1f);
                float alpha = Mathf.Clamp01(layerOpacity * reveal * edgeFade);
                if (alpha <= 0.005f) continue;

                float px = Mathf.Lerp(knobX, capsuleLeft, u);
                float py = yTop + (p.Y / 100f) * capsuleH;
                float dy = py - cy;
                float pillMinX = xCenterLeft - Mathf.Sqrt(Mathf.Max(0f, r * r - dy * dy));
                if (px < pillMinX + 2f || px > knobX - 2f) continue;

                float bright = p.Brightness * glow;
                float radius = 1.5f * bright;
                float rCore = radius * 0.85f;
                float rOuter = radius + 1.6f;

                byte coreA = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha * (isLight ? 0.98f : 0.95f)) * 255f);
                byte midA = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha * (isLight ? 0.52f : 0.42f)) * 255f);

                Color32 coreCol = isLight ? new Color32(255, 255, 255, coreA) : new Color32(245, 243, 255, coreA);
                Color32 midCol = isLight ? new Color32(255, 255, 255, midA) : new Color32(216, 180, 254, midA);
                Color32 rimCol = isLight ? new Color32(255, 255, 255, 0) : new Color32(216, 180, 254, 0);

                EnsureCapacity(1 + StarSegments * 2, StarSegments * 9);
                ushort centerIdx = AddVertex(px, py, coreCol);
                int innerStart = _vertexCount;
                for (int s = 0; s < StarSegments; s++)
                {
                    Vector2 dir = StarTrig[s];
                    float ix = Mathf.Clamp(px + dir.x * rCore, pillMinX + 0.5f, knobX - 0.5f);
                    float iy = Mathf.Clamp(py + dir.y * rCore, yTop + 0.5f, yBot - 0.5f);
                    AddVertex(ix, iy, midCol);
                }

                int outerStart = _vertexCount;
                for (int s = 0; s < StarSegments; s++)
                {
                    Vector2 dir = StarTrig[s];
                    float ox = Mathf.Clamp(px + dir.x * rOuter, pillMinX + 0.25f, knobX - 0.25f);
                    float oy = Mathf.Clamp(py + dir.y * rOuter, yTop + 0.25f, yBot - 0.25f);
                    AddVertex(ox, oy, rimCol);
                }

                for (int s = 0; s < StarSegments; s++)
                {
                    int next = (s + 1) % StarSegments;
                    ushort i0 = (ushort)(innerStart + s);
                    ushort i1 = (ushort)(innerStart + next);
                    ushort o0 = (ushort)(outerStart + s);
                    ushort o1 = (ushort)(outerStart + next);
                    AddTriangle(centerIdx, i0, i1);
                    AddQuad(i0, o0, o1, i1);
                }
            }
        }

        private void AddTicksAndKnob(
            float xCenterLeft,
            float travel,
            float cy,
            float r,
            float knobX,
            int displayTier,
            bool isCustom,
            bool isLight)
        {
            // 4 tick dots (3px diameter -> 1.5px radius)
            for (int i = 0; i < TierCount; i++)
            {
                float tickX = xCenterLeft + CodexPctFromIndex(i, TierCount) * travel;
                if (Mathf.Abs(tickX - knobX) <= r * 0.7f) continue;

                bool reached = isCustom ? tickX <= knobX : i <= displayTier;
                Color32 tickCol;
                if (isCustom && reached)
                    tickCol = CodexCustomTick32;
                else if (reached)
                    tickCol = new Color32(255, 255, 255, 140);
                else if (isLight)
                    tickCol = new Color32(15, 17, 21, 66);
                else
                    tickCol = new Color32(255, 255, 255, 71);

                AddCircleDisc(tickX, cy, 1.5f, TickTrig, tickCol);
            }

            // 28x28 pure white knob centered at (knobX, cy)
            float scale = (_isDragging || _isHovered) ? 1.04f : 1.0f;
            float knobR = r * scale;

            // Smooth radial-falloff drop shadow ring (zero stepped bands)
            byte shadowAlpha = (byte)(isLight ? 64 : 88);
            Color32 shadowInner = new Color32(0, 0, 0, shadowAlpha);
            Color32 shadowOuter = new Color32(0, 0, 0, 0);
            AddCircleRing(knobX, cy + 1.4f, Mathf.Max(1f, knobR * 0.70f), knobR + 2.6f, KnobTrig, shadowInner, shadowOuter);

            // Pure #FFFFFF disc
            AddCircleDisc(knobX, cy, Mathf.Max(1f, knobR - 0.3f), KnobTrig, new Color32(255, 255, 255, 255));

            // Subtle crisp ring + 0.5px anti-aliased edge
            byte ringAlpha = (byte)(isLight ? 36 : 21);
            Color32 ringCol = new Color32(0, 0, 0, ringAlpha);
            Color32 ringAa = new Color32(0, 0, 0, 0);
            AddCircleRing(knobX, cy, Mathf.Max(0.5f, knobR - 0.35f), knobR + 0.2f, KnobTrig, ringCol, ringCol);
            AddCircleRing(knobX, cy, knobR + 0.2f, knobR + 0.75f, KnobTrig, ringCol, ringAa);
        }

        private void AddCapsuleTwoRingStrip(
            float xCenterLeft,
            float xCenterRight,
            float cy,
            float rInner,
            float rOuter,
            Color32 innerCol,
            Color32 outerCol)
        {
            int perimCount = (CapSegments + 1) * 2;
            EnsureCapacity(perimCount * 2, perimCount * 6);

            int innerStart = _vertexCount;
            EmitCapsulePerimeter(xCenterLeft, xCenterRight, cy, rInner, innerCol);
            int outerStart = _vertexCount;
            EmitCapsulePerimeter(xCenterLeft, xCenterRight, cy, rOuter, outerCol);

            for (int k = 0; k < perimCount; k++)
            {
                int next = (k + 1) % perimCount;
                AddQuad(
                    (ushort)(outerStart + k),
                    (ushort)(outerStart + next),
                    (ushort)(innerStart + next),
                    (ushort)(innerStart + k));
            }
        }

        private void AddCapsuleThreeRingStrip(
            float xCenterLeft,
            float xCenterRight,
            float cy,
            float rInner,
            float rMid,
            float rOuter,
            Color32 innerCol,
            Color32 midCol,
            Color32 outerCol)
        {
            int perimCount = (CapSegments + 1) * 2;
            EnsureCapacity(perimCount * 3, perimCount * 12);

            int innerStart = _vertexCount;
            EmitCapsulePerimeter(xCenterLeft, xCenterRight, cy, rInner, innerCol);
            int midStart = _vertexCount;
            EmitCapsulePerimeter(xCenterLeft, xCenterRight, cy, rMid, midCol);
            int outerStart = _vertexCount;
            EmitCapsulePerimeter(xCenterLeft, xCenterRight, cy, rOuter, outerCol);

            for (int k = 0; k < perimCount; k++)
            {
                int next = (k + 1) % perimCount;
                AddQuad(
                    (ushort)(midStart + k),
                    (ushort)(midStart + next),
                    (ushort)(innerStart + next),
                    (ushort)(innerStart + k));
                AddQuad(
                    (ushort)(outerStart + k),
                    (ushort)(outerStart + next),
                    (ushort)(midStart + next),
                    (ushort)(midStart + k));
            }
        }

        private void EmitCapsulePerimeter(float xCenterLeft, float xCenterRight, float cy, float r, Color32 col)
        {
            for (int i = 0; i <= CapSegments; i++)
            {
                Vector2 n = CapTrig[i];
                AddVertex(xCenterRight + n.x * r, cy + n.y * r, col);
            }
            for (int i = CapSegments; i >= 0; i--)
            {
                Vector2 n = CapTrig[i];
                AddVertex(xCenterLeft - n.x * r, cy + n.y * r, col);
            }
        }

        private void AddCircleDisc(float cx, float cy, float radius, Vector2[] trig, Color32 col)
        {
            int segs = trig.Length;
            EnsureCapacity(segs + 1, segs * 3);
            ushort center = AddVertex(cx, cy, col);
            int ringStart = _vertexCount;
            for (int i = 0; i < segs; i++)
                AddVertex(cx + trig[i].x * radius, cy + trig[i].y * radius, col);

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                AddTriangle(center, (ushort)(ringStart + i), (ushort)(ringStart + next));
            }
        }

        private void AddCircleRing(
            float cx,
            float cy,
            float rInner,
            float rOuter,
            Vector2[] trig,
            Color32 innerCol,
            Color32 outerCol)
        {
            int segs = trig.Length;
            EnsureCapacity(segs * 2, segs * 6);
            int innerStart = _vertexCount;
            for (int i = 0; i < segs; i++)
                AddVertex(cx + trig[i].x * rInner, cy + trig[i].y * rInner, innerCol);

            int outerStart = _vertexCount;
            for (int i = 0; i < segs; i++)
                AddVertex(cx + trig[i].x * rOuter, cy + trig[i].y * rOuter, outerCol);

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                AddQuad(
                    (ushort)(outerStart + i),
                    (ushort)(outerStart + next),
                    (ushort)(innerStart + next),
                    (ushort)(innerStart + i));
            }
        }

        private void EnsureCapacity(int addVerts, int addIndices)
        {
            if (_vertexCount + addVerts > _scratchVertices.Length ||
                _indexCount + addIndices > _scratchIndices.Length)
            {
                throw new InvalidOperationException(
                    $"TokenLevelSliderWidget mesh buffer exceeded budget ({_vertexCount + addVerts}/{_scratchVertices.Length} verts, {_indexCount + addIndices}/{_scratchIndices.Length} indices).");
            }
        }

        private ushort AddVertex(float x, float y, Color32 tint)
        {
            int idx = _vertexCount++;
            _scratchVertices[idx] = new Vertex
            {
                position = new Vector3(x, y, Vertex.nearZ),
                tint = tint,
                uv = Vector2.zero,
            };
            return (ushort)idx;
        }

        private void AddTriangle(ushort a, ushort b, ushort c)
        {
            int idx = _indexCount;
            _scratchIndices[idx] = a;
            _scratchIndices[idx + 1] = b;
            _scratchIndices[idx + 2] = c;
            _indexCount = idx + 3;
        }

        private void AddQuad(ushort tl, ushort tr, ushort br, ushort bl)
        {
            int idx = _indexCount;
            _scratchIndices[idx] = tl;
            _scratchIndices[idx + 1] = tr;
            _scratchIndices[idx + 2] = br;
            _scratchIndices[idx + 3] = tl;
            _scratchIndices[idx + 4] = br;
            _scratchIndices[idx + 5] = bl;
            _indexCount = idx + 6;
        }

        private static Vector2[] BuildHalfArcTrig(int segments)
        {
            var lut = new Vector2[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                float phi = -Mathf.PI * 0.5f + Mathf.PI * (i / (float)segments);
                lut[i] = new Vector2(Mathf.Cos(phi), Mathf.Sin(phi));
            }
            return lut;
        }

        private static Vector2[] BuildCircleTrig(int segments)
        {
            var lut = new Vector2[segments];
            for (int i = 0; i < segments; i++)
            {
                float theta = (Mathf.PI * 2f * i) / segments;
                lut[i] = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));
            }
            return lut;
        }

        private static Color EvaluateCombinedFillColor(float u, float pct, float energy)
        {
            Color baseCol = EvaluateBaseGradientColor(u, pct);
            if (energy <= 0.001f) return baseCol;
            Color energyCol = EvaluateEnergyOverlayColor(u);
            return Color.Lerp(baseCol, energyCol, energy);
        }

        private static Color EvaluateBaseGradientColor(float u, float pct)
        {
            float t = CodexClamp01(pct);
            const float stdPct = 1f / 3f;
            const float fullPct = CodexEnergyStart; // 2/3

            if (t <= 0.0001f)
                return MinimalColor;

            if (t <= stdPct)
            {
                float k = t / stdPct;
                Color endCol = Color.Lerp(MinimalColor, StandardColor, k);
                return Color.Lerp(MinimalColor, endCol, u);
            }

            if (t <= fullPct)
            {
                float k = (t - stdPct) / (fullPct - stdPct);
                float midU = 1f - 0.5f * k;
                Color endCol = Color.Lerp(StandardColor, FullColor, k);
                if (u <= midU)
                    return Color.Lerp(MinimalColor, StandardColor, midU > 0.001f ? u / midU : 1f);
                return Color.Lerp(StandardColor, endCol, (u - midU) / Mathf.Max(0.001f, 1f - midU));
            }

            float kMax = (t - fullPct) / Mathf.Max(0.001f, 1f - fullPct);
            Color tailCol = Color.Lerp(FullColor, CodexViolet, kMax);
            if (u <= 0.5f)
                return Color.Lerp(MinimalColor, StandardColor, u * 2f);
            return Color.Lerp(StandardColor, tailCol, (u - 0.5f) * 2f);
        }

        private static Color EvaluateEnergyOverlayColor(float u)
        {
            if (u <= 0.30f)
                return Color.Lerp(EnergyStop0, EnergyStop1, u / 0.30f);
            if (u <= 0.62f)
                return Color.Lerp(EnergyStop1, EnergyStop2, (u - 0.30f) / 0.32f);
            return Color.Lerp(EnergyStop2, EnergyStop3, (u - 0.62f) / 0.38f);
        }

        // ---------- Codex Reference Math, Particles & Motion Physics ----------

        internal static float CodexClamp01(float value)
        {
            if (!(value > 0f)) return 0f;
            return value > 1f ? 1f : value;
        }

        internal static float CodexClampAbs(float value, float limit)
        {
            if (value > limit) return limit;
            return value < -limit ? -limit : value;
        }

        internal static int CodexIndexFromPct(float pct, int count)
        {
            if (count <= 1) return 0;
            return Mathf.Clamp(Mathf.RoundToInt(CodexClamp01(pct) * (count - 1)), 0, count - 1);
        }

        internal static float CodexPctFromIndex(int index, int count)
        {
            if (count <= 0) return 0f;
            if (count == 1) return 1f;
            int safe = Mathf.Clamp(index, 0, count - 1);
            return safe / (float)(count - 1);
        }

        internal static float CodexStarHash01(int index, int salt)
        {
            uint value = unchecked((uint)((ulong)(index + 1) * (ulong)salt * 2654435761UL));
            return ((value >> 8) % 1000U) / 1000f;
        }

        internal static CodexParticle[] CodexBuildParticles(int count = CodexStarCount)
        {
            int total = Mathf.Max(1, count);
            float[] phases = new float[total];
            int[] byPhase = new int[total];
            for (int i = 0; i < total; i++)
            {
                phases[i] = (float)(((i + 1) * CodexGoldenRatio) % 1.0);
                byPhase[i] = i;
            }
            Array.Sort(byPhase, (a, b) =>
            {
                int cmp = phases[a].CompareTo(phases[b]);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });

            int[] slots = null;
            int[] candidate = new int[total];
            float[] hashes = new float[total];

            for (int salt = 71; salt < 4000 && slots == null; salt++)
            {
                for (int i = 0; i < total; i++)
                {
                    candidate[i] = i;
                    hashes[i] = CodexStarHash01(i, salt);
                }
                Array.Sort(candidate, (a, b) =>
                {
                    int cmp = hashes[a].CompareTo(hashes[b]);
                    return cmp != 0 ? cmp : a.CompareTo(b);
                });

                bool ok = true;
                for (int k = 1; k < total; k++)
                {
                    if (Math.Abs(candidate[k] - candidate[k - 1]) < CodexMinHeightSlots)
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                {
                    slots = new int[total];
                    Array.Copy(candidate, slots, total);
                }
            }

            if (slots == null)
            {
                slots = new int[total];
                for (int i = 0; i < total; i++)
                    slots[i] = (i * 5) % total;
            }

            float[] yValues = new float[total];
            for (int rank = 0; rank < total; rank++)
                yValues[byPhase[rank]] = total > 1 ? 8f + (slots[rank] / (float)(total - 1)) * 84f : 50f;

            var particles = new CodexParticle[total];
            for (int i = 0; i < total; i++)
            {
                float duration = CodexStarDurationFor(i);
                float jitter = CodexStarHash01(i, 53) * 0.03f;
                float jitterPhase = (phases[i] + jitter) % 1f;
                float brightness = CodexStarBrightnessFor(i);
                particles[i] = new CodexParticle(yValues[i], phases[i], duration, jitterPhase, brightness);
            }
            return particles;
        }

        internal static Color32 CodexMixColor(Color32 from, Color32 to, float t)
        {
            float k = CodexClamp01(t);
            byte r = (byte)Mathf.RoundToInt(from.r + (to.r - from.r) * k);
            byte g = (byte)Mathf.RoundToInt(from.g + (to.g - from.g) * k);
            byte b = (byte)Mathf.RoundToInt(from.b + (to.b - from.b) * k);
            return new Color32(r, g, b, 255);
        }

        internal static float CodexEnergyFor(float pct)
        {
            return CodexClamp01((CodexClamp01(pct) - CodexEnergyStart) / (1f - CodexEnergyStart));
        }

        internal static Color32 CodexFillColorFor(float pct)
        {
            float t = CodexClamp01(pct);
            const float stdPct = 1f / 3f;
            if (t <= stdPct)
                return CodexMixColor(MinimalColor32, StandardColor32, t / stdPct);
            if (t <= CodexEnergyStart)
                return CodexMixColor(StandardColor32, FullColor32, (t - stdPct) / (CodexEnergyStart - stdPct));
            return CodexMixColor(FullColor32, CodexViolet32, (t - CodexEnergyStart) / (1f - CodexEnergyStart));
        }

        internal static Color32 CodexValueColorFor(float pct, bool isLight = false)
        {
            float t = CodexClamp01(pct);
            const float stdPct = 1f / 3f;
            Color32 minCol = isLight ? MinimalLight32 : MinimalColor32;
            Color32 stdCol = isLight ? StandardLight32 : StandardColor32;
            Color32 fullCol = isLight ? FullLight32 : FullColor32;
            Color32 maxCol = isLight ? CodexMaxBadgeLight32 : CodexMaxBadgeDark32;

            if (t <= stdPct)
                return CodexMixColor(minCol, stdCol, t / stdPct);
            if (t <= CodexEnergyStart)
                return CodexMixColor(stdCol, fullCol, (t - stdPct) / (CodexEnergyStart - stdPct));
            return CodexMixColor(fullCol, maxCol, (t - CodexEnergyStart) / (1f - CodexEnergyStart));
        }

        internal static float CodexSpeedFor(float pct)
        {
            return Mathf.Min(2f, Mathf.Max(0.55f, 3f * CodexClamp01(pct) - 1f));
        }

        internal static float CodexStarBrightnessFor(int index)
        {
            return CodexStarfieldMin + (1f - CodexStarfieldMin) * CodexStarHash01(index, 61);
        }

        internal static float CodexStarDurationFor(int index)
        {
            float spread = 1f - CodexStarfieldDurationSpread + 2f * CodexStarfieldDurationSpread * CodexStarHash01(index, 29);
            return CodexStarfieldDurationFixed * spread;
        }

        internal static float CodexStarDelayFor(int index, float duration, CodexParticle[] particles = null)
        {
            var source = particles ?? CodexParticles;
            float phase = (index >= 0 && index < source.Length) ? source[index].Phase : 0f;
            float jitter = CodexStarHash01(index, 53) * 0.03f;
            return -((phase + jitter) % 1f) * duration;
        }

        internal static float CodexStarLayerOpacityFor(float pct)
        {
            return 0.6f + 0.4f * CodexEnergyFor(pct);
        }

        internal static float CodexStarProgressFor(float pct, int count)
        {
            return CodexEnergyFor(pct);
        }

        internal static float CodexParticleReveal(int index, float progress, int total = CodexStarCount)
        {
            float threshold = index / (float)Mathf.Max(1, total);
            return CodexClamp01((CodexClamp01(progress) - threshold) / 0.22f);
        }

        internal static bool CodexMotionSettled(in CodexMotionState m)
        {
            return Mathf.Abs(m.Target - m.X) < MotionEpsX && Mathf.Abs(m.V) < MotionEpsV;
        }

        /// <summary>
        /// Advances one frame of the brake-prediction + velocity-tracking motion controller.
        /// </summary>
        internal static void CodexMotionStep(ref CodexMotionState m, float dt)
        {
            float e = m.Target - m.X;
            float absE = Mathf.Abs(e);
            float vAbs = MotionK * absE;
            float brake = Mathf.Sqrt(2f * MotionA * absE);
            if (brake < vAbs) vAbs = brake;
            if (vAbs > MotionVmax) vAbs = MotionVmax;
            float vDesired = e > 0f ? vAbs : (e < 0f ? -vAbs : 0f);
            m.A = CodexClampAbs(MotionSmallK * (vDesired - m.V), MotionAmax);
            m.V = CodexClampAbs(m.V + m.A * dt, MotionVmax);
            if (e != 0f && Mathf.Abs(m.V * dt) >= absE)
            {
                m.X = m.Target;
                m.V = 0f;
                m.A = 0f;
                return;
            }
            float xRaw = m.X + m.V * dt;
            float xClamped = Mathf.Clamp01(xRaw);
            if (xClamped != xRaw && ((xClamped == 0f && m.V < 0f) || (xClamped == 1f && m.V > 0f)))
            {
                m.V = 0f;
                m.A = 0f;
            }
            m.X = xClamped;
            if (CodexMotionSettled(in m))
            {
                m.X = m.Target;
                m.V = 0f;
                m.A = 0f;
            }
        }

        /// <summary>
        /// Keeps the maximum-level horizontal slice count bounded by track width.
        /// </summary>
        internal static int GetMaximumTrackHorizontalSliceCount(float straightWidth)
        {
            if (straightWidth <= 0f) return 0;
            return Mathf.Clamp(
                Mathf.CeilToInt(straightWidth / MaximumTrackSliceWidth),
                MinimumMaximumTrackHorizontalSlices,
                MaximumMaximumTrackHorizontalSlices);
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
