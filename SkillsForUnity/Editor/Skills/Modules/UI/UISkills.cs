using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Unified UGUI skill (<c>ui</c>): create Canvas/UI elements, add layout &amp; visual components,
    /// configure layout groups / anchors / rects, edit Text / Image / Selectable / RectTransform,
    /// align or distribute selected UI elements, inspect, find, and delete UI GameObjects.
    /// Uses TextMeshPro dynamically when present in the project, otherwise falls back to Legacy UI Text.
    /// </summary>
    public static partial class UISkills
    {
        private const string ParentEntityIdNote = "entityId of the parent; outranks parent/parentName and, unlike a parent name, never falls back to another Canvas.";
        private const string BatchItemsNote = "JSON array of per-action item objects (create, add_layout, set_layout, configure, delete). On create, each item requires 'type' (canvas/panel/button/text/image/rawimage/inputfield/slider/toggle/dropdown/scrollview/scrollbar); on delete, items may be locator objects or name strings.";

        private static readonly string[] ValidActions =
        {
            "create", "add_layout", "set_layout", "configure", "align", "get_info", "find", "delete"
        };

        private static readonly string[] ValidCreateTypes =
        {
            "canvas", "panel", "button", "text", "image", "rawimage",
            "inputfield", "slider", "toggle", "dropdown", "scrollview", "scrollbar"
        };

        private static readonly string[] ValidAddLayoutKinds =
        {
            "layoutElement", "canvasGroup", "mask", "rectMask2D", "outline", "shadow",
            "vertical", "horizontal", "grid"
        };

        private static readonly string[] ValidAnchorPresets =
        {
            "TopLeft", "TopCenter", "TopRight",
            "MiddleLeft", "MiddleCenter", "MiddleRight",
            "BottomLeft", "BottomCenter", "BottomRight",
            "StretchHorizontal", "StretchVertical", "StretchAll"
        };

        private static readonly string[] ValidLayoutTypes = { "Vertical", "Horizontal", "Grid" };
        private static readonly string[] ValidAlignments = { "Left", "Right", "Center", "Top", "Bottom", "Middle" };
        private static readonly string[] ValidDistributeDirections = { "Horizontal", "Vertical" };
        private static readonly string[] ValidAlignModes = { "align", "distribute" };
        private static readonly string[] ValidMaskTypes = { "Mask", "RectMask2D" };
        private static readonly string[] ValidEffectTypes = { "Outline", "Shadow" };

        // Cache TMP types to avoid repeated reflection
        private static Type _tmpTextType;
        private static Type _tmpInputFieldType;
        private static Type _tmpDropdownType;
        private static bool _tmpChecked = false;
        private static bool _tmpAvailable = false;

        /// <summary>Checks whether TextMeshPro is available in the project.</summary>
        private static bool IsTMPAvailable()
        {
            if (!_tmpChecked)
            {
                _tmpChecked = true;
                _tmpTextType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
                _tmpInputFieldType = Type.GetType("TMPro.TMP_InputField, Unity.TextMeshPro");
                _tmpDropdownType = Type.GetType("TMPro.TMP_Dropdown, Unity.TextMeshPro");
                _tmpAvailable = _tmpTextType != null;
            }
            return _tmpAvailable;
        }

        [UnitySkill("ui",
            "Manage UGUI Canvas & UI elements via action (create, add_layout, set_layout, configure, align, get_info, find, delete). Locates targets by entityId > instanceId > path > name. Write actions accept an items JSON array for batching.",
            Category = SkillCategory.UI,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "ui", "ugui", "canvas", "rect-transform", "layout", "selectable", "batch" },
            Outputs = new[] { "name", "entityId", "instanceId" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a UGUI element (type: canvas/panel/button/text/image/rawimage/inputfield/slider/toggle/dropdown/scrollview/scrollbar) or batch-create multiple via items JSON array.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[]
            {
                "type", "parent", "parentName", "parentInstanceId", "parentPath", "parentEntityId",
                "renderMode", "text", "label", "fontSize", "r", "g", "b", "a",
                "width", "height", "posX", "posY", "spritePath", "texturePath",
                "placeholder", "contentType", "minValue", "maxValue", "value", "wholeNumbers",
                "isOn", "options", "horizontal", "vertical", "movementType",
                "direction", "size", "numberOfSteps", "items"
            },
            RequiredParams = new[] { "type" },
            Outputs = new[] { "name", "entityId", "instanceId", "parent" })]
        [SkillAction("add_layout",
            "Add or configure LayoutElement, CanvasGroup, Mask/RectMask2D, Outline/Shadow, or Vertical/Horizontal/Grid LayoutGroup on a UI element (via kind/component; supports items batch).",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[]
            {
                "kind", "component",
                "minWidth", "minHeight", "preferredWidth", "preferredHeight", "flexibleWidth", "flexibleHeight",
                "ignoreLayout", "layoutPriority",
                "alpha", "interactable", "blocksRaycasts", "ignoreParentGroups",
                "maskType", "showMaskGraphic",
                "effectType", "r", "g", "b", "a", "distanceX", "distanceY", "useGraphicAlpha",
                "layoutType", "spacing", "paddingLeft", "paddingRight", "paddingTop", "paddingBottom",
                "gridColumns", "cellSizeX", "cellSizeY", "childAlignment",
                "controlChildWidth", "controlChildHeight", "childForceExpandWidth", "childForceExpandHeight",
                "forceExpandWidth", "forceExpandHeight", "items"
            },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId" })]
        [SkillAction("set_layout",
            "Configure child layout group (Vertical/Horizontal/Grid), anchor preset (preset, setPivot/setPosition), and/or RectTransform size, position & edge offsets (x/y/posX/posY/width/height/left/right/top/bottom; supports items batch).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[]
            {
                "layoutType", "spacing", "paddingLeft", "paddingRight", "paddingTop", "paddingBottom",
                "gridColumns", "cellSizeX", "cellSizeY", "childAlignment",
                "controlChildWidth", "controlChildHeight", "childForceExpandWidth", "childForceExpandHeight",
                "forceExpandWidth", "forceExpandHeight",
                "preset", "setPivot", "setPosition",
                "x", "y", "posX", "posY", "width", "height", "left", "right", "top", "bottom",
                "items"
            },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId" })]
        [SkillAction("configure",
            "Configure Text/TMP (text, fontSize), Image, Selectable (transition, colors, navigation), and/or full RectTransform properties (anchors, pivot, anchoredPosition3D, sizeDelta, offsets, local transform, width, height, preset). With items, top-level atomic=false keeps successful edits when another item fails.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[]
            {
                "text", "fontSize",
                "type", "fillMethod", "fillAmount", "fillClockwise", "fillOrigin",
                "preserveAspect", "spritePath", "pixelsPerUnitMultiplier",
                "transition", "interactable", "navigationMode",
                "normalR", "normalG", "normalB", "normalA",
                "highlightedR", "highlightedG", "highlightedB", "highlightedA",
                "pressedR", "pressedG", "pressedB", "pressedA",
                "disabledR", "disabledG", "disabledB", "disabledA",
                "colorMultiplier", "fadeDuration",
                "preset", "setPivot", "setPosition",
                "anchorMinX", "anchorMinY", "anchorMaxX", "anchorMaxY",
                "pivotX", "pivotY",
                "anchoredPosX", "anchoredPosY", "anchoredPosZ",
                "posX", "posY",
                "sizeDeltaX", "sizeDeltaY",
                "offsetMinX", "offsetMinY", "offsetMaxX", "offsetMaxY",
                "left", "right", "top", "bottom",
                "localPosX", "localPosY", "localPosZ",
                "localRotX", "localRotY", "localRotZ",
                "localScaleX", "localScaleY", "localScaleZ",
                "width", "height", "items", "atomic"
            },
            RequiresInput = new[] { "gameObject" },
            BatchOutputs = new[] { "totalItems", "successCount", "failCount", "results", "completed" },
            Outputs = new[] { "name", "entityId", "instanceId" })]
        [SkillAction("align",
            "Align (Left/Center/Right/Top/Middle/Bottom, min 2) or distribute evenly (direction: Horizontal/Vertical or mode='distribute', min 3) the currently selected UI elements in the Hierarchy.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "mode", "alignment", "direction" },
            RequiresInput = new[] { "selectedGameObjects" },
            Outputs = new[] { "count" })]
        [SkillAction("get_info",
            "Inspect full RectTransform data and attached UI component summary (Canvas, Text/TMP, Image, RawImage, Selectable, CanvasGroup, LayoutElement, LayoutGroup, Mask) for a UI element.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            RequiresInput = new[] { "gameObject" },
            Outputs = new[]
            {
                "name", "entityId", "instanceId", "path", "uiType",
                "anchorMin", "anchorMax", "pivot", "anchoredPosition3D",
                "sizeDelta", "offsetMin", "offsetMax", "localPosition",
                "localEulerAngles", "localScale", "rect", "components"
            })]
        [SkillAction("find",
            "Find all UI elements under Canvases in the scene, optionally filtered by uiType.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "uiType", "limit" },
            Outputs = new[] { "count", "elements" })]
        [SkillAction("delete",
            "Delete one or more UI GameObjects with Undo and Workflow snapshot (NeverInSemi; supports atomic items batch of locator objects or names).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "deleted" })]
        public static object Ui(
            [SkillParam("Action: create, add_layout, set_layout, configure, align, get_info, find, or delete.")]
            string action,
            // Shared target locators
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            // Create & Image type
            [SkillParam("On create: UI element type (canvas/panel/button/text/image/rawimage/inputfield/slider/toggle/dropdown/scrollview/scrollbar, case-insensitive). On configure: Image.Type (Simple/Sliced/Tiled/Filled, case-insensitive).")]
            string type = null,
            string parent = null,
            string parentName = null,
            int parentInstanceId = 0,
            string parentPath = null,
            [SkillParam(ParentEntityIdNote)]
            string parentEntityId = null,
            [SkillParam("ScreenSpaceOverlay, ScreenSpaceCamera or WorldSpace (Unity's RenderMode enum names, case-insensitive).")]
            string renderMode = null,
            string text = null,
            string label = null,
            float? fontSize = null,
            [SkillParam("r/g/b/a: colour channels as 0-1 floats (not 0-255).")]
            float? r = null, float? g = null, float? b = null, float? a = null,
            [SkillParam("width/height: element size on create/set_layout; on configure, sets rect size for current anchors (applied after sizeDeltaX/Y and before offsetMin/offsetMax).")]
            float? width = null, float? height = null,
            [SkillParam("posX/posY: RectTransform.anchoredPosition (not world position); omitted axes keep their current value.")]
            float? posX = null, float? posY = null,
            string spritePath = null,
            string texturePath = null,
            string placeholder = null,
            [SkillParam("InputField.ContentType enum name (Standard, Autocorrected, IntegerNumber, DecimalNumber, Alphanumeric, Name, EmailAddress, Password, Pin, Custom; case-insensitive).")]
            string contentType = null,
            float? minValue = null, float? maxValue = null, float? value = null,
            bool? wholeNumbers = null,
            bool? isOn = null,
            string options = null,
            bool? horizontal = null, bool? vertical = null,
            [SkillParam("Unrestricted, Elastic or Clamped (ScrollRect.MovementType, case-insensitive).")]
            string movementType = null,
            [SkillParam("On create (scrollbar): LeftToRight, RightToLeft, TopToBottom or BottomToTop (case-insensitive; also selects bar axis). On align: Horizontal or Vertical for even distribution.")]
            string direction = null,
            float? size = null,
            int? numberOfSteps = null,
            // add_layout params
            [SkillParam("Component to add/configure in add_layout: layoutElement, canvasGroup, mask, rectMask2D, outline, shadow, vertical, horizontal, or grid (case-insensitive).")]
            string kind = null,
            [SkillParam("Alias for kind in add_layout (layoutElement, canvasGroup, mask, rectMask2D, outline, shadow, vertical, horizontal, grid).")]
            string component = null,
            float? minWidth = null, float? minHeight = null,
            float? preferredWidth = null, float? preferredHeight = null,
            float? flexibleWidth = null, float? flexibleHeight = null,
            bool? ignoreLayout = null, int? layoutPriority = null,
            [SkillParam("CanvasGroup alpha as a 0-1 float (not 0-255).")]
            float? alpha = null,
            bool? interactable = null,
            bool? blocksRaycasts = null,
            bool? ignoreParentGroups = null,
            [SkillParam("Mask or RectMask2D (case-insensitive); any other value is rejected.")]
            string maskType = null,
            bool? showMaskGraphic = null,
            [SkillParam("Outline or Shadow (case-insensitive); any other value is rejected.")]
            string effectType = null,
            float? distanceX = null, float? distanceY = null,
            bool? useGraphicAlpha = null,
            // set_layout params
            [SkillParam("Vertical, Horizontal or Grid (case-insensitive).")]
            string layoutType = null,
            float? spacing = null,
            float? paddingLeft = null, float? paddingRight = null,
            float? paddingTop = null, float? paddingBottom = null,
            int? gridColumns = null,
            float? cellSizeX = null, float? cellSizeY = null,
            [SkillParam("TextAnchor enum name for LayoutGroup.childAlignment (e.g. UpperLeft, MiddleCenter, LowerRight).")]
            string childAlignment = null,
            bool? controlChildWidth = null, bool? controlChildHeight = null,
            bool? childForceExpandWidth = null, bool? childForceExpandHeight = null,
            bool? forceExpandWidth = null, bool? forceExpandHeight = null,
            [SkillParam("Anchor preset: TopLeft, TopCenter, TopRight, MiddleLeft, MiddleCenter, MiddleRight, BottomLeft, BottomCenter, BottomRight, StretchHorizontal, StretchVertical, or StretchAll.")]
            string preset = null,
            bool? setPivot = null,
            bool? setPosition = null,
            float? x = null, float? y = null,
            [SkillParam("left/right/top/bottom: RectTransform edge offsets, meaningful mainly when anchors are stretched; omitted sides keep their value.")]
            float? left = null, float? right = null, float? top = null, float? bottom = null,
            // configure Image params
            [SkillParam("Horizontal, Vertical, Radial90, Radial180 or Radial360 (case-insensitive); only affects rendering when type=Filled.")]
            string fillMethod = null,
            float? fillAmount = null,
            bool? fillClockwise = null,
            [SkillParam("Meaning depends on fillMethod: an index (0-3) into that method's own Origin enum (e.g. OriginHorizontal for Horizontal).")]
            int? fillOrigin = null,
            bool? preserveAspect = null,
            float? pixelsPerUnitMultiplier = null,
            // configure Selectable params
            [SkillParam("None, ColorTint, SpriteSwap or Animation (Selectable.Transition, case-insensitive).")]
            string transition = null,
            [SkillParam("None, Horizontal, Vertical, Automatic or Explicit (Navigation.Mode, case-insensitive).")]
            string navigationMode = null,
            [SkillParam("normalR/G/B/A, highlightedR/G/B/A, pressedR/G/B/A, disabledR/G/B/A: 0-1 floats; each omitted channel keeps the ColorBlock's current value.")]
            float? normalR = null, float? normalG = null, float? normalB = null, float? normalA = null,
            float? highlightedR = null, float? highlightedG = null, float? highlightedB = null, float? highlightedA = null,
            float? pressedR = null, float? pressedG = null, float? pressedB = null, float? pressedA = null,
            float? disabledR = null, float? disabledG = null, float? disabledB = null, float? disabledA = null,
            float? colorMultiplier = null, float? fadeDuration = null,
            // configure RectTransform params
            [SkillParam("anchorMinX/Y and anchorMaxX/Y: 0-1 fractions of the parent rect.")]
            float? anchorMinX = null, float? anchorMinY = null,
            float? anchorMaxX = null, float? anchorMaxY = null,
            [SkillParam("pivotX/Y: 0-1 fractions of this object's own rect (0.5 = centre).")]
            float? pivotX = null, float? pivotY = null,
            [SkillParam("anchoredPosX/Y/Z: anchoredPosition3D, the pivot's offset from the anchor point; localPosX/Y/Z is applied after and wins on the same axis.")]
            float? anchoredPosX = null, float? anchoredPosY = null, float? anchoredPosZ = null,
            [SkillParam("sizeDeltaX/Y: size relative to the distance between the anchors (equals the size when the anchors coincide).")]
            float? sizeDeltaX = null, float? sizeDeltaY = null,
            [SkillParam("offsetMinX/Y, offsetMaxX/Y: corner offsets from the anchors; applied last, so they win over sizeDelta/anchoredPosition/width/height on the same axis.")]
            float? offsetMinX = null, float? offsetMinY = null,
            float? offsetMaxX = null, float? offsetMaxY = null,
            float? localPosX = null, float? localPosY = null, float? localPosZ = null,
            float? localRotX = null, float? localRotY = null, float? localRotZ = null,
            float? localScaleX = null, float? localScaleY = null, float? localScaleZ = null,
            // align params
            [SkillParam("On align: 'align' (default) or 'distribute'. Omitted auto-selects 'distribute' when direction is provided without alignment.")]
            string mode = null,
            [SkillParam("Left, Center, Right, Top, Middle or Bottom (case-insensitive).")]
            string alignment = null,
            // find params
            [SkillParam("Canvas, Button, Slider, Toggle, Dropdown, ScrollView, Scrollbar, InputField, Text, Image, RawImage, RectTransform or Unknown (case-insensitive); omit for all types.")]
            string uiType = null,
            int limit = 50,
            // Batch payload
            [SkillParam(BatchItemsNote)]
            string items = null,
            [SkillParam("With configure and items, defaults to true (roll back the batch on failure). Set false at the top level to keep successful edits and return each failed item's error.")]
            bool? atomic = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            bool hasItems = !string.IsNullOrEmpty(items);
            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    if (hasItems) return UICreateBatch(items);
                    return UICreateSingle(
                        type, name, parent, parentName, parentInstanceId, parentPath, parentEntityId,
                        renderMode, text, label, fontSize, r, g, b, a,
                        width, height, posX, posY, spritePath, texturePath,
                        placeholder, contentType, minValue, maxValue, value, wholeNumbers,
                        isOn, options, horizontal, vertical, movementType,
                        direction, size, numberOfSteps);

                case "add_layout":
                    if (hasItems) return UIAddLayoutBatch(items);
                    return UIAddLayout(
                        name, instanceId, path, entityId, kind ?? component,
                        minWidth, minHeight, preferredWidth, preferredHeight, flexibleWidth, flexibleHeight,
                        ignoreLayout, layoutPriority,
                        alpha, interactable, blocksRaycasts, ignoreParentGroups,
                        maskType, showMaskGraphic,
                        effectType, r, g, b, a, distanceX, distanceY, useGraphicAlpha,
                        layoutType, spacing, paddingLeft, paddingRight, paddingTop, paddingBottom,
                        gridColumns, cellSizeX, cellSizeY, childAlignment,
                        controlChildWidth, controlChildHeight,
                        childForceExpandWidth ?? forceExpandWidth, childForceExpandHeight ?? forceExpandHeight);

                case "set_layout":
                    if (hasItems) return UISetLayoutBatch(items);
                    return UISetLayout(
                        name, instanceId, path, entityId,
                        layoutType, spacing, paddingLeft, paddingRight, paddingTop, paddingBottom,
                        gridColumns, cellSizeX, cellSizeY, childAlignment,
                        controlChildWidth, controlChildHeight,
                        childForceExpandWidth ?? forceExpandWidth, childForceExpandHeight ?? forceExpandHeight,
                        preset, setPivot, setPosition,
                        posX ?? x, posY ?? y, width, height, left, right, top, bottom);

                case "configure":
                    if (hasItems) return UIConfigureBatch(items, atomic ?? true);
                    if (atomic.HasValue)
                        return SkillErrorResponse.Build(SkillErrorCode.SemanticInvalid, "Parameter 'atomic' requires 'items'.");
                    return UIConfigure(
                        name, instanceId, path, entityId,
                        text, fontSize,
                        type, fillMethod, fillAmount, fillClockwise, fillOrigin,
                        preserveAspect, spritePath, pixelsPerUnitMultiplier,
                        transition, interactable, navigationMode,
                        normalR, normalG, normalB, normalA,
                        highlightedR, highlightedG, highlightedB, highlightedA,
                        pressedR, pressedG, pressedB, pressedA,
                        disabledR, disabledG, disabledB, disabledA,
                        colorMultiplier, fadeDuration,
                        preset, setPivot, setPosition,
                        anchorMinX, anchorMinY, anchorMaxX, anchorMaxY,
                        pivotX, pivotY,
                        anchoredPosX ?? posX, anchoredPosY ?? posY, anchoredPosZ,
                        sizeDeltaX, sizeDeltaY,
                        offsetMinX, offsetMinY, offsetMaxX, offsetMaxY,
                        left, right, top, bottom,
                        localPosX, localPosY, localPosZ,
                        localRotX, localRotY, localRotZ,
                        localScaleX, localScaleY, localScaleZ,
                        width, height);

                case "align":
                    return UIAlignOrDistribute(mode, alignment, direction);

                case "get_info":
                    return UIGetInfo(name, instanceId, path, entityId);

                case "find":
                    return UIFindAll(uiType, limit);

                case "delete":
                    return hasItems
                        ? UIDeleteBatch(items)
                        : UIDelete(name, instanceId, path, entityId);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidActions);
            }
        }

        // ==================================================================================
        // Text component helpers (TMP with Legacy Text fallback)
        // ==================================================================================

        private static Component AddTextComponent(GameObject go, string text, int fontSize, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            if (IsTMPAvailable())
            {
                var tmp = go.AddComponent(_tmpTextType);
                _tmpTextType.GetProperty("text")?.SetValue(tmp, text);
                _tmpTextType.GetProperty("fontSize")?.SetValue(tmp, (float)fontSize);
                _tmpTextType.GetProperty("color")?.SetValue(tmp, color);

                var alignmentOptionsType = Type.GetType("TMPro.TextAlignmentOptions, Unity.TextMeshPro");
                if (alignmentOptionsType != null)
                {
                    object tmpAlignment = alignment switch
                    {
                        TextAnchor.UpperLeft => Enum.Parse(alignmentOptionsType, "TopLeft"),
                        TextAnchor.UpperCenter => Enum.Parse(alignmentOptionsType, "Top"),
                        TextAnchor.UpperRight => Enum.Parse(alignmentOptionsType, "TopRight"),
                        TextAnchor.MiddleLeft => Enum.Parse(alignmentOptionsType, "Left"),
                        TextAnchor.MiddleCenter => Enum.Parse(alignmentOptionsType, "Center"),
                        TextAnchor.MiddleRight => Enum.Parse(alignmentOptionsType, "Right"),
                        TextAnchor.LowerLeft => Enum.Parse(alignmentOptionsType, "BottomLeft"),
                        TextAnchor.LowerCenter => Enum.Parse(alignmentOptionsType, "Bottom"),
                        TextAnchor.LowerRight => Enum.Parse(alignmentOptionsType, "BottomRight"),
                        _ => Enum.Parse(alignmentOptionsType, "Center")
                    };
                    _tmpTextType.GetProperty("alignment")?.SetValue(tmp, tmpAlignment);
                }
                return tmp;
            }
            else
            {
                var textComp = go.AddComponent<Text>();
                textComp.text = text;
                textComp.fontSize = fontSize;
                textComp.color = color;
                textComp.alignment = alignment;
                textComp.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (textComp.font == null)
                    textComp.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                return textComp;
            }
        }

        private static bool SetTextOnComponent(Component comp, string text)
        {
            if (comp == null) return false;
            var textProp = comp.GetType().GetProperty("text");
            if (textProp != null)
            {
                textProp.SetValue(comp, text);
                return true;
            }
            return false;
        }

        private static bool SetFontSizeOnComponent(Component comp, float fontSize)
        {
            if (comp == null) return false;
            var fontSizeProp = comp.GetType().GetProperty("fontSize");
            if (fontSizeProp == null) return false;
            if (fontSizeProp.PropertyType == typeof(int))
                fontSizeProp.SetValue(comp, Mathf.RoundToInt(fontSize));
            else
                fontSizeProp.SetValue(comp, fontSize);
            return true;
        }

        private static bool TryResolveTextComponent(GameObject go, out Component tmpTextComp, out Text legacyTextComp)
        {
            tmpTextComp = null;
            legacyTextComp = null;
            if (go == null) return false;

            if (IsTMPAvailable()) tmpTextComp = go.GetComponent(_tmpTextType);
            if (tmpTextComp == null) legacyTextComp = go.GetComponent<Text>();
            if (tmpTextComp != null || legacyTextComp != null) return true;

            // InputField has both Placeholder and Text children; prefer its textComponent directly.
            if (IsTMPAvailable() && _tmpInputFieldType != null)
            {
                var tmpInput = go.GetComponent(_tmpInputFieldType);
                if (tmpInput != null)
                {
                    tmpTextComp = _tmpInputFieldType.GetProperty("textComponent")?.GetValue(tmpInput) as Component;
                    if (tmpTextComp != null) return true;
                }
            }
            var legacyInput = go.GetComponent<InputField>();
            if (legacyInput != null && legacyInput.textComponent != null)
            {
                legacyTextComp = legacyInput.textComponent;
                return true;
            }

            if (IsTMPAvailable()) tmpTextComp = go.GetComponentInChildren(_tmpTextType, true);
            if (tmpTextComp == null) legacyTextComp = go.GetComponentInChildren<Text>(true);
            return tmpTextComp != null || legacyTextComp != null;
        }

        private static object ValidateOptionalFontSize(float? fontSize)
        {
            if (!fontSize.HasValue) return null;
            if (float.IsNaN(fontSize.Value) || float.IsInfinity(fontSize.Value) || fontSize.Value <= 0f)
            {
                return new
                {
                    error = $"Invalid value '{fontSize.Value}' for parameter 'fontSize'. Must be a positive finite number.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "fontSize"
                };
            }
            return null;
        }
    }
}

// Producer:Betsy
