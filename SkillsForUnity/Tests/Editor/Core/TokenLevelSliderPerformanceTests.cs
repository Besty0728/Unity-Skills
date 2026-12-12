using System;
using NUnit.Framework;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Regression coverage for issue #60 and deterministic unit tests for the Codex slider port
    /// (particle spacing/bounds, energy/speed piecewise curves, brake-prediction motion, and color stops).
    /// </summary>
    [TestFixture]
    public class TokenLevelSliderPerformanceTests
    {
        [Test]
        public void MaximumTrackHorizontalSlices_ScaleWithWidthAndStayBounded()
        {
            Assert.That(TokenLevelSliderWidget.GetMaximumTrackHorizontalSliceCount(0f), Is.EqualTo(0));
            Assert.That(TokenLevelSliderWidget.GetMaximumTrackHorizontalSliceCount(1f), Is.EqualTo(4));
            Assert.That(TokenLevelSliderWidget.GetMaximumTrackHorizontalSliceCount(120f), Is.EqualTo(10));
            Assert.That(TokenLevelSliderWidget.GetMaximumTrackHorizontalSliceCount(10_000f), Is.EqualTo(24));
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
            Assert.That(TokenLevelSliderWidget.CodexEnergyFor(2f / 3f), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(TokenLevelSliderWidget.CodexEnergyFor(1f), Is.EqualTo(1f).Within(1e-5f));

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

            Assert.That(((int)minColor.r, (int)minColor.g, (int)minColor.b), Is.EqualTo((77, 147, 248)));
            Assert.That(((int)stdColor.r, (int)stdColor.g, (int)stdColor.b), Is.EqualTo((77, 147, 248)));
            Assert.That(((int)fullColor.r, (int)fullColor.g, (int)fullColor.b), Is.EqualTo((147, 51, 234)));
            Assert.That(((int)maxColor.r, (int)maxColor.g, (int)maxColor.b), Is.EqualTo((76, 29, 149)));

            Color32 valMin = TokenLevelSliderWidget.CodexValueColorFor(0f);
            Color32 valMax = TokenLevelSliderWidget.CodexValueColorFor(1f);
            Assert.That(((int)valMin.r, (int)valMin.g, (int)valMin.b), Is.EqualTo((77, 147, 248)));
            Assert.That(((int)valMax.r, (int)valMax.g, (int)valMax.b), Is.EqualTo((139, 92, 246)));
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
