#if YOO_ASSET || YOO_ASSET_3
#define YOO_ASSET_ANY
#endif
using UnityEngine;
using UnityEditor;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnitySkills.Internal;

#if YOO_ASSET_ANY
using YooAsset;
using YooAsset.Editor;
#endif
#if YOO_ASSET_3
using YooBundleType = YooAsset.EBundleType;
using YooCopyOption = YooAsset.Editor.EBundledCopyOption;
using YooBuilderHelper = YooAsset.Editor.BundleBuilderHelper;
using YooBuilderSetting = YooAsset.Editor.BundleBuilderSetting;
using YooCollectorSettingData = YooAsset.Editor.BundleCollectorSettingData;
using YooCollectorPackage = YooAsset.Editor.BundleCollectorPackage;
using YooCollectorGroup = YooAsset.Editor.BundleCollectorGroup;
using YooCollector = YooAsset.Editor.BundleCollector;
using YooEditorAssetInfo = YooAsset.Editor.EditorAssetInfo;
using YooIndependentAsset = YooAsset.Editor.ReportIndependentAsset;
using YooInitializeOperation = YooAsset.InitializePackageOperation;
using YooManifestOperation = YooAsset.LoadPackageManifestOperation;
using YooDestroyOperation = YooAsset.DestroyPackageOperation;
#elif YOO_ASSET
using YooBundleType = YooAsset.EBuildBundleType;
using YooCopyOption = YooAsset.Editor.EBuildinFileCopyOption;
using YooBuilderHelper = YooAsset.Editor.AssetBundleBuilderHelper;
using YooBuilderSetting = YooAsset.Editor.AssetBundleBuilderSetting;
using YooCollectorSettingData = YooAsset.Editor.AssetBundleCollectorSettingData;
using YooCollectorPackage = YooAsset.Editor.AssetBundleCollectorPackage;
using YooCollectorGroup = YooAsset.Editor.AssetBundleCollectorGroup;
using YooCollector = YooAsset.Editor.AssetBundleCollector;
using YooEditorAssetInfo = YooAsset.Editor.AssetInfo;
using YooIndependentAsset = YooAsset.Editor.ReportIndependAsset;
using YooInitializeOperation = YooAsset.InitializationOperation;
using YooManifestOperation = YooAsset.UpdatePackageManifestOperation;
using YooDestroyOperation = YooAsset.DestroyOperation;
#endif

namespace UnitySkills
{
    /// <summary>
    /// YooAsset editor-side skills — build pipeline orchestration, Collector configuration, and
    /// build report analysis.
    /// Requires com.tuyoogame.yooasset 2.3.15+ (2.x line, YOO_ASSET) or 3.0.4+ (3.x line, YOO_ASSET_3).
    ///
    /// `yooasset_check_installed` uses reflection, so it works even without the package
    /// installed; every other skill uniformly returns the NoYooAsset() notice when the package is missing.
    /// Written against the YooAsset 2.3.19 and 3.0.7 sources. 3.x type renames are absorbed by the
    /// aliases above and member renames by YooCompat, so skill bodies stay shared; see the
    /// yooasset-design guidance module for the design contract.
    /// </summary>
    public static class YooAssetSkills
    {
        private enum RuntimeValidationStatus
        {
            Queued,
            Running,
            Completed,
            Failed
        }

        private enum RuntimeValidationStage
        {
            Queued,
            WaitingPlayMode,
            InitializeYooAssets,
            WaitInitialize,
            WaitPackageVersion,
            WaitManifest,
            LoadAsset,
            WaitAsset,
            CheckDownloader,
            WaitDownloader,
            Cleanup,
            WaitDestroy,
            Completed,
            Failed
        }

        private sealed class RuntimeValidationJob
        {
            public string JobId;
            public string PackageName;
            public string AssetLocation;
            public bool RestoreEditMode;
            public bool StartedPlayMode;
            public bool Cleanup;
            public bool CheckDownloader;
            public int DownloadingMaxNumber;
            public int FailedTryAgain;
            public RuntimeValidationStatus Status = RuntimeValidationStatus.Queued;
            public RuntimeValidationStage Stage = RuntimeValidationStage.Queued;
            public int Progress;
            public string Error;
            public Dictionary<string, object> Result = new Dictionary<string, object>();
#if YOO_ASSET_ANY
            public ResourcePackage Package;
            public YooInitializeOperation InitializeOperation;
            public RequestPackageVersionOperation RequestVersionOperation;
            public YooManifestOperation UpdateManifestOperation;
            public AssetHandle AssetHandle;
            public ResourceDownloaderOperation Downloader;
            public YooDestroyOperation DestroyOperation;
#endif
        }

        private static readonly Dictionary<string, RuntimeValidationJob> RuntimeValidationJobs =
            new Dictionary<string, RuntimeValidationJob>(StringComparer.OrdinalIgnoreCase);
        private static bool _runtimeValidationUpdateHooked;
        private const string RuntimeValidationJobsPrefKey = "UnitySkills_YooAsset_RuntimeValidationJobs_v1";

        private sealed class RuntimeValidationJobState
        {
            public string JobId;
            public string PackageName;
            public string AssetLocation;
            public bool RestoreEditMode;
            public bool StartedPlayMode;
            public bool Cleanup;
            public bool CheckDownloader;
            public int DownloadingMaxNumber;
            public int FailedTryAgain;
            public string Status;
            public string Stage;
            public int Progress;
            public string Error;
            public Dictionary<string, object> Result;
        }

        private static string ToPayloadValue(RuntimeValidationStatus status)
        {
            return status switch
            {
                RuntimeValidationStatus.Queued => "queued",
                RuntimeValidationStatus.Running => "running",
                RuntimeValidationStatus.Completed => "completed",
                RuntimeValidationStatus.Failed => "failed",
                _ => status.ToString()
            };
        }

        private static RuntimeValidationStatus ParseStatus(string status)
        {
            return status switch
            {
                "running" => RuntimeValidationStatus.Running,
                "completed" => RuntimeValidationStatus.Completed,
                "failed" => RuntimeValidationStatus.Failed,
                _ => RuntimeValidationStatus.Queued
            };
        }

        private static string ToPayloadValue(RuntimeValidationStage stage)
        {
            return stage switch
            {
                RuntimeValidationStage.Queued => "queued",
                RuntimeValidationStage.WaitingPlayMode => "waiting_playmode",
                RuntimeValidationStage.InitializeYooAssets => "initialize_yooassets",
                RuntimeValidationStage.WaitInitialize => "wait_initialize",
                RuntimeValidationStage.WaitPackageVersion => "wait_package_version",
                RuntimeValidationStage.WaitManifest => "wait_manifest",
                RuntimeValidationStage.LoadAsset => "load_asset",
                RuntimeValidationStage.WaitAsset => "wait_asset",
                RuntimeValidationStage.CheckDownloader => "check_downloader",
                RuntimeValidationStage.WaitDownloader => "wait_downloader",
                RuntimeValidationStage.Cleanup => "cleanup",
                RuntimeValidationStage.WaitDestroy => "wait_destroy",
                RuntimeValidationStage.Completed => "completed",
                RuntimeValidationStage.Failed => "failed",
                _ => stage.ToString()
            };
        }

        private static RuntimeValidationStage ParseStage(string stage)
        {
            return stage switch
            {
                "initialize_yooassets" => RuntimeValidationStage.InitializeYooAssets,
                "wait_initialize" => RuntimeValidationStage.WaitInitialize,
                "wait_package_version" => RuntimeValidationStage.WaitPackageVersion,
                "wait_manifest" => RuntimeValidationStage.WaitManifest,
                "load_asset" => RuntimeValidationStage.LoadAsset,
                "wait_asset" => RuntimeValidationStage.WaitAsset,
                "check_downloader" => RuntimeValidationStage.CheckDownloader,
                "wait_downloader" => RuntimeValidationStage.WaitDownloader,
                "cleanup" => RuntimeValidationStage.Cleanup,
                "wait_destroy" => RuntimeValidationStage.WaitDestroy,
                "completed" => RuntimeValidationStage.Completed,
                "failed" => RuntimeValidationStage.Failed,
                "waiting_playmode" => RuntimeValidationStage.WaitingPlayMode,
                _ => RuntimeValidationStage.Queued
            };
        }

        private const string PackageId = "com.tuyoogame.yooasset";
        private const string SupportedRange = "[2.3.15,2.4.0-0) or [3.0.4,3.1.0-0)";

        /// <summary>
        /// "2.x" / "3.x" when <paramref name="version"/> is on a line this module is written against, else null. Mirrors the
        /// asmdef versionDefines YOO_ASSET / YOO_ASSET_3; the "-0" upper bounds keep prereleases such as 3.0.0-beta off the
        /// line below them, since a prerelease sorts before its release.
        /// </summary>
        internal static string ResolveApiLine(string version)
        {
            if (PackageManagerHelper.IsVersionInRange(version, "2.3.15", "2.4.0-0")) return "2.x";
            if (PackageManagerHelper.IsVersionInRange(version, "3.0.4", "3.1.0-0")) return "3.x";
            return null;
        }

#if !YOO_ASSET_ANY
        private static object NoYooAsset()
        {
            var version = PackageManagerHelper.GetInstalledVersion(PackageId);
            if (string.IsNullOrEmpty(version))
            {
                return new
                {
                    error = $"YooAsset package ({PackageId}) is not installed. This module supports {SupportedRange}; " +
                            "install via Window > Package Manager from the OpenUPM registry (https://package.openupm.com)."
                };
            }

            if (ResolveApiLine(version) != null)
            {
                return new
                {
                    error = $"{PackageId} {version} is supported, but the editor has not recompiled with it yet (YOO_ASSET / YOO_ASSET_3 inactive). " +
                            "Retry once compilation finishes; if this persists, check the Console for compile errors.",
                    errorCode = SkillErrorCode.Compiling.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryWaitAndRetry,
                    suggestedFixes = new[]
                    {
                        new { action = "wait", reason = "Unity recompiles after a package change; the same call works once the YooAsset define is active." }
                    }
                };
            }

            return SkillErrorResponse.UnsupportedPackageVersion(PackageId, version, SupportedRange, UnsupportedVersionHint(version));
        }

        private static string UnsupportedVersionHint(string version)
        {
            if (PackageManagerHelper.IsVersionInRange(version, "0.0.0", "2.3.15"))
                return "Versions below 2.3.15 predate the Editor API this module calls.";
            if (PackageManagerHelper.IsVersionInRange(version, "3.0.0-0", "3.0.4"))
                return "3.0.0-beta to 3.0.3-beta are prereleases; the 3.x line is supported from 3.0.4.";
            return "Each line is pinned to one minor version (2.3.x, 3.0.x), because YooAsset changes its Editor API between minor versions; this one has not been adapted yet.";
        }
#endif

#if YOO_ASSET_3
        /// <summary>
        /// The six AssetArt skills under 3.x: Scanner and Reporter were deleted upstream with no replacement. The skills stay
        /// registered so names and counts hold across both lines; <c>reason</c> matches the shared unsupported-version shape.
        /// </summary>
        private static object AssetArtRemoved() => new
        {
            error = "YooAsset 3.x removed this feature: AssetArt Scanner and AssetArt Reporter no longer ship in the 3.x Editor and have no replacement. " +
                    "The yooasset_*assetart* skills work only on the 2.x line (2.3.15+).",
            errorCode = SkillErrorCode.SkillError.ToWireString(),
            retryStrategy = SkillErrorResponse.Abort,
            relatedSkills = new[] { "yooasset:check_installed" },
            suggestedFixes = new[]
            {
                new
                {
                    action = "ask_user",
                    reason = "Tell the user AssetArt scanning is gone in YooAsset 3.x; getting it back means using the 2.x line, which is their decision."
                }
            },
            reason = SkillErrorResponse.UnsupportedPackageVersionReason,
            packageId = PackageId,
            installedVersion = PackageManagerHelper.GetInstalledVersion(PackageId),
            supportedRange = "[2.3.15,2.4.0-0)"
        };
#endif

        // ==================================================================================
        // A. Environment detection (1 skill) — doesn't depend on the YOO_ASSET macros, implemented purely via reflection
        // ==================================================================================

