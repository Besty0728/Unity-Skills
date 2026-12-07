# editor action reference

## editor:undo
Undo the last action.

**Example**:

```bash
# Safe experimentation with undo
curl -s "http://localhost:<port>/skill/gameobject?expectProject=<project>" -d '{"action":"delete","name":"TestObject"}'
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"undo"}'
```

## editor:get_state
Get current editor state.

**Returns**: `{isPlaying, isPaused, isCompiling, timeSinceStartup, unityVersion, platform, domainReload}`

`domainReload` is `{count, lastMs, recentMs, baselineMs, restartRecommended}` for this Editor session, the same object `/health` reports. When `restartRecommended` is true, reloads have slowed down several times over: tell the user to save and restart Unity. Do not close the Editor yourself.

**Example**:

```bash
# Check editor state before operations; wait while isCompiling is true
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"get_state"}'
```

## editor:inspect_playmode
Inspect a GameObject's live runtime state: transform (position/rotation/scale), `activeSelf`/`activeInHierarchy`, and — when `componentType` is given — that component's public fields and properties (reuses the same reflection helper as `component` (`action:"get"`), not reimplemented). Works during Play Mode, including while paused, and also in Edit Mode, where it returns editor-time values — check `isPlaying`/`isPaused` in the response to know which state the values reflect.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| `name` | string | No* | Object name |
| `entityId` | string | No* | Entity ID (preferred; the only id on Unity 6000.4+) |
| `instanceId` | int | No* | Instance ID |
| `path` | string | No* | Object path |
| `componentType` | string | No | Component type name; when set, also returns its public fields/properties |

*One identifier required

**Returns**: `{success, gameObject, entityId, instanceId, path, activeSelf, activeInHierarchy, transform: {position, localPosition, rotation, localScale}, isPlaying, isPaused, component}`. `component` is `null` when `componentType` is omitted, an error object when the type isn't found or isn't attached, or `{gameObject, component, fullTypeName, properties, fields}` (same shape as `component` (`action:"get"`)) otherwise.

## editor:redo
Redo the last undone action.

## editor:select
Select a GameObject.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| `name` | string | No* | Object name |
| `entityId` | string | No* | Entity ID (preferred; the only id on Unity 6000.4+) |
| `instanceId` | int | No* | Instance ID |
| `path` | string | No* | Object path |

*One identifier required

**Example**:

```bash
# Select and operate on object
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"select","name":"Player"}'
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"selection"}'
```

## editor:tags
Get all available tags.

**Returns**: `{tags: [string]}`

## editor:context
Get full editor context including selection, assets, and scene info.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `includeComponents` | bool | No | false | Include component list |
| `includeChildren` | bool | No | false | Include children info |

**Returns**: `{selectedGameObjects, selectedAssets, activeScene, focusedWindow, isPlaying, isCompiling}`.

- `selectedGameObjects`: `{count, objects}`, the objects selected in the Hierarchy (entityId, instanceId, path, tag, layer)
- `selectedAssets`: Assets in Project window (GUID, path, type, isFolder)
- `activeScene`: Current scene info (name, path, isDirty)
- `focusedWindow`: Name of focused editor window
- `isPlaying`, `isCompiling`: Editor state

**Example**:

```bash
# Full context (useful for understanding current state)
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"context","includeComponents":true}'
```

## editor:execute_menu
Execute a menu command.

| Parameter | Type | Required | Description |
|-----------|------|----------|-------------|
| `menuPath` | string | Yes | Menu item path |

**Common Menu Paths**:
| Menu Path | Action |
|-----------|--------|
| `File/Save` | Save current scene |
| `File/Build Settings...` | Open build settings |
| `Edit/Play` | Toggle play mode |
| `GameObject/Create Empty` | Create empty object |
| `Window/General/Console` | Open console |
| `Assets/Refresh` | Refresh assets |

**Example**:

```bash
# Execute menu command
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"execute_menu","menuPath":"File/Save"}'
```

## editor:layers
Get all available layers.

**Returns**: `{layers: [{index, name}]}`

## editor:step
Advance Play Mode forward by `frames` (1–100, default 1) using `EditorApplication.Step`; Unity automatically enters paused state as part of stepping. Requires Play Mode to already be active — call `editor:play` or `play_scenario:play_capture` first, otherwise this returns a structured error (`error` + `hint` + `suggestedSkills: ["editor:play", "play_scenario:play_capture"]`). Only one step job may be in flight at a time; a second call while one is still running returns an error naming the active `jobId`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `frames` | int | No | 1 | Frames to advance, clamped to 1–100 |

**Runs as an async job, not synchronously**: `EditorApplication.Step()` only lands on a later Editor tick, so the skill issues one `Step()` call at a time, confirms it landed by watching `Time.frameCount` advance, and only then issues the next — back-to-back `Step()` calls without that confirmation are not reliable. The call itself returns immediately: `{success, status: "accepted", jobId, framesRequested}`.

