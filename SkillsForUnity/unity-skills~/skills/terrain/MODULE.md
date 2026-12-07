# Unity Terrain Skills

Create terrain and edit its heightmap, texture layers, trees and details.

- Create a Terrain before sculpting or painting. Target existing terrain by `name`, `entityId`, `instanceId`, or hierarchy `path`.
- Sculpt coordinates and heights are normalized 0-1 unless a parameter explicitly uses world coordinates or pixel indices. `get_height` samples world coordinates.
- `heightmap` uses `mode`: `get`, `set`, `set_batch`, or `add_hill`. For `set_batch`, `startX`/`startZ` are pixel indices and `heights` is a two-dimensional `[z][x]` array of 0-1 values.
- `trees_details` inspects or edits existing tree/detail prototypes. Clearing trees or detail instances uses `clear_vegetation` and requires delete permission. Terrain material edits belong to [material](../material/MODULE.md).

### terrain

Use `GET /skills/schema?names=terrain&wire=v2` for the exact action parameters and defaults; add `&action=<action>` to select one action. Execution, permissions, dryRun and verification: [SKILL.md](../../SKILL.md).

## Actions

| Action | Mode | Purpose |
|--------|------|---------|
| `create` | FullAuto | Create a new Terrain GameObject and its TerrainData asset. |
| `get_info` | SemiAuto (read-only) | Get Terrain dimensions, resolutions, layers, and tree/detail prototype counts (also samples height when worldX and worldZ are provided). |
| `get_height` | SemiAuto (read-only) | Sample Terrain height and world Y elevation at world coordinates (worldX, worldZ). |
| `heightmap` | FullAuto | Query or sculpt heightmap: mode='get' (worldX/worldZ), 'set' (normalizedX/Z + height 0-1), 'set_batch' (pixel startX/Z + 2D heights [z][x]), 'add_hill' (normalizedX/Z + radius + height + smoothness), or batch items JSON array. |
| `perlin` | FullAuto | Generate procedural terrain heights using multi-octave Perlin noise. |
| `smooth` | FullAuto | Smooth terrain heightmap in a circular region around normalized coordinates (normalizedX, normalizedZ). |
| `flatten` | FullAuto | Flatten terrain toward targetHeight in a circular region around normalized coordinates (normalizedX, normalizedZ). |
| `paint_texture` | FullAuto | Paint a terrain texture layer (by 0-based layerIndex) at normalized coordinates (normalizedX, normalizedZ). |
| `trees_details` | FullAuto | Inspect or edit Terrain trees and detail layers: mode='info' (default), 'add_tree', or 'set_detail'. |
| `clear_vegetation` | FullAuto (NeverInSemi) | Clear trees or detail instances with mode='clear_trees' or 'clear_details'; optional prototypeIndex limits detail clearing. |

Retired per-operation names are not REST endpoints. Use this skill with an `action`; a `SKILL_NOT_FOUND` response suggests the replacement.
