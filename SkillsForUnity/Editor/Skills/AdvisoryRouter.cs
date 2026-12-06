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
    /// <summary>
    /// Project-aware, read-only advisory and design-doc router.
    ///
    /// On domain load (main thread, gated by <see cref="ImportWorkerGate"/>), inspects
    /// <c>Packages/manifest.json</c>, <c>Packages/packages-lock.json</c>, resolved UPM package info,
    /// and loaded assemblies/anchor types to build an immutable project snapshot.
    /// Never modifies any host project file and never blocks the main thread.
    ///
    /// Phase 2 forward-compatibility:
    /// All 18 <c>*-design</c> entries (9 shipped in Phase 1 + 9 planned for Phase 2) and all 21 general
    /// advisory modules are registered in <see cref="Registry"/>. Before emitting any doc path from
    /// <see cref="GetActiveDesignDocs"/>, <see cref="RecommendDocs"/>, <see cref="SuggestDocsForScript"/>,
    /// or <see cref="SuggestDocsForConsoleErrors"/>, the router verifies that the target doc file exists
    /// under the shipped <c>unity-skills~</c> template root. Planned Phase 2 entries therefore never emit
    /// broken 404 paths in Phase 1, while <see cref="GetDetectedOptionalPackages"/> still detects their
    /// packages for <c>project_stack_detect</c>, and dropping their <c>MODULE.md</c> on disk in Phase 2
    /// automatically activates them with zero C# edits.
    /// </summary>
    [InitializeOnLoad]
    public static class AdvisoryRouter
    {
        public sealed class AdvisoryDocEntry
        {
            public string Id { get; }
            public string DocPath { get; }
            public IReadOnlyDictionary<string, string> AltDocPaths { get; }
            public IReadOnlyDictionary<string, string> AltAnchoredVersions { get; }
            public string[] PackageIds { get; }
            public string[] AssemblyNames { get; }
            public string[] AnchorTypes { get; }
            public string[] NamespacePrefixes { get; }
            public string[] ErrorTypeHints { get; }
            public string AnchoredVersion { get; }
            public string SupportedRange { get; }
            public string[] IntentKeywords { get; }
            public string Summary { get; }
            public bool IsDesignDoc { get; }
            public bool IsPlanned { get; }

            public AdvisoryDocEntry(
                string id,
                string docPath,
                string summary,
                bool isDesignDoc,
                bool isPlanned = false,
                IReadOnlyDictionary<string, string> altDocPaths = null,
                IReadOnlyDictionary<string, string> altAnchoredVersions = null,
                string[] packageIds = null,
                string[] assemblyNames = null,
                string[] anchorTypes = null,
                string[] namespacePrefixes = null,
                string[] errorTypeHints = null,
                string anchoredVersion = null,
                string supportedRange = null,
                string[] intentKeywords = null)
            {
                Id = id ?? throw new ArgumentNullException(nameof(id));
                DocPath = docPath ?? throw new ArgumentNullException(nameof(docPath));
                Summary = summary ?? string.Empty;
                IsDesignDoc = isDesignDoc;
                IsPlanned = isPlanned;
                AltDocPaths = altDocPaths ?? EmptyStringMap;
                AltAnchoredVersions = altAnchoredVersions ?? EmptyStringMap;
                PackageIds = packageIds ?? Array.Empty<string>();
                AssemblyNames = assemblyNames ?? Array.Empty<string>();
                AnchorTypes = anchorTypes ?? Array.Empty<string>();
                NamespacePrefixes = namespacePrefixes ?? Array.Empty<string>();
                ErrorTypeHints = errorTypeHints ?? Array.Empty<string>();
                AnchoredVersion = anchoredVersion;
                SupportedRange = supportedRange;
                IntentKeywords = intentKeywords ?? Array.Empty<string>();
            }
        }

        public sealed class ActiveDesignDoc
        {
            [JsonProperty("id")]
            public string Id { get; set; }

            [JsonProperty("doc")]
            public string Doc { get; set; }

            [JsonProperty("installedVersion", NullValueHandling = NullValueHandling.Ignore)]
            public string InstalledVersion { get; set; }

            [JsonProperty("anchoredVersion", NullValueHandling = NullValueHandling.Ignore)]
            public string AnchoredVersion { get; set; }

            [JsonProperty("drift")]
            public bool Drift { get; set; }

            [JsonProperty("driftNote", NullValueHandling = NullValueHandling.Ignore)]
            public string DriftNote { get; set; }
        }

        public sealed class RecommendedDoc
        {
            [JsonProperty("id")]
            public string Id { get; set; }

            [JsonProperty("doc")]
            public string Doc { get; set; }

            [JsonProperty("reason")]
            public string Reason { get; set; }

            [JsonProperty("activeInProject", DefaultValueHandling = DefaultValueHandling.Ignore)]
            public bool ActiveInProject { get; set; }

            [JsonProperty("installedVersion", NullValueHandling = NullValueHandling.Ignore)]
            public string InstalledVersion { get; set; }

            [JsonProperty("drift", DefaultValueHandling = DefaultValueHandling.Ignore)]
            public bool Drift { get; set; }

            [JsonProperty("driftNote", NullValueHandling = NullValueHandling.Ignore)]
            public string DriftNote { get; set; }
        }

        public sealed class DetectedPackageInfo
        {
            [JsonProperty("id")]
            public string Id { get; set; }

            [JsonProperty("packageId", NullValueHandling = NullValueHandling.Ignore)]
            public string PackageId { get; set; }

            [JsonProperty("version", NullValueHandling = NullValueHandling.Ignore)]
            public string Version { get; set; }

            [JsonProperty("source")]
            public string Source { get; set; }

            [JsonProperty("designDoc", NullValueHandling = NullValueHandling.Ignore)]
            public string DesignDoc { get; set; }

            [JsonProperty("designDocAvailable")]
            public bool DesignDocAvailable { get; set; }
        }

        internal sealed class ProjectDetectionInput
        {
            public string ManifestJson { get; set; }
            public string PackagesLockJson { get; set; }
            public IReadOnlyDictionary<string, string> ResolvedPackageVersions { get; set; }
            public IEnumerable<string> LoadedAssemblyNames { get; set; }
            public IEnumerable<string> LoadedTypeFullNames { get; set; }
            public Func<string, bool> DocExistsPredicate { get; set; }
        }

        internal sealed class ProjectSnapshot
        {
            public IReadOnlyList<ActiveDesignDoc> ActiveDesignDocs { get; }
            public IReadOnlyDictionary<string, ActiveDesignDoc> ActiveById { get; }
            public IReadOnlyList<DetectedPackageInfo> DetectedOptionalPackages { get; }
            public IReadOnlyDictionary<string, string> InstalledPackages { get; }
            public Func<string, bool> DocExists { get; }

            public ProjectSnapshot(
                IReadOnlyList<ActiveDesignDoc> activeDesignDocs,
                IReadOnlyList<DetectedPackageInfo> detectedOptionalPackages,
                IReadOnlyDictionary<string, string> installedPackages,
                Func<string, bool> docExists)
            {
                ActiveDesignDocs = activeDesignDocs ?? Array.Empty<ActiveDesignDoc>();
                var byId = new Dictionary<string, ActiveDesignDoc>(StringComparer.OrdinalIgnoreCase);
                foreach (var doc in ActiveDesignDocs)
                {
                    if (!string.IsNullOrEmpty(doc?.Id) && !byId.ContainsKey(doc.Id))
                        byId[doc.Id] = doc;
                }
                ActiveById = byId;
                DetectedOptionalPackages = detectedOptionalPackages ?? Array.Empty<DetectedPackageInfo>();
                InstalledPackages = installedPackages ?? EmptyStringMap;
                DocExists = docExists ?? (_ => false);
            }
        }

        private sealed class ExtraOptionalPackageSpec
        {
            public string Id;
            public string[] PackageIds;
            public string[] AssemblyNames;
            public string[] AnchorTypes;
        }

        private static readonly IReadOnlyDictionary<string, string> EmptyStringMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Regex UsingDirectiveRegex = new Regex(
            @"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:[A-Za-z_]\w*\s*=\s*)?(?<ns>[A-Za-z_][\w.]*)\s*;",
            RegexOptions.Compiled | RegexOptions.Multiline,
            TimeSpan.FromSeconds(1));

        private static readonly Regex CompilerErrorCodeRegex = new Regex(
            @"\b(?<code>CS\d{4})\b",
            RegexOptions.Compiled,
            TimeSpan.FromSeconds(1));

        private static readonly char[] IntentSeparators = { ' ', '+', '_', ',', '/', '\\', ':', ';', '(', ')', '[', ']', '{', '}', '\t', '\r', '\n', '?', '!' };

        // Short/ambiguous prefixes that should only match explicit `using` lines (not arbitrary local variables like `cfg.speed`).
        private static readonly HashSet<string> UsingOnlyPrefixes = new HashSet<string>(StringComparer.Ordinal)
        {
            "cfg",
            "pxr"
        };

        // Extra well-known Unity optional packages tracked for `project_stack_detect` inventory alongside the 18 *-design entries.
        private static readonly ExtraOptionalPackageSpec[] ExtraOptionalPackages =
        {
            new ExtraOptionalPackageSpec
            {
                Id = "probuilder",
                PackageIds = new[] { "com.unity.probuilder" },
                AssemblyNames = new[] { "Unity.ProBuilder" },
                AnchorTypes = new[] { "UnityEngine.ProBuilder.ProBuilderMesh" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "xr-interaction-toolkit",
                PackageIds = new[] { "com.unity.xr.interaction.toolkit" },
                AssemblyNames = new[] { "Unity.XR.Interaction.Toolkit" },
                AnchorTypes = new[] { "UnityEngine.XR.Interaction.Toolkit.XRInteractionManager" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "xr-management",
                PackageIds = new[] { "com.unity.xr.management" },
                AssemblyNames = new[] { "Unity.XR.Management" },
                AnchorTypes = new[] { "UnityEngine.XR.Management.XRGeneralSettings" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "timeline",
                PackageIds = new[] { "com.unity.timeline" },
                AssemblyNames = new[] { "Unity.Timeline" },
                AnchorTypes = new[] { "UnityEngine.Timeline.TimelineAsset" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "ai-navigation",
                PackageIds = new[] { "com.unity.ai.navigation" },
                AssemblyNames = new[] { "Unity.AI.Navigation" },
                AnchorTypes = new[] { "Unity.AI.Navigation.NavMeshSurface" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "behavior",
                PackageIds = new[] { "com.unity.behavior" },
                AssemblyNames = new[] { "Unity.Behavior" },
                AnchorTypes = new[] { "Unity.Behavior.BehaviorGraphAgent" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "splines",
                PackageIds = new[] { "com.unity.splines" },
                AssemblyNames = new[] { "Unity.Splines" },
                AnchorTypes = new[] { "UnityEngine.Splines.SplineContainer" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "localization",
                PackageIds = new[] { "com.unity.localization" },
                AssemblyNames = new[] { "Unity.Localization" },
                AnchorTypes = new[] { "UnityEngine.Localization.Settings.LocalizationSettings" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "urp",
                PackageIds = new[] { "com.unity.render-pipelines.universal" },
                AssemblyNames = new[] { "Unity.RenderPipelines.Universal.Runtime" },
                AnchorTypes = new[] { "UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "hdrp",
                PackageIds = new[] { "com.unity.render-pipelines.high-definition" },
                AssemblyNames = new[] { "Unity.RenderPipelines.HighDefinition.Runtime" },
                AnchorTypes = new[] { "UnityEngine.Rendering.HighDefinition.HDRenderPipelineAsset" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "textmeshpro",
                PackageIds = new[] { "com.unity.textmeshpro" },
                AssemblyNames = new[] { "Unity.TextMeshPro" },
                AnchorTypes = new[] { "TMPro.TMP_Text" }
            },
            new ExtraOptionalPackageSpec
            {
                Id = "2d-tilemap",
                PackageIds = new[] { "com.unity.2d.tilemap" },
                AssemblyNames = new[] { "Unity.2D.Tilemap.Editor" },
                AnchorTypes = Array.Empty<string>()
            },
            new ExtraOptionalPackageSpec
            {
                Id = "2d-sprite",
                PackageIds = new[] { "com.unity.2d.sprite" },
                AssemblyNames = new[] { "Unity.2D.Sprite.Editor" },
                AnchorTypes = Array.Empty<string>()
            }
        };

        private static readonly AdvisoryDocEntry[] Entries = BuildRegistry();
        private static readonly Dictionary<string, AdvisoryDocEntry> EntriesById = BuildEntriesById(Entries);
        private static readonly ProjectSnapshot EmptySnapshot = new ProjectSnapshot(
            Array.Empty<ActiveDesignDoc>(),
            Array.Empty<DetectedPackageInfo>(),
            EmptyStringMap,
            _ => false);

        // Volatile immutable reference: written on main thread (or test scope), safely readable on the HTTP thread.
        private static volatile ProjectSnapshot _cachedSnapshot;
        private static volatile ProjectSnapshot _testOverrideSnapshot;
        private static volatile string _cachedTemplateRoot;
        private static bool _templateRootResolved;

        public static IReadOnlyList<AdvisoryDocEntry> Registry => Entries;

        internal static bool TryGetEntry(string id, out AdvisoryDocEntry entry)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                entry = null;
                return false;
            }
            return EntriesById.TryGetValue(id, out entry);
        }

        static AdvisoryRouter()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            try
            {
                RefreshProjectSnapshot();
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[AdvisoryRouter] Domain-load detection failed: {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>
        /// Refreshes the cached project snapshot on the Unity main thread.
        /// Pure read-only: reads Packages/manifest.json, Packages/packages-lock.json, PackageInfo, and loaded assemblies.
        /// </summary>
        public static void RefreshProjectSnapshot()
        {
            if (ImportWorkerGate.IsWorkerProcess)
                return;

            var input = CaptureLiveProjectInput();
            _cachedSnapshot = AnalyzeProject(input);
        }

        /// <summary>
        /// HTTP-thread safe snapshot read: never invokes Unity APIs.
        /// Returns the domain-load cached active design docs (or empty if not yet initialized).
        /// </summary>
        internal static IReadOnlyList<ActiveDesignDoc> GetActiveDesignDocsSnapshot()
        {
            var snap = _testOverrideSnapshot ?? _cachedSnapshot;
            return snap != null ? snap.ActiveDesignDocs : Array.Empty<ActiveDesignDoc>();
        }

        /// <summary>
        /// Returns the active <c>*-design</c> docs for packages/libraries detected in the current project.
        /// Safe to call from main thread (lazily initializes if needed) and from tests under <see cref="BeginTestScope"/>.
        /// </summary>
        public static IReadOnlyList<ActiveDesignDoc> GetActiveDesignDocs()
        {
            return GetOrInitializeSnapshot().ActiveDesignDocs;
        }

        /// <summary>
        /// Returns the full list of detected optional packages/libraries in the current project
        /// (including Phase 2 libraries whose design docs may not yet be on disk).
        /// </summary>
        public static IReadOnlyList<DetectedPackageInfo> GetDetectedOptionalPackages()
        {
            return GetOrInitializeSnapshot().DetectedOptionalPackages;
        }

        /// <summary>
        /// Recommends up to <paramref name="topN"/> advisory or <c>*-design</c> docs matching <paramref name="intent"/>.
        /// Docs active in the current project receive a strong relevance boost and carry installed version / drift metadata.
        /// Only docs that exist on disk are returned.
        /// </summary>
        public static IReadOnlyList<RecommendedDoc> RecommendDocs(string intent, int topN = 2)
        {
            if (string.IsNullOrWhiteSpace(intent) || topN <= 0)
                return Array.Empty<RecommendedDoc>();

            var snap = GetOrInitializeSnapshot();
            return RecommendDocsForSnapshot(intent, topN, snap);
        }

        /// <summary>
        /// Scans C# script source (<c>using</c> directives and qualified namespace references) and returns
        /// matching <c>*-design</c> docs available on disk.
        /// </summary>
        public static IReadOnlyList<RecommendedDoc> SuggestDocsForScript(string scriptContent)
        {
            if (string.IsNullOrWhiteSpace(scriptContent))
                return Array.Empty<RecommendedDoc>();

            var snap = GetOrInitializeSnapshot();
            return SuggestDocsForScriptInSnapshot(scriptContent, snap);
        }

        /// <summary>
        /// Scans console log/error messages for C# compiler errors (e.g. CS0246, CS0117, CS1061)
        /// that reference known library namespaces or anchor symbols, returning matching <c>*-design</c> docs on disk.
        /// </summary>
        public static IReadOnlyList<RecommendedDoc> SuggestDocsForConsoleErrors(IEnumerable<string> messages)
        {
            if (messages == null)
                return Array.Empty<RecommendedDoc>();

            var snap = GetOrInitializeSnapshot();
            return SuggestDocsForConsoleErrorsInSnapshot(messages, snap);
        }

        /// <summary>
        /// Pure testable analysis seam: computes active design docs and detected optional packages
        /// from supplied JSON strings, assembly/type sets, and doc-existence predicate without touching
        /// host files or Unity APIs.
        /// </summary>
        internal static ProjectSnapshot AnalyzeProject(ProjectDetectionInput input)
        {
            input = input ?? new ProjectDetectionInput();
            var docExists = input.DocExistsPredicate ?? CreateDiskDocExistsPredicate();

            var packageVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var packageSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            ParseManifestDependencies(input.ManifestJson, packageVersions, packageSources);
            ParseLockDependencies(input.PackagesLockJson, packageVersions, packageSources);

            if (input.ResolvedPackageVersions != null)
            {
                foreach (var kv in input.ResolvedPackageVersions)
                {
                    if (string.IsNullOrWhiteSpace(kv.Key))
                        continue;

                    var extracted = ExtractSemver(kv.Value);
                    if (!packageVersions.ContainsKey(kv.Key) || !string.IsNullOrEmpty(extracted))
                    {
                        packageVersions[kv.Key] = extracted ?? kv.Value;
                        if (!packageSources.ContainsKey(kv.Key))
                            packageSources[kv.Key] = "upm_info";
                    }
                }
            }

            var loadedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (input.LoadedAssemblyNames != null)
            {
                foreach (var asm in input.LoadedAssemblyNames)
                {
                    if (!string.IsNullOrWhiteSpace(asm))
                        loadedAssemblies.Add(asm.Trim());
                }
            }

            var loadedTypes = new HashSet<string>(StringComparer.Ordinal);
            if (input.LoadedTypeFullNames != null)
            {
                foreach (var typeName in input.LoadedTypeFullNames)
                {
                    if (!string.IsNullOrWhiteSpace(typeName))
                        loadedTypes.Add(typeName.Trim());
                }
            }

            var activeDocs = new List<ActiveDesignDoc>();
            var detectedPackages = new List<DetectedPackageInfo>();
            var seenPackageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in Entries)
            {
                if (!entry.IsDesignDoc)
                    continue;

                if (!TryDetectEntry(entry, packageVersions, packageSources, loadedAssemblies, loadedTypes,
                        out var matchedPackageId, out var installedVersion, out var source))
                {
                    continue;
                }

                var effectiveDoc = ResolveDocPath(entry, installedVersion, docExists, out var effectiveAnchoredVersion);
                bool docAvailable = !string.IsNullOrEmpty(effectiveDoc) && docExists(effectiveDoc);

                bool drift = false;
                string driftNote = null;
                if (!string.IsNullOrEmpty(installedVersion) && !string.IsNullOrEmpty(entry.SupportedRange))
                {
                    if (!IsVersionInRange(installedVersion, entry.SupportedRange))
                    {
                        drift = true;
                        driftNote = $"Installed {installedVersion} is outside documented range {entry.SupportedRange} (anchored: {effectiveAnchoredVersion ?? entry.AnchoredVersion}); verify APIs against package source.";
                    }
                }

                detectedPackages.Add(new DetectedPackageInfo
                {
                    Id = StripDesignSuffix(entry.Id),
                    PackageId = matchedPackageId,
                    Version = installedVersion,
                    Source = source,
                    DesignDoc = docAvailable ? effectiveDoc : null,
                    DesignDocAvailable = docAvailable
                });

                if (!string.IsNullOrEmpty(matchedPackageId))
                    seenPackageIds.Add(matchedPackageId);

                if (docAvailable)
                {
                    activeDocs.Add(new ActiveDesignDoc
                    {
                        Id = entry.Id,
                        Doc = effectiveDoc,
                        InstalledVersion = installedVersion,
                        AnchoredVersion = effectiveAnchoredVersion ?? entry.AnchoredVersion,
                        Drift = drift,
                        DriftNote = driftNote
                    });
                }
            }

            foreach (var extra in ExtraOptionalPackages)
            {
                if (!TryDetectExtraPackage(extra, packageVersions, packageSources, loadedAssemblies, loadedTypes,
                        out var matchedPkgId, out var version, out var source))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(matchedPkgId) && !seenPackageIds.Add(matchedPkgId))
                    continue;

                detectedPackages.Add(new DetectedPackageInfo
                {
                    Id = extra.Id,
                    PackageId = matchedPkgId,
                    Version = version,
                    Source = source,
                    DesignDoc = null,
                    DesignDocAvailable = false
                });
            }

            return new ProjectSnapshot(activeDocs, detectedPackages, packageVersions, docExists);
        }

        /// <summary>
        /// Installs a temporary test snapshot override for the lifetime of the returned disposable.
        /// Never modifies host files or the real domain-load cache.
        /// </summary>
        internal static IDisposable BeginTestScope(ProjectDetectionInput input)
        {
            var previous = _testOverrideSnapshot;
            _testOverrideSnapshot = AnalyzeProject(input);
            return new TestScopeGuard(previous);
        }

        private sealed class TestScopeGuard : IDisposable
        {
            private readonly ProjectSnapshot _previous;
            private bool _disposed;

            public TestScopeGuard(ProjectSnapshot previous)
            {
                _previous = previous;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _testOverrideSnapshot = _previous;
            }
        }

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

            // Fallback if template root cannot be located: allow shipped entries only, exclude planned Phase 2 entries.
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

        // ==================================================================================
        // Recommendation & Trigger Helpers
        // ==================================================================================

        private static IReadOnlyList<RecommendedDoc> RecommendDocsForSnapshot(string intent, int topN, ProjectSnapshot snap)
        {
            var intentLower = intent.Trim().ToLowerInvariant();
            var rawTokens = intentLower.Split(IntentSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (rawTokens.Length == 0)
                return Array.Empty<RecommendedDoc>();

            var scored = new List<(AdvisoryDocEntry entry, ActiveDesignDoc active, string docPath, int score)>();

            foreach (var entry in Entries)
            {
                bool isActive = snap.ActiveById.TryGetValue(entry.Id, out var activeDoc);
                string resolvedDoc = isActive ? activeDoc.Doc : entry.DocPath;

                if (string.IsNullOrEmpty(resolvedDoc) || !snap.DocExists(resolvedDoc))
                    continue;

                int score = 0;
                var idLower = entry.Id.ToLowerInvariant();
                var baseId = StripDesignSuffix(idLower);

                // Direct ID / library-name hit
                if (MatchesTokenOrPhrase(rawTokens, intentLower, idLower) ||
                    (baseId.Length >= 2 && MatchesTokenOrPhrase(rawTokens, intentLower, baseId)))
                {
                    score += 8;
                }

                // Package ID or namespace prefix hit
                foreach (var pkg in entry.PackageIds)
                {
                    if (intentLower.Contains(pkg.ToLowerInvariant()))
                    {
                        score += 6;
                        break;
                    }
                }

                foreach (var ns in entry.NamespacePrefixes)
                {
                    var nsLower = ns.ToLowerInvariant();
                    if (nsLower.Length >= 3 && MatchesTokenOrPhrase(rawTokens, intentLower, nsLower))
                    {
                        score += 6;
                        break;
                    }
                }

                // Intent keywords
                int keywordHits = 0;
                foreach (var kw in entry.IntentKeywords)
                {
                    if (string.IsNullOrWhiteSpace(kw)) continue;
                    var kwLower = kw.ToLowerInvariant();
                    if (MatchesTokenOrPhrase(rawTokens, intentLower, kwLower))
                    {
                        score += kwLower.IndexOf(' ') >= 0 ? 6 : 4;
                        keywordHits++;
                        if (keywordHits >= 4) break;
                    }
                }

                // Error/API symbol hints (e.g. "NetworkBehaviour", "DOMove", "PXR_Input")
                if (keywordHits == 0)
                {
                    foreach (var hint in entry.ErrorTypeHints)
                    {
                        if (string.IsNullOrWhiteSpace(hint) || hint.Length < 4) continue;
                        var hintLower = hint.ToLowerInvariant();
                        if (MatchesTokenOrPhrase(rawTokens, intentLower, hintLower))
                        {
                            score += 4;
                            break;
                        }
                    }
                }

                if (score <= 0)
                    continue;

                // Boost docs whose package/library is actively installed in the current project.
                if (isActive)
                    score += 6;

                scored.Add((entry, activeDoc, resolvedDoc, score));
            }

            if (scored.Count == 0)
                return Array.Empty<RecommendedDoc>();

            return scored
                .OrderByDescending(x => x.score)
                .ThenByDescending(x => x.active != null)
                .ThenByDescending(x => x.entry.IsDesignDoc)
                .ThenBy(x => x.entry.Id, StringComparer.Ordinal)
                .Take(topN)
                .Select(x => BuildRecommendedDoc(x.entry, x.active, x.docPath, BuildRecommendReason(x.entry, x.active)))
                .ToList();
        }

        private static IReadOnlyList<RecommendedDoc> SuggestDocsForScriptInSnapshot(string scriptContent, ProjectSnapshot snap)
        {
            var codeOnly = StripLineComments(scriptContent);
            var usingNamespaces = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in UsingDirectiveRegex.Matches(codeOnly))
            {
                var ns = m.Groups["ns"].Value;
                if (!string.IsNullOrEmpty(ns))
                    usingNamespaces.Add(ns);
            }

            var matches = new List<(AdvisoryDocEntry entry, ActiveDesignDoc active, string docPath, string matchedNamespace)>();

            foreach (var entry in Entries)
            {
                if (!entry.IsDesignDoc || entry.NamespacePrefixes.Length == 0)
                    continue;

                string matchedNs = FindMatchingScriptNamespace(entry.NamespacePrefixes, usingNamespaces, codeOnly);
                if (matchedNs == null)
                    continue;

                bool isActive = snap.ActiveById.TryGetValue(entry.Id, out var activeDoc);
                string resolvedDoc = isActive ? activeDoc.Doc : entry.DocPath;
                if (string.IsNullOrEmpty(resolvedDoc) || !snap.DocExists(resolvedDoc))
                    continue;

                matches.Add((entry, activeDoc, resolvedDoc, matchedNs));
            }

            if (matches.Count == 0)
                return Array.Empty<RecommendedDoc>();

            return matches
                .OrderByDescending(x => x.active != null)
                .ThenBy(x => x.entry.Id, StringComparer.Ordinal)
                .Select(x =>
                {
                    var verSuffix = x.active != null && !string.IsNullOrEmpty(x.active.InstalledVersion)
                        ? $" (project has {x.active.InstalledVersion})"
                        : string.Empty;
                    var reason = $"Script uses '{x.matchedNamespace}'{verSuffix} — check {x.entry.Id} API and lifetime rules.";
                    if (x.active != null && x.active.Drift && !string.IsNullOrEmpty(x.active.DriftNote))
                        reason += " " + x.active.DriftNote;
                    return BuildRecommendedDoc(x.entry, x.active, x.docPath, reason);
                })
                .ToList();
        }

        private static IReadOnlyList<RecommendedDoc> SuggestDocsForConsoleErrorsInSnapshot(IEnumerable<string> messages, ProjectSnapshot snap)
        {
            var hitsByEntryId = new Dictionary<string, (AdvisoryDocEntry entry, ActiveDesignDoc active, string docPath, string errorCode, string matchedSymbol)>(StringComparer.OrdinalIgnoreCase);

            foreach (var rawMessage in messages)
            {
                if (string.IsNullOrWhiteSpace(rawMessage))
                    continue;

                var codeMatch = CompilerErrorCodeRegex.Match(rawMessage);
                if (!codeMatch.Success)
                    continue;

                var errorCode = codeMatch.Groups["code"].Value;

                foreach (var entry in Entries)
                {
                    if (!entry.IsDesignDoc || hitsByEntryId.ContainsKey(entry.Id))
                        continue;

                    string matchedSymbol = FindMatchingConsoleSymbol(entry, rawMessage);
                    if (matchedSymbol == null)
                        continue;

                    bool isActive = snap.ActiveById.TryGetValue(entry.Id, out var activeDoc);
                    string resolvedDoc = isActive ? activeDoc.Doc : entry.DocPath;
                    if (string.IsNullOrEmpty(resolvedDoc) || !snap.DocExists(resolvedDoc))
                        continue;

                    hitsByEntryId[entry.Id] = (entry, activeDoc, resolvedDoc, errorCode, matchedSymbol);
                }
            }

            if (hitsByEntryId.Count == 0)
                return Array.Empty<RecommendedDoc>();

            return hitsByEntryId.Values
                .OrderByDescending(x => x.active != null)
                .ThenBy(x => x.entry.Id, StringComparer.Ordinal)
                .Select(x =>
                {
                    var verSuffix = x.active != null && !string.IsNullOrEmpty(x.active.InstalledVersion)
                        ? $" (project has {x.active.InstalledVersion})"
                        : string.Empty;
                    var reason = $"{x.errorCode} references '{x.matchedSymbol}'{verSuffix} — check {x.entry.Id} for version/API rules.";
                    if (x.active != null && x.active.Drift && !string.IsNullOrEmpty(x.active.DriftNote))
                        reason += " " + x.active.DriftNote;
                    return BuildRecommendedDoc(x.entry, x.active, x.docPath, reason);
                })
                .ToList();
        }

        private static RecommendedDoc BuildRecommendedDoc(AdvisoryDocEntry entry, ActiveDesignDoc active, string docPath, string reason)
        {
            return new RecommendedDoc
            {
                Id = entry.Id,
                Doc = docPath,
                Reason = reason,
                ActiveInProject = active != null,
                InstalledVersion = active?.InstalledVersion,
                Drift = active != null && active.Drift,
                DriftNote = active != null && active.Drift ? active.DriftNote : null
            };
        }

        private static string BuildRecommendReason(AdvisoryDocEntry entry, ActiveDesignDoc active)
        {
            var summary = !string.IsNullOrEmpty(entry.Summary) ? entry.Summary : entry.Id;
            if (active != null)
            {
                var verPart = !string.IsNullOrEmpty(active.InstalledVersion) ? $" (installed {active.InstalledVersion})" : " (installed in project)";
                var driftPart = active.Drift ? " [version drift]" : string.Empty;
                return $"Active in project{verPart}{driftPart}: {summary}";
            }

            return summary;
        }

        private static string StripLineComments(string source)
        {
            if (string.IsNullOrEmpty(source) || source.IndexOf("//", StringComparison.Ordinal) < 0)
                return source;

            var sb = new StringBuilder(source.Length);
            var lines = source.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                bool inString = false;
                int cut = -1;
                for (int j = 0; j < line.Length; j++)
                {
                    char c = line[j];
                    if (c == '"' && (j == 0 || line[j - 1] != '\\'))
                    {
                        inString = !inString;
                    }
                    else if (!inString && c == '/' && j + 1 < line.Length && line[j + 1] == '/')
                    {
                        cut = j;
                        break;
                    }
                }
                sb.Append(cut >= 0 ? line.Substring(0, cut) : line);
                if (i + 1 < lines.Length)
                    sb.Append('\n');
            }
            return sb.ToString();
        }

        private static string FindMatchingScriptNamespace(string[] prefixes, HashSet<string> usingNamespaces, string scriptContent)
        {
            foreach (var prefix in prefixes)
            {
                if (string.IsNullOrEmpty(prefix)) continue;

                // Check explicit `using` directives first.
                foreach (var ns in usingNamespaces)
                {
                    if (string.Equals(ns, prefix, StringComparison.Ordinal) ||
                        ns.StartsWith(prefix + ".", StringComparison.Ordinal))
                    {
                        return prefix;
                    }
                }

                // Also check qualified references (e.g. `DG.Tweening.DOTween` or `YooAsset.YooAssets`),
                // skipping short lowercase-only aliases to avoid matching local variable names.
                if (UsingOnlyPrefixes.Contains(prefix))
                    continue;

                if (ContainsQualifiedTypeReference(scriptContent, prefix))
                    return prefix;
            }

            return null;
        }

        private static bool ContainsQualifiedTypeReference(string source, string prefix)
        {
            int searchFrom = 0;
            while (searchFrom < source.Length)
            {
                int idx = source.IndexOf(prefix, searchFrom, StringComparison.Ordinal);
                if (idx < 0)
                    return false;

                int after = idx + prefix.Length;
                bool boundaryBefore = idx == 0 || !IsIdentifierChar(source[idx - 1]);
                bool dotAndTypeAfter = after + 1 < source.Length &&
                                       source[after] == '.' &&
                                       char.IsUpper(source[after + 1]);

                if (boundaryBefore && dotAndTypeAfter)
                    return true;

                searchFrom = after;
            }

            return false;
        }

        private static string FindMatchingConsoleSymbol(AdvisoryDocEntry entry, string message)
        {
            foreach (var prefix in entry.NamespacePrefixes)
            {
                if (string.IsNullOrEmpty(prefix) || UsingOnlyPrefixes.Contains(prefix))
                    continue;

                if (ContainsWholeIdentifier(message, prefix))
                    return prefix;
            }

            foreach (var hint in entry.ErrorTypeHints)
            {
                if (string.IsNullOrEmpty(hint))
                    continue;

                if (hint.EndsWith("_", StringComparison.Ordinal))
                {
                    if (ContainsIdentifierPrefix(message, hint))
                        return hint;
                }
                else if (ContainsWholeIdentifier(message, hint))
                {
                    return hint;
                }
            }

            return null;
        }

        private static bool ContainsWholeIdentifier(string text, string identifier)
        {
            int searchFrom = 0;
            while (searchFrom < text.Length)
            {
                int idx = text.IndexOf(identifier, searchFrom, StringComparison.Ordinal);
                if (idx < 0)
                    return false;

                int after = idx + identifier.Length;
                bool beforeOk = idx == 0 || !IsIdentifierChar(text[idx - 1]);
                bool afterOk = after == text.Length || !IsIdentifierChar(text[after]);
                if (beforeOk && afterOk)
                    return true;

                searchFrom = after;
            }
            return false;
        }

        private static bool ContainsIdentifierPrefix(string text, string prefix)
        {
            int searchFrom = 0;
            while (searchFrom < text.Length)
            {
                int idx = text.IndexOf(prefix, searchFrom, StringComparison.Ordinal);
                if (idx < 0)
                    return false;

                bool beforeOk = idx == 0 || !IsIdentifierChar(text[idx - 1]);
                if (beforeOk)
                    return true;

                searchFrom = idx + prefix.Length;
            }
            return false;
        }

        private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        private static bool MatchesTokenOrPhrase(string[] rawTokens, string intentLower, string keyLower)
        {
            if (string.IsNullOrEmpty(keyLower))
                return false;

            if (!IsAscii(keyLower))
                return keyLower.Length >= 2 && intentLower.IndexOf(keyLower, StringComparison.Ordinal) >= 0;

            if (keyLower.IndexOf(' ') >= 0 || keyLower.IndexOf('-') >= 0 || keyLower.IndexOf('.') >= 0)
                return intentLower.IndexOf(keyLower, StringComparison.Ordinal) >= 0;

            foreach (var token in rawTokens)
            {
                if (token.Equals(keyLower, StringComparison.Ordinal))
                    return true;

                if (keyLower.Length >= 5 &&
                    (token.StartsWith(keyLower, StringComparison.Ordinal) || token.EndsWith(keyLower, StringComparison.Ordinal)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsAscii(string s)
        {
            foreach (var c in s)
            {
                if (c > 127)
                    return false;
            }
            return true;
        }

        private static string StripDesignSuffix(string id)
        {
            const string suffix = "-design";
            return id != null && id.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
                ? id.Substring(0, id.Length - suffix.Length)
                : id;
        }

        // ==================================================================================
        // SemVer & Range Parsing
        // ==================================================================================

        private readonly struct ParsedSemVer : IComparable<ParsedSemVer>
        {
            public readonly int Major;
            public readonly int Minor;
            public readonly int Patch;
            public readonly string[] Prerelease;

            public ParsedSemVer(int major, int minor, int patch, string[] prerelease)
            {
                Major = major;
                Minor = minor;
                Patch = patch;
                Prerelease = prerelease ?? Array.Empty<string>();
            }

            public int CompareTo(ParsedSemVer other)
            {
                int cmp = Major.CompareTo(other.Major);
                if (cmp != 0) return cmp;
                cmp = Minor.CompareTo(other.Minor);
                if (cmp != 0) return cmp;
                cmp = Patch.CompareTo(other.Patch);
                if (cmp != 0) return cmp;

                bool aPre = Prerelease.Length > 0;
                bool bPre = other.Prerelease.Length > 0;
                if (!aPre && !bPre) return 0;
                if (aPre && !bPre) return -1;
                if (!aPre && bPre) return 1;

                int minLen = Math.Min(Prerelease.Length, other.Prerelease.Length);
                for (int i = 0; i < minLen; i++)
                {
                    var a = Prerelease[i];
                    var b = other.Prerelease[i];
                    if (string.Equals(a, b, StringComparison.Ordinal))
                        continue;

                    bool aNum = int.TryParse(a, out var aInt);
                    bool bNum = int.TryParse(b, out var bInt);
                    if (aNum && bNum) return aInt.CompareTo(bInt);
                    if (aNum) return -1;
                    if (bNum) return 1;
                    return string.CompareOrdinal(a, b);
                }

                return Prerelease.Length.CompareTo(other.Prerelease.Length);
            }
        }

        internal static string ExtractSemver(string rawSpec)
        {
            if (string.IsNullOrWhiteSpace(rawSpec))
                return null;

            var trimmed = rawSpec.Trim();
            if (TryParseSemVer(trimmed, out _))
                return trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? trimmed.Substring(1) : trimmed;

            // Git dependency URL with a semver tag fragment (e.g. https://...#v3.0.7 or #3.0.7)
            int hashIdx = trimmed.LastIndexOf('#');
            if (hashIdx >= 0 && hashIdx + 1 < trimmed.Length)
            {
                var fragment = trimmed.Substring(hashIdx + 1).Trim();
                if (TryParseSemVer(fragment, out _))
                    return fragment.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? fragment.Substring(1) : fragment;
            }

            return null;
        }

        /// <summary>
        /// Evaluates Unity asmdef / NuGet-style interval ranges with optional <c>||</c> union branches,
        /// e.g. <c>"[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)"</c>, <c>"[2.0.0,3.0.0-0)"</c>, or exact <c>"2.13.3"</c>.
        /// Prerelease ordering follows SemVer 2.0 (so <c>3.1.0-0</c> excludes <c>3.1.0-beta.1</c>).
        /// </summary>
        internal static bool IsVersionInRange(string version, string rangeExpression)
        {
            if (!TryParseSemVer(version, out var parsedVersion) || string.IsNullOrWhiteSpace(rangeExpression))
                return false;

            var branches = rangeExpression.Split(new[] { "||" }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawBranch in branches)
            {
                var branch = rawBranch.Trim();
                if (branch.Length == 0)
                    continue;

                if (MatchesSingleRange(parsedVersion, branch))
                    return true;
            }

            return false;
        }

        private static bool MatchesSingleRange(ParsedSemVer v, string branch)
        {
            char first = branch[0];
            char last = branch[branch.Length - 1];
            bool isInterval = (first == '[' || first == '(') && (last == ']' || last == ')');

            if (!isInterval)
                return TryParseSemVer(branch, out var exact) && v.CompareTo(exact) == 0;

            bool minInclusive = first == '[';
            bool maxInclusive = last == ']';
            var inner = branch.Substring(1, branch.Length - 2);
            var comma = inner.IndexOf(',');

            if (comma < 0)
            {
                // Single-value interval like [2.13.3]
                return minInclusive && maxInclusive && TryParseSemVer(inner, out var single) && v.CompareTo(single) == 0;
            }

            var minText = inner.Substring(0, comma).Trim();
            var maxText = inner.Substring(comma + 1).Trim();

            if (!string.IsNullOrEmpty(minText))
            {
                if (!TryParseSemVer(minText, out var minVer))
                    return false;
                int cmp = v.CompareTo(minVer);
                if (minInclusive ? cmp < 0 : cmp <= 0)
                    return false;
            }

            if (!string.IsNullOrEmpty(maxText))
            {
                if (!TryParseSemVer(maxText, out var maxVer))
                    return false;
                int cmp = v.CompareTo(maxVer);
                if (maxInclusive ? cmp > 0 : cmp >= 0)
                    return false;
            }

            return true;
        }

        private static bool TryParseSemVer(string text, out ParsedSemVer result)
        {
            result = default;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var s = text.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(1);

            int plusIdx = s.IndexOf('+');
            if (plusIdx >= 0)
                s = s.Substring(0, plusIdx);

            string[] prerelease = Array.Empty<string>();
            int dashIdx = s.IndexOf('-');
            if (dashIdx >= 0)
            {
                var prePart = s.Substring(dashIdx + 1);
                if (string.IsNullOrEmpty(prePart))
                    return false;
                prerelease = prePart.Split('.');
                s = s.Substring(0, dashIdx);
            }

            var parts = s.Split('.');
            if (parts.Length < 2 || parts.Length > 3)
                return false;

            var nums = new int[3];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], out nums[i]) || nums[i] < 0)
                    return false;
            }

            result = new ParsedSemVer(nums[0], nums[1], nums[2], prerelease);
            return true;
        }

        // ==================================================================================
        // Static Registry: 18 *-design docs (9 existing + 9 Phase 2) + 21 general advisory docs
        // ==================================================================================

        private static Dictionary<string, AdvisoryDocEntry> BuildEntriesById(AdvisoryDocEntry[] entries)
        {
            var map = new Dictionary<string, AdvisoryDocEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in entries)
                map[e.Id] = e;
            return map;
        }

        private static AdvisoryDocEntry[] BuildRegistry()
        {
            return new[]
            {
                // ---- Existing 9 *-design docs (shipped in Phase 1) ----
                new AdvisoryDocEntry(
                    id: "yooasset-design",
                    docPath: "skills/yooasset-design/MODULE.md",
                    summary: "Source-anchored design rules for YooAsset (2.3.x & 3.x delta): package init, handle lifecycle, downloader, collector.",
                    isDesignDoc: true,
                    altDocPaths: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "[3.0.0,4.0.0-0)", "skills/yooasset-design/V3.md" }
                    },
                    altAnchoredVersions: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        { "[3.0.0,4.0.0-0)", "3.0.7" }
                    },
                    packageIds: new[] { "com.tuyoogame.yooasset" },
                    assemblyNames: new[] { "YooAsset", "YooAsset.Editor" },
                    anchorTypes: new[] { "YooAsset.YooAssets", "YooAsset.ResourcePackage" },
                    namespacePrefixes: new[] { "YooAsset" },
                    errorTypeHints: new[] { "YooAssets", "ResourcePackage", "AssetHandle", "InitializationOperation", "InitializePackageOperation", "InitializePackageOptions", "EOperationStatus" },
                    anchoredVersion: "2.3.18",
                    supportedRange: "[2.3.15,2.4.0-0) || [3.0.4,3.1.0-0)",
                    intentKeywords: new[] { "yooasset", "yooassets", "assetbundle", "hotupdate", "hot-update", "collector", "buildreport", "resourcepackage", "热更", "资源包" }),

                new AdvisoryDocEntry(
                    id: "addressables-design",
                    docPath: "skills/addressables-design/MODULE.md",
                    summary: "Source-anchored design rules for Unity Addressables 1.22.3 / 2.9.1: async handles, release ownership, catalogs, scene release.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.addressables" },
                    assemblyNames: new[] { "Unity.Addressables", "Unity.Addressables.Editor" },
                    anchorTypes: new[] { "UnityEngine.AddressableAssets.Addressables" },
                    namespacePrefixes: new[] { "UnityEngine.AddressableAssets", "UnityEngine.ResourceManagement" },
                    errorTypeHints: new[] { "Addressables", "AssetReference", "AssetReferenceT", "AsyncOperationHandle", "SceneReleaseMode" },
                    anchoredVersion: "2.9.1",
                    supportedRange: "[1.22.0,1.23.0-0) || [2.0.0,3.0.0-0)",
                    intentKeywords: new[] { "addressables", "addressable", "assetreference", "catalog", "loadassetasync", "asyncoperationhandle", "可寻址" }),

                new AdvisoryDocEntry(
                    id: "netcode-design",
                    docPath: "skills/netcode-design/MODULE.md",
                    summary: "Source-anchored design rules for Netcode for GameObjects 2.x: NetworkBehaviour, RPCs, NetworkVariable, ownership, transport.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.netcode.gameobjects" },
                    assemblyNames: new[] { "Unity.Netcode.Runtime", "Unity.Netcode.Editor" },
                    anchorTypes: new[] { "Unity.Netcode.NetworkManager", "Unity.Netcode.NetworkBehaviour" },
                    namespacePrefixes: new[] { "Unity.Netcode" },
                    errorTypeHints: new[] { "NetworkBehaviour", "NetworkObject", "NetworkVariable", "NetworkManager", "RpcAttribute", "ServerRpc", "ClientRpc", "UnityTransport" },
                    anchoredVersion: "2.13.3",
                    supportedRange: "[2.0.0,3.0.0-0)",
                    intentKeywords: new[] { "netcode", "ngo", "networkbehaviour", "networkobject", "networkvariable", "networkmanager", "rpc", "multiplayer", "unitytransport", "联机", "网络同步" }),

                new AdvisoryDocEntry(
                    id: "dotween-design",
                    docPath: "skills/dotween-design/MODULE.md",
                    summary: "Source-anchored design rules for DOTween 1.3.015: tween lifetime, Safe Mode, Sequences, shortcuts, Ease, UniTask bridge.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.demigiant.dotween" },
                    assemblyNames: new[] { "DOTween", "DOTween.Modules", "DOTweenPro" },
                    anchorTypes: new[] { "DG.Tweening.DOTween", "DG.Tweening.DOTweenAnimation" },
                    namespacePrefixes: new[] { "DG.Tweening" },
                    errorTypeHints: new[] { "DOTween", "DOTweenAnimation", "DOVirtual", "DOMove", "DORotate", "DOScale", "DOFade", "DOColor", "Tweener", "SetAutoKill" },
                    anchoredVersion: "1.3.015",
                    supportedRange: "[1.2.0,2.0.0-0)",
                    intentKeywords: new[] { "dotween", "domove", "dorotate", "doscale", "dofade", "docolor", "tween", "tweener", "sequence", "ease", "补间", "缓动" }),

                new AdvisoryDocEntry(
                    id: "primetween-design",
                    docPath: "skills/primetween-design/MODULE.md",
                    summary: "Source-anchored design rules for PrimeTween 1.4.6: zero-allocation factories, handles, sequences, callbacks, lifetime.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.kyrylokuzyk.primetween" },
                    assemblyNames: new[] { "PrimeTween.Runtime", "PrimeTween" },
                    anchorTypes: new[] { "PrimeTween.Tween", "PrimeTween.Sequence" },
                    namespacePrefixes: new[] { "PrimeTween" },
                    errorTypeHints: new[] { "PrimeTween", "PrimeTweenConfig", "TweenSettings" },
                    anchoredVersion: "1.4.6",
                    supportedRange: "[1.0.0,2.0.0-0)",
                    intentKeywords: new[] { "primetween", "tween", "tweensettings", "sequence", "shake", "补间", "缓动" }),

                new AdvisoryDocEntry(
                    id: "pico-design",
                    docPath: "skills/pico-design/MODULE.md",
                    summary: "Doc-anchored design rules for PICO Unity Integration SDK v3.4.0: XR/MR, platform services, 2.x-3.4 deprecations.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.xr.picoxr", "com.bytedance.pico.xr", "com.pico.xr" },
                    assemblyNames: new[] { "Unity.XR.PICO", "Unity.XR.PXR", "Pico.Platform" },
                    anchorTypes: new[] { "Unity.XR.PXR.PXR_Manager", "Unity.XR.PXR.PXR_Plugin", "Pico.Platform.CoreService" },
                    namespacePrefixes: new[] { "Unity.XR.PXR", "Pico.Platform", "Unity.XR.PICO", "pxr" },
                    errorTypeHints: new[] { "PXR_", "PICOScreenFade", "CoreService" },
                    anchoredVersion: "3.4.0",
                    supportedRange: "[2.5.0,4.0.0-0)",
                    intentKeywords: new[] { "pico", "picoxr", "pxr", "securemr", "seethrough", "spatialanchor", "motiontracking" }),

                new AdvisoryDocEntry(
                    id: "unitask-design",
                    docPath: "skills/unitask-design/MODULE.md",
                    summary: "Source-anchored design rules for UniTask 2.5.10: PlayerLoop timing, cancellation, composition, async enumerables, pitfalls.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.cysharp.unitask" },
                    assemblyNames: new[] { "UniTask", "UniTask.Linq", "UniTask.Addressables", "UniTask.DOTween" },
                    anchorTypes: new[] { "Cysharp.Threading.Tasks.UniTask" },
                    namespacePrefixes: new[] { "Cysharp.Threading.Tasks" },
                    errorTypeHints: new[] { "UniTask", "UniTaskVoid", "UniTaskCompletionSource", "PlayerLoopTiming", "SuppressCancellationThrow", "AttachExternalCancellation" },
                    anchoredVersion: "2.5.10",
                    supportedRange: "[2.0.0,3.0.0-0)",
                    intentKeywords: new[] { "unitask", "unitaskvoid", "async", "await", "playerloop", "cancellationtoken", "forget", "异步" }),

                new AdvisoryDocEntry(
                    id: "qframework-design",
                    docPath: "skills/qframework-design/MODULE.md",
                    summary: "Source-anchored design rules for QFramework v1.0.257: four-layer architecture, CQRS, BindableProperty, UIKit/ResKit/ActionKit.",
                    isDesignDoc: true,
                    packageIds: Array.Empty<string>(),
                    assemblyNames: new[] { "QFramework", "QFramework.CoreKit" },
                    anchorTypes: new[] { "QFramework.IArchitecture", "QFramework.BindableProperty`1" },
                    namespacePrefixes: new[] { "QFramework" },
                    errorTypeHints: new[] { "IArchitecture", "AbstractModel", "AbstractSystem", "AbstractCommand", "BindableProperty", "TypeEventSystem", "ResLoader", "UIKit", "ActionKit" },
                    anchoredVersion: "1.0.257",
                    supportedRange: "[1.0.0,2.0.0-0)",
                    intentKeywords: new[] { "qframework", "iarchitecture", "bindableproperty", "uikit", "reskit", "actionkit", "typeeventsystem", "cqrs" }),

                new AdvisoryDocEntry(
                    id: "shadergraph-design",
                    docPath: "skills/shadergraph-design/MODULE.md",
                    summary: "Source-anchored Shader Graph design rules for Unity 2022.3 (14.x) and Unity 6 Graphics.",
                    isDesignDoc: true,
                    packageIds: new[] { "com.unity.shadergraph" },
                    assemblyNames: new[] { "Unity.ShaderGraph.Editor" },
                    anchorTypes: new[] { "UnityEditor.ShaderGraph.GraphData" },
                    namespacePrefixes: new[] { "UnityEditor.ShaderGraph" },
                    errorTypeHints: new[] { "GraphData", "AbstractMaterialNode", "ShaderGraph" },
                    anchoredVersion: "14.0.12",
                    supportedRange: "[14.0.0,18.0.0-0)",
                    intentKeywords: new[] { "shadergraph", "shader graph", "blackboard", "hlsl", "subshader", "着色器图" }),

                // ---- Planned Phase 2 *-design docs (auto-activate once MODULE.md lands on disk) ----
                new AdvisoryDocEntry(
                    id: "hybridclr-design",
                    docPath: "skills/hybridclr-design/MODULE.md",
                    summary: "Design rules for HybridCLR 8.12+/9.1.0: AOT metadata loading, PatchedAOTAssemblyList, link.xml stripping, hot-update DLL flow.",
                    isDesignDoc: true,
                    isPlanned: true,
                    packageIds: new[] { "com.code-philosophy.hybridclr" },
                    assemblyNames: new[] { "HybridCLR.Runtime", "HybridCLR.Editor" },
                    anchorTypes: new[] { "HybridCLR.RuntimeApi", "HybridCLR.SettingsUtil", "HybridCLR.Editor.SettingsUtil" },
                    namespacePrefixes: new[] { "HybridCLR" },
                    errorTypeHints: new[] { "RuntimeApi", "LoadMetadataForAOTAssembly", "HomologousImageMode", "HybridCLRSettings", "SettingsUtil" },
                    anchoredVersion: "9.1.0",
                    supportedRange: "[8.12.0,10.0.0-0)",
                    intentKeywords: new[] { "hybridclr", "hotupdate", "hot-update", "il2cpp", "loadmetadataforaotassembly", "aot", "热更新", "热更" }),

                new AdvisoryDocEntry(
                    id: "cinemachine-design",
                    docPath: "skills/cinemachine-design/MODULE.md",
                    summary: "Design rules for Cinemachine 2.x/3.x: 2.x-to-3.x class & namespace renames, OrbitalFollow, Impulse, Confiner, Blend.",
                    isDesignDoc: true,
                    isPlanned: true,
                    packageIds: new[] { "com.unity.cinemachine" },
                    assemblyNames: new[] { "Unity.Cinemachine", "Cinemachine" },
                    anchorTypes: new[] { "Unity.Cinemachine.CinemachineCamera", "Unity.Cinemachine.CinemachineBrain", "Cinemachine.CinemachineVirtualCamera", "Cinemachine.CinemachineBrain" },
                    namespacePrefixes: new[] { "Unity.Cinemachine", "Cinemachine" },
                    errorTypeHints: new[] { "CinemachineCamera", "CinemachineVirtualCamera", "CinemachineFreeLook", "CinemachineBrain", "CinemachineOrbitalFollow", "CinemachineImpulseSource" },
                    anchoredVersion: "3.1.8",
                    supportedRange: "[2.6.0,4.0.0-0)",
                    intentKeywords: new[] { "cinemachine", "vcam", "virtualcamera", "cinemachinecamera", "cinemachinebrain", "orbitalfollow", "freelook", "虚拟相机" }),

                new AdvisoryDocEntry(
                    id: "inputsystem-design",
                    docPath: "skills/inputsystem-design/MODULE.md",
                    summary: "Design rules for Unity Input System 1.7+/1.20.x: InputAction lifecycle, PlayerInput modes, UI input module, callbacks.",
                    isDesignDoc: true,
                    isPlanned: true,
                    packageIds: new[] { "com.unity.inputsystem" },
                    assemblyNames: new[] { "Unity.InputSystem" },
                    anchorTypes: new[] { "UnityEngine.InputSystem.InputAction", "UnityEngine.InputSystem.PlayerInput" },
                    namespacePrefixes: new[] { "UnityEngine.InputSystem" },
                    errorTypeHints: new[] { "InputAction", "InputActionAsset", "InputActionMap", "PlayerInput", "InputSystemUIInputModule", "InputValue" },
                    anchoredVersion: "1.20.0",
                    supportedRange: "[1.7.0,2.0.0-0)",
                    intentKeywords: new[] { "inputsystem", "input system", "inputaction", "inputactions", "playerinput", "actionmap", "gamepad", "输入系统" }),

                new AdvisoryDocEntry(
                    id: "uitoolkit-design",
                    docPath: "skills/uitoolkit-design/MODULE.md",
                    summary: "Design rules for UI Toolkit (Unity 2022.3 LTS & Unity 6): [UxmlElement] vs UxmlFactory, Runtime Data Binding, PanelSettings, USS.",
                    isDesignDoc: true,
                    isPlanned: true,
                    // Note: com.unity.modules.uielements is built into every Unity project, so avoid registering it as an active-project trigger.
                    packageIds: new[] { "com.unity.ui" },
                    assemblyNames: Array.Empty<string>(),
                    anchorTypes: Array.Empty<string>(),
                    namespacePrefixes: new[] { "UnityEngine.UIElements", "UnityEditor.UIElements" },
                    errorTypeHints: new[] { "UIDocument", "VisualElement", "UxmlElement", "UxmlFactory", "PanelSettings", "VisualTreeAsset" },
                    anchoredVersion: "6000.0",
                    supportedRange: null,
                    intentKeywords: new[] { "uitoolkit", "ui toolkit", "uielements", "uxml", "uss", "uidocument", "visualelement", "panelsettings", "uxmlelement" }),

                new AdvisoryDocEntry(
                    id: "luban-design",
                    docPath: "skills/luban-design/MODULE.md",
                    summary: "Design rules for Luban config tables: never hand-edit generated code, schema workflow, Binary/JSON loaders, polymorphic beans.",
                    isDesignDoc: true,
                    isPlanned: true,
                    packageIds: new[] { "com.code-philosophy.luban", "com.focus-creative-games.luban" },
                    assemblyNames: new[] { "Luban.Runtime", "Luban" },
                    anchorTypes: new[] { "Luban.BeanBase", "Luban.ByteBuf", "Bright.Serialization.ByteBuf" },
                    namespacePrefixes: new[] { "Luban", "Bright.Serialization", "cfg" },
                    errorTypeHints: new[] { "BeanBase", "ByteBuf", "Luban" },
                    anchoredVersion: "3.0.0",
                    supportedRange: "[3.0.0,5.0.0-0)",
                    intentKeywords: new[] { "luban", "datatable", "configtable", "bytebuf", "beanbase", "导表", "配置表" }),

                new AdvisoryDocEntry(
                    id: "spine-design",
                    docPath: "skills/spine-design/MODULE.md",
                    summary: "Design rules for spine-unity 4.2/4.3: SkeletonAnimation vs SkeletonGraphic, AnimationState tracks/events, skins, URP RenderGraph.",
                    isDesignDoc: true,
                    isPlanned: true,
                    packageIds: new[] { "com.esotericsoftware.spine.spine-unity", "com.esotericsoftware.spine.spine-csharp" },
                    assemblyNames: new[] { "spine-unity", "spine-csharp" },
                    anchorTypes: new[] { "Spine.Unity.SkeletonAnimation", "Spine.Unity.SkeletonGraphic", "Spine.Skeleton" },
                    namespacePrefixes: new[] { "Spine.Unity", "Spine" },
                    errorTypeHints: new[] { "SkeletonAnimation", "SkeletonGraphic", "SkeletonDataAsset", "TrackEntry", "SpineAttribute" },
                    anchoredVersion: "4.2.0",
                    supportedRange: "[4.2.0,4.4.0-0)",
                    intentKeywords: new[] { "spine", "skeletonanimation", "skeletongraphic", "trackentry", "骨骼动画" }),

                new AdvisoryDocEntry(
                    id: "r3-design",
                    docPath: "skills/r3-design/MODULE.md",
                    summary: "Design rules for Cysharp R3 1.3.1: Observable, Subject, ReactiveProperty, UnityTimeProvider, RegisterTo lifetime, UniRx migration.",
                    isDesignDoc: true,
                    isPlanned: true,
                    packageIds: new[] { "com.cysharp.r3" },
                    assemblyNames: new[] { "R3.Unity", "R3" },
                    anchorTypes: new[] { "R3.Observable", "R3.UnityTimeProvider", "R3.ReactiveProperty`1" },
                    namespacePrefixes: new[] { "R3" },
                    errorTypeHints: new[] { "ReactiveProperty", "ReadOnlyReactiveProperty", "UnityTimeProvider", "DisposableBag", "RegisterTo" },
                    anchoredVersion: "1.3.1",
                    supportedRange: "[1.0.0,2.0.0-0)",
                    intentKeywords: new[] { "r3", "reactiveproperty", "observable", "unirx", "timeprovider", "响应式" }),

                new AdvisoryDocEntry(
                    id: "vcontainer-design",
                    docPath: "skills/vcontainer-design/MODULE.md",
                    summary: "Design rules for VContainer 1.19.0: LifetimeScope hierarchy, EntryPoints, RegisterComponentInHierarchy, prefab injection.",
                    isDesignDoc: true,
                    isPlanned: true,
                    packageIds: new[] { "jp.hadashikick.vcontainer" },
                    assemblyNames: new[] { "VContainer" },
                    anchorTypes: new[] { "VContainer.Unity.LifetimeScope", "VContainer.IContainerBuilder" },
                    namespacePrefixes: new[] { "VContainer" },
                    errorTypeHints: new[] { "LifetimeScope", "IContainerBuilder", "IObjectResolver", "IStartable", "ITickable", "RegisterEntryPoint" },
                    anchoredVersion: "1.19.0",
                    supportedRange: "[1.14.0,2.0.0-0)",
                    intentKeywords: new[] { "vcontainer", "lifetimescope", "dependency injection", "containerbuilder", "istartable", "itickable", "依赖注入" }),

                new AdvisoryDocEntry(
                    id: "fmod-design",
                    docPath: "skills/fmod-design/MODULE.md",
                    summary: "Design rules for FMOD for Unity 2.02/2.03: EventReference, Studio.EventInstance stop/release lifecycle, async banks, 3D attributes.",
                    isDesignDoc: true,
                    isPlanned: true,
                    packageIds: new[] { "com.fmod.unity" },
                    assemblyNames: new[] { "FMODUnity", "FMODUnityResonance" },
                    anchorTypes: new[] { "FMODUnity.RuntimeManager", "FMODUnity.EventReference", "FMOD.Studio.EventInstance" },
                    namespacePrefixes: new[] { "FMODUnity", "FMOD.Studio", "FMOD" },
                    errorTypeHints: new[] { "EventReference", "EventInstance", "RuntimeManager", "StudioEventEmitter" },
                    anchoredVersion: "2.03.0",
                    supportedRange: "[2.02.0,2.04.0-0)",
                    intentKeywords: new[] { "fmod", "fmodunity", "eventreference", "eventinstance", "runtimemanager", "soundbank", "音效引擎" }),

                // ---- Existing 21 general / workflow / manual advisory docs ----
                new AdvisoryDocEntry(
                    id: "project-scout",
                    docPath: "skills/project-scout/MODULE.md",
                    summary: "Reconnoiter an existing Unity project (version, packages, asmdef, folders, conventions) before proposing changes.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "project-scout", "scout", "reconnoiter", "project structure", "conventions", "onboarding" }),

                new AdvisoryDocEntry(
                    id: "architecture",
                    docPath: "skills/architecture/MODULE.md",
                    summary: "Gameplay and system architecture advice: module boundaries, scene/bootstrap layering, data ownership, execution order.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "architecture", "bootstrap", "layering", "module boundary", "data ownership", "execution order", "架构" }),

                new AdvisoryDocEntry(
                    id: "adr",
                    docPath: "skills/adr/MODULE.md",
                    summary: "Record a Unity architecture decision (ADR) with options, rationale and revisit triggers.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "adr", "architecture decision", "decision record", "tradeoff", "架构决策" }),

                new AdvisoryDocEntry(
                    id: "performance",
                    docPath: "skills/performance/MODULE.md",
                    summary: "High-signal review of Unity performance red flags: Update cadence, hot-path lookups, allocations, pooling, hidden runtime costs.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "performance", "gc alloc", "allocation", "pooling", "update cadence", "bottleneck", "profiler", "性能", "优化" }),

                new AdvisoryDocEntry(
                    id: "asmdef",
                    docPath: "skills/asmdef/MODULE.md",
                    summary: "Advise on Unity assembly definitions (asmdef): module boundaries, compile speed, editor/runtime/test split.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "asmdef", "assembly definition", "compile time", "circular dependency", "程序集" }),

                new AdvisoryDocEntry(
                    id: "blueprints",
                    docPath: "skills/blueprints/MODULE.md",
                    summary: "Starter architecture blueprints for small games (platformer, shooter, runner, puzzle, tower defense, clicker, card).",
                    isDesignDoc: false,
                    intentKeywords: new[] { "blueprint", "starter architecture", "platformer", "tower defense", "roguelike", "clicker", "card game", "蓝图" }),

                new AdvisoryDocEntry(
                    id: "script-roles",
                    docPath: "skills/script-roles/MODULE.md",
                    summary: "Decide a class's role (MonoBehaviour, ScriptableObject, plain C# service, presenter, installer) before generating scripts.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "script-roles", "script role", "class role", "presenter", "installer", "service class" }),

                new AdvisoryDocEntry(
                    id: "scene-contracts",
                    docPath: "skills/scene-contracts/MODULE.md",
                    summary: "Define explicit Unity scene composition contracts: required objects, component dependencies, bootstrap and reference wiring.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "scene-contracts", "scene contract", "scene composition", "scene wiring", "bootstrap scene", "场景契约" }),

                new AdvisoryDocEntry(
                    id: "testability",
                    docPath: "skills/testability/MODULE.md",
                    summary: "Decide what logic leaves MonoBehaviour for pure C# seams, and plan EditMode vs PlayMode tests.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "testability", "unit test", "editmode", "playmode", "nunit", "test seam", "可测试性" }),

                new AdvisoryDocEntry(
                    id: "patterns",
                    docPath: "skills/patterns/MODULE.md",
                    summary: "Choose among ScriptableObject, events, interfaces, state machine, object pool and service-layer designs.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "patterns", "design pattern", "state machine", "object pool", "event channel", "service layer", "设计模式", "状态机", "对象池" }),

                new AdvisoryDocEntry(
                    id: "async",
                    docPath: "skills/async/MODULE.md",
                    summary: "Choose among Update, coroutines, UniTask and timers for runtime work; define cleanup and cancellation ownership.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "async", "coroutine", "ienumerator", "cancellation", "timer", "yield", "协程", "异步" }),

                new AdvisoryDocEntry(
                    id: "inspector",
                    docPath: "skills/inspector/MODULE.md",
                    summary: "Design Inspector authoring UX: SerializeField exposure, Header/Tooltip organization, validation and attributes.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "inspector", "serializefield", "custom inspector", "propertydrawer", "onvalidate", "检视面板" }),

                new AdvisoryDocEntry(
                    id: "scriptdesign",
                    docPath: "skills/scriptdesign/MODULE.md",
                    summary: "Design review of gameplay scripts: responsibility, role choice, coupling, lifecycle, field ownership, testability.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "scriptdesign", "script design", "gameplay script", "coupling", "code review", "refactor script", "脚本设计" }),

                new AdvisoryDocEntry(
                    id: "yaml-editing",
                    docPath: "skills/yaml-editing/MODULE.md",
                    summary: "Last-resort guidance for safely hand-editing Unity YAML.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "yaml-editing", "unity yaml", "fileid", "hand-edit yaml", "scene yaml" }),

                new AdvisoryDocEntry(
                    id: "unity-cli",
                    docPath: "skills/unity-cli/MODULE.md",
                    summary: "Experimental Unity CLI on the bound project (opt-in): cold start with Editor closed, headless test, run and build.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "unity-cli", "unity cli", "headless", "closed editor", "cli_config" }),

                new AdvisoryDocEntry(
                    id: "manual-gameobject",
                    docPath: "skills/manual-gameobject/MODULE.md",
                    summary: "Manually create GameObjects, organize the Hierarchy, and adjust Transforms using Unity Editor UI.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "manual-gameobject", "manual gameobject", "guide gameobject" }),

                new AdvisoryDocEntry(
                    id: "manual-component",
                    docPath: "skills/manual-component/MODULE.md",
                    summary: "Manually add, configure, reorder, and copy components on GameObjects using Unity Editor UI.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "manual-component", "manual component", "guide component" }),

                new AdvisoryDocEntry(
                    id: "manual-material",
                    docPath: "skills/manual-material/MODULE.md",
                    summary: "Manually create and edit Materials and assign them to objects using Unity Editor UI.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "manual-material", "manual material", "guide material" }),

                new AdvisoryDocEntry(
                    id: "manual-scene",
                    docPath: "skills/manual-scene/MODULE.md",
                    summary: "Manually navigate, save, and manage scenes using Unity Editor UI.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "manual-scene", "manual scene", "guide scene" }),

                new AdvisoryDocEntry(
                    id: "skill-creator",
                    docPath: "skills/skill-creator/MODULE.md",
                    summary: "Guide for authoring user-defined custom UnitySkills skills inside your own Unity project.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "skill-creator", "custom skill", "unityskill attribute", "author skill", "自定义技能" }),

                new AdvisoryDocEntry(
                    id: "evaluation",
                    docPath: "skills/evaluation/MODULE.md",
                    summary: "Run the UnitySkills evaluation set (scored benchmark tasks) on the user's own Unity project.",
                    isDesignDoc: false,
                    intentKeywords: new[] { "unity-skills-eval", "evaluation benchmark", "unity_eval" })
            };
        }
    }
}

// Producer:Betsy
