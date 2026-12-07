# Addressables - Design Rules

<!-- version-anchor: pkg=com.unity.addressables ver=5.0.0 source=unity-registry -->

**Version scope:** Addressables **1.22.3–1.29.0** (Unity 2022.3 LTS), **2.9.1–2.11.2** (Unity 6000.0+), and **3.x / 4.x / 5.0.0** (Unity 6000.0+ modern line).

Advisory module. Base runtime rules are source-anchored to `com.unity.addressables@1.22.3` and `@2.9.1`; the 3.x–5.0.0 delta table tracks the Unity 6 package evolution through `5.0.0` (2026-11-24). Always verify the installed version via the `addressables` check-installed skill or `Packages/manifest.json` before choosing version-gated APIs.

## When to use

Load before writing or reviewing any of:
- `Addressables.InitializeAsync()` / `LoadContentCatalogAsync()` bootstrap code
- `LoadAssetAsync<T>` / `LoadAssetsAsync<T>` / `InstantiateAsync` and handle release ownership
- `LoadSceneAsync` / `UnloadSceneAsync` (especially `SceneReleaseMode` on 2.x+)
- `CheckForCatalogUpdates` -> `UpdateCatalogs` -> `CleanBundleCache` patch flow
- `GetDownloadSizeAsync` / `DownloadDependenciesAsync` / `ClearDependencyCacheAsync`
- `AssetReference` / `AssetReferenceT<T>` field declarations and load/release
- `ToAwaitable()` / `CancellationToken` integration (4.x+) or Content Directories builds (4.x/5.0)
- Migration across 1.x (2022.3 LTS) -> 2.x -> 3.x/4.x/5.x (Unity 6)

## Version Difference Matrix (1.x -> 2.x -> 3.x–5.0)

| Area | 1.22.3–1.29.0 (2022.3 LTS) | 2.9.1–2.11.2 (Unity 6) | 3.x / 4.x / 5.0.0 (Unity 6) |
|------|----------------------------|------------------------|-----------------------------|
| Non-Async APIs (`LoadAsset`, `Instantiate`, `LoadScene`, ...) | `[Obsolete]` warning | **Removed** (compile error) | **Removed** |
| Multi-key overloads | `IList<object>` | `IEnumerable` (breaking) | `IEnumerable` |
| `SceneReleaseMode` on `LoadSceneAsync` | Absent | **New** (default `ReleaseSceneWhenSceneUnloaded`) | Present |
| `UpdateCatalogs(bool autoCleanBundleCache, ...)` | Absent | **New** | Present |
| `LegacyResources*` & `DiagnosticEvent*` / `RegisterDiagnosticCallback` | Present (`[Obsolete]`) | **Removed** | **Removed** |
| `Addressables.WarnOnAddressablesUsageOutsidePlaymode` | Absent | Absent | **New in 3.0.0** — warns on EditMode Addressables loads |
| `handle.ToAwaitable([CancellationToken \| MonoBehaviour])` & direct `await handle` | Absent (use `.Task`) | Absent (use `.Task`) | **New in 4.0+**: throws `AsyncOperationHandleException` on failure (unlike `.Task` returning `null`); canceling token **auto-releases** the handle! |
| **Content Directories** backend (per-asset artifacts vs AssetBundles) | Absent | Absent | **New in 4.0 / full in 5.0.0**: local builds only (remote/CDN still uses AssetBundles); single `AddressableRootAsset` O(1) lookup (`4.0.2+`); convert schemas via Groups context menu + clear build cache |
| Binary catalog & content-state compatibility | JSON catalog | `BinaryCatalogInitializationData` | **4.0+** fixed `.NET` corelib type names (`mscorlib`/`System.Private.CoreLib`) -> **Clean Build required**; **5.0** invalidates old `addressables_content_state.bin` |

## Critical Rule Summary

