# Unity Cleaner Skills

Find unused, duplicate and empty assets with `project_validate`. Get exact parameters with `GET /skills/schema?names=project_validate&wire=v2`. See the [validation action reference](../validation/reference/project_validate.md) for cleanup examples.

## When to use
- Reducing project bloat
- Hunting duplicate or orphaned assets
- Auditing before a release

## Cleanup procedure
- Send `{"action":"delete_assets","paths":["Assets/Unused.mat"]}` to `POST /skill/project_validate` to preview asset deletion. Review the response, then send `{"action":"delete_assets","confirmToken":"<token>"}`. The token expires after five minutes.
- `project_validate:delete_assets` and `project_validate:delete_empty_folders` require Bypass or an Allowlist entry.
- `project_validate:fix_scene_scripts` removes missing script components from the scene and requires a standard grant in Approval.

## Cleanup actions

| Skill | Description |
|-|-|
| `project_validate:scan_unused_assets` | Find assets not referenced by others |
| `project_validate:duplicate_files` | Find duplicate files by content hash |
| `project_validate:scene_missing_references` | Find missing scripts/asset references |
| `project_validate:delete_assets` | Delete assets via two-step confirmToken (preview → confirm) |
| `project_validate:asset_usage` | Find what references a specific asset |
| `project_validate:empty_folders` | Find empty folders in the project |
| `project_validate:large_assets` | Find largest assets by file size |
| `project_validate:delete_empty_folders` | Delete all empty folders |
| `project_validate:fix_scene_scripts` | Remove missing script components from GameObjects |
| `project_validate:dependency_tree` | Get dependency tree for an asset |
