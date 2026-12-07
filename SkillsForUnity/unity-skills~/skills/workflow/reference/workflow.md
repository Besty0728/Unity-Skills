### workflow

Exact request schemas are available through `GET /skills/schema?names=workflow&wire=v2`. Each action is sent to `POST /skill/workflow` in the JSON body.

#### history

Get the name of the current undo group.

No parameters.

**Returns:** `{ success, currentGroup, groupIndex }`

#### history_redo

Redo the last undone operation (or multiple steps).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| steps | int | No | 1 | Number of redo steps to perform |

**Returns:** `{ success, redoneSteps }`

#### history_undo

Undo the last operation (or multiple steps).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| steps | int | No | 1 | Number of undo steps to perform |

**Returns:** `{ success, undoneSteps }`

#### checkpoint

Names a point in the undo history. Without `at` it adds a checkpoint before the caller's next recorded step; with `at` it renames an existing checkpoint.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| label | string | Yes | - | The name, e.g. `"before lighting"` |
| at | string | No | null | A `c<n>` id from `workflow:list` to rename instead of adding one |

**Returns:** `{ id, label }`. An unknown `at` returns `NOT_FOUND`.

Any write skill also takes a `_checkpoint` body key (`{"_checkpoint":"before lighting", ...}`), which names the checkpoint before that call's step. A failed call leaves no checkpoint. A `/skills/batch` body takes the same key for its first recorded step.

#### clear

Permanently clear **ALL** workflow history: every task, every restore record, and every backed-up file blob in the content-addressed store. High-risk and irreversible.
**This ONLY deletes tracking history — it does NOT undo or revert any change already applied to your project assets, scenes, or settings.** To roll changes back, use `workflow:undo_task` / `workflow:session_undo` *before* clearing.

Marked `SkillOperation.Delete` + `RiskLevel="high"`, so it is `NeverInSemi` (returns `MODE_FORBIDDEN` in Approval/Auto; only Bypass or an Allowlist hit can call it).

**Parameters:** None

**Returns:** `{ success, before, after, message }` where `before`/`after` each report `{ tasks, restores, historyFileBytes, fileStoreBytes }`.

#### delete_task

Delete a task from history (does not revert changes, just removes the record).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| taskId | string | Yes | - | The `s<seq>` id or UUID of the task to delete |

**Returns:** `{ success, deletedId }`

#### list

List recorded tasks, newest first, as compact text rows. Each tracked write is one task with a short id `s<seq>`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| limit | int | No | 0 | Rows of tasks to return; `0` = 30 (rows) or all (objects); max 200 |
| agent | string | No | all | `all`, `self` (the calling agent), `unknown`, or an agent id such as `Codex` |
| before | string | No | null | An `s<seq>` or `c<n>` id: list only rows above it (pass the previous answer's `more`) |
| view | string | No | all | `all`, or `checkpoints` for one row per checkpoint with the steps it covers |
| format | string | No | rows | `rows`, or `objects` for the legacy object list (oldest first) |

**Returns (rows):** `{ success, count, agent, rows, more? }`: `agent` is the caller; `more` is present when older rows remain. Checkpoint rows (`c<n> time auto` or `c<n> time "label"`) sit among the steps; a `(undone)` step was reverted by a restore.

```
s344 14:36:10 light_set_properties Sun (2)
s343 14:35:58 light_create Sun (1)
s342 14:31:02 material:patch Floor (1) @Codex
s341 14:28:11 gameobject:create x12 (12)
```

A task row is `id time skill target (changes)`, plus `@agent` when another agent made it; `xN` counts an `items` batch. A caller the server could not identify yet (a bare `curl` or Python client) is `unknown` until the process lookup answers. Undo a row with `workflow {"action":"undo_task","taskId":"s344"}`, newest first: undoing an older task restores its objects over any later edit to them.

**Returns (objects):** `{ success, count, history: [{ id, tag, description, time, changes, seq, agent, group }] }`. `group` is `g<seq>` for one agent's run of writes without a 30 s pause (an explicit `workflow:task_start`..`end` task is a run of its own) and `j<jobId>` for the chunks of one async batch job.

#### plan

Generate a combined execution plan for multiple skills on the server side.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| `skillsJson` | string | Yes | - | JSON array of `{ "name": "...", "params": { ... } }` entries |

**Returns:** `{ totalSteps, totalRisk, steps, dependencies, warnings, mayDisconnect }`

#### redo_task

Undo a restore (from `workflow:restore` or `workflow:undo_task`): only the targets that restore changed go back, and steps after it stay. To go back to the moment before the restore instead, discarding everything since, call `workflow {"action":"restore","to":"<guard>"}`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| taskId | string | No | null | The restore's `s<seq>`, its guard `c<n>`, or a step it reverted. Omitted = your newest undoable restore |
| conflicts | string | No | null | Omit to refuse on conflicts (`WORKFLOW_CONFLICT` lists them), `"keep"` to skip them, or the conflict ids to overwrite |

**Returns:** `{ to, guard, restored, deleted, recreated, failed, skipped, coverage, undo, compileTriggered }`. No undoable restore: `errorCode: NOT_FOUND`.

#### restore

Puts the scene and project assets back to a checkpoint. Only the caller's steps from that point on are reverted unless `agents` is `all`.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| to | string | Yes | - | A `c<n>` id, an `s<n>` step, `last` (the caller's newest checkpoint) or a checkpoint label |
| agents | string | No | `self` | `self` or `all` |
| conflicts | string | No | null | Omit to refuse on conflicts (`WORKFLOW_CONFLICT` lists them), `"keep"` to skip them, or the conflict ids to overwrite |
| scope | string | No | null | Comma-separated targets to restore (see **Scope.**); omit for the whole restore |

