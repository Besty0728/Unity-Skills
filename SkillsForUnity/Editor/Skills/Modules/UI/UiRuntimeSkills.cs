using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.UIElements;
using UnitySkills.Internal;
using Gui = UnityEngine.UI;
using Toolkit = UnityEngine.UIElements;

namespace UnitySkills
{
    public static class UiRuntimeSkills
    {
        private static readonly string[] Operations =
            { "click", "pointer_down", "pointer_up", "drag", "scroll", "set_text", "set_slider", "set_toggle", "select_dropdown" };

        private const BindingFlags StaticMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        private static readonly Type RuntimeUtility = typeof(VisualElement).Assembly.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility");
        private static readonly MethodInfo SortedRuntimePanels = RuntimeUtility?.GetMethod("GetSortedScreenOverlayPlayerPanels", StaticMembers) ??
            RuntimeUtility?.GetMethod("GetSortedPlayerPanels", StaticMembers);
        private static readonly PropertyInfo PanelOwner = typeof(VisualElement).Assembly
            .GetType("UnityEngine.UIElements.BaseVisualElementPanel")?.GetProperty("ownerObject");

        [UnitySkill("ui_runtime", "Inspect live UI and interact with runtime UGUI and UI Toolkit controls during Play Mode.",
            Category = SkillCategory.UI, Operation = SkillOperation.Query | SkillOperation.Execute,
            Tags = new[] { "ui", "runtime", "click", "blocked", "raycast", "button", "overlay", "play" })]
        [SkillAction("inspect_live", "Find live UGUI and UI Toolkit controls, their screen rectangles, and the first object blocking each center-point raycast.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "limit" },
            Outputs = new[] { "controls", "count", "totalFound", "hasEventSystem" })]
        [SkillAction("interact", "Dispatch click, pointer_down/up, drag or scroll events, or set_text, set_slider, set_toggle or select_dropdown on a live UI control.",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto, MutatesScene = true,
            Params = new[] { "operation", "name", "path", "entityId", "instanceId", "uiDocument", "elementName", "text", "value", "isOn", "index", "deltaX", "deltaY" },
            RequiredParams = new[] { "operation" }, Outputs = new[] { "operation", "path", "entityId", "value" })]
        public static object RuntimeUI(string action,
            [SkillParam("UI operation: click, pointer_down, pointer_up, drag, scroll, set_text, set_slider, set_toggle, or select_dropdown.")]
            string operation = null, string name = null, string path = null, string entityId = null, int instanceId = 0,
            [SkillParam("UI Toolkit UIDocument GameObject name or hierarchy path.")]
            string uiDocument = null,
            [SkillParam("UI Toolkit element name, #name, or .class. Must identify a single element in the document.")]
            string elementName = null,
            string text = null, float? value = null, bool? isOn = null, int? index = null,
            [SkillParam("Horizontal drag delta in screen pixels, or horizontal scroll delta.")]
            float deltaX = 0,
            [SkillParam("Vertical drag delta in screen pixels (up is positive), or vertical scroll delta.")]
            float deltaY = 0, int limit = 100)
        {
            if (!EditorApplication.isPlaying)
                return Invalid("action", "UI inspection and interaction require Play Mode.");

            switch (action?.Trim().ToLowerInvariant())
            {
                case "inspect_live":
                    return InspectLive(limit);
                case "interact":
                    return Interact(operation, name, path, entityId, instanceId, uiDocument, elementName,
                        text, value, isOn, index, new Vector2(deltaX, deltaY));
                default:
                    return SkillParamUtil.InvalidValueError(action, "action", new[] { "inspect_live", "interact" });
            }
        }

        private static object InspectLive(int limit)
        {
            if (Validate.InRange(limit, 1, 500, "limit") is object limitError) return limitError;
            var elements = CanvasControls().Concat(ToolkitControls())
                .OrderBy(node => node.Path, StringComparer.Ordinal).ToArray();
            var hits = new List<RaycastResult>();
            var screenPanels = PanelsForRaycast();
            var controls = elements.Take(limit).Select(node => new
            {
                name = node.Name,
                path = node.Path,
                entityId = UnityObjectIdUtility.GetEntityId(node.Target),
                kind = node.Kind,
                text = node.Text,
                interactable = node.Interactable,
                screenRect = new[] { node.Rect.x, node.Rect.y, node.Rect.width, node.Rect.height },
                visible = node.Visible,
                raycastBlockedBy = node.Visible ? FindBlocker(node, hits, screenPanels, out _) : null,
                uiDocument = node.Document != null ? GameObjectFinder.GetPath(node.Target) : null,
                elementName = !string.IsNullOrEmpty(node.Element?.name) ? node.Element.name : null
            }).ToArray();
            return new { controls, count = controls.Length, totalFound = elements.Length, hasEventSystem = EventSystem.current != null };
        }