Poll `job:status` with the returned `jobId` until `status="completed"`; its `details` then contains `{framesRequested, framesCompleted, frameCount, isPaused}`. **Do not use `job:wait`** — like `playmode`/`play_capture`, this job's progress depends on `EditorApplication.update` ticks, and `job:wait`'s blocking loop runs on the same main thread those ticks come from, so it cannot observe progress; it will just spend its full timeout doing nothing. If Play Mode exits or Unity fails to advance a frame within 10s, the job fails with `failed_exited_play_mode` / `failed_step_timeout`.

**Example**:

```bash
# Enter Play Mode with a generous observation window
curl -s "http://localhost:<port>/skill/play_scenario?expectProject=<project>" -d '{"action":"play_capture","durationSeconds":30}'
# Poll job:status with the returned jobId until currentStage leaves entering_play_mode / domain_reload_recovery (it is then observing)
curl -s "http://localhost:<port>/skill/job?expectProject=<project>" -d '{"action":"status","jobId":"<capture jobId>"}'

# Read the Player position before stepping
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"inspect_playmode","name":"Player"}'

# Step three frames, then poll job:status (not job:wait: it would block the ticks the step needs) until status is completed or failed
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"step","frames":3}'
curl -s "http://localhost:<port>/skill/job?expectProject=<project>" -d '{"action":"status","jobId":"<step jobId>"}'

# Read the Player position again: it must differ from the first read; details.frameCount and details.isPaused are in the final job:status
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"inspect_playmode","name":"Player"}'
```

## editor:pause
Toggle pause state.

**Returns**: `{success, paused}` — `paused` is the new boolean state.

## editor:play
Enter play mode. Warning: any unsaved scene changes made during Play mode will be lost when exiting.

**Returns**: `{success, mode, jobId}` — `mode="playing"`, `jobId` returned from `AsyncJobService` so callers can poll `entering_play_mode` completion.

## editor:change_journal
Read the persistent change journal at `Library/UnitySkills/editor_changes.jsonl`. It captures scene object/component/property summaries plus imported, deleted, and moved asset paths across Domain Reloads. It never parses or returns raw `.unity` YAML.

On disk the journal is up to 11 files: the active `editor_changes.jsonl` plus rotated `editor_changes.1.jsonl` (newest) to `editor_changes.10.jsonl`. A file rotates at 2,000 entries or 8 MiB, is never rewritten, and the oldest rotated file is dropped. This skill serves only the newest 500 entries (the in-memory window, `retention`), which it reloads from those files after a Domain Reload.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `since` | long | No | `0` | Previous response cursor; `0` reads retained history |
| `types` | string | No | `all` | Comma-separated `scene`, `file`, `undo`, or `lifecycle` |
| `source` | string | No | `all` | `editor`/`manual`, `rest`, or `all` |
| `limit` | int | No | `100` | Newest entries to return, 1-500 |

**Returns:** `{hasChanges, cursor, oldestSeq, dropped, truncated, changes}`. Save `cursor` for the next call. `dropped=true` means older changes fell outside the 500-entry window, so rebuild full scene context.

**Entry fields:** `seq`, `type`, `source`, `agent`, `isPlaying`, `tsUtc`, `payload`. Entries written by older versions lack `agent` and `isPlaying`.
- `agent`: for `source:"rest"` the caller's agent id; `"mixed"` when callers with different ids overlapped in one REST window (calls in quick succession can share a window); `"unknown"` when the call carried no identity; `null` for `source:"editor"`. It is attribution evidence, not proof.
- `isPlaying`: `EditorApplication.isPlaying` when the entry was written (Play Mode changes are transient).
- Large changes are split, not cut: one asset callback or scene-change flush becomes consecutive entries of at most 200 changes (per list for `file_changes`), numbered `part` / `parts` when split. Only past 10,000 per flush does the last entry stop listing and count the rest in `omitted`.
- `file_changes` payload: `count` is the number of listed paths; `importedTotal` / `deletedTotal` / `movedTotal` count the paths the entry accounts for (listed plus `omitted`).
- `gameobject_reparented` carries `entityId`, `instanceId`, `scenePath`; `gameobject_destroyed` carries `entityId`, `instanceId`. `instanceId` is always `0` on Unity 6000.4+, so compare objects by `entityId`.

**Example**:

```bash
# On resume or after file-watch notification, inspect semantic changes first.
# Pass the cursor returned by the previous call as `since`; keep the new `cursor` from the response.
curl -s "http://localhost:<port>/skill/editor?expectProject=<project>" -d '{"action":"change_journal","since":"<cursor from the last call>"}'
```

## editor:stop
Exit play mode.

**Returns**: `{success, mode}` — `mode="stopped"`.

## editor:selection
Get currently selected objects.

**Returns**: `{count, objects: [{name, instanceId}]}`
