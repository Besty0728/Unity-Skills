# Unity Camera & Visual Capture Skills

Manage Game Cameras, Scene View navigation/shading, and persistent Scene View bookmarks through `camera`, and capture Game Camera, Game View, Scene View, or EditorWindow screenshots through `visual_capture`. Per-action parameters come from `GET /skills/schema?names=camera,visual_capture&wire=v2` (or `&action=<act>` for a single action). Execution, dryRun, and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating, inspecting, configuring, listing, or deleting Game Cameras (`camera`)
- Framing, orbiting, shading, or bookmarking the Editor Scene View (`camera`)
- Capturing and annotating camera, Game View, Scene View, or EditorWindow PNGs, diffing pixels, and collecting angles or Play Mode frames (`visual_capture`)

## Rules
- `camera:get_info` returns Game Camera properties when any target locator (`name`/`entityId`/`instanceId`/`path`) is passed, and returns the Editor Scene View viewport camera when `sceneView=true` or no target locator is supplied.
- `camera:configure` validates `clearFlags` and `layerNames` before writing anything and echoes all camera properties plus `applied` (parameter names actually written, e.g. `bgA`, `fieldOfView`, `layerNames`). No follow-up read is needed.
- `camera:sceneview_control` positions the Scene View `pivot` (the framed world point), not the eye position; `instant=true` (default) applies synchronously and returns `cameraPosition`.
- `camera:bookmark_set` persists selection + Scene View camera state in `EditorPrefs` (`UnitySkills_Bookmarks`), surviving domain reloads.
- `visual_capture:screenshot` renders a specific Game Camera offscreen when `source="camera"` (or when a camera locator is passed), or captures the composited Game View when `source="game_view"` (default when no locator is passed). Local agents should read the saved file at `path` instead of setting `returnImage=true`.
- For asynchronous Game View screenshots, Unity writes the PNG on the next frame at the requested integer supersampling factor. The immediate `returnImage` preview scales the current composited Game View, including overlay UI, up to `maxDimension`.
- Cinemachine virtual cameras live in [cinemachine](../cinemachine/MODULE.md); Timeline camera tracks live in [timeline](../timeline/MODULE.md).

### camera

Unified camera and Scene View skill dispatched by required `action` (`create`, `get_info`, `list`, `configure`, `delete`, `sceneview_control`, `sceneview_shading`, `bookmark_set`, `bookmark_goto`, `bookmark_list`, `bookmark_delete`, `bookmark`). Shared locators: `name`, `entityId`, `instanceId`, `path`. Query `GET /skills/schema?names=camera&action=<act>&wire=v2` for exact parameters.

## Camera Actions Overview

| Action | Mode | Key Parameters & Notes |
|--------|------|------------------------|
| `create` | FullAuto | `name`, `x/y/z` (default `0, 1, -10`), `addAudioListener` |
| `get_info` | SemiAuto (RO) | Pass target locator for Game Camera properties, or omit / `sceneView=true` for Scene View viewport |
| `list` | SemiAuto (RO) | Lists all Game Cameras ordered by `depth` |
| `configure` | FullAuto | `fieldOfView`, `nearClipPlane`, `farClipPlane`, `depth`, `clearFlags`, `bgR/G/B/A`, `layerNames`, `orthographic`, `orthographicSize` |
| `delete` | NeverInSemi | `Operation.Delete`; deletes Game Camera GameObject with Undo + Workflow snapshot |
| `sceneview_control` | FullAuto | `mode` (`set_transform`/`look_at`/`align_to_object`/`get_info`, auto-inferred), `posX/Y/Z`, `rotX/Y/Z`, `size`, `instant`, `x/y/z`, or target locator |
| `sceneview_shading` | FullAuto | `drawMode` (`Shaded`, `Wireframe`, `ShadedWireframe`, `Overdraw`, `Mipmaps`, `BakedLightmap`, `ShadowCascades`, ...); omit to read current mode |
| `bookmark_set` | FullAuto | Save selection and Scene View by `bookmarkName` with optional `note`. |
| `bookmark_goto` | FullAuto | Restore `bookmarkName`. |
| `bookmark_list` | SemiAuto (RO) | List saved bookmarks. |
| `bookmark` | FullAuto | Combined action with `operation` (`set`/`goto`/`list`), `bookmarkName`, `note`. |
| `bookmark_delete` | NeverInSemi | Delete a persistent bookmark by `bookmarkName` |

