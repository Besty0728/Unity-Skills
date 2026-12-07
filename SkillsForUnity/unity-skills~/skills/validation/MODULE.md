# Unity Validation Skills

Find missing scripts and references, unused assets, oversized textures, shader errors and other project problems. Get exact parameters with `GET /skills/schema?names=project_validate&wire=v2` and send `action` in the body of `POST /skill/project_validate`. See the [action reference](reference/project_validate.md).

## When to use
- Checking broken or missing references
- Validating scene or project integrity
- Cleaning up before a build

## Rules
- Analysis skills are read-only. `project_validate:fix_missing_scripts` and `project_validate:check_empty_folders` delete when `dryRun=false`; both default to `dryRun=true`, so preview first.
- Compile errors belong to `debug:compile_check` in the [debug](../debug/MODULE.md) module.
- Preview an explicit asset deletion with `project_validate:delete_assets`. Review the [asset cleanup procedure](../cleaner/MODULE.md) before sending its confirmation token.

## Batch repair

`project_validate:validate_scene_objects` only reports issues. Other actions below return a preview token to pass to `batch_job:execute`.

| Skill | Description |
|-------|-------------|
| `project_validate:validate_scene_objects` | Analyze scene objects for missing scripts, missing references, duplicate names and empty objects |
| `project_validate:preview_fix_missing_scripts` | Preview batch removal of missing scripts |
| `project_validate:cleanup_temp` | Preview deleting temporary helper objects by common temp-name patterns |
| `project_validate:standardize_naming` | Preview standardizing names by trimming whitespace and normalizing separators |
| `project_optimize:set_render_layer` | Preview setting GameObject layers in batch |
| `project_optimize:replace_material` | Preview replacing materials in batch |

## Workflow

1. Run `project_validate:check_all` and `project_validate:missing_scripts` to see what is broken.
2. Preview a fix: `POST /skill/project_validate?expectProject=<project>` with `{"action":"fix_missing_scripts","dryRun":true}`.
3. After reviewing the preview, send `{"action":"fix_missing_scripts","dryRun":false}` through the required write permission.
