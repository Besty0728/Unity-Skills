# Luban - Design Rules

<!-- version-anchor: pkg=com.focus-creative-games.luban ver=5.1.0 source=github-release repo=focus-creative-games/luban -->

**Version scope:** Luban **`v5.1.0`** (2026-09-10; `v5.0.0` AI-native release 2026-09-07) and **`v4.x`** (`v4.12.0`, 2026-09-07; compatible with `3.x` runtime `Luban.ByteBuf` / `Luban.BeanBase` architecture).

Advisory module. Luban is a config-table code & data generator (`focus-creative-games/luban`); UnitySkills intentionally provides **no** Excel/binary CRUD REST skills — edit schemas/source data and regenerate via the Luban CLI.

## When to use

Load before writing or reviewing any of:
- Config-table runtime loading (`cfg.Tables`, `ByteBuf` binary loader vs `JSONNode` JSON loader)
- Integrating Luban data loading with YooAsset, Addressables, or `Resources`
- Defining or changing schemas (`luban.conf`, `__tables__.xlsx`, `__beans__.xlsx`, `__enums__.xlsx`, XML schema files, Excel/JSON/TSV data tables)
- Working with foreign-key `ref` fields, polymorphic beans, multi-index list tables, table variants (`v5.1.0`), or localization (`l10n`)
- Invoking the Luban CLI generator or migrating legacy Bright (`v2.x`) code to Luban `v3`–`v5`

## Critical Rule Summary

| # | Rule | Why it breaks if violated |
|---|------|---------------------------|
| 1 | **NEVER hand-edit generated C# files** (`Tables.cs`, `cfg.*` table/bean/enum classes). All schema or field changes MUST be made in Luban schema/source files and regenerated via the Luban CLI (`dotnet Luban.dll ...`). | The next Luban generation pass silently overwrites all manual edits and desynchronizes C# deserialization layout from generated `.bytes` / `.json` data, causing corrupt reads or `IndexOutOfRangeException`. |
| 2 | **Keep runtime namespaces on `Luban.*` (`v3+`), NOT legacy `Bright.Serialization` (`v2.x`).** Modern Luban C# targets (`cs-bin` / `cs-simple-json` / `cs-newtonsoft-json`) depend on `Luban.Runtime` (`Luban.ByteBuf`, `Luban.BeanBase`, `Luban.StringUtil`). | Mixing `Bright.Serialization` (Luban 2.x) types with Luban 3.x–5.x generated code fails compilation immediately. |
| 3 | **Instantiate `new cfg.Tables(Func<string, ByteBuf> loader)` (binary) or `Func<string, JSONNode>` (JSON) using preloaded bytes/text.** `Tables` construction is **synchronous** — preload all config assets asynchronously via YooAsset / Addressables first, then pass a dictionary-backed synchronous loader delegate into `new cfg.Tables(file => new ByteBuf(cache[file]))`. | Attempting blocking I/O (`File.ReadAllBytes` on `StreamingAssets` on Android/WebGL) fails on Android APK/AAB and WebGL; calling `WaitForCompletion()` inside the loader deadlocks WebGL. |
| 4 | **Treat generated config objects as immutable read-only data.** Never mutate fields/lists on loaded `cfg.*` rows at runtime. | Multiple gameplay systems share the same cached `Tables` instance; mutating a config bean corrupts global game balance until full reload. |
| 5 | **Use Luban's built-in `ref` validator for foreign keys (`int#ref=item.TbItem`) and read the auto-resolved `Field_Ref` property** instead of manually calling `TbItem.Get(id)` in hot loops. | Luban validates referential integrity at export time (catching broken IDs before Unity even runs) and resolves `*_Ref` pointers once during `Tables` construction (`ResolveRef`). |
| 6 | **Polymorphic beans require a concrete subtype discriminator (`$type` in JSON or concrete subclass name in Excel/XML) and abstract parent declaration.** Switch on concrete subtype (`switch (effect) { case DamageEffect d: ... }`) or `GetTypeId()` rather than inventing string tags. | Missing or misspelled subtype names fail Luban validation or throw during `Deserialize` switch dispatch. |
| 7 | **Map tables (`mode=map`) expose `Get(key)` (throws `KeyNotFoundException` if missing) and `GetOrDefault(key)` (returns `null`).** Use `GetOrDefault` whenever an ID may come from untrusted save data or optional references; use `DataList` / `DataMap` for iteration. | Assuming `Get(key)` returns `null` causes unhandled runtime exceptions. |
| 8 | **Binary (`cs-bin` + `bin`) for production; JSON (`cs-simple-json` + `json`) for debugging/fast diffing.** Match the code target (`-c cs-bin`) and data target (`-d bin`) strictly — never load JSON files with a `cs-bin` `Tables` class or vice versa. | Mismatched code/data targets fail to compile or throw deserialization errors. |
| 9 | **Do not modify Excel/CSV column headers (`##var`, `##type`, `##group`, `##desc`) casually.** Rows prefixed with `##` are schema directives; `##group` filters client (`c`) vs server (`s`) exports. | Removing or shifting `##var`/`##type` rows breaks export; forgetting `-x outputCodeDir=...` or `--target client` exports server-only secrets into client builds. |
| 10 | **Hot-reload / Localization (`l10n`):** Store generated `.bytes` files as Unity `TextAsset`s (`<table_name>.bytes`, matching the `file` string passed to the loader — note Luban omits the `.bytes` extension in the loader callback argument!). | Appending `.bytes` inside the schema or failing to strip/add `.bytes` in the Unity asset key lookup causes `FileNotFound` / null `TextAsset` at startup. |

## Recent Upstream Evolution (`v4.12` -> `v5.0` -> `v5.1`)

- **`v4.12.0` (2026-09-07):** Added **TSV** data source support (`#263`), **collection field indexing & multi-index list-table queries** (`#261`), streaming multi-line structure support (`#262`), and `l10n.textFile.path` matching `table.inputFiles`.
- **`v5.0.0` (2026-09-07, "AI Native"):** Standardized CLI/schema errors with `LubanException` + localized messages, introduced `PipelineScope`, and added native AI tooling outputs (`schema-json`, structured JSON error output) — prefer reading generated `schema-json` / CLI JSON errors over scraping raw Excel binary files when diagnosing table failures.
- **`v5.1.0` (2026-09-10):** Added **table variants** (region/channel/environment table overrides without duplicating entire tables) and tracked exact schema definition source file & sheet for precise validation error reporting.

## Canonical Unity Async Bootstrap Pattern

```csharp
// 1. Preload all config TextAssets asynchronously (YooAsset / Addressables)
//    into Dictionary<string, byte[]> rawTableBytes (key = table name without ".bytes").
// 2. Construct Tables synchronously from preloaded memory buffers:
var tables = new cfg.Tables(fileName => new Luban.ByteBuf(rawTableBytes[fileName]));
```

## Routing to Other Modules

- Async asset preloading for `.bytes` config bundles → [yooasset-design](../yooasset-design/MODULE.md) or [addressables-design](../addressables-design/MODULE.md)
- Loading Luban generated code inside hot-update DLLs → [hybridclr-design](../hybridclr-design/MODULE.md)
- DI registration of `cfg.Tables` as a singleton service → [vcontainer-design](../vcontainer-design/MODULE.md)