### visual_capture

Query `GET /skills/schema?names=visual_capture&action=<act>&wire=v2` for exact parameters.

## Visual Capture Actions Overview

| Action | Mode | Key Parameters & Notes |
|--------|------|------------------------|
| `screenshot` | FullAuto | `source` (`camera` or `game_view`; auto-inferred), camera locator, `savePath`/`filename`, `width`, `height`, `annotate`, `returnImage` |
| `sceneview_screenshot` | FullAuto | `filename` (under `Assets/Screenshots/`), `includeOverlays` (default `true`), `annotate`, `returnImage` |
| `contact_sheet` | FullAuto | `preset` (`4-view`/`6-view`, target locator or scene) or 4–6 `cameras` (`label`). `width`/`height` set panel aspect. |
| `diff` | FullAuto | Compare equal-size PNGs (`beforePath`, `afterPath`, `threshold` 0–255). Pass `savePath` or `returnImage` for a diff PNG. |
| `filmstrip` | FullAuto | In Play Mode, sample `frameCount` (4–8) every `frameInterval` frames or `timePoints` (0–120s). Poll `GET /jobs/{jobId}`. |
| `editor_window` | FullAuto | `windowTitle`/`windowType` (exact then substring), `listWindows`, `activateTab`, `restoreTab`, `savePath`/`filename`, `returnImage`, `maxDimension` |

- `editor_window` works on Unity 2022.3+ and Unity 6 without OS screen-recording permission or window focus; returns structured errors in `-batchmode` or on minimized/zero-size windows.

- `annotate` accepts `none`, `bounds` (renderers), `ui_rects` (UGUI and UI Toolkit controls in the Game View), `colliders`, or `navmesh` (bounds per area). Annotated Scene View captures use its offscreen camera. Capture the composited Game View for screen-space UI. Set `synchronous=true` if the PNG must be available when the call returns.
- `marks` entries include the mark number, name, entity ID when available, and clipping status. `occludedBy` names a center-point raycast blocker when one is found. The camera test uses colliders. The UI test uses the active EventSystem or UI Toolkit's runtime screen-panel order. Marks are capped at 64 per panel with `marksTruncated` when the cap is exceeded.
- Mark, panel, frame and diff rectangles are `[x,y,width,height]` from the top-left of the saved image. `differenceRate` ranges from 0 to 1. Scale coordinates by `imageWidth/width` and `imageHeight/height` when consuming a downsampled inline image.
- `maxDimension` limits the longest side of contact sheets, filmstrips and base64 PNGs. A single offscreen camera PNG is saved at the requested `width` and `height` when the graphics device supports that size. Pass `savePath` under `Assets/` for new artifacts, or `filename` to save under `Assets/Screenshots/`. Filmstrip jobs can be cancelled with `job:cancel`.

**DO NOT** (retired names and hallucinations):
- Legacy `camera_create`, `camera_list`, `camera_get_info`, `camera_get_properties`, `camera_set_properties`, `camera_set_culling_mask`, `camera_set_orthographic`, `camera_set_transform`, `camera_look_at`, and `camera_align_view_to_object` are retired -> use `camera` with `action`.
- Legacy `camera_screenshot`, `camera_sceneview_screenshot`, and `scene_screenshot` are retired -> use `visual_capture` with `action`.
- `camera_set_fov` -> use `camera` (`action:"configure"`, `fieldOfView`).
- `camera_move` / `camera_rotate` -> use `camera` (`action:"sceneview_control"`) for Scene View or `gameobject` (`action:"set_transform"`) for Game Cameras.

## Common Errors

| Error | Fix |
|-------|-----|
| `TARGET_NOT_FOUND` | List Game Cameras with `camera` (`action:"list"`) and pass `entityId` or `path`. |
| `MISSING_PARAM` | Supply `action`, target locator on `configure`/`delete`, or `bookmarkName` on `bookmark_set`, `bookmark_goto`, or `bookmark_delete`. |
| `SEMANTIC_INVALID` | Pass a valid `clearFlags` (`Skybox`/`SolidColor`/`Depth`/`Nothing`), defined `layerNames`, valid `drawMode`, or open a Scene View window. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) -> [error codes](../../references/protocol-error-codes.md).
