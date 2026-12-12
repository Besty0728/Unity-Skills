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

            RegisterCreatedUiObject(go, "Create Canvas");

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

            RegisterCreatedUiObject(go, "Create Panel");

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

            RegisterCreatedUiObject(go, "Create Button");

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

            RegisterCreatedUiObject(go, "Create Text");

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

            RegisterCreatedUiObject(go, "Create Image");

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

            RegisterCreatedUiObject(go, "Create InputField");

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

            RegisterCreatedUiObject(go, "Create Slider");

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

            RegisterCreatedUiObject(go, "Create Toggle");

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
    }
}

// Producer:Betsy