        internal static IEnumerable<(GameObject target, string name, Rect viewportBounds, string blocker)> CaptureRects()
        {
            var hits = new List<RaycastResult>();
            var screenPanels = PanelsForRaycast();
            foreach (var control in CanvasControls().Concat(ToolkitControls()).OrderBy(node => node.Path, StringComparer.Ordinal))
            {
                var bounds = control.ViewportRect;
                if (bounds.width <= 0 || bounds.height <= 0 ||
                    (control.Element != null && control.Element.resolvedStyle.visibility != Visibility.Visible))
                    continue;
                yield return (control.Target, control.Name, bounds,
                    control.Visible ? FindBlocker(control, hits, screenPanels, out _) : null);
            }
        }

        private static IEnumerable<Node> CanvasControls()
        {
            foreach (var control in FindHelper.FindAll<Selectable>().Where(control => control.IsActive()))
                if (control.GetComponentInParent<Canvas>() != null)
                    yield return new Node(control.gameObject, control);
            foreach (var scroll in FindHelper.FindAll<ScrollRect>().Where(scroll => scroll.IsActive()))
                if (scroll.GetComponentInParent<Canvas>() != null && scroll.GetComponent<Selectable>() == null)
                    yield return new Node(scroll.gameObject, scroll);
        }

        private static IEnumerable<Node> ToolkitControls()
        {
            foreach (var document in FindHelper.FindAll<UIDocument>().Where(doc => doc.isActiveAndEnabled))
            {
                var root = document.rootVisualElement;
                if (root?.panel == null) continue;
                foreach (var control in root.Query<VisualElement>().ToList())
                {
                    if (control is Toolkit.Button || control is ScrollView || control is TextField ||
                        control is BaseField<bool> || control is BaseField<float> || control is BaseField<int> ||
                        control is DropdownField || (control.focusable && !string.IsNullOrEmpty(control.name)))
                        yield return new Node(document, control);
                }
            }
        }

        private static object Interact(string operation, string name, string path, string entityId, int instanceId,
            string uiDocument, string elementName, string text, float? value, bool? isOn, int? index, Vector2 delta)
        {
            string op = operation?.Trim().ToLowerInvariant();
            if (!Operations.Contains(op))
                return SkillParamUtil.InvalidValueError(operation, "operation", Operations);
            if (!Finite(delta.x) || !Finite(delta.y))
                return Invalid("deltaX", "Drag and scroll deltas must be finite.");
            if (op == "drag" && delta == Vector2.zero)
                return Invalid("deltaX", "Supply a nonzero drag delta.");
            if (op == "scroll" && delta == Vector2.zero)
                delta.y = -1;
            if (op == "set_text" && text == null) return Invalid("text", "Set text, or pass an empty string to clear the field.");
            if (op == "set_slider" && (!value.HasValue || !Finite(value.Value))) return Invalid("value", "Supply a finite slider value.");
            if (op == "set_toggle" && !isOn.HasValue) return Invalid("isOn", "Supply an isOn value.");
            if (op == "select_dropdown" && (!index.HasValue || index.Value < 0)) return Invalid("index", "Supply a non-negative option index.");

            var (node, error) = Resolve(name, path, entityId, instanceId, uiDocument, elementName);
            if (error != null) return error;
            if (!node.Visible || !node.Interactable)
                return Invalid("operation", "The control is disabled or its center is outside the Game View.");
            var blocker = FindBlocker(node, new List<RaycastResult>(), PanelsForRaycast(), out var hit);
            if (blocker != null)
                return new { error = "The control is blocked at the raycast point.", errorCode = SkillParamUtil.SemanticInvalidCode, raycastBlockedBy = blocker };

            object readBack = null;
            if (op.StartsWith("set_", StringComparison.Ordinal) || op == "select_dropdown")
            {
                if (!TrySetValue(node, op, text, value, isOn, index, out readBack))
                    return Invalid("operation", "This operation or value is incompatible with the selected control.");
            }
            else if (node.Element != null)
            {
                SendToolkit(node, op, delta);
            }
            else
            {
                if (EventSystem.current == null)
                    return Invalid("operation", "UGUI pointer events require an active EventSystem.");
                if (hit.gameObject == null)
                    return Invalid("operation", "No raycast target at the control center. Check the Canvas GraphicRaycaster and raycastTarget settings.");
                if (!SendCanvas(hit, node.ScreenCenter, op, delta))
                    return Invalid("operation", "The raycast target has no handler for this UI operation.");
            }
            return new { success = true, operation = op, path = node.Path, entityId = UnityObjectIdUtility.GetEntityId(node.Target), value = readBack };
        }

