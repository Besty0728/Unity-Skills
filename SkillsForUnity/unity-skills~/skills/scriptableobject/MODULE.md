# Unity ScriptableObject Skills

Create, find, inspect, edit (via reflection or Inspector `SerializedProperty`), serialize to/from JSON, and delete ScriptableObject assets via the unified `scriptable_object` skill. Fetch full action schemas with `GET /skills/schema?names=scriptable_object&wire=v2` (or narrow with `&action=set_serialized`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating or duplicating `.asset` ScriptableObject instances, or discovering available `ScriptableObject` C# types
- Reading/writing top-level public fields or deep Inspector serialized data (private `[SerializeField]`, nested structs, arrays/lists, object references, curves, gradients, `[Flags]` enums)
- Exporting or importing ScriptableObject state as JSON

## Rules
- **Auto-save**: All mutating actions mark the asset dirty and save automatically; there is no separate save action.
- **Creating the C# class**: Author new `ScriptableObject` scripts via `script(action="create", template="ScriptableObject")` in [script](../script/MODULE.md).
- **`set` vs `set_serialized`**:
  - Use `set` for top-level public simple fields/properties (reflection, single `fieldName`+`value`, multi-field `fields` JSON object, or `items` batch).
  - Use `set_serialized` for nested paths (`stats.maxHp`), arrays/lists (`items.Array.size` then `items.Array.data[0]`), private `[SerializeField]` fields, `UnityEngine.Object` references (`valueAssetPath` + optional `valueObjectType`), `Gradient`, `AnimationCurve`, and `[Flags]` enums. Inspect exact `propertyPath` strings first via `get(serialized=true)`.
- **Batch via `items`**: `create`, `set`, `set_serialized`, and `delete` accept an `items` JSON array string.
- **Operating mode**: `find` and `get` are read-only (`SemiAuto`). `create`, `set`, `set_serialized`, `export_json`, `import_json` are `FullAuto`. `delete` carries `Operation.Delete` / `high` risk (`NeverInSemi`).

## Pitfalls
- **`export_json` return shapes are mutually exclusive**: Passing `savePath` writes a file on disk (`MutatesAssets = true`, returns `{success, path}` without echoing the JSON). Omit `savePath` to get `{success, json}` inline.
- **`import_json` no-op warning**: Accepts either a bare field object `{"hp":100}` (auto-wrapped into `{"MonoBehaviour":{...}}`) or the envelope produced by `export_json`. If no serialized field changed, it returns `success: true` with a `warning` — treat that as "nothing was written" and check field names against `export_json`.
- **ObjectReference `referenceState`**: `get(serialized=true)` reports `referenceState` (`none`, `missing`, or `assigned`) on object references so a deleted asset (`missing`) is distinguishable from an unassigned slot (`none`).
- **Enum / Flags parsing in `set_serialized`**: Pass enum names (or comma/`|`-separated names for `[Flags]`), or member index `0..n-1`. Undeclared bitmask values are rejected before writing; unknown `propertyPath` returns `availableProperties` (first 60) for self-correction.

### scriptable_object

Unified ScriptableObject asset management skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Batch `items` | Purpose |
|---|---|---|---|
| `create` | FullAuto | Yes | Create from `typeName` + `savePath`, or duplicate from `sourcePath` (+ optional `savePath`) |
| `find` | SemiAuto (RO) | No | Find assets by `typeName` (`searchPath?`, `limit?`) or list C# types (`listTypes=true` or omit `typeName`, `filter?`) |
| `get` | SemiAuto (RO) | No | Read reflection fields (`serialized=false`) or Inspector `SerializedProperty` list (`serialized=true`, `includeChildren?`, `includeHidden?`, `limit?`) |
| `set` | FullAuto | Yes | Set reflection field(s) (`assetPath`, `fieldName`+`value` or `fields` JSON object) |
| `set_serialized` | FullAuto | Yes | Set Inspector `SerializedProperty` (`assetPath`, `propertyPath`, `value?`, `valueAssetPath?`, `valueObjectType?`) |
| `export_json` | FullAuto | No | Export `EditorJsonUtility` JSON inline (omit `savePath`) or write to `savePath` (`assetPath`, `savePath?`) |
| `import_json` | FullAuto | No | Apply JSON string (`json`) or JSON file (`jsonFilePath`) to `assetPath` |
| `delete` | NeverInSemi | Yes | Delete ScriptableObject asset(s) to trash with workflow rollback (`assetPath`) |

#### `set_serialized` value formats
- **Paths**: `speed` (auto-falls back to `m_Speed`/`_speed`), `stats.maxHp`, `items.Array.size` (resize first), `items.Array.data[2]`.
- **Values**: Primitives (`"3.5"`, bool `true|false|1|0|yes|no|on|off`), Vector (`"1,2,3"`), Color (`"1,0,0,1"`), ObjectReference (`valueAssetPath: "Assets/Icons/sword.png"`, clear with `value: "null"`), Gradient JSON (`colorKeys`, `alphaKeys`, `mode`), AnimationCurve JSON (`keys`, `preWrapMode`, `postWrapMode`).

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing asset or ScriptableObject C# type. Check with `scriptable_object(action="find", listTypes=true)`. |
| `MISSING_PARAM` | Missing `action`, `assetPath`, `propertyPath`, or `typeName`/`savePath`. Check `GET /skills/schema?names=scriptable_object&wire=v2`. |
| `SEMANTIC_INVALID` | Malformed JSON, rejected field value, undeclared enum bits, or invalid asset path. Rejected writes mutate nothing. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
