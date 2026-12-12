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
        internal const float CodexEnergyStart = 1f / 3f;
        internal const float CodexEnergyEnd = 2f / 3f;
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

        private const float DragThresholdPx = 3f;
        private const float HorizontalGlowPad = 10f;
        private const long AnimationIntervalMs = 33; // ~30 fps via EditorUiScheduler.RepeatSafe
        private const double IdleGraceSeconds = 4.0;
        private const long ResizeSettleDelayMs = 120;
        private const long ResizeQuietDelayMs = 300;
        private const float MaximumTrackSliceWidth = 12f;
        private const int MinimumMaximumTrackHorizontalSlices = 4;
        private const int MaximumMaximumTrackHorizontalSlices = 24;

        private static readonly Color32 CodexBlue32 = new Color32(77, 147, 248, 255);        // #4D93F8
        private static readonly Color32 CodexViolet32 = new Color32(147, 51, 234, 255);      // #9333EA
        private static readonly Color32 CodexDeep32 = new Color32(76, 29, 149, 255);         // #4C1D95
        private static readonly Color32 CodexTextViolet32 = new Color32(139, 92, 246, 255);  // #8B5CF6

        private static readonly Color CodexBlue = CodexBlue32;
        private static readonly Color CodexViolet = CodexViolet32;
        private static readonly Color CodexDeep = CodexDeep32;
        private static readonly Color CodexLightBlue = new Color32(37, 99, 235, 255);        // #2563EB
        private static readonly Color CodexLightTextViolet = new Color32(124, 58, 237, 255); // #7C3AED
        private static readonly Color CodexCustomFill = new Color32(100, 116, 139, 255);     // #64748B

        // 4-stop energy overlay gradient: #3b1178 (0%), #6d28d9 (30%), #9333ea (62%), #c084fc (100%)
        private static readonly Color EnergyStop0 = new Color32(59, 17, 120, 255);
        private static readonly Color EnergyStop1 = new Color32(109, 40, 217, 255);
        private static readonly Color EnergyStop2 = new Color32(147, 51, 234, 255);
        private static readonly Color EnergyStop3 = new Color32(192, 132, 252, 255);

        private static readonly CodexParticle[] CodexParticles = CodexBuildParticles(CodexStarCount);

        private readonly VisualElement _root;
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

        private CodexMotionState _motion;
        private bool _hasInitializedMotion;
        private bool _pointerActive;
        private int _activePointerId = -1;
        private bool _isDragging;
        private bool _isHovered;
        private float _downLocalX;
        private int _snapTargetTier;
        private bool _tokenSettingsWriteInProgress;

        private IVisualElementScheduledItem _animationItem;
        private IVisualElementScheduledItem _resizeSettleItem;
        private IVisualElementScheduledItem _resizeQuietItem;
        private float _animTime;
        private float _starFlowTime;
        private double _lastAnimTimestamp;
        private double _lastInteractionTime;
        private bool _isResizing;
        private bool _effectPausedForResize;
        private bool _disposed;

        public TokenLevelSliderWidget(VisualElement root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));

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
                _tokenLevelScaleMinimal.RegisterCallback<PointerDownEvent>(evt => OnScaleLabelPointerDown(evt, TokenLevel.Minimal));
            if (_tokenLevelScaleStandard != null)
                _tokenLevelScaleStandard.RegisterCallback<PointerDownEvent>(evt => OnScaleLabelPointerDown(evt, TokenLevel.Standard));
            if (_tokenLevelScaleFull != null)
                _tokenLevelScaleFull.RegisterCallback<PointerDownEvent>(evt => OnScaleLabelPointerDown(evt, TokenLevel.Full));
            if (_tokenLevelScaleMaximum != null)
                _tokenLevelScaleMaximum.RegisterCallback<PointerDownEvent>(evt => OnScaleLabelPointerDown(evt, TokenLevel.Maximum));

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

                _tokenLevelValue.text = valueText;
                _tokenLevelValue.EnableInClassList("token-level-value--minimal", badgeModifier == "token-level-value--minimal");
                _tokenLevelValue.EnableInClassList("token-level-value--standard", badgeModifier == "token-level-value--standard");
                _tokenLevelValue.EnableInClassList("token-level-value--full", badgeModifier == "token-level-value--full");
                _tokenLevelValue.EnableInClassList("token-level-value--maximum", badgeModifier == "token-level-value--maximum");
                _tokenLevelValue.EnableInClassList("token-level-value--custom", badgeModifier == "token-level-value--custom");

                bool isDynamic = !isCustom && (_pointerActive || !CodexMotionSettled(_motion));
                if (isDynamic)
                {
                    _tokenLevelValue.style.color = new StyleColor(CodexValueColorFor(_motion.X, IsLightTheme()));
                }
                else
                {
                    _tokenLevelValue.style.color = StyleKeyword.Null;
                }
            }

            _tokenLevelScaleMinimal?.EnableInClassList("token-level-scale__label--active", !isCustom && shownTier == 0);
            _tokenLevelScaleStandard?.EnableInClassList("token-level-scale__label--active", !isCustom && shownTier == 1);
            _tokenLevelScaleFull?.EnableInClassList("token-level-scale__label--active", !isCustom && shownTier == 2);
            _tokenLevelScaleMaximum?.EnableInClassList("token-level-scale__label--active", !isCustom && shownTier == 3);

            _tokenLevelScaleMinimal?.EnableInClassList("token-level-scale__label--minimal", true);
            _tokenLevelScaleStandard?.EnableInClassList("token-level-scale__label--standard", true);
            _tokenLevelScaleFull?.EnableInClassList("token-level-scale__label--full", true);
            _tokenLevelScaleMaximum?.EnableInClassList("token-level-scale__label--maximum", true);
        }

        private void MarkInteraction()
        {
            _lastInteractionTime = EditorApplication.timeSinceStartup;
        }

        private bool ShouldAnimateNow()
        {
            if (_disposed || _root.panel == null || _tokenLevelTrack == null || _isResizing || _effectPausedForResize)
                return false;

            if (_tokenLevelTrack.resolvedStyle.display == DisplayStyle.None)
                return false;

            if (!CodexMotionSettled(_motion))
                return true;

            bool isCustom = !_pointerActive && SkillsTokenLevel.Current == TokenLevel.Custom;
            if (isCustom || CodexEnergyFor(_motion.X) <= 0.001f)
                return false;

            double now = EditorApplication.timeSinceStartup;
            return EditorApplication.isFocused || _isHovered || _pointerActive || (now - _lastInteractionTime < IdleGraceSeconds);
        }

        private void EnsureAnimationState()
        {
            if (ShouldAnimateNow())
            {
                if (_animationItem == null)
                {
                    _lastAnimTimestamp = EditorApplication.timeSinceStartup;
                    _animationItem = EditorUiScheduler.RepeatSafe(_root, AnimationIntervalMs, OnAnimationTick);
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

        private void OnAnimationTick()
        {
            if (!ShouldAnimateNow())
            {
                _animationItem?.Pause();
                return;
            }

            double now = EditorApplication.timeSinceStartup;
            float dt = Mathf.Clamp((float)(now - _lastAnimTimestamp), 0.001f, 0.05f);
            _lastAnimTimestamp = now;

            bool wasMoving = !CodexMotionSettled(_motion);
            if (wasMoving)
            {
                CodexMotionStep(ref _motion, dt);
                UpdatePreviewVisuals();
            }

            bool isCustom = !_pointerActive && SkillsTokenLevel.Current == TokenLevel.Custom;
            float energy = isCustom ? 0f : CodexEnergyFor(_motion.X);
            if (energy > 0.001f)
            {
                _animTime += dt;
                _starFlowTime += dt * CodexSpeedFor(_motion.X);
            }

            _tokenLevelTrack?.MarkDirtyRepaint();

            if (!ShouldAnimateNow())
                _animationItem?.Pause();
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

            var painter = mgc.painter2D;
            bool isLight = IsLightTheme();
            bool isCustom = !_pointerActive && SkillsTokenLevel.Current == TokenLevel.Custom;
            float pct = CodexClamp01(_motion.X);
            float energy = isCustom ? 0f : CodexEnergyFor(pct);
            int displayTier = _isDragging
                ? CodexIndexFromPct(pct, TierCount)
                : (_pointerActive ? _snapTargetTier : (isCustom ? -1 : _snapTargetTier));

            GetCapsuleGeometry(rect, out float xCenterLeft, out float xCenterRight, out float travel, out float cy, out float r);
            float capsuleLeft = xCenterLeft - r;
            float knobX = xCenterLeft + pct * travel;
            float straightW = Mathf.Max(0f, knobX - xCenterLeft);

            // Layer 2 (behind slot): Concentric soft multi-ring purple outer glow
            if (energy > 0.001f)
                DrawTrackGlow(painter, xCenterLeft, xCenterRight, cy, r, energy, isLight);

            // Layer 1: Track slot + crisp pill outline
            DrawTrackSlot(painter, xCenterLeft, xCenterRight, cy, r, isLight);

            // Layer 3: Base fill + high-energy violet overlay + angled sweep
            DrawFilledCapsule(painter, capsuleLeft, xCenterLeft, cy, r, knobX, pct, energy, isCustom, straightW);

            // Layer 4: 22 low-discrepancy drifting star particles
            if (energy > 0.001f)
                DrawStarfield(painter, capsuleLeft, xCenterLeft, cy, r, knobX, pct, energy, isLight);

            // Layer 5: 3px tick dots & 28x28 pure white knob
            DrawTicksAndKnob(painter, xCenterLeft, travel, cy, r, knobX, displayTier, isCustom, isLight);
        }

        private static void DrawTrackGlow(
            Painter2D painter,
            float xCenterLeft,
            float xCenterRight,
            float cy,
            float r,
            float energy,
            bool isLight)
        {
            const int glowRings = 5;
            float maxSpread = energy * 9.5f;
            float baseAlpha = energy * (isLight ? 0.16f : 0.22f);

            for (int ring = glowRings - 1; ring >= 0; ring--)
            {
                float t = (ring + 0.5f) / glowRings;
                float expand = t * maxSpread;
                float falloff = (1f - t) * (1f - t);
                float alpha = baseAlpha * falloff;
                if (alpha <= 0.004f) continue;

                painter.strokeColor = new Color(168f / 255f, 85f / 255f, 247f / 255f, alpha);
                painter.lineWidth = Mathf.Max(1.8f, maxSpread * 0.42f);
                painter.BeginPath();
                painter.Arc(new Vector2(xCenterLeft, cy), r + expand, 90f, 270f);
                painter.Arc(new Vector2(xCenterRight, cy), r + expand, 270f, 450f);
                painter.ClosePath();
                painter.Stroke();
            }
        }

        private static void DrawTrackSlot(
            Painter2D painter,
            float xCenterLeft,
            float xCenterRight,
            float cy,
            float r,
            bool isLight)
        {
            painter.fillColor = isLight
                ? new Color(15f / 255f, 17f / 255f, 21f / 255f, 0.08f)
                : new Color(1f, 1f, 1f, 0.10f);

            painter.BeginPath();
            painter.Arc(new Vector2(xCenterLeft, cy), r, 90f, 270f);
            painter.Arc(new Vector2(xCenterRight, cy), r, 270f, 450f);
            painter.ClosePath();
            painter.Fill();

            painter.strokeColor = isLight
                ? new Color(15f / 255f, 17f / 255f, 21f / 255f, 0.12f)
                : new Color(1f, 1f, 1f, 0.10f);
            painter.lineWidth = 1f;
            painter.BeginPath();
            painter.Arc(new Vector2(xCenterLeft, cy), r, 90f, 270f);
            painter.Arc(new Vector2(xCenterRight, cy), r, 270f, 450f);
            painter.ClosePath();
            painter.Stroke();
        }

        private void DrawFilledCapsule(
            Painter2D painter,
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
            if (isCustom || energy <= 0.001f)
            {
                painter.fillColor = isCustom ? CodexCustomFill : CodexBlue;
                painter.BeginPath();
                painter.Arc(new Vector2(xCenterLeft, cy), r, 90f, 270f);
                if (straightW > 0.01f)
                {
                    painter.LineTo(new Vector2(knobX, cy - r));
                    painter.LineTo(new Vector2(knobX, cy + r));
                }
                painter.ClosePath();
                painter.Fill();
                return;
            }

            float fillW = Mathf.Max(1f, knobX - capsuleLeft);

            // Left semicircular cap
            float capU = Mathf.Clamp01((r * 0.5f) / fillW);
            painter.fillColor = EvaluateCombinedFillColor(capU, pct, energy);
            painter.BeginPath();
            painter.Arc(new Vector2(xCenterLeft, cy), r, 90f, 270f);
            painter.ClosePath();
            painter.Fill();

            // Straight fill slices bounded strictly by GetMaximumTrackHorizontalSliceCount
            if (straightW > 0.01f)
            {
                int xSlices = GetMaximumTrackHorizontalSliceCount(straightW);
                float sliceW = straightW / xSlices;
                float yTop = cy - r;
                float yBot = cy + r;

                for (int i = 0; i < xSlices; i++)
                {
                    float x0 = xCenterLeft + i * sliceW;
                    float x1 = (i == xSlices - 1) ? knobX : x0 + sliceW + 0.5f;
                    float u = Mathf.Clamp01(((x0 + x1) * 0.5f - capsuleLeft) / fillW);

                    painter.fillColor = EvaluateCombinedFillColor(u, pct, energy);
                    painter.BeginPath();
                    painter.MoveTo(new Vector2(x0, yTop));
                    painter.LineTo(new Vector2(x1, yTop));
                    painter.LineTo(new Vector2(x1, yBot));
                    painter.LineTo(new Vector2(x0, yBot));
                    painter.ClosePath();
                    painter.Fill();
                }
            }

            // Angled 100deg light sweep gliding right-to-left over 2.4s
            DrawAngledSweep(painter, capsuleLeft, xCenterLeft, cy, r, knobX, fillW, energy);
        }

        private void DrawAngledSweep(
            Painter2D painter,
            float capsuleLeft,
            float xCenterLeft,
            float cy,
            float r,
            float knobX,
            float fillW,
            float energy)
        {
            const float sweepPeriod = 2.4f;
            const int sweepBands = 7;
            const int verticalSegments = 4;
            const float tan10Deg = 0.176327f;

            float cycle = Mathf.Repeat(_animTime / sweepPeriod, 1f);
            float centerX = capsuleLeft + (1.5f - 2.0f * cycle) * fillW;
            float halfW = 0.32f * fillW;
            float tilt = r * tan10Deg;

            if (centerX + halfW + tilt <= capsuleLeft || centerX - halfW - tilt >= knobX)
                return;

            float yTop = cy - r;
            float height = 2f * r;

            for (int b = 0; b < sweepBands; b++)
            {
                float f0 = -1f + 2f * b / sweepBands;
                float f1 = -1f + 2f * (b + 1) / sweepBands;
                float fMid = 0.5f * (f0 + f1);
                float bell = 0.5f * (1f + Mathf.Cos(fMid * Mathf.PI));
                float alpha = energy * 0.30f * bell;
                if (alpha <= 0.005f) continue;

                float xTop0 = centerX + f0 * halfW + tilt;
                float xTop1 = centerX + f1 * halfW + tilt;
                float xBot0 = centerX + f0 * halfW - tilt;
                float xBot1 = centerX + f1 * halfW - tilt;

                bool anyVisible = false;
                for (int s = 0; s <= verticalSegments; s++)
                {
                    float ty = s / (float)verticalSegments;
                    float y = yTop + ty * height;
                    float dy = y - cy;
                    float minX = xCenterLeft - Mathf.Sqrt(Mathf.Max(0f, r * r - dy * dy));
                    float lx = Mathf.Clamp(Mathf.Lerp(xTop0, xBot0, ty), minX, knobX);
                    float rx = Mathf.Clamp(Mathf.Lerp(xTop1, xBot1, ty), minX, knobX);
                    if (rx - lx > 0.25f)
                    {
                        anyVisible = true;
                        break;
                    }
                }
                if (!anyVisible) continue;

                painter.fillColor = new Color(1f, 1f, 1f, alpha);
                painter.BeginPath();
                for (int s = 0; s <= verticalSegments; s++)
                {
                    float ty = s / (float)verticalSegments;
                    float y = yTop + ty * height;
                    float dy = y - cy;
                    float minX = xCenterLeft - Mathf.Sqrt(Mathf.Max(0f, r * r - dy * dy));
                    float lx = Mathf.Clamp(Mathf.Lerp(xTop0, xBot0, ty), minX, knobX);
                    if (s == 0)
                        painter.MoveTo(new Vector2(lx, y));
                    else
                        painter.LineTo(new Vector2(lx, y));
                }
                for (int s = verticalSegments; s >= 0; s--)
                {
                    float ty = s / (float)verticalSegments;
                    float y = yTop + ty * height;
                    float dy = y - cy;
                    float minX = xCenterLeft - Mathf.Sqrt(Mathf.Max(0f, r * r - dy * dy));
                    float rx = Mathf.Clamp(Mathf.Lerp(xTop1, xBot1, ty), minX, knobX);
                    painter.LineTo(new Vector2(rx, y));
                }
                painter.ClosePath();
                painter.Fill();
            }
        }

        private void DrawStarfield(
            Painter2D painter,
            float capsuleLeft,
            float xCenterLeft,
            float cy,
            float r,
            float knobX,
            float pct,
            float energy,
            bool isLight)
        {
            float layerOpacity = CodexStarLayerOpacityFor(pct);
            float progress = CodexStarProgressFor(pct, TierCount);
            float glow = 0.45f + 0.55f * progress;
            float yTop = cy - r;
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
                Vector2 pos = new Vector2(px, py);

                painter.fillColor = isLight
                    ? new Color(1f, 1f, 1f, alpha * 0.45f)
                    : new Color(216f / 255f, 180f / 255f, 254f / 255f, alpha * 0.35f);
                painter.BeginPath();
                painter.Arc(pos, radius + 1.6f, 0f, 360f);
                painter.Fill();

                painter.fillColor = isLight
                    ? new Color(1f, 1f, 1f, alpha * 0.98f)
                    : new Color(245f / 255f, 243f / 255f, 1f, alpha * 0.95f);
                painter.BeginPath();
                painter.Arc(pos, radius, 0f, 360f);
                painter.Fill();
            }
        }

        private void DrawTicksAndKnob(
            Painter2D painter,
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

                bool reached = !isCustom && i <= displayTier;
                if (reached)
                    painter.fillColor = new Color(1f, 1f, 1f, 0.55f);
                else if (isLight)
                    painter.fillColor = new Color(15f / 255f, 17f / 255f, 21f / 255f, 0.26f);
                else
                    painter.fillColor = new Color(1f, 1f, 1f, 0.28f);

                painter.BeginPath();
                painter.Arc(new Vector2(tickX, cy), 1.5f, 0f, 360f);
                painter.Fill();
            }

            // 28x28 pure white knob centered at (knobX, cy)
            float scale = (_isDragging || _isHovered) ? 1.04f : 1.0f;
            float knobR = r * scale;
            Vector2 knobCenter = new Vector2(knobX, cy);

            // Multi-layer soft drop shadow
            painter.fillColor = new Color(0f, 0f, 0f, isLight ? 0.14f : 0.20f);
            painter.BeginPath();
            painter.Arc(knobCenter + new Vector2(0f, 1.5f), knobR + 2.0f, 0f, 360f);
            painter.Fill();

            painter.fillColor = new Color(0f, 0f, 0f, isLight ? 0.18f : 0.28f);
            painter.BeginPath();
            painter.Arc(knobCenter + new Vector2(0f, 1.0f), knobR + 0.8f, 0f, 360f);
            painter.Fill();

            // Pure #FFFFFF circle
            painter.fillColor = Color.white;
            painter.BeginPath();
            painter.Arc(knobCenter, knobR, 0f, 360f);
            painter.Fill();

            // Subtle crisp ring so the white knob pops cleanly on both dark & light themes
            painter.strokeColor = new Color(0f, 0f, 0f, isLight ? 0.14f : 0.08f);
            painter.lineWidth = 0.8f;
            painter.BeginPath();
            painter.Arc(knobCenter, knobR, 0f, 360f);
            painter.Stroke();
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
            if (t <= CodexEnergyStart)
                return CodexBlue;

            if (t <= CodexEnergyEnd)
            {
                float k = (t - CodexEnergyStart) / (CodexEnergyEnd - CodexEnergyStart);
                Color endCol = Color.Lerp(CodexBlue, CodexViolet, k);
                return Color.Lerp(CodexBlue, endCol, u);
            }

            float k3 = (t - CodexEnergyEnd) / (1f - CodexEnergyEnd);
            float midU = 1f - 0.5f * k3;
            Color deepEnd = Color.Lerp(CodexViolet, CodexDeep, k3);
            if (u <= midU)
                return Color.Lerp(CodexBlue, CodexViolet, midU > 0.001f ? u / midU : 1f);
            return Color.Lerp(CodexViolet, deepEnd, (u - midU) / Mathf.Max(0.001f, 1f - midU));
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
            if (t <= CodexEnergyStart) return CodexBlue32;
            if (t <= CodexEnergyEnd)
            {
                return CodexMixColor(
                    CodexBlue32,
                    CodexViolet32,
                    (t - CodexEnergyStart) / (CodexEnergyEnd - CodexEnergyStart));
            }
            return CodexMixColor(
                CodexViolet32,
                CodexDeep32,
                (t - CodexEnergyEnd) / (1f - CodexEnergyEnd));
        }

        internal static Color32 CodexValueColorFor(float pct, bool isLight = false)
        {
            float energy = CodexEnergyFor(pct);
            if (isLight)
            {
                Color c = Color.Lerp(CodexLightBlue, CodexLightTextViolet, energy);
                return (Color32)c;
            }
            return CodexMixColor(CodexBlue32, CodexTextViolet32, energy);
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
            float anchor = count > 1 ? CodexPctFromIndex(1, count) : 0f;
            float span = 1f - anchor;
            return span > 1e-6f ? CodexClamp01((CodexClamp01(pct) - anchor) / span) : CodexClamp01(pct);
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
        }
    }
}

// Producer:Betsy