        private static (Node, object) Resolve(string name, string path, string entityId, int instanceId, string doc, string elementName)
        {
            // Runtime code can create or rename controls between editor hierarchy notifications.
            if (instanceId == 0 && !UnityObjectIdUtility.IsGivenEntityId(entityId))
                GameObjectFinder.InvalidateCache();
            var (target, error) = GameObjectFinder.FindOrError(doc ?? name, instanceId, path, entityId: entityId);
            if (error != null) return (null, error);
            if (string.IsNullOrEmpty(elementName) && string.IsNullOrEmpty(doc))
            {
                Component receiver = target.GetComponent<Selectable>();
                if (receiver == null) receiver = target.GetComponent<ScrollRect>();
                return receiver != null && target.GetComponentInParent<Canvas>() != null
                    ? (new Node(target, receiver), null)
                    : (null, Invalid("name", "Use a UGUI control on a Canvas or a UIDocument with elementName."));
            }
            if (Validate.Required(elementName, "elementName") is object selectorError) return (null, selectorError);
            var document = target.GetComponent<UIDocument>();
            var root = document?.rootVisualElement;
            if (document == null || !document.isActiveAndEnabled || root?.panel == null)
                return (null, Invalid("uiDocument", "The target has no active UIDocument panel."));
            var elements = elementName[0] == '.'
                ? root.Query<VisualElement>(className: elementName.Substring(1)).ToList()
                : root.Query<VisualElement>(name: elementName.TrimStart('#')).ToList();
            if (elements.Count != 1)
                return (null, Invalid("elementName", elements.Count == 0 ? "No element matches that selector." : "The selector matches multiple elements."));
            return (new Node(document, elements[0]), null);
        }

        private static string FindBlocker(Node node, List<RaycastResult> hits, IPanel[] screenPanels, out RaycastResult hit)
        {
            hit = default;
            var system = EventSystem.current;
            if (system != null)
            {
                hits.Clear();
                system.RaycastAll(new PointerEventData(system) { position = node.ScreenCenter }, hits);
                hit = hits.FirstOrDefault();
                if (hit.gameObject != null)
                {
                    if (node.Element == null)
                    {
                        if (!hit.gameObject.transform.IsChildOf(node.Target.transform))
                            return GameObjectFinder.GetPath(hit.gameObject);
                    }
                    else if (!IsPanel(hit.gameObject, node.Element.panel))
                    {
                        return GameObjectFinder.GetPath(hit.gameObject);
                    }
                }
            }
            if (node.Element == null || node.Element.panel == null) return null;
            return FindToolkitBlocker(node.Element, node.Rect.center, screenPanels);
        }

        private static IPanel[] PanelsForRaycast() =>
            EventSystem.current == null ? GetScreenPanels() : Array.Empty<IPanel>();

        internal static IPanel[] GetScreenPanels()
        {
            // Follow the runtime event system's panel order, including its creation-order tie break.
            if (PanelOwner == null || !(SortedRuntimePanels?.Invoke(null, null) is IEnumerable panels))
                return null;
            return panels.OfType<IPanel>().Where(panel => PanelOwner.GetValue(panel) is PanelSettings settings &&
                settings != null && settings.targetDisplay == 0 && settings.targetTexture == null).Reverse().ToArray();
        }

        internal static string FindToolkitBlocker(VisualElement target, Vector2 topLeftScreenPoint, IPanel[] screenPanels)
        {
            if (screenPanels == null) return "Runtime UI Toolkit panel order is unavailable";
            foreach (var panel in screenPanels)
            {
                if (ReferenceEquals(panel, target.panel)) break;
                var panelPoint = RuntimePanelUtils.ScreenToPanel(panel, topLeftScreenPoint);
                var obstruction = panel.Pick(panelPoint);
                if (obstruction != null && panel.visualTree.layout.Contains(panelPoint))
                    return ToolkitPath(obstruction);
            }

            var picked = target.panel.Pick(target.worldBound.center);
            if (Contains(target, picked)) return null;
            return picked == null ? "No pickable element at the control center" : ToolkitPath(picked);
        }

