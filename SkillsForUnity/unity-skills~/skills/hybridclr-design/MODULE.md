# HybridCLR - Design Rules

<!-- version-anchor: pkg=com.code-philosophy.hybridclr ver=9.2.0 source=github-tag repo=focus-creative-games/hybridclr_unity -->

**Version scope:** HybridCLR **8.12–8.15** and **9.0–9.2**. For 9.2, the installer lists Unity 2022.3, 6000.0 and 6000.3. Check the installed version and `apiLine` with `hybridclr:status` before editing settings or build scripts.

[Upstream 9.2 source and release notes](https://github.com/focus-creative-games/hybridclr_unity/tree/v9.2.0)

## When to use

Load before writing or reviewing any of:
- Runtime hot-update bootstrap (`RuntimeApi.LoadMetadataForAOTAssembly`, `Assembly.Load`, `HomologousImageMode`)
- AOT generic sharing, `AOTGenericReferences.cs` / `PatchedAOTAssemblyList`, and `link.xml` code-stripping prevention
- Editor build scripts referencing `HybridCLRSettings`, `SettingsUtil`, `PrebuildCommand`, or `CompileDllCommand`
- Hot-update `MonoBehaviour` / ScriptableObject asset loading with YooAsset or Addressables
- `[MonoPInvokeCallback]` / ReversePInvoke wrappers or Obfuz v4 integration (`obfuz4hybridclr`)

## Version Difference Matrix (8.12–8.15 and 9.0–9.2)

| Area | HybridCLR 8.12.0 – 8.15.0 | HybridCLR 9.0.0 – 9.2.0 |
|------|---------------------------|-------------------------|
| Supported Unity baseline | Unity 2019.4 – Unity 6 (incl. 6000.5) | **Unity 2022.3 LTS+ & Unity 6 LTS** (dropped 2019/2020/2021 and non-LTS 6000.5) |
| Editor root namespace | `HybridCLR.Editor.*` (`HybridCLR.Editor.Settings`, `HybridCLR.Editor.Commands`) | **`HybridCLR.*`** (`HybridCLR.Settings`, `HybridCLR.Commands`, `HybridCLR.SettingsUtil`) |
| `HybridCLRSettings` class | `ScriptableObject` with static `HybridCLRSettings.Instance` / `LoadOrCreate()` | **`ScriptableSingleton<HybridCLRSettings>`** (`HybridCLRSettings.instance`; `[FilePath("ProjectSettings/HybridCLRSettings.asset")]`) |
| Removed settings fields | `hotUpdateDllCompileOutputRootDir`, `strippedAOTDllOutputRootDir`, `patchAOTAssemblies` exist | **Removed in 9.0.0** — do not access these fields on 9.x; query paths via `SettingsUtil` (`Library/HybridCLR` / `HybridCLRData` conventions) |
| New settings field | Absent | `linkPreserveLevel` (`LinkPreserveLevel.PreserveAllOfDeclaringType` default vs `PreserveExactMember`) |
| Default generated output paths | `Assets/HybridCLRGenerate/link.xml` & `AOTGenericReferences.cs` | **`Assets/HybridCLR/Generate/link.xml`** & **`AOTGenericReferences.cs`** |
| `extern` methods in hot-update DLLs | Supported | **Removed in 9.0.0** — move P/Invoke `extern` declarations into AOT assemblies |
| `9.1.0` highlights | — | Exported type support, arm64 MonoHook ±128 MB jump fix (`#71`), DLL parser bounds checks, multicast delegate buffer reuse |
| Interpreter profiling | — | Since 9.2, `HybridCLRSettings.instance.enableInterpreterProfiler` defaults to false. Enabling it sets `HYBRIDCLR_ENABLE_INTERPRETER_PROFILER` to 1 in generated IL2CPP code. |
| macOS Unity 6000.3 installer | — | Since 9.2, uses the Editor’s shared `Resources/Scripting/il2cpp` toolchain. |

## Critical Rule Summary

| # | Rule | Why it breaks if violated |
|---|------|---------------------------|
| 1 | **Strict runtime boot order:** (1) download/fetch AOT metadata DLLs + hot-update DLLs (e.g., via YooAsset / Addressables) -> (2) call `RuntimeApi.LoadMetadataForAOTAssembly(dllBytes, HomologousImageMode.SuperSet)` for every DLL in `AOTGenericReferences.PatchedAOTAssemblyList` **before** running hot-update generic code -> (3) `Assembly.Load(hotUpdateBytes)` in dependency order -> (4) load hot-update prefabs/scenes. | Running hot-update generics before loading supplementary metadata throws `ExecutionEngineException` (AOT generic sharing miss) on IL2CPP builds; loading prefabs before `Assembly.Load` leaves scripts as Missing Script. |
| 2 | **Never call `Assembly.Load` for hot-update DLLs inside the Unity Editor (`#if !UNITY_EDITOR`).** In Editor Play Mode, hot-update assemblies are already compiled and loaded into `AppDomain.CurrentDomain`. | Calling `Assembly.Load` in Editor creates duplicate types with the same full name, breaking `GetComponent<T>()`, serialization, and static state. |
| 3 | **Never write `extern` P/Invoke methods inside hot-update assemblies (9.0+ hard removal).** Place `[DllImport]` / `extern` wrappers in an AOT assembly and call them from hot-update C#. | Fails at runtime / load on HybridCLR 9.0.0+. |
| 4 | **Always run `Generate/All` before building an IL2CPP Player**, and never hand-edit generated `AOTGenericReferences.cs` or `link.xml` (put custom preserve rules in a separate `Assets/link.xml`). | Stale `MethodBridge.cpp`, `ReversePInvokeWrapper`, or `link.xml` causes missing method-bridge crashes or IL2CPP code stripping of AOT types referenced only by hot-update code. |
| 5 | **Use `PatchedAOTAssemblyList` from stripped AOT DLLs (`AssembliesPostIl2CppStrip/<Target>/`), NOT raw Editor `Managed/` DLLs.** | Stripped AOT metadata matches the exact IL2CPP player build; raw unstripped DLLs mismatch metadata tokens or bloat downloads. |
| 6 | **Never ship hot-update `.dll` files as plain `.dll` inside `Assets/` or `Resources/`.** Rename to `.dll.bytes` (e.g., `HotUpdate.dll.bytes`) when packaging into YooAsset / Addressables bundles. | Unity imports `.dll` files in `Assets/` as managed plugins and compiles them into the AOT player, defeating hot-update isolation. |
| 7 | **MonoBehaviour hot-update scripts attached to prefabs/scenes must live in assemblies listed in `HybridCLRSettings.hotUpdateAssemblies` (or `hotUpdateAssemblyDefinitions`)**, and the containing prefab/scene must be loaded from an asset bundle **after** `Assembly.Load` — never bundled into initial `Resources/` or startup AOT scenes. | Startup AOT scenes deserialize before hot-update DLLs load, permanently losing script references. |
| 8 | **Check `LoadImageErrorCode.OK` on every `LoadMetadataForAOTAssembly` call** (`HomologousImageMode.SuperSet` is the standard default; `Consistent` requires exact DLL identity). | Ignoring non-OK error codes silently leaves AOT metadata unloaded until a distant generic call crashes. |
| 9 | **Do not let IL2CPP strip types needed by future hot-update releases.** Reference critical AOT generic instantiations or preserve them via your own `link.xml` (`preserve="all"` or `LinkPreserveLevel.PreserveAllOfDeclaringType` in 9.x). | AOT builds cannot add brand-new non-shared native types/bridges after shipping; only interpreter-supported generics work via supplementary metadata. |
| 10 | **Obfuz v4 (`obfuz4hybridclr`) requires HybridCLR 9.0.0+.** Remove duplicate `dnlib.dll` from local HybridCLR package (both packages ship `dnlib`), and replace `PrebuildCommand.GenerateAll()` / `HybridCLR/Generate/All` with `HybridCLR/ObfuzExtension/GenerateAll`. | Leaving both `dnlib.dll` files breaks compilation; running stock `GenerateAll` bypasses obfuscated AOT metadata mapping. |

## Anti-Hallucination Pitfalls

- Do **not** assume `HybridCLR.Editor.Settings.HybridCLRSettings.Instance` exists on 9.x — use `SettingsUtil.HybridCLRSettings` or `HybridCLR.Settings.HybridCLRSettings.instance`.
- Do **not** read `HybridCLRSettings.patchAOTAssemblies` on 9.x — that field was removed in 9.0.0; read `AOTGenericReferences.PatchedAOTAssemblyList` instead.
- Do **not** mix `HybridCLR/Generate/All` with `ScriptableBuildPipeline` / YooAsset / Addressables bundle builds in the wrong order: compile hot-update DLLs for the exact `BuildTarget` -> copy as `.dll.bytes` into collector/addressables folder -> build asset bundles.
- Do **not** forget `[ReversePInvokeWrapperGeneration(maxCount)]` on static `[MonoPInvokeCallback]` callbacks defined inside hot-update assemblies (required for Lua/native-SDK C callbacks).

## Routing to Other Modules

- Hot-update bundle delivery & manifest flow → [yooasset-design](../yooasset-design/MODULE.md) or [addressables-design](../addressables-design/MODULE.md)
- Assembly boundary splits (AOT vs HotUpdate `.asmdef`) → [asmdef](../asmdef/MODULE.md)
- Editor pre-build orchestration skills → [hybridclr](../hybridclr/MODULE.md)