**Returns:** `{ to, guard, restored, deleted, recreated, failed, skipped, coverage, undo, compileTriggered }`, plus `merged` when targets were merged property by property, `failedItems` (up to 20 `name (type): reason` strings) when something failed, and `skippedItems` (up to 20 `target (kept: <by> change <id>)` strings) when a kept conflict skipped work. `guard` is the checkpoint taken before the restore; `undo` is the call that reverts this restore (`workflow {"action":"restore","to":"<guard>"}`). Ctrl+Z only reverts the scene, not the assets, so use this call to undo a restore. Script changes start a compile job (`jobId`, `waitUrl`). Play Mode returns `SEMANTIC_INVALID`; an unknown position returns `NOT_FOUND` with `recentCheckpoints`.

**Conflicts.** A restore refuses to overwrite changes made since the checkpoint that it did not make itself: a person's edit in the Inspector or the scene, or another agent's step on the same target. Such a refusal is `WORKFLOW_CONFLICT`, with top-level `conflicts` (each `{id, target, by, what, at}`, plus `confidence: "logged"` for journal entries) and `coverage` (`full`, `partial` when rotation dropped part of the journal, or `unknown`). Nothing changed and no guard was taken. Protocol: ask the user in one sentence, default to keeping their changes, then retry with `conflicts:"keep"` (every conflicting target is skipped and listed in `skippedItems`), or with the ids the user wants overwritten. A conflict that is not listed is kept. Targets are judged by their after-state: one still in the state the restored steps left is restored cleanly, one already at its before-state is skipped, and any other target is merged property by property. Properties only the restored steps changed go back; properties changed later, by another step or by hand, stay. A property changed by both is a leaf conflict: kept by default, listed in `conflicts` with an id that `conflicts:"keep"` or the id decides. Files with their own importer (textures, scripts, prefabs) are judged by their on-disk fingerprint, so an external edit to such a file is a conflict. A restore that removes an object it created treats a later change by someone else to any of its components or children as a conflict on that object; keeping it keeps the object. `conflicts` takes effect the same way for `workflow:undo_task`, `workflow:redo_task` and `workflow:session_undo`.

**Preview (dryRun).** `POST /skill/workflow?mode=dryRun` with `{"action":"restore"}` applies nothing and returns the preview in `changes`: `to`, `label` (when `to` is a checkpoint), `agent`, `steps`, `plan` (`modify`, `delete`, `recreate`, `move`, `settings`, `merge`), `items` (up to 20 `name (type) action` strings, such as `Light (Light) merge (2 kept)`, or `... not written: scene is open, save it to apply`, then `moreItems`), `scope` (the normalized scope text), `danglingReferences` (`holder.propertyPath -> deleted object` strings, when the restore deletes an object that something else still references), `conflicts` (the same ids the refusal lists), `coverage`, `unresolvable` (`{target, reason}`, such as a scene that is not open) and `mayTriggerReload`. The preview is optional unless `dryRunPolicy` is on. `workflow:undo_task`, `workflow:redo_task` and `workflow:session_undo` preview the same way.

**Scope.** `scope` is comma-separated items: `entity:<id>` (a GameObject id also covers its components), an `Assets/` or `Packages/` path (trailing `/` = the folder and everything under it), an object name or hierarchy path (trailing `/` also covers children), or a setting key (trailing `.` = prefix). Example: `{"to":"c343","scope":"Player/,Assets/Art/"}`. An item that matches no target returns `SEMANTIC_INVALID` with a message starting `scope `, listing up to 10 targets; nothing changes. A scoped restore does not mark its steps `(undone)`.

**Open scene.** A `.unity` file of an open scene is not written: its objects are restored in memory, the scene is marked dirty, and `skippedItems` lists it with `scene is open`. Saving the scene applies the restore.

