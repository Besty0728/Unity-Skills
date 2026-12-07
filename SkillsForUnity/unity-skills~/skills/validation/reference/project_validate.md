### project_validate

Exact request schemas are available through `GET /skills/schema?names=project_validate&wire=v2`. Each action is sent to `POST /skill/project_validate` in the JSON body.

#### cleanup_temp

Preview deleting temporary helper objects matched by temp-name patterns. Execute with `batch_job:execute(confirmToken)`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object |
| `patternsCsv` | string | No | null | Comma- or semicolon-separated, case-insensitive name substrings; default `temp`, `tmp`, `preview`, `_copy`, `(clone)` |
| `sampleLimit` | int | No | null | Max preview items. Defaults to `10` when omitted |

**Returns** (shared by every preview and fixer): `{success, status: "preview", confirmToken, kind, summary, riskLevel, rollbackAvailable, mayCreateJob, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetName, targetPath, entityId, action, before, after}], skipReasons: [{reason, count}], surfaceExclusion?}`. `totalMatched` is every object matching `queryJson` and `truncated` is `true` when `queryJson.limit` (500) left some out of the preview: `batch_job:execute` then changes only the previewed ones, and `summary` says how many were left out. Commit with `batch_job:execute(confirmToken)`. Executing it deletes the matched objects: review `sampleChanges` first.

#### preview_fix_missing_scripts

Preview removing missing-script components from the queried objects. Execute with `batch_job:execute(confirmToken)`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object |
| `sampleLimit` | int | No | null | Max preview items. Defaults to `10` when omitted |

**Returns** (shared by every preview and fixer): `{success, status: "preview", confirmToken, kind, summary, riskLevel, rollbackAvailable, mayCreateJob, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetName, targetPath, entityId, action, before, after}], skipReasons: [{reason, count}], surfaceExclusion?}`. `totalMatched` is every object matching `queryJson` and `truncated` is `true` when `queryJson.limit` (500) left some out of the preview: `batch_job:execute` then changes only the previewed ones, and `summary` says how many were left out. Commit with `batch_job:execute(confirmToken)`.

#### standardize_naming

Preview standardizing object names by trimming whitespace and normalizing separators. Execute with `batch_job:execute(confirmToken)`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `queryJson` | string | No | null | JSON filter object |
| `separator` | string | No | "_" | Replaces whitespace, `-`, `/` and runs of `_`, then is trimmed from both ends |
| `sampleLimit` | int | No | null | Max preview items. Defaults to `10` when omitted |

**Returns** (shared by every preview and fixer): `{success, status: "preview", confirmToken, kind, summary, riskLevel, rollbackAvailable, mayCreateJob, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetName, targetPath, entityId, action, before, after}], skipReasons: [{reason, count}], surfaceExclusion?}`. `totalMatched` is every object matching `queryJson` and `truncated` is `true` when `queryJson.limit` (500) left some out of the preview: `batch_job:execute` then changes only the previewed ones, and `summary` says how many were left out. Commit with `batch_job:execute(confirmToken)`.

#### validate_scene_objects

Analyze the scene for missing scripts, missing references, duplicate names and empty objects. Report only: nothing to execute.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `issueLimit` | int | No | 100 | Max issues returned |

**Returns**: `{success, summary, scene, missingReferences}` (the scene validation report and the missing-reference scan); fix findings with the fixers, e.g. `project_validate:preview_fix_missing_scripts`.

#### scan_unused_assets

Find potentially unused assets of a specific type.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `assetType` | string | No | null | Asset type filter. Defaults to `Material` when omitted |
| `searchPath` | string | No | "Assets" | Search path |
| `limit` | int | No | null | Max results. Defaults to `100` when omitted |

**Returns**: `{success, assetType, potentiallyUnusedCount, assets: [{path, name, type, sizeBytes}]}`

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"scan_unused_assets","assetType":"Material"}'
```

Unused textures in one folder:

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"scan_unused_assets","assetType":"Texture2D","searchPath":"Assets/Textures"}'
```

#### duplicate_files

Find duplicate files by MD5 hash.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `assetType` | string | No | null | Asset type. Defaults to `Texture2D` when omitted |
| `searchPath` | string | No | "Assets" | Search path |
| `limit` | int | No | null | Max groups. Defaults to `50` when omitted |

**Returns**: `{success, assetType, duplicateGroupCount, totalWastedBytes, totalWastedMB, groups: [{count, sizeBytes, wastedBytes, files}], skipped: [{path, reason}]}` — `skipped` lists files that could not be read for hashing, so they are not silently missing from the groups.

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"duplicate_files","assetType":"Texture2D"}'
```

#### scene_missing_references

Find components with missing scripts or null references.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `includeInactive` | bool | No | true | Include inactive objects |

**Returns**: `{success, issueCount, missingScripts, missingReferences, issues: [{type, gameObject, path, ...}]}`

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"scene_missing_references"}'
```

#### delete_assets

Delete specified assets with **two-step confirmation**.

Both steps use this table. Step 1 sends `paths`; step 2 sends only `confirmToken`.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| `paths` | string[] | Step 1 | Asset paths to preview; step 2 deletes exactly the paths captured by the token |
| `confirmToken` | string | Step 2 | Token from the preview; valid 5 minutes |

