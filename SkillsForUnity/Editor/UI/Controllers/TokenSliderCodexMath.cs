using System;
using UnityEngine;

namespace UnitySkills
{
    /// <summary>
    /// Pure, UI-independent math, color palette, trig LUT, low-discrepancy particle distribution,
    /// and brake-prediction motion controller for the Codex-style token level slider.
    /// </summary>
    internal static class TokenSliderCodexMath
    {
        internal const int TierCount = 4;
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

        internal const float MaximumTrackSliceWidth = 12f;
        internal const int MinimumMaximumTrackHorizontalSlices = 4;
        internal const int MaximumMaximumTrackHorizontalSlices = 24;

        // UnitySkills semantic palette (Minimal -> Standard -> Full) + Codex Violet Nebula at Maximum
        internal static readonly Color32 MinimalColor32 = new Color32(16, 185, 129, 255);      // #10B981
        internal static readonly Color32 StandardColor32 = new Color32(56, 189, 248, 255);     // #38BDF8
        internal static readonly Color32 FullColor32 = new Color32(251, 146, 60, 255);         // #FB923C
        internal static readonly Color32 CodexViolet32 = new Color32(147, 51, 234, 255);       // #9333EA
        internal static readonly Color32 CodexMaxBadgeDark32 = new Color32(168, 85, 247, 255); // #A855F7
        internal static readonly Color32 CodexMaxBadgeLight32 = new Color32(124, 58, 237, 255);// #7C3AED
        internal static readonly Color32 CodexCustomFill32 = new Color32(2, 133, 255, 255);    // #0285FF
        internal static readonly Color32 CodexCustomTick32 = new Color32(101, 169, 255, 255);  // #65A9FF
        internal static readonly Color32 MinimalLight32 = new Color32(5, 150, 105, 255);       // #059669
        internal static readonly Color32 StandardLight32 = new Color32(2, 132, 199, 255);      // #0284C7
        internal static readonly Color32 FullLight32 = new Color32(234, 88, 12, 255);          // #EA580C

        internal static readonly Color MinimalColor = MinimalColor32;
        internal static readonly Color StandardColor = StandardColor32;
        internal static readonly Color FullColor = FullColor32;
        internal static readonly Color CodexViolet = CodexViolet32;
        internal static readonly Color CodexCustomFill = CodexCustomFill32;

        // 4-stop energy overlay gradient: #3b1178 (0%), #6d28d9 (30%), #9333ea (62%), #c084fc (100%)
        internal static readonly Color EnergyStop0 = new Color32(59, 17, 120, 255);
        internal static readonly Color EnergyStop1 = new Color32(109, 40, 217, 255);
        internal static readonly Color EnergyStop2 = new Color32(147, 51, 234, 255);
        internal static readonly Color EnergyStop3 = new Color32(192, 132, 252, 255);

        internal static Vector2[] BuildHalfArcTrig(int segments)
        {
            var lut = new Vector2[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                float phi = -Mathf.PI * 0.5f + Mathf.PI * (i / (float)segments);
                lut[i] = new Vector2(Mathf.Cos(phi), Mathf.Sin(phi));
            }
            return lut;
        }

