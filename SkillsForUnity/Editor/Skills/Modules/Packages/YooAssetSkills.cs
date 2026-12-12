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
    public static partial class YooAssetSkills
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
#endif
    }
}

// Producer:Betsy