| # | Rule | Version | Source anchor |
|---|------|---------|---------------|
| 1 | Never call non-Async variants (`LoadAsset`, `Instantiate`, `LoadScene`, `UnloadScene`, `GetDownloadSize`, `DownloadDependencies`, `Initialize`, `LoadContentCatalog`) — `[Obsolete]` in 1.x, **removed** in 2.x+. | All | `Addressables.cs:1.22.3:862-2226` |
| 2 | Every `AsyncOperationHandle` returned by Load/Instantiate **must** be released via `Addressables.Release(handle)` (or `ReleaseInstance`). Unreleased handles pin AssetBundles indefinitely, even across scene unloads. | All | `AsyncOperationHandle.cs:2.9.1:178-203` |
| 3 | `WaitForCompletion()` blocks the main thread and **throws on WebGL**. Never use on production hot paths; prefer `await handle.ToAwaitable(destroyCancellationToken)` (4.x+) or `await handle.Task` / `Completed` event (1.x–3.x). | All | `AsyncOperationHandle.cs:2.9.1:178-203` |
| 4 | On **4.x/5.x**, `await handle` / `handle.ToAwaitable()` **throws `AsyncOperationHandleException`** on load failure (unlike `handle.Task`, which resolves to `null`/`default`), and `ToAwaitable(CancellationToken)` **auto-releases the handle on cancellation** — do not double-release in a `catch (OperationCanceledException)` block. | 4.x–5.x | Addressables 4.0–5.0 release notes |
| 5 | `LoadSceneAsync` (2.x+) adds `SceneReleaseMode` (default `ReleaseSceneWhenSceneUnloaded`). Pass `OnlyReleaseSceneOnHandleRelease` when an additive scene's bundle must outlive a Single-mode scene load. | 2.x–5.x | `ISceneProvider.cs:2.9.1:14-26`, `Addressables.cs:2.9.1:1914` |
| 6 | Multi-key overloads take `IEnumerable` (2.x+), not `IList<object>` (1.x). Pass `string[]` or `IEnumerable<object>` for cross-version code. | 2.x–5.x | `Addressables.cs:2.9.1:1148,1566,1636` |
| 7 | `AssetReference.LoadAssetAsync<T>()` must be released via `assetRef.ReleaseAsset()`, **never** `Addressables.Release(handle)`. Mixing both causes double-release exceptions. | All | `AssetReference.cs:1.22.3:44-46` |
| 8 | Catalog patch flow is strictly ordered: `CheckForCatalogUpdates -> UpdateCatalogs`. On 2.x+, `UpdateCatalogs(autoCleanBundleCache: true, ...)` cleans stale bundles in one step. | All | `Addressables.cs:2.9.1:2092-2147` |
| 9 | On **3.x+**, EditMode scripts loading Addressables trigger warnings unless `Addressables.WarnOnAddressablesUsageOutsidePlaymode` is intentionally handled; prefer `AssetDatabase` in Editor tooling. | 3.x–5.x | Addressables 3.0.0 release notes |
| 10 | On **4.x/5.x Content Directories**, only **local** player builds are supported (remote CDN groups must stay AssetBundle-backed). After major upgrades (3.x -> 4.x/5.x), clear build cache and rebuild a fresh `addressables_content_state.bin`. | 4.x–5.x | Addressables 4.0/5.0 release notes |

## Sub-doc Routing

| Sub-doc | When to read |
|---------|--------------|
| [INIT.md](INIT.md) | `InitializeAsync`, `LoadContentCatalogAsync`, catalog order, `autoReleaseHandle` |
| [HANDLES.md](HANDLES.md) | `AsyncOperationHandle<T>` lifecycle, `Completed`, `WaitForCompletion`, ref-counting |
| [LOADING.md](LOADING.md) | `LoadAssetAsync`, `LoadAssetsAsync` (1.x vs 2.x+ overloads), `MergeMode`, `InstantiateAsync`, `ReleaseInstance` |
| [SCENE.md](SCENE.md) | `LoadSceneAsync` / `UnloadSceneAsync` / `SceneInstance.ActivateAsync` / `SceneReleaseMode` |
| [UPDATE.md](UPDATE.md) | `CheckForCatalogUpdates -> UpdateCatalogs`, `autoCleanBundleCache`, `CleanBundleCache` |
| [DOWNLOAD.md](DOWNLOAD.md) | `GetDownloadSizeAsync`, `DownloadDependenciesAsync`, `ClearDependencyCacheAsync`, `DownloadStatus` |
| [ASSETREF.md](ASSETREF.md) | `AssetReference` / `AssetReferenceT<T>`, `OperationHandle`, `ReleaseAsset`, `IsDone` guard |
| [PITFALLS.md](PITFALLS.md) | 30 concrete hallucination pitfalls + legacy 1.x -> 2.x migration table |

## Routing to Other Modules

- Asmdef layout → [asmdef](../asmdef/MODULE.md) · Async orchestration → [async](../async/MODULE.md) · Architecture (Addressables vs YooAsset) → [architecture](../architecture/MODULE.md) · Performance → [performance](../performance/MODULE.md) · Hot-update assembly loading → [hybridclr-design](../hybridclr-design/MODULE.md)

When in doubt, read the cited sub-doc or installed package source — not memory.
