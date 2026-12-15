# Unity Script Skills

Create, read, edit, move, rename, delete, search, and diagnose C# scripts via the unified `script` skill. Fetch full action schemas with `GET /skills/schema?names=script&wire=v2` (or narrow with `&action=create`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Authoring new C# scripts (from templates or verbatim source, single or batched)
- Reading, find/replacing, or namespace-aware appending inside existing `.cs` files
- Listing, inspecting compiled class metadata, refactoring file paths, or deleting scripts
- Searching across scripts by text/regex or fetching Unity compiler diagnostics

## Rules
- **Operating mode**: Read-only actions (`read`, `list`, `info`, `analyze`) are `SemiAuto` and run in every mode. All six mutating actions (`create`, `replace`, `append`, `rename`, `move`, `delete`) set `MayTriggerReload = true` and `RiskLevel = "high"`, so Approval/Auto refuse them with `MODE_FORBIDDEN` (`delete` also carries `Operation.Delete` / `NeverInSemi`).
- **Batch via `items`**: `create`, `replace`, `append`, and `delete` accept an `items` JSON array string. Creating 2+ scripts in one `create` batch triggers **one** domain reload instead of N.
- **Compile & reload contract**: A write that changes a script returns immediately with `{success, status: "accepted", path, jobId, waitUrl, serverAvailability}`; compilation runs asynchronously and the HTTP server is briefly unreachable during domain reload. Poll `waitUrl` (`/jobs/<jobId>?wait=90&expectInstance=<instanceId>`, appending `&expectProject=<project>`) with connection-refused retries until job status is `completed` or `failed`, reading `resultData.compilation` (`isCompiling`, `hasErrors`, `errorCount`, `errors: [{type, message, file, line}]`). If `waitTimedOut: true`, poll the same URL again.
- If a replacement leaves the file unchanged, it needs no compile job. If `compileDeferredByPlayMode:true`, follow `nextAction` and exit Play Mode with `editor:stop` when ready. See [compilation and reload diagnostics](../../references/protocol-observability.md#compilation-proof-and-recovery) if `assemblyReloadLocked:true` persists.
- **External shell/file edits**: Editing `.cs` / `.asmdef` / `.asmref` / `.rsp` files directly on disk silently flags `pendingScriptChanges: true` without auto-compiling mid-edit, so multi-file or parallel edits never trigger half-written errors. After all external edits finish, call `asset(action="refresh")` once and poll its `waitUrl`. If `asset:refresh` was skipped, calling `script(action="info")`, `script(action="analyze", scriptPath=...)` without `pattern`, or other assembly-dependent skills auto-triggers a `503 COMPILING` fallback carrying `details.waitUrl` (whereas `script(action="analyze", pattern=...)` searches disk files directly without compiling).
- **Diagnostics on demand**: `script(action="analyze", scriptPath="Assets/...")` returns the same compilation diagnostics without modifying files. Fix compile errors before attaching a newly created `MonoBehaviour` via `component(action="add")`. Use `diagnosticLimit` (default 20) to cap returned errors. Script writes still return a job when `checkCompile:false`. Wait for proof that the new domain loaded before calling dependent skills.
- **Naming & path rules**: `scriptName` is the file and class name without `.cs` or path separators (`name` is accepted as a fallback alias on `create`). Folders (`folder`, `newFolder`) and `scriptPath` must be under `Assets/` or `Packages/`; missing folders are created automatically. Existing files are never overwritten.
- **Template vs verbatim `content` on `create`**:
  - When `content` is supplied, it is written verbatim (`template` and `namespaceName` are ignored with a warning).
  - Without `content`, `template` selects one of `MonoBehaviour` (default), `ScriptableObject`, `Editor`, or `EditorWindow` (`Editor`/`EditorWindow` switch the default folder from `Assets/Scripts` to `Assets/Editor`), optionally wrapped in `namespaceName` (`namespace` is a legacy alias). Any other bare word is rejected with `validValues`.
  - A `MonoBehaviour` or `ScriptableObject` binds to its `.cs` file in Unity only when the declared class name matches the filename; verbatim content that does not declare a matching type produces a warning.
- **Namespace-aware `append`**: Omitting `atLine` inserts members inside the class or namespace block automatically (reporting `insertedAtLine` and `insertionScope`); pass `atLine` for exact 0-based line insertion.

## Pitfalls
- `rename` renames the `.cs` file on disk only; it does **not** rename the C# class declaration inside the file. Update the class name with `replace` if it is a `MonoBehaviour` or `ScriptableObject`.
- Omitting `replace` on `action="replace"` deletes every match of `find` (plain string or `.NET` regex when `isRegex=true`).
- `action="analyze"` selects its mode by parameter: pass `pattern` (plus optional `folder`, `isRegex`, `limit`) to search across scripts, or pass `scriptPath` (without `pattern`) to fetch compile diagnostics.
- Deep compiled-type/scene script dependency inspection belongs to `scene_query` in the perception module.

### script

Unified C# script authoring, editing, refactoring, search, and compile-diagnostics skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Batch `items` | Purpose |
|---|---|---|---|
| `create` | FullAuto (Reload/High) | Yes | Create script(s) from template or verbatim `content` (`scriptName\|name`, `folder?`, `template?`, `namespaceName?` (alias `namespace`), `content?`, `checkCompile?`, `diagnosticLimit?`) |
| `read` | SemiAuto (RO) | No | Read UTF-8 source and line count (`scriptPath`) |
| `replace` | FullAuto (Reload/High) | Yes | Find/replace literal or regex text (`scriptPath`, `find`, `replace?`, `isRegex?`, `checkCompile?`) |
| `append` | FullAuto (Reload/High) | Yes | Insert C# code with namespace-aware placement or `atLine` (`scriptPath`, `content`, `atLine?`, `checkCompile?`) |
| `list` | SemiAuto (RO) | No | List `.cs` MonoScripts (`folder?`, `filter?`, `limit?`) |
| `info` | SemiAuto (RO) | No | Inspect compiled class, base class, namespace, public methods/fields (`scriptPath`) |
| `rename` | FullAuto (Reload/High) | No | Rename `.cs` file in place (`scriptPath`, `newName`, `checkCompile?`) |
| `move` | FullAuto (Reload/High) | No | Move `.cs` file to `newFolder` (`scriptPath`, `newFolder`, `checkCompile?`) |
| `delete` | NeverInSemi (Reload/High) | Yes | Delete `.cs` script(s) to trash with workflow rollback (`scriptPath`) |
| `analyze` | SemiAuto (RO) | No | Search across scripts (`pattern`, `folder?`, `isRegex?`, `limit?`) or inspect compile diagnostics (`scriptPath`, `limit?`) |

## Common Errors

| Error | Trigger and fix |
|---|---|
| `MISSING_PARAM` | Missing `action` or action-required parameter (`scriptPath`, `scriptName`, `find`, `content`, `newName`, `newFolder`). Query `GET /skills/schema?names=script&action=<act>&wire=v2`. |
| `SEMANTIC_INVALID` | Path separators in `scriptName`/`newName`, path outside `Assets/`/`Packages/`, unknown bare `template`, or target script already exists. |
| `TARGET_NOT_FOUND` | Missing script, MonoScript, or folder. Locate the exact path with `script(action="list")` or `asset(action="find")`. |
| `SKILL_ERROR` | Filesystem or AssetDatabase rename/move/delete failure; inspect the error message and retry. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) -> [error codes](../../references/protocol-error-codes.md).
