# Unity GameObject Skill

Create, find, inspect, transform, reparent, toggle, tag, layer, rename, duplicate, reorder, and delete scene GameObjects through the single unified `gameobject` skill. Per-action parameters come from `GET /skills/schema?names=gameobject&wire=v2` (or `&action=<act>` for a single action). Execution, dryRun, and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Building or restructuring scene hierarchy
- Spawning, duplicating, reordering, or deleting scene objects
- Adjusting 3D transforms or UI `RectTransform` properties
- Querying scene objects by name/regex, tag, layer, or component

## Rules

- **Identifiers**: `entityId` (string, any Unity; the only id on 6000.4+, where `instanceId` reads `0`), `instanceId` (int, Unity < 6000.4), `path` (`"Parent/Child"`, case-insensitive, optional scene-name prefix), `name`. Give at least one; precedence `entityId > instanceId > path > name`. An id that names nothing returns `TARGET_NOT_FOUND` (it may be stale), never a fallback; a missed `path` falls back to `name`.
- **Name matching**: an exact name wins (top-most in Hierarchy when duplicates exist, inactive included; Prefab Mode only by id). A `name` containing `/` with no exact match is resolved as a hierarchy path before fuzzy matching; otherwise a unique whole-word or substring match is used. Ambiguous fuzzy matches return `TARGET_NOT_FOUND` with `candidates` (`path` + `entityId`). Non-exact resolutions are reported in `resolutionNotes`.
- **Spaces**: `create` `x/y/z` and `rotX/Y/Z` are local to the parent unless `space:"world"` (applied after parenting). `set_transform` `posX/Y/Z` and `rotX/Y/Z` are world, `localPosX/Y/Z` local (applied after world position, so local wins on shared axes); omitted axes keep their current value. `scaleX/Y/Z` is always `localScale`. The plan reports only the axes supplied in each item. RectTransform fields (`anchoredPos*`, `anchorMin*`, `anchorMax*`, `pivot*`, `sizeDelta*`, `width`, `height`) apply to UI objects only.
- **Read-back**: `create`, `set_transform`, `set_parent`, `rename`, `duplicate`, `set_active`, `set_layer`, `set_tag`, and `set_sibling_index` return read-back state (`position` world, `localPosition`, `rotation` world euler 0–360, `scale` local, `path`, `entityId`); no follow-up read is needed.
- **Atomic batches** (`items` JSON array of item objects): all 10 write actions support `items`. Execution is all-or-nothing: one failed item rolls back the entire call (`rolledBack:true`, earlier items `reverted:true`, `SEMANTIC_INVALID`). Unknown item keys are rejected by the router. On `create`, later items may parent to objects created earlier in the same call.
- **Prefab safety**: reparenting a prefab-sourced nested child outside its prefab instance is refused with `SEMANTIC_INVALID`; unpack the instance first via `prefab` (`action:"unpack"`). Added-object overrides and the prefab root itself may be reparented freely.

### gameobject

Unified scene GameObject skill dispatched by required `action` (`create`, `find`, `get_info`, `set_transform`, `set_parent`, `set_active`, `set_layer`, `set_tag`, `rename`, `duplicate`, `set_sibling_index`, `delete`). Shared locators: `entityId`, `instanceId`, `path`, `name`. All write actions accept an atomic `items` JSON array for batching. Query `GET /skills/schema?names=gameobject&action=<act>&wire=v2` for exact per-action fields.

## Actions Overview

| Action | Mode | Batch `items` | Key Parameters & Notes |
|--------|------|---------------|------------------------|
| `create` | FullAuto | Yes | `name` (req), `primitiveType` (`Cube`/`Sphere`/`Capsule`/`Cylinder`/`Plane`/`Quad`/`Empty`), `x/y/z`, `rotX/Y/Z`, `scaleX/Y/Z`, `space` (`local`/`world`), `parent*` |
| `find` | SemiAuto (RO) | No | `name`, `useRegex`, `tag` (active only), `layer`, `component`, `limit` (default 50; reports `totalMatched` + `truncated`) |
| `get_info` | SemiAuto (RO) | No | Returns transform, `tag`, `layer`, `isActive`, `parent`, `parentPath`, `childCount`, `children`, `components` |
| `set_transform` | FullAuto | Yes | `posX/Y/Z`, `localPosX/Y/Z`, `rotX/Y/Z`, `scaleX/Y/Z`, plus UI `RectTransform` fields (`anchoredPos*`, `anchorMin/Max*`, `pivot*`, `sizeDelta*`, `width`, `height`) |
| `set_parent` | FullAuto | Yes | Target via shared locator or `child*`; `parent*` locators (omit all `parent*` to unparent to scene root) |
| `set_active` | FullAuto | Yes | `active` (default `true`); returns `active` and `activeInHierarchy` |
| `set_layer` | FullAuto | Yes | `layer` (req, defined layer name), `recursive` (default `false`; returns `childrenUpdated` when true) |
| `set_tag` | FullAuto | Yes | `tag` (req, must already exist in Tag Manager) |
| `rename` | FullAuto | Yes | `newName` (req); returns `oldName`, `newName`, `path` |
| `duplicate` | FullAuto | Yes | Creates sibling `<name>_Copy`; returns `copyName`, `copyEntityId`, `copyPath`, `copyParentPath` |
| `set_sibling_index` | FullAuto | Yes | `index` (clamped to valid range; reports `previousIndex`, `index`, `clamped`) |
| `delete` | NeverInSemi | Yes | `Operation.Delete`; `items` takes names or locator objects (`{"name"\|"path"\|"entityId"\|"instanceId"}`) |

**DO NOT** (retired names and hallucinations):
- Legacy `gameobject_create`, `gameobject_find`, `gameobject_set_transform`, `*_batch`, etc. are retired → use `gameobject` with `action` (and `items` for batching).
- `gameobject_move` / `gameobject_rotate` / `gameobject_set_scale` → use `gameobject` (`action:"set_transform"`).
- `gameobject_add_component` → use `component` (`action:"add"`).
- `gameobject_get_transform` → use `gameobject` (`action:"get_info"`).

**Elsewhere**: components → `component`; materials → `material`; prefabs → `prefab` / `prefab_edit`; `scene_find_objects` also searches scene objects.

## Common Errors

| Error | Fix |
|-------|-----|
| `TARGET_NOT_FOUND` | Retry with a `candidates` entry's `path` or `entityId`, or locate via `gameobject` (`action:"find"`) / `scene_get_hierarchy`. |
| `MISSING_PARAM` | Supply required fields (`action`, `name` on create, `newName`, `layer`, `tag`, or target locator); run `?mode=dryRun` to inspect requirements. |
| `SEMANTIC_INVALID` | Pass a valid `action`, `primitiveType`, `space` (`local`/`world`), defined layer/tag, valid regex, or fix failed batch `results` items. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) → [error codes](../../references/protocol-error-codes.md).