        private static bool IsPanel(GameObject hit, IPanel panel)
        {
            var relay = hit.GetComponents<Component>().FirstOrDefault(component => component != null &&
                component.GetType().Name == "PanelRaycaster");
            return relay != null && ReferenceEquals(relay.GetType().GetProperty("panel")?.GetValue(relay), panel);
        }

        private static bool Contains(VisualElement root, VisualElement element)
        {
            for (; element != null; element = element.parent)
                if (ReferenceEquals(root, element)) return true;
            return false;
        }

        private static bool SendCanvas(RaycastResult hit, Vector2 position, string op, Vector2 delta)
        {
            var target = hit.gameObject;
            var data = new PointerEventData(EventSystem.current)
            {
                pointerId = -1, position = position, pressPosition = position, pointerEnter = target,
                pointerCurrentRaycast = hit, pointerPressRaycast = hit, button = PointerEventData.InputButton.Left,
                clickCount = 1, eligibleForClick = true, rawPointerPress = target
            };
            if (op == "scroll")
            {
                data.scrollDelta = delta;
                return ExecuteEvents.ExecuteHierarchy(target, data, ExecuteEvents.scrollHandler) != null;
            }
            if (op == "pointer_up")
                return ExecuteEvents.ExecuteHierarchy(target, data, ExecuteEvents.pointerUpHandler) != null;

            ExecuteEvents.ExecuteHierarchy(target, data, ExecuteEvents.pointerEnterHandler);
            data.pointerPress = ExecuteEvents.ExecuteHierarchy(target, data, ExecuteEvents.pointerDownHandler);
            if (op == "pointer_down") return data.pointerPress != null;
            if (op == "drag")
            {
                var drag = ExecuteEvents.GetEventHandler<IDragHandler>(target);
                if (drag == null)
                {
                    if (data.pointerPress != null) ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
                    return false;
                }
                data.pointerDrag = drag;
                ExecuteEvents.Execute(drag, data, ExecuteEvents.initializePotentialDrag);
                ExecuteEvents.Execute(drag, data, ExecuteEvents.beginDragHandler);
                data.dragging = true;
                data.eligibleForClick = false;
                data.position += delta;
                data.delta = delta;
                ExecuteEvents.Execute(drag, data, ExecuteEvents.dragHandler);
                if (data.pointerPress != null) ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
                ExecuteEvents.Execute(drag, data, ExecuteEvents.endDragHandler);
                return true;
            }

            var click = ExecuteEvents.GetEventHandler<IPointerClickHandler>(target);
            if (data.pointerPress != null) ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
            return click != null && (data.pointerPress == null || data.pointerPress == click) &&
                ExecuteEvents.Execute(click, data, ExecuteEvents.pointerClickHandler);
        }

        private static void SendToolkit(Node node, string op, Vector2 delta)
        {
            var target = node.Element.panel.Pick(node.PanelCenter);
            var systemEvent = new Event { mousePosition = node.PanelCenter, button = 0, clickCount = 1 };
            void Send(EventBase evt)
            {
                using (evt)
                {
                    evt.target = target;
                    target.SendEvent(evt);
                }
            }

            if (op == "scroll")
            {
                systemEvent.type = EventType.ScrollWheel;
                systemEvent.delta = new Vector2(delta.x, -delta.y);
                Send(WheelEvent.GetPooled(systemEvent));
                return;
            }
            if (op != "pointer_up")
            {
                systemEvent.type = EventType.MouseDown;
                Send(PointerDownEvent.GetPooled(systemEvent));
            }
            if (op == "pointer_down") return;
            if (op == "drag")
            {
                systemEvent.type = EventType.MouseDrag;
                Vector2 end = RuntimePanelUtils.ScreenToPanel(target.panel,
                    new Vector2(node.ScreenCenter.x + delta.x, node.ScreenSize.y - node.ScreenCenter.y - delta.y));
                systemEvent.delta = end - node.PanelCenter;
                systemEvent.mousePosition = end;
                Send(PointerMoveEvent.GetPooled(systemEvent));
            }
            systemEvent.type = EventType.MouseUp;
            Send(PointerUpEvent.GetPooled(systemEvent));
        }

