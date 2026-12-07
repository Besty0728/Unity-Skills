# YooAsset - Design Rules

<!-- version-anchor: pkg=com.tuyoogame.yooasset ver=3.0.7 source=github-release repo=tuyoogame/YooAsset -->

**Version scope:** YooAsset **3.x** primary (`3.0.4`–`3.0.7`, plugin range `[3.0.4,3.1.0-0)`) with **2.3.x LTS** compatibility (`2.3.15`–`2.3.19`, plugin range `[2.3.15,2.4.0-0)`).

Advisory module. Distilled from YooAsset **3.0.7** (2026-10-30, `yoo3` branch) and **2.3.18 / 2.3.19** (`yoo2` branch) sources under `Assets/YooAsset/`.

> **Version gate**: Always check the project's installed YooAsset line first (via the `yooasset` install-check skill or `Packages/manifest.json`). On **3.0.4+**, emit **3.x** APIs directly (`InitializePackageAsync`, `LoadPackageManifestAsync`, `EOperationStatus.Succeeded`, `Bundle*` Editor types, explicit `ResourcePackage` handles); do **not** rely on `YOOASSET_LEGACY_API`. On **2.3.x LTS**, translate using the 2.3.x delta column below. For the full 2.x-to-3.x symbol map, read [V3.md](V3.md).

## When to use

Load before writing or reviewing:
- `YooAssets.Initialize()` / `CreatePackage()` / `Destroy()` / `RemovePackage()` bootstrap code
- `ResourcePackage.InitializePackageAsync(...)` (3.x) or `InitializeAsync(...)` (2.x) across all 5 `EPlayMode` variants
- `LoadAssetSync/Async`, `LoadSubAssetsAsync`, `LoadAllAssetsAsync`, `LoadBundleFileAsync` (3.x) / `LoadRawFileAsync` (2.x), `LoadSceneAsync`, and Handle release
- Patch flow (`RequestPackageVersionAsync -> LoadPackageManifestAsync -> CreateResourceDownloader -> StartDownload`), `FileSystemParameters`, `IRemoteService`, and Editor `BundleBuilder` / `BundleCollector` / `BuildReport`

## Critical Rule Summary (3.x Primary + 2.3.x LTS Delta)

| # | Rule (YooAsset 3.0.4–3.0.7) | 2.3.x LTS Delta | Anchor |
|---|-----------------------------|-----------------|--------|
| 1 | Call `YooAssets.Initialize()` once before `CreatePackage()`. Gate with `YooAssets.IsInitialized`; calling twice **throws `InvalidOperationException`** (and `Create/Get/ContainsPackage` before init throws). Never destroy the `DontDestroyOnLoad` driver object. | `YooAssets.Initialized`; double init only logs a warning. | `Runtime/YooAssets.cs` |
| 2 | Always hold explicit `ResourcePackage` references. Default-package shortcuts (`SetDefaultPackage`, `YooAssets.LoadAssetAsync`, `YooAssetsExtension.cs`) were **removed** in 3.x. | Static shortcuts exist, but prefer explicit `ResourcePackage`. | `Runtime/YooAssets.cs` |
| 3 | `package.InitializePackageAsync(InitializePackageOptions)` infers play mode from the concrete `*Options` subclass (`EditorSimulateModeOptions`, `OfflinePlayModeOptions`, `HostPlayModeOptions`, `WebPlayModeOptions`, `CustomPlayModeOptions`). `EditorSimulateMode` is `UNITY_EDITOR` only; `WebPlayMode` is `UNITY_WEBGL` only. | `InitializeAsync(InitializeParameters)` with `*ModeParameters`. | `ResourcePackage.cs:91` |
| 4 | Every handle (`AssetHandle`, `SubAssetsHandle`, `AllAssetsHandle`, `BundleFileHandle`, `SceneHandle`) **must** be released via `Release()` or `Dispose()`. Unreleased handles pin bundles even with `AutoUnloadBundleWhenUnused = true`. | `RawFileHandle` instead of `BundleFileHandle`. | `HandleBase.cs` |
| 5 | `LoadAssetSync/Async` rejects `Behaviour`-derived and non-`UnityEngine.Object` types in DEBUG builds; treat as architectural. Check `AssetInfo.IsValid` and `package.IsLocationValid(loc)`. | Inverted: `!AssetInfo.IsInvalid`, `CheckLocationValid(loc)`. | `ResourcePackage.cs` |
| 6 | Check `op.Status == EOperationStatus.Succeeded` and `handle.Error`. | `EOperationStatus.Succeed`; `handle.LastError`. | `OperationSystem/` |
| 7 | Patch flow order: `InitializePackageAsync -> RequestPackageVersionAsync() -> LoadPackageManifestAsync(new LoadPackageManifestOptions(ver, timeout)) -> CreateResourceDownloader(new ResourceDownloaderOptions(max, retry)) -> StartDownload()`. Call `UnloadAllAssetsAsync()` before reloading a manifest. | `UpdatePackageManifestAsync(ver)` -> `CreateResourceDownloader(max, retry)` -> `BeginDownload()`. No `UpdatePackageVersionOperation` exists. | `ResourcePackage.cs` |
| 8 | Downloader notifications in 3.x are C# **events** (`DownloadCompleted`, `DownloadProgressChanged`, `DownloadError`, `DownloadFileStarted`) subscribed with `+=` before `StartDownload()`. | Single-slot delegate fields (`DownloadFinishCallback = ...`; never `+=`). | `DownloaderOperation.cs` |
| 9 | Teardown: `await package.DestroyPackageAsync()`, then `YooAssets.RemovePackage(package.PackageName)` (throws if `InitializeStatus != None`). | `package.DestroyAsync()`, then `RemovePackage(package)` (`bool`). | `Runtime/YooAssets.cs` |
| 10 | Multi-client cache isolation (3.0.5+): pass an explicit `packageRoot` to file-system factories (`CreateDefaultSandboxFileSystemParameters` / `Builtin`). `SetFileSystemInstanceId` (3.0.4) was **removed** in 3.0.5. | `UNPACK_FILE_SYSTEM_ROOT` / custom root (2.3.18+). | `CHANGELOG.md` |
| 11 | Editor types in 3.x drop `Asset` (`BundleBuilderHelper`, `BundleBuilderSetting`, `BundleCollectorSettingData`, `EditorAssetInfo`, `FileCrc`, `AssetGuid`, `IndependentAssets`). **AssetArt Scanner/Reporter were deleted.** | `AssetBundle*`, `FileCRC`, `AssetGUID`, `IndependAssets`; AssetArt exists. | [V3.md](V3.md) |

