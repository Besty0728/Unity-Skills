using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;
using PkgInfo = UnityEditor.PackageManager.PackageInfo;

namespace UnitySkills
{
    public static partial class AdvisoryRouter
    {
        private static ProjectSnapshot GetOrInitializeSnapshot()
        {
            var testOverride = _testOverrideSnapshot;
            if (testOverride != null)
                return testOverride;

            var cached = _cachedSnapshot;
            if (cached != null)
                return cached;

            if (ImportWorkerGate.IsWorkerProcess)
                return EmptySnapshot;

            try
            {
                RefreshProjectSnapshot();
                return _cachedSnapshot ?? EmptySnapshot;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[AdvisoryRouter] Lazy snapshot init failed: {ex.GetType().Name}: {ex.Message}");
                return EmptySnapshot;
            }
        }

        private static ProjectDetectionInput CaptureLiveProjectInput()
        {
            string projectRoot = null;
            try
            {
                projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            }
            catch
            {
                // Ignore if Application.dataPath is unavailable.
            }

            string manifestJson = ReadTextIfExists(projectRoot != null ? Path.Combine(projectRoot, "Packages", "manifest.json") : Path.Combine("Packages", "manifest.json"));
            string lockJson = ReadTextIfExists(projectRoot != null ? Path.Combine(projectRoot, "Packages", "packages-lock.json") : Path.Combine("Packages", "packages-lock.json"));

            var assemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var loadedAssemblies = AppDomain.CurrentDomain.GetAssemblies();
            foreach (var asm in loadedAssemblies)
            {
                try
                {
                    var name = asm.GetName().Name;
                    if (!string.IsNullOrEmpty(name))
                        assemblies.Add(name);
                }
                catch
                {
                    // Skip dynamic or unreadable assemblies.
                }
            }

            var anchorTypesToProbe = CollectAllAnchorTypes();
            var presentTypes = new HashSet<string>(StringComparer.Ordinal);
            Type dotweenType = null;

            foreach (var fullTypeName in anchorTypesToProbe)
            {
                var found = SkillsCommon.FindTypeByName(fullTypeName);
                if (found != null)
                {
                    presentTypes.Add(fullTypeName);
                    if (string.Equals(fullTypeName, "DG.Tweening.DOTween", StringComparison.Ordinal))
                        dotweenType = found;
                }
            }

            var resolvedVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pkgId in CollectAllKnownPackageIds())
            {
                var version = TryResolvePackageInfoVersion(pkgId);
                if (!string.IsNullOrEmpty(version))
                    resolvedVersions[pkgId] = version;
            }

            // Non-UPM DOTween exposes its version via a public const/static field `DG.Tweening.DOTween.Version`.
            if (dotweenType != null && !resolvedVersions.ContainsKey("com.demigiant.dotween"))
            {
                var dotweenVersion = TryReadStaticStringField(dotweenType, "Version");
                if (!string.IsNullOrEmpty(dotweenVersion))
                    resolvedVersions["com.demigiant.dotween"] = dotweenVersion;
            }

            return new ProjectDetectionInput
            {
                ManifestJson = manifestJson,
                PackagesLockJson = lockJson,
                ResolvedPackageVersions = resolvedVersions,
                LoadedAssemblyNames = assemblies,
                LoadedTypeFullNames = presentTypes,
                DocExistsPredicate = CreateDiskDocExistsPredicate()
            };
        }

        private static string TryResolvePackageInfoVersion(string packageId)
        {
            if (string.IsNullOrEmpty(packageId))
                return null;

            try
            {
                var cached = PackageManagerHelper.InstalledPackages;
                if (cached != null && cached.TryGetValue(packageId, out var pkg) && !string.IsNullOrEmpty(pkg?.version))
                    return pkg.version;

                var info = PkgInfo.FindForAssetPath("Packages/" + packageId);
                if (info != null && string.Equals(info.name, packageId, StringComparison.OrdinalIgnoreCase))
                    return info.version;
            }
            catch
            {
                // Ignore if PackageInfo lookup is unavailable.
            }

            return null;
        }

        private static string TryReadStaticStringField(Type type, string fieldName)
        {
            try
            {
                var field = type.GetField(fieldName, BindingFlags.Public | BindingFlags.Static);
                return field?.GetValue(null) as string;
            }
            catch
            {
                return null;
            }
        }