**Returns** on preview (step 1): `{success, action: "preview", totalAssets, existingAssets, totalBytes, totalMB, confirmToken, message, expiresIn, assetsToDelete: [{path, exists, sizeBytes, sizeMB}]}`

**Returns** on confirm (step 2): `{success, action: "deleted", deletedCount, totalMB, message, results: [{path, deleted}]}`

Step 1, preview (no `confirmToken`):

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"delete_assets","paths":["Assets/Unused/mat1.mat","Assets/Unused/mat2.mat"]}'
```

Step 2, confirm with the token from step 1 (valid 5 minutes):

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"delete_assets","confirmToken":"<token from preview>"}'
```

#### asset_usage

Find what objects reference a specific asset.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| `assetPath` | string | Yes | Asset path |
| `limit` | int | No | Max results (default 50) |

**Returns**: `{success, asset, usedByCount, usedBy: [{path, name, type}]}`

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"asset_usage","assetPath":"Assets/Textures/player.png"}'
```

#### empty_folders

Find empty folders in the project.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `searchPath` | string | No | "Assets" | Search path |

**Returns:** `{ success, count, folders }`

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"empty_folders"}'
```

#### large_assets

Find largest assets by file size.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `searchPath` | string | No | "Assets" | Search path |
| `limit` | int | No | null | Max results. Defaults to `20` when omitted |
| `minSizeBytes` | long | No | 0 | Minimum file size in bytes |

**Returns:** `{ success, count, assets: [{ path, sizeBytes, sizeMB }] }`

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"large_assets","limit":10,"minSizeBytes":1048576}'
```

#### delete_empty_folders

Delete all empty folders.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `searchPath` | string | No | "Assets" | Search path |

**Returns:** `{ success, deleted, total }`

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"delete_empty_folders"}'
```

#### fix_scene_scripts

Remove missing script components from GameObjects.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `includeInactive` | bool | No | true | Include inactive objects |

**Returns:** `{ success, removedComponents }`

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"fix_scene_scripts"}'
```

#### dependency_tree

Get dependency tree for an asset.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `assetPath` | string | Yes | - | Asset path |
| `recursive` | bool | No | true | Recursively resolve dependencies |

**Returns:** `{ success, assetPath, dependencyCount, dependencies: [{ path, type }] }`

```bash
curl -s "http://localhost:<port>/skill/project_validate?expectProject=<project>" -d '{"action":"dependency_tree","assetPath":"Assets/Prefabs/Player.prefab"}'
```

---

#### check_all

Comprehensive scene validation.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `checkMissingScripts` | bool | No | true | Check for missing scripts |
| `checkMissingPrefabs` | bool | No | true | Check for missing prefabs |
| `checkDuplicateNames` | bool | No | true | Check duplicate names |
| `checkEmptyGameObjects` | bool | No | false | Check empty GameObjects (no components) |

**Returns**: `{scene, totalIssues, summary: {errors, warnings, info}, issues: [{type, severity, gameObject, path, message, count}]}`

#### missing_scripts

Find objects with missing script references.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `searchInPrefabs` | bool | No | true | Also check prefab assets |

**Returns**: `{totalFound, objects: [{source, gameObject, path, missingCount, prefabPath?}]}` (`prefabPath` only present when `source="Prefab"`)

#### fix_missing_scripts

Remove missing script components.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `dryRun` | bool | No | true | Preview only, don't remove |

**Returns**: `{success, dryRun, fixedCount, message, objects: [{gameObject, path, missingCount}]}`

#### check_empty_folders

Remove empty folders from the project.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `rootPath` | string | No | "Assets" | Starting folder |
| `dryRun` | bool | No | true | Preview only, don't delete |

**Returns**: `{success, dryRun, emptyFolderCount, folders, message}`

#### unused_assets

Find potentially unused assets.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `assetType` | string | No | null | Filter: Texture, Material, Prefab, etc. Defaults to `Material` when omitted |
| `limit` | int | No | null | Max results. Defaults to `100` when omitted |

**Returns**: `{assetType, potentiallyUnusedCount, note, assets}`. `note` warns that assets may still be used through scripts or `Resources.Load`.

#### texture_sizes

Check for oversized textures.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `maxRecommendedSize` | int | No | 2048 | Warn if larger |
| `limit` | int | No | null | Max results. Defaults to `50` when omitted |

**Returns**: `{maxRecommendedSize, largeTextureCount, textures: [{path, name, width, height, maxTextureSize, format, recommendation}]}`

#### structure

Get a project folder structure overview.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `rootPath` | string | No | "Assets" | Starting folder |
| `maxDepth` | int | No | 2 | Max folder depth |

**Returns**: `{success, rootPath, assetCounts, structure}`

#### broken_refs

Find null or missing object references on components in the scene.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `limit` | int | No | null | Max results. Defaults to `50` when omitted |

**Returns**: `{success, count, issues: [{gameObject, path, component, property}]}`

#### mesh_colliders

Find non-convex MeshColliders (a performance issue).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `limit` | int | No | null | Max results. Defaults to `50` when omitted |

**Returns**: `{success, count, nonConvexColliders: [{gameObject, path, vertexCount}]}`

#### shader_errors

Find shaders with compilation errors.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `limit` | int | No | null | Max results. Defaults to `50` when omitted |

**Returns**: `{success, count, shaders: [{name, path, errorCount}]}`
