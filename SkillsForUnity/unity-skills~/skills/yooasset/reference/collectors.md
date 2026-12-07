# YooAsset Collector Configuration

A Collector configuration is a tree of Packages, then Groups, then Collectors. The collector skills edit that tree.

## Rules

- Rule names are class names, not display names. Run `yooasset_collector:rules` to get valid values, such as `EnableGroup`, `AddressByFileName`, `PackDirectory`, `CollectAll` and `NormalIgnoreRule`.
- `yooasset_collector:add_collector` checks `collectPath` with `AssetDatabase.LoadAssetAtPath`. The path must start with `Assets/`. Absolute paths and `../` paths fail.
- Create skills mark the setting dirty. Modify and remove skills take `save=true` by default. For bulk edits pass `save=false`, then finish with `yooasset_collector:save`.
- `yooasset_collector:save` writes the setting asset: `AssetBundleCollectorSetting.asset` on 2.x, `BundleCollectorSetting.asset` on 3.x. Its `fixErrors=true` default repairs dangling rule references with `FixFile()`.
- `yooasset_collector:create_package` fails on a duplicate name unless `allowDuplicate=true`.
- `yooasset_collector:configure_collector` finds the collector by `collectPath`. `yooasset_collector:remove_collector` does the same.
- `yooasset_collector:remove_package`, `yooasset_collector:remove_group` and `yooasset_collector:remove_collector` are delete operations. Approval and Auto refuse them.
- `yooasset:open_builder` and `yooasset:open_collector` open the window of the matching line (`AssetBundle Builder` or `Bundle Builder`, `AssetBundle Collector` or `Bundle Collector`).

## Skills

| Skill | Purpose |
|-------|---------|
| `yooasset_collector:list_packages` | List the Packages, Groups and Collectors tree (`verbose=true` for full detail) |
| `yooasset_collector:rules` | List registered Active, Address, Pack, Filter and Ignore rule classes |
| `yooasset_collector:create_package` | Create a Collector Package |
| `yooasset_collector:create_group` | Create a Group in a Package |
| `yooasset_collector:add_collector` | Add a collector to a Group |
| `yooasset_collector:save` | Persist the collector setting asset |
| `yooasset_collector:settings` | Change global collector settings |
| `yooasset_collector:configure_package` | Rename or describe a Package and set Package options |
| `yooasset_collector:remove_package` | Remove a Package (delete) |
| `yooasset_collector:configure_group` | Rename or describe a Group and change its active rule and tags |
| `yooasset_collector:remove_group` | Remove a Group (delete) |
| `yooasset_collector:configure_collector` | Change a collector found by `collectPath` |
| `yooasset_collector:remove_collector` | Remove a collector found by `collectPath` (delete) |
| `yooasset:open_collector` | Open the Collector window |