        private static IEnumerable<string> CollectAllAnchorTypes()
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in Entries)
            {
                foreach (var t in entry.AnchorTypes)
                {
                    if (!string.IsNullOrEmpty(t))
                        set.Add(t);
                }
            }
            foreach (var extra in ExtraOptionalPackages)
            {
                foreach (var t in extra.AnchorTypes)
                {
                    if (!string.IsNullOrEmpty(t))
                        set.Add(t);
                }
            }
            return set;
        }

        private static IEnumerable<string> CollectAllKnownPackageIds()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in Entries)
            {
                foreach (var p in entry.PackageIds)
                {
                    if (!string.IsNullOrEmpty(p))
                        set.Add(p);
                }
            }
            foreach (var extra in ExtraOptionalPackages)
            {
                foreach (var p in extra.PackageIds)
                {
                    if (!string.IsNullOrEmpty(p))
                        set.Add(p);
                }
            }
            return set;
        }

        private static string ReadTextIfExists(string path)
        {
            if (string.IsNullOrEmpty(path))
                return null;
            try
            {
                return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null;
            }
            catch
            {
                return null;
            }
        }

        private static string ResolveTemplateRoot()
        {
            if (_templateRootResolved)
                return _cachedTemplateRoot;

            _templateRootResolved = true;
            try
            {
                if (PackageRootLocator.TryGet(out var pkgRoot) && !string.IsNullOrEmpty(pkgRoot))
                {
                    var tilde = Path.GetFullPath(Path.Combine(pkgRoot, "unity-skills~"));
                    if (Directory.Exists(tilde))
                    {
                        _cachedTemplateRoot = tilde;
                        return _cachedTemplateRoot;
                    }

                    var sibling = Path.GetFullPath(Path.Combine(pkgRoot, "..", "unity-skills"));
                    if (Directory.Exists(sibling))
                    {
                        _cachedTemplateRoot = sibling;
                        return _cachedTemplateRoot;
                    }

                    var nested = Path.GetFullPath(Path.Combine(pkgRoot, "unity-skills"));
                    if (Directory.Exists(nested))
                    {
                        _cachedTemplateRoot = nested;
                        return _cachedTemplateRoot;
                    }
                }

                var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
                if (!string.IsNullOrEmpty(projectRoot))
                {
                    var devTemplate = Path.GetFullPath(Path.Combine(projectRoot, "SkillsForUnity", "unity-skills~"));
                    if (Directory.Exists(devTemplate))
                    {
                        _cachedTemplateRoot = devTemplate;
                        return _cachedTemplateRoot;
                    }

                    var repoTemplate = Path.GetFullPath(Path.Combine(projectRoot, "unity-skills"));
                    if (Directory.Exists(repoTemplate))
                    {
                        _cachedTemplateRoot = repoTemplate;
                        return _cachedTemplateRoot;
                    }
                }
            }
            catch
            {
                // Leave null; fallback checks entry.IsPlanned below.
            }

            return _cachedTemplateRoot;
        }

        private static Func<string, bool> CreateDiskDocExistsPredicate()
        {
            var templateRoot = ResolveTemplateRoot();
            if (!string.IsNullOrEmpty(templateRoot))
            {
                return relativePath =>
                {
                    if (string.IsNullOrWhiteSpace(relativePath))
                        return false;
                    var normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
                    return File.Exists(Path.Combine(templateRoot, normalized));
                };
            }

            // Fallback if the template root cannot be located: allow shipped entries.
            var shippedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in Entries)
            {
                if (entry.IsPlanned) continue;
                shippedPaths.Add(entry.DocPath);
                foreach (var alt in entry.AltDocPaths.Values)
                    shippedPaths.Add(alt);
            }
            return path => !string.IsNullOrEmpty(path) && shippedPaths.Contains(path);
        }

        private static void ParseManifestDependencies(
            string manifestJson,
            Dictionary<string, string> versions,
            Dictionary<string, string> sources)
        {
            if (string.IsNullOrWhiteSpace(manifestJson))
                return;

            try
            {
                var root = JObject.Parse(manifestJson);
                if (!(root["dependencies"] is JObject deps))
                    return;

                foreach (var prop in deps.Properties())
                {
                    var raw = prop.Value?.Type == JTokenType.String ? prop.Value.Value<string>() : null;
                    var semver = ExtractSemver(raw);
                    versions[prop.Name] = semver;
                    sources[prop.Name] = "upm_manifest";
                }
            }
            catch
            {
                // Ignore malformed manifest JSON; degrade gracefully.
            }
        }

        private static void ParseLockDependencies(
            string lockJson,
            Dictionary<string, string> versions,
            Dictionary<string, string> sources)
        {
            if (string.IsNullOrWhiteSpace(lockJson))
                return;

            try
            {
                var root = JObject.Parse(lockJson);
                if (!(root["dependencies"] is JObject deps))
                    return;

                foreach (var prop in deps.Properties())
                {
                    if (!(prop.Value is JObject depObj))
                        continue;

                    var rawVersion = depObj["version"]?.Type == JTokenType.String
                        ? depObj["version"].Value<string>()
                        : null;
                    var semver = ExtractSemver(rawVersion);

                    if (!versions.ContainsKey(prop.Name) || !string.IsNullOrEmpty(semver))
                    {
                        versions[prop.Name] = semver;
                        sources[prop.Name] = "upm_lock";
                    }
                }
            }
            catch
            {
                // Ignore malformed lockfile JSON; degrade gracefully.
            }
        }

        private static bool TryDetectEntry(
            AdvisoryDocEntry entry,
            Dictionary<string, string> packageVersions,
            Dictionary<string, string> packageSources,
            HashSet<string> loadedAssemblies,
            HashSet<string> loadedTypes,
            out string matchedPackageId,
            out string installedVersion,
            out string source)
        {
            matchedPackageId = null;
            installedVersion = null;
            source = null;

            // Priority 1: UPM manifest / packages-lock / PackageInfo match.
            foreach (var pkgId in entry.PackageIds)
            {
                if (packageVersions.TryGetValue(pkgId, out var ver))
                {
                    matchedPackageId = pkgId;
                    installedVersion = ver;
                    source = packageSources.TryGetValue(pkgId, out var s) ? s : "upm_manifest";
                    return true;
                }
            }

            // Priority 2: Loaded assembly match (non-UPM or embedded libraries).
            foreach (var asmName in entry.AssemblyNames)
            {
                if (loadedAssemblies.Contains(asmName))
                {
                    source = "assembly";
                    installedVersion = TryFindVersionByKnownPackageIds(entry.PackageIds, packageVersions);
                    return true;
                }
            }

            // Priority 3: Anchor type match (single-file installs like QFramework.cs or Asset Store DLLs).
            foreach (var anchorType in entry.AnchorTypes)
            {
                if (loadedTypes.Contains(anchorType))
                {
                    source = "anchor_type";
                    installedVersion = TryFindVersionByKnownPackageIds(entry.PackageIds, packageVersions);
                    return true;
                }
            }

            return false;
        }

        private static bool TryDetectExtraPackage(
            ExtraOptionalPackageSpec spec,
            Dictionary<string, string> packageVersions,
            Dictionary<string, string> packageSources,
            HashSet<string> loadedAssemblies,
            HashSet<string> loadedTypes,
            out string matchedPackageId,
            out string version,
            out string source)
        {
            matchedPackageId = null;
            version = null;
            source = null;

            foreach (var pkgId in spec.PackageIds)
            {
                if (packageVersions.TryGetValue(pkgId, out var ver))
                {
                    matchedPackageId = pkgId;
                    version = ver;
                    source = packageSources.TryGetValue(pkgId, out var s) ? s : "upm_manifest";
                    return true;
                }
            }

            foreach (var asmName in spec.AssemblyNames)
            {
                if (loadedAssemblies.Contains(asmName))
                {
                    matchedPackageId = spec.PackageIds.Length > 0 ? spec.PackageIds[0] : null;
                    source = "assembly";
                    return true;
                }
            }

            foreach (var anchorType in spec.AnchorTypes)
            {
                if (loadedTypes.Contains(anchorType))
                {
                    matchedPackageId = spec.PackageIds.Length > 0 ? spec.PackageIds[0] : null;
                    source = "anchor_type";
                    return true;
                }
            }

            return false;
        }

        private static string TryFindVersionByKnownPackageIds(string[] packageIds, Dictionary<string, string> packageVersions)
        {
            foreach (var pkgId in packageIds)
            {
                if (packageVersions.TryGetValue(pkgId, out var ver) && !string.IsNullOrEmpty(ver))
                    return ver;
            }
            return null;
        }

        private static string ResolveDocPath(
            AdvisoryDocEntry entry,
            string installedVersion,
            Func<string, bool> docExists,
            out string effectiveAnchoredVersion)
        {
            effectiveAnchoredVersion = entry.AnchoredVersion;

            if (!string.IsNullOrEmpty(installedVersion) && entry.AltDocPaths.Count > 0)
            {
                foreach (var kv in entry.AltDocPaths)
                {
                    if (IsVersionInRange(installedVersion, kv.Key) && docExists(kv.Value))
                    {
                        if (entry.AltAnchoredVersions.TryGetValue(kv.Key, out var altAnchor))
                            effectiveAnchoredVersion = altAnchor;
                        return kv.Value;
                    }
                }
            }

            return entry.DocPath;
        }
    }
}

// Producer:Betsy
