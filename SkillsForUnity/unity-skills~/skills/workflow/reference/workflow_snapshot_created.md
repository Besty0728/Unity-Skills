### workflow_snapshot_created
Record a newly created object for undo tracking. Requires an active task (call workflow_task_start first).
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
- `cinemachine_create_vcam`

For **modification operations**, the system auto-snapshots target objects before changes when possible.
