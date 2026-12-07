# Unity Light & Lighting Skills

Manage scene Light components through `light` (create, inspect, find, configure, toggle, delete with atomic `items` batching) and GI/environment lighting through `lighting` (light probe groups, reflection probes, lightmap baking, lightmap settings, ambient lighting). Per-action parameters come from `GET /skills/schema?names=light,lighting&wire=v2` (or `&action=<act>` for a single action). Execution, dryRun, and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating, tuning, toggling, inspecting, or deleting scene Light components (`light`)
- Batch-updating or batch-toggling multiple lights atomically via `items`
- Adding Light Probe Groups or Reflection Probes, baking lightmaps, or tuning RenderSettings ambient lighting (`lighting`)

## Rules
- Target a light by `entityId` (preferred; only id on Unity 6000.4+), `instanceId` (older Unity), `path`, or `name`. An id that names nothing returns an error, never a fallback.
- Color channels (`r`/`g`/`b`/`a`) are `0-1` floats (not `0-255`). On `light:configure`, omitted channels keep the light's current value.
- `shadows` accepts `None`, `Hard`, or `Soft` (case-insensitive) and is validated before writing; invalid values reject the whole call.
- `range` applies only to Point and Spot lights; `spotAngle` only to Spot lights. Other light types report them in `skipped` rather than failing.
- Atomic `items` batches on `light` (`create`, `configure`, `toggle`, `delete`) roll back the entire call if any item fails. On `toggle` batch items, `enabled` (`true`/`false`) is required per item (never guessed).
- Read actions (`light:get_info`, `light:find`, `lighting:lightmap_settings`) are `ReadOnly=true` / `SemiAuto`. Only `light:delete` is `Operation.Delete` (NeverInSemi).
- `lighting:lightmap_bake` defaults to `operation:"bake_async"` so it does not block Unity's main thread; pass `operation:"bake"` only when a synchronous blocking bake is explicitly desired.

### light

Unified Light component skill dispatched by required `action` (`create`, `get_info`, `find`, `configure`, `toggle`, `delete`). Shared locators: `name`, `entityId`, `instanceId`, `path`. Write actions (`create`, `configure`, `toggle`, `delete`) support atomic `items` batches. Query `GET /skills/schema?names=light&action=<act>&wire=v2` for exact parameters.

## Light Actions Overview

| Action | Mode | Batch `items` | Key Parameters & Notes |
|--------|------|---------------|------------------------|
| `create` | FullAuto | Yes | `name`, `lightType` (`Directional`/`Point`/`Spot`/`Area`/`Disc`), `x/y/z`, `r/g/b`, `intensity`, `range`, `spotAngle`, `shadows` |
| `get_info` | SemiAuto (RO) | No | Returns `lightType`, `color`, `intensity`, `range`, `spotAngle`, `shadows`, `enabled`, `cullingMask`, `bounceIntensity` |
| `find` | SemiAuto (RO) | No | Optional `lightType` filter, `limit` (default 50) |
| `configure` | FullAuto | Yes | `r/g/b/a`, `intensity`, `range`, `spotAngle`, `shadows`; echoes full state + `applied` / `skipped` |
| `toggle` | FullAuto | Yes | `enabled` (single default `true`; batch items require explicit `enabled`) |
| `delete` | NeverInSemi | Yes | `Operation.Delete`; deletes Light GameObject(s) with Undo + Workflow snapshot |

### lighting

Unified GI and environment lighting skill dispatched by required `action` (`probe_group`, `reflection_probe`, `lightmap_bake`, `clear_lightmaps`, `lightmap_settings`, `ambient`). Query `GET /skills/schema?names=lighting&action=<act>&wire=v2` for exact parameters.

## Lighting Actions Overview

| Action | Mode | Key Parameters & Notes |
|--------|------|------------------------|
| `probe_group` | FullAuto | Target locator + optional `gridX/Y/Z` (all `> 0` builds centered grid) and `spacingX/Y/Z` |
| `reflection_probe` | FullAuto | `probeName`, `x/y/z`, `sizeX/Y/Z`, `resolution` (default 256) |
| `lightmap_bake` | FullAuto | `operation`: `bake_async` (default), `bake` (blocking), `status`, `cancel` |
| `clear_lightmaps` | NeverInSemi | Clears baked lightmap data |
| `lightmap_settings` | SemiAuto (RO) | Returns `bakedGI`, `realtimeGI`, `lightmapSize`, `lightmapPadding`, `isRunning`, `lightmapCount`, `hasLightingSettings` |
| `ambient` | FullAuto | `mode` (`get` default or `set`), `ambientMode` (`Skybox`/`Trilight`/`Flat`), `ambientIntensity`, `r/g/b`, `equatorR/G/B`, `groundR/G/B` |

**DO NOT** (retired names and hallucinations):
- Legacy `light_create`, `light_set_properties`, `light_set_properties_batch`, `light_get_info`, `light_get_properties`, `light_find_all`, `light_set_enabled`, `light_set_enabled_batch` are retired -> use `light` with `action` (and `items` for batching).
- Legacy `light_add_probe_group`, `light_add_reflection_probe`, `light_get_lightmap_settings` are retired -> use `lighting` with `action`.
- `light_add`, `light_set_color`, `light_set_intensity`, `light_set_shadow` do not exist -> use `light` (`action:"create"` / `action:"configure"`).

## Common Errors

| Error | Fix |
|-------|-----|
| `TARGET_NOT_FOUND` | Locate lights via `light` (`action:"find"`) and pass `entityId` or `path`. |
| `MISSING_PARAM` | Supply `action`, target locator on single calls, or explicit `enabled` on `light:toggle` batch items. |
| `SEMANTIC_INVALID` | Pass a valid `lightType`, `shadows` (`None`/`Hard`/`Soft`), `operation`, or `ambientMode`. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) -> [error codes](../../references/protocol-error-codes.md).
