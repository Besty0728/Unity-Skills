# Unity Sample Skills

Demo skills for smoke-testing the REST API. Parameters come from the schema (`GET /skills/schema?names=<skill>&wire=v2`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Testing REST server reachability
- Smoke-testing connectivity with a first call

## Rules
- Demo and test skills only; do not use them for production work.
- Real GameObject operations belong to the [gameobject](../gameobject/MODULE.md) module.

## Pitfalls
- `sample_create`, `sample_hello` and `sample_ping` do not exist. The module's skills are the ones listed below, with no `sample_` prefix.
- `sample:sample:create_cube` and `sample:sample:create_sphere` are simplified primitives; prefer `gameobject` (`action:"create"`).

## Skills

### sample

#### sample:sample:sample:create_cube
Create a cube primitive.
**Parameters:** `x`, `y`, `z`, `name`

#### sample:sample:sample:create_sphere
Create a sphere primitive.
**Parameters:** `x`, `y`, `z`, `name`

#### sample:sample:sample:delete_object
Delete an object by name.
**Parameters:** `objectName`

#### sample:find_objects
Find objects whose name contains a string.
**Parameters:** `nameContains` (`name` is accepted as a compatibility alias)

#### sample:set_position
Set an object's position.
**Parameters:** `objectName`, `x`, `y`, `z`

#### sample:set_rotation
Set an object's rotation (Euler angles).
**Parameters:** `objectName`, `x`, `y`, `z`

#### sample:set_scale
Set an object's scale.
**Parameters:** `objectName`, `x`, `y`, `z`

#### sample:sample:sample:get_scene_info
Get current scene information.
**Parameters:** none.
