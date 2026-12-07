# UI Toolkit - Design Rules

<!-- version-anchor: pkg=com.unity.ui ver=6000.5 source=manual note=unity-editor-bundled -->

**Version scope:** Unity **2022.3 LTS** (`UnityEngine.UIElements` / `UnityEditor.UIElements`) and **Unity 6 (`6000.0` – `6000.5`)**. Always check `ProjectSettings/ProjectVersion.txt` before using Unity 6-only features (`[UxmlElement]`, Runtime Data Binding, native World Space UI).

Advisory module. Covers runtime & editor UI Toolkit authoring, cross-version breaking differences between Unity 2022.3 LTS and Unity 6, USS layout traps, and event propagation rules.

## When to use

Load before writing or reviewing any of:
- Custom `VisualElement` subclasses exposed to UXML (`[UxmlElement]` vs legacy `UxmlFactory`/`UxmlTraits`)
- Runtime `UIDocument` + `PanelSettings` setup (Screen Space vs Unity 6 World Space UI)
- Unity 6 Runtime Data Binding (`dataSource`, `DataBinding`, `[CreateProperty]`, `INotifyBindablePropertyChanged`)
- UXML structure, USS Flexbox layout, theme stylesheets, or `VisualTreeAsset.CloneTree()` / `Instantiate()`
- UI Toolkit pointer/click/value-change events, `PickingMode`, or EditorWindow UI (`CreateGUI`)

## Version Difference Matrix (Unity 2022.3 LTS vs Unity 6)

