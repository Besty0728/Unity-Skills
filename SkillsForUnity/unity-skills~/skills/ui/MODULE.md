# Unity UI Skill

Use `ui` for Canvas-based UGUI. For UI Toolkit use `uitoolkit` or `uitoolkit_document`. See the [execution and dryRun rules](../../SKILL.md) and [UGUI examples](UI_REFERENCE.md).

## When to use
- Creating a Canvas and UGUI controls (panels, buttons, text, images, sliders, toggles, dropdowns, input fields, scroll views, scrollbars)
- Adding UGUI layout and visual helpers (`LayoutElement`, `CanvasGroup`, `Mask`/`RectMask2D`, `Outline`/`Shadow`, `LayoutGroup`)
- Setting anchors, RectTransform geometry, child layout groups, text, Image fill/sprite, or Selectable transitions/colors
- Aligning or distributing selected UI elements, or finding/inspecting/deleting UGUI nodes

## Rules

- **Identifiers**: single targets and batch items locate objects by `entityId > instanceId > path > name`. A stale `entityId` or `instanceId` returns `TARGET_NOT_FOUND` (never a fallback). On `create`, `parentEntityId`, `parentInstanceId`, and `parentPath` outrank `parent`/`parentName` and never fall back to another Canvas on miss; a plain `parent` name falls back to the first Canvas or creates one.
- **TextMeshPro auto-detection**: creating or editing text uses `TextMeshProUGUI` (and `TMP_InputField`/`TMP_Dropdown`) when TMP is installed, otherwise legacy `UnityEngine.UI.Text`. Responses report `usingTMP`.
- **Upfront validation**: `renderMode`, `type` (create element type or `Image.Type`), `movementType`, `direction`, `maskType`, `effectType`, `preset`, `layoutType`, `fillMethod`, `transition`, `navigationMode`, `spritePath`, and `texturePath` are validated before any object is created or modified; an invalid value writes nothing and returns `SEMANTIC_INVALID` or `TARGET_NOT_FOUND`.
- **ColorBlock partial updates**: on `configure`, every Selectable color channel (`normalR/G/B/A`, `highlightedR/G/B/A`, `pressedR/G/B/A`, `disabledR/G/B/A`) is independent (0–1 floats); omitted channels keep their current value.
- **Selection-driven alignment**: `align` operates on the UI elements currently selected in the Hierarchy (at least 2 for align, at least 3 for distribute).
- **Batching** (`items` JSON array string): `create`, `add_layout`, `set_layout`, `configure`, and `delete` all support `items`. Prefer `create` with `items` when creating two or more controls.
- `configure` batches are atomic by default. Top-level `atomic:false` keeps successful edits. Mixed results carry `completed:true`, `success:false`, counts and per-item `results`. Correct and retry failed items. If all fail, the request returns a structured error. Dry run lists unresolved targets in `validation.warnings`; the full plan also flags them in `batchPreview`.
- **World-space XR UI**: build a Canvas here first, then convert it with XR skills if needed.

### ui

Pass the required `action`. Get its parameters with `GET /skills/schema?names=ui&action=<act>&wire=v2`, or omit `action` for the resource schema.

## Actions Overview

