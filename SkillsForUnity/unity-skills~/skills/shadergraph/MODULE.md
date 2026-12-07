# Unity ShaderGraph Skills

Create, inspect, edit (blackboard properties/keywords, nodes, edges), validate, and read target settings of Shader Graph (`.shadergraph`) and Sub Graph (`.shadersubgraph`) assets via the unified `shadergraph` skill. Fetch full action schemas with `GET /skills/schema?names=shadergraph&wire=v2` (or narrow with `&action=node`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Creating `.shadergraph` or `.shadersubgraph` assets
- Inspecting live graph topology (`nodeId`, `slotId`, edges, blackboard properties/keywords, target settings)
- Making constrained blackboard, node, or edge edits on Unity 2022.3+ / Unity 6

## Rules
- **Related modules**: Handwritten HLSL `.shader` files belong to [shader](../shader/MODULE.md). Load [shadergraph-design](../shadergraph-design/MODULE.md) before proposing Shader Graph architecture.
- **Inspect topology first**: Always call `shadergraph(action="inspect", mode="structure", assetPath=...)` before any node or edge edit, and treat its returned `nodeId` and `slotId` values as the only valid identifiers. Re-read `structure` after edits when later steps depend on topology.
- **Confirm supported nodes**: Never invent node types, slot layouts, or setting keys from memory; inspect the runtime-filtered whitelist via `shadergraph(action="inspect", mode="supported_nodes")`. (`AppendVectorNode` is Unity 6 only.)
- **Constrained node editing**:
  - `node(operation="set_defaults")` applies only to **unconnected** input slots; disconnect the edge first if connected.
  - `node(operation="set_settings")` writes only the whitelisted settings returned by `supported_nodes`.
  - A `PropertyNode` binds only an existing blackboard property; create the property first via `blackboard(operation="add_property")`.
  - SubGraph editing is limited to ordinary nodes; `SubGraphOutputNode` structure is not edited here.
- **Template fallback**: Unity 2022.3 (`com.unity.shadergraph@14.0.12`) ships no `GraphTemplates/`, so `create(kind="graph")` falls back to a blank graph (check `creationMode` in the response). Unity 6 may provide package templates (check `inspect(mode="templates")`).
- **Reflection guard**: Internal types target `com.unity.shadergraph` 14.0.x with Unity 6 coverage. If an error reports a reflection or internal type lookup failure, report the version mismatch and stop rather than retrying with different arguments.
- **Operating mode**: `inspect` and `target_settings` are read-only (`SemiAuto`). `create`, `blackboard`, `node`, `edge`, and `validate` are `FullAuto` and require `com.unity.shadergraph` where mutating.

## Pitfalls
- `node_remove` also removes all edges connected to the node.
- Disconnecting an edge (`edge(operation="disconnect")`) requires the exact four-value tuple (`fromNodeId`, `fromSlotId`, `toNodeId`, `toSlotId`) from `inspect(mode="structure")`.

### shadergraph

Unified Shader Graph and Sub Graph authoring, inspection, and constrained editing skill (`action` selects the operation).

## Actions Overview

| Action | Mode | Purpose |
|---|---|---|
| `create` | FullAuto | Create `.shadergraph` (`kind="graph"`, `templateName?`, `templatePath?`) or `.shadersubgraph` (`kind="subgraph"`, `outputType?`, `graphPath?`) at `savePath` |
| `inspect` | SemiAuto (RO) | Read-only inspection by `mode`: `info`, `structure`, `assets`, `templates`, `supported_nodes`, `properties`, or `keywords` |
| `blackboard` | FullAuto | Property/keyword add, update and list via `operation` |
| `blackboard_remove` | NeverInSemi | Remove a property or keyword with `operation`: `remove_property` or `remove_keyword` |
| `node` | FullAuto | Constrained node edits via `operation`: `add`, `move`, `set_defaults`, `set_settings` |
| `node_remove` | NeverInSemi | Remove a node and its connected edges |
| `edge` | FullAuto | Wire slots via `operation`: `connect` or `disconnect` (`fromNodeId`, `fromSlotId`, `toNodeId`, `toSlotId`) |
| `validate` | FullAuto | Validate graph structure and compiled shader errors (`assetPath`, `reimport=true` to force reimport first) |
| `target_settings` | SemiAuto (RO) | Inspect active render pipeline target/subtarget settings (`surfaceType`, `alphaClip`, `twoSided`, `renderFace`, `graphPrecision`, `graphPath`) |

## Workflow
1. Create (`create`) or locate (`inspect(mode="assets")`) the target graph.
2. Inspect topology with `inspect(mode="structure")` and whitelist with `inspect(mode="supported_nodes")`.
3. Create blackboard properties/keywords first (`blackboard`) if needed by `PropertyNode`.
4. Add/move/configure nodes (`node`) and connect/disconnect slots (`edge`) using live `nodeId` and `slotId`.
5. Run `validate(reimport=true)` to confirm clean shader compilation.

## Common Errors

| Error | Trigger and fix |
|---|---|
| `TARGET_NOT_FOUND` | Missing graph asset, `nodeId`, `slotId`, or blackboard property. Re-read `inspect(mode="structure")`. |
| `MISSING_PARAM` | Missing `action`, `operation`, `savePath`, `assetPath`, or edge tuple. Query `GET /skills/schema?names=shadergraph&action=<act>&wire=v2`. |
| `SEMANTIC_INVALID` | Unsupported `nodeType`, non-whitelisted setting, connected slot on `set_defaults`, or missing `com.unity.shadergraph`. |

Transport codes -> [error codes](../../references/protocol-error-codes.md).
