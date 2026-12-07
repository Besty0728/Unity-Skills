# Unity Decal Skills

Create, inspect, configure, and delete URP `DecalProjector` GameObjects and ensure the URP `DecalRendererFeature` is active via the unified `decal` skill. URP only (HDRP decal APIs are not covered here). Fetch full action schemas with `GET /skills/schema?names=decal&wire=v2` (or narrow with `&action=configure`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Ensuring the active URP renderer has a `DecalRendererFeature` enabled
- Creating or batch-creating URP `DecalProjector` GameObjects
- Inspecting or updating decal material, projection volume (`size`/`pivot`), fade ranges, UVs, `scaleMode`, or `renderingLayerMask`
- Listing or deleting scene decal projectors

## Rules
- **URP dependency**: Requires `com.unity.render-pipelines.universal`. When URP is absent every action returns `{ error: "Universal Render Pipeline package ... is not installed." }` (a diagnostic payload, not a permission denial).
- **Ensure renderer feature first**: Call `decal(action="configure", ensureRendererFeature=true)` before assuming decals will render in URP; it is idempotent and returns `alreadyExists: true` when already present. General URP renderer feature management belongs to `graphics(action="urp_feature")` in [graphics](../graphics/MODULE.md).
- **Atomic field validation**: `configure` updates only the fields you supply, and rejects the entire call before writing anything if any value is invalid (for example an undeclared numeric `scaleMode` such as `"99"`).
- **URP 14 vs URP 17 `renderingLayerMask`**: Handled transparently across both URP 14 (`m_DecalLayerMask` / `uint`) and URP 17 (`RenderingLayerMask` struct).
- **Batch via `items`**: `create`, `configure`, and `delete` accept an `items` JSON array string.
- **Operating mode**: `get_info` is read-only (`SemiAuto`). `create` and `configure` are `FullAuto`. `delete` carries `Operation.Delete` / `high` risk (`NeverInSemi`).

## Pitfalls
- **Locator rules**: `configure` (without `ensureRendererFeature=true`) and `delete` require at least one locator (`name`, `entityId`, `instanceId`, or `path`); an empty call is refused up front. Prefer `entityId` when known (required on Unity 6000.4+).
- **`get_info` single vs find-all**: Supply a locator to inspect one `DecalProjector`; omit all locators or pass `findAll=true` (with optional `limit`, default 50) to list all `DecalProjector`s in the scene.
- **`scaleMode` values**: Only declared `DecalScaleMode` enum names (`ScaleInvariant`, `InheritFromHierarchy`) are accepted; bare numbers are rejected.

### decal

Unified URP Decal Projector skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Batch `items` | Purpose |
|---|---|---|---|
| `create` | FullAuto | Yes | Create `DecalProjector` GameObject(s) (`name?`, `materialPath?`, `x?`, `y?`, `z?`) |
| `get_info` | SemiAuto (RO) | No | Inspect one projector (`name\|entityId\|instanceId\|path`) or list all in scene (`findAll=true` or omit locator, `limit?`) |
| `configure` | FullAuto | Yes | Update projector properties (`materialPath?`, `drawDistance?`, `fadeScale?`, `fadeFactor?`, `startAngleFade?`, `endAngleFade?`, `uvScale?`, `uvBias?`, `size?`, `pivot?`, `renderingLayerMask?`, `scaleMode?`) and/or ensure `DecalRendererFeature` (`ensureRendererFeature=true`, `assetPath?`, `rendererIndex?`, `rendererDataPath?`) |
| `delete` | NeverInSemi | Yes | Delete `DecalProjector` GameObject(s) with workflow rollback (`name\|entityId\|instanceId\|path`) |

#### Vector string formats (`action="configure"`)
- `uvScale`, `uvBias`: `"x,y"`
- `size`, `pivot`: `"x,y,z"`

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing GameObject, `DecalProjector` component, material asset, or URP renderer. Inspect via `decal(action="get_info", findAll=true)`. |
| `MISSING_PARAM` | Missing `action` or target locator on `configure`/`delete`. Query `GET /skills/schema?names=decal&action=<act>&wire=v2`. |
| `SEMANTIC_INVALID` | Undeclared `scaleMode`, malformed vector string, invalid `rendererDataPath`, or missing `com.unity.render-pipelines.universal`. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
