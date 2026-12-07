# Unity Workflow Skills

Restore tracked changes to a checkpoint even after an Editor restart. Get exact parameters with `GET /skills/schema?names=workflow&wire=v2`. Send actions in the body of `POST /skill/workflow`.

## When to use
- Undoing a restore, task, session or recent steps
- Naming a checkpoint before risky changes

## Restore Protocol

1. Call `workflow {"action":"restore","to":"last"}` (or a `c<n>` id or label). Without a conflict, that is the whole job.
2. On `WORKFLOW_CONFLICT`, ask the user in one sentence which changes to keep; default to keeping them.
3. Resend with `"conflicts":"keep"`, or with the `conflicts[].id` values the user chose to overwrite. Any conflict not in your list is kept.
4. `?mode=dryRun` previews a restore without applying it.
5. To undo a restore, call `workflow {"action":"restore","to":"<guard>"}` with the `guard` from its response, or `workflow:redo_task`, which reverts only that restore.

## Checkpoints

- **Automatic**: a write that follows at least 30 s of idle time from its agent gets a checkpoint. Compile and reload time is not idle. The History tab switch turns them off; explicit ones still work.
- **`_checkpoint`**: a body key on any write or on `/skills/batch` (its first recorded step): `{"_checkpoint":"before lighting", ...}`. A failed call leaves no checkpoint.
- `workflow:checkpoint` takes a `label`. Omit `at` to add a checkpoint before your next step. Set `at:"c343"` to rename one.

## Restoring

`workflow:restore` takes a checkpoint ID `c<n>`, a step ID `s<n>`, a checkpoint label, or `last` in `to`. `agents` defaults to `self` and also accepts `all`. Use `scope` to limit the targets.

Returns `to`, `guard`, `restored`, `deleted`, `recreated`, `failed`, `skipped`, `coverage`, `undo`, `compileTriggered`, and the optional `merged`, `failedItems` and `skippedItems`; see [`workflow:restore`](reference/workflow.md#restore).

Errors: `WORKFLOW_CONFLICT` (nothing changed; `conflicts` lists each id, target, who and what), `NOT_FOUND` (with `recentCheckpoints`), `SEMANTIC_INVALID` (Play Mode, a bad `agents`, `conflicts` or `scope` value), `COMPILING` (retry after the compile).

An open scene's `.unity` is not rewritten; the scene is marked dirty, and saving applies the restore.

`?mode=dryRun` returns the preview in `changes`. `workflow:undo_task`, `workflow:redo_task` and `workflow:session_undo` share this engine and the same `conflicts` parameter.

## Undoing One Step and Scope

`workflow {"action":"undo_task","taskId":"s342"}` reverts one step. Later steps stay, even on the same object: the undo merges property by property.

`scope` keeps some targets: `entity:<id>`, object names or paths (trailing `/` adds children), `Assets/` paths (trailing `/` = folder), or setting keys (trailing `.` = prefix). Example: `{"to":"c343","scope":"Player/,Assets/Art/"}`. A scoped restore marks no steps `(undone)`. An item matching nothing returns `SEMANTIC_INVALID` with the targets. The dryRun preview lists `danglingReferences` for deleted objects still in use.

## Known Limitations

- Conflict detection reads the change journal (about 22,000 entries). Once older entries rotate out, `coverage` is `partial` or `unknown` and older changes are not checked.
- Never-saved scene objects use session-local ids; they do not survive an Editor restart and restore as `failed`.
- External side effects (for example Package Manager operations) cannot be rolled back.

## Skills Overview

| Skill | Purpose |
|-------|---------|
| [`workflow:task_start`](reference/workflow.md#task_start) | Start a tracked task |
| [`workflow:task_end`](reference/workflow.md#task_end) | End and save the task |
| [`workflow:checkpoint`](reference/workflow.md#checkpoint) | Name or rename a checkpoint |
| [`workflow:snapshot_object`](reference/workflow.md#snapshot_object) | Snapshot an object (grant) |
| [`workflow:snapshot_created`](reference/workflow.md#snapshot_created) | Record a created object (grant) |
| [`workflow:restore`](reference/workflow.md#restore) | Restore to a checkpoint or step |
| [`workflow:undo_task`](reference/workflow.md#undo_task) | Undo one step or group |
| [`workflow:redo_task`](reference/workflow.md#redo_task) | Redo a restore |
| [`workflow:undone_list`](reference/workflow.md#undone_list) | List redoable restores |
| [`workflow:revert_task`](reference/workflow.md#revert_task) | Deprecated; use `workflow:undo_task` |
| [`workflow:list`](reference/workflow.md#list) | List tasks and checkpoints |
| [`workflow:delete_task`](reference/workflow.md#delete_task) | Remove a task record (NeverInSemi) |
| [`workflow:clear`](reference/workflow.md#clear) | Clear all history (NeverInSemi) |
| [`workflow:history_undo`](reference/workflow.md#history_undo) | Undo the last operation(s) |
| [`workflow:history_redo`](reference/workflow.md#history_redo) | Redo the last undone operation(s) |
| [`workflow:history`](reference/workflow.md#history) | Get the current undo group |
| [`workflow:session_start`](reference/workflow.md#session_start) | Start a session |
| [`workflow:session_end`](reference/workflow.md#session_end) | End and save the session |
| [`workflow:session_undo`](reference/workflow.md#session_undo) | Undo a whole session |
| [`workflow:session_list`](reference/workflow.md#session_list) | List sessions |
| [`workflow:status`](reference/workflow.md#status) | Get session status |
| [`workflow:plan`](reference/workflow.md#plan) | Build a combined plan |

## Pitfalls
- `workflow_save`, `workflow_rollback` and `workflow_create` do not exist. Use `workflow:task_end`, `workflow:restore` and `workflow:task_start`.
- A single simple undo is `editor:undo`.
- Scene View bookmarks belong to [camera](../camera/MODULE.md#camera-actions-overview).
