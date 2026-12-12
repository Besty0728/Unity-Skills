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
    public static partial class UISkills
    {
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
    }
}

// Producer:Betsy
