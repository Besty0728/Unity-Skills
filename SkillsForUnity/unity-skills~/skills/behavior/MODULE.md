# Unity Behavior Skills

Unity Behavior (`com.unity.behavior`, validated against 1.0.17): graph asset discovery, agent wiring and blackboard variable access. The package is optional and not a UnitySkills dependency; every skill reaches it through reflection. Parameters come from the schema (`GET /skills/schema?category=Behavior&wire=v2`); execution and dryRun rules: root [SKILL.md](../../SKILL.md).

## When to use
- Wiring NPC or AI decision logic
- Binding behavior graphs to agents
- Reading or writing blackboard variables

## Rules
- If `behavior:check` reports `installed: false`, install with `package:install` (`{"packageName":"com.unity.behavior"}`), wait for the Domain Reload, then call `behavior:check` again. Without the package, every skill returns `MISSING_PACKAGE`.
- Always call `behavior:list_graphs` for a `graphAssetPath`; never guess one.
- Always call `behavior:blackboard` before `behavior:set_blackboard`: variable names are case-sensitive and the declared CLR type decides the accepted value shapes.
- `API_MISMATCH` means the installed package has a different member layout. Do not retry with other arguments; report the version and fall back to the Behavior editor window.
- The asset file holds two objects: `BehaviorAuthoringGraph` (the editing representation, the main asset) and `BehaviorGraph` (the baked runtime graph, a sub-asset). Skills take the file path and resolve the right object. `behavior:assign_graph` returns `RUNTIME_GRAPH_MISSING` for a graph that was never compiled.
- `behavior:create_graph` returns an empty graph apart from the auto-inserted `Start` root. Node editing is not scriptable: use the Behavior editor window (`Window > AI > Behavior`).
- Edit mode vs Play mode: `BehaviorGraphAgent` copies its graph only on `Init()`, which runs in Play mode. In Edit mode `behavior:set_blackboard` with a GameObject writes an agent-level override, reads return the shared asset defaults, and the per-agent values are in `overrides`. In Play mode writes affect only that running agent.
- `graphAssetPath` on `behavior:set_blackboard` changes the shared default for every agent without an override for that variable.
- Out of scope: adding or editing nodes, creating, renaming, retyping or deleting blackboard variables, event channels, subgraph linking, runtime serialization, and agent lifecycle (`Init` / `Start` / `End` / `Restart`). For node-level changes, duplicate a known-good graph with `asset:copy`, or edit the `.asset` YAML with the [yaml-editing](../yaml-editing/MODULE.md) rules.
- Public types (`BehaviorGraphAgent`, `BehaviorGraph`, `BlackboardReference`, `Blackboard`) are stable; authoring types (`BehaviorAuthoringGraph`, `GraphAsset`) are internal to the package and can move in a package upgrade. `behavior:check` lists which types resolved.
- Animator state machines belong to `animator_*`. `component` (`action:"add"`) attaches the component only; `behavior:add_agent` also binds and validates the graph.

## Pitfalls
- Do not invent a `graphAssetPath`: list the graphs first.
- A bad `graphAssetPath` in `behavior:add_agent` is refused before the component is added, so no half-configured agent is left behind.

## Skills Overview

| Skill | Purpose |
|---|---|
| [`behavior:check`](reference/behavior.md#check) | Package availability and resolved types; answers even when the package is missing |
| [`behavior:list_graphs`](reference/behavior.md#list_graphs) | List graph assets with node and variable counts |
| [`behavior:get_info`](reference/behavior.md#get_info) | Node topology and blackboard contract of one graph |
| [`behavior:create_graph`](reference/behavior.md#create_graph) | Create an empty graph and bake its runtime data |
| [`behavior:add_agent`](reference/behavior.md#add_agent) | Add a `BehaviorGraphAgent`, optionally bound to a graph |
| [`behavior:agent`](reference/behavior.md#agent) | Read one agent's bound graph, run state and overrides |
| [`behavior:assign_graph`](reference/behavior.md#assign_graph) | Bind a graph to an existing agent |
| [`behavior:list_agents`](reference/behavior.md#list_agents) | List every agent in the loaded scenes |
| [`behavior:blackboard`](reference/behavior.md#blackboard) | List variables of an asset or an agent |
| [`behavior:set_blackboard`](reference/behavior.md#set_blackboard) | Set a variable on an agent or a graph asset |
