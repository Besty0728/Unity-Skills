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

    }
}

// Producer:Betsy
