# Unity Undo History

Use [workflow](../workflow/MODULE.md) for the Unity Undo stack and checkpoint history.

Use `GET /skills/schema?names=workflow&wire=v2` for exact action parameters.

- `workflow:history` reports the current Unity Undo group.
- `workflow:history_undo` and `workflow:history_redo` step through the native Undo stack. See the [workflow reference](../workflow/reference/workflow.md#history) for the count parameter and return fields.
- `workflow:restore` or `workflow:undo_task` can also restore tracked asset changes and report conflicts.
