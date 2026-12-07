# UGUI Reference

Extended UGUI examples and element and property details for the unified `ui` skill. The entry [MODULE.md](MODULE.md) keeps routing, action summary, and core rules; exact per-action parameters come from `GET /skills/schema?names=ui&action=<act>&wire=v2`.

## Efficient Menu Example

```
curl -s "http://localhost:<port>/skill/ui?expectProject=<project>" -d '{"action":"create","type":"canvas","name":"MainMenu"}'
curl -s "http://localhost:<port>/skill/ui?expectProject=<project>" -d '{"action":"create","type":"panel","name":"MenuPanel","parent":"MainMenu","a":0.65}'
curl -s "http://localhost:<port>/skill/ui?expectProject=<project>" -d '{"action":"set_layout","name":"MenuPanel","preset":"MiddleCenter","width":300,"height":200,"layoutType":"Vertical","spacing":12}'
curl -s "http://localhost:<port>/skill/ui?expectProject=<project>" -d '{"action":"create","items":"[{\"type\":\"button\",\"name\":\"StartBtn\",\"parent\":\"MenuPanel\",\"text\":\"Start\",\"width\":220,\"height\":44},{\"type\":\"button\",\"name\":\"QuitBtn\",\"parent\":\"MenuPanel\",\"text\":\"Quit\",\"width\":220,\"height\":44}]"}'
```

## TextMeshPro Support

UI creation and `configure` auto-detect TextMeshPro:
- With TMP installed: uses `TextMeshProUGUI`, `TMP_InputField`, and `TMP_Dropdown`
- Without TMP: falls back to legacy `UnityEngine.UI.Text`, `InputField`, and `Dropdown`

## Extended Create Types (`action:"create"`)

### Dropdown (`type:"dropdown"`)

| Parameter | Description |
|-----------|-------------|
| `name` | Dropdown name (default `"Dropdown"`) |
| `parent` / `parentEntityId` | Parent object |
| `options` | Comma-separated options (default `"Option A, Option B, Option C"`) |
| `width` / `height` | Rect size (default `160` x `30`) |

### ScrollView (`type:"scrollview"`)

| Parameter | Description |
|-----------|-------------|
| `name` | ScrollView name (default `"ScrollView"`) |
| `parent` / `parentEntityId` | Parent object |
| `width` / `height` | Size (default `300` x `200`) |
| `horizontal` / `vertical` | Scroll axes (default `false` / `true`) |
| `movementType` | `Unrestricted`, `Elastic` (default), or `Clamped` |

### RawImage (`type:"rawimage"`)

| Parameter | Description |
|-----------|-------------|
| `name` | Element name (default `"RawImage"`) |
| `parent` / `parentEntityId` | Parent object |
| `texturePath` | Texture asset path (fails before creation if missing) |
| `width` / `height` | Size (default `100` x `100`) |

### Scrollbar (`type:"scrollbar"`)

| Parameter | Description |
|-----------|-------------|
| `name` | Element name (default `"Scrollbar"`) |
| `parent` / `parentEntityId` | Parent object |
| `direction` | `LeftToRight`, `RightToLeft`, `BottomToTop` (default), or `TopToBottom` |
| `value` | Initial value (default `0`) |
| `size` | Handle size (default `0.2`) |
| `numberOfSteps` | `0` for continuous |

## Layout & Visual Components (`action:"add_layout"`)

- **LayoutElement** (`kind:"layoutElement"`): `minWidth`, `minHeight`, `preferredWidth`, `preferredHeight`, `flexibleWidth`, `flexibleHeight`, `ignoreLayout`, `layoutPriority`
- **CanvasGroup** (`kind:"canvasGroup"`): `alpha` (0–1), `interactable`, `blocksRaycasts`, `ignoreParentGroups`
- **Mask / RectMask2D** (`kind:"mask"` or `"rectMask2D"`): `maskType` (`Mask` or `RectMask2D`), `showMaskGraphic`
- **Outline / Shadow** (`kind:"outline"` or `"shadow"`): `effectType` (`Outline` or `Shadow`), `r/g/b/a`, `distanceX`, `distanceY`, `useGraphicAlpha`
- **LayoutGroup** (`kind:"vertical"` / `"horizontal"` / `"grid"`): `spacing`, `paddingLeft/Right/Top/Bottom`, `gridColumns`, `cellSizeX/Y`, `childAlignment`, `controlChildWidth/Height`, `childForceExpandWidth/Height`

## Property Configuration (`action:"configure"`)

- **Text**: `text` (auto-detects TMP or legacy `Text`)
- **Image**: `type` (`Simple`, `Sliced`, `Tiled`, `Filled`), `fillMethod` (`Horizontal`, `Vertical`, `Radial90`, `Radial180`, `Radial360`), `fillAmount`, `fillClockwise`, `fillOrigin`, `preserveAspect`, `spritePath`, `pixelsPerUnitMultiplier`
- **Selectable**: `transition` (`None`, `ColorTint`, `SpriteSwap`, `Animation`), `interactable`, `navigationMode` (`None`, `Horizontal`, `Vertical`, `Automatic`, `Explicit`), `normalR/G/B/A`, `highlightedR/G/B/A`, `pressedR/G/B/A`, `disabledR/G/B/A`, `colorMultiplier`, `fadeDuration`
- **RectTransform**: `preset`, `setPivot`, `setPosition`, `anchorMinX/Y`, `anchorMaxX/Y`, `pivotX/Y`, `anchoredPosX/Y/Z`, `sizeDeltaX/Y`, `offsetMinX/Y`, `offsetMaxX/Y`, `localPosX/Y/Z`, `localRotX/Y/Z`, `localScaleX/Y/Z`, `width`, `height`

Each of the four ColorBlock states accepts independent 0–1 RGBA channels (`normalA`, `highlightedA`, `pressedA`, `disabledA`). Omitted channels keep their current value, so `pressedA:0.5` dims the pressed state without altering its hue. All enums (`transition`, `navigationMode`, `type`, `fillMethod`, `preset`) and asset paths (`spritePath`) are validated before the first write; a rejected call leaves every property untouched.

## Best Practices

1. Create the Canvas before child controls, and group related controls in panels.
2. Use `action:"create"` with `items` when spawning multiple controls, and `action:"configure"` with `items` for bulk RectTransform updates.
3. Prefer `set_layout` (`layoutType` and `preset`) over manual pixel nudging for reusable responsive screens.
4. For 3D or VR-facing UI, build the Canvas first and convert it for XR rather than hand-wiring a world-space hierarchy from scratch.
