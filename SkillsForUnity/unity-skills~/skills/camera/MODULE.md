# Unity Camera & Visual Capture Skills

Manage Game Cameras, Scene View navigation/shading, and persistent Scene View bookmarks through `camera`, and capture Game Camera, Game View, or Scene View screenshots through `visual_capture`. Per-action parameters come from `GET /skills/schema?names=camera,visual_capture&wire=v2` (or `&action=<act>` for a single action). Execution, dryRun, and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating, inspecting, configuring, listing, or deleting Game Cameras (`camera`)
- Framing, orbiting, shading, or bookmarking the Editor Scene View (`camera`)
- Capturing PNG screenshots (with optional `returnImage=true` base64 payload) of a Game Camera, composited Game View, or Editor Scene View (`visual_capture`)

## Rules
- `camera:get_info` returns Game Camera properties when any target locator (`name`/`entityId`/`instanceId`/`path`) is passed, and returns the Editor Scene View viewport camera when `sceneView=true` or no target locator is supplied.
- `camera:configure` validates `clearFlags` and `layerNames` before writing anything and echoes all camera properties plus `applied` (parameter names actually written, e.g. `bgA`, `fieldOfView`, `layerNames`). No follow-up read is needed.
- `camera:sceneview_control` positions the Scene View `pivot` (the framed world point), not the eye position; `instant=true` (default) applies synchronously and returns `cameraPosition`.
- `camera:bookmark` persists selection + Scene View camera state in `EditorPrefs` (`UnitySkills_Bookmarks`), surviving domain reloads.
- `visual_capture:screenshot` renders a specific Game Camera offscreen when `source="camera"` (or when a camera locator is passed), or captures the composited Game View when `source="game_view"` (default when no locator is passed). Local agents should read the saved file at `path` instead of setting `returnImage=true`.
- Cinemachine virtual cameras live in [cinemachine](../cinemachine/MODULE.md); Timeline camera tracks live in [timeline](../timeline/MODULE.md).

### camera

Unified camera and Scene View skill dispatched by required `action` (`create`, `get_info`, `list`, `configure`, `delete`, `sceneview_control`, `sceneview_shading`, `bookmark`, `camera:bookmark_delete`). Shared locators: `name`, `entityId`, `instanceId`, `path`. Query `GET /skills/schema?names=camera&action=<act>&wire=v2` for exact parameters.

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
| `bookmark` | FullAuto | `operation` (`set`/`goto`/`list`), `bookmarkName`, `note` (persisted in `EditorPrefs`) |
| `camera:bookmark_delete` | NeverInSemi | Delete a persistent bookmark by `bookmarkName` |

### visual_capture

Unified screenshot capture skill dispatched by required `action` (`screenshot`, `sceneview_screenshot`). Query `GET /skills/schema?names=visual_capture&action=<act>&wire=v2` for exact parameters.

## Visual Capture Actions Overview

| Action | Mode | Key Parameters & Notes |
|--------|------|------------------------|
| `screenshot` | FullAuto | `source` (`camera` or `game_view`; auto-inferred), camera locator, `savePath`/`filename`, `width`, `height`, `returnImage`, `maxDimension` |
| `sceneview_screenshot` | FullAuto | `filename` (under `Assets/Screenshots/`), `includeOverlays` (default `true`, falls back to offscreen clean), `returnImage`, `maxDimension` |

**DO NOT** (retired names and hallucinations):
- Legacy `camera_create`, `camera_list`, `camera_get_info`, `camera_get_properties`, `camera_set_properties`, `camera_set_culling_mask`, `camera_set_orthographic`, `camera_set_transform`, `camera_look_at`, and `camera_align_view_to_object` are retired -> use `camera` with `action`.
- Legacy `camera_screenshot`, `camera_sceneview_screenshot`, and `scene_screenshot` are retired -> use `visual_capture` with `action`.
- `camera_set_fov` -> use `camera` (`action:"configure"`, `fieldOfView`).
- `camera_move` / `camera_rotate` -> use `camera` (`action:"sceneview_control"`) for Scene View or `gameobject` (`action:"set_transform"`) for Game Cameras.

## Common Errors

| Error | Fix |
|-------|-----|
| `TARGET_NOT_FOUND` | List Game Cameras with `camera` (`action:"list"`) and pass `entityId` or `path`. |
| `MISSING_PARAM` | Supply `action`, target locator on `configure`/`delete`, or `bookmarkName` on `bookmark` `set`/`goto`/`delete`. |
| `SEMANTIC_INVALID` | Pass a valid `clearFlags` (`Skybox`/`SolidColor`/`Depth`/`Nothing`), defined `layerNames`, valid `drawMode`, or open a Scene View window. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) -> [error codes](../../references/protocol-error-codes.md).
