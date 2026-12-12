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
    public static class UISkills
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

        // ==================================================================================
        // Create action & per-type helpers (non-skill C# helpers)
        // ==================================================================================

        private static object UICreateSingle(
            string type, string name,
            string parent, string parentName, int parentInstanceId, string parentPath, string parentEntityId,
            string renderMode, string text, string label, float? fontSize,
            float? r, float? g, float? b, float? a,
            float? width, float? height, float? posX, float? posY,
            string spritePath, string texturePath,
            string placeholder, string contentType,
            float? minValue, float? maxValue, float? value, bool? wholeNumbers,
            bool? isOn, string options,
            bool? horizontal, bool? vertical, string movementType,
            string direction, float? size, int? numberOfSteps)
        {
            if (Validate.Required(type, "type") is object typeErr)
                return typeErr;

            var effectiveParent = parent ?? parentName;
            var typeLower = type.Trim().ToLowerInvariant();
            switch (typeLower)
            {
                case "canvas":
                    return UICreateCanvas(name ?? "Canvas", renderMode ?? "ScreenSpaceOverlay");

                case "panel":
                    return UICreatePanel(
                        name ?? "Panel", effectiveParent,
                        r ?? 1f, g ?? 1f, b ?? 1f, a ?? 0.5f,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        width: width, height: height, posX: posX, posY: posY);

                case "button":
                    return UICreateButton(
                        name ?? "Button", effectiveParent, text ?? label ?? "Button",
                        width ?? 160f, height ?? 30f,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        posX: posX, posY: posY);

                case "text":
                    return UICreateText(
                        name ?? "Text", effectiveParent, text ?? "New Text", fontSize.HasValue ? Mathf.RoundToInt(fontSize.Value) : 14,
                        r ?? 0f, g ?? 0f, b ?? 0f, a ?? 1f,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        width: width, height: height, posX: posX, posY: posY);

                case "image":
                    return UICreateImage(
                        name ?? "Image", effectiveParent, spritePath,
                        width ?? 100f, height ?? 100f,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        r: r, g: g, b: b, a: a, posX: posX, posY: posY);

                case "rawimage":
                    return UICreateRawImage(
                        name ?? "RawImage", effectiveParent, texturePath,
                        width ?? 100f, height ?? 100f,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        r: r, g: g, b: b, a: a, posX: posX, posY: posY);

                case "inputfield":
                    return UICreateInputField(
                        name ?? "InputField", effectiveParent, placeholder ?? "Enter text...",
                        width ?? 200f, height ?? 30f,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        contentType: contentType, posX: posX, posY: posY);

                case "slider":
                    return UICreateSlider(
                        name ?? "Slider", effectiveParent,
                        minValue ?? 0f, maxValue ?? 1f, value ?? 0.5f,
                        width ?? 160f, height ?? 20f,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        wholeNumbers: wholeNumbers ?? false, posX: posX, posY: posY);

                case "toggle":
                    return UICreateToggle(
                        name ?? "Toggle", effectiveParent, label ?? text ?? "Toggle", isOn ?? false,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        width: width, height: height, posX: posX, posY: posY);

                case "dropdown":
                    return UICreateDropdown(
                        name ?? "Dropdown", effectiveParent, options,
                        width ?? 160f, height ?? 30f,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        posX: posX, posY: posY);

                case "scrollview":
                    return UICreateScrollview(
                        name ?? "ScrollView", effectiveParent,
                        width ?? 300f, height ?? 200f,
                        horizontal ?? false, vertical ?? true,
                        movementType ?? "Elastic",
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        posX: posX, posY: posY);

                case "scrollbar":
                    return UICreateScrollbar(
                        name ?? "Scrollbar", effectiveParent,
                        direction ?? "BottomToTop", value ?? 0f, size ?? 0.2f, numberOfSteps ?? 0,
                        parentEntityId: parentEntityId, parentInstanceId: parentInstanceId, parentPath: parentPath,
                        width: width, height: height, posX: posX, posY: posY);

                default:
                    return SkillParamUtil.InvalidValueError(type, "type", ValidCreateTypes);
            }
        }

        public static object UICreateCanvas(string name = "Canvas", string renderMode = "ScreenSpaceOverlay")
        {
            // Must be resolved before the Canvas is created so unrecognized values never silently produce ScreenSpaceOverlay.
            if (!SkillParamUtil.TryParseRequiredEnum<RenderMode>(renderMode, "renderMode", out var mode, out var renderModeError))
                return renderModeError;

            var go = new GameObject(name);
            var canvas = go.AddComponent<Canvas>();
            go.AddComponent<CanvasScaler>();
            go.AddComponent<GraphicRaycaster>();
            canvas.renderMode = mode;

            Undo.RegisterCreatedObjectUndo(go, "Create Canvas");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                renderMode = canvas.renderMode.ToString()
            };
        }

        public static object UICreatePanel(string name = "Panel", string parent = null,
            float r = 1, float g = 1, float b = 1, float a = 0.5f,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? width = null, float? height = null, float? posX = null, float? posY = null)
        {
            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.anchorMin = Vector2.zero;
            rectTransform.anchorMax = Vector2.one;
            rectTransform.sizeDelta = Vector2.zero;
            ApplyOptionalCreateRect(rectTransform, width, height, posX, posY);

            var image = go.AddComponent<Image>();
            image.color = new Color(r, g, b, a);

            Undo.RegisterCreatedObjectUndo(go, "Create Panel");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name
            };
        }

        public static object UICreateButton(string name = "Button", string parent = null, string text = "Button",
            float width = 160, float height = 30,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? posX = null, float? posY = null)
        {
            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width, height);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var image = go.AddComponent<Image>();
            image.color = Color.white;

            go.AddComponent<Button>();

            var textGo = new GameObject("Text");
            textGo.transform.SetParent(go.transform, false);
            var textRect = textGo.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.sizeDelta = Vector2.zero;

            AddTextComponent(textGo, text, 14, Color.black, TextAnchor.MiddleCenter);

            Undo.RegisterCreatedObjectUndo(go, "Create Button");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                text
            };
        }

        public static object UICreateText(string name = "Text", string parent = null, string text = "New Text",
            int fontSize = 14, float r = 0, float g = 0, float b = 0, float a = 1f,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? width = null, float? height = null, float? posX = null, float? posY = null)
        {
            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width ?? 200f, height ?? 50f);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            AddTextComponent(go, text, fontSize, new Color(r, g, b, a));

            Undo.RegisterCreatedObjectUndo(go, "Create Text");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                usingTMP = IsTMPAvailable()
            };
        }

        public static object UICreateImage(string name = "Image", string parent = null, string spritePath = null,
            float width = 100, float height = 100,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? r = null, float? g = null, float? b = null, float? a = null,
            float? posX = null, float? posY = null)
        {
            // Resolved before anything is created: an unresolvable path must fail without leaving a sprite-less Image.
            Sprite sprite = null;
            if (!string.IsNullOrEmpty(spritePath))
            {
                sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite == null)
                    return new { error = $"Sprite not found: {spritePath} (missing, or the texture is not imported as Sprite)" };
            }

            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width, height);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var image = go.AddComponent<Image>();
            if (sprite != null)
                image.sprite = sprite;
            if (r.HasValue || g.HasValue || b.HasValue || a.HasValue)
                image.color = new Color(r ?? 1f, g ?? 1f, b ?? 1f, a ?? 1f);

            Undo.RegisterCreatedObjectUndo(go, "Create Image");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name
            };
        }

        public static object UICreateBatch(string items)
        {
            return BatchExecutor.Execute<BatchUIItem>(items, item =>
            {
                var itemType = (item.type ?? "").Trim().ToLowerInvariant();
                var effectiveParent = item.parent ?? item.parentName;
                switch (itemType)
                {
                    case "canvas":
                        return UICreateCanvas(item.name ?? "Canvas", item.renderMode ?? "ScreenSpaceOverlay");
                    case "panel":
                        return UICreatePanel(item.name ?? "Panel", effectiveParent,
                            item.r ?? 1f, item.g ?? 1f, item.b ?? 1f, item.a ?? 0.5f,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            width: item.width, height: item.height, posX: item.posX, posY: item.posY);
                    case "button":
                        return UICreateButton(item.name ?? "Button", effectiveParent, item.text ?? item.label ?? "Button",
                            item.width ?? 160f, item.height ?? 30f,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            posX: item.posX, posY: item.posY);
                    case "text":
                        return UICreateText(item.name ?? "Text", effectiveParent, item.text ?? "Text",
                            (int)(item.fontSize ?? 14f), item.r ?? 0f, item.g ?? 0f, item.b ?? 0f, item.a ?? 1f,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            width: item.width, height: item.height, posX: item.posX, posY: item.posY);
                    case "image":
                        return UICreateImage(item.name ?? "Image", effectiveParent, item.spritePath,
                            item.width ?? 100f, item.height ?? 100f,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            r: item.r, g: item.g, b: item.b, a: item.a, posX: item.posX, posY: item.posY);
                    case "inputfield":
                        return UICreateInputField(item.name ?? "InputField", effectiveParent, item.placeholder ?? "Enter text...",
                            item.width ?? 200f, item.height ?? 30f,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            contentType: item.contentType, posX: item.posX, posY: item.posY);
                    case "slider":
                        return UICreateSlider(item.name ?? "Slider", effectiveParent,
                            item.minValue ?? 0f, item.maxValue ?? 1f, item.value ?? 0.5f,
                            item.width ?? 160f, item.height ?? 20f,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            wholeNumbers: item.wholeNumbers ?? false, posX: item.posX, posY: item.posY);
                    case "toggle":
                        return UICreateToggle(item.name ?? "Toggle", effectiveParent, item.label ?? item.text ?? "Toggle",
                            item.isOn ?? false,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            width: item.width, height: item.height, posX: item.posX, posY: item.posY);
                    case "dropdown":
                        return UICreateDropdown(item.name ?? "Dropdown", effectiveParent, item.options,
                            item.width ?? 160f, item.height ?? 30f,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            posX: item.posX, posY: item.posY);
                    case "scrollview":
                        return UICreateScrollview(item.name ?? "ScrollView", effectiveParent,
                            item.width ?? 300f, item.height ?? 200f,
                            item.horizontal ?? false, item.vertical ?? true,
                            item.movementType ?? "Elastic",
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            posX: item.posX, posY: item.posY);
                    case "rawimage":
                        return UICreateRawImage(item.name ?? "RawImage", effectiveParent, item.texturePath,
                            item.width ?? 100f, item.height ?? 100f,
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            r: item.r, g: item.g, b: item.b, a: item.a, posX: item.posX, posY: item.posY);
                    case "scrollbar":
                        return UICreateScrollbar(item.name ?? "Scrollbar", effectiveParent,
                            item.direction ?? "BottomToTop", item.value ?? 0f, item.size ?? 0.2f, (int)(item.numberOfSteps ?? 0f),
                            parentEntityId: item.parentEntityId, parentInstanceId: item.parentInstanceId, parentPath: item.parentPath,
                            width: item.width, height: item.height, posX: item.posX, posY: item.posY);
                    default:
                        return SkillParamUtil.InvalidValueError(item.type, "type", ValidCreateTypes, item.type);
                }
            }, item => item.type);
        }

        private class BatchUIItem
        {
            public string type { get; set; }
            public string name { get; set; }
            public string parent { get; set; }
            public string parentName { get; set; }
            public string parentEntityId { get; set; }
            public int parentInstanceId { get; set; }
            public string parentPath { get; set; }
            public string text { get; set; }
            public float? width { get; set; }
            public float? height { get; set; }
            public float? posX { get; set; }
            public float? posY { get; set; }
            public float? fontSize { get; set; }
            public float? r { get; set; }
            public float? g { get; set; }
            public float? b { get; set; }
            public float? a { get; set; }
            public string spritePath { get; set; }
            public string placeholder { get; set; }
            public string contentType { get; set; }
            public string label { get; set; }
            public bool? isOn { get; set; }
            public float? minValue { get; set; }
            public float? maxValue { get; set; }
            public float? value { get; set; }
            public bool? wholeNumbers { get; set; }
            public string renderMode { get; set; }
            public string options { get; set; }
            public bool? horizontal { get; set; }
            public bool? vertical { get; set; }
            public string movementType { get; set; }
            public string texturePath { get; set; }
            public string direction { get; set; }
            public float? size { get; set; }
            public float? numberOfSteps { get; set; }
        }

        public static object UICreateInputField(string name = "InputField", string parent = null,
            string placeholder = "Enter text...", float width = 200, float height = 30,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            string contentType = null, float? posX = null, float? posY = null)
        {
            InputField.ContentType? parsedContentType = null;
            if (!string.IsNullOrEmpty(contentType))
            {
                if (!SkillParamUtil.TryParseRequiredEnum<InputField.ContentType>(contentType, "contentType", out var ct, out var ctErr))
                    return ctErr;
                parsedContentType = ct;
            }

            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width, height);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var image = go.AddComponent<Image>();
            image.color = Color.white;

            if (IsTMPAvailable())
            {
                var inputField = go.AddComponent(_tmpInputFieldType);

                var textAreaGo = new GameObject("Text Area");
                textAreaGo.transform.SetParent(go.transform, false);
                var textAreaRect = textAreaGo.AddComponent<RectTransform>();
                textAreaRect.anchorMin = Vector2.zero;
                textAreaRect.anchorMax = Vector2.one;
                textAreaRect.offsetMin = new Vector2(10, 6);
                textAreaRect.offsetMax = new Vector2(-10, -7);
                textAreaGo.AddComponent<RectMask2D>();

                var placeholderGo = new GameObject("Placeholder");
                placeholderGo.transform.SetParent(textAreaGo.transform, false);
                var placeholderRect = placeholderGo.AddComponent<RectTransform>();
                placeholderRect.anchorMin = Vector2.zero;
                placeholderRect.anchorMax = Vector2.one;
                placeholderRect.sizeDelta = Vector2.zero;
                var placeholderComp = AddTextComponent(placeholderGo, placeholder, 14, new Color(0.5f, 0.5f, 0.5f));
                var fontStyleType = Type.GetType("TMPro.FontStyles, Unity.TextMeshPro");
                if (fontStyleType != null)
                    _tmpTextType.GetProperty("fontStyle")?.SetValue(placeholderComp, Enum.Parse(fontStyleType, "Italic"));

                var textGo = new GameObject("Text");
                textGo.transform.SetParent(textAreaGo.transform, false);
                var textRect = textGo.AddComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.sizeDelta = Vector2.zero;
                var textComp = AddTextComponent(textGo, "", 14, Color.black);

                _tmpInputFieldType.GetProperty("textViewport")?.SetValue(inputField, textAreaRect);
                _tmpInputFieldType.GetProperty("textComponent")?.SetValue(inputField, textComp);
                _tmpInputFieldType.GetProperty("placeholder")?.SetValue(inputField, placeholderComp);
                if (parsedContentType.HasValue)
                {
                    var tmpCtProp = _tmpInputFieldType.GetProperty("contentType");
                    if (tmpCtProp != null && tmpCtProp.PropertyType.IsEnum)
                        tmpCtProp.SetValue(inputField, Enum.Parse(tmpCtProp.PropertyType, parsedContentType.Value.ToString(), true));
                }
            }
            else
            {
                var inputField = go.AddComponent<InputField>();
                if (parsedContentType.HasValue)
                    inputField.contentType = parsedContentType.Value;

                var placeholderGo = new GameObject("Placeholder");
                placeholderGo.transform.SetParent(go.transform, false);
                var placeholderRect = placeholderGo.AddComponent<RectTransform>();
                placeholderRect.anchorMin = Vector2.zero;
                placeholderRect.anchorMax = Vector2.one;
                placeholderRect.offsetMin = new Vector2(10, 6);
                placeholderRect.offsetMax = new Vector2(-10, -7);
                var placeholderText = placeholderGo.AddComponent<Text>();
                placeholderText.text = placeholder;
                placeholderText.color = new Color(0.5f, 0.5f, 0.5f);
                placeholderText.fontStyle = FontStyle.Italic;
                placeholderText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (placeholderText.font == null)
                    placeholderText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");

                var textGo = new GameObject("Text");
                textGo.transform.SetParent(go.transform, false);
                var textRect = textGo.AddComponent<RectTransform>();
                textRect.anchorMin = Vector2.zero;
                textRect.anchorMax = Vector2.one;
                textRect.offsetMin = new Vector2(10, 6);
                textRect.offsetMax = new Vector2(-10, -7);
                var text = textGo.AddComponent<Text>();
                text.color = Color.black;
                text.supportRichText = false;
                text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (text.font == null)
                    text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");

                inputField.textComponent = text;
                inputField.placeholder = placeholderText;
            }

            Undo.RegisterCreatedObjectUndo(go, "Create InputField");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                placeholder,
                usingTMP = IsTMPAvailable()
            };
        }

        public static object UICreateSlider(string name = "Slider", string parent = null,
            float minValue = 0, float maxValue = 1, float value = 0.5f, float width = 160, float height = 20,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            bool wholeNumbers = false, float? posX = null, float? posY = null)
        {
            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width, height);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var slider = go.AddComponent<Slider>();
            slider.minValue = minValue;
            slider.maxValue = maxValue;
            slider.wholeNumbers = wholeNumbers;
            slider.value = value;

            var bgGo = new GameObject("Background");
            bgGo.transform.SetParent(go.transform, false);
            var bgRect = bgGo.AddComponent<RectTransform>();
            bgRect.anchorMin = new Vector2(0, 0.25f);
            bgRect.anchorMax = new Vector2(1, 0.75f);
            bgRect.sizeDelta = Vector2.zero;
            var bgImage = bgGo.AddComponent<Image>();
            bgImage.color = new Color(0.8f, 0.8f, 0.8f);

            var fillAreaGo = new GameObject("Fill Area");
            fillAreaGo.transform.SetParent(go.transform, false);
            var fillAreaRect = fillAreaGo.AddComponent<RectTransform>();
            fillAreaRect.anchorMin = new Vector2(0, 0.25f);
            fillAreaRect.anchorMax = new Vector2(1, 0.75f);
            fillAreaRect.sizeDelta = new Vector2(-20, 0);

            var fillGo = new GameObject("Fill");
            fillGo.transform.SetParent(fillAreaGo.transform, false);
            var fillRect = fillGo.AddComponent<RectTransform>();
            fillRect.sizeDelta = new Vector2(10, 0);
            var fillImage = fillGo.AddComponent<Image>();
            fillImage.color = new Color(0.3f, 0.6f, 1f);

            slider.fillRect = fillRect;

            var handleAreaGo = new GameObject("Handle Slide Area");
            handleAreaGo.transform.SetParent(go.transform, false);
            var handleAreaRect = handleAreaGo.AddComponent<RectTransform>();
            handleAreaRect.anchorMin = Vector2.zero;
            handleAreaRect.anchorMax = Vector2.one;
            handleAreaRect.sizeDelta = new Vector2(-20, 0);

            var handleGo = new GameObject("Handle");
            handleGo.transform.SetParent(handleAreaGo.transform, false);
            var handleRect = handleGo.AddComponent<RectTransform>();
            handleRect.sizeDelta = new Vector2(20, 0);
            var handleImage = handleGo.AddComponent<Image>();
            handleImage.color = Color.white;

            slider.handleRect = handleRect;

            Undo.RegisterCreatedObjectUndo(go, "Create Slider");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                minValue = slider.minValue,
                maxValue = slider.maxValue,
                value = slider.value,
                wholeNumbers = slider.wholeNumbers
            };
        }

        public static object UICreateToggle(string name = "Toggle", string parent = null, string label = "Toggle",
            bool isOn = false, string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? width = null, float? height = null, float? posX = null, float? posY = null)
        {
            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width ?? 160f, height ?? 20f);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var toggle = go.AddComponent<Toggle>();
            toggle.isOn = isOn;

            var bgGo = new GameObject("Background");
            bgGo.transform.SetParent(go.transform, false);
            var bgRect = bgGo.AddComponent<RectTransform>();
            bgRect.anchorMin = new Vector2(0, 1);
            bgRect.anchorMax = new Vector2(0, 1);
            bgRect.pivot = new Vector2(0, 1);
            bgRect.sizeDelta = new Vector2(20, 20);
            var bgImage = bgGo.AddComponent<Image>();
            bgImage.color = Color.white;

            var checkGo = new GameObject("Checkmark");
            checkGo.transform.SetParent(bgGo.transform, false);
            var checkRect = checkGo.AddComponent<RectTransform>();
            checkRect.anchorMin = Vector2.zero;
            checkRect.anchorMax = Vector2.one;
            checkRect.sizeDelta = Vector2.zero;
            var checkImage = checkGo.AddComponent<Image>();
            checkImage.color = new Color(0.3f, 0.6f, 1f);

            toggle.targetGraphic = bgImage;
            toggle.graphic = checkImage;

            var labelGo = new GameObject("Label");
            labelGo.transform.SetParent(go.transform, false);
            var labelRect = labelGo.AddComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(25, 0);
            labelRect.offsetMax = Vector2.zero;

            AddTextComponent(labelGo, label, 14, Color.black);

            Undo.RegisterCreatedObjectUndo(go, "Create Toggle");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                label,
                isOn
            };
        }

        public static object UICreateDropdown(string name = "Dropdown", string parent = null, string options = null,
            float width = 160, float height = 30,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? posX = null, float? posY = null)
        {
            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width, height);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var image = go.AddComponent<Image>();
            image.color = Color.white;

            Component dropdownComp;
            bool usingTmpDropdown = IsTMPAvailable() && _tmpDropdownType != null;
            if (usingTmpDropdown)
                dropdownComp = go.AddComponent(_tmpDropdownType);
            else
                dropdownComp = go.AddComponent<Dropdown>();

            var captionGo = new GameObject("Label");
            captionGo.transform.SetParent(go.transform, false);
            var captionRect = captionGo.AddComponent<RectTransform>();
            captionRect.anchorMin = Vector2.zero;
            captionRect.anchorMax = Vector2.one;
            captionRect.offsetMin = new Vector2(10, 0);
            captionRect.offsetMax = new Vector2(-25, 0);
            var captionText = AddTextComponent(captionGo, "", 14, Color.black);

            var arrowGo = new GameObject("Arrow");
            arrowGo.transform.SetParent(go.transform, false);
            var arrowRect = arrowGo.AddComponent<RectTransform>();
            arrowRect.anchorMin = new Vector2(1, 0);
            arrowRect.anchorMax = new Vector2(1, 1);
            arrowRect.pivot = new Vector2(1, 0.5f);
            arrowRect.sizeDelta = new Vector2(20, 0);
            var arrowImage = arrowGo.AddComponent<Image>();
            arrowImage.color = new Color(0.2f, 0.2f, 0.2f);

            var templateGo = new GameObject("Template");
            templateGo.transform.SetParent(go.transform, false);
            var templateRect = templateGo.AddComponent<RectTransform>();
            templateRect.anchorMin = new Vector2(0, 0);
            templateRect.anchorMax = new Vector2(1, 0);
            templateRect.pivot = new Vector2(0.5f, 1);
            templateRect.sizeDelta = new Vector2(0, 150);
            var templateImage = templateGo.AddComponent<Image>();
            templateImage.color = Color.white;
            var scrollRect = templateGo.AddComponent<ScrollRect>();

            var viewportGo = new GameObject("Viewport");
            viewportGo.transform.SetParent(templateGo.transform, false);
            var viewportRect = viewportGo.AddComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.sizeDelta = Vector2.zero;
            viewportGo.AddComponent<RectMask2D>();
            var viewportImage = viewportGo.AddComponent<Image>();
            viewportImage.color = new Color(1, 1, 1, 0);

            var contentGo = new GameObject("Content");
            contentGo.transform.SetParent(viewportGo.transform, false);
            var contentRect = contentGo.AddComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0, 1);
            contentRect.anchorMax = Vector2.one;
            contentRect.pivot = new Vector2(0.5f, 1);
            contentRect.sizeDelta = new Vector2(0, 28);

            scrollRect.content = contentRect;
            scrollRect.viewport = viewportRect;
            scrollRect.horizontal = false;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;

            var itemGo = new GameObject("Item");
            itemGo.transform.SetParent(contentGo.transform, false);
            var itemRect = itemGo.AddComponent<RectTransform>();
            itemRect.anchorMin = new Vector2(0, 0.5f);
            itemRect.anchorMax = new Vector2(1, 0.5f);
            itemRect.sizeDelta = new Vector2(0, 28);
            var itemToggle = itemGo.AddComponent<Toggle>();

            var itemBgGo = new GameObject("Item Background");
            itemBgGo.transform.SetParent(itemGo.transform, false);
            var itemBgRect = itemBgGo.AddComponent<RectTransform>();
            itemBgRect.anchorMin = Vector2.zero;
            itemBgRect.anchorMax = Vector2.one;
            itemBgRect.sizeDelta = Vector2.zero;
            var itemBgImage = itemBgGo.AddComponent<Image>();
            itemBgImage.color = new Color(0.96f, 0.96f, 0.96f);

            var checkGo = new GameObject("Item Checkmark");
            checkGo.transform.SetParent(itemGo.transform, false);
            var checkRect = checkGo.AddComponent<RectTransform>();
            checkRect.anchorMin = new Vector2(0, 0.5f);
            checkRect.anchorMax = new Vector2(0, 0.5f);
            checkRect.sizeDelta = new Vector2(20, 20);
            checkRect.anchoredPosition = new Vector2(10, 0);
            var checkImage = checkGo.AddComponent<Image>();
            checkImage.color = new Color(0.3f, 0.6f, 1f);

            itemToggle.targetGraphic = itemBgImage;
            itemToggle.graphic = checkImage;
            itemToggle.isOn = true;

            var itemLabelGo = new GameObject("Item Label");
            itemLabelGo.transform.SetParent(itemGo.transform, false);
            var itemLabelRect = itemLabelGo.AddComponent<RectTransform>();
            itemLabelRect.anchorMin = Vector2.zero;
            itemLabelRect.anchorMax = Vector2.one;
            itemLabelRect.offsetMin = new Vector2(25, 0);
            itemLabelRect.offsetMax = Vector2.zero;
            var itemLabelText = AddTextComponent(itemLabelGo, "Option", 14, Color.black);

            if (usingTmpDropdown)
            {
                _tmpDropdownType.GetProperty("captionText")?.SetValue(dropdownComp, captionText);
                _tmpDropdownType.GetProperty("itemText")?.SetValue(dropdownComp, itemLabelText);
                _tmpDropdownType.GetProperty("template")?.SetValue(dropdownComp, templateRect);
            }
            else
            {
                var dd = (Dropdown)dropdownComp;
                dd.captionText = captionText as Text;
                dd.itemText = itemLabelText as Text;
                dd.template = templateRect;
            }

            templateGo.SetActive(false);

            var optionList = new List<string>();
            if (!string.IsNullOrEmpty(options))
            {
                foreach (var opt in options.Split(','))
                {
                    var trimmed = opt.Trim();
                    if (!string.IsNullOrEmpty(trimmed))
                        optionList.Add(trimmed);
                }
            }
            if (optionList.Count == 0)
                optionList.AddRange(new[] { "Option A", "Option B", "Option C" });

            if (usingTmpDropdown)
            {
                var addMethod = _tmpDropdownType.GetMethod("AddOptions", new[] { typeof(List<string>) });
                addMethod?.Invoke(dropdownComp, new object[] { optionList });
            }
            else
            {
                ((Dropdown)dropdownComp).AddOptions(optionList);
            }

            Undo.RegisterCreatedObjectUndo(go, "Create Dropdown");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                optionCount = optionList.Count
            };
        }

        public static object UICreateScrollview(
            string name = "ScrollView", string parent = null,
            float width = 300, float height = 200,
            bool horizontal = false, bool vertical = true,
            string movementType = "Elastic",
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? posX = null, float? posY = null)
        {
            if (!SkillParamUtil.TryParseRequiredEnum<ScrollRect.MovementType>(movementType, "movementType", out var mt, out var movementTypeError))
                return movementTypeError;

            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width, height);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var scrollRect = go.AddComponent<ScrollRect>();
            scrollRect.horizontal = horizontal;
            scrollRect.vertical = vertical;
            scrollRect.movementType = mt;

            var bgImage = go.AddComponent<Image>();
            bgImage.color = new Color(0.1f, 0.1f, 0.1f, 0.5f);

            var viewportGo = new GameObject("Viewport");
            viewportGo.transform.SetParent(go.transform, false);
            var viewportRect = viewportGo.AddComponent<RectTransform>();
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.sizeDelta = Vector2.zero;
            viewportGo.AddComponent<RectMask2D>();
            var viewportImage = viewportGo.AddComponent<Image>();
            viewportImage.color = new Color(1, 1, 1, 0);

            var contentGo = new GameObject("Content");
            contentGo.transform.SetParent(viewportGo.transform, false);
            var contentRect = contentGo.AddComponent<RectTransform>();
            contentRect.anchorMin = new Vector2(0, 1);
            contentRect.anchorMax = Vector2.one;
            contentRect.pivot = new Vector2(0.5f, 1);
            contentRect.sizeDelta = new Vector2(0, 400);

            scrollRect.content = contentRect;
            scrollRect.viewport = viewportRect;

            Undo.RegisterCreatedObjectUndo(go, "Create ScrollView");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                horizontal,
                vertical
            };
        }

        public static object UICreateRawImage(string name = "RawImage", string parent = null, string texturePath = null,
            float width = 100, float height = 100,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? r = null, float? g = null, float? b = null, float? a = null,
            float? posX = null, float? posY = null)
        {
            Texture texture = null;
            if (!string.IsNullOrEmpty(texturePath))
            {
                texture = AssetDatabase.LoadAssetAtPath<Texture>(texturePath);
                if (texture == null)
                    return new { error = $"Texture not found: {texturePath}" };
            }

            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            rectTransform.sizeDelta = new Vector2(width, height);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var rawImage = go.AddComponent<RawImage>();
            if (texture != null)
                rawImage.texture = texture;
            if (r.HasValue || g.HasValue || b.HasValue || a.HasValue)
                rawImage.color = new Color(r ?? 1f, g ?? 1f, b ?? 1f, a ?? 1f);

            Undo.RegisterCreatedObjectUndo(go, "Create RawImage");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                hasTexture = rawImage.texture != null
            };
        }

        public static object UICreateScrollbar(
            string name = "Scrollbar", string parent = null,
            string direction = "BottomToTop", float value = 0, float size = 0.2f, int numberOfSteps = 0,
            string parentEntityId = null, int parentInstanceId = 0, string parentPath = null,
            float? width = null, float? height = null, float? posX = null, float? posY = null)
        {
            // Resolve first: direction determines the sizeDelta axis below.
            if (!SkillParamUtil.TryParseRequiredEnum<Scrollbar.Direction>(direction, "direction", out var dir, out var directionError))
                return directionError;

            var (parentGo, parentError) = ResolveUiParent(parent, parentInstanceId, parentPath, parentEntityId);
            if (parentError != null) return parentError;
            if (parentGo == null) return new { error = "Parent not found and could not create Canvas" };

            var go = new GameObject(name);
            go.transform.SetParent(parentGo.transform, false);

            var rectTransform = go.AddComponent<RectTransform>();
            var isHorizontal = dir == Scrollbar.Direction.LeftToRight || dir == Scrollbar.Direction.RightToLeft;
            var defaultSize = isHorizontal ? new Vector2(160, 20) : new Vector2(20, 160);
            rectTransform.sizeDelta = new Vector2(width ?? defaultSize.x, height ?? defaultSize.y);
            ApplyOptionalCreatePosition(rectTransform, posX, posY);

            var bgImage = go.AddComponent<Image>();
            bgImage.color = new Color(0.8f, 0.8f, 0.8f);

            var slideAreaGo = new GameObject("Sliding Area");
            slideAreaGo.transform.SetParent(go.transform, false);
            var slideAreaRect = slideAreaGo.AddComponent<RectTransform>();
            slideAreaRect.anchorMin = Vector2.zero;
            slideAreaRect.anchorMax = Vector2.one;
            slideAreaRect.offsetMin = new Vector2(10, 10);
            slideAreaRect.offsetMax = new Vector2(-10, -10);

            var handleGo = new GameObject("Handle");
            handleGo.transform.SetParent(slideAreaGo.transform, false);
            var handleRect = handleGo.AddComponent<RectTransform>();
            handleRect.sizeDelta = new Vector2(20, 20);
            var handleImage = handleGo.AddComponent<Image>();
            handleImage.color = Color.white;

            var scrollbar = go.AddComponent<Scrollbar>();
            scrollbar.handleRect = handleRect;
            scrollbar.targetGraphic = handleImage;
            scrollbar.value = value;
            scrollbar.size = size;
            scrollbar.numberOfSteps = numberOfSteps;
            scrollbar.direction = dir;

            Undo.RegisterCreatedObjectUndo(go, "Create Scrollbar");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                parent = parentGo.name,
                direction = scrollbar.direction.ToString()
            };
        }

        private static void ApplyOptionalCreateRect(RectTransform rect, float? width, float? height, float? posX, float? posY)
        {
            if (width.HasValue || height.HasValue)
            {
                // Explicit dimensions require centered non-stretch anchors so sizeDelta sets actual width/height.
                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(width ?? 100f, height ?? 100f);
            }
            ApplyOptionalCreatePosition(rect, posX, posY);
        }

        private static void ApplyOptionalCreatePosition(RectTransform rect, float? posX, float? posY)
        {
            if (posX.HasValue || posY.HasValue)
            {
                var pos = rect.anchoredPosition;
                if (posX.HasValue) pos.x = posX.Value;
                if (posY.HasValue) pos.y = posY.Value;
                rect.anchoredPosition = pos;
            }
        }

        // ==================================================================================
        // add_layout action (LayoutElement, CanvasGroup, Mask/RectMask2D, Outline/Shadow, LayoutGroup)
        // ==================================================================================

        private static object UIAddLayout(
            string name, int instanceId, string path, string entityId, string kind,
            float? minWidth, float? minHeight, float? preferredWidth, float? preferredHeight,
            float? flexibleWidth, float? flexibleHeight, bool? ignoreLayout, int? layoutPriority,
            float? alpha, bool? interactable, bool? blocksRaycasts, bool? ignoreParentGroups,
            string maskType, bool? showMaskGraphic,
            string effectType, float? r, float? g, float? b, float? a,
            float? distanceX, float? distanceY, bool? useGraphicAlpha,
            string layoutType, float? spacing,
            float? paddingLeft, float? paddingRight, float? paddingTop, float? paddingBottom,
            int? gridColumns, float? cellSizeX, float? cellSizeY, string childAlignment,
            bool? controlChildWidth, bool? controlChildHeight,
            bool? childForceExpandWidth, bool? childForceExpandHeight)
        {
            var resolvedKind = InferAddLayoutKind(
                kind, minWidth, minHeight, preferredWidth, preferredHeight, flexibleWidth, flexibleHeight,
                ignoreLayout, layoutPriority, alpha, interactable, blocksRaycasts, ignoreParentGroups,
                maskType, showMaskGraphic, effectType, distanceX, distanceY, useGraphicAlpha, layoutType);

            if (string.IsNullOrWhiteSpace(resolvedKind))
                return SkillParamUtil.InvalidValueError(kind, "kind", ValidAddLayoutKinds);

            switch (resolvedKind.Trim().ToLowerInvariant().Replace("_", "").Replace("-", ""))
            {
                case "layoutelement":
                    return UIAddLayoutElement(name, instanceId, path,
                        minWidth, minHeight, preferredWidth, preferredHeight,
                        flexibleWidth, flexibleHeight, ignoreLayout, layoutPriority, entityId);

                case "canvasgroup":
                    return UIAddCanvasGroup(name, instanceId, path,
                        alpha, interactable, blocksRaycasts, ignoreParentGroups, entityId);

                case "mask":
                    return UIAddMask(name, instanceId, path,
                        maskType ?? "Mask", showMaskGraphic ?? true, entityId);

                case "rectmask2d":
                    return UIAddMask(name, instanceId, path,
                        maskType ?? "RectMask2D", showMaskGraphic ?? true, entityId);

                case "outline":
                    return UIAddOutline(name, instanceId, path,
                        effectType ?? "Outline", r ?? 0f, g ?? 0f, b ?? 0f, a ?? 0.5f,
                        distanceX ?? 1f, distanceY ?? -1f, useGraphicAlpha ?? true, entityId);

                case "shadow":
                    return UIAddOutline(name, instanceId, path,
                        effectType ?? "Shadow", r ?? 0f, g ?? 0f, b ?? 0f, a ?? 0.5f,
                        distanceX ?? 1f, distanceY ?? -1f, useGraphicAlpha ?? true, entityId);

                case "vertical":
                case "verticallayoutgroup":
                    return UILayoutChildren(name, instanceId, path, "Vertical",
                        spacing ?? 10f, paddingLeft ?? 0f, paddingRight ?? 0f, paddingTop ?? 0f, paddingBottom ?? 0f,
                        gridColumns ?? 3, childForceExpandWidth ?? false, childForceExpandHeight ?? false,
                        entityId, cellSizeX, cellSizeY, childAlignment, controlChildWidth, controlChildHeight);

                case "horizontal":
                case "horizontallayoutgroup":
                    return UILayoutChildren(name, instanceId, path, "Horizontal",
                        spacing ?? 10f, paddingLeft ?? 0f, paddingRight ?? 0f, paddingTop ?? 0f, paddingBottom ?? 0f,
                        gridColumns ?? 3, childForceExpandWidth ?? false, childForceExpandHeight ?? false,
                        entityId, cellSizeX, cellSizeY, childAlignment, controlChildWidth, controlChildHeight);

                case "grid":
                case "gridlayoutgroup":
                    return UILayoutChildren(name, instanceId, path, "Grid",
                        spacing ?? 10f, paddingLeft ?? 0f, paddingRight ?? 0f, paddingTop ?? 0f, paddingBottom ?? 0f,
                        gridColumns ?? 3, childForceExpandWidth ?? false, childForceExpandHeight ?? false,
                        entityId, cellSizeX, cellSizeY, childAlignment, controlChildWidth, controlChildHeight);

                default:
                    return SkillParamUtil.InvalidValueError(kind, "kind", ValidAddLayoutKinds);
            }
        }

        private static string InferAddLayoutKind(
            string kind,
            float? minWidth, float? minHeight, float? preferredWidth, float? preferredHeight,
            float? flexibleWidth, float? flexibleHeight, bool? ignoreLayout, int? layoutPriority,
            float? alpha, bool? interactable, bool? blocksRaycasts, bool? ignoreParentGroups,
            string maskType, bool? showMaskGraphic,
            string effectType, float? distanceX, float? distanceY, bool? useGraphicAlpha,
            string layoutType)
        {
            if (!string.IsNullOrWhiteSpace(kind)) return kind;
            if (!string.IsNullOrWhiteSpace(maskType) || showMaskGraphic.HasValue) return "rectMask2D";
            if (!string.IsNullOrWhiteSpace(effectType) || distanceX.HasValue || distanceY.HasValue || useGraphicAlpha.HasValue) return "outline";
            if (!string.IsNullOrWhiteSpace(layoutType)) return layoutType;
            if (alpha.HasValue || interactable.HasValue || blocksRaycasts.HasValue || ignoreParentGroups.HasValue) return "canvasGroup";
            if (minWidth.HasValue || minHeight.HasValue || preferredWidth.HasValue || preferredHeight.HasValue ||
                flexibleWidth.HasValue || flexibleHeight.HasValue || ignoreLayout.HasValue || layoutPriority.HasValue)
                return "layoutElement";
            return null;
        }

        private static object UIAddLayoutBatch(string items)
        {
            return BatchExecutor.Execute<BatchAddLayoutItem>(items, item => UIAddLayout(
                item.name, item.instanceId, item.path, item.entityId, item.kind ?? item.component,
                item.minWidth, item.minHeight, item.preferredWidth, item.preferredHeight,
                item.flexibleWidth, item.flexibleHeight, item.ignoreLayout, item.layoutPriority,
                item.alpha, item.interactable, item.blocksRaycasts, item.ignoreParentGroups,
                item.maskType, item.showMaskGraphic,
                item.effectType, item.r, item.g, item.b, item.a, item.distanceX, item.distanceY, item.useGraphicAlpha,
                item.layoutType, item.spacing,
                item.paddingLeft, item.paddingRight, item.paddingTop, item.paddingBottom,
                item.gridColumns, item.cellSizeX, item.cellSizeY, item.childAlignment,
                item.controlChildWidth, item.controlChildHeight,
                item.childForceExpandWidth ?? item.forceExpandWidth,
                item.childForceExpandHeight ?? item.forceExpandHeight),
                item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(),
                atomic: true);
        }

        private class BatchAddLayoutItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string kind { get; set; }
            public string component { get; set; }
            public float? minWidth { get; set; }
            public float? minHeight { get; set; }
            public float? preferredWidth { get; set; }
            public float? preferredHeight { get; set; }
            public float? flexibleWidth { get; set; }
            public float? flexibleHeight { get; set; }
            public bool? ignoreLayout { get; set; }
            public int? layoutPriority { get; set; }
            public float? alpha { get; set; }
            public bool? interactable { get; set; }
            public bool? blocksRaycasts { get; set; }
            public bool? ignoreParentGroups { get; set; }
            public string maskType { get; set; }
            public bool? showMaskGraphic { get; set; }
            public string effectType { get; set; }
            public float? r { get; set; }
            public float? g { get; set; }
            public float? b { get; set; }
            public float? a { get; set; }
            public float? distanceX { get; set; }
            public float? distanceY { get; set; }
            public bool? useGraphicAlpha { get; set; }
            public string layoutType { get; set; }
            public float? spacing { get; set; }
            public float? paddingLeft { get; set; }
            public float? paddingRight { get; set; }
            public float? paddingTop { get; set; }
            public float? paddingBottom { get; set; }
            public int? gridColumns { get; set; }
            public float? cellSizeX { get; set; }
            public float? cellSizeY { get; set; }
            public string childAlignment { get; set; }
            public bool? controlChildWidth { get; set; }
            public bool? controlChildHeight { get; set; }
            public bool? childForceExpandWidth { get; set; }
            public bool? childForceExpandHeight { get; set; }
            public bool? forceExpandWidth { get; set; }
            public bool? forceExpandHeight { get; set; }
        }

        public static object UIAddLayoutElement(
            string name = null, int instanceId = 0, string path = null,
            float? minWidth = null, float? minHeight = null,
            float? preferredWidth = null, float? preferredHeight = null,
            float? flexibleWidth = null, float? flexibleHeight = null,
            bool? ignoreLayout = null, int? layoutPriority = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var layout = go.GetComponent<LayoutElement>() ?? Undo.AddComponent<LayoutElement>(go);
            WorkflowManager.SnapshotObject(layout);
            Undo.RecordObject(layout, "Set LayoutElement");

            if (minWidth.HasValue) layout.minWidth = minWidth.Value;
            if (minHeight.HasValue) layout.minHeight = minHeight.Value;
            if (preferredWidth.HasValue) layout.preferredWidth = preferredWidth.Value;
            if (preferredHeight.HasValue) layout.preferredHeight = preferredHeight.Value;
            if (flexibleWidth.HasValue) layout.flexibleWidth = flexibleWidth.Value;
            if (flexibleHeight.HasValue) layout.flexibleHeight = flexibleHeight.Value;
            if (ignoreLayout.HasValue) layout.ignoreLayout = ignoreLayout.Value;
            if (layoutPriority.HasValue) layout.layoutPriority = layoutPriority.Value;

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                minWidth = layout.minWidth,
                minHeight = layout.minHeight,
                preferredWidth = layout.preferredWidth,
                preferredHeight = layout.preferredHeight,
                flexibleWidth = layout.flexibleWidth,
                flexibleHeight = layout.flexibleHeight,
                ignoreLayout = layout.ignoreLayout,
                layoutPriority = layout.layoutPriority
            };
        }

        public static object UIAddCanvasGroup(
            string name = null, int instanceId = 0, string path = null,
            float? alpha = null, bool? interactable = null,
            bool? blocksRaycasts = null, bool? ignoreParentGroups = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var group = go.GetComponent<CanvasGroup>();
            if (group == null)
            {
                group = go.AddComponent<CanvasGroup>();
                Undo.RegisterCreatedObjectUndo(group, "Add CanvasGroup");
            }
            WorkflowManager.SnapshotObject(group);
            Undo.RecordObject(group, "Set CanvasGroup");

            if (alpha.HasValue) group.alpha = alpha.Value;
            if (interactable.HasValue) group.interactable = interactable.Value;
            if (blocksRaycasts.HasValue) group.blocksRaycasts = blocksRaycasts.Value;
            if (ignoreParentGroups.HasValue) group.ignoreParentGroups = ignoreParentGroups.Value;

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                alpha = group.alpha,
                interactable = group.interactable,
                blocksRaycasts = group.blocksRaycasts,
                ignoreParentGroups = group.ignoreParentGroups
            };
        }

        public static object UIAddMask(
            string name = null, int instanceId = 0, string path = null,
            string maskType = "RectMask2D", bool showMaskGraphic = true, string entityId = null)
        {
            if (!ValidMaskTypes.Any(v => string.Equals(v, maskType, StringComparison.OrdinalIgnoreCase)))
                return SkillParamUtil.InvalidValueError(maskType, "maskType", ValidMaskTypes);

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Add Mask");

            string applied;
            if (maskType.Equals("Mask", StringComparison.OrdinalIgnoreCase))
            {
                if (go.GetComponent<Image>() == null)
                    Undo.AddComponent<Image>(go);
                var mask = go.GetComponent<Mask>() ?? Undo.AddComponent<Mask>(go);
                mask.showMaskGraphic = showMaskGraphic;
                applied = "Mask";
            }
            else
            {
                if (go.GetComponent<RectMask2D>() == null)
                    Undo.AddComponent<RectMask2D>(go);
                applied = "RectMask2D";
            }

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                maskType = applied,
                showMaskGraphic
            };
        }

        public static object UIAddOutline(
            string name = null, int instanceId = 0, string path = null,
            string effectType = "Outline",
            float r = 0, float g = 0, float b = 0, float a = 0.5f,
            float distanceX = 1, float distanceY = -1,
            bool useGraphicAlpha = true, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            bool isShadow = effectType != null && effectType.Equals("Shadow", StringComparison.OrdinalIgnoreCase);
            bool isOutline = effectType != null && effectType.Equals("Outline", StringComparison.OrdinalIgnoreCase);
            if (!isShadow && !isOutline)
                return SkillParamUtil.InvalidValueError(effectType, "effectType", ValidEffectTypes);

            WorkflowManager.SnapshotObject(go);
            Undo.RecordObject(go, "Add Effect");

            var effectColor = new Color(r, g, b, a);
            var effectDistance = new Vector2(distanceX, distanceY);

            Shadow addedEffect;
            string applied;
            if (isShadow)
            {
                var shadow = Undo.AddComponent<Shadow>(go);
                shadow.effectColor = effectColor;
                shadow.effectDistance = effectDistance;
                shadow.useGraphicAlpha = useGraphicAlpha;
                addedEffect = shadow;
                applied = "Shadow";
            }
            else
            {
                var outline = Undo.AddComponent<Outline>(go);
                outline.effectColor = effectColor;
                outline.effectDistance = effectDistance;
                outline.useGraphicAlpha = useGraphicAlpha;
                addedEffect = outline;
                applied = "Outline";
            }

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                effectType = applied,
                effectColor = $"({addedEffect.effectColor.r},{addedEffect.effectColor.g},{addedEffect.effectColor.b},{addedEffect.effectColor.a})",
                effectDistance = $"({addedEffect.effectDistance.x},{addedEffect.effectDistance.y})"
            };
        }

        // ==================================================================================
        // set_layout action (layout_children + set_anchor + set_rect)
        // ==================================================================================

        private static object UISetLayout(
            string name, int instanceId, string path, string entityId,
            string layoutType, float? spacing,
            float? paddingLeft, float? paddingRight, float? paddingTop, float? paddingBottom,
            int? gridColumns, float? cellSizeX, float? cellSizeY, string childAlignment,
            bool? controlChildWidth, bool? controlChildHeight,
            bool? childForceExpandWidth, bool? childForceExpandHeight,
            string preset, bool? setPivot, bool? setPosition,
            float? posX, float? posY, float? width, float? height,
            float? left, float? right, float? top, float? bottom)
        {
            bool wantsLayout = !string.IsNullOrEmpty(layoutType);
            bool wantsAnchor = !string.IsNullOrEmpty(preset);
            bool wantsRect = width.HasValue || height.HasValue || posX.HasValue || posY.HasValue ||
                             left.HasValue || right.HasValue || top.HasValue || bottom.HasValue;

            if (!wantsLayout && !wantsAnchor && !wantsRect)
            {
                return new
                {
                    error = "Provide at least one layout group (layoutType), anchor (preset), or rect (width/height/posX/posY/left/right/top/bottom) parameter.",
                    errorCode = SkillErrorCode.MissingParam.ToWireString()
                };
            }

            // Fast exact single-purpose paths
            if (wantsLayout && !wantsAnchor && !wantsRect)
            {
                return UILayoutChildren(name, instanceId, path, layoutType,
                    spacing ?? 10f, paddingLeft ?? 0f, paddingRight ?? 0f, paddingTop ?? 0f, paddingBottom ?? 0f,
                    gridColumns ?? 3, childForceExpandWidth ?? false, childForceExpandHeight ?? false,
                    entityId, cellSizeX, cellSizeY, childAlignment, controlChildWidth, controlChildHeight);
            }
            if (wantsAnchor && !wantsLayout && !wantsRect)
            {
                return UISetAnchor(name, instanceId, path, preset, setPivot ?? true, entityId, setPosition ?? false);
            }
            if (wantsRect && !wantsLayout && !wantsAnchor)
            {
                return UISetRect(name, instanceId, path, width, height, posX, posY, left, right, top, bottom, entityId);
            }

            // Combined path: validate all before writing
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var rect = go.GetComponent<RectTransform>();
            if (rect == null) return new { error = "GameObject has no RectTransform" };

            Vector2 anchorMin = default, anchorMax = default, pivot = default;
            if (wantsAnchor && !TryParseAnchorPreset(preset, out anchorMin, out anchorMax, out pivot))
                return SkillParamUtil.InvalidValueError(preset, "preset", ValidAnchorPresets);

            if (wantsLayout && !ValidLayoutTypes.Any(v => string.Equals(v, layoutType, StringComparison.OrdinalIgnoreCase)))
                return SkillParamUtil.InvalidValueError(layoutType, "layoutType", ValidLayoutTypes);

            TextAnchor? parsedChildAlignment = null;
            if (!string.IsNullOrEmpty(childAlignment))
            {
                if (!SkillParamUtil.TryParseRequiredEnum<TextAnchor>(childAlignment, "childAlignment", out var ca, out var caErr))
                    return caErr;
                parsedChildAlignment = ca;
            }

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["name"] = go.name,
                ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                ["instanceId"] = UnityObjectIdUtility.GetObjectId(go)
            };

            if (wantsAnchor || wantsRect)
            {
                WorkflowManager.SnapshotObject(rect);
                Undo.RecordObject(rect, "Set UI Layout");
                if (wantsAnchor)
                {
                    rect.anchorMin = anchorMin;
                    rect.anchorMax = anchorMax;
                    if (setPivot ?? true) rect.pivot = pivot;
                    if (setPosition == true) rect.anchoredPosition = Vector2.zero;
                    result["preset"] = preset;
                    result["anchorMin"] = SkillParamUtil.FormatVector2(rect.anchorMin);
                    result["anchorMax"] = SkillParamUtil.FormatVector2(rect.anchorMax);
                }
                if (wantsRect)
                {
                    ApplySimpleRect(rect, width, height, posX, posY, left, right, top, bottom);
                    result["sizeDelta"] = SkillParamUtil.FormatVector2(rect.sizeDelta);
                    result["anchoredPosition"] = SkillParamUtil.FormatVector2(rect.anchoredPosition);
                }
            }

            if (wantsLayout)
            {
                ApplyLayoutChildrenGroup(go, rect, layoutType,
                    spacing ?? 10f, paddingLeft ?? 0f, paddingRight ?? 0f, paddingTop ?? 0f, paddingBottom ?? 0f,
                    gridColumns ?? 3, childForceExpandWidth ?? false, childForceExpandHeight ?? false,
                    cellSizeX, cellSizeY, parsedChildAlignment, controlChildWidth, controlChildHeight);
                result["parent"] = go.name;
                result["layoutType"] = layoutType;
                result["childCount"] = rect.childCount;
            }

            return result;
        }

        private static object UISetLayoutBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetLayoutItem>(items, item => UISetLayout(
                item.name, item.instanceId, item.path, item.entityId,
                item.layoutType, item.spacing,
                item.paddingLeft, item.paddingRight, item.paddingTop, item.paddingBottom,
                item.gridColumns, item.cellSizeX, item.cellSizeY, item.childAlignment,
                item.controlChildWidth, item.controlChildHeight,
                item.childForceExpandWidth ?? item.forceExpandWidth,
                item.childForceExpandHeight ?? item.forceExpandHeight,
                item.preset, item.setPivot, item.setPosition,
                item.posX ?? item.x, item.posY ?? item.y, item.width, item.height,
                item.left, item.right, item.top, item.bottom),
                item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(),
                atomic: true);
        }

        private class BatchSetLayoutItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string layoutType { get; set; }
            public float? spacing { get; set; }
            public float? paddingLeft { get; set; }
            public float? paddingRight { get; set; }
            public float? paddingTop { get; set; }
            public float? paddingBottom { get; set; }
            public int? gridColumns { get; set; }
            public float? cellSizeX { get; set; }
            public float? cellSizeY { get; set; }
            public string childAlignment { get; set; }
            public bool? controlChildWidth { get; set; }
            public bool? controlChildHeight { get; set; }
            public bool? childForceExpandWidth { get; set; }
            public bool? childForceExpandHeight { get; set; }
            public bool? forceExpandWidth { get; set; }
            public bool? forceExpandHeight { get; set; }
            public string preset { get; set; }
            public bool? setPivot { get; set; }
            public bool? setPosition { get; set; }
            public float? x { get; set; }
            public float? y { get; set; }
            public float? posX { get; set; }
            public float? posY { get; set; }
            public float? width { get; set; }
            public float? height { get; set; }
            public float? left { get; set; }
            public float? right { get; set; }
            public float? top { get; set; }
            public float? bottom { get; set; }
        }

        public static object UISetAnchor(string name = null, int instanceId = 0, string path = null,
            string preset = "MiddleCenter", bool setPivot = true, string entityId = null, bool setPosition = false)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var rect = go.GetComponent<RectTransform>();
            if (rect == null) return new { error = "GameObject has no RectTransform" };

            if (!TryParseAnchorPreset(preset, out var anchorMin, out var anchorMax, out var pivot))
                return SkillParamUtil.InvalidValueError(preset, "preset", ValidAnchorPresets);

            WorkflowManager.SnapshotObject(rect);
            Undo.RecordObject(rect, "Set Anchor");

            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            if (setPivot) rect.pivot = pivot;
            if (setPosition) rect.anchoredPosition = Vector2.zero;

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                preset,
                anchorMin = SkillParamUtil.FormatVector2(anchorMin),
                anchorMax = SkillParamUtil.FormatVector2(anchorMax)
            };
        }

        private static bool TryParseAnchorPreset(string preset, out Vector2 anchorMin, out Vector2 anchorMax, out Vector2 pivot)
        {
            anchorMin = anchorMax = pivot = new Vector2(0.5f, 0.5f);
            if (string.IsNullOrWhiteSpace(preset)) return false;
            switch (preset.ToLowerInvariant().Replace(" ", ""))
            {
                case "topleft":
                    anchorMin = anchorMax = new Vector2(0, 1); pivot = new Vector2(0, 1); return true;
                case "topcenter":
                    anchorMin = anchorMax = new Vector2(0.5f, 1); pivot = new Vector2(0.5f, 1); return true;
                case "topright":
                    anchorMin = anchorMax = new Vector2(1, 1); pivot = new Vector2(1, 1); return true;
                case "middleleft":
                    anchorMin = anchorMax = new Vector2(0, 0.5f); pivot = new Vector2(0, 0.5f); return true;
                case "middlecenter":
                    anchorMin = anchorMax = new Vector2(0.5f, 0.5f); pivot = new Vector2(0.5f, 0.5f); return true;
                case "middleright":
                    anchorMin = anchorMax = new Vector2(1, 0.5f); pivot = new Vector2(1, 0.5f); return true;
                case "bottomleft":
                    anchorMin = anchorMax = new Vector2(0, 0); pivot = new Vector2(0, 0); return true;
                case "bottomcenter":
                    anchorMin = anchorMax = new Vector2(0.5f, 0); pivot = new Vector2(0.5f, 0); return true;
                case "bottomright":
                    anchorMin = anchorMax = new Vector2(1, 0); pivot = new Vector2(1, 0); return true;
                case "stretchhorizontal":
                    anchorMin = new Vector2(0, 0.5f); anchorMax = new Vector2(1, 0.5f); pivot = new Vector2(0.5f, 0.5f); return true;
                case "stretchvertical":
                    anchorMin = new Vector2(0.5f, 0); anchorMax = new Vector2(0.5f, 1); pivot = new Vector2(0.5f, 0.5f); return true;
                case "stretchall":
                    anchorMin = Vector2.zero; anchorMax = Vector2.one; pivot = new Vector2(0.5f, 0.5f); return true;
                default:
                    return false;
            }
        }

        public static object UISetRect(
            string name = null, int instanceId = 0, string path = null,
            float? width = null, float? height = null,
            float? posX = null, float? posY = null,
            float? left = null, float? right = null, float? top = null, float? bottom = null,
            string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var rect = go.GetComponent<RectTransform>();
            if (rect == null) return new { error = "GameObject has no RectTransform" };

            WorkflowManager.SnapshotObject(rect);
            Undo.RecordObject(rect, "Set Rect");
            ApplySimpleRect(rect, width, height, posX, posY, left, right, top, bottom);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                sizeDelta = SkillParamUtil.FormatVector2(rect.sizeDelta),
                anchoredPosition = SkillParamUtil.FormatVector2(rect.anchoredPosition)
            };
        }

        private static void ApplySimpleRect(RectTransform rect,
            float? width, float? height, float? posX, float? posY,
            float? left, float? right, float? top, float? bottom)
        {
            if (width.HasValue || height.HasValue)
            {
                var size = rect.sizeDelta;
                if (width.HasValue) size.x = width.Value;
                if (height.HasValue) size.y = height.Value;
                rect.sizeDelta = size;
            }
            if (posX.HasValue || posY.HasValue)
            {
                var pos = rect.anchoredPosition;
                if (posX.HasValue) pos.x = posX.Value;
                if (posY.HasValue) pos.y = posY.Value;
                rect.anchoredPosition = pos;
            }
            if (left.HasValue || bottom.HasValue)
            {
                var min = rect.offsetMin;
                if (left.HasValue) min.x = left.Value;
                if (bottom.HasValue) min.y = bottom.Value;
                rect.offsetMin = min;
            }
            if (right.HasValue || top.HasValue)
            {
                var max = rect.offsetMax;
                if (right.HasValue) max.x = -right.Value;
                if (top.HasValue) max.y = -top.Value;
                rect.offsetMax = max;
            }
        }

        public static object UILayoutChildren(
            string name = null, int instanceId = 0, string path = null,
            string layoutType = "Vertical",
            float spacing = 10f,
            float paddingLeft = 0, float paddingRight = 0, float paddingTop = 0, float paddingBottom = 0,
            int gridColumns = 3,
            bool childForceExpandWidth = false, bool childForceExpandHeight = false,
            string entityId = null,
            float? cellSizeX = null, float? cellSizeY = null, string childAlignment = null,
            bool? controlChildWidth = null, bool? controlChildHeight = null)
        {
            if (!ValidLayoutTypes.Any(v => string.Equals(v, layoutType, StringComparison.OrdinalIgnoreCase)))
                return SkillParamUtil.InvalidValueError(layoutType, "layoutType", ValidLayoutTypes);

            TextAnchor? parsedAlignment = null;
            if (!string.IsNullOrEmpty(childAlignment))
            {
                if (!SkillParamUtil.TryParseRequiredEnum<TextAnchor>(childAlignment, "childAlignment", out var ca, out var caErr))
                    return caErr;
                parsedAlignment = ca;
            }

            var (parentGo, findErr) = GameObjectFinder.FindOrError(name: name, instanceId: instanceId, path: path, entityId: entityId);
            if (findErr != null) return findErr;

            var rect = parentGo.GetComponent<RectTransform>();
            if (rect == null) return new { error = "Parent has no RectTransform" };

            ApplyLayoutChildrenGroup(parentGo, rect, layoutType,
                spacing, paddingLeft, paddingRight, paddingTop, paddingBottom,
                gridColumns, childForceExpandWidth, childForceExpandHeight,
                cellSizeX, cellSizeY, parsedAlignment, controlChildWidth, controlChildHeight);

            return new
            {
                success = true,
                name = parentGo.name,
                entityId = UnityObjectIdUtility.GetEntityId(parentGo),
                instanceId = UnityObjectIdUtility.GetObjectId(parentGo),
                parent = parentGo.name,
                layoutType,
                childCount = rect.childCount
            };
        }

        private static void ApplyLayoutChildrenGroup(
            GameObject parentGo, RectTransform rect, string layoutType,
            float spacing, float paddingLeft, float paddingRight, float paddingTop, float paddingBottom,
            int gridColumns, bool childForceExpandWidth, bool childForceExpandHeight,
            float? cellSizeX, float? cellSizeY, TextAnchor? childAlignment,
            bool? controlChildWidth, bool? controlChildHeight)
        {
            WorkflowManager.SnapshotObject(parentGo);
            Undo.RecordObject(parentGo, "Add Layout");

            var existingV = parentGo.GetComponent<VerticalLayoutGroup>();
            var existingH = parentGo.GetComponent<HorizontalLayoutGroup>();
            var existingG = parentGo.GetComponent<GridLayoutGroup>();
            if (existingV) Undo.DestroyObjectImmediate(existingV);
            if (existingH) Undo.DestroyObjectImmediate(existingH);
            if (existingG) Undo.DestroyObjectImmediate(existingG);

            var padding = new RectOffset((int)paddingLeft, (int)paddingRight, (int)paddingTop, (int)paddingBottom);
            var lower = layoutType.Trim().ToLowerInvariant();
            switch (lower)
            {
                case "vertical":
                    var vLayout = Undo.AddComponent<VerticalLayoutGroup>(parentGo);
                    vLayout.spacing = spacing;
                    vLayout.padding = padding;
                    vLayout.childForceExpandWidth = childForceExpandWidth;
                    vLayout.childForceExpandHeight = childForceExpandHeight;
                    if (childAlignment.HasValue) vLayout.childAlignment = childAlignment.Value;
                    if (controlChildWidth.HasValue) vLayout.childControlWidth = controlChildWidth.Value;
                    if (controlChildHeight.HasValue) vLayout.childControlHeight = controlChildHeight.Value;
                    break;
                case "horizontal":
                    var hLayout = Undo.AddComponent<HorizontalLayoutGroup>(parentGo);
                    hLayout.spacing = spacing;
                    hLayout.padding = padding;
                    hLayout.childForceExpandWidth = childForceExpandWidth;
                    hLayout.childForceExpandHeight = childForceExpandHeight;
                    if (childAlignment.HasValue) hLayout.childAlignment = childAlignment.Value;
                    if (controlChildWidth.HasValue) hLayout.childControlWidth = controlChildWidth.Value;
                    if (controlChildHeight.HasValue) hLayout.childControlHeight = controlChildHeight.Value;
                    break;
                case "grid":
                    var gLayout = Undo.AddComponent<GridLayoutGroup>(parentGo);
                    gLayout.spacing = new Vector2(spacing, spacing);
                    gLayout.padding = padding;
                    gLayout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                    gLayout.constraintCount = gridColumns;
                    if (childAlignment.HasValue) gLayout.childAlignment = childAlignment.Value;
                    if (cellSizeX.HasValue || cellSizeY.HasValue)
                    {
                        var cur = gLayout.cellSize;
                        gLayout.cellSize = new Vector2(cellSizeX ?? cur.x, cellSizeY ?? cur.y);
                    }
                    else if (rect.childCount > 0)
                    {
                        var firstChild = rect.GetChild(0).GetComponent<RectTransform>();
                        if (firstChild != null)
                            gLayout.cellSize = firstChild.sizeDelta;
                    }
                    break;
            }

            if (parentGo.GetComponent<ContentSizeFitter>() == null)
            {
                var fitter = Undo.AddComponent<ContentSizeFitter>(parentGo);
                fitter.verticalFit = lower == "vertical"
                    ? ContentSizeFitter.FitMode.PreferredSize
                    : ContentSizeFitter.FitMode.Unconstrained;
                fitter.horizontalFit = lower == "horizontal"
                    ? ContentSizeFitter.FitMode.PreferredSize
                    : ContentSizeFitter.FitMode.Unconstrained;
            }
        }

        // ==================================================================================
        // configure action (Text + Image + Selectable + RectTransform + items batch)
        // ==================================================================================

        private static object UIConfigure(
            string name, int instanceId, string path, string entityId,
            string text, float? fontSize,
            string type, string fillMethod, float? fillAmount, bool? fillClockwise, int? fillOrigin,
            bool? preserveAspect, string spritePath, float? pixelsPerUnitMultiplier,
            string transition, bool? interactable, string navigationMode,
            float? normalR, float? normalG, float? normalB, float? normalA,
            float? highlightedR, float? highlightedG, float? highlightedB, float? highlightedA,
            float? pressedR, float? pressedG, float? pressedB, float? pressedA,
            float? disabledR, float? disabledG, float? disabledB, float? disabledA,
            float? colorMultiplier, float? fadeDuration,
            string preset, bool? setPivot, bool? setPosition,
            float? anchorMinX, float? anchorMinY, float? anchorMaxX, float? anchorMaxY,
            float? pivotX, float? pivotY,
            float? anchoredPosX, float? anchoredPosY, float? anchoredPosZ,
            float? sizeDeltaX, float? sizeDeltaY,
            float? offsetMinX, float? offsetMinY, float? offsetMaxX, float? offsetMaxY,
            float? left, float? right, float? top, float? bottom,
            float? localPosX, float? localPosY, float? localPosZ,
            float? localRotX, float? localRotY, float? localRotZ,
            float? localScaleX, float? localScaleY, float? localScaleZ,
            float? width, float? height)
        {
            if (ValidateOptionalFontSize(fontSize) is object fontSizeErr) return fontSizeErr;

            bool wantsText = text != null || fontSize.HasValue;
            bool wantsImage = !string.IsNullOrEmpty(type) || !string.IsNullOrEmpty(fillMethod) ||
                              fillAmount.HasValue || fillClockwise.HasValue || fillOrigin.HasValue ||
                              preserveAspect.HasValue || !string.IsNullOrEmpty(spritePath) ||
                              pixelsPerUnitMultiplier.HasValue;
            bool wantsSelectable = !string.IsNullOrEmpty(transition) || interactable.HasValue ||
                                   !string.IsNullOrEmpty(navigationMode) ||
                                   normalR.HasValue || normalG.HasValue || normalB.HasValue || normalA.HasValue ||
                                   highlightedR.HasValue || highlightedG.HasValue || highlightedB.HasValue || highlightedA.HasValue ||
                                   pressedR.HasValue || pressedG.HasValue || pressedB.HasValue || pressedA.HasValue ||
                                   disabledR.HasValue || disabledG.HasValue || disabledB.HasValue || disabledA.HasValue ||
                                   colorMultiplier.HasValue || fadeDuration.HasValue;
            bool wantsRect = !string.IsNullOrEmpty(preset) ||
                             anchorMinX.HasValue || anchorMinY.HasValue || anchorMaxX.HasValue || anchorMaxY.HasValue ||
                             pivotX.HasValue || pivotY.HasValue ||
                             anchoredPosX.HasValue || anchoredPosY.HasValue || anchoredPosZ.HasValue ||
                             sizeDeltaX.HasValue || sizeDeltaY.HasValue ||
                             offsetMinX.HasValue || offsetMinY.HasValue || offsetMaxX.HasValue || offsetMaxY.HasValue ||
                             left.HasValue || right.HasValue || top.HasValue || bottom.HasValue ||
                             localPosX.HasValue || localPosY.HasValue || localPosZ.HasValue ||
                             localRotX.HasValue || localRotY.HasValue || localRotZ.HasValue ||
                             localScaleX.HasValue || localScaleY.HasValue || localScaleZ.HasValue ||
                             width.HasValue || height.HasValue;

            if (!wantsText && !wantsImage && !wantsSelectable && !wantsRect)
            {
                return new
                {
                    error = "Provide at least one property to configure (text, fontSize, Image, Selectable, or RectTransform fields).",
                    errorCode = SkillErrorCode.MissingParam.ToWireString()
                };
            }

            // Single-aspect fast paths preserve exact legacy return shapes and strict validation.
            if (wantsText && !wantsImage && !wantsSelectable && !wantsRect)
                return UISetText(name, instanceId, path, text, entityId, fontSize);
            if (wantsImage && !wantsText && !wantsSelectable && !wantsRect)
                return UISetImage(name, instanceId, path, type, fillMethod, fillAmount, fillClockwise,
                    fillOrigin, preserveAspect, spritePath, pixelsPerUnitMultiplier, entityId);
            if (wantsSelectable && !wantsText && !wantsImage && !wantsRect)
                return UIConfigureSelectable(name, instanceId, path, transition, interactable, navigationMode,
                    normalR, normalG, normalB, normalA, highlightedR, highlightedG, highlightedB, highlightedA,
                    pressedR, pressedG, pressedB, pressedA, disabledR, disabledG, disabledB, disabledA,
                    colorMultiplier, fadeDuration, entityId);
            if (wantsRect && !wantsText && !wantsImage && !wantsSelectable)
                return UISetRectTransformExtended(name, instanceId, path, entityId,
                    preset, setPivot, setPosition,
                    anchorMinX, anchorMinY, anchorMaxX, anchorMaxY, pivotX, pivotY,
                    anchoredPosX, anchoredPosY, anchoredPosZ, sizeDeltaX, sizeDeltaY,
                    offsetMinX, offsetMinY, offsetMaxX, offsetMaxY, left, right, top, bottom,
                    localPosX, localPosY, localPosZ, localRotX, localRotY, localRotZ,
                    localScaleX, localScaleY, localScaleZ, width, height);

            // Multi-aspect configure: validate EVERY requested component & enum BEFORE mutating anything.
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            Component tmpTextComp = null;
            Text legacyTextComp = null;
            if (wantsText && !TryResolveTextComponent(go, out tmpTextComp, out legacyTextComp))
                return new { error = "No Text component found (checked both TMP and Legacy UI)" };

            Image imageComp = null;
            Image.Type? imgType = null;
            Image.FillMethod? imgFillMethod = null;
            Sprite sprite = null;
            if (wantsImage)
            {
                imageComp = go.GetComponent<Image>();
                if (imageComp == null) return new { error = "No Image component found" };
                if (!SkillParamUtil.TryParseOptionalEnum<Image.Type>(type, "type", out imgType, out var typeErr))
                    return typeErr;
                if (!SkillParamUtil.TryParseOptionalEnum<Image.FillMethod>(fillMethod, "fillMethod", out imgFillMethod, out var fmErr))
                    return fmErr;
                if (!string.IsNullOrEmpty(spritePath))
                {
                    sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                    if (sprite == null) return new { error = $"Sprite not found: {spritePath}" };
                }
            }

            Selectable selectableComp = null;
            Selectable.Transition? selTrans = null;
            Navigation.Mode? selNav = null;
            if (wantsSelectable)
            {
                selectableComp = go.GetComponent<Selectable>();
                if (selectableComp == null) return new { error = "No Selectable component found (Button, Toggle, Slider, etc.)" };
                if (!SkillParamUtil.TryParseOptionalEnum<Selectable.Transition>(transition, "transition", out selTrans, out var trErr))
                    return trErr;
                if (!SkillParamUtil.TryParseOptionalEnum<Navigation.Mode>(navigationMode, "navigationMode", out selNav, out var navErr))
                    return navErr;
            }

            RectTransform rect = null;
            Vector2 presetMin = default, presetMax = default, presetPivot = default;
            if (wantsRect)
            {
                rect = go.GetComponent<RectTransform>();
                if (rect == null) return new { error = "GameObject has no RectTransform" };
                if (!string.IsNullOrEmpty(preset) && !TryParseAnchorPreset(preset, out presetMin, out presetMax, out presetPivot))
                    return SkillParamUtil.InvalidValueError(preset, "preset", ValidAnchorPresets);
            }

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["name"] = go.name,
                ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                ["instanceId"] = UnityObjectIdUtility.GetObjectId(go),
                ["path"] = GameObjectFinder.GetPath(go)
            };

            if (wantsText)
            {
                if (tmpTextComp != null)
                {
                    WorkflowManager.SnapshotObject(tmpTextComp);
                    Undo.RecordObject(tmpTextComp, "Configure UI Text");
                    if (text != null) SetTextOnComponent(tmpTextComp, text);
                    if (fontSize.HasValue) SetFontSizeOnComponent(tmpTextComp, fontSize.Value);
                    if (text != null) result["text"] = text;
                    if (fontSize.HasValue) result["fontSize"] = fontSize.Value;
                    result["usingTMP"] = true;
                }
                else
                {
                    WorkflowManager.SnapshotObject(legacyTextComp);
                    Undo.RecordObject(legacyTextComp, "Configure UI Text");
                    if (text != null) legacyTextComp.text = text;
                    if (fontSize.HasValue) legacyTextComp.fontSize = Mathf.RoundToInt(fontSize.Value);
                    if (text != null) result["text"] = text;
                    if (fontSize.HasValue) result["fontSize"] = legacyTextComp.fontSize;
                    result["usingTMP"] = false;
                }
            }

            if (wantsImage)
            {
                WorkflowManager.SnapshotObject(imageComp);
                Undo.RecordObject(imageComp, "Configure UI Image");
                if (imgType.HasValue) imageComp.type = imgType.Value;
                if (imgFillMethod.HasValue) imageComp.fillMethod = imgFillMethod.Value;
                if (fillAmount.HasValue) imageComp.fillAmount = fillAmount.Value;
                if (fillClockwise.HasValue) imageComp.fillClockwise = fillClockwise.Value;
                if (fillOrigin.HasValue) imageComp.fillOrigin = fillOrigin.Value;
                if (preserveAspect.HasValue) imageComp.preserveAspect = preserveAspect.Value;
                if (pixelsPerUnitMultiplier.HasValue) imageComp.pixelsPerUnitMultiplier = pixelsPerUnitMultiplier.Value;
                if (sprite != null) imageComp.sprite = sprite;

                result["type"] = imageComp.type.ToString();
                result["fillMethod"] = imageComp.fillMethod.ToString();
                result["fillAmount"] = imageComp.fillAmount;
                result["preserveAspect"] = imageComp.preserveAspect;
            }

            if (wantsSelectable)
            {
                ApplySelectableProperties(selectableComp, selTrans, interactable, selNav,
                    normalR, normalG, normalB, normalA, highlightedR, highlightedG, highlightedB, highlightedA,
                    pressedR, pressedG, pressedB, pressedA, disabledR, disabledG, disabledB, disabledA,
                    colorMultiplier, fadeDuration);
                result["transition"] = selectableComp.transition.ToString();
                result["interactable"] = selectableComp.interactable;
                result["navigationMode"] = selectableComp.navigation.mode.ToString();
            }

            if (wantsRect)
            {
                WorkflowManager.SnapshotObject(rect);
                Undo.RecordObject(rect, "Configure UI RectTransform");
                if (!string.IsNullOrEmpty(preset))
                {
                    rect.anchorMin = presetMin;
                    rect.anchorMax = presetMax;
                    if (setPivot ?? true) rect.pivot = presetPivot;
                    if (setPosition == true) rect.anchoredPosition = Vector2.zero;
                    result["preset"] = preset;
                }
                ApplyRectTransform(rect,
                    anchorMinX, anchorMinY, anchorMaxX, anchorMaxY, pivotX, pivotY,
                    anchoredPosX, anchoredPosY, anchoredPosZ, sizeDeltaX, sizeDeltaY,
                    offsetMinX ?? left, offsetMinY ?? bottom,
                    offsetMaxX ?? (right.HasValue ? -right.Value : (float?)null),
                    offsetMaxY ?? (top.HasValue ? -top.Value : (float?)null),
                    localPosX, localPosY, localPosZ, localRotX, localRotY, localRotZ,
                    localScaleX, localScaleY, localScaleZ, width, height);
                EditorUtility.SetDirty(rect);

                result["anchorMin"] = ToObject(rect.anchorMin);
                result["anchorMax"] = ToObject(rect.anchorMax);
                result["pivot"] = ToObject(rect.pivot);
                result["anchoredPosition3D"] = ToObject(rect.anchoredPosition3D);
                result["sizeDelta"] = ToObject(rect.sizeDelta);
                result["offsetMin"] = ToObject(rect.offsetMin);
                result["offsetMax"] = ToObject(rect.offsetMax);
                result["localPosition"] = ToObject(rect.localPosition);
                result["localEulerAngles"] = ToObject(rect.localEulerAngles);
                result["localScale"] = ToObject(rect.localScale);
                result["rect"] = new { width = rect.rect.width, height = rect.rect.height };
            }

            return result;
        }

        private static object UIConfigureBatch(string items, bool atomic)
        {
            var result = BatchExecutor.Execute<BatchConfigureItem>(items, item => UIConfigure(
                item.name, item.instanceId, item.path, item.entityId,
                item.text, item.fontSize,
                item.type, item.fillMethod, item.fillAmount, item.fillClockwise, item.fillOrigin,
                item.preserveAspect, item.spritePath, item.pixelsPerUnitMultiplier,
                item.transition, item.interactable, item.navigationMode,
                item.normalR, item.normalG, item.normalB, item.normalA,
                item.highlightedR, item.highlightedG, item.highlightedB, item.highlightedA,
                item.pressedR, item.pressedG, item.pressedB, item.pressedA,
                item.disabledR, item.disabledG, item.disabledB, item.disabledA,
                item.colorMultiplier, item.fadeDuration,
                item.preset, item.setPivot, item.setPosition,
                item.anchorMinX, item.anchorMinY, item.anchorMaxX, item.anchorMaxY,
                item.pivotX, item.pivotY,
                item.anchoredPosX ?? item.posX, item.anchoredPosY ?? item.posY, item.anchoredPosZ,
                item.sizeDeltaX, item.sizeDeltaY,
                item.offsetMinX, item.offsetMinY, item.offsetMaxX, item.offsetMaxY,
                item.left, item.right, item.top, item.bottom,
                item.localPosX, item.localPosY, item.localPosZ,
                item.localRotX, item.localRotY, item.localRotZ,
                item.localScaleX, item.localScaleY, item.localScaleZ,
                item.width, item.height),
                item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(),
                atomic: atomic);

            // A mixed result commits its successful edits through the router while preserving the failed items in results.
            if (!atomic && result is IDictionary<string, object> batch && (int)batch["successCount"] > 0 && (int)batch["failCount"] > 0)
            {
                batch.Remove("error");
                batch.Remove("errorCode");
                batch.Remove("retryStrategy");
                batch.Remove("suggestedFixes");
                batch["completed"] = true;
            }
            return result;
        }

        private class BatchConfigureItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string text { get; set; }
            public float? fontSize { get; set; }
            public string type { get; set; }
            public string fillMethod { get; set; }
            public float? fillAmount { get; set; }
            public bool? fillClockwise { get; set; }
            public int? fillOrigin { get; set; }
            public bool? preserveAspect { get; set; }
            public string spritePath { get; set; }
            public float? pixelsPerUnitMultiplier { get; set; }
            public string transition { get; set; }
            public bool? interactable { get; set; }
            public string navigationMode { get; set; }
            public float? normalR { get; set; }
            public float? normalG { get; set; }
            public float? normalB { get; set; }
            public float? normalA { get; set; }
            public float? highlightedR { get; set; }
            public float? highlightedG { get; set; }
            public float? highlightedB { get; set; }
            public float? highlightedA { get; set; }
            public float? pressedR { get; set; }
            public float? pressedG { get; set; }
            public float? pressedB { get; set; }
            public float? pressedA { get; set; }
            public float? disabledR { get; set; }
            public float? disabledG { get; set; }
            public float? disabledB { get; set; }
            public float? disabledA { get; set; }
            public float? colorMultiplier { get; set; }
            public float? fadeDuration { get; set; }
            public string preset { get; set; }
            public bool? setPivot { get; set; }
            public bool? setPosition { get; set; }
            public float? anchorMinX { get; set; }
            public float? anchorMinY { get; set; }
            public float? anchorMaxX { get; set; }
            public float? anchorMaxY { get; set; }
            public float? pivotX { get; set; }
            public float? pivotY { get; set; }
            public float? anchoredPosX { get; set; }
            public float? anchoredPosY { get; set; }
            public float? anchoredPosZ { get; set; }
            public float? posX { get; set; }
            public float? posY { get; set; }
            public float? sizeDeltaX { get; set; }
            public float? sizeDeltaY { get; set; }
            public float? offsetMinX { get; set; }
            public float? offsetMinY { get; set; }
            public float? offsetMaxX { get; set; }
            public float? offsetMaxY { get; set; }
            public float? left { get; set; }
            public float? right { get; set; }
            public float? top { get; set; }
            public float? bottom { get; set; }
            public float? localPosX { get; set; }
            public float? localPosY { get; set; }
            public float? localPosZ { get; set; }
            public float? localRotX { get; set; }
            public float? localRotY { get; set; }
            public float? localRotZ { get; set; }
            public float? localScaleX { get; set; }
            public float? localScaleY { get; set; }
            public float? localScaleZ { get; set; }
            public float? width { get; set; }
            public float? height { get; set; }
        }

        public static object UISetText(string name = null, int instanceId = 0, string path = null, string text = null, string entityId = null, float? fontSize = null)
        {
            if (ValidateOptionalFontSize(fontSize) is object fontSizeErr) return fontSizeErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            if (!TryResolveTextComponent(go, out var tmpComp, out var textComp))
                return new { error = "No Text component found (checked both TMP and Legacy UI)" };

            if (tmpComp != null)
            {
                WorkflowManager.SnapshotObject(tmpComp);
                Undo.RecordObject(tmpComp, "Set Text");
                if (text != null) SetTextOnComponent(tmpComp, text);
                if (fontSize.HasValue) SetFontSizeOnComponent(tmpComp, fontSize.Value);
                return new
                {
                    success = true,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    text = text ?? (_tmpTextType.GetProperty("text")?.GetValue(tmpComp) as string),
                    fontSize = _tmpTextType.GetProperty("fontSize")?.GetValue(tmpComp),
                    usingTMP = true
                };
            }

            WorkflowManager.SnapshotObject(textComp);
            Undo.RecordObject(textComp, "Set Text");
            if (text != null) textComp.text = text;
            if (fontSize.HasValue) textComp.fontSize = Mathf.RoundToInt(fontSize.Value);
            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                text = text ?? textComp.text,
                fontSize = textComp.fontSize,
                usingTMP = false
            };
        }

        public static object UISetImage(
            string name = null, int instanceId = 0, string path = null,
            string type = null, string fillMethod = null, float? fillAmount = null, bool? fillClockwise = null,
            int? fillOrigin = null, bool? preserveAspect = null, string spritePath = null,
            float? pixelsPerUnitMultiplier = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var image = go.GetComponent<Image>();
            if (image == null) return new { error = "No Image component found" };

            if (!SkillParamUtil.TryParseOptionalEnum<Image.Type>(type, "type", out var imgType, out var typeError))
                return typeError;
            if (!SkillParamUtil.TryParseOptionalEnum<Image.FillMethod>(fillMethod, "fillMethod", out var fm, out var fillMethodError))
                return fillMethodError;

            Sprite sprite = null;
            if (!string.IsNullOrEmpty(spritePath))
            {
                sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite == null)
                    return new { error = $"Sprite not found: {spritePath}" };
            }

            WorkflowManager.SnapshotObject(image);
            Undo.RecordObject(image, "Set Image");

            if (imgType.HasValue) image.type = imgType.Value;
            if (fm.HasValue) image.fillMethod = fm.Value;
            if (fillAmount.HasValue) image.fillAmount = fillAmount.Value;
            if (fillClockwise.HasValue) image.fillClockwise = fillClockwise.Value;
            if (fillOrigin.HasValue) image.fillOrigin = fillOrigin.Value;
            if (preserveAspect.HasValue) image.preserveAspect = preserveAspect.Value;
            if (pixelsPerUnitMultiplier.HasValue) image.pixelsPerUnitMultiplier = pixelsPerUnitMultiplier.Value;
            if (sprite != null) image.sprite = sprite;

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                type = image.type.ToString(),
                fillMethod = image.fillMethod.ToString(),
                fillAmount = image.fillAmount,
                preserveAspect = image.preserveAspect
            };
        }

        public static object UIConfigureSelectable(
            string name = null, int instanceId = 0, string path = null,
            string transition = null, bool? interactable = null, string navigationMode = null,
            float? normalR = null, float? normalG = null, float? normalB = null, float? normalA = null,
            float? highlightedR = null, float? highlightedG = null, float? highlightedB = null, float? highlightedA = null,
            float? pressedR = null, float? pressedG = null, float? pressedB = null, float? pressedA = null,
            float? disabledR = null, float? disabledG = null, float? disabledB = null, float? disabledA = null,
            float? colorMultiplier = null, float? fadeDuration = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var selectable = go.GetComponent<Selectable>();
            if (selectable == null) return new { error = "No Selectable component found (Button, Toggle, Slider, etc.)" };

            // Validate before any write so an invalid enum rejects the entire call without mutating colors or interactable.
            if (!SkillParamUtil.TryParseOptionalEnum<Selectable.Transition>(transition, "transition", out var trans, out var transitionError))
                return transitionError;
            if (!SkillParamUtil.TryParseOptionalEnum<Navigation.Mode>(navigationMode, "navigationMode", out var navMode, out var navigationModeError))
                return navigationModeError;

            ApplySelectableProperties(selectable, trans, interactable, navMode,
                normalR, normalG, normalB, normalA, highlightedR, highlightedG, highlightedB, highlightedA,
                pressedR, pressedG, pressedB, pressedA, disabledR, disabledG, disabledB, disabledA,
                colorMultiplier, fadeDuration);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                transition = selectable.transition.ToString(),
                interactable = selectable.interactable,
                navigationMode = selectable.navigation.mode.ToString()
            };
        }

        private static void ApplySelectableProperties(
            Selectable selectable,
            Selectable.Transition? trans, bool? interactable, Navigation.Mode? navMode,
            float? normalR, float? normalG, float? normalB, float? normalA,
            float? highlightedR, float? highlightedG, float? highlightedB, float? highlightedA,
            float? pressedR, float? pressedG, float? pressedB, float? pressedA,
            float? disabledR, float? disabledG, float? disabledB, float? disabledA,
            float? colorMultiplier, float? fadeDuration)
        {
            WorkflowManager.SnapshotObject(selectable);
            Undo.RecordObject(selectable, "Configure Selectable");

            if (interactable.HasValue)
                selectable.interactable = interactable.Value;
            if (trans.HasValue)
                selectable.transition = trans.Value;
            if (navMode.HasValue)
            {
                var nav = selectable.navigation;
                nav.mode = navMode.Value;
                selectable.navigation = nav;
            }

            var colors = selectable.colors;
            bool wroteColors = false;

            if (TryMergeColor(normalR, normalG, normalB, normalA, colors.normalColor, out var normalColor))
            {
                colors.normalColor = normalColor;
                wroteColors = true;
            }
            if (TryMergeColor(highlightedR, highlightedG, highlightedB, highlightedA, colors.highlightedColor, out var highlightedColor))
            {
                colors.highlightedColor = highlightedColor;
                wroteColors = true;
            }
            if (TryMergeColor(pressedR, pressedG, pressedB, pressedA, colors.pressedColor, out var pressedColor))
            {
                colors.pressedColor = pressedColor;
                wroteColors = true;
            }
            if (TryMergeColor(disabledR, disabledG, disabledB, disabledA, colors.disabledColor, out var disabledColor))
            {
                colors.disabledColor = disabledColor;
                wroteColors = true;
            }
            if (colorMultiplier.HasValue)
            {
                colors.colorMultiplier = colorMultiplier.Value;
                wroteColors = true;
            }
            if (fadeDuration.HasValue)
            {
                colors.fadeDuration = fadeDuration.Value;
                wroteColors = true;
            }

            if (wroteColors)
                selectable.colors = colors;
        }

        private static object UISetRectTransformExtended(
            string name, int instanceId, string path, string entityId,
            string preset, bool? setPivot, bool? setPosition,
            float? anchorMinX, float? anchorMinY, float? anchorMaxX, float? anchorMaxY,
            float? pivotX, float? pivotY,
            float? anchoredPosX, float? anchoredPosY, float? anchoredPosZ,
            float? sizeDeltaX, float? sizeDeltaY,
            float? offsetMinX, float? offsetMinY, float? offsetMaxX, float? offsetMaxY,
            float? left, float? right, float? top, float? bottom,
            float? localPosX, float? localPosY, float? localPosZ,
            float? localRotX, float? localRotY, float? localRotZ,
            float? localScaleX, float? localScaleY, float? localScaleZ,
            float? width, float? height)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var rect = go.GetComponent<RectTransform>();
            if (rect == null) return new { error = "GameObject has no RectTransform" };

            Vector2 presetMin = default, presetMax = default, presetPivot = default;
            if (!string.IsNullOrEmpty(preset) && !TryParseAnchorPreset(preset, out presetMin, out presetMax, out presetPivot))
                return SkillParamUtil.InvalidValueError(preset, "preset", ValidAnchorPresets);

            WorkflowManager.SnapshotObject(rect);
            Undo.RecordObject(rect, "Set RectTransform");

            if (!string.IsNullOrEmpty(preset))
            {
                rect.anchorMin = presetMin;
                rect.anchorMax = presetMax;
                if (setPivot ?? true) rect.pivot = presetPivot;
                if (setPosition == true) rect.anchoredPosition = Vector2.zero;
            }

            ApplyRectTransform(rect,
                anchorMinX, anchorMinY, anchorMaxX, anchorMaxY, pivotX, pivotY,
                anchoredPosX, anchoredPosY, anchoredPosZ, sizeDeltaX, sizeDeltaY,
                offsetMinX ?? left, offsetMinY ?? bottom,
                offsetMaxX ?? (right.HasValue ? -right.Value : (float?)null),
                offsetMaxY ?? (top.HasValue ? -top.Value : (float?)null),
                localPosX, localPosY, localPosZ, localRotX, localRotY, localRotZ,
                localScaleX, localScaleY, localScaleZ, width, height);

            EditorUtility.SetDirty(rect);
            return BuildRectTransformResult(go, rect);
        }

        // ==================================================================================
        // align action (align selected + distribute selected)
        // ==================================================================================

        private static object UIAlignOrDistribute(string mode, string alignment, string direction)
        {
            if (!string.IsNullOrWhiteSpace(mode))
            {
                var modeLower = mode.Trim().ToLowerInvariant();
                if (modeLower == "distribute")
                    return UIDistributeSelected(direction ?? "Horizontal");
                if (modeLower == "align")
                    return UIAlignSelected(alignment ?? "Center");
                return SkillParamUtil.InvalidValueError(mode, "mode", ValidAlignModes);
            }

            if (!string.IsNullOrEmpty(direction) && string.IsNullOrEmpty(alignment))
                return UIDistributeSelected(direction);

            return UIAlignSelected(alignment ?? "Center");
        }

        public static object UIAlignSelected(string alignment = "Center")
        {
            if (!ValidAlignments.Any(v => string.Equals(v, alignment, StringComparison.OrdinalIgnoreCase)))
                return SkillParamUtil.InvalidValueError(alignment, "alignment", ValidAlignments);

            var selected = Selection.gameObjects.Where(g => g.GetComponent<RectTransform>() != null).ToList();
            if (selected.Count < 2) return new { error = "Select at least 2 UI elements" };

            var rects = selected.Select(g => g.GetComponent<RectTransform>()).ToList();
            foreach (var r in rects) WorkflowManager.SnapshotObject(r);
            Undo.RecordObjects(rects.Cast<UnityEngine.Object>().ToArray(), "Align UI");

            switch (alignment.ToLowerInvariant())
            {
                case "left":
                    float minX = rects.Min(r => r.anchoredPosition.x - r.rect.width * r.pivot.x);
                    foreach (var r in rects)
                        r.anchoredPosition = new Vector2(minX + r.rect.width * r.pivot.x, r.anchoredPosition.y);
                    break;
                case "right":
                    float maxX = rects.Max(r => r.anchoredPosition.x + r.rect.width * (1 - r.pivot.x));
                    foreach (var r in rects)
                        r.anchoredPosition = new Vector2(maxX - r.rect.width * (1 - r.pivot.x), r.anchoredPosition.y);
                    break;
                case "center":
                    float avgX = rects.Average(r => r.anchoredPosition.x);
                    foreach (var r in rects)
                        r.anchoredPosition = new Vector2(avgX, r.anchoredPosition.y);
                    break;
                case "top":
                    float maxY = rects.Max(r => r.anchoredPosition.y + r.rect.height * (1 - r.pivot.y));
                    foreach (var r in rects)
                        r.anchoredPosition = new Vector2(r.anchoredPosition.x, maxY - r.rect.height * (1 - r.pivot.y));
                    break;
                case "bottom":
                    float minY = rects.Min(r => r.anchoredPosition.y - r.rect.height * r.pivot.y);
                    foreach (var r in rects)
                        r.anchoredPosition = new Vector2(r.anchoredPosition.x, minY + r.rect.height * r.pivot.y);
                    break;
                case "middle":
                    float avgY = rects.Average(r => r.anchoredPosition.y);
                    foreach (var r in rects)
                        r.anchoredPosition = new Vector2(r.anchoredPosition.x, avgY);
                    break;
            }

            return new { success = true, alignment, count = selected.Count };
        }

        public static object UIDistributeSelected(string direction = "Horizontal")
        {
            if (!ValidDistributeDirections.Any(v => string.Equals(v, direction, StringComparison.OrdinalIgnoreCase)))
                return SkillParamUtil.InvalidValueError(direction, "direction", ValidDistributeDirections);

            var selected = Selection.gameObjects
                .Where(g => g.GetComponent<RectTransform>() != null)
                .OrderBy(g => direction.Equals("horizontal", StringComparison.OrdinalIgnoreCase)
                    ? g.GetComponent<RectTransform>().anchoredPosition.x
                    : g.GetComponent<RectTransform>().anchoredPosition.y)
                .ToList();

            if (selected.Count < 3) return new { error = "Select at least 3 UI elements to distribute" };

            var rects = selected.Select(g => g.GetComponent<RectTransform>()).ToList();
            foreach (var r in rects) WorkflowManager.SnapshotObject(r);
            Undo.RecordObjects(rects.Cast<UnityEngine.Object>().ToArray(), "Distribute UI");

            if (direction.Equals("horizontal", StringComparison.OrdinalIgnoreCase))
            {
                float minX = rects.First().anchoredPosition.x;
                float maxX = rects.Last().anchoredPosition.x;
                float step = (maxX - minX) / (rects.Count - 1);
                for (int i = 0; i < rects.Count; i++)
                    rects[i].anchoredPosition = new Vector2(minX + step * i, rects[i].anchoredPosition.y);
            }
            else
            {
                float minY = rects.First().anchoredPosition.y;
                float maxY = rects.Last().anchoredPosition.y;
                float step = (maxY - minY) / (rects.Count - 1);
                for (int i = 0; i < rects.Count; i++)
                    rects[i].anchoredPosition = new Vector2(rects[i].anchoredPosition.x, minY + step * i);
            }

            return new { success = true, direction, count = selected.Count };
        }

        // ==================================================================================
        // get_info, find, delete
        // ==================================================================================

        public static object UIGetInfo(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var rect = go.GetComponent<RectTransform>();
            if (rect == null) return new { error = "GameObject has no RectTransform" };

            var components = new Dictionary<string, object>();

            var canvas = go.GetComponent<Canvas>();
            if (canvas != null)
            {
                components["canvas"] = new
                {
                    renderMode = canvas.renderMode.ToString(),
                    sortingOrder = canvas.sortingOrder
                };
            }

            if (IsTMPAvailable())
            {
                var tmpComp = go.GetComponent(_tmpTextType);
                if (tmpComp != null)
                {
                    components["text"] = new
                    {
                        content = _tmpTextType.GetProperty("text")?.GetValue(tmpComp) as string,
                        fontSize = _tmpTextType.GetProperty("fontSize")?.GetValue(tmpComp),
                        usingTMP = true
                    };
                }
            }
            if (!components.ContainsKey("text"))
            {
                var textComp = go.GetComponent<Text>();
                if (textComp != null)
                {
                    components["text"] = new
                    {
                        content = textComp.text,
                        fontSize = textComp.fontSize,
                        usingTMP = false
                    };
                }
            }

            var image = go.GetComponent<Image>();
            if (image != null)
            {
                components["image"] = new
                {
                    type = image.type.ToString(),
                    fillMethod = image.fillMethod.ToString(),
                    fillAmount = image.fillAmount,
                    preserveAspect = image.preserveAspect,
                    sprite = image.sprite != null ? AssetDatabase.GetAssetPath(image.sprite) : null,
                    color = new { r = image.color.r, g = image.color.g, b = image.color.b, a = image.color.a }
                };
            }

            var rawImage = go.GetComponent<RawImage>();
            if (rawImage != null)
            {
                components["rawImage"] = new
                {
                    hasTexture = rawImage.texture != null,
                    color = new { r = rawImage.color.r, g = rawImage.color.g, b = rawImage.color.b, a = rawImage.color.a }
                };
            }

            var selectable = go.GetComponent<Selectable>();
            if (selectable != null)
            {
                components["selectable"] = new
                {
                    selectableType = selectable.GetType().Name,
                    interactable = selectable.interactable,
                    transition = selectable.transition.ToString(),
                    navigationMode = selectable.navigation.mode.ToString()
                };
            }

            var canvasGroup = go.GetComponent<CanvasGroup>();
            if (canvasGroup != null)
            {
                components["canvasGroup"] = new
                {
                    alpha = canvasGroup.alpha,
                    interactable = canvasGroup.interactable,
                    blocksRaycasts = canvasGroup.blocksRaycasts,
                    ignoreParentGroups = canvasGroup.ignoreParentGroups
                };
            }

            var layoutElement = go.GetComponent<LayoutElement>();
            if (layoutElement != null)
            {
                components["layoutElement"] = new
                {
                    minWidth = layoutElement.minWidth,
                    minHeight = layoutElement.minHeight,
                    preferredWidth = layoutElement.preferredWidth,
                    preferredHeight = layoutElement.preferredHeight,
                    flexibleWidth = layoutElement.flexibleWidth,
                    flexibleHeight = layoutElement.flexibleHeight,
                    ignoreLayout = layoutElement.ignoreLayout,
                    layoutPriority = layoutElement.layoutPriority
                };
            }

            var layoutGroup = go.GetComponent<LayoutGroup>();
            if (layoutGroup != null)
            {
                components["layoutGroup"] = new
                {
                    type = layoutGroup.GetType().Name,
                    childAlignment = layoutGroup.childAlignment.ToString()
                };
            }

            var mask = go.GetComponent<Mask>();
            var rectMask = go.GetComponent<RectMask2D>();
            if (mask != null || rectMask != null)
            {
                components["mask"] = new
                {
                    maskType = mask != null ? "Mask" : "RectMask2D",
                    showMaskGraphic = mask != null ? mask.showMaskGraphic : false
                };
            }

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go),
                uiType = GetUIType(go),
                anchorMin = ToObject(rect.anchorMin),
                anchorMax = ToObject(rect.anchorMax),
                pivot = ToObject(rect.pivot),
                anchoredPosition3D = ToObject(rect.anchoredPosition3D),
                sizeDelta = ToObject(rect.sizeDelta),
                offsetMin = ToObject(rect.offsetMin),
                offsetMax = ToObject(rect.offsetMax),
                localPosition = ToObject(rect.localPosition),
                localEulerAngles = ToObject(rect.localEulerAngles),
                localScale = ToObject(rect.localScale),
                rect = new { width = rect.rect.width, height = rect.rect.height },
                components
            };
        }

        public static object UIFindAll(string uiType = null, int limit = 50)
        {
            var canvases = FindHelper.FindAll<Canvas>();
            var results = new List<object>();

            foreach (var canvas in canvases)
            {
                var elements = canvas.GetComponentsInChildren<RectTransform>(true);
                foreach (var element in elements)
                {
                    if (results.Count >= limit) break;

                    var type = GetUIType(element.gameObject);
                    if (!string.IsNullOrEmpty(uiType) && !string.Equals(type, uiType, StringComparison.OrdinalIgnoreCase))
                        continue;

                    results.Add(new
                    {
                        name = element.name,
                        entityId = UnityObjectIdUtility.GetEntityId(element.gameObject),
                        instanceId = UnityObjectIdUtility.GetObjectId(element.gameObject),
                        path = GameObjectFinder.GetCachedPath(element.gameObject),
                        uiType = type,
                        active = element.gameObject.activeInHierarchy
                    });
                }
            }

            return new { count = results.Count, elements = results };
        }

        public static object UIDelete(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var deletedName = go.name;
            if (!WorkflowManager.DeleteSceneObject(go))
                return new { error = $"Failed to capture and delete: {deletedName}" };

            return new { success = true, deleted = deletedName };
        }

        public static object UIDeleteBatch(string items)
        {
            if (Validate.RequiredJsonArray(items, "items") is object err) return err;

            try
            {
                var tokens = JArray.Parse(items);
                var normalized = tokens.Select(token =>
                    token.Type == JTokenType.String
                        ? new BatchUIDeleteItem { name = token.ToObject<string>() }
                        : token.ToObject<BatchUIDeleteItem>()).ToList();

                var normalizedJson = JsonConvert.SerializeObject(normalized);
                return BatchExecutor.Execute<BatchUIDeleteItem>(normalizedJson, item =>
                {
                    var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                    if (error != null)
                        return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                    var deletedName = go.name;
                    if (!WorkflowManager.DeleteSceneObject(go))
                        return new { error = "Failed to capture and delete object" };

                    return new { target = deletedName, deleted = deletedName, success = true };
                }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to parse items JSON: {ex.Message}" };
            }
        }

        private class BatchUIDeleteItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
        }

        // ==================================================================================
        // Parent resolution & shared RectTransform helpers
        // ==================================================================================

        /// <summary>
        /// Resolves the parent a new UI element goes under. Explicit id/path locators (parentEntityId,
        /// parentInstanceId, parentPath) never fall back to another Canvas on miss; a plain parent name
        /// falls back to the first existing Canvas or creates a new Canvas.
        /// </summary>
        private static (GameObject parent, object error) ResolveUiParent(
            string parentName, int parentInstanceId, string parentPath, string parentEntityId)
        {
            if (UnityObjectIdUtility.IsGivenEntityId(parentEntityId) ||
                parentInstanceId != 0 ||
                !string.IsNullOrEmpty(parentPath))
            {
                return GameObjectFinder.FindOrError(
                    name: parentName,
                    instanceId: parentInstanceId,
                    path: parentPath,
                    entityId: parentEntityId);
            }

            return (FindOrCreateCanvas(parentName), null);
        }

        private static GameObject FindOrCreateCanvas(string parentName)
        {
            if (!string.IsNullOrEmpty(parentName))
            {
                var parent = GameObjectFinder.Find(name: parentName);
                if (parent != null) return parent;
            }

            var canvas = UnityEngine.Object.FindAnyObjectByType<Canvas>();
            if (canvas != null) return canvas.gameObject;

            var go = new GameObject("Canvas");
            var canvasComp = go.AddComponent<Canvas>();
            canvasComp.renderMode = RenderMode.ScreenSpaceOverlay;
            go.AddComponent<CanvasScaler>();
            go.AddComponent<GraphicRaycaster>();

            Undo.RegisterCreatedObjectUndo(go, "Create Canvas");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return go;
        }

        private static string GetUIType(GameObject go)
        {
            if (go.GetComponent<Canvas>()) return "Canvas";
            if (go.GetComponent<Button>()) return "Button";
            if (go.GetComponent<Slider>()) return "Slider";
            if (go.GetComponent<Toggle>()) return "Toggle";
            if (go.GetComponent<ScrollRect>()) return "ScrollView";
            if (go.GetComponent<Scrollbar>()) return "Scrollbar";

            if (IsTMPAvailable())
            {
                if (_tmpDropdownType != null && go.GetComponent(_tmpDropdownType) != null) return "Dropdown";
                if (_tmpInputFieldType != null && go.GetComponent(_tmpInputFieldType) != null) return "InputField";
                if (_tmpTextType != null && go.GetComponent(_tmpTextType) != null) return "Text";
            }

            if (go.GetComponent<Dropdown>()) return "Dropdown";
            if (go.GetComponent<InputField>()) return "InputField";
            if (go.GetComponent<Text>()) return "Text";
            if (go.GetComponent<Image>()) return "Image";
            if (go.GetComponent<RawImage>()) return "RawImage";
            if (go.GetComponent<RectTransform>()) return "RectTransform";
            return "Unknown";
        }

        private static void ApplyRectTransform(
            RectTransform rect,
            float? anchorMinX, float? anchorMinY,
            float? anchorMaxX, float? anchorMaxY,
            float? pivotX, float? pivotY,
            float? anchoredPosX, float? anchoredPosY, float? anchoredPosZ,
            float? sizeDeltaX, float? sizeDeltaY,
            float? offsetMinX, float? offsetMinY,
            float? offsetMaxX, float? offsetMaxY,
            float? localPosX, float? localPosY, float? localPosZ,
            float? localRotX, float? localRotY, float? localRotZ,
            float? localScaleX, float? localScaleY, float? localScaleZ,
            float? width, float? height)
        {
            if (TryMergeVector2(anchorMinX, anchorMinY, rect.anchorMin, out var anchorMin))
                rect.anchorMin = anchorMin;
            if (TryMergeVector2(anchorMaxX, anchorMaxY, rect.anchorMax, out var anchorMax))
                rect.anchorMax = anchorMax;
            if (TryMergeVector2(pivotX, pivotY, rect.pivot, out var pivot))
                rect.pivot = pivot;
            if (TryMergeVector3(anchoredPosX, anchoredPosY, anchoredPosZ, rect.anchoredPosition3D, out var anchoredPosition3D))
                rect.anchoredPosition3D = anchoredPosition3D;
            if (TryMergeVector2(sizeDeltaX, sizeDeltaY, rect.sizeDelta, out var sizeDelta))
                rect.sizeDelta = sizeDelta;
            if (width.HasValue)
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width.Value);
            if (height.HasValue)
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height.Value);
            if (TryMergeVector2(offsetMinX, offsetMinY, rect.offsetMin, out var offsetMin))
                rect.offsetMin = offsetMin;
            if (TryMergeVector2(offsetMaxX, offsetMaxY, rect.offsetMax, out var offsetMax))
                rect.offsetMax = offsetMax;
            if (TryMergeVector3(localPosX, localPosY, localPosZ, rect.localPosition, out var localPosition))
                rect.localPosition = localPosition;
            if (TryMergeVector3(localRotX, localRotY, localRotZ, rect.localEulerAngles, out var localEulerAngles))
                rect.localEulerAngles = localEulerAngles;
            if (TryMergeVector3(localScaleX, localScaleY, localScaleZ, rect.localScale, out var localScale))
                rect.localScale = localScale;
        }

        private static object BuildRectTransformResult(GameObject go, RectTransform rect)
        {
            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go),
                anchorMin = ToObject(rect.anchorMin),
                anchorMax = ToObject(rect.anchorMax),
                pivot = ToObject(rect.pivot),
                anchoredPosition3D = ToObject(rect.anchoredPosition3D),
                sizeDelta = ToObject(rect.sizeDelta),
                offsetMin = ToObject(rect.offsetMin),
                offsetMax = ToObject(rect.offsetMax),
                localPosition = ToObject(rect.localPosition),
                localEulerAngles = ToObject(rect.localEulerAngles),
                localScale = ToObject(rect.localScale),
                rect = new { width = rect.rect.width, height = rect.rect.height }
            };
        }

        private static bool TryMergeVector2(float? x, float? y, Vector2 current, out Vector2 result)
        {
            if (!x.HasValue && !y.HasValue)
            {
                result = current;
                return false;
            }
            result = new Vector2(x ?? current.x, y ?? current.y);
            return true;
        }

        /// <summary>
        /// Merges the given channels (including alpha) onto <paramref name="current"/>.
        /// Omitted channels keep their existing value, preserving ColorBlock.disabledColor alpha when untouched.
        /// </summary>
        private static bool TryMergeColor(float? r, float? g, float? b, float? a, Color current, out Color result)
        {
            if (!r.HasValue && !g.HasValue && !b.HasValue && !a.HasValue)
            {
                result = current;
                return false;
            }
            result = new Color(r ?? current.r, g ?? current.g, b ?? current.b, a ?? current.a);
            return true;
        }

        private static bool TryMergeVector3(float? x, float? y, float? z, Vector3 current, out Vector3 result)
        {
            if (!x.HasValue && !y.HasValue && !z.HasValue)
            {
                result = current;
                return false;
            }
            result = new Vector3(x ?? current.x, y ?? current.y, z ?? current.z);
            return true;
        }

        private static object ToObject(Vector2 value) => new { x = value.x, y = value.y };
        private static object ToObject(Vector3 value) => new { x = value.x, y = value.y, z = value.z };
    }
}

// Producer:Betsy
