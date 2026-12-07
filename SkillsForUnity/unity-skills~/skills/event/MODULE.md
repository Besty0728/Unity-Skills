# UnityEvent Skills

Inspect and wire persistent UnityEvent listeners on scene components.

- Listener targets are resolved by the first supplied locator: `targetEntityId`, `targetInstanceId`, `targetPath`, then target name. A failed explicit locator does not fall back to a different one. Use the entity ID returned by `list` to rebind an exact component, object, or asset.
- `list` without `eventName` lists UnityEvent fields; with it, the action returns listeners and their count. `add` accepts `items` for several listeners. `set` replaces a listener by index.
- Static argument types include `void`, `int`, `float`, `string`, `bool`, and `object`. For an object argument, the closest compatible method overload is chosen.
- `remove` is a delete action; `clearAll=true` clears listeners. `invoke` outside Play Mode only fires EditorAndRuntime listeners. For XR-specific interaction events see [xr](../xr/MODULE.md).

### unity_event

Use `GET /skills/schema?names=unity_event&wire=v2` for the exact action parameters and defaults; add `&action=<action>` to select one action. Execution, permissions, dryRun and verification: [SKILL.md](../../SKILL.md).

## Actions

| Action | Mode | Purpose |
|--------|------|---------|
| `list` | SemiAuto (read-only) | List UnityEvent fields on a component (when eventName is omitted) or inspect persistent listeners and count of a specific UnityEvent (when eventName is given). |
| `add` | FullAuto | Add one persistent listener (or multiple via items JSON array) to a UnityEvent. Supports void/int/float/string/bool/object static arguments and targetEntityId/targetInstanceId/targetPath/targetObjectName locators. |
| `set` | FullAuto | Replace a persistent UnityEvent listener at index (supports void/int/float/string/bool/object static arguments and targetEntityId/targetInstanceId/targetPath/targetName locators). |
| `remove` | NeverInSemi | Remove a persistent listener by index (clearAll=false) or clear all persistent listeners on the event (clearAll=true) (NeverInSemi). |
| `copy` | FullAuto | Copy persistent listeners from one UnityEvent to another, preserving each listener's argument type, value, and call state. |
| `set_state` | FullAuto | Set a persistent listener's call state (Off, RuntimeOnly, or EditorAndRuntime) at index. |
| `invoke` | FullAuto | Invoke a UnityEvent explicitly (outside Play Mode only EditorAndRuntime listeners fire). |

Retired per-operation names are not REST endpoints. Use this skill with an `action`; a `SKILL_NOT_FOUND` response suggests the replacement.
