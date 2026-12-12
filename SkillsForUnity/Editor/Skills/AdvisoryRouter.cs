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
    /// All 18 <c>*-design</c> entries and all 21 general
    /// advisory modules are registered in <see cref="Registry"/>. Before emitting any doc path from
    /// <see cref="GetActiveDesignDocs"/>, <see cref="RecommendDocs"/>, <see cref="SuggestDocsForScript"/>,
    /// or <see cref="SuggestDocsForConsoleErrors"/>, the router verifies that the target doc file exists
    /// under the shipped <c>unity-skills~</c> template root. <see cref="GetDetectedOptionalPackages"/>
    /// also reports packages whose docs are unavailable on disk.
    /// </summary>
    [InitializeOnLoad]
    public static partial class AdvisoryRouter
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
    }
}

// Producer:Betsy