| Action | Mode | Batch `items` | Key Parameters & Notes |
|--------|------|---------------|------------------------|
| `create` | FullAuto | Yes | `type` (req: `canvas`, `panel`, `button`, `text`, `image`, `rawimage`, `inputfield`, `slider`, `toggle`, `dropdown`, `scrollview`, `scrollbar`), `name`, `parent*`, plus per-type params (`renderMode`, `text`, `label`, `fontSize`, `r/g/b/a`, `width/height` [on `panel`, explicit `width`/`height` uses centered anchors; omit both for full stretch], `posX/Y`, `spritePath`, `texturePath`, `placeholder`, `contentType`, `minValue/maxValue/value/wholeNumbers`, `isOn`, `options`, `horizontal/vertical/movementType`, `direction/size/numberOfSteps`) |
| `add_layout` | FullAuto | Yes (atomic) | `kind` or `component` (`layoutElement`, `canvasGroup`, `mask`, `rectMask2D`, `outline`, `shadow`, `vertical`, `horizontal`, `grid`); preserves all `LayoutElement`, `CanvasGroup`, `Mask`, `Outline`/`Shadow`, and `LayoutGroup` fields |
| `set_layout` | FullAuto | Yes (atomic) | `layoutType` (`Vertical`/`Horizontal`/`Grid`, `spacing`, `padding*`, `gridColumns`, `cellSizeX/Y`, `childAlignment`, `controlChild*`, `childForceExpand*`), `preset` (12 presets, `setPivot`, `setPosition`), and/or rect (`x/y/posX/posY`, `width/height`, `left/right/top/bottom`) |
| `configure` | FullAuto | Yes (atomic by default) | `text`, `fontSize` (also targets child text on buttons/inputs); Image (`type`, `fillMethod`, `fillAmount`, `fillClockwise`, `fillOrigin`, `preserveAspect`, `spritePath`, `pixelsPerUnitMultiplier`); Selectable (`transition`, `interactable`, `navigationMode`, `normal/highlighted/pressed/disabled` `R/G/B/A`, `colorMultiplier`, `fadeDuration`); full `RectTransform` (`preset`, `anchorMin/Max*`, `pivot*`, `anchoredPos*`, `sizeDelta*`, `offsetMin/Max*`, `localPos/Rot/Scale*`, `width/height`) |
| `align` | FullAuto | No | Selection-driven: `alignment` (`Left`/`Center`/`Right`/`Top`/`Middle`/`Bottom`, min 2) or distribute via `direction` (`Horizontal`/`Vertical`) / `mode:"distribute"` (min 3) |
| `get_info` | SemiAuto (RO) | No | Returns full `RectTransform` geometry, `uiType`, and attached UI `components` summary (`canvas`, `text`, `image`, `rawImage`, `selectable`, `canvasGroup`, `layoutElement`, `layoutGroup`, `mask`) |
| `find` | SemiAuto (RO) | No | `uiType` (optional filter, e.g. `Canvas`, `Button`, `Text`, `Image`), `limit` (default `50`) |
| `delete` | NeverInSemi | Yes (atomic) | `Operation.Delete`; deletes UI GameObject(s) with Undo + Workflow snapshot (`items` accepts locator objects or name strings) |

**DO NOT** (retired names and hallucinations):
- Legacy `ui_create_*`, `ui_create_batch`, `ui_set_text`, `ui_set_image`, `ui_configure_selectable`, `ui_set_rect`, `ui_set_anchor`, `ui_set_rect_transform`, `ui_set_rect_transform_batch`, `ui_get_rect_transform`, `ui_layout_children`, `ui_align_selected`, `ui_distribute_selected`, `ui_add_layout_element`, `ui_add_canvas_group`, `ui_add_mask`, `ui_add_outline`, and `ui_find_all` are retired → use `ui` with `action` (and `items` for batching).
- `ui_set_rect_transform_batch` → `ui` with `{"action":"configure","atomic":false,"items":[{"name":"Panel","anchoredPosX":12}]}` to retain the legacy partial-success behavior.
- `ui_add_canvas` / `ui_create_label` / `ui_create_checkbox` → `ui` (`action:"create"`, `type:"canvas"` / `"text"` / `"toggle"`).
- `ui_set_color` → `component` (`action:"set"`) on `Image`/`Text`, or `ui` (`action:"configure"`) for Selectable colors.
- Do not confuse UGUI (`ui`) with UI Toolkit (`uitoolkit` / `uitoolkit_document`).

### ui_runtime

During Play Mode, `inspect_live` returns UGUI and UI Toolkit controls with top-left screen rectangles and center-point raycast blockers. In a UI Toolkit project without an EventSystem, inspection and interaction follow the runtime order of the visible screen panels. For `interact`, pass a UGUI locator or `uiDocument` + `elementName` for UI Toolkit. Use an element name, `#name`, or a unique `.class`.

Use `operation` of `click`, `pointer_down`, `pointer_up`, `drag`, `scroll`, `set_text`, `set_slider`, `set_toggle`, or `select_dropdown`. UGUI pointer events require an active EventSystem with a raycaster. Drag and scroll take `deltaX`/`deltaY` with positive y upwards. Value operations invoke the control's change notification.

## Common Errors

| Error | Fix |
|-------|-----|
| `TARGET_NOT_FOUND` | Missing UI GameObject, parent, component (`RectTransform`/`Text`/`Image`/`Selectable`), or sprite/texture → locate via `ui` (`action:"find"`) or `gameobject` (`action:"find"`). |
| `MISSING_PARAM` | Supply `action`, `type` on single `create`, target locator, or at least one layout/configure property; inspect via `?mode=dryRun`. |
| `SEMANTIC_INVALID` | Pass a valid `action`, `type`, `kind`, `preset`, `layoutType`, `alignment`, `direction`, `maskType`, `effectType`, `transition`, or `navigationMode` from `validValues`. |
| `SKILL_ERROR` | Selection-based `align` had fewer than 2 (align) or 3 (distribute) UI elements selected in the Hierarchy. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) → [error codes](../../references/protocol-error-codes.md).