        [UnitySkill("yooasset", "Inspect YooAsset support, configure bundle builds, and validate a built package at runtime.",
            Category = SkillCategory.YooAsset, Operation = SkillOperation.Query | SkillOperation.Execute | SkillOperation.Modify,
            Tags = new[] { "yooasset", "build", "bundle", "runtime" })]
        [SkillAction("check_installed", "Report YooAsset installation status, package version, API line (2.x / 3.x) and whether that version is supported, available Editor pipelines, and Collector subsystem availability. Runs with or without the package installed.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "installed", "packageVersion", "apiLine", "supportedRange", "versionSupported", "runtimeAssembly", "editorAvailable", "availablePipelines", "hasCollectorSetting", "compileDefineSet" })]
        [SkillAction("build", "Build YooAsset bundles via ScriptableBuildPipeline or RawFileBuildPipeline. Writes bundles to BuildOutputRoot/<PackageName>/<Version>.",
            Operation = SkillOperation.Execute, MutatesAssets = true, SupportsDryRun = false, LongRunning = true,
            RiskLevel = "medium",
            Params = new[] { "packageName", "packageVersion", "pipeline", "buildTarget", "compression", "fileNameStyle", "clearBuildCache", "useAssetDependencyDB", "verifyBuildingResult", "replaceAssetPathWithAddress", "stripUnityVersion", "disableWriteTypeTree", "trackSpriteAtlasDependencies", "writeLinkXML", "cacheServerHost", "cacheServerPort", "builtinShadersBundleName", "monoScriptsBundleName", "includePathInHash", "buildinFileCopyOption", "buildinFileCopyParams", "enableLog" },
            RequiredParams = new[] { "packageName" },
            Outputs = new[] { "success", "outputDirectory", "packageVersion", "errorInfo", "failedTask", "error", "errorCode", "details", "reportPath" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("simulate_build", "Run the EditorSimulateBuildPipeline for a package — produces a virtual bundle map without writing real bundles. Use for EditorSimulateMode during development.",
            Operation = SkillOperation.Execute, RiskLevel = "low", Params = new[] { "packageName" },
            RequiredParams = new[] { "packageName" }, Outputs = new[] { "success", "packageRootDirectory" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("default_paths", "Return the default build output directory (under <projectPath>/Bundles) and the StreamingAssets root YooAsset ships bundles into.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "defaultBuildOutputRoot", "streamingAssetsRoot" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("config", "Read YooAsset AssetBundle Builder EditorPrefs for a package and pipeline.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "packageName", "pipeline" }, RequiredParams = new[] { "packageName" },
            Outputs = new[] { "packageName", "pipeline", "compression", "fileNameStyle" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("set_config", "Persist YooAsset AssetBundle Builder EditorPrefs for a package and pipeline.",
            Operation = SkillOperation.Modify, MutatesAssets = false, RiskLevel = "low",
            Params = new[] { "packageName", "pipeline", "compression", "fileNameStyle", "buildinFileCopyOption", "buildinFileCopyParams", "encryptionServicesClassName", "manifestProcessServicesClassName", "manifestRestoreServicesClassName", "clearBuildCache", "useAssetDependencyDB" },
            RequiredParams = new[] { "packageName" }, Outputs = new[] { "success", "packageName", "pipeline" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("open_builder", "Open the YooAsset Builder Editor window (menu: YooAsset/AssetBundle Builder on 2.x, YooAsset/Bundle Builder on 3.x).",
            Operation = SkillOperation.Execute, Outputs = new[] { "opened" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("open_collector", "Open the YooAsset Collector Editor window (menu: YooAsset/AssetBundle Collector on 2.x, YooAsset/Bundle Collector on 3.x).",
            Operation = SkillOperation.Execute, Outputs = new[] { "opened" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("open_reporter", "Open the YooAsset Reporter window (AssetBundle Reporter on 2.x, Bundle Reporter on 3.x).",
            Operation = SkillOperation.Execute, Outputs = new[] { "opened" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("open_debugger", "Open the YooAsset Debugger window (AssetBundle Debugger on 2.x, Bundle Debugger on 3.x).",
            Operation = SkillOperation.Execute, Outputs = new[] { "opened" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("validate_runtime", "Start a PlayMode runtime validation job for YooAsset EditorSimulateMode initialization, asset load/release, downloader status, and cleanup.",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, SupportsDryRun = false, RiskLevel = "medium",
            Params = new[] { "packageName", "assetLocation", "restoreEditMode", "cleanup", "checkDownloader", "downloadingMaxNumber", "failedTryAgain" },
            RequiredParams = new[] { "packageName" }, Outputs = new[] { "jobId", "status", "packageName" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("validation_result", "Get the current status/result for a YooAsset runtime validation job.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "jobId" },
            RequiredParams = new[] { "jobId" }, Outputs = new[] { "jobId", "status", "stage", "result" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("runtime_cleanup", "Clean completed YooAsset runtime validation jobs and optionally force YooAssets cleanup / exit Play Mode.",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, RiskLevel = "medium",
            Params = new[] { "jobId", "forceYooAssetsDestroy", "exitPlayMode" },
            Outputs = new[] { "success", "removedJobs" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        public static object ManageBuilds(string action,
            string packageName = null, string packageVersion = "auto", string pipeline = null,
            string buildTarget = null, string compression = "LZ4", string fileNameStyle = "HashName",
            bool clearBuildCache = false, bool useAssetDependencyDB = true, bool verifyBuildingResult = true,
            bool replaceAssetPathWithAddress = false, bool stripUnityVersion = false,
            bool disableWriteTypeTree = false, bool trackSpriteAtlasDependencies = false, bool writeLinkXML = true,
            string cacheServerHost = "", int cacheServerPort = 0, string builtinShadersBundleName = "",
            string monoScriptsBundleName = "", bool includePathInHash = false, string buildinFileCopyOption = "None",
            string buildinFileCopyParams = "", bool enableLog = true, string encryptionServicesClassName = null,
            string manifestProcessServicesClassName = null, string manifestRestoreServicesClassName = null,
            string assetLocation = null, bool restoreEditMode = true, bool cleanup = true, bool checkDownloader = true,
            int downloadingMaxNumber = 4, int failedTryAgain = 1, string jobId = null,
            bool forceYooAssetsDestroy = false, bool exitPlayMode = false)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "check_installed":
                    return CheckInstalled();
                case "build":
                    return BuildBundles(
                        packageName, packageVersion, pipeline ?? "ScriptableBuildPipeline", buildTarget, compression,
                        fileNameStyle, clearBuildCache, useAssetDependencyDB, verifyBuildingResult,
                        replaceAssetPathWithAddress, stripUnityVersion, disableWriteTypeTree,
                        trackSpriteAtlasDependencies, writeLinkXML, cacheServerHost, cacheServerPort,
                        builtinShadersBundleName, monoScriptsBundleName, includePathInHash, buildinFileCopyOption,
                        buildinFileCopyParams, enableLog);
                case "simulate_build":
                    return SimulateBuild(packageName);
                case "default_paths":
                    return GetDefaultPaths();
                case "config":
                    return GetBuildSettings(packageName, pipeline);
                case "set_config":
                    return SetBuildSettings(
                        packageName, pipeline ?? "ScriptableBuildPipeline", compression, fileNameStyle,
                        buildinFileCopyOption, buildinFileCopyParams, encryptionServicesClassName,
                        manifestProcessServicesClassName, manifestRestoreServicesClassName, clearBuildCache,
                        useAssetDependencyDB);
                case "open_builder":
                    return OpenBuilderWindow();
                case "open_collector":
                    return OpenCollectorWindow();
                case "open_reporter":
                    return OpenReporterWindow();
                case "open_debugger":
                    return OpenDebuggerWindow();
                case "validate_runtime":
                    return RuntimeValidatePackage(
                        packageName, assetLocation, restoreEditMode, cleanup, checkDownloader, downloadingMaxNumber,
                        failedTryAgain);
                case "validation_result":
                    return RuntimeGetValidationResult(jobId);
                case "runtime_cleanup":
                    return RuntimeCleanup(jobId, forceYooAssetsDestroy, exitPlayMode);
                default:
                    return new { error = $"Unknown yooasset action: {action}." };
            }
        }

        [UnitySkill("yooasset_collector", "Inspect and edit YooAsset collector packages, groups, rules and collection settings.",
            Category = SkillCategory.YooAsset, Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "yooasset", "collector", "group", "rule" })]
        [SkillAction("list_packages", "List all collector packages with their groups and collectors. Set verbose=true for full group + collector trees.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "verbose" },
            Outputs = new[] { "packageCount", "packages" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("rules", "List available Address / Pack / Filter / Active / Ignore rule classes registered in the AssetBundleCollectorSettingData. Set ruleKind=<all|addressRule|packRule|filterRule|activeRule|ignoreRule>.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "ruleKind" },
            Outputs = new[] { "activeRules", "addressRules", "packRules", "filterRules", "ignoreRules" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("create_package", "Create a new collector package. Fails if a package with the same name already exists (unless allowDuplicate=true).",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "packageName", "allowDuplicate" }, RequiredParams = new[] { "packageName" },
            Outputs = new[] { "success", "packageName" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("create_group", "Create a new group inside an existing collector package. Validates activeRule against the registered IActiveRule list.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "packageName", "groupName", "groupDesc", "activeRule", "assetTags" },
            RequiredParams = new[] { "packageName", "groupName" },
            Outputs = new[] { "success", "packageName", "groupName" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("add_collector", "Add an AssetBundleCollector to an existing group. Validates collectPath via AssetDatabase and each rule via its registered name.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "packageName", "groupName", "collectPath", "collectorType", "addressRule", "packRule", "filterRule", "assetTags", "userData" },
            RequiredParams = new[] { "packageName", "groupName", "collectPath" },
            Outputs = new[] { "success", "packageName", "groupName", "collectPath" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("save", "Persist the AssetBundleCollectorSetting ScriptableObject to disk; optionally run FixFile() first to repair dangling rule names.",
            Operation = SkillOperation.Modify, MutatesAssets = true, RiskLevel = "low", Params = new[] { "fixErrors" },
            Outputs = new[] { "saved", "fixesApplied", "isDirty" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("settings", "Modify global AssetBundleCollectorSetting flags such as package view and unique bundle names.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "showPackageView", "uniqueBundleName", "save" },
            Outputs = new[] { "success", "showPackageView", "uniqueBundleName" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("configure_package", "Modify package-level collector options: description, addressable mode, extensionless support, GUID inclusion, shader auto-collection, and ignore rule.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "packageName", "packageDesc", "newPackageName", "enableAddressable", "supportExtensionless", "locationToLower", "includeAssetGUID", "autoCollectShaders", "ignoreRule", "save" },
            RequiredParams = new[] { "packageName" }, Outputs = new[] { "success", "packageName" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("remove_package", "Remove a collector package by name.",
            Operation = SkillOperation.Delete, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "packageName", "save" }, RequiredParams = new[] { "packageName" },
            Outputs = new[] { "success", "packageName" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("configure_group", "Modify a collector group name, description, active rule, or tags.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "packageName", "groupName", "newGroupName", "groupDesc", "activeRule", "assetTags", "save" },
            RequiredParams = new[] { "packageName", "groupName" },
            Outputs = new[] { "success", "packageName", "groupName" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("remove_group", "Remove a collector group from a package.",
            Operation = SkillOperation.Delete, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "packageName", "groupName", "save" }, RequiredParams = new[] { "packageName", "groupName" },
            Outputs = new[] { "success", "packageName", "groupName" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("configure_collector", "Modify an existing AssetBundleCollector matched by collectPath.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "packageName", "groupName", "collectPath", "newCollectPath", "collectorType", "addressRule", "packRule", "filterRule", "assetTags", "userData", "save" },
            RequiredParams = new[] { "packageName", "groupName", "collectPath" },
            Outputs = new[] { "success", "packageName", "groupName", "collectPath" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("remove_collector", "Remove an AssetBundleCollector matched by collectPath.",
            Operation = SkillOperation.Delete, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "packageName", "groupName", "collectPath", "save" },
            RequiredParams = new[] { "packageName", "groupName", "collectPath" },
            Outputs = new[] { "success", "packageName", "groupName", "collectPath" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        public static object ManageCollectors(string action,
            bool verbose = false, string ruleKind = "all", string packageName = null, bool allowDuplicate = false,
            string groupName = null, string groupDesc = null, string activeRule = "EnableGroup",
            string assetTags = null, string collectPath = null, string collectorType = "MainAssetCollector",
            string addressRule = "AddressByFileName", string packRule = "PackDirectory",
            string filterRule = "CollectAll", string userData = null, bool fixErrors = true,
            bool showPackageView = false, bool uniqueBundleName = false, bool save = true, string packageDesc = null,
            string newPackageName = null, bool enableAddressable = false, bool supportExtensionless = true,
            bool locationToLower = false, bool includeAssetGUID = false, bool autoCollectShaders = true,
            string ignoreRule = "NormalIgnoreRule", string newGroupName = null, string newCollectPath = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "list_packages":
                    return ListCollectorPackages(verbose);
                case "rules":
                    return ListCollectorRules(ruleKind);
                case "create_package":
                    return CreateCollectorPackage(packageName, allowDuplicate);
                case "create_group":
                    return CreateCollectorGroup(packageName, groupName, groupDesc ?? "", activeRule, assetTags ?? "");
                case "add_collector":
                    return AddCollector(
                        packageName, groupName, collectPath, collectorType, addressRule, packRule, filterRule,
                        assetTags ?? "", userData ?? "");
                case "save":
                    return SaveCollectorConfig(fixErrors);
                case "settings":
                    return ModifyCollectorSettings(showPackageView, uniqueBundleName, save);
                case "configure_package":
                    return ModifyCollectorPackage(
                        packageName, packageDesc, newPackageName, enableAddressable, supportExtensionless,
                        locationToLower, includeAssetGUID, autoCollectShaders, ignoreRule, save);
                case "remove_package":
                    return RemoveCollectorPackage(packageName, save);
                case "configure_group":
                    return ModifyCollectorGroup(
                        packageName, groupName, newGroupName, groupDesc, activeRule, assetTags, save);
                case "remove_group":
                    return RemoveCollectorGroup(packageName, groupName, save);
                case "configure_collector":
                    return ModifyCollector(
                        packageName, groupName, collectPath, newCollectPath, collectorType, addressRule, packRule,
                        filterRule, assetTags, userData, save);
                case "remove_collector":
                    return RemoveCollector(packageName, groupName, collectPath, save);
                default:
                    return new { error = $"Unknown yooasset_collector action: {action}." };
            }
        }

        [UnitySkill("yooasset_report", "Read a YooAsset build report and run the package asset scanners.",
            Category = SkillCategory.YooAsset, Operation = SkillOperation.Analyze | SkillOperation.Execute | SkillOperation.Query | SkillOperation.Modify,
            Tags = new[] { "yooasset", "report", "dependencies", "scanner" })]
        [SkillAction("load", "Load a BuildReport JSON file and return its Summary (build metadata + totals). Use yooasset_report:bundles or yooasset_report:bundle for deeper dives.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "reportPath" }, RequiredParams = new[] { "reportPath" },
            Outputs = new[] { "summary", "bundleCount", "assetCount", "independAssetCount" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("bundles", "List bundles from a BuildReport JSON with paging + filtering. Sort by size / name / refCount / dependCount.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "reportPath", "filterEncrypted", "filterTag", "sortBy", "limit", "offset" },
            RequiredParams = new[] { "reportPath" }, Outputs = new[] { "total", "returned", "items" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("bundle", "Return full ReportBundleInfo for a single bundle — dependBundles, referenceBundles, and the per-asset BundleContents list.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "reportPath", "bundleName" }, RequiredParams = new[] { "reportPath", "bundleName" },
            Outputs = new[] { "bundleName", "fileSize", "dependBundles", "referenceBundles", "bundleContents" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("assets", "List assets from a YooAsset BuildReport with paging and filters.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "reportPath", "filterBundle", "filterTag", "search", "sortBy", "limit", "offset" },
            RequiredParams = new[] { "reportPath" }, Outputs = new[] { "total", "returned", "items" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("asset", "Return full ReportAssetInfo for an asset path or address from a YooAsset BuildReport.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "reportPath", "assetPath", "address" }, RequiredParams = new[] { "reportPath" },
            Outputs = new[] { "assetPath", "mainBundleName", "dependAssets", "dependBundles" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("dependencies", "Build a compact dependency graph from a YooAsset BuildReport for bundle and asset analysis.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "reportPath", "rootBundle", "rootAssetPath", "maxNodes" },
            RequiredParams = new[] { "reportPath" }, Outputs = new[] { "nodes", "edges" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("compare", "Compare two YooAsset BuildReport files and summarize bundle/asset additions, removals, and size changes.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "oldReportPath", "newReportPath", "limit" },
            RequiredParams = new[] { "oldReportPath", "newReportPath" }, Outputs = new[] { "bundleDiff", "assetDiff" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("independent_assets", "List IndependAssets from a BuildReport — assets not referenced by any other asset, candidates for cleanup.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "reportPath", "limit", "offset" }, RequiredParams = new[] { "reportPath" },
            Outputs = new[] { "total", "returned", "items" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("open_scanner", "Open the YooAsset AssetArt Scanner window. YooAsset 2.x only: 3.x removed AssetArt.",
            Operation = SkillOperation.Execute, Outputs = new[] { "opened" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("list_scanners", "List YooAsset AssetArtScanner configurations. YooAsset 2.x only: 3.x removed AssetArt.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "keyword" },
            Outputs = new[] { "scannerCount", "scanners" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("run_scanner", "Run one YooAsset AssetArtScanner and optionally save its report file. YooAsset 2.x only: 3.x removed AssetArt.",
            Operation = SkillOperation.Execute, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "scannerGUID", "saveDirectory" }, RequiredParams = new[] { "scannerGUID" },
            Outputs = new[] { "success", "scannerGUID", "reportSaved" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("run_all_scanners", "Run all YooAsset AssetArtScanners, optionally filtered by keyword. YooAsset 2.x only: 3.x removed AssetArt.",
            Operation = SkillOperation.Execute, MutatesAssets = true, RiskLevel = "medium", Params = new[] { "keyword" },
            Outputs = new[] { "success", "scannerCount" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("import_scanner_config", "Import YooAsset AssetArtScanner JSON config. YooAsset 2.x only: 3.x removed AssetArt.",
            Operation = SkillOperation.Modify, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "configPath" }, RequiredParams = new[] { "configPath" },
            Outputs = new[] { "success", "configPath" }, RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        [SkillAction("export_scanner_config", "Export YooAsset AssetArtScanner JSON config. YooAsset 2.x only: 3.x removed AssetArt.",
            Operation = SkillOperation.Execute, MutatesAssets = false, RiskLevel = "low", Params = new[] { "configPath" },
            RequiredParams = new[] { "configPath" }, Outputs = new[] { "success", "configPath" },
            RequiresPackages = new[] { "com.tuyoogame.yooasset" })]
        public static object InspectReports(string action,
            string reportPath = null, string filterEncrypted = null, string filterTag = null, string sortBy = null,
            int limit = 100, int offset = 0, string bundleName = null, string filterBundle = null,
            string search = null, string assetPath = null, string address = null, string rootBundle = null,
            string rootAssetPath = null, int maxNodes = 200, string oldReportPath = null, string newReportPath = null,
            string keyword = null, string scannerGUID = null, string saveDirectory = null, string configPath = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "load":
                    return LoadBuildReport(reportPath);
                case "bundles":
                    return ListReportBundles(reportPath, filterEncrypted, filterTag, sortBy ?? "size", limit, offset);
                case "bundle":
                    return GetBundleDetail(reportPath, bundleName);
                case "assets":
                    return ListReportAssets(reportPath, filterBundle, filterTag, search, sortBy ?? "path", limit, offset);
                case "asset":
                    return GetAssetDetail(reportPath, assetPath, address);
                case "dependencies":
                    return GetDependencyGraph(reportPath, rootBundle, rootAssetPath, maxNodes);
                case "compare":
                    return CompareBuildReports(oldReportPath, newReportPath, limit);
                case "independent_assets":
                    return ListIndependAssets(reportPath, limit, offset);
                case "open_scanner":
                    return OpenAssetArtScannerWindow();
                case "list_scanners":
                    return ListAssetArtScanners(keyword);
                case "run_scanner":
                    return RunAssetArtScanner(scannerGUID, saveDirectory);
                case "run_all_scanners":
                    return RunAllAssetArtScanners(keyword);
                case "import_scanner_config":
                    return ImportAssetArtScannerConfig(configPath);
                case "export_scanner_config":
                    return ExportAssetArtScannerConfig(configPath);
                default:
                    return new { error = $"Unknown yooasset_report action: {action}." };
            }
        }

        public static object CheckInstalled()
        {
            var runtimeType = Type.GetType("YooAsset.YooAssets, YooAsset");
            if (runtimeType == null)
            {
                return new
                {
                    installed = false,
                    apiLine = (string)null,
                    supportedRange = SupportedRange,
                    versionSupported = false,
                    reason = "Runtime type 'YooAsset.YooAssets, YooAsset' is not resolvable. com.tuyoogame.yooasset is not installed.",
                    hint = $"Install {PackageId} ({SupportedRange}) via Window > Package Manager from the OpenUPM registry (https://package.openupm.com)."
                };
            }

            var runtimeAssemblyVersion = runtimeType.Assembly.GetName().Version?.ToString();
            // 3.x renamed AssetBundleCollectorSettingData to BundleCollectorSettingData.
            var editorType = Type.GetType("YooAsset.Editor.BundleCollectorSettingData, YooAsset.Editor")
                             ?? Type.GetType("YooAsset.Editor.AssetBundleCollectorSettingData, YooAsset.Editor");
            // BuiltinBuildPipeline is 2.x only; LegacyBuildPipeline and ArchiveFileBuildPipeline are 3.x only.
            var pipelineNames = new[] { "EditorSimulateBuildPipeline", "BuiltinBuildPipeline", "LegacyBuildPipeline", "ScriptableBuildPipeline", "RawFileBuildPipeline", "ArchiveFileBuildPipeline" };
            var availablePipelines = pipelineNames
                .Where(n => Type.GetType($"YooAsset.Editor.{n}, YooAsset.Editor") != null)
                .ToArray();

            string packageVersion = null;
            try
            {
                var pkgInfo = UnityEditor.PackageManager.PackageInfo.FindForAssembly(runtimeType.Assembly);
                packageVersion = pkgInfo?.version;
            }
            catch { /* best-effort; ignore */ }

            var apiLine = ResolveApiLine(packageVersion);
            return new
            {
                installed = true,
                packageVersion,
                apiLine,
                supportedRange = SupportedRange,
                versionSupported = apiLine != null,
                runtimeAssembly = runtimeAssemblyVersion,
                editorAvailable = editorType != null,
                availablePipelines,
                hasCollectorSetting = editorType != null,
                compileDefineSet =
#if YOO_ASSET_ANY
                    true,
#else
                    false,
#endif
                note = apiLine == null
                    ? $"Version {packageVersion ?? "unknown"} is outside {SupportedRange}; the other yooasset_* skills report it as an unsupported version."
                    : "compileDefineSet=false means neither YOO_ASSET (2.x) nor YOO_ASSET_3 (3.x) is defined yet; other yooasset_* skills return NoYooAsset() until Unity recompiles with the package active."
            };
        }

        // ==================================================================================
        // B. Build pipeline (5 skills)
        // ==================================================================================

        public static object BuildBundles(
            string packageName,
            string packageVersion = "auto",
            string pipeline = "ScriptableBuildPipeline",
            string buildTarget = null,
            string compression = "LZ4",
            string fileNameStyle = "HashName",
            bool clearBuildCache = false,
            bool useAssetDependencyDB = true,
            bool verifyBuildingResult = true,
            bool replaceAssetPathWithAddress = false,
            bool stripUnityVersion = false,
            bool disableWriteTypeTree = false,
            bool trackSpriteAtlasDependencies = false,
            bool writeLinkXML = true,
            string cacheServerHost = "",
            int cacheServerPort = 0,
            string builtinShadersBundleName = "",
            string monoScriptsBundleName = "",
            bool includePathInHash = false,
            string buildinFileCopyOption = "None",
            string buildinFileCopyParams = "",
            bool enableLog = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(packageName))
                return new { error = "packageName is required." };

            if (!Enum.TryParse<EBuildPipeline>(pipeline, out var eBp))
                return new { error = $"Unknown pipeline: {pipeline}. Available: {string.Join(", ", Enum.GetNames(typeof(EBuildPipeline)))}" };

            if (eBp == EBuildPipeline.EditorSimulateBuildPipeline)
                return new { error = "Use yooasset:simulate_build for EditorSimulateBuildPipeline." };

            BuildTarget target;
            if (string.IsNullOrEmpty(buildTarget))
            {
                target = EditorUserBuildSettings.activeBuildTarget;
            }
            else if (!Enum.TryParse(buildTarget, true, out target))
            {
                return new { error = $"Unknown buildTarget: {buildTarget}. Available: {string.Join(", ", Enum.GetNames(typeof(BuildTarget)))}" };
            }

            var version = (packageVersion == "auto" || string.IsNullOrEmpty(packageVersion))
                ? DateTime.UtcNow.ToString("yyyyMMddHHmm")
                : packageVersion;

            if (!Enum.TryParse<EFileNameStyle>(fileNameStyle, out var eFns))
                return new { error = $"Unknown fileNameStyle: {fileNameStyle}. Available: HashName, BundleName, BundleName_HashName" };

            BuildParameters buildParameters;
            IBuildPipeline iPipeline;
            int buildBundleType;

            if (eBp == EBuildPipeline.ScriptableBuildPipeline)
            {
                if (!Enum.TryParse<ECompressOption>(compression, out var eCompress))
                    return new { error = $"Unknown compression: {compression}. Available: Uncompressed, LZMA, LZ4" };

                var sbp = new ScriptableBuildParameters
                {
                    CompressOption = eCompress,
                    ReplaceAssetPathWithAddress = replaceAssetPathWithAddress,
                    StripUnityVersion = stripUnityVersion,
                    DisableWriteTypeTree = disableWriteTypeTree,
                    TrackSpriteAtlasDependencies = trackSpriteAtlasDependencies,
                    WriteLinkXML = writeLinkXML,
                    CacheServerHost = string.IsNullOrWhiteSpace(cacheServerHost) ? null : cacheServerHost,
                    CacheServerPort = cacheServerPort,
                    BuiltinShadersBundleName = string.IsNullOrWhiteSpace(builtinShadersBundleName) ? null : builtinShadersBundleName,
                    MonoScriptsBundleName = string.IsNullOrWhiteSpace(monoScriptsBundleName) ? null : monoScriptsBundleName
                };
                buildParameters = sbp;
                iPipeline = new ScriptableBuildPipeline();
                buildBundleType = (int)YooBundleType.AssetBundle;
            }
            else if (eBp == EBuildPipeline.RawFileBuildPipeline)
            {
                buildParameters = new RawFileBuildParameters
                {
                    IncludePathInHash = includePathInHash
                };
                iPipeline = new RawFileBuildPipeline();
                buildBundleType = (int)YooBundleType.RawBundle;
            }
            else // 2.x BuiltinBuildPipeline; 3.x LegacyBuildPipeline / ArchiveFileBuildPipeline / InstantAssetBuildPipeline
            {
                return new { error = $"{eBp} is not supported by this skill; use ScriptableBuildPipeline, or RawFileBuildPipeline for raw files." };
            }

            buildParameters.BuildOutputRoot = YooBuilderHelper.GetDefaultBuildOutputRoot();
            buildParameters.BuildPipeline = eBp.ToString();
            buildParameters.BuildBundleType = buildBundleType;
            buildParameters.BuildTarget = target;
            buildParameters.PackageName = packageName;
            buildParameters.PackageVersion = version;
            buildParameters.FileNameStyle = eFns;
            buildParameters.ClearBuildCacheFiles = clearBuildCache;
            buildParameters.UseAssetDependencyDB = useAssetDependencyDB;
            buildParameters.VerifyBuildingResult = verifyBuildingResult;
            if (!Enum.TryParse<YooCopyOption>(buildinFileCopyOption, out var eCopy))
                return new { error = $"Unknown buildinFileCopyOption: {buildinFileCopyOption}. Available: {string.Join(", ", Enum.GetNames(typeof(YooCopyOption)))}" };
            YooCompat.SetBundledFiles(buildParameters, YooBuilderHelper.GetStreamingAssetsRoot(), eCopy, buildinFileCopyParams ?? string.Empty);

            BuildResult result;
            try
            {
                result = iPipeline.Run(buildParameters, enableLog);
            }
            catch (Exception ex)
            {
                return new { success = false, error = ex.Message, exceptionType = ex.GetType().Name };
            }

            if (!result.Success)
            {
                // The router only recognizes a result as an error when it carries a literal
                // non-null "error" field (see SkillResultHelper.TryGetError) — success:false alone
                // is invisible to it. Without "error"/"errorCode" here, this would be let through
                // as an ordinary (non-error) response, leaving the caller with nothing but a raw
                // C# stack trace inside errorInfo and no branchable errorCode, inconsistent with
                // every other skill's failure contract.
                return new
                {
                    success = false,
                    error = string.IsNullOrEmpty(result.ErrorInfo) ? $"YooAsset build failed for '{packageName}' (task: {result.FailedTask})." : result.ErrorInfo,
                    errorCode = SkillErrorCode.SkillError.ToWireString(),
                    packageName,
                    packageVersion = version,
                    pipeline = eBp.ToString(),
                    buildTarget = target.ToString(),
                    outputDirectory = result.OutputPackageDirectory,
                    failedTask = result.FailedTask,
                    details = result.ErrorInfo,
                    errorInfo = result.ErrorInfo,
                    reportPath = (string)null
                };
            }

            return new
            {
                success = true,
                packageName,
                packageVersion = version,
                pipeline = eBp.ToString(),
                buildTarget = target.ToString(),
                outputDirectory = result.OutputPackageDirectory,
                errorInfo = result.ErrorInfo,
                failedTask = result.FailedTask,
                reportPath = Path.Combine(result.OutputPackageDirectory, $"{packageName}_{version}.report")
            };
#endif
        }

        public static object SimulateBuild(string packageName)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(packageName))
                return new { error = "packageName is required." };

            try
            {
                return new
                {
                    success = true,
                    packageName,
                    packageRootDirectory = YooCompat.SimulateBuild(packageName)
                };
            }
            catch (Exception ex)
            {
                return new { success = false, error = ex.Message, exceptionType = ex.GetType().Name };
            }
#endif
        }

        public static object GetDefaultPaths()
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            return new
            {
                defaultBuildOutputRoot = YooBuilderHelper.GetDefaultBuildOutputRoot(),
                streamingAssetsRoot = YooBuilderHelper.GetStreamingAssetsRoot()
            };
#endif
        }

        public static object GetBuildSettings(string packageName, string pipeline = null)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(packageName)) return new { error = "packageName is required." };
            var buildPipeline = string.IsNullOrEmpty(pipeline)
                ? YooBuilderSetting.GetPackageBuildPipeline(packageName)
                : pipeline;
            return new
            {
                packageName,
                pipeline = buildPipeline,
                compression = YooBuilderSetting.GetPackageCompressOption(packageName, buildPipeline).ToString(),
                fileNameStyle = YooBuilderSetting.GetPackageFileNameStyle(packageName, buildPipeline).ToString(),
                buildinFileCopyOption = YooCompat.GetCopyOption(packageName, buildPipeline).ToString(),
                buildinFileCopyParams = YooCompat.GetCopyParams(packageName, buildPipeline),
                encryptionServicesClassName = YooCompat.GetEncryptionClass(packageName, buildPipeline),
                manifestProcessServicesClassName = YooCompat.GetManifestProcessClass(packageName, buildPipeline),
                manifestRestoreServicesClassName = YooCompat.GetManifestRestoreClass(packageName, buildPipeline),
                clearBuildCache = YooBuilderSetting.GetPackageClearBuildCache(packageName, buildPipeline),
                useAssetDependencyDB = YooBuilderSetting.GetPackageUseAssetDependencyDB(packageName, buildPipeline)
            };
#endif
        }

        public static object SetBuildSettings(
            string packageName,
            string pipeline = "ScriptableBuildPipeline",
            string compression = "LZ4",
            string fileNameStyle = "HashName",
            string buildinFileCopyOption = "None",
            string buildinFileCopyParams = "",
            string encryptionServicesClassName = null,
            string manifestProcessServicesClassName = null,
            string manifestRestoreServicesClassName = null,
            bool clearBuildCache = false,
            bool useAssetDependencyDB = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(packageName)) return new { error = "packageName is required." };
            if (!Enum.TryParse<EBuildPipeline>(pipeline, out _))
                return new { error = $"Unknown pipeline: {pipeline}." };
            if (!Enum.TryParse<ECompressOption>(compression, out var eCompress))
                return new { error = $"Unknown compression: {compression}." };
            if (!Enum.TryParse<EFileNameStyle>(fileNameStyle, out var eFileNameStyle))
                return new { error = $"Unknown fileNameStyle: {fileNameStyle}." };
            if (!Enum.TryParse<YooCopyOption>(buildinFileCopyOption, out var eCopy))
                return new { error = $"Unknown buildinFileCopyOption: {buildinFileCopyOption}." };

            YooBuilderSetting.SetPackageBuildPipeline(packageName, pipeline);
            YooBuilderSetting.SetPackageCompressOption(packageName, pipeline, eCompress);
            YooBuilderSetting.SetPackageFileNameStyle(packageName, pipeline, eFileNameStyle);
            YooCompat.SetCopyOption(packageName, pipeline, eCopy);
            YooCompat.SetCopyParams(packageName, pipeline, buildinFileCopyParams ?? string.Empty);
            YooBuilderSetting.SetPackageClearBuildCache(packageName, pipeline, clearBuildCache);
            YooBuilderSetting.SetPackageUseAssetDependencyDB(packageName, pipeline, useAssetDependencyDB);
            if (encryptionServicesClassName != null)
                YooCompat.SetEncryptionClass(packageName, pipeline, encryptionServicesClassName);
            if (manifestProcessServicesClassName != null)
                YooCompat.SetManifestProcessClass(packageName, pipeline, manifestProcessServicesClassName);
            if (manifestRestoreServicesClassName != null)
                YooCompat.SetManifestRestoreClass(packageName, pipeline, manifestRestoreServicesClassName);
            return new { success = true, packageName, pipeline };
#endif
        }

        public static object OpenBuilderWindow()
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var menuPath = YooCompat.WindowMenuRoot + "Builder";
            bool opened = EditorApplication.ExecuteMenuItem(menuPath);
            return new { opened, menuPath };
#endif
        }

        public static object OpenCollectorWindow()
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var menuPath = YooCompat.WindowMenuRoot + "Collector";
            bool opened = EditorApplication.ExecuteMenuItem(menuPath);
            return new { opened, menuPath };
#endif
        }

        public static object OpenReporterWindow()
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var menuPath = YooCompat.WindowMenuRoot + "Reporter";
            bool opened = EditorApplication.ExecuteMenuItem(menuPath);
            return new { opened, menuPath };
#endif
        }

        public static object OpenDebuggerWindow()
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var menuPath = YooCompat.WindowMenuRoot + "Debugger";
            bool opened = EditorApplication.ExecuteMenuItem(menuPath);
            return new { opened, menuPath };
#endif
        }

        public static object OpenAssetArtScannerWindow()
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#elif YOO_ASSET_3
            return AssetArtRemoved();
#else
            var type = Type.GetType("YooAsset.Editor.AssetArtScannerWindow, YooAsset.Editor");
            if (type == null) return new { error = "AssetArtScannerWindow type not found." };
            var method = type.GetMethod("OpenWindow", BindingFlags.Public | BindingFlags.Static);
            method?.Invoke(null, null);
            return new { opened = method != null, windowType = type.FullName };
#endif
        }

        public static object ListAssetArtScanners(string keyword = null)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#elif YOO_ASSET_3
            return AssetArtRemoved();
#else
            var scanners = AssetArtScannerSettingData.Setting.Scanners
                .Where(s => string.IsNullOrEmpty(keyword) || s.CheckKeyword(keyword))
                .Select(s => new
                {
                    guid = s.ScannerGUID,
                    name = s.ScannerName,
                    desc = s.ScannerDesc,
                    schema = s.ScannerSchema,
                    saveDirectory = s.SaveDirectory,
                    collectorCount = s.Collectors?.Count ?? 0,
                    whiteListCount = s.WhiteList?.Count ?? 0
                }).ToArray();
            return new { scannerCount = scanners.Length, scanners };
#endif
        }

        public static object RunAssetArtScanner(string scannerGUID, string saveDirectory = null)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#elif YOO_ASSET_3
            return AssetArtRemoved();
#else
            if (string.IsNullOrEmpty(scannerGUID)) return new { error = "scannerGUID is required." };
            ScannerResult result;
            try { result = AssetArtScannerSettingData.Scan(scannerGUID); }
            catch (Exception ex) { return new { success = false, error = ex.Message, exceptionType = ex.GetType().Name }; }
            bool reportSaved = false;
            if (!string.IsNullOrEmpty(saveDirectory) && result != null && result.Report != null)
            {
                result.SaveReportFile(saveDirectory);
                reportSaved = true;
            }
            return new
            {
                success = result != null && result.Succeed,
                scannerGUID,
                error = result?.ErrorInfo,
                errorStack = result?.ErrorStack,
                reportSaved,
                saveDirectory
            };
#endif
        }

        public static object RunAllAssetArtScanners(string keyword = null)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#elif YOO_ASSET_3
            return AssetArtRemoved();
#else
            try
            {
                if (string.IsNullOrEmpty(keyword)) AssetArtScannerSettingData.ScanAll();
                else AssetArtScannerSettingData.ScanAll(keyword);
                return new { success = true, scannerCount = AssetArtScannerSettingData.Setting.Scanners.Count, keyword };
            }
            catch (Exception ex)
            {
                return new { success = false, error = ex.Message, exceptionType = ex.GetType().Name };
            }
#endif
        }

        public static object ImportAssetArtScannerConfig(string configPath)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#elif YOO_ASSET_3
            return AssetArtRemoved();
#else
            if (string.IsNullOrEmpty(configPath)) return new { error = "configPath is required." };
            if (!File.Exists(configPath)) return new { error = $"Config file not found: {configPath}" };
            try
            {
                AssetArtScannerConfig.ImportJsonConfig(configPath);
                return new { success = true, configPath, scannerCount = AssetArtScannerSettingData.Setting.Scanners.Count };
            }
            catch (Exception ex)
            {
                return new { success = false, error = ex.Message, exceptionType = ex.GetType().Name };
            }
#endif
        }

        public static object ExportAssetArtScannerConfig(string configPath)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#elif YOO_ASSET_3
            return AssetArtRemoved();
#else
            if (string.IsNullOrEmpty(configPath)) return new { error = "configPath is required." };
            try
            {
                AssetArtScannerConfig.ExportJsonConfig(configPath);
                return new { success = true, configPath };
            }
            catch (Exception ex)
            {
                return new { success = false, error = ex.Message, exceptionType = ex.GetType().Name };
            }
#endif
        }

        public static object RuntimeValidatePackage(
            string packageName,
            string assetLocation = null,
            bool restoreEditMode = true,
            bool cleanup = true,
            bool checkDownloader = true,
            int downloadingMaxNumber = 4,
            int failedTryAgain = 1)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(packageName)) return new { error = "packageName is required." };

            // When a package has no group/collector at all, the simulate build (YooCompat.SimulateBuild,
            // called when this job advances to InitializeYooAssets inside
            // ProcessRuntimeValidationJob) crashes deep inside YooAsset's own collector-build
            // code, surfacing externally only as stage:failed, progress:15, and an opaque
            // exception; and because it fails inside RuntimeValidationJobs
            // rather than the generic job library (see yooasset_runtime_get_validation_result),
            // job_status/job_list won't show anything for about a second. Blocking an "empty
            // package" before any job is created turns this crash into an upfront, actionable error.
            var collectorSetting = YooCollectorSettingData.Setting;
            var collectorPkg = collectorSetting?.Packages?.FirstOrDefault(p => p.PackageName == packageName);
            if (collectorPkg == null)
            {
                return new
                {
                    error = $"No collector package named '{packageName}' is configured. Use yooasset_collector:list_packages to see available packages, or yooasset_collector:create_package to create one.",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString()
                };
            }
            if (collectorPkg.Groups == null || collectorPkg.Groups.Count == 0 || collectorPkg.Groups.Sum(g => g.Collectors?.Count ?? 0) == 0)
            {
                return new
                {
                    error = $"Collector package '{packageName}' has no groups/collectors configured, so there is nothing to build or validate. Add a group and collector first (yooasset_collector:create_group, then yooasset_collector:add_collector) and retry.",
                    errorCode = SkillErrorCode.SemanticInvalid.ToWireString()
                };
            }

            var job = new RuntimeValidationJob
            {
                JobId = Guid.NewGuid().ToString("N").Substring(0, 8),
                PackageName = packageName,
                AssetLocation = assetLocation,
                RestoreEditMode = restoreEditMode,
                Cleanup = cleanup,
                CheckDownloader = checkDownloader,
                DownloadingMaxNumber = Math.Max(1, downloadingMaxNumber),
                FailedTryAgain = Math.Max(0, failedTryAgain),
                Status = RuntimeValidationStatus.Queued,
                Stage = RuntimeValidationStage.WaitingPlayMode,
                Progress = 0
            };
            RuntimeValidationJobs[job.JobId] = job;
            PersistRuntimeValidationJobs();
            EnsureRuntimeValidationUpdateHooked();
            return new
            {
                jobId = job.JobId,
                status = ToPayloadValue(job.Status),
                stage = ToPayloadValue(job.Stage),
                packageName,
                assetLocation,
                restoreEditMode,
                cleanup,
                checkDownloader
            };
#endif
        }

        public static object RuntimeGetValidationResult(string jobId)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(jobId)) return new { error = "jobId is required." };
            if (!RuntimeValidationJobs.TryGetValue(jobId, out var job))
                return UnknownRuntimeValidationJob(jobId);
            return new
            {
                jobId = job.JobId,
                packageName = job.PackageName,
                status = ToPayloadValue(job.Status),
                stage = ToPayloadValue(job.Stage),
                progress = job.Progress,
                lastError = job.Error,
                result = job.Result
            };
#endif
        }

        /// <summary>
        /// The response for <c>yooasset_runtime_get_validation_result</c> when it hits an unknown
        /// jobId, already wrapped per the router's first-layer error contract
        /// (<c>SkillResultHelper.TryGetErrorContext</c>).
        ///
        /// <para>If left to <see cref="SkillErrorClassifier"/>, a bare "…job 'x' not found" text
        /// would hit the TARGET_NOT_FOUND job branch, giving back <c>job_list</c> and claiming
        /// "the id doesn't survive a domain reload" — both wrong here. Runtime validation jobs
        /// live in this module's own <c>RuntimeValidationJobs</c> dictionary; <c>job_list</c>/
        /// <c>job_status</c> (AsyncJobService's store) can never see them; and they really do
        /// survive a domain reload — every change is persisted to EditorPrefs
        /// (<c>UnitySkills_YooAsset_RuntimeValidationJobs_v1</c>) and restored after a reload.
        /// So the caller would be pointed at a table that could never hold this id, for a
        /// lifecycle rule that doesn't even apply here.</para>
        ///
        /// <para>Surviving ids are listed directly in the response rather than through a separate
        /// skill: this private store has no listing endpoint, and enumerating the exact
        /// dictionary the caller was already asking about is cheaper than pointing them somewhere
        /// that can't give an answer.</para>
        /// </summary>
        private static object UnknownRuntimeValidationJob(string jobId)
        {
            var known = RuntimeValidationJobs.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray();
            return new
            {
                error = $"Runtime validation job '{jobId}' not found. These jobs are kept in YooAsset's own " +
                        "runtime-validation store (persisted to EditorPrefs and restored across domain reloads). " +
                        "The generic async job queries job:list and job:status cannot see them. " +
                        (known.Length > 0
                            ? $"Currently tracked ids: {string.Join(", ", known)}."
                            : "No runtime validation jobs are tracked right now, so this id was either already " +
                              "removed by yooasset:runtime_cleanup or never created. Use a new validation run to get an id."),
                knownJobIds = known,
                relatedSkills = new[] { "yooasset:validate_runtime", "yooasset:runtime_cleanup" },
                suggestedFixes = new[]
                {
                    new
                    {
                        action = "fix_param",
                        skill = "yooasset",
                        args = new { action = "validation_result" },
                        reason = "knownJobIds in this response is the complete list of runtime validation jobs this project still tracks — retry with one of those ids."
                    },
                    new
                    {
                        action = "retry",
                        skill = "yooasset",
                        args = new { action = "validate_runtime" },
                        reason = "When knownJobIds is empty the job is unrecoverable (cleaned up or never created); start a new validation run and keep the jobId it returns."
                    }
                }
            };
        }

        public static object RuntimeCleanup(string jobId = null, bool forceYooAssetsDestroy = false, bool exitPlayMode = false)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var removed = 0;
            if (string.IsNullOrEmpty(jobId))
            {
                removed = RuntimeValidationJobs.Count;
                RuntimeValidationJobs.Clear();
            }
            else if (RuntimeValidationJobs.Remove(jobId))
            {
                removed = 1;
            }
            PersistRuntimeValidationJobs();

            if (forceYooAssetsDestroy && Application.isPlaying && YooCompat.IsInitialized)
                YooAssets.Destroy();
            if (exitPlayMode && EditorApplication.isPlaying)
                EditorApplication.isPlaying = false;

            return new { success = true, removedJobs = removed, forceYooAssetsDestroy, exitPlayMode };
#endif
        }

        // ==================================================================================
        // C. Collector configuration (6 skills)
        // ==================================================================================

        public static object ListCollectorPackages(bool verbose = false)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var setting = YooCollectorSettingData.Setting;
            var packages = setting.Packages.Select(p =>
            {
                var collectorCount = p.Groups.Sum(g => g.Collectors.Count);
                var allTags = p.GetAllTags();
                if (!verbose)
                {
                    return (object)new
                    {
                        name = p.PackageName,
                        desc = p.PackageDesc,
                        groupCount = p.Groups.Count,
                        collectorCount,
                        allTags,
                        enableAddressable = p.EnableAddressable,
                        supportExtensionless = p.SupportExtensionless,
                        locationToLower = p.LocationToLower,
                        includeAssetGUID = p.IncludeAssetGUID,
                        autoCollectShaders = p.AutoCollectShaders,
                        ignoreRule = p.IgnoreRuleName
                    };
                }
                return new
                {
                    name = p.PackageName,
                    desc = p.PackageDesc,
                    groupCount = p.Groups.Count,
                    collectorCount,
                    allTags,
                    enableAddressable = p.EnableAddressable,
                    supportExtensionless = p.SupportExtensionless,
                    locationToLower = p.LocationToLower,
                    includeAssetGUID = p.IncludeAssetGUID,
                    autoCollectShaders = p.AutoCollectShaders,
                    ignoreRule = p.IgnoreRuleName,
                    groups = p.Groups.Select(g => new
                    {
                        name = g.GroupName,
                        desc = g.GroupDesc,
                        activeRule = g.ActiveRuleName,
                        assetTags = g.AssetTags,
                        collectors = g.Collectors.Select(c => new
                        {
                            collectPath = c.CollectPath,
                            collectorType = c.CollectorType.ToString(),
                            addressRule = c.AddressRuleName,
                            packRule = c.PackRuleName,
                            filterRule = c.FilterRuleName,
                            assetTags = c.AssetTags,
                            userData = c.UserData
                        }).ToArray()
                    }).ToArray()
                };
            }).ToArray();

            return new
            {
                packageCount = packages.Length,
                showPackageView = setting.ShowPackageView,
                uniqueBundleName = setting.UniqueBundleName,
                packages
            };
#endif
        }

        public static object ListCollectorRules(string ruleKind = "all")
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var kind = (ruleKind ?? "all").ToLowerInvariant();
            var active = YooCompat.ActiveRuleNames().Select(r => new { className = r.ClassName, displayName = r.DisplayName }).ToArray();
            var address = YooCollectorSettingData.GetAddressRuleNames().Select(r => new { className = r.ClassName, displayName = r.DisplayName }).ToArray();
            var pack = YooCompat.PackRuleNames().Select(r => new { className = r.ClassName, displayName = r.DisplayName }).ToArray();
            var filter = YooCompat.FilterRuleNames().Select(r => new { className = r.ClassName, displayName = r.DisplayName }).ToArray();
            var ignore = YooCompat.IgnoreRuleNames().Select(r => new { className = r.ClassName, displayName = r.DisplayName }).ToArray();

            switch (kind)
            {
                case "activerule":  return new { activeRules = active };
                case "addressrule": return new { addressRules = address };
                case "packrule":    return new { packRules = pack };
                case "filterrule":  return new { filterRules = filter };
                case "ignorerule":  return new { ignoreRules = ignore };
                default:
                    return new { activeRules = active, addressRules = address, packRules = pack, filterRules = filter, ignoreRules = ignore };
            }
#endif
        }

        public static object CreateCollectorPackage(string packageName, bool allowDuplicate = false)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(packageName))
                return new { error = "packageName is required." };

            var setting = YooCollectorSettingData.Setting;
            if (!allowDuplicate && setting.Packages.Any(p => p.PackageName == packageName))
                return new { error = $"Package '{packageName}' already exists. Pass allowDuplicate=true to override the check." };

            var pkg = YooCollectorSettingData.CreatePackage(packageName);
            YooCollectorSettingData.SaveFile();
            return new
            {
                success = true,
                packageName = pkg.PackageName,
                groupCount = pkg.Groups.Count
            };
#endif
        }

        public static object CreateCollectorGroup(
            string packageName,
            string groupName,
            string groupDesc = "",
            string activeRule = "EnableGroup",
            string assetTags = "")
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(packageName)) return new { error = "packageName is required." };
            if (string.IsNullOrEmpty(groupName))   return new { error = "groupName is required." };

            var setting = YooCollectorSettingData.Setting;
            var pkg = setting.Packages.FirstOrDefault(p => p.PackageName == packageName);
            if (pkg == null) return new { error = $"Package '{packageName}' not found. Use yooasset_collector:create_package first." };

            if (!YooCompat.HasActiveRule(activeRule))
                return new { error = $"Unknown activeRule: {activeRule}. Use yooasset_collector:rules ruleKind=activeRule to list valid names." };

            if (pkg.Groups.Any(g => g.GroupName == groupName))
                return new { error = $"Group '{groupName}' already exists in package '{packageName}'." };

            var group = YooCollectorSettingData.CreateGroup(pkg, groupName);
            group.GroupDesc = groupDesc;
            group.ActiveRuleName = activeRule;
            group.AssetTags = assetTags;
            YooCollectorSettingData.SaveFile();

            return new
            {
                success = true,
                packageName = pkg.PackageName,
                groupName = group.GroupName,
                activeRule = group.ActiveRuleName
            };
#endif
        }

        public static object AddCollector(
            string packageName,
            string groupName,
            string collectPath,
            string collectorType = "MainAssetCollector",
            string addressRule = "AddressByFileName",
            string packRule = "PackDirectory",
            string filterRule = "CollectAll",
            string assetTags = "",
            string userData = "")
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(packageName)) return new { error = "packageName is required." };
            if (string.IsNullOrEmpty(groupName))   return new { error = "groupName is required." };
            if (string.IsNullOrEmpty(collectPath)) return new { error = "collectPath is required (Asset path to a folder or single asset)." };

            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(collectPath) == null)
                return new { error = $"collectPath '{collectPath}' does not resolve to a valid asset. Use an Asset path such as 'Assets/Resources/Prefabs'." };

            if (!Enum.TryParse<ECollectorType>(collectorType, out var eType))
                return new { error = $"Unknown collectorType: {collectorType}. Available: MainAssetCollector, StaticAssetCollector, DependAssetCollector." };

            if (!YooCollectorSettingData.HasAddressRuleName(addressRule))
                return new { error = $"Unknown addressRule: {addressRule}." };
            if (!YooCompat.HasPackRule(packRule))
                return new { error = $"Unknown packRule: {packRule}." };
            if (!YooCompat.HasFilterRule(filterRule))
                return new { error = $"Unknown filterRule: {filterRule}." };

            var setting = YooCollectorSettingData.Setting;
            var pkg = setting.Packages.FirstOrDefault(p => p.PackageName == packageName);
            if (pkg == null) return new { error = $"Package '{packageName}' not found." };
            var group = pkg.Groups.FirstOrDefault(g => g.GroupName == groupName);
            if (group == null) return new { error = $"Group '{groupName}' not found in package '{packageName}'." };

            var collector = new YooCollector
            {
                CollectPath = collectPath,
                CollectorGUID = AssetDatabase.AssetPathToGUID(collectPath),
                CollectorType = eType,
                AddressRuleName = addressRule,
                PackRuleName = packRule,
                FilterRuleName = filterRule,
                AssetTags = assetTags,
                UserData = userData
            };
            YooCollectorSettingData.CreateCollector(group, collector);
            YooCollectorSettingData.SaveFile();

            return new
            {
                success = true,
                packageName = pkg.PackageName,
                groupName = group.GroupName,
                collectPath = collector.CollectPath,
                collectorType = collector.CollectorType.ToString(),
                addressRule, packRule, filterRule
            };
#endif
        }

        public static object SaveCollectorConfig(bool fixErrors = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            bool fixedApplied = false;
            if (fixErrors)
            {
                YooCollectorSettingData.FixFile();
                fixedApplied = true;
            }
            YooCollectorSettingData.SaveFile();
            return new
            {
                saved = true,
                // "fixed" is a C# reserved word, so the field could only be declared as "fixed_",
                // and the escaping underscore leaked straight into the JSON wire format.
                // The Outputs array above already (incorrectly) advertised it externally without
                // the underscore, as "fixed", so this rename doesn't just fix a weird name — it
                // also fixes the inconsistency between the docs and the actual output.
                fixesApplied = fixedApplied,
                isDirty = YooCollectorSettingData.IsDirty
            };
#endif
        }

        public static object ModifyCollectorSettings(bool showPackageView = false, bool uniqueBundleName = false, bool save = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            WorkflowManager.SnapshotObject(YooCollectorSettingData.Setting);
            YooCollectorSettingData.ModifyShowPackageView(showPackageView);
            YooCollectorSettingData.ModifyUniqueBundleName(uniqueBundleName);
            if (save) YooCollectorSettingData.SaveFile();
            return new { success = true, showPackageView, uniqueBundleName, saved = save };
#endif
        }

        public static object ModifyCollectorPackage(
            string packageName,
            string packageDesc = null,
            string newPackageName = null,
            bool enableAddressable = false,
            bool supportExtensionless = true,
            bool locationToLower = false,
            bool includeAssetGUID = false,
            bool autoCollectShaders = true,
            string ignoreRule = "NormalIgnoreRule",
            bool save = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var pkg = FindCollectorPackage(packageName);
            if (pkg == null) return new { error = $"Package '{packageName}' not found." };
            if (!YooCompat.HasIgnoreRule(ignoreRule))
                return new { error = $"Unknown ignoreRule: {ignoreRule}." };
            WorkflowManager.SnapshotObject(YooCollectorSettingData.Setting);
            if (!string.IsNullOrWhiteSpace(newPackageName) && newPackageName != packageName)
            {
                if (YooCollectorSettingData.Setting.Packages.Any(p => p.PackageName == newPackageName))
                    return new { error = $"Package '{newPackageName}' already exists." };
                pkg.PackageName = newPackageName;
            }
            if (packageDesc != null) pkg.PackageDesc = packageDesc;
            pkg.EnableAddressable = enableAddressable;
            pkg.SupportExtensionless = supportExtensionless;
            pkg.LocationToLower = locationToLower;
            pkg.IncludeAssetGUID = includeAssetGUID;
            pkg.AutoCollectShaders = autoCollectShaders;
            pkg.IgnoreRuleName = ignoreRule;
            YooCollectorSettingData.ModifyPackage(pkg);
            if (save) YooCollectorSettingData.SaveFile();
            return new
            {
                success = true,
                packageName = pkg.PackageName,
                packageDesc = pkg.PackageDesc,
                enableAddressable,
                supportExtensionless,
                locationToLower,
                includeAssetGUID,
                autoCollectShaders,
                ignoreRule,
                saved = save
            };
#endif
        }

        public static object RemoveCollectorPackage(string packageName, bool save = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var pkg = FindCollectorPackage(packageName);
            if (pkg == null) return new { error = $"Package '{packageName}' not found." };
            WorkflowManager.SnapshotObject(YooCollectorSettingData.Setting);
            YooCollectorSettingData.RemovePackage(pkg);
            if (save) YooCollectorSettingData.SaveFile();
            return new { success = true, packageName, saved = save };
#endif
        }

        public static object ModifyCollectorGroup(
            string packageName,
            string groupName,
            string newGroupName = null,
            string groupDesc = null,
            string activeRule = "EnableGroup",
            string assetTags = null,
            bool save = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var pkg = FindCollectorPackage(packageName);
            if (pkg == null) return new { error = $"Package '{packageName}' not found." };
            var group = FindCollectorGroup(pkg, groupName);
            if (group == null) return new { error = $"Group '{groupName}' not found in package '{packageName}'." };
            if (!YooCompat.HasActiveRule(activeRule))
                return new { error = $"Unknown activeRule: {activeRule}." };
            WorkflowManager.SnapshotObject(YooCollectorSettingData.Setting);
            if (!string.IsNullOrWhiteSpace(newGroupName) && newGroupName != groupName)
            {
                if (pkg.Groups.Any(g => g.GroupName == newGroupName))
                    return new { error = $"Group '{newGroupName}' already exists in package '{packageName}'." };
                group.GroupName = newGroupName;
            }
            if (groupDesc != null) group.GroupDesc = groupDesc;
            if (assetTags != null) group.AssetTags = assetTags;
            group.ActiveRuleName = activeRule;
            YooCollectorSettingData.ModifyGroup(pkg, group);
            if (save) YooCollectorSettingData.SaveFile();
            return new { success = true, packageName, groupName = group.GroupName, activeRule, assetTags = group.AssetTags, saved = save };
#endif
        }

        public static object RemoveCollectorGroup(string packageName, string groupName, bool save = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var pkg = FindCollectorPackage(packageName);
            if (pkg == null) return new { error = $"Package '{packageName}' not found." };
            var group = FindCollectorGroup(pkg, groupName);
            if (group == null) return new { error = $"Group '{groupName}' not found in package '{packageName}'." };
            WorkflowManager.SnapshotObject(YooCollectorSettingData.Setting);
            YooCollectorSettingData.RemoveGroup(pkg, group);
            if (save) YooCollectorSettingData.SaveFile();
            return new { success = true, packageName, groupName, saved = save };
#endif
        }

        public static object ModifyCollector(
            string packageName,
            string groupName,
            string collectPath,
            string newCollectPath = null,
            string collectorType = "MainAssetCollector",
            string addressRule = "AddressByFileName",
            string packRule = "PackDirectory",
            string filterRule = "CollectAll",
            string assetTags = null,
            string userData = null,
            bool save = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var groupResult = ResolveCollectorGroup(packageName, groupName, out var pkg, out var group);
            if (groupResult != null) return groupResult;
            var collector = FindCollector(group, collectPath);
            if (collector == null) return new { error = $"Collector '{collectPath}' not found in group '{groupName}'." };
            var targetPath = string.IsNullOrWhiteSpace(newCollectPath) ? collectPath : newCollectPath;
            var validationError = ValidateCollectorArguments(targetPath, collectorType, addressRule, packRule, filterRule, out var eType);
            if (validationError != null) return validationError;
            WorkflowManager.SnapshotObject(YooCollectorSettingData.Setting);
            collector.CollectPath = targetPath;
            collector.CollectorGUID = AssetDatabase.AssetPathToGUID(targetPath);
            collector.CollectorType = eType;
            collector.AddressRuleName = addressRule;
            collector.PackRuleName = packRule;
            collector.FilterRuleName = filterRule;
            if (assetTags != null) collector.AssetTags = assetTags;
            if (userData != null) collector.UserData = userData;
            YooCollectorSettingData.ModifyCollector(group, collector);
            if (save) YooCollectorSettingData.SaveFile();
            return new { success = true, packageName = pkg.PackageName, groupName = group.GroupName, collectPath = collector.CollectPath, saved = save };
#endif
        }

        public static object RemoveCollector(string packageName, string groupName, string collectPath, bool save = true)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var groupResult = ResolveCollectorGroup(packageName, groupName, out var pkg, out var group);
            if (groupResult != null) return groupResult;
            var collector = FindCollector(group, collectPath);
            if (collector == null) return new { error = $"Collector '{collectPath}' not found in group '{groupName}'." };
            WorkflowManager.SnapshotObject(YooCollectorSettingData.Setting);
            YooCollectorSettingData.RemoveCollector(group, collector);
            if (save) YooCollectorSettingData.SaveFile();
            return new { success = true, packageName = pkg.PackageName, groupName = group.GroupName, collectPath, saved = save };
#endif
        }

        // ==================================================================================
        // D. Build report analysis (4 skills)
        // ==================================================================================

        public static object LoadBuildReport(string reportPath)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(reportPath)) return new { error = "reportPath is required." };
            if (!File.Exists(reportPath))         return new { error = $"Report file not found: {reportPath}" };

            BuildReport report;
            try
            {
                report = BuildReport.Deserialize(File.ReadAllText(reportPath));
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to deserialize report: {ex.Message}" };
            }

            var s = report.Summary;
            return new
            {
                reportPath,
                warnings = ReportVersionWarnings(report),
                bundleCount = report.BundleInfos?.Count ?? 0,
                assetCount = report.AssetInfos?.Count ?? 0,
                independAssetCount = YooCompat.IndependentAssets(report)?.Count ?? 0,
                summary = new
                {
                    yooVersion = s.YooVersion,
                    unityVersion = s.UnityVersion,
                    buildDate = s.BuildDate,
                    buildSeconds = s.BuildSeconds,
                    buildTarget = s.BuildTarget.ToString(),
                    buildPipeline = s.BuildPipeline,
                    packageName = s.BuildPackageName,
                    packageVersion = s.BuildPackageVersion,
                    packageNote = s.BuildPackageNote,
                    compressOption = s.CompressOption.ToString(),
                    fileNameStyle = s.FileNameStyle.ToString(),
                    enableAddressable = s.EnableAddressable,
                    supportExtensionless = s.SupportExtensionless,
                    replaceAssetPathWithAddress = s.ReplaceAssetPathWithAddress,
                    disableWriteTypeTree = s.DisableWriteTypeTree,
                    useAssetDependencyDB = s.UseAssetDependencyDB,
                    totals = new
                    {
                        assetFiles = s.AssetFileTotalCount,
                        mainAssets = s.MainAssetTotalCount,
                        bundles = s.AllBundleTotalCount,
                        bundlesSize = s.AllBundleTotalSize,
                        encryptedBundles = s.EncryptedBundleTotalCount,
                        encryptedBundlesSize = s.EncryptedBundleTotalSize
                    }
                }
            };
#endif
        }

        private static readonly string[] BundleSortKeys = { "size", "name", "refcount", "dependcount" };
        private static readonly string[] AssetSortKeys = { "path", "size", "bundle", "dependcount" };

        public static object ListReportBundles(
            string reportPath,
            string filterEncrypted = null,
            string filterTag = null,
            string sortBy = "size",
            int limit = 100,
            int offset = 0)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(reportPath)) return new { error = "reportPath is required." };
            // Checked first: an unparseable filterEncrypted used to drop the filter and an unknown sortBy fell back to size.
            bool? wantEncrypted = null;
            if (!string.IsNullOrEmpty(filterEncrypted))
            {
                if (!SkillParamUtil.TryParseBoolText(filterEncrypted, out var parsedEncrypted))
                    return SkillParamUtil.InvalidValueError(filterEncrypted, "filterEncrypted", new[] { "true", "false" });
                wantEncrypted = parsedEncrypted;
            }
            if (!BundleSortKeys.Contains((sortBy ?? "size").ToLowerInvariant()))
                return SkillParamUtil.InvalidValueError(sortBy, "sortBy", new[] { "size", "name", "refCount", "dependCount" });
            if (!File.Exists(reportPath))         return new { error = $"Report file not found: {reportPath}" };

            BuildReport report;
            try { report = BuildReport.Deserialize(File.ReadAllText(reportPath)); }
            catch (Exception ex) { return new { error = $"Failed to deserialize report: {ex.Message}" }; }

            IEnumerable<ReportBundleInfo> bundles = report.BundleInfos ?? new List<ReportBundleInfo>();

            if (wantEncrypted.HasValue)
                bundles = bundles.Where(b => b.Encrypted == wantEncrypted.Value);

            if (!string.IsNullOrEmpty(filterTag))
                bundles = bundles.Where(b => b.Tags != null && b.Tags.Contains(filterTag));

            switch ((sortBy ?? "size").ToLowerInvariant())
            {
                case "name":        bundles = bundles.OrderBy(b => b.BundleName); break;
                case "refcount":    bundles = bundles.OrderByDescending(b => b.ReferenceBundles?.Count ?? 0); break;
                case "dependcount": bundles = bundles.OrderByDescending(b => b.DependBundles?.Count ?? 0); break;
                default:            bundles = bundles.OrderByDescending(b => b.FileSize); break; // "size"
            }

            var materialized = bundles.ToArray();
            var page = materialized.Skip(Math.Max(0, offset)).Take(Math.Max(1, limit)).ToArray();

            return new
            {
                reportPath,
                warnings = ReportVersionWarnings(report),
                total = materialized.Length,
                returned = page.Length,
                offset,
                limit,
                sortBy,
                items = page.Select(b => new
                {
                    bundleName = b.BundleName,
                    fileName = b.FileName,
                    fileSize = b.FileSize,
                    fileHash = b.FileHash,
                    fileCRC = YooCompat.FileCrc(b),
                    encrypted = b.Encrypted,
                    tags = b.Tags,
                    dependBundleCount = b.DependBundles?.Count ?? 0,
                    referenceBundleCount = b.ReferenceBundles?.Count ?? 0,
                    bundleContentCount = b.BundleContents?.Count ?? 0
                }).ToArray()
            };
#endif
        }

        public static object GetBundleDetail(string reportPath, string bundleName)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(reportPath)) return new { error = "reportPath is required." };
            if (string.IsNullOrEmpty(bundleName)) return new { error = "bundleName is required." };
            if (!File.Exists(reportPath))         return new { error = $"Report file not found: {reportPath}" };

            BuildReport report;
            try { report = BuildReport.Deserialize(File.ReadAllText(reportPath)); }
            catch (Exception ex) { return new { error = $"Failed to deserialize report: {ex.Message}" }; }

            ReportBundleInfo info;
            try { info = report.GetBundleInfo(bundleName); }
            catch (Exception ex) { return new { error = ex.Message }; }

            return new
            {
                bundleName = info.BundleName,
                warnings = ReportVersionWarnings(report),
                fileName = info.FileName,
                fileSize = info.FileSize,
                fileHash = info.FileHash,
                fileCRC = YooCompat.FileCrc(info),
                encrypted = info.Encrypted,
                tags = info.Tags,
                dependBundles = info.DependBundles,
                referenceBundles = info.ReferenceBundles,
                bundleContents = info.BundleContents?.Select(a => new
                {
                    assetPath = a.AssetPath,
                    assetGUID = a.AssetGUID,
                    fileExtension = a.FileExtension
                }).ToArray()
            };
#endif
        }

        public static object ListReportAssets(
            string reportPath,
            string filterBundle = null,
            string filterTag = null,
            string search = null,
            string sortBy = "path",
            int limit = 100,
            int offset = 0)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (!AssetSortKeys.Contains((sortBy ?? "path").ToLowerInvariant()))
                return SkillParamUtil.InvalidValueError(sortBy, "sortBy", new[] { "path", "size", "bundle", "dependCount" });
            var reportError = TryLoadReport(reportPath, out var report);
            if (reportError != null) return reportError;
            IEnumerable<ReportAssetInfo> assets = report.AssetInfos ?? new List<ReportAssetInfo>();
            if (!string.IsNullOrEmpty(filterBundle))
                assets = assets.Where(a => a.MainBundleName == filterBundle);
            if (!string.IsNullOrEmpty(filterTag))
                assets = assets.Where(a => a.AssetTags != null && a.AssetTags.Contains(filterTag));
            if (!string.IsNullOrEmpty(search))
                assets = assets.Where(a =>
                    (a.AssetPath != null && a.AssetPath.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (a.Address != null && a.Address.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0));
            switch ((sortBy ?? "path").ToLowerInvariant())
            {
                case "size": assets = assets.OrderByDescending(a => a.MainBundleSize); break;
                case "bundle": assets = assets.OrderBy(a => a.MainBundleName); break;
                case "dependcount": assets = assets.OrderByDescending(a => a.DependAssets?.Count ?? 0); break;
                default: assets = assets.OrderBy(a => a.AssetPath); break; // "path"
            }
            var materialized = assets.ToArray();
            var page = materialized.Skip(Math.Max(0, offset)).Take(Math.Max(1, limit)).ToArray();
            return new
            {
                reportPath,
                warnings = ReportVersionWarnings(report),
                total = materialized.Length,
                returned = page.Length,
                offset,
                limit,
                items = page.Select(a => new
                {
                    address = a.Address,
                    assetPath = a.AssetPath,
                    assetGUID = YooCompat.AssetGuid(a),
                    assetTags = a.AssetTags,
                    mainBundleName = a.MainBundleName,
                    mainBundleSize = a.MainBundleSize,
                    dependAssetCount = a.DependAssets?.Count ?? 0,
                    dependBundleCount = a.DependBundles?.Count ?? 0
                }).ToArray()
            };
#endif
        }

        public static object GetAssetDetail(string reportPath, string assetPath = null, string address = null)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var reportError = TryLoadReport(reportPath, out var report);
            if (reportError != null) return reportError;
            var asset = (report.AssetInfos ?? new List<ReportAssetInfo>()).FirstOrDefault(a =>
                (!string.IsNullOrEmpty(assetPath) && a.AssetPath == assetPath) ||
                (!string.IsNullOrEmpty(address) && a.Address == address));
            if (asset == null) return new { error = "Asset not found. Provide assetPath or address from yooasset_report:assets." };
            return new
            {
                address = asset.Address,
                warnings = ReportVersionWarnings(report),
                assetPath = asset.AssetPath,
                assetGUID = YooCompat.AssetGuid(asset),
                assetTags = asset.AssetTags,
                mainBundleName = asset.MainBundleName,
                mainBundleSize = asset.MainBundleSize,
                dependBundles = asset.DependBundles,
                dependAssets = asset.DependAssets?.Select(a => new
                {
                    assetPath = a.AssetPath,
                    assetGUID = a.AssetGUID,
                    fileExtension = a.FileExtension
                }).ToArray()
            };
#endif
        }

        public static object GetDependencyGraph(string reportPath, string rootBundle = null, string rootAssetPath = null, int maxNodes = 200)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var reportError = TryLoadReport(reportPath, out var report);
            if (reportError != null) return reportError;
            var nodes = new Dictionary<string, object>(StringComparer.Ordinal);
            var edges = new List<object>();
            void AddNode(string id, string kind, string label)
            {
                if (nodes.Count >= Math.Max(1, maxNodes) || nodes.ContainsKey(id)) return;
                nodes[id] = new { id, kind, label };
            }
            foreach (var bundle in report.BundleInfos ?? new List<ReportBundleInfo>())
            {
                if (!string.IsNullOrEmpty(rootBundle) && bundle.BundleName != rootBundle &&
                    !(bundle.DependBundles?.Contains(rootBundle) ?? false) &&
                    !(bundle.ReferenceBundles?.Contains(rootBundle) ?? false))
                    continue;
                AddNode($"bundle:{bundle.BundleName}", "bundle", bundle.BundleName);
                foreach (var dep in bundle.DependBundles ?? new List<string>())
                {
                    AddNode($"bundle:{dep}", "bundle", dep);
                    edges.Add(new { from = $"bundle:{bundle.BundleName}", to = $"bundle:{dep}", relation = "dependsOnBundle" });
                }
                foreach (var asset in bundle.BundleContents ?? new List<YooEditorAssetInfo>())
                {
                    if (!string.IsNullOrEmpty(rootAssetPath) && asset.AssetPath != rootAssetPath) continue;
                    AddNode($"asset:{asset.AssetPath}", "asset", asset.AssetPath);
                    edges.Add(new { from = $"bundle:{bundle.BundleName}", to = $"asset:{asset.AssetPath}", relation = "containsAsset" });
                }
            }
            foreach (var asset in report.AssetInfos ?? new List<ReportAssetInfo>())
            {
                if (!string.IsNullOrEmpty(rootAssetPath) && asset.AssetPath != rootAssetPath) continue;
                AddNode($"asset:{asset.AssetPath}", "asset", asset.AssetPath);
                AddNode($"bundle:{asset.MainBundleName}", "bundle", asset.MainBundleName);
                edges.Add(new { from = $"asset:{asset.AssetPath}", to = $"bundle:{asset.MainBundleName}", relation = "mainBundle" });
                foreach (var dep in asset.DependAssets ?? new List<YooEditorAssetInfo>())
                {
                    AddNode($"asset:{dep.AssetPath}", "asset", dep.AssetPath);
                    edges.Add(new { from = $"asset:{asset.AssetPath}", to = $"asset:{dep.AssetPath}", relation = "dependsOnAsset" });
                }
            }
            return new { reportPath, warnings = ReportVersionWarnings(report), nodeCount = nodes.Count, edgeCount = edges.Count, nodes = nodes.Values.ToArray(), edges = edges.ToArray() };
#endif
        }

        public static object CompareBuildReports(string oldReportPath, string newReportPath, int limit = 100)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            var oldError = TryLoadReport(oldReportPath, out var oldReport);
            if (oldError != null) return oldError;
            var newError = TryLoadReport(newReportPath, out var newReport);
            if (newError != null) return newError;
            var oldBundles = (oldReport.BundleInfos ?? new List<ReportBundleInfo>()).ToDictionary(b => b.BundleName, b => b, StringComparer.Ordinal);
            var newBundles = (newReport.BundleInfos ?? new List<ReportBundleInfo>()).ToDictionary(b => b.BundleName, b => b, StringComparer.Ordinal);
            var oldAssets = new HashSet<string>((oldReport.AssetInfos ?? new List<ReportAssetInfo>()).Select(a => a.AssetPath), StringComparer.Ordinal);
            var newAssets = new HashSet<string>((newReport.AssetInfos ?? new List<ReportAssetInfo>()).Select(a => a.AssetPath), StringComparer.Ordinal);
            var changedBundles = newBundles.Keys.Intersect(oldBundles.Keys)
                .Select(name => new { name, oldSize = oldBundles[name].FileSize, newSize = newBundles[name].FileSize, delta = newBundles[name].FileSize - oldBundles[name].FileSize })
                .Where(x => x.delta != 0)
                .OrderByDescending(x => Math.Abs(x.delta))
                .Take(Math.Max(1, limit))
                .ToArray();
            return new
            {
                oldReportPath,
                newReportPath,
                warnings = ReportVersionWarnings(oldReport, newReport),
                bundleDiff = new
                {
                    added = newBundles.Keys.Except(oldBundles.Keys).Take(limit).ToArray(),
                    removed = oldBundles.Keys.Except(newBundles.Keys).Take(limit).ToArray(),
                    changed = changedBundles
                },
                assetDiff = new
                {
                    added = newAssets.Except(oldAssets).Take(limit).ToArray(),
                    removed = oldAssets.Except(newAssets).Take(limit).ToArray()
                },
                totalSizeDelta = (newReport.Summary?.AllBundleTotalSize ?? 0) - (oldReport.Summary?.AllBundleTotalSize ?? 0)
            };
#endif
        }

        public static object ListIndependAssets(string reportPath, int limit = 100, int offset = 0)
        {
#if !YOO_ASSET_ANY
            return NoYooAsset();
#else
            if (string.IsNullOrEmpty(reportPath)) return new { error = "reportPath is required." };
            if (!File.Exists(reportPath))         return new { error = $"Report file not found: {reportPath}" };

            BuildReport report;
            try { report = BuildReport.Deserialize(File.ReadAllText(reportPath)); }
            catch (Exception ex) { return new { error = $"Failed to deserialize report: {ex.Message}" }; }

            var all = YooCompat.IndependentAssets(report) ?? new List<YooIndependentAsset>();
            var page = all.Skip(Math.Max(0, offset)).Take(Math.Max(1, limit)).ToArray();

            return new
            {
                reportPath,
                warnings = ReportVersionWarnings(report),
                total = all.Count,
                returned = page.Length,
                offset,
                limit,
                items = page.Select(a => new
                {
                    assetPath = a.AssetPath,
                    assetGUID = YooCompat.AssetGuid(a),
                    assetType = a.AssetType,
                    fileSize = a.FileSize
                }).ToArray()
            };
#endif
        }

#if YOO_ASSET_ANY
        [InitializeOnLoadMethod]
        private static void RestoreRuntimeValidationJobsAfterReload()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            try
            {
                RestoreRuntimeValidationJobs();
            }
            catch (System.Exception ex)
            {
                SkillsLogger.LogError("YooAssetSkills restore-after-reload failed: " + ex);
            }
        }

        private static void PersistRuntimeValidationJobs()
        {
            if (RuntimeValidationJobs.Count == 0)
            {
                EditorPrefs.DeleteKey(RuntimeValidationJobsPrefKey);
                return;
            }

            var states = RuntimeValidationJobs.Values.Select(job => new RuntimeValidationJobState
            {
                JobId = job.JobId,
                PackageName = job.PackageName,
                AssetLocation = job.AssetLocation,
                RestoreEditMode = job.RestoreEditMode,
                StartedPlayMode = job.StartedPlayMode,
                Cleanup = job.Cleanup,
                CheckDownloader = job.CheckDownloader,
                DownloadingMaxNumber = job.DownloadingMaxNumber,
                FailedTryAgain = job.FailedTryAgain,
                Status = ToPayloadValue(job.Status),
                Stage = ToPayloadValue(job.Stage),
                Progress = job.Progress,
                Error = job.Error,
                Result = job.Result
            }).ToArray();
            EditorPrefs.SetString(RuntimeValidationJobsPrefKey, JsonConvert.SerializeObject(states));
        }

        private static void RestoreRuntimeValidationJobs()
        {
            if (!EditorPrefs.HasKey(RuntimeValidationJobsPrefKey) || RuntimeValidationJobs.Count > 0)
                return;

            RuntimeValidationJobState[] states;
            try
            {
                states = JsonConvert.DeserializeObject<RuntimeValidationJobState[]>(
                    EditorPrefs.GetString(RuntimeValidationJobsPrefKey));
            }
            catch
            {
                EditorPrefs.DeleteKey(RuntimeValidationJobsPrefKey);
                return;
            }

            if (states == null || states.Length == 0)
                return;

            foreach (var state in states)
            {
                if (string.IsNullOrEmpty(state.JobId) || string.IsNullOrEmpty(state.PackageName))
                    continue;

                RuntimeValidationJobs[state.JobId] = new RuntimeValidationJob
                {
                    JobId = state.JobId,
                    PackageName = state.PackageName,
                    AssetLocation = state.AssetLocation,
                    RestoreEditMode = state.RestoreEditMode,
                    StartedPlayMode = state.StartedPlayMode,
                    Cleanup = state.Cleanup,
                    CheckDownloader = state.CheckDownloader,
                    DownloadingMaxNumber = Math.Max(1, state.DownloadingMaxNumber),
                    FailedTryAgain = Math.Max(0, state.FailedTryAgain),
                    Status = ParseStatus(state.Status),
                    Stage = ParseStage(state.Stage),
                    Progress = state.Progress,
                    Error = state.Error,
                    Result = state.Result ?? new Dictionary<string, object>()
                };
            }

            if (RuntimeValidationJobs.Values.Any(job => job.Status != RuntimeValidationStatus.Completed && job.Status != RuntimeValidationStatus.Failed))
                EnsureRuntimeValidationUpdateHooked();
        }

        private static YooCollectorPackage FindCollectorPackage(string packageName)
        {
            return YooCollectorSettingData.Setting.Packages
                .FirstOrDefault(p => p.PackageName == packageName);
        }

        private static YooCollectorGroup FindCollectorGroup(YooCollectorPackage package, string groupName)
        {
            return package?.Groups.FirstOrDefault(g => g.GroupName == groupName);
        }

        private static YooCollector FindCollector(YooCollectorGroup group, string collectPath)
        {
            return group?.Collectors.FirstOrDefault(c => c.CollectPath == collectPath);
        }

        private static object ResolveCollectorGroup(
            string packageName,
            string groupName,
            out YooCollectorPackage package,
            out YooCollectorGroup group)
        {
            package = FindCollectorPackage(packageName);
            group = null;
            if (package == null) return new { error = $"Package '{packageName}' not found." };
            group = FindCollectorGroup(package, groupName);
            if (group == null) return new { error = $"Group '{groupName}' not found in package '{packageName}'." };
            return null;
        }

        private static object ValidateCollectorArguments(
            string collectPath,
            string collectorType,
            string addressRule,
            string packRule,
            string filterRule,
            out ECollectorType eType)
        {
            eType = ECollectorType.None;
            if (string.IsNullOrEmpty(collectPath)) return new { error = "collectPath is required." };
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(collectPath) == null)
                return new { error = $"collectPath '{collectPath}' does not resolve to a valid asset." };
            if (!Enum.TryParse<ECollectorType>(collectorType, out eType))
                return new { error = $"Unknown collectorType: {collectorType}. Available: MainAssetCollector, StaticAssetCollector, DependAssetCollector." };
            if (!YooCollectorSettingData.HasAddressRuleName(addressRule))
                return new { error = $"Unknown addressRule: {addressRule}." };
            if (!YooCompat.HasPackRule(packRule))
                return new { error = $"Unknown packRule: {packRule}." };
            if (!YooCompat.HasFilterRule(filterRule))
                return new { error = $"Unknown filterRule: {filterRule}." };
            return null;
        }

        private static object TryLoadReport(string reportPath, out BuildReport report)
        {
            report = null;
            if (string.IsNullOrEmpty(reportPath)) return new { error = "reportPath is required." };
            if (!File.Exists(reportPath)) return new { error = $"Report file not found: {reportPath}" };
            try
            {
                report = BuildReport.Deserialize(File.ReadAllText(reportPath));
                return null;
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to deserialize report: {ex.Message}" };
            }
        }

        /// <summary>
        /// One warning per foreign YooAsset major version among <paramref name="reports"/>. Reports are JsonUtility field
        /// dumps, so a field renamed between 2.x and 3.x deserializes as empty or zero instead of failing.
        /// </summary>
        private static string[] ReportVersionWarnings(params BuildReport[] reports)
        {
            return reports
                .Select(r => r?.Summary?.YooVersion)
                .Where(v => !string.IsNullOrEmpty(v) && int.TryParse(v.Split('.')[0], out var major) && major != YooCompat.Major)
                .Distinct(StringComparer.Ordinal)
                .Select(v => $"Report written by YooAsset {v}, but the installed package is on the {YooCompat.Major}.x line: " +
                             "fields renamed between 2.x and 3.x (IndependAssets/IndependentAssets, FileCRC/FileCrc, AssetGUID/AssetGuid) " +
                             "read back empty or zero. Read the report with the YooAsset major version that wrote it.")
                .ToArray();
        }

        private static void EnsureRuntimeValidationUpdateHooked()
        {
            if (_runtimeValidationUpdateHooked) return;
            EditorApplication.update += ProcessRuntimeValidationJobs;
            _runtimeValidationUpdateHooked = true;
        }

        private static void ProcessRuntimeValidationJobs()
        {
            foreach (var job in RuntimeValidationJobs.Values.ToArray())
            {
                if (job.Status == RuntimeValidationStatus.Completed || job.Status == RuntimeValidationStatus.Failed)
                    continue;

                try
                {
                    ProcessRuntimeValidationJob(job);
                }
                catch (Exception ex)
                {
                    // When YooAsset's own build/collector code fails inside a reflection call,
                    // this surfaces as a System.Reflection.TargetInvocationException, whose
                    // Message is just the generic "Exception has been thrown by the target of an
                    // invocation." — the real reason is in InnerException.
                    // Unwrapping one layer here lets FailRuntimeValidationJob's error text (the
                    // only place a job's failure reason is visible, since job_status/job_list
                    // can't see these jobs at all) say something the caller can act on.
                    var innermost = ex;
                    while (innermost.InnerException != null)
                        innermost = innermost.InnerException;
                    FailRuntimeValidationJob(job, innermost.Message, innermost.GetType().Name);
                }
            }

            if (RuntimeValidationJobs.Values.All(j => j.Status == RuntimeValidationStatus.Completed || j.Status == RuntimeValidationStatus.Failed))
            {
                EditorApplication.update -= ProcessRuntimeValidationJobs;
                _runtimeValidationUpdateHooked = false;
            }
        }

        private static void ProcessRuntimeValidationJob(RuntimeValidationJob job)
        {
            if (job.Stage == RuntimeValidationStage.WaitingPlayMode)
            {
                job.Status = RuntimeValidationStatus.Running;
                job.Progress = 5;
                if (!EditorApplication.isPlaying)
                {
                    // If a previous domain reload already attempted to enter Play Mode and
                    // evidently didn't, fail outright rather than looping forever.
                    if (job.StartedPlayMode)
                    {
                        FailRuntimeValidationJob(job, "Play Mode did not start after restore; aborting validation.", "PlayModeStartFailed");
                        return;
                    }

                    job.StartedPlayMode = true;
                    job.Status = RuntimeValidationStatus.Running;
                    PersistRuntimeValidationJobs();
                    if (!EditorApplication.isPlayingOrWillChangePlaymode)
                        EditorApplication.isPlaying = true;
                    return;
                }
                job.Stage = RuntimeValidationStage.InitializeYooAssets;
            }

            if (!EditorApplication.isPlaying)
                return;

            if (job.Stage == RuntimeValidationStage.InitializeYooAssets)
            {
                job.Progress = 15;
                if (!YooCompat.IsInitialized)
                    YooAssets.Initialize();

                var packageRoot = YooCompat.SimulateBuild(job.PackageName);
                var package = YooAssets.ContainsPackage(job.PackageName)
                    ? YooAssets.GetPackage(job.PackageName)
                    : YooAssets.CreatePackage(job.PackageName);
#if !YOO_ASSET_3
                // 3.x dropped the default-package shortcut API together with YooAssetsExtension.
                YooAssets.SetDefaultPackage(package);
#endif
                job.Package = package;
                job.Result["packageRootDirectory"] = packageRoot;
                job.InitializeOperation = YooCompat.InitializeEditorSimulate(package, packageRoot);
                job.Stage = RuntimeValidationStage.WaitInitialize;
                return;
            }

            if (job.Stage == RuntimeValidationStage.WaitInitialize)
            {
                job.Progress = 35;
                if (!job.InitializeOperation.IsDone) return;
                if (job.InitializeOperation.Status != YooCompat.Succeeded)
                {
                    FailRuntimeValidationJob(job, job.InitializeOperation.Error, "InitializationFailed");
                    return;
                }
                job.Result["initialized"] = true;
                job.RequestVersionOperation = job.Package.RequestPackageVersionAsync();
                job.Stage = RuntimeValidationStage.WaitPackageVersion;
                return;
            }

            if (job.Stage == RuntimeValidationStage.WaitPackageVersion)
            {
                job.Progress = 45;
                if (!job.RequestVersionOperation.IsDone) return;
                if (job.RequestVersionOperation.Status != YooCompat.Succeeded)
                {
                    FailRuntimeValidationJob(job, job.RequestVersionOperation.Error, "RequestPackageVersionFailed");
                    return;
                }

                job.Result["packageVersion"] = job.RequestVersionOperation.PackageVersion;
                job.UpdateManifestOperation = YooCompat.LoadManifest(job.Package, job.RequestVersionOperation.PackageVersion);
                job.Stage = RuntimeValidationStage.WaitManifest;
                return;
            }

            if (job.Stage == RuntimeValidationStage.WaitManifest)
            {
                job.Progress = 50;
                if (!job.UpdateManifestOperation.IsDone) return;
                if (job.UpdateManifestOperation.Status != YooCompat.Succeeded)
                {
                    FailRuntimeValidationJob(job, job.UpdateManifestOperation.Error, "UpdateManifestFailed");
                    return;
                }

                job.Result["manifestUpdated"] = true;
                job.Result["packageValid"] = job.Package.PackageValid;
                job.Stage = RuntimeValidationStage.LoadAsset;
                return;
            }

            if (job.Stage == RuntimeValidationStage.LoadAsset)
            {
                job.Progress = 55;
                var location = job.AssetLocation;
                if (string.IsNullOrEmpty(location))
                {
                    var first = job.Package.GetAllAssetInfos().FirstOrDefault(a => a != null && YooCompat.IsValid(a));
                    location = first?.Address;
                    if (string.IsNullOrEmpty(location)) location = first?.AssetPath;
                }

                if (string.IsNullOrEmpty(location))
                {
                    job.Result["assetLoadSkipped"] = true;
                    job.Stage = RuntimeValidationStage.CheckDownloader;
                    return;
                }

                job.Result["assetLocation"] = location;
                job.Result["locationValid"] = YooCompat.IsLocationValid(job.Package, location);
                if (!(bool)job.Result["locationValid"])
                {
                    FailRuntimeValidationJob(job, $"Location is invalid: {location}", "InvalidLocation");
                    return;
                }

                job.AssetHandle = job.Package.LoadAssetAsync(location);
                job.Stage = RuntimeValidationStage.WaitAsset;
                return;
            }

            if (job.Stage == RuntimeValidationStage.WaitAsset)
            {
                if (!job.AssetHandle.IsDone) return;
                if (job.AssetHandle.Status != YooCompat.Succeeded)
                {
                    FailRuntimeValidationJob(job, YooCompat.Error(job.AssetHandle), "AssetLoadFailed");
                    return;
                }
                job.Result["assetLoaded"] = job.AssetHandle.AssetObject != null;
                job.Result["assetName"] = job.AssetHandle.AssetObject ? job.AssetHandle.AssetObject.name : null;
                job.Result["assetType"] = job.AssetHandle.AssetObject ? job.AssetHandle.AssetObject.GetType().Name : null;
                job.AssetHandle.Release();
                job.Result["assetHandleReleased"] = true;
                job.Stage = RuntimeValidationStage.CheckDownloader;
                return;
            }

            if (job.Stage == RuntimeValidationStage.CheckDownloader)
            {
                job.Progress = 70;
                if (!job.CheckDownloader)
                {
                    job.Result["downloadSkipped"] = true;
                    job.Stage = RuntimeValidationStage.Cleanup;
                    return;
                }
                job.Downloader = YooCompat.CreateDownloader(job.Package, job.DownloadingMaxNumber, job.FailedTryAgain);
                job.Result["downloadTotalCount"] = job.Downloader.TotalDownloadCount;
                job.Result["downloadTotalBytes"] = job.Downloader.TotalDownloadBytes;
                YooCompat.StartDownload(job.Downloader);
                job.Stage = RuntimeValidationStage.WaitDownloader;
                return;
            }

            if (job.Stage == RuntimeValidationStage.WaitDownloader)
            {
                if (!job.Downloader.IsDone) return;
                job.Result["downloadStatus"] = job.Downloader.Status.ToString();
                job.Result["downloadError"] = job.Downloader.Error;
                if (job.Downloader.Status != YooCompat.Succeeded)
                {
                    FailRuntimeValidationJob(job, job.Downloader.Error, "DownloaderFailed");
                    return;
                }
                job.Stage = RuntimeValidationStage.Cleanup;
                return;
            }

            if (job.Stage == RuntimeValidationStage.Cleanup)
            {
                job.Progress = 85;
                if (!job.Cleanup)
                {
                    CompleteRuntimeValidationJob(job);
                    return;
                }
                job.DestroyOperation = YooCompat.DestroyPackage(job.Package);
                job.Stage = RuntimeValidationStage.WaitDestroy;
                return;
            }

            if (job.Stage == RuntimeValidationStage.WaitDestroy)
            {
                if (!job.DestroyOperation.IsDone) return;
                job.Result["destroyStatus"] = job.DestroyOperation.Status.ToString();
                YooCompat.RemovePackage(job.Package);
                YooAssets.Destroy();
                CompleteRuntimeValidationJob(job);
            }
        }

        private static void CompleteRuntimeValidationJob(RuntimeValidationJob job)
        {
            job.Progress = 100;
            job.Stage = RuntimeValidationStage.Completed;
            job.Status = RuntimeValidationStatus.Completed;
            job.Result["completedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            PersistRuntimeValidationJobs();
            if (job.RestoreEditMode && job.StartedPlayMode && EditorApplication.isPlaying)
                EditorApplication.isPlaying = false;
        }

        private static void FailRuntimeValidationJob(RuntimeValidationJob job, string error, string errorType)
        {
            job.Status = RuntimeValidationStatus.Failed;
            job.Stage = RuntimeValidationStage.Failed;
            job.Error = error;
            job.Result["errorType"] = errorType;
            job.Result["failedAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            try
            {
                job.AssetHandle?.Release();
                if (job.Package != null && job.Package.InitializeStatus != EOperationStatus.None)
                    YooCompat.DestroyPackage(job.Package);
                if (YooCompat.IsInitialized)
                    YooAssets.Destroy();
            }
            catch { /* best-effort cleanup */ }
            PersistRuntimeValidationJobs();
            if (job.RestoreEditMode && job.StartedPlayMode && EditorApplication.isPlaying)
                EditorApplication.isPlaying = false;
        }

        private static object SafeCall(Func<object> func)
        {
            try { return func(); }
            catch (Exception ex) { return $"ERROR: {ex.Message}"; }
        }

        /// <summary>
        /// Members renamed or reshaped between YooAsset 2.x and 3.x; type renames are the using aliases at the top of the
        /// file. Both branches expose the same signatures so skill bodies never branch. Keep it to one-line forwards.
        /// </summary>
        private static class YooCompat
        {
#if YOO_ASSET_3
            public const int Major = 3;
            public const string WindowMenuRoot = "YooAsset/Bundle ";
            public const EOperationStatus Succeeded = EOperationStatus.Succeeded;

            public static List<RuleDisplayName> ActiveRuleNames() => YooCollectorSettingData.GetGroupActiveRuleNames();
            public static List<RuleDisplayName> PackRuleNames() => YooCollectorSettingData.GetBundlePackRuleNames();
            public static List<RuleDisplayName> FilterRuleNames() => YooCollectorSettingData.GetAssetFilterRuleNames();
            public static List<RuleDisplayName> IgnoreRuleNames() => YooCollectorSettingData.GetAssetIgnoreRuleNames();
            public static bool HasActiveRule(string name) => YooCollectorSettingData.HasGroupActiveRuleName(name);
            public static bool HasPackRule(string name) => YooCollectorSettingData.HasBundlePackRuleName(name);
            public static bool HasFilterRule(string name) => YooCollectorSettingData.HasAssetFilterRuleName(name);
            public static bool HasIgnoreRule(string name) => YooCollectorSettingData.HasAssetIgnoreRuleName(name);

            public static void SetBundledFiles(BuildParameters parameters, string root, YooCopyOption option, string copyParams)
            {
                parameters.BundledFileRoot = root;
                parameters.BundledCopyOption = option;
                parameters.BundledCopyParams = copyParams;
            }

            // The skills keep their 2.x parameter names: BuildinFileCopy* became BundledCopy*, and the encryption /
            // manifest process / manifest restore services became bundle encryptor / manifest encryptor / manifest decryptor.
            public static YooCopyOption GetCopyOption(string package, string pipeline) => YooBuilderSetting.GetPackageBundledCopyOption(package, pipeline);
            public static string GetCopyParams(string package, string pipeline) => YooBuilderSetting.GetPackageBundledCopyParams(package, pipeline);
            public static string GetEncryptionClass(string package, string pipeline) => YooBuilderSetting.GetPackageBundleEncryptorClassName(package, pipeline);
            public static string GetManifestProcessClass(string package, string pipeline) => YooBuilderSetting.GetPackageManifestEncryptorClassName(package, pipeline);
            public static string GetManifestRestoreClass(string package, string pipeline) => YooBuilderSetting.GetPackageManifestDecryptorClassName(package, pipeline);
            public static void SetCopyOption(string package, string pipeline, YooCopyOption value) => YooBuilderSetting.SetPackageBundledCopyOption(package, pipeline, value);
            public static void SetCopyParams(string package, string pipeline, string value) => YooBuilderSetting.SetPackageBundledCopyParams(package, pipeline, value);
            public static void SetEncryptionClass(string package, string pipeline, string value) => YooBuilderSetting.SetPackageBundleEncryptorClassName(package, pipeline, value);
            public static void SetManifestProcessClass(string package, string pipeline, string value) => YooBuilderSetting.SetPackageManifestEncryptorClassName(package, pipeline, value);
            public static void SetManifestRestoreClass(string package, string pipeline, string value) => YooBuilderSetting.SetPackageManifestDecryptorClassName(package, pipeline, value);

            // BuildBundleType defaults to EBundleType.None, which BuildParameters.CheckBuildParameters rejects.
            public static string SimulateBuild(string packageName) =>
                BundleSimulateBuilder.SimulateBuild(new PackageBuildParameters(packageName)
                {
                    BuildPipelineName = EBuildPipeline.EditorSimulateBuildPipeline.ToString(),
                    BuildBundleType = (int)EBundleType.VirtualAssetBundle
                }).PackageRootDirectory;

            public static uint FileCrc(ReportBundleInfo bundle) => bundle.FileCrc;
            public static string AssetGuid(ReportAssetInfo asset) => asset.AssetGuid;
            public static string AssetGuid(YooIndependentAsset asset) => asset.AssetGuid;
            public static List<YooIndependentAsset> IndependentAssets(BuildReport report) => report.IndependentAssets;

            public static bool IsInitialized => YooAssets.IsInitialized;

            public static YooInitializeOperation InitializeEditorSimulate(ResourcePackage package, string packageRoot) =>
                package.InitializePackageAsync(new EditorSimulateModeOptions
                {
                    AutoUnloadBundleWhenUnused = true,
                    EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(packageRoot)
                });

            // 60 s is the 2.x UpdatePackageManifestAsync default; 3.x makes the timeout mandatory.
            public static YooManifestOperation LoadManifest(ResourcePackage package, string version) =>
                package.LoadPackageManifestAsync(new LoadPackageManifestOptions(version, 60));

            public static bool IsValid(YooAsset.AssetInfo info) => info.IsValid;
            public static bool IsLocationValid(ResourcePackage package, string location) => package.IsLocationValid(location);
            public static string Error(AssetHandle handle) => handle.Error;

            public static ResourceDownloaderOperation CreateDownloader(ResourcePackage package, int maxConcurrency, int retryCount) =>
                package.CreateResourceDownloader(new ResourceDownloaderOptions(maxConcurrency, retryCount));

            public static void StartDownload(ResourceDownloaderOperation downloader) => downloader.StartDownload();
            public static YooDestroyOperation DestroyPackage(ResourcePackage package) => package.DestroyPackageAsync();

            // 3.x throws for a package that is not destroyed yet, where 2.x logs and refuses; keep the refusal.
            public static void RemovePackage(ResourcePackage package)
            {
                if (package.InitializeStatus == EOperationStatus.None)
                    YooAssets.RemovePackage(package.PackageName);
            }
#else
            public const int Major = 2;
            public const string WindowMenuRoot = "YooAsset/AssetBundle ";
            public const EOperationStatus Succeeded = EOperationStatus.Succeed;

            public static List<RuleDisplayName> ActiveRuleNames() => YooCollectorSettingData.GetActiveRuleNames();
            public static List<RuleDisplayName> PackRuleNames() => YooCollectorSettingData.GetPackRuleNames();
            public static List<RuleDisplayName> FilterRuleNames() => YooCollectorSettingData.GetFilterRuleNames();
            public static List<RuleDisplayName> IgnoreRuleNames() => YooCollectorSettingData.GetIgnoreRuleNames();
            public static bool HasActiveRule(string name) => YooCollectorSettingData.HasActiveRuleName(name);
            public static bool HasPackRule(string name) => YooCollectorSettingData.HasPackRuleName(name);
            public static bool HasFilterRule(string name) => YooCollectorSettingData.HasFilterRuleName(name);
            public static bool HasIgnoreRule(string name) => YooCollectorSettingData.HasIgnoreRuleName(name);

            public static void SetBundledFiles(BuildParameters parameters, string root, YooCopyOption option, string copyParams)
            {
                parameters.BuildinFileRoot = root;
                parameters.BuildinFileCopyOption = option;
                parameters.BuildinFileCopyParams = copyParams;
            }

            public static YooCopyOption GetCopyOption(string package, string pipeline) => YooBuilderSetting.GetPackageBuildinFileCopyOption(package, pipeline);
            public static string GetCopyParams(string package, string pipeline) => YooBuilderSetting.GetPackageBuildinFileCopyParams(package, pipeline);
            public static string GetEncryptionClass(string package, string pipeline) => YooBuilderSetting.GetPackageEncyptionServicesClassName(package, pipeline);
            public static string GetManifestProcessClass(string package, string pipeline) => YooBuilderSetting.GetPackageManifestProcessServicesClassName(package, pipeline);
            public static string GetManifestRestoreClass(string package, string pipeline) => YooBuilderSetting.GetPackageManifestRestoreServicesClassName(package, pipeline);
            public static void SetCopyOption(string package, string pipeline, YooCopyOption value) => YooBuilderSetting.SetPackageBuildinFileCopyOption(package, pipeline, value);
            public static void SetCopyParams(string package, string pipeline, string value) => YooBuilderSetting.SetPackageBuildinFileCopyParams(package, pipeline, value);
            public static void SetEncryptionClass(string package, string pipeline, string value) => YooBuilderSetting.SetPackageEncyptionServicesClassName(package, pipeline, value);
            public static void SetManifestProcessClass(string package, string pipeline, string value) => YooBuilderSetting.SetPackageManifestProcessServicesClassName(package, pipeline, value);
            public static void SetManifestRestoreClass(string package, string pipeline, string value) => YooBuilderSetting.SetPackageManifestRestoreServicesClassName(package, pipeline, value);

            public static string SimulateBuild(string packageName) =>
                AssetBundleSimulateBuilder.SimulateBuild(new PackageInvokeBuildParam(packageName)
                {
                    BuildPipelineName = EBuildPipeline.EditorSimulateBuildPipeline.ToString()
                }).PackageRootDirectory;

            public static uint FileCrc(ReportBundleInfo bundle) => bundle.FileCRC;
            public static string AssetGuid(ReportAssetInfo asset) => asset.AssetGUID;
            public static string AssetGuid(YooIndependentAsset asset) => asset.AssetGUID;
            public static List<YooIndependentAsset> IndependentAssets(BuildReport report) => report.IndependAssets;

            public static bool IsInitialized => YooAssets.Initialized;

            public static YooInitializeOperation InitializeEditorSimulate(ResourcePackage package, string packageRoot) =>
                package.InitializeAsync(new EditorSimulateModeParameters
                {
                    AutoUnloadBundleWhenUnused = true,
                    EditorFileSystemParameters = FileSystemParameters.CreateDefaultEditorFileSystemParameters(packageRoot)
                });

            public static YooManifestOperation LoadManifest(ResourcePackage package, string version) => package.UpdatePackageManifestAsync(version);

            public static bool IsValid(YooAsset.AssetInfo info) => !info.IsInvalid;
            public static bool IsLocationValid(ResourcePackage package, string location) => package.CheckLocationValid(location);
            public static string Error(AssetHandle handle) => handle.LastError;

            public static ResourceDownloaderOperation CreateDownloader(ResourcePackage package, int maxConcurrency, int retryCount) =>
                package.CreateResourceDownloader(maxConcurrency, retryCount);

            public static void StartDownload(ResourceDownloaderOperation downloader) => downloader.BeginDownload();
            public static YooDestroyOperation DestroyPackage(ResourcePackage package) => package.DestroyAsync();
            public static void RemovePackage(ResourcePackage package) => YooAssets.RemovePackage(package);
#endif
        }
#endif
    }
}

// Producer:Betsy
