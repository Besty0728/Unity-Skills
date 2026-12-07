# Unity Scene Layout Skill

Selection-driven scene layout, distribution, ground alignment, grid snapping, transform randomization, prefab replacement, reference auto-binding, and component-based selection through the unified `scene_layout` skill. Per-action parameters come from `GET /skills/schema?names=scene_layout&wire=v2` (or `&action=<act>` for a single action). Execution, dryRun, and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Arranging selected GameObjects into Linear, Grid, Circle, or Arc formations
- Evenly distributing, snapping to grid, raycast-aligning to ground, or randomizing selected transforms
- Swapping selected scene objects for a prefab while preserving transforms and sibling order
- Auto-filling a `List<T>` or `T[]` component field from scene objects by tag or name substring

## Rules
- `auto_layout`, `distribute`, `snap_to_ground`, `grid_snap`, `randomize`, and `replace` operate on the current Hierarchy selection (`editor` `action:"selection"` or `scene_layout` `action:"select_by_component"`). They fail when selection is too small (`>= 1`, or `>= 3` for `distribute`).
- `replace` destroys the selected originals and instantiates replacement prefabs (`Operation.Delete`, `RiskLevel="high"`, NeverInSemi). All other transform actions are `FullAuto` with Undo + Workflow snapshots.
- `auto_layout` validates `layoutType` (`Linear`/`Grid`/`Circle`/`Arc`) and `axis` (`X`/`Y`/`Z`/`-X`/`-Y`/`-Z`) before writing anything.
- `auto_bind` rejects fields whose element type is neither `GameObject` nor a `Component` before writing.
- Scene queries (`sql`, `spatial`) live in `scene_query` ([perception](../perception/MODULE.md)); object creation lives in `gameobject` ([gameobject](../gameobject/MODULE.md)).

### scene_layout

Unified scene layout and selection-transform skill dispatched by required `action` (`auto_layout`, `distribute`, `snap_to_ground`, `grid_snap`, `randomize`, `replace`, `auto_bind`, `select_by_component`). Query `GET /skills/schema?names=scene_layout&action=<act>&wire=v2` for exact per-action parameters.

## Actions Overview

| Action | Mode | Key Parameters & Notes |
|--------|------|------------------------|
| `auto_layout` | FullAuto | `layoutType` (`Linear`/`Grid`/`Circle`/`Arc`), `axis`, `spacing` (2.0), `columns` (3), `arcAngle` (180), `lookAtCenter`; requires `>= 1` selected |
| `distribute` | FullAuto | `axis` (`X`/`Y`/`Z`/`-X`/`-Y`/`-Z`); evenly spaces selected objects between endpoints; requires `>= 3` selected |
| `snap_to_ground` | FullAuto | `maxDistance` (100), `alignRotation` (`false`); raycasts downward per selected object; requires `>= 1` selected |
| `grid_snap` | FullAuto | `gridSize` (1.0); rounds selected world positions to grid; requires `>= 1` selected |
| `randomize` | FullAuto | `posRange`, `rotRange`, `scaleMin`, `scaleMax`; requires `>= 1` selected |
| `replace` | NeverInSemi | `prefabPath` (req); replaces selected objects with prefab instances preserving transforms; requires `>= 1` selected |
| `auto_bind` | FullAuto | `targetName`/`name`/`targetEntityId`/`targetInstanceId`/`targetPath`, `componentName` (req), `fieldName` (req), `sourceTag`, `sourceName`, `appendMode` |
| `select_by_component` | FullAuto | `componentName` (or `componentType`); selects all active scene objects with that component |

**DO NOT** (retired names and hallucinations):
- Legacy `smart_scene_layout`, `smart_distribute`, `smart_align_to_ground`, `smart_snap_to_grid`, `smart_randomize_transform`, `smart_replace_objects`, `smart_reference_bind`, `smart_select_by_component` are retired -> use `scene_layout` with `action`.
- Legacy `smart_scene_query` and `smart_scene_query_spatial` -> use `scene_query` (`action:"sql"` / `action:"spatial"`) in [perception](../perception/MODULE.md).
- `smart_create`, `smart_build`, `smart_search`, `smart_move` do not exist.

## Common Errors

| Error | Fix |
|-------|-----|
| `MISSING_PARAM` | Supply `action`, `prefabPath` (on `replace`), or `componentName`/`fieldName` (on `auto_bind`). |
| `SEMANTIC_INVALID` | Select the required objects first (`>= 1`, or `>= 3` for `distribute`), pass a valid `layoutType`/`axis`, or verify `prefabPath`. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) -> [error codes](../../references/protocol-error-codes.md).