        private static bool TrySetValue(Node node, string op, string text, float? value, bool? isOn, int? index, out object readBack)
        {
            readBack = null;
            switch (op)
            {
                case "set_text":
                    if (node.Component is Gui.InputField input && !input.readOnly)
                    { input.text = text; readBack = input.text; return true; }
                    if (node.Element is TextField field && !field.isReadOnly)
                    { field.value = text; readBack = field.value; return true; }
                    return SetReflectedValue(node.Component, "TMP_InputField", "text", text, out readBack);
                case "set_slider":
                    if (node.Component is Gui.Slider slider)
                    { slider.value = value.Value; readBack = slider.value; return true; }
                    if (node.Element is Toolkit.Slider sliderFloat)
                    { sliderFloat.value = value.Value; readBack = sliderFloat.value; return true; }
                    if (node.Element is SliderInt sliderInt)
                    { sliderInt.value = Mathf.RoundToInt(value.Value); readBack = sliderInt.value; return true; }
                    return false;
                case "set_toggle":
                    if (node.Component is Gui.Toggle toggle)
                    { toggle.isOn = isOn.Value; readBack = toggle.isOn; return true; }
                    if (node.Element is Toolkit.Toggle toggleField)
                    { toggleField.value = isOn.Value; readBack = toggleField.value; return true; }
                    return false;
                case "select_dropdown":
                    if (node.Component is Gui.Dropdown dropdown && index.Value < dropdown.options.Count)
                    { dropdown.value = index.Value; readBack = dropdown.value; return true; }
                    if (node.Element is DropdownField dropdownField && index.Value < dropdownField.choices.Count)
                    { dropdownField.index = index.Value; readBack = dropdownField.index; return true; }
                    return SetReflectedValue(node.Component, "TMP_Dropdown", "value", index.Value, out readBack);
                default:
                    return false;
            }
        }

        private static bool SetReflectedValue(Component component, string typeName, string propertyName, object value, out object readBack)
        {
            readBack = null;
            Type type = component?.GetType();
            while (type != null && type.Name != typeName) type = type.BaseType;
            if (type == null) return false;
            if (typeName == "TMP_InputField" && type.GetProperty("readOnly")?.GetValue(component) is true)
                return false;
            if (typeName == "TMP_Dropdown" && (!(type.GetProperty("options")?.GetValue(component) is System.Collections.IList options) ||
                (int)value >= options.Count))
                return false;
            var property = type.GetProperty(propertyName);
            if (property?.CanWrite != true) return false;
            property.SetValue(component, value);
            readBack = property.GetValue(component);
            return true;
        }

        private sealed class Node
        {
            internal readonly GameObject Target;
            internal readonly Component Component;
            internal readonly UIDocument Document;
            internal readonly VisualElement Element;
            internal readonly Rect Rect;
            private readonly Rect screenViewport;
            internal readonly Vector2 ScreenSize;
            internal Vector2 PanelCenter => Element.worldBound.center;
            internal Vector2 ScreenCenter => new Vector2(Rect.center.x, ScreenSize.y - Rect.center.y);
            internal Rect ViewportRect => ScreenSize.x > 0 && ScreenSize.y > 0
                ? new Rect(Rect.x / ScreenSize.x, 1 - Rect.yMax / ScreenSize.y,
                    Rect.width / ScreenSize.x, Rect.height / ScreenSize.y)
                : default;
            internal string Name => Element == null ? Target.name : string.IsNullOrEmpty(Element.name) ? Kind : Element.name;
            internal string Path => GameObjectFinder.GetPath(Target) + (Element == null ? "" : "/" + ToolkitPath(Element));
            internal string Kind => (Element?.GetType() ?? Component.GetType()).Name;
            internal bool Visible => Rect.width > 0 && Rect.height > 0 && Finite(Rect.center.x) && Finite(Rect.center.y) &&
                screenViewport.Contains(ScreenCenter) &&
                (Element == null || Element.resolvedStyle.visibility == Visibility.Visible);
            internal bool Interactable => Element != null ? Element.enabledInHierarchy :
                Component is Selectable selectable ? selectable.IsActive() && selectable.IsInteractable() :
                Component is Behaviour behaviour && behaviour.isActiveAndEnabled;
            internal string Text => Element is TextElement text ? text.text :
                Element is TextField field ? field.value : Element != null ? Element.Q<Label>()?.text : CanvasText(Target);

