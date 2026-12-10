# Unity Component Skill

Add, remove, list, read, edit, copy, toggle, discover methods on, and invoke components through the single unified `component` skill. Per-action parameters come from `GET /skills/schema?names=component&wire=v2` (or `&action=<act>` for a single action). Execution, dryRun, and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Attaching or removing components on scene GameObjects
- Listing components or inspecting C# and Inspector serialized properties
- Setting public/private fields, serialized properties, scene references, or project assets
- Copying components between GameObjects (standard or field-by-field verified)
- Toggling `enabled` on Behaviours, Renderers, and Colliders
- Discovering or invoking component/static C# methods as async jobs

## Rules

- **Targets**: single calls and batch items take `entityId`, `instanceId`, `path`, or `name` (precedence `entityId > instanceId > path > name`). A stale id returns `TARGET_NOT_FOUND`, never a fallback; ambiguous fuzzy names return `candidates`. `copy` uses `source*` (falling back to shared locators if omitted) and `target*` identifiers.
- **`componentType`**: class name such as `Rigidbody`, `BoxCollider`, `TMPro.TextMeshProUGUI`, or `Namespace.ClassName`. Common Unity, UI, TMP, Cinemachine, XR, and Input System namespaces are searched first, then a case-insensitive assembly scan.
- **Unified reflection + serialized access**:
  - Without a selector, `get` lists C# properties and fields by default or Inspector entries with `serialized:true`. Without `componentType`, `get` lists all components.
  - For one value, pass `componentType` with either `propertyName:"enabled"` for a C# member or `propertyPath:"m_Materials.Array.data[0]"` for an Inspector entry. Read the single entry in `result.properties` or `result.fields`. `includePrivate` and `includeHidden` apply to their respective selectors. `serialized`, `includeChildren`, and `limit` control listing.
  - `set` accepts C# member names via `propertyName` (case-insensitive, private fields included) OR `SerializedProperty` paths via `propertyPath` / `serialized:true` (e.g. `m_Mass`, `nested.vector`, `items.Array.data[0]`). Serialized paths passed in `propertyName` are also auto-detected when reflection misses.
- **Value source precedence on `set`**: `assetPath` (project asset) > `referenceEntityId` / `referenceInstanceId` / `referencePath` / `referenceName` (scene object/component) > `value`. Sending none writes the type default (`0` / `false` / `null`). Use `objectType` on serialized references when binding a specific component or asset type.
- **`value` encoding**: numbers and bools (`true`/`false`/`1`/`0`/`yes`/`no`/`on`/`off`; others rejected); enums by name (or index/flags for serialized); vectors as `"1,2,3"` or JSON `{"x":1,"y":2,"z":3}` (all vector components required); Quaternion (`3` = euler, `4` = xyzw); Rect (`x,y,w,h`); Bounds (`cx,cy,cz,sx,sy,sz`); Color as `"r,g,b[,a]"` (0–1), `#RRGGBB[AA]`, named colour, or `{"r":1,"g":0,"b":0,"a":1}` (`a` defaults to 1); LayerMask as layer name or bitmask; AnimationCurve as preset (`linear`, `easeIn`, `easeOut`, `easeInOut`, `constant`) or `{"keys":[...]}`.
- **Read-back**: `set` returns `valueSet` read back after writing (plus `valueRequested` when clamped/normalised); `set_enabled` returns `enabled` and `isActiveAndEnabled` (for Behaviours). No follow-up read needed.
- **Batching** (`items` JSON array): `add`, `remove`, `set`, `copy`, and `set_enabled` run as all-or-nothing atomic batches (`rolledBack:true` on any failure). `get_methods` runs read-only per item. `invoke` starts non-atomic async jobs (no Undo or rollback). To inspect properties across many objects, send up to 50 `component:get` steps in each `POST /skills/batch`. Each step returns its own property list.
- **Dependencies & runtime invoke**: `remove` refuses to delete a component still required by another component (`RequireComponent`, reporting `requiredBy`). `invoke` is high risk (`NeverInSemi`), requires `executionMode` (`"play"` default or `"edit"`) matching current Editor state, and returns `{jobId, kind, waitUrl}` for polling via `GET /jobs/{id}`.

### component

Unified component management skill dispatched by required `action` (`add`, `remove`, `list`, `get`, `set`, `copy`, `set_enabled`, `get_methods`, `invoke`). Shared locators: `entityId`, `instanceId`, `path`, `name`. Batching via `items` JSON array is supported on `add`, `remove`, `set`, `copy`, `set_enabled`, `get_methods`, and `invoke`. Query `GET /skills/schema?names=component&action=<act>&wire=v2` for exact per-action fields.

## Actions Overview

| Action | Mode | Batch `items` | Key Parameters & Notes |
|--------|------|---------------|------------------------|
| `add` | FullAuto | Yes (atomic) | `componentType` (req); skips with `alreadyPresent:true` if `DisallowMultipleComponent` |
| `remove` | NeverInSemi | Yes (atomic) | `componentType` (req), `componentIndex` (default `0`; batch omits index to remove all); high risk, checks `RequireComponent` |
| `list` | SemiAuto (RO) | No | `includeProperties` (default `false`); reports types and `enabled` on Behaviour/Renderer/Collider |
| `get` | SemiAuto (RO) | No | `componentType`, `propertyName` or `propertyPath` for one entry, `serialized`, `includePrivate`, `includeChildren`, `limit`, `includeHidden` |
| `set` | FullAuto | Yes (atomic) | `componentType` (req), `propertyName` or `propertyPath`, `serialized`, `value`, `assetPath`, `reference*`, `objectType` |
| `copy` | FullAuto | Yes (atomic) | `source*` (or shared locator), `target*`, `componentType` (req), `exact` (default `false`; `true` verifies every serialized field) |
| `set_enabled` | FullAuto | Yes (atomic) | `componentType` (req), `enabled` (default `true`); Behaviour, Renderer, or Collider only |
| `get_methods` | SemiAuto (RO) | Yes | `componentType` (req), `isStatic`, `includePrivate` (default `true`), `methodName`, `assembly` |
| `invoke` | NeverInSemi | Yes (async) | `componentType` (req), `methodName` (req), `componentIndex`, `isStatic`, `parameterTypes`, `genericTypeArguments`, `arguments`, `executionMode` (`play`/`edit`), `timeoutSeconds` (1–600), `assembly` |

**DO NOT** (retired names and hallucinations):
- Legacy `component_add`, `component_remove`, `component_list`, `component_get_properties`, `component_get_serialized_properties`, `component_set_property`, `component_set_serialized_property`, `component_copy`, `component_copy_exact`, `component_set_enabled`, `component_get_methods`, `component_invoke_method`, and `*_batch` are retired → use `component` with `action` (and `items` for batching).
- `component_create` → `component` (`action:"add"`).
- `component_find` → `component` (`action:"list"`).

## Common Errors

| Error | Fix |
|-------|-----|
| `TARGET_NOT_FOUND` | Missing GameObject, component type, component instance, member, or asset → inspect via `component` (`action:"list"` / `"get"`), `gameobject` (`action:"find"`), or `asset_find`. |
| `MISSING_PARAM` | Supply required fields (`action`, `componentType`, `propertyName`/`propertyPath`, `methodName`) or run `?mode=dryRun`. |
| `SEMANTIC_INVALID` | Fix invalid `action`, rejected `value` encoding, out-of-range `componentIndex`, `RequireComponent` blocker (`requiredBy`), wrong `executionMode`, or failed batch `results`. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) → [error codes](../../references/protocol-error-codes.md).
