# Unity Batch Skills

## When to use
- Operating on many objects at once
- Running or polling long async jobs
- Preview-then-commit bulk edits

The `POST /skills/batch` endpoint, query → preview → execute bulk edits, execution reports and async jobs. Use `GET /skills/schema?names=batch_job,job&wire=v2` for exact parameters. The [root protocol](../../SKILL.md) describes execution and dryRun.

## POST /skills/batch — several skills, one HTTP call

Use `POST /skills/batch` for up to 50 ordered skill steps. Reference an earlier output with `{"$ref":"$0.entityId"}`. `?mode=transactional` rolls back on failure. For the request example, modes, authorization interrupts, or resuming partial results, read the matching section. [HTTP batch reference](../../references/protocol-batch.md)

When a step returns `jobId`, use `GET /jobs/{id}` or its returned `waitUrl`. [Wait for an async job](../../references/protocol-batch.md#wait-for-an-async-job)

## Preview → execute

1. Select with `queryJson` (filters ANDed: `name` substring and `namePattern` .NET regex, case-insensitive unless `caseSensitive:true` or `(?-i)`; `path` / `parentPath` exact, `underPath` any depth; `entityId`, `instanceId`, `tag`, `layer`, `componentType`, `sceneName`, `active`, `isStatic`, `prefabSource`, `includeInactive` (false), `limit` (500)); `batch_job:query_objects` shows what matches. A `limit` cut shows as `truncated:true` with the full `totalMatched` (`count` stops at `limit`); previews return both and cover only `limit` matches.
2. Preview with a `batch_job` preview action or a fixer (`project_validate:preview_fix_missing_scripts`, `project_validate:standardize_naming`, `project_optimize:set_render_layer`, `project_optimize:replace_material`, `project_validate:cleanup_temp`). Previews are read-only and return `{confirmToken, kind, summary, riskLevel, targetCount, executableCount, skipCount, totalMatched, truncated, sampleChanges: [{targetPath, action, before, after}], skipReasons}`.
3. Review samples and risk (execution may delete or modify many objects), then `batch_job:execute(confirmToken)`. The token is single-use and expires after an hour: preview again. Large runs return a `jobId`; the report (`batch_job:report`) lists failures, and `batch_job:retry_failed(reportId)` reruns only those.

Under the `guide` surface profile previews still work but carry `surfaceExclusion`; `batch_job:execute` then returns `SURFACE_EXCLUDED` without consuming the token.

## Skills Overview
- Query: `batch_job:query_objects`, `batch_job:query_components`, `batch_job:query_assets` (type/folder/name regex/label).
- Preview: `batch_job:preview_rename` (prefix/suffix/replace/regex_replace), `batch_job:preview_set_property`, `batch_job:preview_replace_material`, plus the fixers above; `project_validate:validate_scene_objects` only reports (missing scripts/references, duplicate names, empty objects).
- Execute and reports: `batch_job:execute`, `batch_job:retry_failed`, `batch_job:report`, `batch_job:report_list`.
- Jobs: `job:status`, `job:progress`, `job:logs`, `job:list`, `job:wait`, `job:cancel`.
- Fixers (preview and execute through `batch_job:execute`): `project_validate:preview_fix_missing_scripts`, `project_validate:standardize_naming`, `project_optimize:set_render_layer`, `project_optimize:replace_material`, `project_validate:cleanup_temp`.

For examples and return shapes, read the matching action section. [Object query](reference/batch_job.md#query_objects) · [Batch actions](reference/batch_job.md) · [Job actions](reference/job.md)

**DO NOT** (common hallucinations):
- `batch_job:execute` cannot run without a `confirmToken` from a preview or fixer call
- `batch_run` does not exist → use `batch_job:execute(confirmToken)`
- `job_poll` / `job_result` do not exist → use `GET /jobs/{id}` (or `job:status`) for state; `job:status`'s `resultHint` names the skill that returns a large result
- `batch_delete` / `batch_move` do not exist → use the `asset` skill for asset-level operations

**Elsewhere**: asset bulk move/copy/delete → `asset`; workflow session undo → `workflow:session_undo`.
