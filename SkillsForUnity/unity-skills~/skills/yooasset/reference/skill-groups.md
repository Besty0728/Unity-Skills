# YooAsset Skill Groups

Get exact parameters with `GET /skills/schema?names=yooasset,yooasset_collector,yooasset_report&wire=v2`.

## Environment
| Skill | Purpose |
|-------|---------|
| `yooasset:check_installed` | Probe the package version, `apiLine`, `supportedRange` and the pipeline classes present (works without the package) |

## Build pipeline
| Skill | Purpose |
|-------|---------|
| `yooasset:build` | Build bundles with `ScriptableBuildPipeline` or `RawFileBuildPipeline` |
| `yooasset:simulate_build` | Run the simulate builder for `EditorSimulateMode` (virtual bundles, no files) |
| `yooasset:default_paths` | Return the build output root and the StreamingAssets root |
| `yooasset:config` | Read the saved Builder settings for a package and pipeline |
| `yooasset:set_config` | Save Builder settings as the UI defaults |
| `yooasset:open_builder` | Open the Builder window |
| `yooasset:open_collector` | Open the Collector window |

## YooAsset tools
| Skill | Purpose |
|-------|---------|
| `yooasset:open_reporter` | Open the Reporter window |
| `yooasset:open_debugger` | Open the Debugger window |
| `yooasset_report:open_scanner` | Open the AssetArt Scanner window (2.x only) |
| `yooasset_report:list_scanners` | List AssetArt scanner configurations (2.x only) |
| `yooasset_report:run_scanner` | Run one scanner, optionally saving its report (2.x only) |
| `yooasset_report:run_all_scanners` | Run all scanners, optionally filtered (2.x only) |
| `yooasset_report:import_scanner_config` | Import an AssetArt scanner JSON config (2.x only) |
| `yooasset_report:export_scanner_config` | Export an AssetArt scanner JSON config (2.x only) |

## Runtime validation
| Skill | Purpose |
|-------|---------|
| `yooasset:validate_runtime` | Start an async PlayMode job that initializes `EditorSimulateMode`, optionally loads one asset and checks the downloader |
| `yooasset:validation_result` | Poll the validation job |
| `yooasset:runtime_cleanup` | Remove finished validation jobs; optionally destroy YooAssets or leave Play Mode |

## Collector configuration
| Skill | Purpose |
|-------|---------|
| `yooasset_collector:list_packages` | List the Package, Group and Collector tree |
| `yooasset_collector:rules` | List the registered rule classes |
| `yooasset_collector:create_package` | Create a Package |
| `yooasset_collector:create_group` | Create a Group |
| `yooasset_collector:add_collector` | Add a collector to a Group |
| `yooasset_collector:save` | Persist the collector setting asset |
| `yooasset_collector:settings` | Change global collector settings |
| `yooasset_collector:configure_package` | Change Package name, description and options |
| `yooasset_collector:remove_package` | Remove a Package (delete) |
| `yooasset_collector:configure_group` | Change a Group's name, description, active rule and tags |
| `yooasset_collector:remove_group` | Remove a Group (delete) |
| `yooasset_collector:configure_collector` | Change a collector found by `collectPath` |
| `yooasset_collector:remove_collector` | Remove a collector found by `collectPath` (delete) |

## Build report analysis
| Skill | Purpose |
|-------|---------|
| `yooasset_report:load` | Read the report summary and totals |
| `yooasset_report:bundles` | List bundles with filter, sort and paging |
| `yooasset_report:bundle` | Detail for one bundle, with its dependencies and contents |
| `yooasset_report:assets` | List assets with filter, sort and paging |
| `yooasset_report:asset` | Detail for one asset, by path or address |
| `yooasset_report:dependencies` | Compact bundle and asset dependency graph |
| `yooasset_report:compare` | Compare two reports |
| `yooasset_report:independent_assets` | List assets no main asset references (cleanup candidates) |
