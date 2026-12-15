using System.Collections.Generic;

namespace UnitySkills
{
    internal static partial class VisualCaptureService
    {
        internal static object MinimizedWindowCaptureError(string source)
        {
            if (!EditorBackgroundKeepAlive.EditorMinimized)
                return null;

            const string message = "Unity's main window is minimized to the taskbar. Restore it to a normal window (it may remain behind other windows) and retry.";
            var fixes = source == "game_view"
                ? new List<SuggestedFix>
                {
                    new SuggestedFix
                    {
                        action = "retry",
                        skill = "visual_capture",
                        args = new { action = "screenshot", source = "camera" },
                        reason = "Use an offscreen camera capture, or restore the Unity window before capturing Game View."
                    }
                }
                : new List<SuggestedFix>();
            return BuildStructuredError(
                SkillErrorCode.SemanticInvalid,
                message,
                details: new { source, editorMinimized = true },
                suggestedFixes: fixes);
        }
    }
}

// Producer:Betsy
