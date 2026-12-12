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

            RegisterCreatedUiObject(go, "Create Dropdown");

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

            RegisterCreatedUiObject(go, "Create ScrollView");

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

            RegisterCreatedUiObject(go, "Create RawImage");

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

            RegisterCreatedUiObject(go, "Create Scrollbar");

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

        private static void RegisterCreatedUiObject(GameObject go, string undoName)
        {
            Undo.RegisterCreatedObjectUndo(go, undoName);
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);
            // UI skills can be called outside the HTTP dispatch loop (direct SkillRouter.Execute or intra-batch),
            // so invalidate the scene-traversal cache immediately when UI objects enter the scene.
            GameObjectFinder.InvalidateCache();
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
    }
}

// Producer:Betsy
