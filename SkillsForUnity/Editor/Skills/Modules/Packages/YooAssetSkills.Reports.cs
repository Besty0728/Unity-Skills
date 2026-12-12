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

    }
}

// Producer:Betsy
