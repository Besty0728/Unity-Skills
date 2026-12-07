### project_optimize

Exact request schemas are available through `GET /skills/schema?names=project_optimize&wire=v2`. Each action is sent to `POST /skill/project_optimize` in the JSON body.

#### replace_material

Preview replacing materials on the queried objects' Renderers. Execute with `batch_job:execute(confirmToken)`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object |
| `materialPath` | string | Yes | - | Replacement material asset path (assigned as `sharedMaterial`) |
| `sampleLimit` | int | No | null | Max preview items. Defaults to `10` when omitted |

**Returns** (shared by every preview and fixer): `{success, status: "preview", confirmToken, kind, summary, riskLevel, rollbackAvailable, mayCreateJob, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetName, targetPath, entityId, action, before, after}], skipReasons: [{reason, count}], surfaceExclusion?}`. `totalMatched` is every object matching `queryJson` and `truncated` is `true` when `queryJson.limit` (500) left some out of the preview: `batch_job:execute` then changes only the previewed ones, and `summary` says how many were left out. Commit with `batch_job:execute(confirmToken)`. Same builder as `batch_job:preview_replace_material`.

#### set_render_layer

Preview setting the layer of the queried GameObjects. Execute with `batch_job:execute(confirmToken)`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object |
| `layer` | string | Yes | - | Target layer name (must already exist in Tags & Layers; not an index) |
| `recursive` | bool | No | false | Apply recursively to children |
| `sampleLimit` | int | No | null | Max preview items. Defaults to `10` when omitted |

**Returns** (shared by every preview and fixer): `{success, status: "preview", confirmToken, kind, summary, riskLevel, rollbackAvailable, mayCreateJob, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetName, targetPath, entityId, action, before, after}], skipReasons: [{reason, count}], surfaceExclusion?}`. `totalMatched` is every object matching `queryJson` and `truncated` is `true` when `queryJson.limit` (500) left some out of the preview: `batch_job:execute` then changes only the previewed ones, and `summary` says how many were left out. Commit with `batch_job:execute(confirmToken)`.

#### textures

Optimize texture settings (maxSize, compression). Returns the list of modified textures.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| maxTextureSize | int | No | 2048 | Max texture size |
| enableCrunch | bool | No | true | Enable crunch compression |
| compressionQuality | int | No | 50 | Compression quality 0-100 |
| filter | string | No | "" | Asset search filter |
| limit | int | No | null | Maximum textures to modify; 0 = no limit. Defaults to `0` when omitted |

**Returns:** `{ success, count, message, modified }`

#### meshes

Set mesh compression for 3D models.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| compressionLevel | string | No | "Medium" | Compression level: Off/Low/Medium/High |
| filter | string | No | "" | Asset filter |

**Returns:** `{ success, count, compression, modified }`

#### analyze_scene

Analyze the scene for performance bottlenecks (high-poly meshes, excessive materials).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| polyThreshold | int | No | 10000 | Triangle count threshold for high-poly warning |
| materialThreshold | int | No | 5 | Material slot count threshold for excessive materials warning |

**Returns:** `{ success, totalRenderers, totalTriangles, totalMaterialSlots, issueCount, issues }`

#### large_assets

Find assets exceeding a size threshold (in KB).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| thresholdKB | int | No | 1024 | Size threshold in KB |
| assetType | string | No | "" | Asset type filter (e.g. Texture2D, AudioClip) |
| limit | int | No | null | Maximum number of results. Defaults to `50` when omitted |

**Returns:** `{ success, threshold, count, assets }`

#### set_static_flags

Set static flags on a GameObject. `flags` is comma-separated, drawn from `ContributeGI`, `OccluderStatic`, `OccludeeStatic`, `BatchingStatic`, `ReflectionProbeStatic`, plus the deprecated `NavigationStatic` and `OffMeshLinkGeneration`; the `Everything` and `Nothing` aliases are described under Pitfalls.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| name | string | No | null | GameObject name |
| entityId | string | No | null | GameObject entity ID (preferred; the only id on Unity 6000.4+) |
| instanceId | int | No | 0 | GameObject instance ID |
| path | string | No | null | GameObject hierarchy path |
| flags | string | No | "Everything" | Comma-separated static flags, or the `Everything` / `Nothing` aliases |
| includeChildren | bool | No | false | Apply to all children recursively |

**Returns:** `{ success, gameObject, flags, affectedCount }`

#### static_flags

Get the static flags of a GameObject.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| name | string | No | null | GameObject name |
| entityId | string | No | null | GameObject entity ID (preferred; the only id on Unity 6000.4+) |
| instanceId | int | No | 0 | GameObject instance ID |
| path | string | No | null | GameObject hierarchy path |

**Returns:** `{ success, gameObject, flags, isStatic }`

#### project_optimize:audio

Batch-set audio compression. `compressionFormat`: PCM, Vorbis or ADPCM. `loadType`: DecompressOnLoad, CompressedInMemory or Streaming.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| compressionFormat | string | No | "Vorbis" | PCM, Vorbis or ADPCM |
| loadType | string | No | "CompressedInMemory" | DecompressOnLoad, CompressedInMemory or Streaming |
| quality | float | No | 0.5 | Compression quality 0.0-1.0 |
| filter | string | No | "" | Asset filter |

**Returns:** `{ success, count, compressionFormat, loadType, modified }`

#### duplicate_materials

Find materials with identical shader and properties.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| limit | int | No | null | Maximum number of duplicate groups to return. Defaults to `50` when omitted |

**Returns:** `{ success, duplicateGroups, groups }`

#### overdraw

Find transparent objects that may cause overdraw.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| limit | int | No | null | Maximum number of results. Defaults to `50` when omitted |

**Returns:** `{ success, transparentObjectCount, objects }`

#### lod

Add or configure an LOD Group. `lodDistances` is a comma-separated list of screen-relative heights, e.g. `0.6,0.3,0.1`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| name | string | No | null | GameObject name |
| entityId | string | No | null | GameObject entity ID (preferred; the only id on Unity 6000.4+) |
| instanceId | int | No | 0 | GameObject instance ID |
| path | string | No | null | GameObject hierarchy path |
| lodDistances | string | No | "0.6,0.3,0.1" | Comma-separated screen-relative transition heights |

**Returns:** `{ success, gameObject, lodLevels, distances }`

**DO NOT** (common hallucinations):
- `optimize_scene` and `optimization_run` do not exist: use the specific analysis skills, e.g. `project_optimize:analyze_scene`, `project_optimize:large_assets`, `project_optimize:duplicate_materials`.
- `optimize_compress`, `optimize_compress_textures`, `optimize_compress_meshes` and `optimize_compress_audio` do not exist: use `project_optimize:textures`, `project_optimize:meshes` or `project_optimize:audio`.
- `optimize_set_lod` and `optimize_setup_lod` do not exist: use `project_optimize:lod`.
