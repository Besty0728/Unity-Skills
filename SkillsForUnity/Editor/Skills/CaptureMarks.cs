using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnitySkills.Internal;

namespace UnitySkills
{
    internal enum CaptureAnnotation
    {
        None, Bounds, UiRects, Colliders, Navmesh
    }

    internal sealed class CaptureMark
    {
        public int mark;
        public int? panel;
        public string name;
        public string entityId;
        public int[] rect;
        public bool clipped;
        public string occludedBy;
    }

    internal static class CaptureMarks
    {
        private static readonly string[] Modes = { "none", "bounds", "ui_rects", "colliders", "navmesh" };

        internal static bool TryParse(string value, out CaptureAnnotation mode, out object error)
        {
            var index = Array.IndexOf(Modes, value?.Trim().ToLowerInvariant() ?? "none");
            mode = index >= 0 ? (CaptureAnnotation)index : CaptureAnnotation.None;
            error = index >= 0 ? null : SkillParamUtil.InvalidValueError(value, "annotate", Modes);
            return error == null;
        }

        internal static bool Draw(CapturePixels pixels, RectInt panel, Camera camera, bool gameView,
            CaptureAnnotation mode, List<CaptureMark> marks, int? panelIndex = null)
        {
            if (mode == CaptureAnnotation.None || (!gameView && camera == null))
                return false;
            const int perPanelLimit = 64;
            var hits = new List<RaycastResult>();
            var screenRect = new RectInt(0, 0, Screen.width, Screen.height);
            var corners = new Vector3[8];
            int initialCount = marks.Count;

            foreach (var candidate in Candidates(mode).OrderBy(item =>
                         item.target == null ? item.name : GameObjectFinder.GetPath(item.target), StringComparer.Ordinal))
            {
                Rect normalized;
                bool depthClipped = false;
                string occludedBy;
                if (candidate.ui != null && gameView)
                {
                    var canvas = candidate.ui.GetComponentInParent<Canvas>();
                    if (canvas == null || !canvas.isActiveAndEnabled || canvas.targetDisplay != 0)
                        continue;
                    var uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? camera;
                    if (canvas.renderMode == RenderMode.WorldSpace && uiCamera == null)
                        continue;
                    if (screenRect.width <= 0 || screenRect.height <= 0)
                        continue;
                    candidate.ui.GetWorldCorners(corners);
                    if (!TryProjectPoints(uiCamera, corners, 4, out normalized, out depthClipped))
                        continue;
                    if (uiCamera == null)
                        normalized = Rect.MinMaxRect(normalized.xMin / screenRect.width, normalized.yMin / screenRect.height,
                            normalized.xMax / screenRect.width, normalized.yMax / screenRect.height);
                    else
                        normalized = InViewport(normalized, uiCamera.rect);
                    occludedBy = UiOccluder(candidate.target, Vector2.Scale(normalized.center,
                        new Vector2(screenRect.width, screenRect.height)), hits);
                }
                else
                {
                    if (camera == null || (candidate.target != null && (camera.cullingMask & (1 << candidate.target.layer)) == 0))
                        continue;
                    BoxCorners(candidate.bounds, corners);
                    if (!TryProjectPoints(camera, corners, 8, out normalized, out depthClipped))
                        continue;
                    occludedBy = WorldOccluder(candidate.target, candidate.bounds.center, camera);
                    if (gameView)
                        normalized = InViewport(normalized, camera.rect);
                }

                if (!TryPixelRect(normalized, panel, out RectInt rect, out bool edgeClipped))
                    continue;
                if (marks.Count - initialCount == perPanelLimit)
                    return true;
                var mark = new CaptureMark
                {
                    mark = marks.Count + 1,
                    panel = panelIndex,
                    name = candidate.name,
                    entityId = candidate.target == null ? null : UnityObjectIdUtility.GetEntityId(candidate.target),
                    rect = new[] { rect.x, rect.y, rect.width, rect.height },
                    clipped = edgeClipped || depthClipped,
                    occludedBy = occludedBy
                };
                pixels.Mark(rect, mark.mark, panel);
                marks.Add(mark);
            }

            return false;
        }