## Sub-doc Routing

| Sub-doc | When to read |
|---------|--------------|
| [V3.md](V3.md) | **Read first on 3.x** for the complete 2.x-to-3.x rename map, removed features, 3.0.5–3.0.7 updates, and Editor traps |
| [INIT.md](INIT.md) | Bootstrap lifecycle, driver GameObject, `OperationSystem` loop (translate 2.x names via `V3.md`) |
| [PLAYMODE.md](PLAYMODE.md) | All 5 `EPlayMode` topologies, platform `#if` guards, and runtime dispatch |
| [HANDLES.md](HANDLES.md) | `HandleBase`, `Instantiate*`, reference counting, `AutoUnloadBundleWhenUnused` |
| [LOADING.md](LOADING.md) | `LoadAsset` / `SubAssets` / `AllAssets` / `BundleFile` (`RawFile`) / `LoadScene` overloads |
| [UPDATE.md](UPDATE.md) | Version request, manifest load, prefetch, downloader callbacks, pause/resume/cancel |
| [FILESYSTEM.md](FILESYSTEM.md) | `FileSystemParameters`, factories, `IRemoteService` (`IRemoteServices`), decryption |
| [BUILD.md](BUILD.md) | Scriptable/Raw/Simulate build pipelines, Collector rules, `BuildParameters` |
| [PITFALLS.md](PITFALLS.md) | 30 concrete hallucination pitfalls + legacy migration traps |

## Routing to Other Modules

- Asmdef → [asmdef](../asmdef/MODULE.md) · Async → [async](../async/MODULE.md) · Architecture → [architecture](../architecture/MODULE.md) · Performance → [performance](../performance/MODULE.md) · Hot-update DLL boot → [hybridclr-design](../hybridclr-design/MODULE.md)

## Recent Version History

- **3.0.7** (2026-10-30): Worker-thread cache verification (6–8× faster); `IDownloadRequest.IsDone` side-effect-free + `UpdateRequest()`, removed `IDownloadBackend.Update()`; complete progress reporting (`#773`).
- **3.0.6** (2026-09-18): `WebPreloadStrategy`, `CustomAsyncOperation`, `UnloadAllAssetsOptions.shouldWaitUnloadUnused`, `BuildParameters.EnableAssetPathValidation`, `YooAsset.Custom[.Editor]` friend assemblies; **removed `AsyncOperationBase.InternalAbort()`** (use `InternalDispose()`).
- **3.0.5** (2026-07-20): **Removed `SetFileSystemInstanceId/GetFileSystemInstanceId`**; use explicit `packageRoot`.
- **2.3.19** (2026-06-02) / **2.3.18** (2025-12-04): Latest 2.x LTS line (`2.3.17` fixed CRC validation bug; `2.3.16` removed downloader `timeout` param & required `IFilterRule.FindAssetType`; `2.3.15` bumped manifest binary format).

When in doubt, check [V3.md](V3.md) and the installed package source — not memory.
