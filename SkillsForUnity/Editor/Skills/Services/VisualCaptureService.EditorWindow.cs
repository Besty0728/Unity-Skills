using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    internal static partial class VisualCaptureService
    {
        internal static object ListOpenEditorWindows()
        {
            var windows = CollectOpenEditorWindows();
            return new
            {
                success = true,
                action = "editor_window",
                count = windows.Length,
                windows
            };
        }

        internal static object EditorWindowImage(string windowTitle, string windowType, bool listWindows,
            bool activateTab, bool restoreTab, string savePath, string filename, bool returnImage, int maxDimension)
        {
            if (listWindows || (string.IsNullOrWhiteSpace(windowTitle) && string.IsNullOrWhiteSpace(windowType)))
                return ListOpenEditorWindows();

            if (GetOutputPath(savePath, filename, "editor-window", out string outputPath) is object pathError)
                return pathError;

            var allWindows = Resources.FindObjectsOfTypeAll<EditorWindow>();
            var target = FindEditorWindow(allWindows, windowTitle, windowType);
            if (target == null)
                return BuildWindowNotFoundError(windowTitle, windowType);

            string targetTitle = GetWindowTitle(target);
            var targetTypeObj = target.GetType();
            string targetType = targetTypeObj.Name;
            string targetFullType = targetTypeObj.FullName ?? targetType;

            if (Application.isBatchMode || !HasGraphics)
            {
                return BuildStructuredError(
                    SkillErrorCode.SemanticInvalid,
                    "visual_capture:editor_window requires a graphical Unity Editor session and cannot capture live EditorWindow surfaces in -batchmode or without a graphics device.",
                    details: new { windowTitle = targetTitle, windowType = targetType, isBatchMode = Application.isBatchMode, hasGraphics = HasGraphics },
                    suggestedFixes: new[]
                    {
                        new SuggestedFix
                        {
                            action = "retry",
                            skill = "visual_capture",
                            args = new { action = "screenshot", source = "camera" },
                            reason = "Use offscreen camera rendering or contact_sheet when running in a graphical session without an EditorWindow host."
                        }
                    });
            }

            object parent = EditorWindowParentField?.GetValue(target);
            if (parent == null)
            {
                return BuildStructuredError(
                    SkillErrorCode.SemanticInvalid,
                    $"EditorWindow '{targetTitle}' ({targetType}) has no visible host view (m_Parent is null); it may be closed or unattached.",
                    details: new { windowTitle = targetTitle, windowType = targetType },
                    retryStrategy: SkillErrorResponse.RetryFindAndRetry);
            }

            if (GuiViewType == null || !GuiViewType.IsInstanceOfType(parent) ||
                GuiViewGrabPixelsMethod == null || GuiViewRepaintImmediatelyMethod == null)
            {
                return BuildStructuredError(
                    SkillErrorCode.UnsupportedUnityVersion,
                    "GUIView.GrabPixels or GUIView.RepaintImmediately is not available in this Unity Editor version.",
                    retryStrategy: SkillErrorResponse.Abort);
            }

            bool switchedTab = false;
            int previousSelected = -1;
            IList dockPanes = null;

            try
            {
                object actualView = HostViewActualViewProp?.GetValue(parent);
                if (actualView != null && !ReferenceEquals(actualView, target))
                {
                    if (!activateTab)
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SemanticInvalid,
                            $"EditorWindow '{targetTitle}' ({targetType}) is an inactive tab inside a DockArea. Set activateTab=true to switch to it temporarily for capture.",
                            details: new { windowTitle = targetTitle, windowType = targetType, isSelectedTab = false },
                            suggestedFixes: new[]
                            {
                                new SuggestedFix
                                {
                                    action = "retry",
                                    skill = "visual_capture",
                                    args = new { action = "editor_window", windowTitle = targetTitle, windowType = targetType, activateTab = true, restoreTab },
                                    reason = "Temporarily activate the docked tab before capturing."
                                }
                            });
                    }

                    if (DockAreaType == null || !DockAreaType.IsInstanceOfType(parent) ||
                        DockAreaPanesField == null || DockAreaSelectedProp == null)
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SemanticInvalid,
                            $"EditorWindow '{targetTitle}' ({targetType}) is not the active view in its HostView and its DockArea tabs cannot be switched.",
                            retryStrategy: SkillErrorResponse.Abort);
                    }

                    dockPanes = DockAreaPanesField.GetValue(parent) as IList;
                    int targetIndex = dockPanes != null ? dockPanes.IndexOf(target) : -1;
                    if (targetIndex < 0)
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SemanticInvalid,
                            $"EditorWindow '{targetTitle}' ({targetType}) was not found in its DockArea tab list.",
                            retryStrategy: SkillErrorResponse.RetryFindAndRetry);
                    }

                    previousSelected = (int)DockAreaSelectedProp.GetValue(parent);
                    DockAreaSelectedProp.SetValue(parent, targetIndex);
                    switchedTab = true;
                }

                target.Repaint();
                GuiViewRepaintImmediatelyMethod.Invoke(parent, null);

                Rect winPos = target.position;
                if (winPos.width <= 1f || winPos.height <= 1f)
                {
                    return BuildStructuredError(
                        SkillErrorCode.SemanticInvalid,
                        $"EditorWindow '{targetTitle}' ({targetType}) is minimized or collapsed (size {winPos.width}x{winPos.height}).",
                        details: new { windowTitle = targetTitle, windowType = targetType, width = winPos.width, height = winPos.height });
                }

                float scale = Mathf.Max(1f, EditorGUIUtility.pixelsPerPoint);
                int pixelW = Mathf.RoundToInt(winPos.width * scale);
                int pixelH = Mathf.RoundToInt(winPos.height * scale);
                int maxTex = Mathf.Max(1, SystemInfo.maxTextureSize);
                if (pixelW > maxTex || pixelH > maxTex)
                {
                    float clampScale = Mathf.Min((float)maxTex / pixelW, (float)maxTex / pixelH);
                    pixelW = Mathf.Max(1, Mathf.FloorToInt(pixelW * clampScale));
                    pixelH = Mathf.Max(1, Mathf.FloorToInt(pixelH * clampScale));
                }

                if (pixelW <= 0 || pixelH <= 0)
                {
                    return BuildStructuredError(
                        SkillErrorCode.SemanticInvalid,
                        $"EditorWindow '{targetTitle}' ({targetType}) resolved to empty pixel dimensions ({pixelW}x{pixelH}).");
                }

                // GUIView.GrabPixels takes pixel coordinates relative to the GUIView (origin at bottom-left,
                // excluding the top DockArea tab bar when winPos is offset below parentScreenPos).
                float offsetX = 0f;
                float offsetY = 0f;
                if (ViewScreenPositionProp != null && ViewScreenPositionProp.GetValue(parent) is Rect parentScreenPos &&
                    parentScreenPos.width > 0f && parentScreenPos.height > 0f)
                {
                    float candidateX = Mathf.Max(0f, (winPos.x - parentScreenPos.x) * scale);
                    float candidateY = Mathf.Max(0f, (parentScreenPos.yMax - winPos.yMax) * scale);
                    float parentPixelW = parentScreenPos.width * scale;
                    float parentPixelH = parentScreenPos.height * scale;
                    if (candidateX + pixelW <= parentPixelW + 2f)
                        offsetX = Mathf.Round(candidateX);
                    if (candidateY + pixelH <= parentPixelH + 2f)
                        offsetY = Mathf.Round(candidateY);
                }

                Rect grabRect = new Rect(offsetX, offsetY, pixelW, pixelH);
                var rt = RenderTexture.GetTemporary(pixelW, pixelH, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prevActive = RenderTexture.active;
                Texture2D tex = null;
                try
                {
                    if (rt == null || rt.width != pixelW || rt.height != pixelH || (!rt.IsCreated() && !rt.Create()))
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SkillError,
                            $"Unity could not allocate a {pixelW}x{pixelH} render texture for EditorWindow capture.",
                            retryStrategy: SkillErrorResponse.Abort);
                    }

                    GuiViewGrabPixelsMethod.Invoke(parent, new object[] { rt, grabRect });

                    RenderTexture.active = rt;
                    tex = new Texture2D(pixelW, pixelH, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, pixelW, pixelH), 0, 0, false);
                    tex.Apply(false);

                    Color32[] pixels = tex.GetPixels32();
                    if (IsAllZeroPixels(pixels))
                    {
                        return BuildStructuredError(
                            SkillErrorCode.SemanticInvalid,
                            $"Captured surface for EditorWindow '{targetTitle}' ({targetType}) is completely blank (all zero RGBA). The window or Editor may be minimized, suspended, or offscreen.",
                            details: new { windowTitle = targetTitle, windowType = targetType, width = pixelW, height = pixelH, scale });
                    }

                    // On top-origin graphics APIs (Metal, D3D11/D3D12, Vulkan), GUIView.GrabPixels copies
                    // top-origin backing pixels into RenderTexture row 0, and Texture2D.ReadPixels flips Y on
                    // readback, leaving the texture vertically inverted unless flipped back here.
                    // Also normalize alpha to opaque so partial GUI shader alpha never leaves holes in PNG output.
                    NormalizeEditorWindowPixels(pixels, pixelW, pixelH, flipVertical: SystemInfo.graphicsUVStartsAtTop);
                    tex.SetPixels32(pixels);
                    tex.Apply(false);

                    var fields = new Dictionary<string, object>
                    {
                        ["action"] = "editor_window",
                        ["windowTitle"] = targetTitle,
                        ["windowType"] = targetType,
                        ["fullType"] = targetFullType,
                        ["scale"] = scale,
                        ["docked"] = target.docked,
                        ["hasFocus"] = target.hasFocus
                    };
                    return WriteImage(tex, outputPath, returnImage, maxDimension, fields);
                }
                finally
                {
                    RenderTexture.active = prevActive;
                    if (rt != null) RenderTexture.ReleaseTemporary(rt);
                    if (tex != null) Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                if (switchedTab && restoreTab && dockPanes != null &&
                    previousSelected >= 0 && previousSelected < dockPanes.Count)
                {
                    try
                    {
                        DockAreaSelectedProp.SetValue(parent, previousSelected);
                        GuiViewRepaintImmediatelyMethod?.Invoke(parent, null);
                    }
                    catch { }
                }
            }
        }

        internal static bool IsAllZeroPixels(Color32[] pixels)
        {
            if (pixels == null || pixels.Length == 0)
                return true;

            int step = Math.Max(1, pixels.Length / 1024);
            for (int i = 0; i < pixels.Length; i += step)
            {
                Color32 p = pixels[i];
                if (p.r != 0 || p.g != 0 || p.b != 0 || p.a != 0)
                    return false;
            }

            Color32 last = pixels[pixels.Length - 1];
            return last.r == 0 && last.g == 0 && last.b == 0 && last.a == 0;
        }

        internal static EditorWindow FindEditorWindow(IEnumerable<EditorWindow> windows, string windowTitle, string windowType)
        {
            if (windows == null)
                return null;

            EditorWindow best = null;
            int bestScore = int.MaxValue;
            bool bestFocused = false;
            bool bestSelected = false;
            bool bestVisible = false;

            foreach (var window in windows)
            {
                if (window == null)
                    continue;

                var type = window.GetType();
                string title = GetWindowTitle(window);
                int score = ScoreEditorWindowMatch(title, type.Name, type.FullName ?? type.Name, windowTitle, windowType);
                if (score < 0)
                    continue;

                object parent = EditorWindowParentField?.GetValue(window);
                bool focused = window.hasFocus;
                bool selected = IsWindowSelectedTab(window, parent);
                bool visible = parent != null && window.position.width > 1f && window.position.height > 1f;

                if (best == null ||
                    score < bestScore ||
                    (score == bestScore && IsBetterCandidate(focused, selected, visible, bestFocused, bestSelected, bestVisible)))
                {
                    best = window;
                    bestScore = score;
                    bestFocused = focused;
                    bestSelected = selected;
                    bestVisible = visible;
                }
            }

            return best;
        }

        private static bool IsBetterCandidate(bool focused, bool selected, bool visible,
            bool bestFocused, bool bestSelected, bool bestVisible)
        {
            if (visible != bestVisible) return visible;
            if (selected != bestSelected) return selected;
            if (focused != bestFocused) return focused;
            return false;
        }

        /// <summary>
        /// Scores an EditorWindow candidate against optional <paramref name="windowTitle"/> and
        /// <paramref name="windowType"/> filters (lower is better; -1 means no match).
        /// Priority: exact full type &gt; exact short type &gt; type substring; exact title &gt; title substring.
        /// </summary>
        internal static int ScoreEditorWindowMatch(string title, string shortType, string fullType,
            string windowTitle, string windowType)
        {
            bool hasTitle = !string.IsNullOrWhiteSpace(windowTitle);
            bool hasType = !string.IsNullOrWhiteSpace(windowType);
            if (!hasTitle && !hasType)
                return -1;

            int typeScore = 0;
            if (hasType)
            {
                string query = windowType.Trim();
                if (string.Equals(fullType, query, StringComparison.OrdinalIgnoreCase))
                    typeScore = 0;
                else if (string.Equals(shortType, query, StringComparison.OrdinalIgnoreCase))
                    typeScore = 1;
                else if ((!string.IsNullOrEmpty(fullType) && fullType.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
                         (!string.IsNullOrEmpty(shortType) && shortType.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0))
                    typeScore = 2;
                else
                    return -1;
            }

            int titleScore = 0;
            if (hasTitle)
            {
                string query = windowTitle.Trim();
                if (string.Equals(title, query, StringComparison.OrdinalIgnoreCase))
                    titleScore = 0;
                else if (!string.IsNullOrEmpty(title) && title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    titleScore = 1;
                else
                    return -1;
            }

            return typeScore * 10 + titleScore;
        }

        private sealed class EditorWindowSummary
        {
            public string title;
            public string type;
            public string fullType;
            public float width;
            public float height;
            public float x;
            public float y;
            public bool hasFocus;
            public bool docked;
            public bool isSelectedTab;
        }

        private static EditorWindowSummary[] CollectOpenEditorWindows()
        {
            var all = Resources.FindObjectsOfTypeAll<EditorWindow>();
            if (all == null || all.Length == 0)
                return Array.Empty<EditorWindowSummary>();

            return all
                .Where(w => w != null)
                .Select(w =>
                {
                    var t = w.GetType();
                    string title = GetWindowTitle(w);
                    Rect pos = w.position;
                    object parent = EditorWindowParentField?.GetValue(w);
                    return new EditorWindowSummary
                    {
                        title = title,
                        type = t.Name,
                        fullType = t.FullName ?? t.Name,
                        width = pos.width,
                        height = pos.height,
                        x = pos.x,
                        y = pos.y,
                        hasFocus = w.hasFocus,
                        docked = w.docked,
                        isSelectedTab = IsWindowSelectedTab(w, parent)
                    };
                })
                .OrderBy(w => w.title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(w => w.type, StringComparer.OrdinalIgnoreCase)
                .ThenBy(w => w.fullType, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static string GetWindowTitle(EditorWindow window) =>
            window != null && window.titleContent != null ? (window.titleContent.text ?? string.Empty) : string.Empty;

        private static bool IsWindowSelectedTab(EditorWindow window, object parent)
        {
            if (window == null || parent == null)
                return false;

            if (DockAreaType != null && DockAreaType.IsInstanceOfType(parent) &&
                DockAreaPanesField != null && DockAreaSelectedProp != null)
            {
                if (DockAreaPanesField.GetValue(parent) is IList panes)
                {
                    int selected = (int)DockAreaSelectedProp.GetValue(parent);
                    if (selected >= 0 && selected < panes.Count)
                        return ReferenceEquals(panes[selected], window);
                }
            }

            object actualView = HostViewActualViewProp?.GetValue(parent);
            return actualView == null || ReferenceEquals(actualView, window);
        }

        private static object BuildWindowNotFoundError(string windowTitle, string windowType)
        {
            var available = CollectOpenEditorWindows();
            var fixes = new List<SuggestedFix>
            {
                new SuggestedFix
                {
                    action = "retry",
                    skill = "visual_capture",
                    args = new { action = "editor_window", listWindows = true },
                    reason = "List all currently open EditorWindow titles and types."
                }
            };

            foreach (var entry in available.Take(5))
            {
                fixes.Add(new SuggestedFix
                {
                    action = "retry",
                    skill = "visual_capture",
                    args = new { action = "editor_window", windowTitle = entry.title, windowType = entry.type },
                    reason = $"Capture open EditorWindow '{entry.title}' ({entry.type})."
                });
            }

            return BuildStructuredError(
                SkillErrorCode.NotFound,
                $"No matching open EditorWindow found for windowTitle='{windowTitle ?? string.Empty}', windowType='{windowType ?? string.Empty}'.",
                details: new { windowTitle, windowType, availableWindows = available },
                suggestedFixes: fixes,
                retryStrategy: SkillErrorResponse.RetryFindAndRetry,
                extra: new Dictionary<string, object> { ["availableWindows"] = available });
        }

        private static JObject BuildStructuredError(SkillErrorCode code, string message, object details = null,
            IList<SuggestedFix> suggestedFixes = null, string retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            IDictionary<string, object> extra = null)
        {
            return JObject.Parse(SkillErrorResponse.Build(
                code,
                message,
                skill: "visual_capture",
                details: details,
                suggestedFixes: suggestedFixes,
                retryStrategy: retryStrategy,
                extra: extra));
        }

        internal static void NormalizeEditorWindowPixels(Color32[] pixels, int width, int height, bool flipVertical)
        {
            if (pixels == null || pixels.Length == 0 || width <= 0 || height <= 0)
                return;

            if (!flipVertical || height <= 1 || pixels.Length < width * height)
            {
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i].a = 255;
                return;
            }

            int halfRows = height / 2;
            for (int y = 0; y < halfRows; y++)
            {
                int topStart = y * width;
                int bottomStart = (height - 1 - y) * width;
                for (int x = 0; x < width; x++)
                {
                    Color32 top = pixels[topStart + x];
                    Color32 bottom = pixels[bottomStart + x];
                    top.a = 255;
                    bottom.a = 255;
                    pixels[topStart + x] = bottom;
                    pixels[bottomStart + x] = top;
                }
            }

            if ((height & 1) != 0)
            {
                int midStart = halfRows * width;
                for (int x = 0; x < width; x++)
                    pixels[midStart + x].a = 255;
            }
        }

        internal static bool HasGraphics => SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null;

        internal static object GraphicsUnavailable() =>
            Invalid("source", "Image capture requires a graphics device. Launch Unity with graphics enabled.");

        internal static object Invalid(string parameter, string error) =>
            new { error, errorCode = SkillParamUtil.SemanticInvalidCode, parameter };
    }
}

// Producer:Betsy
