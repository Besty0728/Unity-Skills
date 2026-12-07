# Unity Perception & Scene Query Skill

Read-only scene perception, search, spatial/SQL queries, hygiene diagnostics, and project stack detection (including `AdvisoryRouter` active design docs) through the unified `scene_query` skill. Per-action parameters come from `GET /skills/schema?names=scene_query&wire=v2` (or `&action=<act>` for a single action). Execution, dryRun, and verification rules: root [SKILL.md](../../SKILL.md).

## When to use
- Gathering scene and project context before editing an unfamiliar Unity project
- Detecting render pipeline, UI route, input handling, optional packages, and `activeDesignDocs` (`stack_detect`)
- Auditing scene health, hotspots, conventions, performance hints, tags/layers, or materials
- Searching objects by substring/tag/component (`find`), proximity (`spatial`), or component property predicate (`sql`)

## Rules
- Every action of `scene_query` is `ReadOnly=true` and `SemiAuto`: it executes in every operating mode and surface profile (including Guide and NoSceneAuthoring) with zero mutations.
- `stack_detect` surfaces `installedOptionalPackages` and `activeDesignDocs` from `AdvisoryRouter`; read any returned `*-design` doc before writing code for those packages.
- `context` exports scene hierarchy, components, references, and optional code dependencies (`maxObjects` defaults to 200; use `rootPath` to scope a subtree). For editor selection/Play Mode state, use `editor` (`action:"context"`).
- `sql` rejects unknown `propertyName` (with a closest-name suggestion), invalid `op`, ordering operators on non-numeric members, and non-equality operators on `bool`.
- `find` returns `{success, count, totalMatched, truncated, objects}` (case-insensitive substring match; for regex or layer search use `gameobject` with `action:"find"`).

### scene_query

Unified read-only scene query and perception skill dispatched by required `action` (`find`, `spatial`, `sql`, `analyze`, `summarize`, `context`, `health_check`, `hotspots`, `performance_hints`, `tag_layer_stats`, `stack_detect`, `describe_hierarchy`, `component_stats`, `contract_validate`, `materials`, `script_analyze`). Query `GET /skills/schema?names=scene_query&action=<act>&wire=v2` for exact per-action parameters.

## Actions Overview

| Action | Key Parameters & Notes |
|--------|------------------------|
| `find` | `namePattern`, `tag`, `componentType`, `limit` (default 50); returns `count`, `totalMatched`, `truncated`, `objects` |
| `spatial` | `x/y/z`, `radius` (default 10), `nearObject`, `componentFilter`, `maxResults`/`limit`, `usePhysics` (`true` = `Physics.OverlapSphere`) |
| `sql` | `componentName` (req), `propertyName` (req), `op` (`==`/`!=`/`>`/`<`/`>=`/`<=`/`contains`), `value`, `limit` |
| `analyze` | Combined scene + project pass: summary, stats, health findings, contract validation, stack detection, `suggestedNextSkills` |
| `summarize` | `includeComponentStats` (default `true`), `topComponentsLimit` (default 10) |
| `context` | `maxDepth` (default 10), `maxObjects` (default 200), `rootPath`, `includeValues`, `includeReferences`, `includeCodeDeps` |
| `health_check` | Missing scripts, missing references, duplicate names, empty nodes, deep hierarchy, missing infrastructure |
| `hotspots` | `deepHierarchyThreshold` (8), `largeChildCountThreshold` (25), `maxResults` (20) |
| `performance_hints` | Prioritized hints (shadow lights, non-static renderers, high-poly meshes without LOD, duplicate materials, particles) |
| `tag_layer_stats` | Tag/layer counts, `untaggedCount`, `emptyDefinedLayers` |
| `stack_detect` | Unity version, render pipeline, UI route, input handling, `packages`, `installedOptionalPackages`, `activeDesignDocs`, `projectProfile` |
| `describe_hierarchy` | Compact text tree; `maxDepth` (default 5), `includeInactive`, `maxItemsPerLevel` (20) |
| `component_stats` | `topComponentsLimit` (default 15); component totals and key facility counts |
| `contract_validate` | `requiredRootsJson`, `requiredTagsJson`, `requiredLayersJson`, `requireEventSystemForUi` |
| `materials` | `includeProperties` (default `false`); scene materials grouped by shader |
| `script_analyze` | `scriptName` (req), `includePrivate` (default `false`); public/private fields, properties, methods, Unity callbacks |

**DO NOT** (retired names and hallucinations):
- Legacy `scene_find_objects`, `scene_analyze`, `scene_summarize`, `scene_context`, `scene_health_check`, `scene_find_hotspots`, `scene_performance_hints`, `scene_tag_layer_stats`, `scene_component_stats`, `scene_contract_validate`, `scene_spatial_query`, `scene_materials`, `project_stack_detect`, `hierarchy_describe`, `script_analyze`, `smart_scene_query`, `smart_scene_query_spatial` are retired -> use `scene_query` with `action`.
- Scene diff, dependency analysis, and markdown report export moved to `scene` (`action:"diff"|"dependencies"|"report"`) in [scene](../scene/MODULE.md).
- `perception_analyze`, `perception_scan`, `perception_describe` do not exist.

## Common Errors

| Error | Fix |
|-------|-----|
| `MISSING_PARAM` | Supply `action`, plus `componentName`/`propertyName` on `sql` or `scriptName` on `script_analyze`. |
| `SEMANTIC_INVALID` | Pass a defined tag/component on `find`, a valid `op`/member on `sql`, or a valid `action`. |

Transport codes (`COMPILING`, `RATE_LIMIT`, ...) -> [error codes](../../references/protocol-error-codes.md).
