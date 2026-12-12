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
    }
}

// Producer:Betsy