#### revert_task

**(deprecated)** Alias for `workflow:undo_task`. Use `workflow:undo_task` instead.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| taskId | string | Yes | - | The UUID of the task to undo |

**Returns:** `{ success, taskId }`

#### session_end

End the current session and save all tracked changes.
**Call this at the end of each conversation.**

No parameters.

**Returns:** `{ success, sessionId, message }`

#### session_list

List all recorded sessions (conversation-level history).

No parameters.

**Returns:** `{ success, count, currentSessionId, sessions: [{ sessionId, taskCount, totalChanges, startTime, endTime, tags }] }`

#### session_start

Start a new session (conversation-level). All changes will be tracked and can be undone together.
**Call this at the beginning of each conversation.**

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| tag | string | No | null | Label for the session |

**Returns:** `{ success, sessionId, message }`

**Example**


```
curl -s "http://localhost:<port>/skill/workflow?expectProject=<project>" -d '{"action":"session_start","tag":"Build Player"}'
curl -s "http://localhost:<port>/skill/gameobject?expectProject=<project>" -d '{"action":"create","name":"Player","primitiveType":"Capsule"}'
curl -s "http://localhost:<port>/skill/component?expectProject=<project>" -d '{"action":"add","name":"Player","componentType":"Rigidbody"}'
curl -s "http://localhost:<port>/skill/workflow?expectProject=<project>" -d '{"action":"session_end"}'
curl -s "http://localhost:<port>/skill/workflow?expectProject=<project>" -d '{"action":"session_list"}'
curl -s "http://localhost:<port>/skill/workflow?expectProject=<project>" -d '{"action":"session_undo","sessionId":"<sessionId from workflow:session_list>"}'
```

#### status

Get the current session status.

No parameters.

**Returns:** `{ success, hasActiveSession, currentSessionId, isRecording, currentTaskId, currentTaskTag, currentTaskDescription, snapshotCount }`

#### session_undo

Undo all changes made during a specific session (conversation-level undo).

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| sessionId | string | No | null | The UUID of the session to undo. If not provided, undoes the most recent session |
| conflicts | string | No | null | Omit to refuse on conflicts (`WORKFLOW_CONFLICT` lists them), `"keep"` to skip them, or the conflict ids to overwrite |

Restores the session's steps the same way `workflow:restore` does, so the response is the restore response plus `sessionId`.

**Returns:** `{ sessionId, to, guard, restored, deleted, recreated, failed, skipped, coverage, undo, compileTriggered }`

#### snapshot_created

Record a newly created object for undo tracking. Requires an active task (call workflow:task_start first).
**Note:** `component` (`action:"add"`) and `gameobject` (`action:"create"`) automatically record created objects, so you typically don't need to call this manually.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| name | string | No | null | Name of the Game Object |
| instanceId | int | No | 0 | Instance ID of the object (preferred) |
| entityId | string | No | null | Entity ID of the object (the only id on Unity 6000.4+) |

**Returns:** `{ success, objectName, type }`

**Auto-tracked operations.** The following are recorded automatically while a session or task is active:

- `gameobject` (`action:"create"`, optionally with `items`)
- `gameobject` (`action:"duplicate"`, optionally with `items`)
- `component` (`action:"add"`, optionally with `items`)
- `ui_create_*` (canvas, button, text, image, etc.)
- `light_create`
- `prefab` (`action:"instantiate"`, optionally with `items`)
- `material` (`action:"create"`) / `material` (`action:"duplicate"`)
- `terrain_create`
- `cinemachine:create`

For **modification operations**, the system auto-snapshots target objects before changes when possible.

#### snapshot_object

Manually snapshot an object's state before modification. Requires an active task (call workflow:task_start first).
**Call this BEFORE `component` (`action:"set"`), `gameobject` (`action:"set_transform"`), etc.**

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| name | string | No | null | Name of the Game Object |
| instanceId | int | No | 0 | Instance ID of the object (preferred) |
| entityId | string | No | null | Entity ID of the object (the only id on Unity 6000.4+) |

**Returns:** `{ success, objectName, type }`

**Storage.** History is an append-only log under `Library/UnitySkills/workflow/`: `log.jsonl` plus sealed segments `log.NNNNNN.jsonl`, each sealed at 4 MB or 5,000 lines. A record states one task's current state, so replaying the log in order rebuilds the history; restore records are logged alongside. Snapshot payloads and asset / `.meta` bytes are content-addressed blobs under `workflow/blobs/`, written before the record that names them. History from before 3.0 is moved to `Library/UnitySkills/workflow_legacy/` and deleted automatically 14 days later.

**Snapshot types.** Snapshots are tiered by `SnapshotType`:

