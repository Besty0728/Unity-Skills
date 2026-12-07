# Unity UI Toolkit Skills

Author UI Toolkit UXML/USS assets, starter templates, C# UI scripts, runtime data bindings, UXML upgrades, world-space panels, scene `UIDocument` components, and `PanelSettings` assets through two unified skills: `uitoolkit` and `uitoolkit_document`. Per-action parameters come from `GET /skills/schema?names=uitoolkit,uitoolkit_document&wire=v2` (or `&action=<act>`). Execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Writing or modifying `.uxml` and `.uss` files (single or batch)
- Scaffolding starter screens or generating EditorWindow / MonoBehaviour UI Toolkit scripts
- Inspecting UXML trees, USS variables, `authoring-id` paths, or live scene `UIDocument` hierarchies
- Attaching `UIDocument`, configuring `PanelSettings`, wiring Unity 6 runtime data bindings, or creating Unity 6 world-space panels

## Rules

- **System separation**: requires Unity 2022.3+. Do not mix UI Toolkit (`uitoolkit` / `uitoolkit_document`) with UGUI (`ui` in [ui](../ui/MODULE.md)).
- **USS subset**: `display:grid`, `box-shadow`, `calc()`, `@media`, `::before`, `z-index`, and gradients are unsupported. See [authoring-notes](reference/authoring-notes.md) and [uss-reference](reference/uss-reference.md).
- **Strict markup extension on `file_write`**: paths must end in `.uss` or `.uxml` (case-insensitive); any other extension (including `.cs`) is rejected with `SEMANTIC_INVALID` before creating directories. Use `uitoolkit` (`action:"generate_script"`) or `script` for C# files.
- **Domain reload gate**: `uitoolkit` (`action:"generate_script"`) writes `.cs` and declares `MayTriggerReload=true` (refused under Approval/Auto and inside `?mode=transactional` batches).
- **Version gates**: Unity 6+ actions and `PanelSettings` parameters are checked upfront and return `SEMANTIC_INVALID` with `requiredUnityVersion` on older editors. See [version-gates](reference/version-gates.md).
- **Runtime vs Editor binding**: `bindingPath` on `add_element`/`modify_element` writes legacy SerializedObject `binding-path`; use `data_binding` (`mode:"add"`) for Unity 6 runtime `<DataBinding>`.
- **World-space panels**: create `PanelSettings` first (`uitoolkit_document`, `action:"panel_settings"`), then call `uitoolkit` (`action:"world_panel"`). Do not add `PanelRenderer` via `component`.
- **Language**: visible UI strings follow the user's language; USS class names and CSS variables stay English.

### uitoolkit

Unified UI Toolkit asset, structure, styling, template, script-generation, binding, upgrade, and world-space panel skill dispatched by required `action`. Query `GET /skills/schema?names=uitoolkit&action=<act>&wire=v2` for exact per-action fields.

