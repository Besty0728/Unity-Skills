using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnitySkills
{
    public sealed partial class TokenLevelSliderWidget
    {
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

        internal void AdvanceAnimationClocksForTest(float dt, float pct)
        {
            _animTime += dt;
            _starFlowTime += dt * CodexSpeedFor(pct);
        }
    }
}

// Producer:Betsy
