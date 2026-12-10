# Unity Importer & Audio Skills

Inspect and configure Texture, Sprite, Model, and Audio importers (`asset_import`), force reimports, and manage scene AudioSources, AudioClips, AudioMixers, and Editor audio previews (`audio`). Fetch full schemas with `GET /skills/schema?names=asset_import,audio&wire=v2` (or narrow with `&action=<act>`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Reading or batch-updating Texture, Sprite, Model, or Audio import settings
- Applying per-platform texture overrides, sprite slicing/PPU/pivot settings, model rig setup, or animation clip splits
- Inspecting mesh topology, embedded model materials, or forcing asset reimports
- Managing scene `AudioSource` components, searching/inspecting `AudioClip` assets, creating/configuring `AudioMixer` assets, or previewing clips in the Editor

## Rules
- **Batch via `items`**: Use `items` (JSON array string) when configuring 2 or more assets in `asset_import` (`set_settings`, `platform_settings`, `sprite_settings`, `reimport`) or `audio` (`source`, `import_settings`).
- **Auto-detection**: `asset_import(action="get_settings")` and `asset_import(action="set_settings")` auto-detect `TextureImporter`, `ModelImporter`, or `AudioImporter` from `assetPath`.
- **Automatic reimport**: All importer setters save and reimport automatically; call `asset_import(action="reimport")` only for external changes made outside these setters.
- **Inspector aliases accepted**:
  - `textureType`: `Default`, `NormalMap`, `GUI` (alias `EditorGUI`), `Cookie`, `Lightmap`, `Cursor`, `Sprite`, `SingleChannel`, `Shadowmask`, `DirectionalLightmap`. Interior spaces are stripped (e.g. `"Normal Map"`, `"Single Channel"`, `"Editor GUI"`). Deprecated types (`Image`, `Bump`, `Cubemap`, `Reflection`, `Advanced`, `HDRI`) are rejected.
  - `compression`: `Uncompressed` (`None`), `Compressed` (`Normal`, `NormalQuality`), `CompressedHQ` (`HighQuality`), `CompressedLQ` (`LowQuality`). Per-platform `compressionQuality` is a separate `0..100` integer.
  - `spriteMode`: `Single`, `Multiple`, `Polygon` force `textureType` to `Sprite`; `None` leaves `textureType` unchanged.
  - `animationType`: `None`, `Legacy`, `Generic`, `Human` (alias `Humanoid`).
- **Operating mode**: Read-only actions (`get_settings`, `get_platform_settings`, `get_animation_clips`, `get_skeleton`, `mesh_info`, `material_mapping`, `find_sources`, `get_source_info`, `clip_info`) are `SemiAuto`. Mutating/execute actions are `FullAuto` and do not delete assets or trigger domain reload.

## Pitfalls
- **Platform texture `format` varies by Unity version**: Unity 6000.x rejects legacy `PVRTC_*` / `ATC_*` names and uses renamed spellings (`ASTC_6x6`, not `ASTC_RGB_6x6`). Read `validValues` from a rejection instead of hard-coding a version table.
- **`platform_settings` auto-override**: Passing any write field (`maxSize`, `format`, `compressionQuality`) enables `overridden: true` unless you explicitly pass `overridden: false`. Use `get_platform_settings` to read the current platform override.
- **Audio presets**: BGM -> `loadType="Streaming"`, `compressionFormat="Vorbis"`, medium `quality` (`0.5..0.7`); short SFX -> `DecompressOnLoad`; large SFX banks -> `CompressedInMemory` (and `forceToMono=true` when 3D spatialized).
- **AudioSource locator priority**: `entityId` > `instanceId` > `path` > `name`. Use `audio(action="find_sources")` to list scene `AudioSource` components.
- **Importing external files**: Copying files from disk into `Assets/` belongs to `asset(action="import")` in [asset](../asset/MODULE.md).

### asset_import

Unified Texture, Sprite, Model, and Audio importer skill (`action` selects the operation).

## Actions Overview (`asset_import`)

| Action | Mode | Batch `items` | Purpose |
|---|---|---|---|
| `get_settings` | SemiAuto (RO) | No | Read importer settings for any Texture, Model, or Audio asset (`assetPath`) |
| `set_settings` | FullAuto | Yes | Update Texture, Model, or Audio importer fields (`assetPath`, category fields) |
| `get_platform_settings` | SemiAuto (RO) | No | Read Texture platform settings (`assetPath`, `platform`). |
| `get_animation_clips` | SemiAuto (RO) | No | Read imported animation clips and definitions (`assetPath`). |
| `get_skeleton` | SemiAuto (RO) | No | Read model rig and avatar settings (`assetPath`). |
| `platform_settings` | FullAuto | Yes | Read (omit write params) or override Texture platform settings (`assetPath`, `platform`, `maxSize?`, `format?`, `compressionQuality?`, `overridden?`) |
| `sprite_settings` | FullAuto | Yes | Configure Sprite importer fields (`assetPath`, `spriteMode?`, `pixelsPerUnit?`, `packingTag?`, `pivotX?`, `pivotY?`) |
| `mesh_info` | SemiAuto (RO) | No | Inspect Mesh vertices, triangles, submeshes, bounds, and blend shapes (`assetPath` or `name\|entityId\|instanceId\|path`) |
| `material_mapping` | SemiAuto (RO) | No | Inspect embedded materials and meshes of a 3D model (`assetPath`) |
| `animation_clips` | FullAuto | No | Read model animation clips (omit `clips`) or split clips (`clips`: JSON array of `{name, takeName?, firstFrame, lastFrame, loop}`) |
| `skeleton` | FullAuto | No | Read rig/avatar info (omit writes) or set `animationType`, `avatarSetup`, `optimizeGameObjects` (`assetPath`) |
| `reimport` | FullAuto | Yes | Force reimport by `assetPath`, `items` batch, or `searchFilter` + `folder` + `limit` |

Key `set_settings` fields:
- **Texture**: `textureType`, `maxSize` (32..8192), `filterMode` (`Point|Bilinear|Trilinear`), `compression`, `mipmapEnabled`, `sRGB`, `readable`, `alphaIsTransparency`, `pixelsPerUnit`, `wrapMode` (`Repeat|Clamp|Mirror|MirrorOnce`), `npotScale`.
- **Model**: `globalScale`, `useFileScale`, `meshCompression` (`Off|Low|Medium|High`), `isReadable`, `generateSecondaryUV`, `generateColliders`, `importBlendShapes`, `importCameras`, `importLights`, `animationType`, `importAnimation`, `materialImportMode`.
- **Audio**: `forceToMono`, `loadInBackground`, `ambisonic`, `loadType` (`DecompressOnLoad|CompressedInMemory|Streaming`), `compressionFormat` (`PCM|Vorbis|ADPCM`), `quality` (`0.0..1.0`), `sampleRateSetting`. Divide the integer percentage from legacy `audio_set_import_settings` by 100. Its `quality:1` becomes `quality:0.01`. Legacy `audio_set_settings` already used normalized values.

### audio

Unified AudioSource, AudioClip, AudioMixer, preview, and audio importer skill (`action` selects the operation).

## Actions Overview (`audio`)

| Action | Mode | Batch `items` | Purpose |
|---|---|---|---|
| `source` | FullAuto | Yes | Scene `AudioSource` ops (`operation`: `find\|get\|add\|set`, target locators, `clipPath?`, `volume?`, `pitch?`, `loop?`, `playOnAwake?`, `mute?`, `spatialBlend?`, `minDistance?`, `maxDistance?`, `priority?`) |
| `find_sources` | SemiAuto (RO) | No | List scene `AudioSource` components (`limit?`). |
| `get_source_info` | SemiAuto (RO) | No | Read one GameObject’s `AudioSource` (`name\|entityId\|instanceId\|path`). |
| `clip_info` | SemiAuto (RO) | No | Inspect one `AudioClip` (`assetPath`) or search clips (`filter?`, `limit?`) |
| `mixer_create` | FullAuto | No | Create an `.mixer` `AudioMixer` asset (`mixerName?`, `folder?`) |
| `mixer_configure` | FullAuto | No | Inspect mixer groups/exposed params or set an exposed float (`assetPath`, `parameterName?`, `value?`, `groupFilter?`) |
| `play_preview` | FullAuto | No | Play (`assetPath`, `startSample?`, `loop?`) or stop (`stop=true`) Editor clip preview (no dryRun) |
| `import_settings` | FullAuto | Yes | Read (omit writes) or update `AudioImporter` settings (`assetPath`, audio fields) |

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing asset, importer, GameObject, or AudioSource. Verify via `asset(action="find")` or `audio(action="clip_info")`. |
| `MISSING_PARAM` | Missing `action`, `assetPath`, or `platform`. Check `GET /skills/schema?names=asset_import,audio&wire=v2`. |
| `SEMANTIC_INVALID` | Unsupported enum value, invalid platform name, or read-only `Packages/` asset. Inspect `validValues` in the error payload. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
