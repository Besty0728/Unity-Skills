# Unity Animator Skills

Create controllers, states, transitions and parameters, assign controllers, and drive Animator playback.

- Create the controller and states before assigning or playing them. Use `get_parameters` and `list_states` to inspect the controller. Use `parameter` with `mode` `add` or `set` and `state` with `mode` `add` to edit.
- Parameters and playback on a scene object target its Animator; Editor preview outside Play Mode does not reproduce runtime progression. Trigger parameters reset after firing.
- Create or edit float curves and events on editable `.anim` assets. Use [component](../component/MODULE.md) for Animator component properties.

### animator

Use `GET /skills/schema?names=animator&wire=v2` for the exact action parameters and defaults; add `&action=<action>` to select one action. Execution, permissions, dryRun and verification: [SKILL.md](../../SKILL.md).

## Actions

| Action | Mode | Purpose |
|--------|------|---------|
| `create_controller` | FullAuto | Create a new AnimatorController asset at '<folder>/<name>.controller'. |
| `get_info` | SemiAuto (read-only) | Get Animator component information on a scene GameObject (supports name/entityId/instanceId/path). |
| `get_parameters` | SemiAuto (read-only) | List controller parameters, types and default values. |
| `list_states` | SemiAuto (read-only) | List states in a controller layer (`layer`, default 0). |
| `parameter` | FullAuto | Manage Animator parameters: mode='add' adds a parameter to a controller asset, mode='get' lists controller parameters, mode='set' sets a parameter value on a GameObject's Animator (auto-inferred when omitted). |
| `state` | FullAuto | List (mode='list') or add (mode='add') states in an AnimatorController layer (auto-inferred: 'add' when stateName is given, else 'list'). |
| `transition` | FullAuto | Add a transition between two states in an AnimatorController layer. |
| `assign` | FullAuto | Assign an AnimatorController asset to a GameObject (adds an Animator component if missing; supports name/entityId/instanceId/path). |
| `play` | FullAuto | Play an animation state on a GameObject's Animator (supports name/entityId/instanceId/path). |
| `clip_curve` | FullAuto | Read float curves or set a binding with ordered keyframes. `bindingPath` is relative to the Animator root. |
| `clip_event` | FullAuto | Read or replace clip events. Set an empty `events` array to clear the clip. |
| `blend_tree` | FullAuto | Read or set a state's 1D or 2D blend tree. Create the controller's float parameters before assigning children. |

Retired per-operation names are not REST endpoints. Use this skill with an `action`; a `SKILL_NOT_FOUND` response suggests the replacement.