        private static IEnumerable<(GameObject target, string name, Bounds bounds, RectTransform ui)> Candidates(CaptureAnnotation mode)
        {
            switch (mode)
            {
                case CaptureAnnotation.Bounds:
                    foreach (var group in FindHelper.FindAll<Renderer>().Where(r => r.enabled && !r.forceRenderingOff)
                                 .GroupBy(r => r.gameObject))
                    {
                        var bounds = group.First().bounds;
                        foreach (var renderer in group)
                            bounds.Encapsulate(renderer.bounds);
                        yield return (group.Key, group.Key.name, bounds, null);
                    }
                    break;
                case CaptureAnnotation.Colliders:
#if COM_UNITY_MODULES_PHYSICS
                    foreach (var collider in FindHelper.FindAll<Collider>().Where(c => c.enabled))
                        yield return (collider.gameObject, collider.name, collider.bounds, null);
#endif
#if COM_UNITY_MODULES_PHYSICS2D
                    foreach (var collider in FindHelper.FindAll<Collider2D>().Where(c => c.enabled))
                        yield return (collider.gameObject, collider.name, collider.bounds, null);
#endif
                    break;
                case CaptureAnnotation.UiRects:
                    var controls = FindHelper.FindAll<Selectable>().Where(c => c.IsActive()).Select(c => c.transform)
                        .Concat(FindHelper.FindAll<ScrollRect>().Where(c => c.IsActive()).Select(c => c.transform));
                    foreach (var rect in controls.OfType<RectTransform>().Distinct())
                    {
                        var corners = new Vector3[4];
                        rect.GetWorldCorners(corners);
                        var bounds = new Bounds(corners[0], Vector3.zero);
                        for (int corner = 1; corner < corners.Length; corner++)
                            bounds.Encapsulate(corners[corner]);
                        yield return (rect.gameObject, rect.name, bounds, rect);
                    }
                    break;
                case CaptureAnnotation.Navmesh:
                    var mesh = NavMesh.CalculateTriangulation();
                    var areas = new Dictionary<int, Bounds>();
                    for (int triangle = 0; triangle < mesh.areas.Length; triangle++)
                    {
                        int area = mesh.areas[triangle];
                        int index = triangle * 3;
                        Vector3 first = mesh.vertices[mesh.indices[index]];
                        if (!areas.TryGetValue(area, out var areaBounds))
                            areaBounds = new Bounds(first, Vector3.zero);
                        for (int corner = 0; corner < 3; corner++)
                            areaBounds.Encapsulate(mesh.vertices[mesh.indices[index + corner]]);
                        areas[area] = areaBounds;
                    }
                    foreach (var area in areas)
                        yield return (null, $"NavMesh area {area.Key}", area.Value, null);
                    break;
            }
        }

        private static Rect InViewport(Rect rect, Rect viewport) =>
            new Rect(viewport.x + rect.x * viewport.width, viewport.y + rect.y * viewport.height,
                rect.width * viewport.width, rect.height * viewport.height);

        private static void BoxCorners(Bounds bounds, Vector3[] corners)
        {
            for (int i = 0; i < 8; i++)
            {
                corners[i] = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            }
        }

        private static bool TryProjectPoints(Camera camera, Vector3[] corners, int count, out Rect rect, out bool clipped)
        {
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            clipped = false;
            for (int i = 0; i < count; i++)
            {
                if (camera == null)
                {
                    Add(corners[i]);
                    continue;
                }
                Vector3 point = camera.WorldToViewportPoint(corners[i]);
                if (point.z >= camera.nearClipPlane && point.z <= camera.farClipPlane)
                    Add(point);
                else
                    clipped = true;
                if (count == 4)
                {
                    ClipEdge(i, (i + 1) % 4, point);
                    continue;
                }
                for (int edge = 1; edge <= 4; edge *= 2)
                    if ((i & edge) == 0)
                        ClipEdge(i, i | edge, point);
            }
            rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return min.x <= max.x && min.y <= max.y;

            void Add(Vector3 p)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }

            void ClipEdge(int from, int to, Vector3 start)
            {
                float other = camera.WorldToViewportPoint(corners[to]).z;
                foreach (float plane in new[] { camera.nearClipPlane, camera.farClipPlane })
                {
                    if ((start.z < plane && other > plane) || (start.z > plane && other < plane))
                        Add(camera.WorldToViewportPoint(Vector3.Lerp(corners[from], corners[to], (plane - start.z) / (other - start.z))));
                }
            }
        }

        internal static bool TryPixelRect(Rect viewport, RectInt panel, out RectInt rect, out bool clipped)
        {
            rect = default;
            clipped = false;
            if (!(viewport.xMax > 0 && viewport.yMax > 0 && viewport.xMin < 1 && viewport.yMin < 1))
                return false;
            clipped = viewport.xMin < 0 || viewport.yMin < 0 || viewport.xMax > 1 || viewport.yMax > 1;
            int left = Mathf.FloorToInt(Mathf.Clamp01(viewport.xMin) * panel.width);
            int right = Mathf.CeilToInt(Mathf.Clamp01(viewport.xMax) * panel.width);
            int top = Mathf.FloorToInt((1 - Mathf.Clamp01(viewport.yMax)) * panel.height);
            int bottom = Mathf.CeilToInt((1 - Mathf.Clamp01(viewport.yMin)) * panel.height);
            rect = new RectInt(panel.x + left, panel.y + top, Math.Max(1, right - left), Math.Max(1, bottom - top));
            return true;
        }

        private static string UiOccluder(GameObject target, Vector2 center, List<RaycastResult> hits)
        {
            var system = EventSystem.current;
            if (system == null)
                return null;
            hits.Clear();
            system.RaycastAll(new PointerEventData(system) { position = center }, hits);
            var hit = hits.FirstOrDefault().gameObject;
            return hit != null && hit != target && !hit.transform.IsChildOf(target.transform)
                ? GameObjectFinder.GetPath(hit) : null;
        }

        private static string WorldOccluder(GameObject target, Vector3 center, Camera camera)
        {
#if COM_UNITY_MODULES_PHYSICS
            if (target != null)
            {
                var ray = camera.ViewportPointToRay(camera.WorldToViewportPoint(center));
                float distance = Vector3.Dot(center - ray.origin, ray.direction);
                if (distance > 0 && Physics.Raycast(ray, out var hit, distance, camera.cullingMask, QueryTriggerInteraction.Ignore))
                {
                    var blocker = hit.collider.transform;
                    if (!blocker.IsChildOf(target.transform) && !target.transform.IsChildOf(blocker))
                        return GameObjectFinder.GetPath(blocker.gameObject);
                }
            }
#endif
            return null;
        }
    }
}

// Producer:Betsy
