# Unity Optimization Skills

Analyse and optimise project assets and scene objects. Get exact parameters with `GET /skills/schema?names=project_optimize&wire=v2`. See the [action reference](reference/project_optimize.md) for compression, LOD and preview examples.

## When to use
- Reducing build size or batch-compressing assets
- Finding large assets, duplicate materials or overdraw
- Analysing scene polygon and material usage
- Setting static flags or LOD groups

## Rules
- Analysis skills are read-only and run in every mode; the write skills need a grant under Approval.
- Write skills re-import assets or change components, without a dry-run rollback. Check `filter` or `assetType` before a batch run, and review the returned `modified` list.
- No skill here deletes or triggers a domain reload.

## Pitfalls
- `project_optimize:textures` `limit` is a cap on modified textures; 0 (default) means no cap.
- `project_optimize:set_static_flags`: `Everything` and `Nothing` are aliases added by this API, not enum members. `Everything` is the OR of the five non-deprecated members, so `NavigationStatic` and `OffMeshLinkGeneration` must be named explicitly. A flag name that does not resolve fails the whole call.

## Routing
- Profiler metrics → `profiler` module.
- Performance review guidance → the `performance` advisory module.
