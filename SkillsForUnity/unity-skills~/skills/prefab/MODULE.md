# Unity Prefab Skills

Manage scene prefab instances, variants, asset queries and edits with `prefab`. Use `prefab_edit` for transactions that delete a node or remove a component. Fetch schemas with `GET /skills/schema?names=prefab,prefab_edit&wire=v2` (or `&action=<act>`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## Rules
- **Batch via `items`**: `prefab` write actions (`create`, `instantiate`, `apply`, `revert`, `unpack`) support an `items` JSON array (`instantiate`, `revert`, `unpack` batches are atomic). `prefab:edit` and `prefab_edit` support `items: [{"prefabPath": "...", "ops": [...]}]` across multiple assets (each asset is atomic; successful assets remain saved if another fails).
- **Instance targeting**: Scene instance actions locate by `entityId` (preferred), `name`, `instanceId` or `path` (root or any child). Instance edits remain local until `prefab(action="apply")`.
- **Asset paths**: Asset queries and edits take `prefabPath` (`Assets/.../*.prefab`) and root-relative `gameObjectPath` (empty/omitted = root), saving only that asset. Variant and nested edits stay overrides and never mutate the base prefab.
- **Disambiguation**: `set_serialized_property` also accepts a unique node name, including inactive descendants, when the root-relative path has no match. Ambiguous names or paths return candidates with their `siblingIndex`. `componentIndex` is zero-based among components of the exact requested type (`prefab(action="list_components")`).
- **Atomic asset editing**: `ops` holds 1-50 ordered operations executed on isolated prefab contents, saved all-or-nothing with native Undo and Workflow snapshot. Earlier-created/renamed paths are visible to later ops.
- **Object references**: `set_serialized_property` takes a project `assetPath`, an internal `referenceGameObjectPath` (with optional `referenceComponentType`/`referenceComponentIndex`), or `clearReference: true` — never a scene object.
- **Layer masks**: `set_serialized_property` accepts a numeric bitmask or the name of one Unity layer.
- **Operating mode**: `prefab` reads (`get_overrides`, `find_instances`, `get_info`, `get_hierarchy`, `list_components`, `get_serialized`) are `SemiAuto` (`ReadOnly`); `prefab` writes are `FullAuto`; Use `prefab_edit` for `delete_gameobject` or `remove_component`. It carries `Modify|Delete` and requires Bypass or its own Allowlist entry.
- **DryRun**: Does not load prefab contents; ops depending on earlier ops are validated at execution time.

## Pitfalls
- Root deletion/reparenting/reordering/duplication, `Transform` add/remove, cycles, `m_Script`/structural bookkeeping writes, and deleting/reparenting nodes inherited from a variant base or nested prefab are rejected without writing.
- To edit components on a scene prefab instance, use `component` then `prefab(action="apply")`.

### prefab

Scene prefab instance management, variant creation, prefab asset queries and edits (`action` selects the operation).

## Prefab Actions

| Action | Mode | Batch | Purpose |
|---|---|---|---|
| `create` | FullAuto | Yes | Save a scene GameObject as a `.prefab` and connect it (`name\|entityId\|instanceId\|path`, `savePath`) |
| `instantiate` | FullAuto | Yes | Spawn prefab in scene (`prefabPath`, `x/y/z?`, `rotX/Y/Z?`, `scaleX/Y/Z?`, `name?`, `parent*`) |
| `apply` | FullAuto | Yes | Apply instance overrides to its source `.prefab` (`name\|entityId\|instanceId\|path`) |
| `revert` | FullAuto | Yes | Revert instance overrides to source values (`name\|entityId\|instanceId\|path`) |
| `unpack` | FullAuto | Yes | Disconnect prefab instance (`name\|entityId\|instanceId\|path`, `completely?`) |
| `edit` | FullAuto | Yes | Apply ordered operations to a prefab asset (`prefabPath`, `ops`) or multiple assets (`items`). See operations below. |
| `create_variant` | FullAuto | No | Create a prefab variant asset (`sourcePrefabPath`, `variantPath`) |
| `get_overrides` | SemiAuto (RO) | No | Count/list genuine instance overrides (`name\|entityId\|instanceId\|path`, `includeDetails?`, `limit?`) |
| `find_instances` | SemiAuto (RO) | No | Find instance roots in scene (`prefabPath`, `limit?`, `includeInactive?`) |
| `get_info` | SemiAuto (RO) | No | Read one node of a prefab asset (`prefabPath`, `gameObjectPath?`) |
| `get_hierarchy` | SemiAuto (RO) | No | List all nodes in a prefab asset (`prefabPath`, `limit?`) |
| `list_components` | SemiAuto (RO) | No | List components on a prefab node (`prefabPath`, `gameObjectPath?`, `includeProperties?`, `includeHidden?`) |
| `get_serialized` | SemiAuto (RO) | No | Read serialized properties (`prefabPath`, `componentType`, `gameObjectPath?`, `componentIndex?`, `includeChildren?`, `limit?`, `includeHidden?`) |

### prefab_edit

Atomic transactional editor for a `.prefab` asset (`prefabPath` + `ops`, or multi-asset `items: [{"prefabPath":"...","ops":[...]}]`). Each op is `{"op":"<name>", ...fields}` (1-50 ops; all-or-nothing save with rollback, Undo, and Workflow snapshot).

## Prefab Edit Operations

| Op | Required | Optional |
|---|---|---|
| `create_gameobject` | `name` | `parentPath`, `rectTransform` |
| `delete_gameobject` (`prefab_edit`) | `gameObjectPath` | — |
| `duplicate_gameobject` | `gameObjectPath` | `newName` |
| `rename_gameobject` | `newName` | `gameObjectPath` |
| `set_transform` | — | `gameObjectPath`, `posX/Y/Z`, `rotX/Y/Z`, `scaleX/Y/Z`, `anchoredPosX/Y`, `anchorMinX/Y`, `anchorMaxX/Y`, `pivotX/Y`, `sizeDeltaX/Y` |
| `set_parent` | `gameObjectPath` | `parentPath`, `worldPositionStays` |
| `set_active` | `active` | `gameObjectPath` |
| `set_sibling_index` | `gameObjectPath`, `index` | — |
| `add_component` | `componentType` | `gameObjectPath` |
| `remove_component` (`prefab_edit`) | `componentType` | `gameObjectPath`, `componentIndex` |
| `set_component_enabled` | `componentType`, `enabled` | `gameObjectPath`, `componentIndex` |
| `set_serialized_property` | `componentType`, `propertyPath` | `gameObjectPath`, `componentIndex`, `value`, `assetPath`, `referenceGameObjectPath`, `referenceComponentType`, `referenceComponentIndex`, `clearReference` |

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing prefab, node, component or serialized property. Inspect with `prefab` (`get_hierarchy`, `list_components`, `get_serialized`). |
| `MISSING_PARAM` | Missing `action`, `prefabPath`, `ops`, or op-required field. Query `GET /skills/schema?names=prefab,prefab_edit&wire=v2`. |
| `SEMANTIC_INVALID` | Ambiguous sibling (returns `candidates`), cycle, root/inherited deletion, invalid op, or multiple reference sources. Failures return `rolledBack: true`. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
