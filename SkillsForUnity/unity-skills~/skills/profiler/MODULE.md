# Unity Profiler Skills

Read runtime performance counters, record consecutive profiler frames, or inspect a local Frame Debugger capture. Get parameters from `GET /skills/schema?category=Profiler&wire=v2`. [REST usage](../../SKILL.md)

## When to use
- Checking frame rate, draw calls or batches at this moment
- Reading memory use by category: heap, textures, meshes, materials, audio, objects
- Finding the largest runtime memory consumers

## Rules
- Every skill is `SemiAuto` and read-only: it runs in every mode without a grant.
- `capture_window` and `inspect_frame` return jobs. Poll their `waitUrl` for results.

## Routing
- Scene-level performance hints → `scene_query:performance_hints`.
- Asset or scene optimisation → `project_optimize`.
- Memory overview from the debug side → `profiler:system_memory` (`debug` module).

## Skills

### profiler

#### profiler:capture_window
Record up to 240 consecutive local profiler frames (`frames`, default 60). The result includes per-counter samples and units, unavailable counters, plus CPU markers and GC allocation sources for the slowest frame and the frame closest to the window's average duration. Each list has up to 15 entries. Pass the exact main-thread `markerName` to get `markerSummary` across all readable frames. It reports `observedFrames`, `totalGcAllocBytes` and `maxGcAllocBytes`, including allocations from the marker’s children. Check `observedFrames` to distinguish an unobserved marker from one that allocated zero bytes. Select Editor or Play Mode in the Profiler target picker if it is connected to a remote player.

#### profiler:stats
FPS, frame time, rendering counters and memory in one call.
**Parameters:** None.

**Returns:** `{ success, fps, frameTime, renderTime, triangles, vertices, batches, setPassCalls, drawCalls, dynamicBatchedDrawCalls, staticBatchedDrawCalls, instancedBatchedDrawCalls, visibleSkinnedMeshes, visibleAnimators, memory: { totalAllocatedMB, totalReservedMB, unusedReservedMB, monoHeapMB, monoUsedMB } }`

#### profiler:memory_audit
Memory overview: total allocated, reserved, and the Mono heap.
**Parameters:** None.

**Returns:** `{ success, totalAllocatedMB, totalReservedMB, unusedReservedMB, monoHeapMB, monoUsedMB }`

#### profiler:runtime_memory
Top N objects by runtime memory use in the scene.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| limit | int | No | null | Defaults to 20 when omitted. Maximum number of objects to return |

**Returns:** `{ success, totalTrackedMB, showing, objects: [{ name, type, sizeKB }] }`

#### profiler:texture_memory
Memory use of all loaded textures.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| limit | int | No | null | Defaults to 50 when omitted. Maximum number of textures to return |

**Returns:** `{ success, totalCount, totalMB, topTextures: [{ name, type, sizeKB, width, height }] }`

#### profiler:mesh_memory
Memory use of all loaded meshes.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| limit | int | No | null | Defaults to 50 when omitted. Maximum number of meshes to return |

**Returns:** `{ success, totalCount, totalMB, topMeshes: [{ name, sizeKB, vertices, triangles }] }`

#### profiler:material_memory
Memory use of all loaded materials.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| limit | int | No | null | Defaults to 50 when omitted. Maximum number of materials to return |

**Returns:** `{ success, totalCount, totalMB, topMaterials: [{ name, shader, sizeKB }] }`

#### profiler:audio_memory
Memory use of all loaded AudioClips.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| limit | int | No | null | Defaults to 50 when omitted. Maximum number of clips to return |

**Returns:** `{ success, totalCount, totalMB, topClips: [{ name, sizeKB, length, channels, frequency }] }`

#### profiler:object_counts
Count all loaded objects, grouped by type.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| topN | int | No | 20 | Number of top types to return |

**Returns:** `{ success, totalObjects, topTypes: [{ type, count }] }`

#### profiler:rendering_stats
Rendering counters: batches, triangles, vertices, draw calls and shadow casters.
**Parameters:** None.

**Returns:** `{ success, frameTime, renderTime, triangles, vertices, batches, setPassCalls, drawCalls, dynamicBatchedDrawCalls, staticBatchedDrawCalls, instancedBatchedDrawCalls, shadowCasters }`

#### profiler:assetbundle_stats
Loaded AssetBundles.
**Parameters:** None.

**Returns:** `{ success, count, bundles: [{ name, isStreamedSceneAssetBundle }] }`

**DO NOT** (common hallucinations):
- `profiler_start`, `profiler_stop` and `profiler_record` do not exist: these skills are snapshots, not recording controls.
- `profiler_analyze` and `profiler_get_fps` do not exist: use `profiler:stats` for FPS, batches and draw calls, or `profiler:memory_audit` for heap sizes.

### render_debug

#### render_debug:inspect_frame
Capture one Game View frame on a graphics device with multithreaded rendering. The result groups draw calls by pass, shader and material when Unity exposes them. `batchBreaks` includes Unity's batching break reason and any available object paths. `renderPassCountSource` identifies native render-target events or observed draw-pass transitions. `detailsTruncated` indicates incomplete detail and `drawCallCountIsLowerBound` qualifies incomplete totals. Capture restores the debugger and any Play Mode pause it applied.
