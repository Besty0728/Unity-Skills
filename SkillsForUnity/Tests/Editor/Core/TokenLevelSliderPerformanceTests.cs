using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Regression coverage for issue #60, zero-GC MeshWriteData rendering budget, 60fps cadence,
    /// and deterministic unit tests for the hybrid semantic + Codex Maximum slider
    /// (particle spacing/bounds, energy/speed piecewise curves, brake-prediction motion, and color stops).
    /// </summary>
    [TestFixture]
    public class TokenLevelSliderPerformanceTests
    {
        private TokenLevelSliderWidget _widget;
        private TokenLevelSettings _savedTokenSettings;
        private bool _hasSavedTokenSettings;

        [SetUp]
        public void SetUp()
        {
            _savedTokenSettings = SkillsTokenLevel.CurrentSettings;
            _hasSavedTokenSettings = true;
        }

        [TearDown]
        public void TearDown()
        {
            _widget?.Dispose();
            _widget = null;
            if (_hasSavedTokenSettings)
            {
                SkillsTokenLevel.ApplySettings(_savedTokenSettings);
                _hasSavedTokenSettings = false;
            }
        }

        [Test]
        public void MaximumTrackHorizontalSlices_ScaleWithWidthAndStayBounded()
        {
            Assert.That(TokenLevelSliderWidget.GetMaximumTrackHorizontalSliceCount(0f), Is.EqualTo(0));
            Assert.That(TokenLevelSliderWidget.GetMaximumTrackHorizontalSliceCount(1f), Is.EqualTo(4));
            Assert.That(TokenLevelSliderWidget.GetMaximumTrackHorizontalSliceCount(120f), Is.EqualTo(10));
            Assert.That(TokenLevelSliderWidget.GetMaximumTrackHorizontalSliceCount(10_000f), Is.EqualTo(24));
        }

        [Test]
        public void AnimationIntervalMs_RunsAtNativePanelCadenceViaAnimateVisual()
        {
            Assert.That(TokenLevelSliderWidget.AnimationIntervalMs, Is.EqualTo(1));
        }

        [Test]
        public void EditorUiScheduler_AnimateVisual_AutoPausesWhenCallbackReturnsFalse()
        {
            var el = new VisualElement();
            int calls = 0;
            var item = EditorUiScheduler.AnimateVisual(el, () =>
            {
                calls++;
                return false;
            }, TokenLevelSliderWidget.AnimationIntervalMs);

            Assert.That(item, Is.Not.Null);
            Assert.That(calls, Is.EqualTo(0));
            item.Pause();
        }

        [Test]
        public void BuildSliderMesh_CoversAllTiersWithinBudget_WithZeroPerFrameAllocations()
        {
            var root = new VisualElement();
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                "Packages/com.besty.unity-skills/Editor/UI/Tabs/SkillsTab.uxml");
            uxml?.CloneTree(root);

            _widget = new TokenLevelSliderWidget(root);

            var vertsField = typeof(TokenLevelSliderWidget).GetField("_scratchVertices", BindingFlags.NonPublic | BindingFlags.Instance);
            var indicesField = typeof(TokenLevelSliderWidget).GetField("_scratchIndices", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(vertsField, Is.Not.Null);
            Assert.That(indicesField, Is.Not.Null);

            var initialVertsRef = vertsField.GetValue(_widget);
            var initialIndicesRef = indicesField.GetValue(_widget);
            var rect = new Rect(0f, 0f, 420f, 48f);

            // Check every visual state: Minimal, Standard, Full, Maximum, Custom
            float[] pcts = { 0f, 1f / 3f, 2f / 3f, 1f, 2f / 3f };
            bool[] customs = { false, false, false, false, true };
            int[] tiers = { 0, 1, 2, 3, -1 };

            for (int i = 0; i < pcts.Length; i++)
            {
                float energy = customs[i] ? 0f : TokenLevelSliderWidget.CodexEnergyFor(pcts[i]);
                _widget.BuildSliderMesh(rect, isLight: false, customs[i], pcts[i], energy, tiers[i],
                    out int vCount, out int iCount);

                Assert.That(vCount, Is.GreaterThan(0).And.LessThanOrEqualTo(TokenLevelSliderWidget.MaxVertexBudget));
                Assert.That(iCount, Is.GreaterThan(0).And.LessThanOrEqualTo(TokenLevelSliderWidget.MaxIndexBudget));
                Assert.That(iCount % 3, Is.EqualTo(0), "Index count must be a multiple of 3 triangles.");

                var indices = (ushort[])indicesField.GetValue(_widget);
                for (int k = 0; k < iCount; k++)
                    Assert.That(indices[k], Is.LessThan((ushort)vCount), $"Index {k} out of vertex bounds.");
            }

            // Warm up and verify 240 consecutive Maximum energized frames reuse scratch buffers with 0 GC growth
            _widget.BuildSliderMesh(rect, isLight: false, isCustom: false, 1f, 1f, 3, out _, out _);

            int peakVerts = 0;
            int peakIndices = 0;
            int minVerts = int.MaxValue;
            int minIndices = int.MaxValue;
            const int benchmarkFrames = 240;

            var sw = new System.Diagnostics.Stopwatch();
            sw.Start();
            for (int frame = 0; frame < benchmarkFrames; frame++)
            {
                _widget.AdvanceAnimationClocksForTest(1f / 60f, 1f);
                _widget.BuildSliderMesh(rect, isLight: false, isCustom: false, 1f, 1f, 3,
                    out int maxVerts, out int maxIndices);
                if (maxVerts > peakVerts) peakVerts = maxVerts;
                if (maxIndices > peakIndices) peakIndices = maxIndices;
                if (maxVerts < minVerts) minVerts = maxVerts;
                if (maxIndices < minIndices) minIndices = maxIndices;
            }
            sw.Stop();

            double avgMsPerFrame = sw.Elapsed.TotalMilliseconds / benchmarkFrames;
            TestContext.Out.WriteLine(
                $"[SliderPerf] Maximum 240-frame avg={avgMsPerFrame:F4} ms/frame | verts={minVerts}..{peakVerts} | indices={minIndices}..{peakIndices}");

            // Strict thread-exact zero-GC-allocation assertion on BuildSliderMesh across 240 frames
            Assert.That(() =>
            {
                for (int frame = 0; frame < benchmarkFrames; frame++)
                {
                    _widget.AdvanceAnimationClocksForTest(1f / 60f, 1f);
                    _widget.BuildSliderMesh(rect, isLight: false, isCustom: false, 1f, 1f, 3, out _, out _);
                }
            }, new NUnit.Framework.Constraints.NotConstraint(
                new UnityEngine.TestTools.Constraints.AllocatingGCMemoryConstraint()));

            Assert.That(vertsField.GetValue(_widget), Is.SameAs(initialVertsRef));
            Assert.That(indicesField.GetValue(_widget), Is.SameAs(initialIndicesRef));
            Assert.That(peakVerts, Is.LessThanOrEqualTo(1500));
            Assert.That(peakIndices, Is.LessThanOrEqualTo(4500));
            Assert.That(avgMsPerFrame, Is.LessThan(1.0));
        }

        [Test]
        public void CodexBuildParticles_HasExpectedCount_ValidRange_AndMinVerticalSlotSpacing()
        {
            var particles = TokenLevelSliderWidget.CodexBuildParticles(TokenLevelSliderWidget.CodexStarCount);
            Assert.That(particles, Is.Not.Null);
            Assert.That(particles.Length, Is.EqualTo(22));

            int[] orderByPhase = new int[particles.Length];
            for (int i = 0; i < particles.Length; i++)
            {
                orderByPhase[i] = i;
                Assert.That(particles[i].Phase, Is.GreaterThanOrEqualTo(0f).And.LessThan(1f));
                Assert.That(particles[i].Y, Is.GreaterThanOrEqualTo(8f).And.LessThanOrEqualTo(92f));
                Assert.That(particles[i].Duration, Is.InRange(1.84f, 2.16f));
                Assert.That(particles[i].Brightness, Is.InRange(0.5f, 1.0f));
            }

            Array.Sort(orderByPhase, (a, b) => particles[a].Phase.CompareTo(particles[b].Phase));

            for (int k = 1; k < orderByPhase.Length; k++)
            {
                int prevSlot = Mathf.RoundToInt((particles[orderByPhase[k - 1]].Y - 8f) / 84f * 21f);
                int currSlot = Mathf.RoundToInt((particles[orderByPhase[k]].Y - 8f) / 84f * 21f);
                Assert.That(Math.Abs(currSlot - prevSlot),
                    Is.GreaterThanOrEqualTo(TokenLevelSliderWidget.CodexMinHeightSlots),
                    $"Adjacent phase particles {k - 1} and {k} violated minimum vertical slot spacing.");
            }
        }

        [Test]
        public void CodexEnergyAndSpeed_FollowPiecewiseCurve()
        {
            Assert.That(TokenLevelSliderWidget.CodexEnergyFor(0f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexEnergyFor(1f / 3f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexEnergyFor(2f / 3f), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexEnergyFor(5f / 6f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexEnergyFor(1f), Is.EqualTo(1f).Within(1e-5f));

            Assert.That(TokenLevelSliderWidget.CodexStarProgressFor(2f / 3f, TokenLevelSliderWidget.TierCount), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexStarProgressFor(1f, TokenLevelSliderWidget.TierCount), Is.EqualTo(1f).Within(1e-5f));

            Assert.That(TokenLevelSliderWidget.CodexSpeedFor(0f), Is.EqualTo(0.55f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexSpeedFor(1f / 3f), Is.EqualTo(0.55f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexSpeedFor(2f / 3f), Is.EqualTo(1.0f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexSpeedFor(1f), Is.EqualTo(2.0f).Within(1e-5f));
        }

        [Test]
        public void CodexMotionStep_ConvergesWithoutOvershoot()
        {
            AssertConvergesWithoutOvershoot(0f, 1f);
            AssertConvergesWithoutOvershoot(1f, 0f);
            AssertConvergesWithoutOvershoot(0f, 2f / 3f);
            AssertConvergesWithoutOvershoot(1f / 3f, 2f / 3f);
        }

        [Test]
        public void CodexFillAndValueColors_MatchReferenceStops()
        {
            Color32 minColor = TokenLevelSliderWidget.CodexFillColorFor(0f);
            Color32 stdColor = TokenLevelSliderWidget.CodexFillColorFor(1f / 3f);
            Color32 fullColor = TokenLevelSliderWidget.CodexFillColorFor(2f / 3f);
            Color32 maxColor = TokenLevelSliderWidget.CodexFillColorFor(1f);

            Assert.That(((int)minColor.r, (int)minColor.g, (int)minColor.b), Is.EqualTo((16, 185, 129)));
            Assert.That(((int)stdColor.r, (int)stdColor.g, (int)stdColor.b), Is.EqualTo((56, 189, 248)));
            Assert.That(((int)fullColor.r, (int)fullColor.g, (int)fullColor.b), Is.EqualTo((251, 146, 60)));
            Assert.That(((int)maxColor.r, (int)maxColor.g, (int)maxColor.b), Is.EqualTo((147, 51, 234)));

            Color32 valMin = TokenLevelSliderWidget.CodexValueColorFor(0f);
            Color32 valStd = TokenLevelSliderWidget.CodexValueColorFor(1f / 3f);
            Color32 valFull = TokenLevelSliderWidget.CodexValueColorFor(2f / 3f);
            Color32 valMaxDark = TokenLevelSliderWidget.CodexValueColorFor(1f, isLight: false);
            Color32 valMaxLight = TokenLevelSliderWidget.CodexValueColorFor(1f, isLight: true);

            Assert.That(((int)valMin.r, (int)valMin.g, (int)valMin.b), Is.EqualTo((16, 185, 129)));
            Assert.That(((int)valStd.r, (int)valStd.g, (int)valStd.b), Is.EqualTo((56, 189, 248)));
            Assert.That(((int)valFull.r, (int)valFull.g, (int)valFull.b), Is.EqualTo((251, 146, 60)));
            Assert.That(((int)valMaxDark.r, (int)valMaxDark.g, (int)valMaxDark.b), Is.EqualTo((168, 85, 247)));
            Assert.That(((int)valMaxLight.r, (int)valMaxLight.g, (int)valMaxLight.b), Is.EqualTo((124, 58, 237)));
        }

        [Test]
        public void MaximumAnimation_AutoStopsAfterIdleGraceWindow_AndResumesOnHoverOrInteraction()
        {
            var root = new VisualElement();
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                "Packages/com.besty.unity-skills/Editor/UI/Tabs/SkillsTab.uxml");
            uxml?.CloneTree(root);

            SkillsTokenLevel.TryApplyPreset(TokenLevel.Maximum);
            _widget = new TokenLevelSliderWidget(root);

            var animTimeField = typeof(TokenLevelSliderWidget).GetField("_animTime", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(animTimeField, Is.Not.Null);

            _widget.MarkInteractionAtForTest(100.0);
            Assert.That(_widget.ShouldAnimateAt(100.5, ignorePanelAttach: true), Is.True);
            Assert.That(_widget.OnAnimationTickAt(100.016, ignorePanelAttach: true), Is.True);
            float t1 = (float)animTimeField.GetValue(_widget);
            Assert.That(t1, Is.GreaterThan(0f));

            Assert.That(_widget.OnAnimationTickAt(103.900, ignorePanelAttach: true), Is.True);
            float t2 = (float)animTimeField.GetValue(_widget);
            Assert.That(t2, Is.GreaterThan(t1));

            // After 4.0s idle grace window with no hover/drag/motion, animation automatically stops.
            Assert.That(_widget.ShouldAnimateAt(104.050, ignorePanelAttach: true), Is.False);
            Assert.That(_widget.OnAnimationTickAt(104.050, ignorePanelAttach: true), Is.False);
            float tStopped = (float)animTimeField.GetValue(_widget);
            Assert.That(tStopped, Is.EqualTo(t2).Within(1e-6f));

            // Hovering immediately wakes the 60fps animation back up.
            _widget.SetHoveredForTest(true);
            Assert.That(_widget.ShouldAnimateAt(110.000, ignorePanelAttach: true), Is.True);
            Assert.That(_widget.OnAnimationTickAt(110.016, ignorePanelAttach: true), Is.True);
            float tHover = (float)animTimeField.GetValue(_widget);
            Assert.That(tHover, Is.GreaterThan(tStopped));

            // Leaving hover after grace window stops animation again.
            _widget.SetHoveredForTest(false);
            Assert.That(_widget.ShouldAnimateAt(110.050, ignorePanelAttach: true), Is.False);
            Assert.That(_widget.OnAnimationTickAt(110.050, ignorePanelAttach: true), Is.False);

            // External preset switch / interaction wakes animation for a fresh 4s window, then settles.
            _widget.MarkInteractionAtForTest(112.0);
            Assert.That(_widget.ShouldAnimateAt(112.500, ignorePanelAttach: true), Is.True);
            Assert.That(_widget.OnAnimationTickAt(112.516, ignorePanelAttach: true), Is.True);
            Assert.That(_widget.ShouldAnimateAt(116.050, ignorePanelAttach: true), Is.False);
        }

        [Test]
        public void CustomState_UsesSampledVibrantBlueFillAndLightBlueTicks_WithZeroEnergy()
        {
            Assert.That(((int)TokenLevelSliderWidget.CodexCustomFill32.r, (int)TokenLevelSliderWidget.CodexCustomFill32.g, (int)TokenLevelSliderWidget.CodexCustomFill32.b),
                Is.EqualTo((2, 133, 255)));
            Assert.That(((int)TokenLevelSliderWidget.CodexCustomTick32.r, (int)TokenLevelSliderWidget.CodexCustomTick32.g, (int)TokenLevelSliderWidget.CodexCustomTick32.b),
                Is.EqualTo((101, 169, 255)));

            var root = new VisualElement();
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(
                "Packages/com.besty.unity-skills/Editor/UI/Tabs/SkillsTab.uxml");
            uxml?.CloneTree(root);

            // Switch to a Custom combination (Full profile + AutoTruncate + non-preset page size)
            SkillsTokenLevel.ApplySettings(new TokenLevelSettings(SurfaceProfileKind.Full, true, 15));
            Assert.That(SkillsTokenLevel.Current, Is.EqualTo(TokenLevel.Custom));

            _widget = new TokenLevelSliderWidget(root);
            _widget.MarkInteractionAtForTest(200.0);
            Assert.That(_widget.ShouldAnimateAt(200.1, ignorePanelAttach: true), Is.False,
                "Custom state must have zero animation energy and zero idle ticks.");

            var vertsField = typeof(TokenLevelSliderWidget).GetField("_scratchVertices", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.That(vertsField, Is.Not.Null);

            _widget.BuildSliderMesh(new Rect(0f, 0f, 420f, 48f), isLight: false, isCustom: true, 2f / 3f, 0f, -1,
                out int vCount, out _);

            var verts = (Vertex[])vertsField.GetValue(_widget);
            bool sawCustomFillBlue = false;
            bool sawCustomTickLightBlue = false;
            for (int i = 0; i < vCount; i++)
            {
                Color32 t = verts[i].tint;
                if (t.r == 2 && t.g == 133 && t.b == 255 && t.a == 255)
                    sawCustomFillBlue = true;
                if (t.r == 101 && t.g == 169 && t.b == 255 && t.a == 255)
                    sawCustomTickLightBlue = true;
            }

            Assert.That(sawCustomFillBlue, Is.True, "Custom fill pill must use sampled #0285FF blue.");
            Assert.That(sawCustomTickLightBlue, Is.True, "Reached ticks inside Custom fill must use sampled #65A9FF light blue.");
        }

        private static void AssertConvergesWithoutOvershoot(float start, float target)
        {
            var state = new TokenLevelSliderWidget.CodexMotionState
            {
                X = start,
                V = 0f,
                A = 0f,
                Target = target,
            };

            bool increasing = target >= start;
            float prevX = start;
            const float dt = 1f / 60f;

            for (int frame = 0; frame < 300; frame++)
            {
                if (TokenLevelSliderWidget.CodexMotionSettled(in state))
                    break;

                TokenLevelSliderWidget.CodexMotionStep(ref state, dt);

                if (increasing)
                {
                    Assert.That(state.X, Is.GreaterThanOrEqualTo(prevX - 1e-6f));
                    Assert.That(state.X, Is.LessThanOrEqualTo(target + 1e-6f));
                }
                else
                {
                    Assert.That(state.X, Is.LessThanOrEqualTo(prevX + 1e-6f));
                    Assert.That(state.X, Is.GreaterThanOrEqualTo(target - 1e-6f));
                }
                prevX = state.X;
            }

            Assert.That(TokenLevelSliderWidget.CodexMotionSettled(in state), Is.True,
                $"Motion from {start} to {target} did not settle within 300 frames.");
            Assert.That(state.X, Is.EqualTo(target).Within(1e-5f));
            Assert.That(state.V, Is.EqualTo(0f).Within(1e-5f));
        }
    }
}

// Producer:Betsy
