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

            GameObjectFinder.InvalidateCache();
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

                    GameObjectFinder.InvalidateCache();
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

            RegisterCreatedUiObject(go, "Create Canvas");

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