| Area | Unity 2022.3 LTS | Unity 6 (`6000.0` – `6000.5`) |
|------|------------------|-------------------------------|
| Custom UXML controls | Nested `public new class UxmlFactory : UxmlFactory<MyCtrl, UxmlTraits> {}` + `UxmlTraits` boilerplate | **`[UxmlElement]`** on a **`partial` class** + **`[UxmlAttribute]`** (C# source generator). Legacy `UxmlFactory`/`UxmlTraits` are obsolete in Unity 6 and removed in `6000.7` alpha. For cross-version packages, guard with `#if UNITY_6000_0_OR_NEWER` / `#else`. |
| Runtime Data Binding | **Not built-in** (Editor `SerializedObject` `Bind()` only; runtime uses manual `RegisterValueChangedCallback` / presenter updates) | **Built-in Runtime Data Binding:** bind plain C# POCOs or `ScriptableObject`s via `element.dataSource`, `element.SetBinding("text", new DataBinding { dataSourcePath = ... })`, or UXML `<Bindings>` / `data-source-path` + `binding-mode`. |
| Property exposure for binding | N/A | Decorate bound properties with **`[Unity.Properties.CreateProperty]`**; implement `INotifyBindablePropertyChanged` (or `INotifyPropertyChanged`) for efficient push notifications and two-way bindings. |
| World Space UI | **Not native** (requires `PanelSettings.targetTexture` RenderTexture + quad + custom raycast) | **Native World Space UI** (mature `6000.2+`, refined `6000.3`–`6000.5`): set `PanelSettings` **Render Mode = World Space** and configure Input System panel input — delete RenderTexture hacks. |
| `Button.clicked` / `ClickEvent` & `RegisterCallback` | Available | Available; Unity 6 adds `NavigationSubmitEvent` consistency and improved multi-column `MultiColumnListView` / `TreeView` APIs (`6000.2+` deprecates old IMGUI `TreeView`). |

## Critical Rule Summary

| # | Rule | Why it breaks if violated |
|---|------|---------------------------|
| 1 | **In Unity 6, `[UxmlElement]` classes MUST be `partial`** and carry `[UxmlAttribute]` on properties (plus `[CreateProperty]` if used with Runtime Data Binding). Never mix `[UxmlElement]` with a nested `UxmlFactory` on the same class. | Non-partial `[UxmlElement]` fails source generation; mixing with `UxmlFactory` produces duplicate factory conflicts. |
| 2 | **Never query `UIDocument.rootVisualElement` in `Awake()` — use `OnEnable()`.** `UIDocument` reconstructs its visual tree on every `OnEnable()` and destroys it on `OnDisable()`. | `rootVisualElement` is often `null` in `Awake()`, and cached `VisualElement` references or callbacks go stale after `SetActive(false)` -> `SetActive(true)`. Always query and register callbacks in `OnEnable()`, and unregister in `OnDisable()`. |
| 3 | **Never rely on `Q<T>()` inside `Update()`.** Cache queried elements (`root.Q<Label>("hp-label")`) in `OnEnable()` and update only when state changes (or use Unity 6 Data Binding). | Per-frame tree traversal causes unnecessary GC and CPU overhead. |
| 4 | **USS controls visibility via `DisplayStyle.None` (or USS classes like `.hidden { display: none; }`) vs `Visibility.Hidden`.** `display: none` removes the element from Flexbox layout; `visibility: hidden` keeps its layout space. Never mix inline `style.display` with USS class toggles expecting the class to win — inline styles override USS rules! | An inline `element.style.display = DisplayStyle.Flex` permanently overrides `.hidden { display: none; }` until cleared with `StyleKeyword.Null`. |
| 5 | **Set `pickingMode = PickingMode.Ignore` (`picking-mode: ignore;` in UXML) on non-interactive overlay containers and decorative labels/icons.** | Full-screen HUD wrappers default to `PickingMode.Position` and silently intercept pointer clicks meant for 3D scene raycasts or elements underneath. |
| 6 | **Understand `TrickleDown` vs `BubbleUp` event propagation.** `RegisterCallback<PointerDownEvent>(cb)` listens on target + bubble phase; pass `TrickleDown.TrickleDown` only when an ancestor must intercept before children. Stop unwanted parent handling with `evt.StopPropagation()`. | Registering on the wrong phase misses clicks swallowed by child `Button`/`ScrollView` controls. |
| 7 | **Use `ListView` / `MultiColumnListView` virtualization (`makeItem` + `bindItem` + `unbindItem`) for dynamic lists > 20 items — never loop `parent.Add(new VisualElement())` for hundreds of rows.** | Unvirtualized DOM trees blow up layout/mesh-generation time; forgetting `unbindItem` leaks stale callbacks onto recycled rows! |
| 8 | **Do NOT use unsupported CSS features in USS.** USS is a subset of CSS: `display` supports only `flex` and `none` (no `grid`, no `block`, no `inline-block`, no `z-index` — draw order is strictly tree sibling order, use `BringToFront()` / `SendToBack()`). | Unsupported CSS properties are ignored or emit USS import warnings. |
| 9 | **In Unity 6 Runtime Data Binding, re-apply dynamic `SetBinding` calls in `OnEnable()` and verify `bindingMode` (`ToTarget`, `TwoWay`, `ToSource`).** | Dynamically instantiated elements lose bindings if their `UIDocument` is toggled off/on; `ToTarget` (one-way) will never write `TextField` edits back to your C# model. |
| 10 | **Editor UI (`EditorWindow.CreateGUI`): never use `OnGUI` / IMGUI alongside UI Toolkit unless explicitly wrapping an `IMGUIContainer`, and never mutate the visual tree during layout/repaint callbacks.** | Tree mutation during repaint throws exceptions and triggers infinite repaint loops. |

## Anti-Hallucination Pitfalls

- Do **not** assume `z-index`, `display: grid`, `box-shadow`, or `calc()` (outside supported versions) work like browser CSS — USS uses Flexbox + tree order.
- Do **not** forget to assign a **`PanelSettings`** asset (with a **Theme Style Sheet**, e.g. `UnityDefaultRuntimeTheme.tss`) on runtime `UIDocument` components — without `PanelSettings`, nothing renders at runtime.
- Do **not** call `AssetDatabase` or `UnityEditor.UIElements.*` inside runtime assemblies (`UnityEngine.UIElements` only!).
- Do **not** emit `[UxmlElement]` without `#if UNITY_6000_0_OR_NEWER` if the project targets Unity 2022.3 LTS.

## Routing to Other Modules

- Editor REST UXML/USS & `UIDocument` authoring → [uitoolkit](../uitoolkit/MODULE.md)
- Input System & World Space panel input → [inputsystem-design](../inputsystem-design/MODULE.md)
- Performance review of UI redraws & allocations → [performance](../performance/MODULE.md)