            internal Node(GameObject target, Component component)
            {
                Target = target;
                Component = component;
                Rect = CanvasRect(target.transform as RectTransform, out screenViewport, out ScreenSize);
            }
            internal Node(UIDocument document, VisualElement element)
            {
                Target = document.gameObject;
                Document = document;
                Element = element;
                ScreenSize = ResolveGameViewScreenSize();
                screenViewport = new Rect(Vector2.zero, ScreenSize);
                Rect = ToolkitRect(document, element, ScreenSize);
            }
        }

        internal static Vector2 ResolveGameViewScreenSize()
        {
            var gameViewSize = Handles.GetMainGameViewSize();
            if (gameViewSize.x >= 1f && gameViewSize.y >= 1f)
                return gameViewSize;
            return new Vector2(Screen.width, Screen.height);
        }

        internal static Rect CanvasRect(RectTransform transform, out Rect screenViewport, out Vector2 screenSize)
        {
            screenSize = ResolveGameViewScreenSize();
            screenViewport = new Rect(Vector2.zero, screenSize);
            if (transform == null) return default;
            var canvas = transform.GetComponentInParent<Canvas>()?.rootCanvas;
            if (canvas == null || !canvas.isActiveAndEnabled || canvas.targetDisplay != 0) return default;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? VisualCaptureService.GameViewCamera();
            if (canvas.renderMode == RenderMode.WorldSpace && camera == null) return default;
            if (camera != null)
            {
                var viewport = camera.rect;
                if (camera.targetTexture != null || camera.targetDisplay != 0 || viewport.width <= 0 || viewport.height <= 0 ||
                    camera.WorldToScreenPoint(transform.position).z <= 0) return default;

                // Camera projection uses render pixels, which may differ from Screen dimensions in the Editor.
                screenViewport = camera.pixelRect;
                screenSize = new Vector2(screenViewport.width / viewport.width, screenViewport.height / viewport.height);
            }
            else if (canvas.pixelRect.width >= 1f && canvas.pixelRect.height >= 1f)
            {
                // ScreenSpaceOverlay coordinates live in canvas.pixelRect; Screen.width/height during
                // EditorApplication.update can reflect whichever EditorWindow repainted last.
                screenViewport = canvas.pixelRect;
                screenSize = canvas.pixelRect.size;
            }
            var corners = new Vector3[4];
            transform.GetWorldCorners(corners);
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            foreach (var corner in corners)
            {
                var screen = RectTransformUtility.WorldToScreenPoint(camera, corner);
                screen.y = screenSize.y - screen.y;
                min = Vector2.Min(min, screen);
                max = Vector2.Max(max, screen);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect ToolkitRect(UIDocument document, VisualElement element, Vector2 screenSize)
        {
            if (document.panelSettings == null || document.panelSettings.targetTexture != null || document.panelSettings.targetDisplay != 0)
                return default;
            for (var current = element; current != null; current = current.parent)
                if (current.resolvedStyle.display == DisplayStyle.None) return default;
            var origin = RuntimePanelUtils.ScreenToPanel(element.panel, Vector2.zero);
            var end = RuntimePanelUtils.ScreenToPanel(element.panel, screenSize);
            var span = end - origin;
            if (span.x == 0 || span.y == 0) return default;
            var scale = new Vector2(screenSize.x / span.x, screenSize.y / span.y);
            var bounds = element.worldBound;
            return new Rect(Vector2.Scale(bounds.position - origin, scale), Vector2.Scale(bounds.size, scale));
        }

        private static string ToolkitPath(VisualElement element)
        {
            var parts = new Stack<string>();
            for (; element != null; element = element.parent)
                parts.Push(string.IsNullOrEmpty(element.name) ? element.GetType().Name : element.name);
            return string.Join("/", parts);
        }

        private static string CanvasText(GameObject target)
        {
            var legacy = target.GetComponentInChildren<Text>();
            if (legacy != null) return legacy.text;
            var tmp = target.GetComponentsInChildren<MonoBehaviour>().FirstOrDefault(component => component != null &&
                (component.GetType().Name == "TextMeshProUGUI" || component.GetType().Name == "TMP_InputField"));
            return tmp?.GetType().GetProperty("text")?.GetValue(tmp) as string;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static object Invalid(string parameter, string error) =>
            new { error, errorCode = SkillParamUtil.SemanticInvalidCode, parameter };
    }
}

// Producer:Betsy
