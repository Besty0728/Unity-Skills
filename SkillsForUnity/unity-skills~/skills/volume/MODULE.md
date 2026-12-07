# Unity Volume & Post-Processing Skills

Manage SRP Volumes, `VolumeProfile` assets, `VolumeComponent` overrides, and modern URP/HDRP post-processing effects via the unified `volume` skill. Fetch full action schemas with `GET /skills/schema?names=volume&wire=v2` (or narrow with `&action=patch`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating `VolumeProfile` `.asset` files and global or local `Volume` GameObjects in URP or HDRP scenes
- Discovering supported `VolumeComponent` and post-processing effect types for the active SRP pipeline
- Adding, removing, inspecting, or overriding parameters on Volume components and post-processing effects (Bloom, DepthOfField, Tonemapping, Vignette, ColorAdjustments, and other SRP overrides)

## Rules
- **SRP Core dependency**: Requires `com.unity.render-pipelines.core` (URP or HDRP). When SRP Core is absent every action returns `{ error: "Scriptable Render Pipeline Core package ... is not installed." }` (a diagnostic payload, not a permission denial). Not for legacy PPv2 (`com.unity.postprocessing`).
- **Discover before assuming**: Call `volume(action="list")` (or `postProcessOnly=true` for post-processing effects) before assuming a component/effect type exists on the active pipeline. URP and HDRP parameter surfaces differ — never copy parameter names blindly across pipelines.
- **Inspect real parameter names**: After `add_component`, call `volume(action="get_info", profilePath=..., componentType=...)` to read exact parameter names before calling `set_override`.
- **Preset patching vs generic overrides**:
  - Use `patch` with `effectType` (`Bloom`, `DepthOfField`, `Tonemapping`, `Vignette`, `ColorAdjustments`) for typed post-processing presets (auto-adds the effect if missing and validates enum modes such as Tonemapping `mode`), or with scene Volume locators (`name`/`entityId`/`instanceId`/`path`) to update `profilePath`, `isGlobal`, `priority`, `blendDistance`, and `weight`.
  - Use `set_override` for arbitrary `VolumeComponent` parameters (single `parameterName`+`value`, or `items` JSON array batch of `{parameterName, value, overrideState}`; pass `autoAdd=true` to add the component if absent).
- **Operating mode**: `get_info` and `list` are read-only (`SemiAuto`). `create`, `create_profile`, `add_component`, `patch`, `set_override` are `FullAuto`. `remove_component` carries `Operation.Delete` / `medium` risk (`FullAuto` — removes a component from a profile).

## Pitfalls
- `componentType` and `effectType` are interchangeable aliases; passing `postProcessOnly=true` restricts resolution to post-processing VolumeComponent types.
- `get_info` inspects one component when `profilePath` + `componentType`/`effectType` are passed, lists all components on a profile when only `profilePath` is passed, or inspects a scene `Volume` GameObject when scene locators (`name`/`entityId`/`instanceId`/`path`) are passed.
- Local volumes (`isGlobal=false`) automatically receive a trigger `BoxCollider` if none exists on the GameObject.

### volume

Unified SRP Volume, VolumeProfile, VolumeComponent, and Post-Processing skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Batch `items` | Purpose |
|---|---|---|---|
| `create` | FullAuto | No | Create a global or local `Volume` GameObject (`name?`, `isGlobal?`, `profilePath?`, `x?`, `y?`, `z?`, `priority?`, `blendDistance?`, `weight?`) |
| `create_profile` | FullAuto | No | Create a new `VolumeProfile` `.asset` (`name`, `savePath?`) |
| `get_info` | SemiAuto (RO) | No | Inspect one component (`profilePath` + `componentType\|effectType`), a whole `VolumeProfile` (`profilePath`), or a scene `Volume` (`name\|entityId\|instanceId\|path`) |
| `add_component` | FullAuto | No | Add a `VolumeComponent` or post-process effect override to a profile (`profilePath`, `componentType\|effectType`, `overrides?`, `postProcessOnly?`) |
| `remove_component` | FullAuto (Delete) | No | Remove a component/effect override from a profile (`profilePath`, `componentType\|effectType`, `postProcessOnly?`) |
| `patch` | FullAuto | No | Configure a scene `Volume` (`name\|entityId\|instanceId\|path`, `profilePath?`, `isGlobal?`, `priority?`, `blendDistance?`, `weight?`) OR apply post-process presets on a `VolumeProfile` (`profilePath`, `effectType`, preset fields or `parameters` JSON) |
| `set_override` | FullAuto | Yes | Set one (`parameterName`, `value`, `overrideState?`) or batch (`items`) parameters on a profile component (`profilePath`, `componentType\|effectType`, `autoAdd?`) |
| `list` | SemiAuto (RO) | No | List supported `VolumeComponent`/post-process types (`includePostProcess?`, `postProcessOnly?`) or list scene `Volume`s (`sceneVolumes=true`, `limit?`) |

#### Post-process preset parameters (`action="patch"` with `profilePath` + `effectType`)
- `Bloom`: `intensity`, `threshold`, `scatter`, `tint`
- `DepthOfField`: `mode`, `focusDistance`, `gaussianStart`, `gaussianEnd`
- `Tonemapping`: `mode`
- `Vignette`: `intensity`, `smoothness`, `color`, `center`, `rounded`
- `ColorAdjustments`: `postExposure`, `contrast`, `colorFilter`, `hueShift`, `saturation`

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing `VolumeProfile`, scene `Volume`, component override, or parameter name. Verify via `volume(action="list")` and `volume(action="get_info")`. |
| `MISSING_PARAM` | Missing `action`, `profilePath`, `name`, or `parameterName`. Query `GET /skills/schema?names=volume&action=<act>&wire=v2`. |
| `SEMANTIC_INVALID` | Unsupported `componentType`/`effectType`, invalid enum `mode`, or missing `com.unity.render-pipelines.core`. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
