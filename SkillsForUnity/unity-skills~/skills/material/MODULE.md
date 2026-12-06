# Unity Material Skills

Create, inspect, search, patch, assign, duplicate and delete materials via the unified `material` skill. Fetch full action schemas with `GET /skills/schema?names=material&wire=v2` (or narrow to one action with `&action=patch`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating persistent `.mat` assets (auto-detects URP, HDRP or Built-in default shader)
- Modifying surface appearance in one call: shader, colour, emission, floats, ints, vectors, textures, tiling, offset, keywords, renderQueue, GI flags
- Assigning materials to renderers, duplicating or deleting material assets, or searching materials by name/shader/folder

## Rules
- **Batch via `items`**: All write actions (`create`, `patch`, `assign`, `duplicate`, `delete`) accept an `items` JSON array when acting on 2 or more targets. `patch` and `assign` batches are atomic (`rolledBack: true`, `results[i].reverted: true` on any failed item).
- **Shared asset writes**: Targeting a GameObject (`name`, `entityId`, `instanceId` or hierarchy `path`) resolves `renderer.sharedMaterial` and mutates that `.mat` asset on disk, affecting every renderer sharing it. Fresh primitives share built-in `Default-Material`; create a dedicated `.mat` asset with `savePath` and target it by asset `path` (`Assets/.../*.mat`).
- **Typical workflow ("make Cube red")**: `material(action="create", name="RedMat", savePath="Assets/Materials")` -> `material(action="patch", path="Assets/Materials/RedMat.mat", baseColor={"r":1,"g":0,"b":0})` -> `material(action="assign", name="Cube", materialPath="Assets/Materials/RedMat.mat")`.
- **Path rules**: In `get_info` and `patch`, `path` accepts either a material asset path (`Assets/...` or `*.mat`) or a scene GameObject hierarchy path. In `assign`, `path` is a scene GameObject path and the material goes in `materialPath`. In `delete`, pass the `.mat` asset path in `path` (or `materialPath`).
- **Pipeline auto-adaptation**: Colour components are `0..1` (not `0..255`); HDR glow uses `intensity > 1`. `baseColor` and unnamed `color` automatically target `_BaseColor` on URP/HDRP shaders and `_Color` on Built-in shaders; `textures`, `tiling` and `offset` automatically adapt `_BaseMap`/`_BaseColorMap`/`_MainTex`. Always trust the returned `propertyUsed`.
- **Persist with `savePath`**: Omitting `savePath` on `create` creates an in-memory material lost on editor restart. Read-only packages (`Packages/<registry-pkg>/...`) are rejected before any material is allocated.
- **Operating mode**: `get_info` and `find` are read-only (`SemiAuto`). `create`, `patch`, `assign`, `duplicate` are `FullAuto`. `delete` carries `Operation.Delete` / `high` risk (`NeverInSemi`).

| Pipeline | Default shader | Colour property | Main texture property |
|----------|----------------|-----------------|-----------------------|
| Built-in | Standard | `_Color` | `_MainTex` |
| URP | Universal Render Pipeline/Lit | `_BaseColor` | `_BaseMap` |
| HDRP | HDRP/Lit | `_BaseColor` | `_BaseColorMap` |

## Pitfalls
- URP Lit exposes both `_BaseColor` and a legacy `_Color`; only `_BaseColor` is authoritative. Use `baseColor` or omit `propertyName` so `patch` writes `_BaseColor` directly.
- When changing `shader` and shader properties in the same `patch` call, `shader` is applied first so all properties are validated against the new shader.
- Shader property names vary per shader (e.g. `_Glossiness` on Standard vs `_Smoothness` on URP Lit); inspect them first with `material(action="get_info")`.
- `materialPath` returned by `get_info` / `patch` is empty when no single loadable path resolves back to that exact material (built-in materials or non-first embedded materials in a model file).

### material

Unified material management skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Batch `items` | Purpose |
|---|---|---|---|
| `create` | FullAuto | Yes | Create material asset (`name`, `shaderName?`, `savePath?`) |
| `get_info` | SemiAuto (RO) | No | Read properties, renderQueue, giFlags and keywords (`name\|entityId\|instanceId\|path`, `includeProperties?`, `includeKeywords?`) |
| `find` | SemiAuto (RO) | No | Search `.mat` assets (`query?`, `shaderName?`, `folder?`, `limit?`) |
| `patch` | FullAuto | Yes (atomic) | Patch `shader`, `color`/`baseColor`, `emission`, `floats`, `ints`, `vectors`, `textures`, `tiling`, `offset`, `keywords`, `renderQueue`, `giFlags` |
| `assign` | FullAuto | Yes (atomic) | Assign `materialPath` to a Renderer (`name\|entityId\|instanceId\|path`, `materialPath`) |
| `duplicate` | FullAuto | Yes | Copy an existing material (`sourcePath`, `newName`, `savePath?`) |
| `delete` | NeverInSemi | Yes | Delete a `.mat` asset to trash with workflow rollback (`path\|materialPath`) |

#### Patch field formats (`action="patch"`)
- `color`: `{"r":1,"g":0,"b":0,"a":1,"intensity":1,"propertyName":"_Color"}`, `[r,g,b,a?]`, `"#RRGGBB"`, or `{"_Prop": color}`. `baseColor` accepts a single colour without `propertyName`; omitted colour channels default to 1.
- `emission`: `{"r":1,"g":0.5,"b":0,"intensity":2,"enableEmission":true}`, `[r,g,b]`, `"#RRGGBB"`, or `false` to disable. Omitted channels default to 1 for a single call, 0 per batch item.
- `floats` / `ints`: `{"_Metallic": 0.8}` / `{"_SrcBlend": 5}`
- `vectors`: `{"_Prop": [x,y,z,w]}` or `{"_Prop": {"x":1,"y":0,"z":0,"w":0}}`
- `textures`: `"Assets/Tex.png"` (main texture) or `{"_BaseMap": "Assets/Tex.png", "_BumpMap": null}`
- `tiling` / `offset`: `[2, 2]`, `{"x":2,"y":2,"propertyName":"_BaseMap"}`, or `{"_BaseMap": [2, 2]}`
- `keywords`: `{"_EMISSION": true, "_NORMALMAP": false}` or `["_EMISSION", "!_NORMALMAP"]`
- `renderQueue`: integer (`-1` shader default, `2000` Geometry, `2450` AlphaTest, `3000` Transparent)
- `giFlags`: `None` | `RealtimeEmissive` | `BakedEmissive` | `EmissiveIsBlack` | `AnyEmissive`

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing material asset, renderer, shader, texture or property. Inspect with `material` (`action="find"` or `action="get_info"`). |
| `MISSING_PARAM` | Missing `action` or action-required fields (`name`, `materialPath`, `sourcePath`, `newName`). Query `GET /skills/schema?names=material&action=<act>&wire=v2`. |
| `SEMANTIC_INVALID` | Invalid `giFlags`, read-only package `savePath`, empty `patch`, or explicit non-colour `propertyName`. Fix per `validValues` / error message. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
