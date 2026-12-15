# Unity Asset Skills

AssetDatabase operations: find, inspect, import, move, copy, rename, delete, create folders, refresh, labels, and dependencies via the unified `asset` skill. Fetch full action schemas with `GET /skills/schema?names=asset&wire=v2` (or narrow to one action with `&action=move`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Organizing project assets, folders, and labels
- Importing external files or relocating, renaming, copying, or deleting project assets
- Querying asset metadata, dimensions/clip summaries, or recursive dependencies
- Refreshing the AssetDatabase after external file edits (and waiting for compilation if scripts changed)

## Rules
- **Batch via `items`**: All write actions (`import`, `move`, `copy`, `rename`, `delete`, `create_folder`, `labels`) accept an `items` JSON array string when operating on 2 or more assets.
- **Nested folder ordering**: `create_folder` requires each parent folder to exist; when creating nested folders in one `items` batch, list outermost folders first.
- **Paths**: Project asset paths are project-relative under `Assets/` (or `Packages/` for read-only inspection). For `import`, `sourcePath` is a real filesystem path (absolute or project-relative) and `destinationPath` must be under `Assets/`.
- **Refresh after external script edits**: UnitySkills tracks external `.cs`, `.asmdef`, `.asmref`, and `.rsp` edits silently (`pendingScriptChanges: true` on `/health`) without auto-refreshing mid-edit, so multi-file or parallel shell/file edits are never interrupted. Once all external script edits finish (or when you need to verify compilation), call `asset(action="refresh")` once to run force-refresh, incremental compilation, and domain reload in one background pass (if skipped, dependent skills such as `component`, `scriptable_object`, `test`, or `play_scenario` auto-trigger `503 COMPILING` with `details.waitUrl`). Set `forceRecompile=true` (default false) to request incremental compilation even without a timestamp change. When `compileTriggered: true`, poll the returned `waitUrl` and check [compilation proof](../../references/protocol-observability.md#compilation-proof-and-recovery).
- **Related modules**: Import settings (Texture/Sprite/Model/Audio) and reimport belong to [importer](../importer/MODULE.md), materials to [material](../material/MODULE.md), C# scripts to [script](../script/MODULE.md), and ScriptableObjects to [scriptableobject](../scriptableobject/MODULE.md).
- **Operating mode**: `find`, `get_info`, and `dependencies` are read-only (`SemiAuto`). `copy`, `create_folder`, `labels`, `move`, `rename`, `refresh` are `FullAuto`. `import` is high-risk (`FullAuto`) and `delete` carries `Operation.Delete` / `high` risk (`NeverInSemi`).

## Pitfalls
- Creating materials, scripts, or ScriptableObject assets is not done here: use `material` (`action="create"`), `script` (`action="create"`), or `scriptable_object` (`action="create"`). Use `asset(action="create_folder")` for folders.
- `find` supports Unity `AssetDatabase.FindAssets` filters (`t:Type`, `l:Label`, name fragments, or combinations such as `t:Material player`), plus optional `assetType` (`Texture2D`, `Model`, `AudioClip`, etc.), `folder`, and pixel bounds `minSize`/`maxSize` for textures. Texture2D searches report the visible texture's name and dimensions, including for sub-assets.
- `get_info` reads the main asset by default. Pass `assetType: "Texture2D"` to inspect the visible texture at that path when the main asset is another type.
- `rename` changes only the filename within its current folder (preserving extension when omitted); use `move` to relocate across folders.
- `labels` reads labels when `labels` is omitted and overwrites labels when a comma-separated string is supplied (pass `""` to clear all labels).

### asset

Unified AssetDatabase management skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Batch `items` | Purpose |
|---|---|---|---|
| `find` | SemiAuto (RO) | No | Search project assets (`searchFilter?`, `assetType?`, `folder?`, `minSize?`, `maxSize?`, `limit?`) |
| `get_info` | SemiAuto (RO) | No | Read asset metadata, GUID, labels, plus texture/audio details (`assetPath`, `assetType?`) |
| `import` | FullAuto (High) | Yes | Import external file(s) into `Assets/` (`sourcePath`, `destinationPath`) |
| `move` | FullAuto | Yes | Move or rename asset(s) (`sourcePath`, `destinationPath`) |
| `copy` | FullAuto | Yes | Duplicate/copy asset(s) (`assetPath`, `destinationPath?`) |
| `rename` | FullAuto | Yes | Rename asset(s) in place (`assetPath`, `newName`) |
| `delete` | NeverInSemi | Yes | Delete asset(s) to trash with workflow rollback (`assetPath\|path`) |
| `create_folder` | FullAuto | Yes | Create folder(s) under `Assets/` (`folderPath`) |
| `refresh` | FullAuto | No | Force-refresh `AssetDatabase` (`forceRecompile?`) and return `jobId` + `waitUrl` for compilation |
| `get_labels` | SemiAuto (RO) | No | Read the labels on an asset (`assetPath`) |
| `labels` | FullAuto | Yes | Read (omit `labels`) or overwrite comma-separated labels (`assetPath`, `labels?`) |
| `dependencies` | SemiAuto (RO) | No | List asset dependencies (`assetPath`, `recursive?`, `limit?`) |

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing source asset or file. Verify the path with `asset(action="find")` or `asset(action="get_info")`. |
| `MISSING_PARAM` | Missing `action` or action-required fields. Query `GET /skills/schema?names=asset&action=<act>&wire=v2`. |
| `SEMANTIC_INVALID` | Path traversal (`..`), path outside `Assets/`/`Packages/`, existing destination folder, or invalid `newName`. |
| `SKILL_ERROR` | Filesystem or AssetDatabase operation failed (for example a locked file); resolve the cause and retry. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
