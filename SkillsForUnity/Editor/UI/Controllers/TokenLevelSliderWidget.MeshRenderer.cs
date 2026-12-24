using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnitySkills
{
    public sealed partial class TokenLevelSliderWidget
    {
        internal static void GetCapsuleGeometry(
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
            LastSweepVertexStart = 0;
            LastSweepVertexCount = 0;
            LastStarfieldVertexStart = 0;
            LastStarfieldVertexCount = 0;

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

            // Layer 2: Translucent track slot fill
            AddTrackSlot(xCenterLeft, xCenterRight, cy, r, isLight);

            // Layer 3: GPU vertex-colored fill gradient with outer AA rim + angled 100deg sweep
            AddFilledCapsule(capsuleLeft, xCenterLeft, cy, r, knobX, pct, energy, isCustom, straightW);

            // Layer 4: 22 low-discrepancy drifting star particles (per-vertex analytically clipped to cap arc)
            if (energy > 0.001f)
                AddStarfield(capsuleLeft, xCenterLeft, cy, r, knobX, pct, isLight);

            // Layer 5: Anti-aliased 1px pill outline layered cleanly above fill, sweep, and starfield
            AddTrackOutline(xCenterLeft, xCenterRight, cy, r, isLight);

            // Layer 6: 3px tick dots & 28x28 pure white knob with smooth radial drop shadow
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
            EnsureCapacity(CapSegments * 2 + 2, CapSegments * 6);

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
        }

        private void AddTrackOutline(
            float xCenterLeft,
            float xCenterRight,
            float cy,
            float r,
            bool isLight)
        {
            // 1px pill border with an outer feathered AA falloff to prevent stair-stepping on rounded caps.
            Color32 strokeCol = isLight
                ? new Color32(15, 17, 21, 31)
                : new Color32(255, 255, 255, 26);
            Color32 strokeFade = WithZeroAlpha(strokeCol);
            AddCapsuleTwoRingStrip(xCenterLeft, xCenterRight, cy, Mathf.Max(0.5f, r - 0.45f), r + 0.55f, strokeCol, strokeFade);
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
            float rFill = Mathf.Max(0.5f, r - CapsuleAaHalfWidth);
            float rAaOuter = r + CapsuleAaHalfWidth;
            int half = CapSegments / 2;

            // Left semicircular cap with per-column vertex-color gradient + shared-vertex outer AA feather rim
            EnsureCapacity(2 + half * 4, half * 18 - 3);

            Color32 tipCol = isCustom ? (Color32)CodexCustomFill : (Color32)EvaluateCombinedFillColor(0f, pct, energy);
            Color32 tipAa = WithZeroAlpha(tipCol);
            ushort leftTip = AddVertex(xCenterLeft - rFill, cy, tipCol);
            ushort leftTipOuter = AddVertex(xCenterLeft - rAaOuter, cy, tipAa);
            ushort prevTop = leftTip;
            ushort prevBot = leftTip;
            ushort prevTopOuter = leftTipOuter;
            ushort prevBotOuter = leftTipOuter;

            for (int k = 1; k <= half; k++)
            {
                Vector2 topTrig = CapTrig[half - k];
                Vector2 botTrig = CapTrig[half + k];
                float xNominal = xCenterLeft - r * topTrig.x;
                float u = Mathf.Clamp01((xNominal - capsuleLeft) / fillW);
                Color32 col = isCustom ? tipCol : (Color32)EvaluateCombinedFillColor(u, pct, energy);
                Color32 colAa = WithZeroAlpha(col);

                float xCore = xCenterLeft - rFill * topTrig.x;
                float yTopCore = cy + rFill * topTrig.y;
                float yBotCore = cy + rFill * botTrig.y;
                float xOuter = xCenterLeft - rAaOuter * topTrig.x;
                float yTopOuter = cy + rAaOuter * topTrig.y;
                float yBotOuter = cy + rAaOuter * botTrig.y;

                ushort curTop = AddVertex(xCore, yTopCore, col);
                ushort curBot = AddVertex(xCore, yBotCore, col);
                ushort curTopOuter = AddVertex(xOuter, yTopOuter, colAa);
                ushort curBotOuter = AddVertex(xOuter, yBotOuter, colAa);

                if (k == 1)
                    AddTriangle(leftTip, curTop, curBot);
                else
                    AddQuad(prevTop, curTop, curBot, prevBot);

                AddQuad(prevTopOuter, curTopOuter, curTop, prevTop);
                AddQuad(prevBot, curBot, curBotOuter, prevBotOuter);

                prevTop = curTop;
                prevBot = curBot;
                prevTopOuter = curTopOuter;
                prevBotOuter = curBotOuter;
            }

            // Straight fill segment using exact gradient stops for zero-banding GPU interpolation + top/bottom AA
            if (straightW > 0.01f)
            {
                float yTopCore = cy - rFill;
                float yBotCore = cy + rFill;
                float yTopOuter = cy - rAaOuter;
                float yBotOuter = cy + rAaOuter;

                if (isCustom || (pct <= 1f / 3f && energy <= 0.001f))
                {
                    EnsureCapacity(4, 18);
                    Color32 endCol = isCustom ? tipCol : (Color32)EvaluateCombinedFillColor(1f, pct, energy);
                    Color32 endAa = WithZeroAlpha(endCol);
                    ushort rightTop = AddVertex(knobX, yTopCore, endCol);
                    ushort rightBot = AddVertex(knobX, yBotCore, endCol);
                    ushort rightTopOuter = AddVertex(knobX, yTopOuter, endAa);
                    ushort rightBotOuter = AddVertex(knobX, yBotOuter, endAa);
                    AddQuad(prevTop, rightTop, rightBot, prevBot);
                    AddQuad(prevTopOuter, rightTopOuter, rightTop, prevTop);
                    AddQuad(prevBot, rightBot, rightBotOuter, prevBotOuter);
                }
                else
                {
                    float uStart = Mathf.Clamp01((xCenterLeft - capsuleLeft) / fillW);
                    int stopCount = CollectFillStops(uStart, pct, energy, straightW);
                    EnsureCapacity(stopCount * 4, stopCount * 18);
                    for (int s = 0; s < stopCount; s++)
                    {
                        float u = _fillStopUs[s];
                        float x = s == stopCount - 1 ? knobX : Mathf.Lerp(capsuleLeft, knobX, u);
                        Color32 col = (Color32)EvaluateCombinedFillColor(u, pct, energy);
                        Color32 colAa = WithZeroAlpha(col);
                        ushort curTop = AddVertex(x, yTopCore, col);
                        ushort curBot = AddVertex(x, yBotCore, col);
                        ushort curTopOuter = AddVertex(x, yTopOuter, colAa);
                        ushort curBotOuter = AddVertex(x, yBotOuter, colAa);
                        AddQuad(prevTop, curTop, curBot, prevBot);
                        AddQuad(prevTopOuter, curTopOuter, curTop, prevTop);
                        AddQuad(prevBot, curBot, curBotOuter, prevBotOuter);
                        prevTop = curTop;
                        prevBot = curBot;
                        prevTopOuter = curTopOuter;
                        prevBotOuter = curBotOuter;
                    }
                }
            }

            // Angled 100deg light sweep gliding right-to-left over 2.4s (Maximum ramp only)
            if (energy > 0.001f)
                AddAngledSweep(capsuleLeft, xCenterLeft, cy, rFill, knobX, fillW, energy);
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
            float rSweep,
            float knobX,
            float fillW,
            float energy)
        {
            const float sweepPeriod = 2.4f;
            const int cols = 7; // smooth C1 cosine bell sampling (-1..1 step 1/3)
            const float tan10Deg = 0.176327f;

            float cycle = Mathf.Repeat(_animTime / sweepPeriod, 1f);
            float centerX = capsuleLeft + (1.5f - 2.0f * cycle) * fillW;
            float halfW = 0.32f * fillW;
            float tilt = rSweep * tan10Deg;

            if (centerX + halfW + tilt <= xCenterLeft - rSweep || centerX - halfW - tilt >= knobX)
                return;

            float peakAlpha = energy * 0.30f;
            if (peakAlpha <= 0.005f) return;

            int rows = CapSegments + 1;
            EnsureCapacity(cols * rows, (cols - 1) * (rows - 1) * 6);
            int baseVert = _vertexCount;

            // Drive rows directly from CapTrig so the left edge matches AddFilledCapsule's semicircle exactly.
            for (int row = 0; row < rows; row++)
            {
                Vector2 trig = CapTrig[row];
                float y = cy + rSweep * trig.y;
                float pillMinX = xCenterLeft - rSweep * trig.x;
                float tiltOffset = -trig.y * tilt;
                float maxX = Mathf.Max(pillMinX, knobX);

                for (int col = 0; col < cols; col++)
                {
                    float f = -1f + 2f * (col / (float)(cols - 1));
                    float x = Mathf.Clamp(centerX + f * halfW + tiltOffset, pillMinX, maxX);
                    byte a = TokenSliderCodexMath.EvaluateSweepAlphaByte(x, centerX, halfW, tiltOffset, peakAlpha);
                    AddVertex(x, y, new Color32(255, 255, 255, a));
                }
            }

            LastSweepVertexStart = baseVert;
            LastSweepVertexCount = _vertexCount - baseVert;

            for (int row = 0; row < rows - 1; row++)
            {
                for (int col = 0; col < cols - 1; col++)
                {
                    ushort tl = (ushort)(baseVert + row * cols + col);
                    ushort tr = (ushort)(tl + 1);
                    ushort bl = (ushort)(tl + cols);
                    ushort br = (ushort)(bl + 1);

                    float topW = _scratchVertices[tr].position.x - _scratchVertices[tl].position.x;
                    float botW = _scratchVertices[br].position.x - _scratchVertices[bl].position.x;
                    if (topW <= 0.01f && botW <= 0.01f) continue;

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
            float capsuleH = 2f * r;
            float rInnerClip = Mathf.Max(0.5f, r - 0.5f);
            float rOuterClip = Mathf.Max(0.5f, r - 0.25f);
            float yTopInner = cy - rInnerClip;
            float yBotInner = cy + rInnerClip;
            float yTopOuter = cy - rOuterClip;
            float yBotOuter = cy + rOuterClip;

            int starVertStart = _vertexCount;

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
                float centerMinX = TokenSliderCodexMath.ComputeLeftCapMinX(xCenterLeft, cy, r, py);
                if (px < centerMinX + 2f || px > knobX - 2f) continue;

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
                    float iy = Mathf.Clamp(py + dir.y * rCore, yTopInner, yBotInner);
                    float iMinX = TokenSliderCodexMath.ComputeLeftCapMinX(xCenterLeft, cy, rInnerClip, iy);
                    float iMaxX = Mathf.Max(iMinX, knobX - 0.5f);
                    float ix = Mathf.Clamp(px + dir.x * rCore, iMinX, iMaxX);
                    AddVertex(ix, iy, midCol);
                }

                int outerStart = _vertexCount;
                for (int s = 0; s < StarSegments; s++)
                {
                    Vector2 dir = StarTrig[s];
                    float oy = Mathf.Clamp(py + dir.y * rOuter, yTopOuter, yBotOuter);
                    float oMinX = TokenSliderCodexMath.ComputeLeftCapMinX(xCenterLeft, cy, rOuterClip, oy);
                    float oMaxX = Mathf.Max(oMinX, knobX - 0.25f);
                    float ox = Mathf.Clamp(px + dir.x * rOuter, oMinX, oMaxX);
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

            LastStarfieldVertexStart = starVertStart;
            LastStarfieldVertexCount = _vertexCount - starVertStart;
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

        private static Color32 WithZeroAlpha(Color32 c) => new Color32(c.r, c.g, c.b, 0);

        private static Color EvaluateCombinedFillColor(float u, float pct, float energy) =>
            TokenSliderCodexMath.EvaluateCombinedFillColor(u, pct, energy);
    }
}

// Producer:Betsy
