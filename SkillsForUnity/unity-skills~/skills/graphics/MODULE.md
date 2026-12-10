# Unity Graphics & URP Skills

Project-wide `GraphicsSettings`, `QualitySettings`, SRP pipeline asset assignment, and URP asset / renderer / renderer-feature management via the unified `graphics` skill. Fetch full action schemas with `GET /skills/schema?names=graphics&wire=v2` (or narrow with `&action=urp_asset`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Reading or updating `GraphicsSettings` (Always Included Shaders, shader stripping modes) and `QualitySettings`
- Listing, assigning, or clearing default and per-quality `RenderPipelineAsset` bindings (Built-in, URP, or HDRP)
- Inspecting or modifying URP asset settings (HDR, MSAA, renderScale, shadows, camera depth/opaque textures)
- Listing URP `UniversalRendererData` assets and adding, ensuring, toggling, or removing built-in `ScriptableRendererFeature`s

## Rules
- **Pipeline availability**: `get_settings`, `get_quality`, `list_srp_assets`, `set_settings`, `quality`, and `srp_asset` work in Built-in, URP, and HDRP with no SRP package required. URP actions (`get_urp_asset`, `list_urp_features`, `urp_asset`, `urp_renderer`, `urp_feature`, `urp_feature_remove`) require `com.unity.render-pipelines.universal`; when URP is absent they return `{ error: "Universal Render Pipeline package ... is not installed." }` (a diagnostic payload, not a permission denial).
- **Check URP creatable features first**: Call `graphics(action="get_urp_asset")` before `urp_feature(operation="add"|"ensure")`, and use only names from `creatableRendererFeatures`. Unity 2022.3 (URP 14) exposes a smaller built-in set than Unity 6 (URP 17) — do not assume `RenderObjects`, `FullScreenPassRendererFeature`, or `ScreenSpaceReflectionRendererFeature` exist, and do not try to instantiate arbitrary custom features here.
- **Resolve existing features before toggling/removing**: Call `graphics(action="list_urp_features")` before `set_active` or `urp_feature_remove` to get exact `featureName` and `featureIndex`.
- **Atomic URP validation**: Invalid URP parameters (for example `msaaSampleCount` outside `1|2|4|8`) are rejected before any field is written.
- **Related modules**: URP decals belong to [decal](../decal/MODULE.md), SRP Volumes & Post-Processing to [volume](../volume/MODULE.md), and Shader Graph to [shadergraph](../shadergraph/MODULE.md).
- **Operating mode**: `get_settings`, `get_quality`, `list_srp_assets`, `get_urp_asset`, `urp_renderer`, and `list_urp_features` are read-only (`SemiAuto`). `set_settings`, `quality`, `srp_asset`, `urp_asset`, and `urp_feature` are `FullAuto` with workflow rollback. `urp_feature_remove` deletes the renderer feature and requires its own delete permission.

## Pitfalls
- Omitting write parameters on `quality`, `srp_asset`, or `urp_asset` performs a non-mutating read of current settings; passing write parameters updates and persists the asset.
- On `urp_feature`, `rendererDataPath` takes precedence over `rendererIndex` (default `-1` = default renderer) and must point to a `UniversalRendererData` asset referenced by the resolved URP asset.
- Passing `clear: true` on `srp_asset` clears the default or quality-level `RenderPipelineAsset` (falling back to Built-in or default pipeline).

### graphics

Unified GraphicsSettings, QualitySettings, SRP pipeline, and URP asset/renderer/feature skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Purpose |
|---|---|---|
| `get_settings` | SemiAuto (RO) | Read GraphicsSettings by `section`: `overview` (default), `always_included_shaders`, or `shader_stripping` |
| `get_quality` | SemiAuto (RO) | Read quality levels and their render pipelines. |
| `list_srp_assets` | SemiAuto (RO) | List default, current and per-quality SRP assets. |
| `get_urp_asset` | SemiAuto (RO) | Read URP asset settings, renderers and creatable features (`assetPath?`). |
| `list_urp_features` | SemiAuto (RO) | List features on a URP renderer (`assetPath?`, `rendererIndex?`, `rendererDataPath?`). |
| `set_settings` | FullAuto | Add/remove Always Included Shaders (`addShader`, `removeShader`) and/or set shader stripping (`lightmapMode`, `fogMode`, `instancingMode` or `*Value`) |
| `quality` | FullAuto | List quality levels and per-level pipelines (omit args) or switch active quality level (`level` or `levelName`) |
| `srp_asset` | FullAuto | List default/current/per-quality SRP assets (`scope="list"`), or assign/clear default (`scope="default"`) or per-quality (`scope="quality"`, `level\|levelName`) `assetPath`/`clear` |
| `urp_asset` | FullAuto | Read active/specified URP asset info + `creatableRendererFeatures` (omit writes) or update `supportsHDR`, `msaaSampleCount` (`1\|2\|4\|8`), `renderScale`, `shadowDistance`, light shadows, depth/opaque texture (`assetPath?`) |
| `urp_renderer` | SemiAuto (RO) | List `UniversalRendererData` assets on the active or specified URP asset (`assetPath?`) |
| `urp_feature` | FullAuto | Manage built-in `ScriptableRendererFeature`s via `operation`: `list` (default), `add`, `ensure`, or `set_active` (`assetPath?`, `rendererIndex?`, `rendererDataPath?`, `featureType?`, `featureName?`, `featureIndex?`, `active?`) |
| `urp_feature_remove` | FullAuto (NeverInSemi) | Remove a renderer feature by index, name, or type (`assetPath?`, `rendererIndex?`, `rendererDataPath?`, `featureIndex?`, `featureName?`, `featureType?`) |

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing quality level, SRP/URP asset, renderer data asset, shader, or renderer feature. Inspect with `get_quality`, `list_srp_assets`, `urp_renderer`, or `list_urp_features`. |
| `MISSING_PARAM` | Missing `action` or required feature/asset argument. Query `GET /skills/schema?names=graphics&action=<act>&wire=v2`. |
| `SEMANTIC_INVALID` | Invalid `msaaSampleCount` (`1|2|4|8`), unknown stripping mode, renderer not owned by URP asset, or unsupported built-in `featureType`. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