        internal static Vector2[] BuildCircleTrig(int segments)
        {
            var lut = new Vector2[segments];
            for (int i = 0; i < segments; i++)
            {
                float theta = (Mathf.PI * 2f * i) / segments;
                lut[i] = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));
            }
            return lut;
        }

        /// <summary>
        /// Computes the leftmost x coordinate on a left semicircular cap of radius r centered at (xCenterLeft, cy).
        /// </summary>
        internal static float ComputeLeftCapMinX(float xCenterLeft, float cy, float r, float y)
        {
            float dy = y - cy;
            float radSq = r * r - dy * dy;
            return xCenterLeft - (radSq > 0f ? Mathf.Sqrt(radSq) : 0f);
        }

        /// <summary>
        /// Evaluates the C1 cosine bell [0..1] of the angled energy sweep at an already-clamped x position,
        /// keeping brightness continuous right up to the curved capsule boundary.
        /// </summary>
        internal static float EvaluateSweepBell(float x, float centerX, float halfW, float tiltOffset)
        {
            if (halfW <= 1e-4f) return 0f;
            float fActual = Mathf.Clamp((x - tiltOffset - centerX) / halfW, -1f, 1f);
            return 0.5f * (1f + Mathf.Cos(fActual * Mathf.PI));
        }

        internal static byte EvaluateSweepAlphaByte(float x, float centerX, float halfW, float tiltOffset, float peakAlpha)
        {
            float bell = EvaluateSweepBell(x, centerX, halfW, tiltOffset);
            return (byte)Mathf.RoundToInt(Clamp01(peakAlpha * bell) * 255f);
        }

        internal static Color EvaluateCombinedFillColor(float u, float pct, float energy)
        {
            Color baseCol = EvaluateBaseGradientColor(u, pct);
            if (energy <= 0.001f) return baseCol;
            Color energyCol = EvaluateEnergyOverlayColor(u);
            return Color.Lerp(baseCol, energyCol, energy);
        }

        internal static Color EvaluateBaseGradientColor(float u, float pct)
        {
            float t = Clamp01(pct);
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

        internal static Color EvaluateEnergyOverlayColor(float u)
        {
            if (u <= 0.30f)
                return Color.Lerp(EnergyStop0, EnergyStop1, u / 0.30f);
            if (u <= 0.62f)
                return Color.Lerp(EnergyStop1, EnergyStop2, (u - 0.30f) / 0.32f);
            return Color.Lerp(EnergyStop2, EnergyStop3, (u - 0.62f) / 0.38f);
        }

        internal static float Clamp01(float value)
        {
            if (!(value > 0f)) return 0f;
            return value > 1f ? 1f : value;
        }

        internal static float ClampAbs(float value, float limit)
        {
            if (value > limit) return limit;
            return value < -limit ? -limit : value;
        }

        internal static int IndexFromPct(float pct, int count)
        {
            if (count <= 1) return 0;
            return Mathf.Clamp(Mathf.RoundToInt(Clamp01(pct) * (count - 1)), 0, count - 1);
        }

        internal static float PctFromIndex(int index, int count)
        {
            if (count <= 0) return 0f;
            if (count == 1) return 1f;
            int safe = Mathf.Clamp(index, 0, count - 1);
            return safe / (float)(count - 1);
        }

        internal static float StarHash01(int index, int salt)
        {
            uint value = unchecked((uint)((ulong)(index + 1) * (ulong)salt * 2654435761UL));
            return ((value >> 8) % 1000U) / 1000f;
        }

        internal static void ComputeParticleLayout(
            int count,
            out float[] yValues,
            out float[] phases,
            out float[] durations,
            out float[] jitterPhases,
            out float[] brightnesses)
        {
            int total = Mathf.Max(1, count);
            float[] phaseArr = new float[total];
            int[] byPhase = new int[total];
            for (int i = 0; i < total; i++)
            {
                phaseArr[i] = (float)(((i + 1) * CodexGoldenRatio) % 1.0);
                byPhase[i] = i;
            }
            Array.Sort(byPhase, (a, b) =>
            {
                int cmp = phaseArr[a].CompareTo(phaseArr[b]);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });
            phases = phaseArr;

            int[] slots = null;
            int[] candidate = new int[total];
            float[] hashes = new float[total];

            for (int salt = 71; salt < 4000 && slots == null; salt++)
            {
                for (int i = 0; i < total; i++)
                {
                    candidate[i] = i;
                    hashes[i] = StarHash01(i, salt);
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

            yValues = new float[total];
            for (int rank = 0; rank < total; rank++)
                yValues[byPhase[rank]] = total > 1 ? 8f + (slots[rank] / (float)(total - 1)) * 84f : 50f;

            durations = new float[total];
            jitterPhases = new float[total];
            brightnesses = new float[total];
            for (int i = 0; i < total; i++)
            {
                durations[i] = StarDurationFor(i);
                float jitter = StarHash01(i, 53) * 0.03f;
                jitterPhases[i] = (phases[i] + jitter) % 1f;
                brightnesses[i] = StarBrightnessFor(i);
            }
        }

        internal static Color32 MixColor(Color32 from, Color32 to, float t)
        {
            float k = Clamp01(t);
            byte r = (byte)Mathf.RoundToInt(from.r + (to.r - from.r) * k);
            byte g = (byte)Mathf.RoundToInt(from.g + (to.g - from.g) * k);
            byte b = (byte)Mathf.RoundToInt(from.b + (to.b - from.b) * k);
            return new Color32(r, g, b, 255);
        }

        internal static float EnergyFor(float pct)
        {
            return Clamp01((Clamp01(pct) - CodexEnergyStart) / (1f - CodexEnergyStart));
        }

        internal static Color32 FillColorFor(float pct)
        {
            float t = Clamp01(pct);
            const float stdPct = 1f / 3f;
            if (t <= stdPct)
                return MixColor(MinimalColor32, StandardColor32, t / stdPct);
            if (t <= CodexEnergyStart)
                return MixColor(StandardColor32, FullColor32, (t - stdPct) / (CodexEnergyStart - stdPct));
            return MixColor(FullColor32, CodexViolet32, (t - CodexEnergyStart) / (1f - CodexEnergyStart));
        }

        internal static Color32 ValueColorFor(float pct, bool isLight = false)
        {
            float t = Clamp01(pct);
            const float stdPct = 1f / 3f;
            Color32 minCol = isLight ? MinimalLight32 : MinimalColor32;
            Color32 stdCol = isLight ? StandardLight32 : StandardColor32;
            Color32 fullCol = isLight ? FullLight32 : FullColor32;
            Color32 maxCol = isLight ? CodexMaxBadgeLight32 : CodexMaxBadgeDark32;

            if (t <= stdPct)
                return MixColor(minCol, stdCol, t / stdPct);
            if (t <= CodexEnergyStart)
                return MixColor(stdCol, fullCol, (t - stdPct) / (CodexEnergyStart - stdPct));
            return MixColor(fullCol, maxCol, (t - CodexEnergyStart) / (1f - CodexEnergyStart));
        }

        internal static float SpeedFor(float pct)
        {
            return Mathf.Min(2f, Mathf.Max(0.55f, 3f * Clamp01(pct) - 1f));
        }

        internal static float StarBrightnessFor(int index)
        {
            return CodexStarfieldMin + (1f - CodexStarfieldMin) * StarHash01(index, 61);
        }

        internal static float StarDurationFor(int index)
        {
            float spread = 1f - CodexStarfieldDurationSpread + 2f * CodexStarfieldDurationSpread * StarHash01(index, 29);
            return CodexStarfieldDurationFixed * spread;
        }

        internal static float StarDelayFor(int index, float duration, float phase)
        {
            float jitter = StarHash01(index, 53) * 0.03f;
            return -((phase + jitter) % 1f) * duration;
        }

        internal static float StarLayerOpacityFor(float pct)
        {
            return 0.6f + 0.4f * EnergyFor(pct);
        }

        internal static float StarProgressFor(float pct, int count)
        {
            return EnergyFor(pct);
        }

        internal static float ParticleReveal(int index, float progress, int total = CodexStarCount)
        {
            float threshold = index / (float)Mathf.Max(1, total);
            return Clamp01((Clamp01(progress) - threshold) / 0.22f);
        }

        internal static bool MotionSettled(float x, float v, float target)
        {
            return Mathf.Abs(target - x) < MotionEpsX && Mathf.Abs(v) < MotionEpsV;
        }

        /// <summary>
        /// Advances one frame of the brake-prediction + velocity-tracking motion controller.
        /// </summary>
        internal static void MotionStep(ref float x, ref float v, ref float a, float target, float dt)
        {
            float e = target - x;
            float absE = Mathf.Abs(e);
            float vAbs = MotionK * absE;
            float brake = Mathf.Sqrt(2f * MotionA * absE);
            if (brake < vAbs) vAbs = brake;
            if (vAbs > MotionVmax) vAbs = MotionVmax;
            float vDesired = e > 0f ? vAbs : (e < 0f ? -vAbs : 0f);
            a = ClampAbs(MotionSmallK * (vDesired - v), MotionAmax);
            v = ClampAbs(v + a * dt, MotionVmax);
            if (e != 0f && Mathf.Abs(v * dt) >= absE)
            {
                x = target;
                v = 0f;
                a = 0f;
                return;
            }
            float xRaw = x + v * dt;
            float xClamped = Mathf.Clamp01(xRaw);
            if (xClamped != xRaw && ((xClamped == 0f && v < 0f) || (xClamped == 1f && v > 0f)))
            {
                v = 0f;
                a = 0f;
            }
            x = xClamped;
            if (MotionSettled(x, v, target))
            {
                x = target;
                v = 0f;
                a = 0f;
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
    }
}

// Producer:Betsy