| Type | Trigger | What is stored | Undo behavior |
|------|---------|----------------|---------------|
| **Created** | New asset/folder | path + GUID only | Delete the created asset/folder |
| **Moved** | `asset_move` | old + new path only | Move back to the old path |
| **Deleted** | `asset_delete` etc. | file + `.meta` moved into the store | Full restore, **including `.cs` scripts** (old implementation could not restore `.cs`) |
| **Modified** | material / SO / scene / uss / uxml / shadergraph … | content-addressed backup + lightweight `originalJson` | Restore the backed-up bytes |
| **Setting** | editor / project settings | handled via `WorkflowSettingRestorerRegistry` | Registry restores the previous value |

Undo/redo return per-snapshot detail (`TaskUndoResult`: `total` / `succeeded` / `failed` / `details` / `error`). Operations run in reverse order; on the first failure, failed and unprocessed snapshots stay on their source stack so they can be retried.

**Auto-clean.** `WorkflowAutoCleanConfig` (per-project settings `UnitySkills.Workflow.*`) has an `Enabled` toggle and two limits. `CapacityMB` (default 512) caps the log segments plus blobs together; `MaxAgeDays` (default 30) removes sealed segments whose newest record is older than that. Eviction removes whole segments, oldest first; `0` disables a limit. A blob is kept while any retained segment names it or it was written within the last 10 minutes. `workflow:delete_task` removes the task from history, but its disk space is freed only when its segment is evicted. Cleanup runs deferred, never inside a write: after the history loads, when a segment seals or the log grows past its size check, and on the History tab's Clean Now.

**Settings.** Setting-class skills used to be one-way; they now register a restorer and can be rolled back: `console:pause_on_error` / `console:collapse` / `console:clear_on_play`, `debug:set_defines`, `graphics_set_quality_level` / `graphics_set_default_render_pipeline` / `graphics_set_quality_render_pipeline` / `graphics_add_always_included_shader` / `graphics_remove_always_included_shader` / `graphics_set_shader_stripping`, `physics_set_gravity` / `physics_set_layer_collision`, `project:add_tag`. `scene_save` over an existing scene is restorable: the old file is kept as a Modified snapshot.

#### task_end

End the current workflow task and save it. Requires an active task (call workflow:task_start first).

No parameters.

**Returns:** `{ success, taskId, snapshotCount, message }`

#### task_start

Start a new persistent workflow task to track changes for undo. Call workflow:task_end when done.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| tag | string | Yes | - | Short label for the task (e.g., "Create NPC") |
| description | string | No | "" | Detailed description or prompt |

**Returns:** `{ success, taskId, checkpoint, message }`. `checkpoint` is the task's checkpoint id (`c<n>`), labelled with the tag.

#### undo_task

Undo one step or group: its targets go back to their state before it. Later steps on other targets stay. Each undo is recorded as a restore with a guard checkpoint, so `workflow:redo_task` can take it back.

| Parameter | Type | Required | Default | Description |
|-----------|------|----------|---------|-------------|
| taskId | string | Yes | - | `s<seq>` or the task UUID (one step); a group id (`g<n>` / `b<n>`, every step of the group); or `c<n>` (every step of the group of the step at seq n) |
| conflicts | string | No | null | Omit to refuse on conflicts (`WORKFLOW_CONFLICT` lists them), `"keep"` to skip them, or the conflict ids to overwrite |

**Returns:** `{ taskId, to, guard, restored, deleted, recreated, failed, skipped, coverage, undo, compileTriggered }`, plus `merged` when targets were merged and `failedItems` when something failed. A failed item makes the call report `failed > 0`; nothing is split. Unknown id: `errorCode: NOT_FOUND`. A later step on another property of the same target is kept and merged; only a property changed by both is a conflict, which refuses with `WORKFLOW_CONFLICT` until it is answered (see Conflicts under `workflow:restore`).

**Surface profile:** `workflow:undo_task` / `workflow:redo_task` / `workflow:revert_task` / `workflow:session_undo` inspect every snapshot the target task(s) would restore. If any snapshot would author a category the active profile withdraws — a scene GameObject, or a `.unity` / `.mat` asset — the whole call is refused with `SURFACE_EXCLUDED` (`surfaceProfile`/`category`/`operation`/`manualDoc`/`userControlled`/`hint` at the top level, not nested under `details`) rather than partially applied. Snapshots of scripts, prefabs, textures, ScriptableObjects, and Editor/project settings are unaffected — those stay undoable under every profile.

#### undone_list

List restores that can still be undone with `workflow:redo_task`.

No parameters.

**Returns:** `{ success, count, restores: [{ seq, to, guard, agent, steps }] }`; `steps` is the number of steps the restore covered.