| Action | Mode | Batch `items` | Key Parameters & Notes |
|--------|------|---------------|------------------------|
| `file_read` | SemiAuto (RO) | No | `filePath` (req); returns `path`, `type`, `lines`, `content` |
| `file_write` | FullAuto | Yes | `filePath` or `savePath` (`.uss`/`.uxml` only), `type`, `content`, `ussPath`, `overwrite`, or `items` batch |
| `file_delete` | NeverInSemi | No | `filePath` (req); `Operation.Delete`, high risk, moves asset to trash |
| `file_find` | SemiAuto (RO) | No | `type` (`all`/`uss`/`uxml`), `folder`, `filter`, `limit` (200) |
| `template` | FullAuto | No | `template` (req: `menu`/`hud`/`dialog`/`settings`/`inventory`/`list`/`tab-view`/`toolbar`/`card`/`notification`), `savePath` (req), `name` |
| `generate_script` | NeverInSemi | No | `MayTriggerReload`; `scriptKind` (`editor_window`/`runtime_ui`), `savePath` (req), `className` (req), `windowTitle`, `uxmlPath`, `ussPath`, `menuPath`, `elementQueries` |
| `inspect_uxml` | SemiAuto (RO) | No | `filePath` (req), `depth` (5), `includeAuthoringIds`, `maxTemplateDepth` (3) |
| `element_references` | SemiAuto (RO) | No | `filePath` (req), `maxTemplateDepth` (3); resolves nested `authoring-id` paths |
| `add_element` | FullAuto | No | `filePath` (req), `elementType`, `parentName`, `elementName`, `text`, `classes`, `style`, `bindingPath` (or `cloneFrom`/`newName`) |
| `clone_element` | FullAuto | No | `filePath` (req), `elementName` (req), `newName` |
| `modify_element` | FullAuto | No | `filePath` (req), `elementName` (req), `text`, `classes`, `style`, `newName`, `bindingPath`, `setAttribute`, `setAttributeValue` |
| `remove_element` | NeverInSemi | No | `Operation.Delete`; `filePath` (req), `elementName` (req) |
| `uss_rule` | FullAuto | No | `filePath` (req), `mode` (`add` default / `list`), `selector`, `properties`; delete with `remove_uss_rule` |
| `remove_uss_rule` | NeverInSemi | No | `Operation.Delete`; `filePath` (req), `selector` (req) |
| `list_uss_variables` | SemiAuto (RO) | No | `filePath` (req); lists defined `--*` tokens and `var()` references |
| `upgrade_uxml` | FullAuto | No | Unity 6000.3+ (`UxmlUpgradeService`); `filePath` or `folder`, `upgraderNames`, `listOnly`, `limit` |
| `data_binding` | FullAuto | No | `filePath` (req), `mode` (`add` [Unity 6.0+] / `list`), `elementName`, `property`, `bindingMode`, `dataSource`, `dataSourcePath`, `extraAttributes` |
| `list_bindings` | SemiAuto (RO) | No | `filePath` (req); lists `<Bindings>` and `data-source*` attributes |
| `world_panel` | FullAuto | No | Unity 6000.2+; `mode` (`create` default / `get`), `name`, `uxmlPath`, `panelSettingsPath`, `sizeMode`, `worldSpaceSizeX/Y`, `pivot`, `pivotReferenceSize`, `setPanelRenderMode`, `parent*` |
| `get_world_panel` | SemiAuto (RO) | No | Unity 6000.2+; `entityId`/`instanceId`/`path`/`name`; inspects world-space panel |

### uitoolkit_document

Unified scene `UIDocument` and `PanelSettings` skill dispatched by required `action`. Query `GET /skills/schema?names=uitoolkit_document&action=<act>&wire=v2` for exact per-action fields.

| Action | Mode | Key Parameters & Notes |
|--------|------|------------------------|
| `create` | FullAuto | `name`, `uxmlPath`, `panelSettingsPath`, `sortOrder`, `parentName`/`parentInstanceId`/`parentPath`/`parentEntityId` |
| `get_info` | SemiAuto (RO) | Pass `entityId`/`instanceId`/`path`/`name` (+ `depth`) to inspect one live `UIDocument`; omit target (or `list:true`) to list all in scene |
| `configure` | FullAuto | `entityId`/`instanceId`/`path`/`name`, `uxmlPath`, `panelSettingsPath`, `sortOrder` |
| `panel_settings` | FullAuto | `mode` (`create`/`get`/`set`, auto-inferred from `savePath`/`assetPath`), `scaleMode`, `referenceResolutionX/Y`, `screenMatchMode`, theme/atlas/clearColor/Unity 6+ fields (validated before writing) |
| `get_panel_settings` | SemiAuto (RO) | `assetPath` (req); reads all properties of a `PanelSettings` asset |

**DO NOT** (retired names and hallucinations):
- All 31 legacy `uitk_*` names (`uitk_create_uss`, `uitk_create_uxml`, `uitk_write_file`, `uitk_create_batch`, `uitk_create_document`, `uitk_set_document`, `uitk_create_panel_settings`, `uitk_runtime_binding_add`, `uitk_worldspace_panel_create`, etc.) are retired → use `uitoolkit` or `uitoolkit_document` with `action`.
- `uitoolkit_create_button` / `uitoolkit_create_canvas` / `uitoolkit_set_style` → use `uitoolkit` (`action:"add_element"` / `"uss_rule"`) and `uitoolkit_document` (`action:"create"`).

## Common Errors

| Error | Fix |
|-------|-----|
| `SEMANTIC_INVALID` | Invalid `action`, non-`.uss`/`.uxml` extension on `file_write`, invalid enum/template/`elementQueries`, or unsupported Unity version (check `requiredUnityVersion` and [version-gates](reference/version-gates.md)). |
| `TARGET_NOT_FOUND` | Missing file, UXML element name, USS selector, `UIDocument`, or `PanelSettings` → check with `uitoolkit` (`action:"file_find"` / `"inspect_uxml"`) or `uitoolkit_document` (`action:"get_info"`). |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) → [error codes](../../references/protocol-error-codes.md).
