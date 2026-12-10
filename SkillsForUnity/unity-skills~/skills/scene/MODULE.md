# Unity Scene Skill

Manage Unity scenes (create, load, unload, save, activate, inspect, hierarchy, list loaded, dependency analysis, diff, and markdown export) through the unified `scene` skill. Per-action parameters come from `GET /skills/schema?names=scene&wire=v2` (or `&action=<act>` for a single action). Execution, dryRun, and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating, opening, saving, or unloading scenes (single or additive multi-scene editing)
- Inspecting active scene metadata, JSON hierarchy tree, or loaded scene list
- Capturing and comparing lightweight scene snapshots (`diff`)
- Running object/script dependency analysis (`dependencies`) or exporting a markdown scene report (`report`)

## Rules
- `save` overwrites the active scene's file when `scenePath` is omitted; a different `scenePath` re-associates the active scene (Save As, not a copy). Untitled scenes require `scenePath`.
- `save` undo restores the on-disk `.unity` file when closed; while open, undo marks the scene dirty until saved again.
- `save` and `unload` fail with `SEMANTIC_INVALID` during Play Mode (suggested retry: `editor:stop`). Exit Play Mode first.
- `create`, `load`, and `save` carry `RiskLevel="high"` (NeverInSemi); read actions (`get_info`, `get_hierarchy`, `list`, `diff`) are `ReadOnly` / `SemiAuto`.
- `dependencies` is read-only; supply `scriptName` to run N-hop script dependency closure instead of scene object dependency analysis. Use `export_dependencies` with `savePath` to write a markdown asset. All surface profiles support the export and apply the operating mode’s write permission.
- `DontDestroyOnLoad` objects appear in Play Mode as a pseudo-scene in `list` and `get_hierarchy`, but cannot be unloaded or activated.
- `get_hierarchy` always reports the real `childCount`: `children: null` with `childCount > 0` means clipped by `maxDepth`, not empty.

### scene

Unified scene management skill dispatched by required `action` (`create`, `load`, `unload`, `save`, `set_active`, `get_info`, `get_hierarchy`, `list`, `dependencies`, `diff`, `report`). Query `GET /skills/schema?names=scene&action=<act>&wire=v2` for exact per-action parameters.

## Actions Overview

| Action | Mode | Key Parameters & Notes |
|--------|------|------------------------|
| `create` | NeverInSemi | `scenePath` (req); creates empty scene, saves, refreshes, snapshots asset |
| `load` | NeverInSemi | `scenePath` (req), `additive` (default `false` = Single) |
| `unload` | FullAuto | `sceneName` (req, bare name without `.unity`); saves dirty scene before closing |
| `save` | NeverInSemi | `scenePath` (optional Save As path); refused in Play Mode |
| `set_active` | FullAuto | `sceneName` (req, bare name of a loaded scene) |
| `get_info` | SemiAuto (RO) | Returns `sceneName`, `scenePath`, `isDirty`, `rootObjectCount`, `rootObjects` |
| `get_hierarchy` | SemiAuto (RO) | `maxDepth` (default 3); returns JSON tree incl. inactive & DontDestroyOnLoad |
| `list` | SemiAuto (RO) | Returns all loaded scenes (`isLoaded`, `isDirty`, `isActive`, `isPseudoScene`) |
| `dependencies` | SemiAuto (RO) | `targetPath`, or `scriptName` + `maxHops`/`includeDetails` |
| `export_dependencies` | FullAuto | `savePath` (required), optional `targetPath`; writes a markdown dependency report |
| `diff` | SemiAuto (RO) | Omit `snapshotJson` to capture snapshot; pass `snapshotJson` to diff |
| `report` | FullAuto | `savePath` (default `Assets/Docs/SceneReport.md`), `maxDepth` (default 10), `maxObjects` (default 500) |

**DO NOT** (retired names and hallucinations):
- Legacy `scene_create`, `scene_load`, `scene_save`, `scene_unload`, `scene_set_active`, `scene_get_info`, `scene_get_hierarchy`, `scene_get_loaded`, `scene_diff`, `scene_export_report`, `scene_dependency_analyze`, `script_dependency_graph` are retired -> use `scene` with `action`.
- `scene_find_objects` -> use `scene_query` (`action:"find"`) in [perception](../perception/MODULE.md) or `gameobject` (`action:"find"`).
- `scene_screenshot` -> use `visual_capture` (`action:"screenshot"`) in [camera](../camera/MODULE.md).
- `scene_delete` / `scene_rename` do not exist -> use `asset` (`action:"delete"` / `action:"move"`).

## Common Errors

| Error | Fix |
|-------|-----|
| `TARGET_NOT_FOUND` | Scene not found or not loaded; check loaded scenes via `scene` (`action:"list"`) or find assets via `asset` (`action:"find"`). |
| `MISSING_PARAM` | Supply `action`, `scenePath` (on `create`/`load` or untitled `save`), or `sceneName` (on `unload`/`set_active`). |
| `SEMANTIC_INVALID` | Exit Play Mode via `editor` (`action:"stop"`) before `save` or `unload`, or supply a valid `action`. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) -> [error codes](../../references/protocol-error-codes.md).
