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
    public static partial class YooAssetSkills
    {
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

    }
}

// Producer:Betsy
