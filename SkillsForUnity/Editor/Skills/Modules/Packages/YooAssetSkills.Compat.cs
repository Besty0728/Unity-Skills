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
#if YOO_ASSET_ANY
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
