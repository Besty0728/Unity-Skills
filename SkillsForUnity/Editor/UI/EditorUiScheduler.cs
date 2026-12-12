using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnitySkills
{
    /// <summary>
    /// Safe wrapper around <c>VisualElement.schedule.Execute(...).Every(...)</c> for periodic UI ticks.
    ///
    /// UI Toolkit runs scheduled callbacks during the panel's update pass, which in an
    /// EditorWindow can overlap layout/repaint (<c>generateVisualContent</c>). Mutating the
    /// visual tree directly from such a callback (label.text=, AddToClassList/RemoveFromClassList,
    /// etc.) throws <c>InvalidOperationException</c> — and because the tick repeats, one hit turns
    /// into a Console spam loop (issue #44).
    ///
    /// <see cref="RepeatSafe"/> keeps the same <c>element.schedule</c> lifecycle binding (auto-pause
    /// on detach, auto-resume on attach) but defers the actual mutation to
    /// <see cref="EditorApplication.delayCall"/>, which runs outside repaint. Multiple ticks that
    /// land before the deferred call drains are coalesced into a single invocation.
    ///
    /// delayCall is NOT unconditionally safe, though: in Play mode the editor can pump
    /// Internal_CallDelayFunctions inside a panel's render pass, and a panel whose renderer
    /// died mid-pass (e.g. the TextCore atlas-Material engine bug) stays locked in "rendering"
    /// so EVERY later mutation throws. Both surface as InvalidOperationException from
    /// IncrementVersion. Since every tick here is an idempotent status refresh, the deferred
    /// body swallows that exception (plus MissingReferenceException from dead text Materials)
    /// and simply skips the beat — the next tick repaints the same state, and one skipped
    /// refresh is invisible while an uncaught throw turns into a Console spam loop.
    /// </summary>
    internal static class EditorUiScheduler
    {
        public static IVisualElementScheduledItem RepeatSafe(VisualElement element, long intervalMs, Action body)
        {
            bool queued = false;

            void OnTick()
            {
                if (element?.panel == null || queued) return;
                queued = true;
                EditorApplication.delayCall += () =>
                {
                    queued = false;
                    if (element?.panel == null) return;
                    try
                    {
                        body();
                    }
                    catch (InvalidOperationException)
                    {
                        // Visual tree is mid-render (or its renderer is wedged) — skip this
                        // beat; the next interval repaints the same idempotent state.
                    }
                    catch (MissingReferenceException)
                    {
                        // A text Material died under us (TextCore atlas engine bug) — same
                        // deal: skip, let the font self-heal path rebuild before the next beat.
                    }
                };
            }

            return element.schedule.Execute(OnTick).Every(intervalMs);
        }

        /// <summary>
        /// High-frequency visual animation scheduler around <c>VisualElement.schedule.Execute(...).Every(intervalMs)</c>.
        ///
        /// Unlike <see cref="RepeatSafe"/>, <see cref="AnimateVisual"/> runs directly on the UI Toolkit panel
        /// tick without bouncing through <see cref="EditorApplication.delayCall"/> — eliminating the ~150 ms
        /// Editor idle-timer throttle and 16 ms-&gt;20 ms quantization so canvas animations (<c>MarkDirtyRepaint()</c>)
        /// run at the panel's native 60+ FPS cadence.
        ///
        /// HARD CONTRACT: <paramref name="onFrame"/> MUST ONLY update pure numeric state and call
        /// <c>MarkDirtyRepaint()</c>. It MUST NEVER mutate the visual tree (<c>.text</c>, class lists,
        /// inline styles, or hierarchy) directly — route any such updates through <see cref="RepeatSafe"/>
        /// or <see cref="DelaySafe"/> (issue #44). Returning <c>false</c> pauses the scheduled item.
        /// </summary>
        public static IVisualElementScheduledItem AnimateVisual(VisualElement element, Func<bool> onFrame, long intervalMs = 1)
        {
            IVisualElementScheduledItem item = null;

            void OnFrame()
            {
                if (element?.panel == null) return;
                try
                {
                    if (!onFrame())
                        item?.Pause();
                }
                catch (InvalidOperationException)
                {
                    // Guard against mid-render state transitions (issue #44).
                }
                catch (MissingReferenceException)
                {
                    // Guard against disposed UnityEngine objects.
                }
            }

            item = element.schedule.Execute(OnFrame).Every(Math.Max(1L, intervalMs));
            return item;
        }

        /// <summary>
        /// Schedules a single visual-tree-safe callback on <see cref="EditorApplication.delayCall"/>
        /// with the same panel-attachment and exception guards as <see cref="RepeatSafe"/> (issue #44).
        /// </summary>
        public static void DelaySafe(VisualElement element, Action body)
        {
            EditorApplication.delayCall += () =>
            {
                if (element?.panel == null) return;
                try
                {
                    body();
                }
                catch (InvalidOperationException)
                {
                }
                catch (MissingReferenceException)
                {
                }
            };
        }
    }
}

// Producer:Betsy
