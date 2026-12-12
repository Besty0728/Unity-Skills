using UnityEngine;
using UnityEditor;
using UnityEditorInternal;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class HybridCLRSkills
    {
        // ==================================================================================
        // E. Artifacts (3 skills)
        // ==================================================================================

        public static object GetHotUpdateDlls(string buildTarget = null)
        {
            if (Gate() is object unavailable) return unavailable;
            if (!TryParseBuildTarget(buildTarget, out var target, out var targetError)) return targetError;

            var outputDir = ResolveProjectPath(HotUpdateDllsDirFor(target));
            if (string.IsNullOrEmpty(outputDir))
                return MissingApi("SettingsUtil.GetHotUpdateDllsOutputDirByTarget(BuildTarget)");

            var expected = StaticPropStringList(SettingsUtilType, "HotUpdateAssemblyFilesIncludePreserved", out var expectedError)
                           ?? new List<string>();
            var artifacts = ListDllArtifacts(outputDir);
            var presentNames = new HashSet<string>(
                artifacts.Select(a => a.name).Where(n => n.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)),
                StringComparer.OrdinalIgnoreCase);

            return new
            {
                buildTarget = target.ToString(),
                outputDir,
                projectRelativeOutputDir = ToProjectRelative(outputDir),
                exists = Directory.Exists(outputDir),
                fileCount = artifacts.Length,
                files = artifacts,
                expectedAssemblies = expected.ToArray(),
                expectedResolveError = expectedError,
                missing = expected.Where(f => !presentNames.Contains(f)).ToArray(),
                unexpected = presentNames.Where(n => !expected.Contains(n, StringComparer.OrdinalIgnoreCase)).ToArray(),
                note = "Unity will not import a bare .dll under Assets/ as data — stage it with hybridclr:copy_hotupdate_dlls (default extension .bytes) before adding it to a YooAsset collector."
            };
        }

        private sealed class DllArtifact
        {
            public string name;
            public string path;
            public long sizeBytes;
            public string lastWriteUtc;
        }

        private static DllArtifact[] ListDllArtifacts(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return Array.Empty<DllArtifact>();

            try
            {
                return Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly)
                    .OrderBy(Path.GetFileName, StringComparer.Ordinal)
                    .Select(f =>
                    {
                        var fi = new FileInfo(f);
                        return new DllArtifact
                        {
                            name = fi.Name,
                            path = Normalize(f),
                            sizeBytes = fi.Length,
                            lastWriteUtc = fi.LastWriteTimeUtc.ToString("o")
                        };
                    })
                    .ToArray();
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"[HybridCLR] could not enumerate '{dir}': {ex.Message}");
                return Array.Empty<DllArtifact>();
            }
        }

        public static object CopyHotUpdateDlls(
            string destination,
            string buildTarget = null,
            string extension = ".bytes",
            string[] assemblies = null,
            bool includeAotAssemblies = false,
            bool clearDestination = false)
        {
            if (Gate() is object unavailable) return unavailable;
            if (Validate.Required(destination, "destination") is object destErr) return destErr;
            if (Validate.SafePath(destination, "destination") is object safeErr) return safeErr;
            if (!TryParseBuildTarget(buildTarget, out var target, out var targetError)) return targetError;

            var normalizedDestination = destination.Replace('\\', '/').TrimEnd('/');
            if (!normalizedDestination.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
                !normalizedDestination.Equals("Assets", StringComparison.OrdinalIgnoreCase))
            {
                return new
                {
                    error = $"destination must be under Assets/ so Unity can import the staged files; got '{destination}'.",
                    hint = "Example: Assets/HotUpdateDlls"
                };
            }

            var ext = string.IsNullOrWhiteSpace(extension) ? string.Empty : extension.Trim();
            if (ext.Length > 0 && !ext.StartsWith("."))
                ext = "." + ext;
            if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
            {
                return new
                {
                    error = "extension=\".dll\" would make Unity treat the staged files as managed plugins and try to load them into the Editor domain.",
                    hint = "Use \".bytes\" (default) so they import as TextAsset, which is what a YooAsset collector expects."
                };
            }

            var sourceDir = ResolveProjectPath(HotUpdateDllsDirFor(target));
            if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
            {
                return new
                {
                    error = $"Hot-update DLL directory does not exist: {ToProjectRelative(sourceDir) ?? "(unresolved)"}",
                    hint = $"Run hybridclr:compile_dll(buildTarget=\"{target}\") first.",
                    // Declared: the classifier would read "does not exist" as a lookup miss and offer asset_find.
                    relatedSkills = new[] { "hybridclr:compile_dll" },
                    suggestedFixes = new[]
                    {
                        new SuggestedFix { action = "retry", skill = "hybridclr", args = new { action = "compile_dll", buildTarget = target }, reason = "The DLLs to stage are produced by hybridclr:compile_dll for this build target." }
                    }
                };
            }

            var wanted = StaticPropStringList(SettingsUtilType, "HotUpdateAssemblyFilesIncludePreserved", out _) ?? new List<string>();
            if (assemblies != null && assemblies.Length > 0)
            {
                wanted = CleanNames(assemblies)
                    .Select(a => a.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? a : a + ".dll")
                    .ToList();
            }

            var sources = new List<string>();
            var skipped = new List<object>();
            foreach (var fileName in wanted)
            {
                var src = Path.Combine(sourceDir, fileName);
                if (File.Exists(src)) sources.Add(src);
                else skipped.Add(new { name = fileName, reason = "not found in hot-update DLL output" });
            }

            object aotAssemblies = null;
            if (includeAotAssemblies)
            {
                var aotDir = ResolveProjectPath(StrippedAotDirFor(target));
                // 9.x has no patchAOTAssemblies setting: the generated PatchedAOTAssemblyList names the supplementary-metadata DLLs.
                List<string> aotNames;
                string aotSource;
                if (IsApi9)
                {
                    var generated = ReadGeneratedPatchedAotList(out var listProblem);
                    if (generated == null)
                    {
                        return new
                        {
                            error = $"includeAotAssemblies needs the generated PatchedAOTAssemblyList, but {listProblem}.",
                            hint = "Run hybridclr:generate_all (or hybridclr:generate_step step=\"aot_generic_reference\") first, then retry. Nothing was copied.",
                            apiLine = ApiLine(),
                            relatedSkills = new[] { "hybridclr:generate_all", "hybridclr:generate_step" },
                            suggestedFixes = new[]
                            {
                                new SuggestedFix { action = "retry", skill = "hybridclr", args = new { action = "generate_all" }, reason = "It writes AOTGenericReferences.cs, whose PatchedAOTAssemblyList names the AOT DLLs to stage." }
                            }
                        };
                    }
                    aotNames = generated.ToList();
                    aotSource = "PatchedAOTAssemblyList";
                }
                else
                {
                    aotNames = StaticPropStringList(SettingsUtilType, "AOTAssemblyNames", out _) ?? new List<string>();
                    aotSource = "patchAOTAssemblies";
                }

                int stagedBefore = sources.Count;
                foreach (var name in aotNames)
                {
                    var fileName = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll";
                    var src = string.IsNullOrEmpty(aotDir) ? null : Path.Combine(aotDir, fileName);
                    if (!string.IsNullOrEmpty(src) && File.Exists(src)) sources.Add(src);
                    else skipped.Add(new { name = fileName, reason = "not found in stripped AOT output — run hybridclr:generate_step(step=\"aot_dlls\")" });
                }
                aotAssemblies = new { source = aotSource, requested = aotNames.Count, staged = sources.Count - stagedBefore };
            }

            if (sources.Count == 0)
            {
                return new
                {
                    error = "Nothing to copy — none of the requested assemblies exist in the compiled output.",
                    sourceDir = ToProjectRelative(sourceDir),
                    skipped = skipped.ToArray(),
                    hint = $"Run hybridclr:compile_dll(buildTarget=\"{target}\") and check hybridclr:hotupdate_dlls."
                };
            }

            var absoluteDestination = Normalize(Path.Combine(ProjectRoot(), normalizedDestination));

            if (WorkflowManager.IsRecording)
            {
                WorkflowManager.SnapshotSetting(FileSetKey,
                    JsonConvert.SerializeObject(CaptureFileSet("stagedDlls", absoluteDestination, refreshAssetDatabase: true)),
                    $"HybridCLR: Stage hot-update DLLs into {normalizedDestination}");
            }

            try
            {
                if (clearDestination && Directory.Exists(absoluteDestination))
                {
                    foreach (var f in Directory.GetFiles(absoluteDestination, "*", SearchOption.TopDirectoryOnly))
                    {
                        if (f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                        File.Delete(f);
                        var meta = f + ".meta";
                        if (File.Exists(meta)) File.Delete(meta);
                    }
                }

                Directory.CreateDirectory(absoluteDestination);

                var copied = new List<object>();
                foreach (var src in sources)
                {
                    var targetName = Path.GetFileNameWithoutExtension(src) + (ext.Length > 0 ? ext : Path.GetExtension(src));
                    var dst = Path.Combine(absoluteDestination, targetName);
                    File.Copy(src, dst, true);
                    copied.Add(new
                    {
                        source = ToProjectRelative(Normalize(src)),
                        destination = $"{normalizedDestination}/{targetName}",
                        sizeBytes = new FileInfo(dst).Length
                    });
                }

                AssetDatabase.Refresh();
                SkillsLogger.Log($"[HybridCLR] staged {copied.Count} hot-update file(s) into {normalizedDestination}");

                return new
                {
                    success = true,
                    buildTarget = target.ToString(),
                    destination = normalizedDestination,
                    extension = ext,
                    copiedCount = copied.Count,
                    copied = copied.ToArray(),
                    skipped = skipped.ToArray(),
                    aotAssemblies,
                    next = "Point a YooAsset collector at this directory (yooasset_collector:add_collector), then run yooasset:build."
                };
            }
            catch (Exception ex)
            {
                return new
                {
                    success = false,
                    error = ex.Message,
                    exceptionType = ex.GetType().Name,
                    destination = normalizedDestination
                };
            }
        }

        public static object AotGenericRefs(bool includeContent = false)
        {
            if (Gate() is object unavailable) return unavailable;

            var settings = SettingsInstance();
            if (settings == null) return MissingApi("SettingsUtil.HybridCLRSettings");

            var absolute = AotGenericReferencesPath();
            if (string.IsNullOrEmpty(absolute))
                return new { error = "HybridCLRSettings.outputAOTGenericReferenceFile is empty — AOTGenericReferences generation is disabled." };

            bool api9 = IsApi9;
            var configured = api9 ? null : StaticPropStringList(SettingsUtilType, "AOTAssemblyNames", out _) ?? new List<string>();

            if (!File.Exists(absolute))
            {
                return new
                {
                    exists = false,
                    path = absolute,
                    projectRelativePath = ToProjectRelative(absolute),
                    configuredPatchAOTAssemblies = configured?.ToArray(),
                    hint = "Run hybridclr:generate_step(step=\"aot_generic_reference\") or hybridclr:generate_all to produce it."
                };
            }

            string content;
            try { content = File.ReadAllText(absolute); }
            catch (Exception ex)
            {
                return new { error = $"Could not read '{absolute}': {ex.Message}" };
            }

            var patched = ParsePatchedAotAssemblyList(content);
            var fi = new FileInfo(absolute);

            // HybridCLR writes patchAOTAssemblies without a .dll suffix, but PatchedAOTAssemblyList is written
            // with module names that include the suffix, so it must be stripped before comparing.
            string Stem(string s) => s.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 4) : s;
            var patchedStems = new HashSet<string>(patched.Select(Stem), StringComparer.OrdinalIgnoreCase);
            var configuredStems = new HashSet<string>((configured ?? new List<string>()).Select(Stem), StringComparer.OrdinalIgnoreCase);

            return new
            {
                exists = true,
                path = absolute,
                projectRelativePath = ToProjectRelative(absolute),
                lastWriteUtc = fi.LastWriteTimeUtc.ToString("o"),
                sizeBytes = fi.Length,
                patchedAOTAssemblyList = patched,
                configuredPatchAOTAssemblies = configured?.ToArray(),
                inSync = api9 ? (bool?)null : patchedStems.SetEquals(configuredStems),
                missingFromSettings = api9 ? null : patchedStems.Except(configuredStems).OrderBy(s => s, StringComparer.Ordinal).ToArray(),
                extraInSettings = api9 ? null : configuredStems.Except(patchedStems).OrderBy(s => s, StringComparer.Ordinal).ToArray(),
                genericTypeCount = CountCommentBlockLines(content, "// {{ AOT generic types"),
                content = includeContent ? content : null,
                note = api9
                    ? "hybridclr_unity 9.x has no patchAOTAssemblies setting: PatchedAOTAssemblyList is the list to load with RuntimeApi.LoadMetadataForAOTAssembly. Stage the DLLs with hybridclr:copy_hotupdate_dlls(includeAotAssemblies=true)."
                    : "inSync=false means the generated list and settings.patchAOTAssemblies disagree — copy missingFromSettings into hybridclr:settings_set(patchAOTAssemblies=[...]) or generic instantiations will throw at runtime."
            };
        }

        private static readonly Regex QuotedEntry = new Regex("\"([^\"]+)\"", RegexOptions.Compiled);

        private static string[] ParsePatchedAotAssemblyList(string content) =>
            TryParsePatchedAotAssemblyList(content, out var list) ? list : Array.Empty<string>();

        /// <summary>False when the PatchedAOTAssemblyList initializer is absent, so "no list" and "empty list" stay distinguishable.</summary>
        private static bool TryParsePatchedAotAssemblyList(string content, out string[] list)
        {
            list = null;
            if (string.IsNullOrEmpty(content)) return false;

            int start = content.IndexOf("PatchedAOTAssemblyList", StringComparison.Ordinal);
            if (start < 0) return false;

            int open = content.IndexOf('{', start);
            if (open < 0) return false;

            int close = content.IndexOf("};", open, StringComparison.Ordinal);
            if (close < 0) return false;

            list = QuotedEntry.Matches(content.Substring(open, close - open))
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .ToArray();
            return true;
        }

        /// <summary>
        /// The PatchedAOTAssemblyList the last aot_generic_reference step wrote; null with <paramref name="problem"/> set
        /// when the file is not configured, not generated yet, or has no such list.
        /// </summary>
        private static string[] ReadGeneratedPatchedAotList(out string problem)
        {
            problem = null;
            var path = AotGenericReferencesPath();
            if (string.IsNullOrEmpty(path))
            {
                problem = "HybridCLRSettings.outputAOTGenericReferenceFile is empty";
                return null;
            }
            if (!File.Exists(path))
            {
                problem = $"{ToProjectRelative(path)} has not been generated yet";
                return null;
            }

            string content;
            try { content = File.ReadAllText(path); }
            catch (Exception ex)
            {
                problem = $"{ToProjectRelative(path)} could not be read ({ex.Message})";
                return null;
            }

            if (!TryParsePatchedAotAssemblyList(content, out var list))
            {
                problem = $"{ToProjectRelative(path)} declares no PatchedAOTAssemblyList";
                return null;
            }
            return list;
        }

        /// <summary>
        /// Counts the <c>// xxx</c> lines inside a generator's <c>// {{ label</c> ... <c>// }}</c> block.
        /// Generic types are only emitted as comments, so this is the only way to count how many there are.
        /// </summary>
        private static int CountCommentBlockLines(string content, string blockHeader)
        {
            if (string.IsNullOrEmpty(content)) return 0;

            int start = content.IndexOf(blockHeader, StringComparison.Ordinal);
            if (start < 0) return 0;

            int end = content.IndexOf("// }}", start + blockHeader.Length, StringComparison.Ordinal);
            if (end < 0) return 0;

            return content
                .Substring(start + blockHeader.Length, end - start - blockHeader.Length)
                .Split('\n')
                .Count(line => line.TrimStart().StartsWith("//", StringComparison.Ordinal));
        }

        // ==================================================================================
        // InstallerController handle — constructing it reads package metadata from disk and can throw,
        // so all access is funneled through here.
        // ==================================================================================

        private sealed class InstallerHandle
        {
            private readonly object _instance;
            internal string Error { get; }

            /// <summary>The constructor threw NotSupportedException: the installed release has no entry for this Unity version (9.x, 8.15+).</summary>
            internal bool UnsupportedUnity { get; }

            internal InstallerHandle()
            {
                var type = InstallerControllerType;
                if (type == null)
                {
                    Error = "HybridCLR Installer.InstallerController not found";
                    return;
                }

                try { _instance = Activator.CreateInstance(type); }
                catch (Exception ex)
                {
                    var inner = ex.InnerException ?? ex;
                    Error = inner.Message;
                    UnsupportedUnity = inner is NotSupportedException;
                }
            }

            internal bool HasInstalledHybridCLR()
            {
                if (Invoke("HasInstalledHybridCLR") is bool installed) return installed;

                // Without a controller (its constructor failed) the upstream check is still this directory test.
                var il2cppDir = StaticPropString(SettingsUtilType, "LocalIl2CppDir");
                return !string.IsNullOrEmpty(il2cppDir) && Directory.Exists($"{il2cppDir}/libil2cpp/hybridclr");
            }

            internal object Invoke(string methodName)
            {
                if (_instance == null) return null;
                try
                {
                    var m = _instance.GetType().GetMethod(methodName,
                        BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                    return m?.Invoke(_instance, null);
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogVerbose($"[HybridCLR] InstallerController.{methodName}() failed: {(ex.InnerException ?? ex).Message}");
                    return null;
                }
            }

            internal object Member(string propertyName)
            {
                if (_instance == null) return null;
                try
                {
                    var p = _instance.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
                    return p?.GetValue(_instance);
                }
                catch (Exception ex)
                {
                    SkillsLogger.LogVerbose($"[HybridCLR] InstallerController.{propertyName} read failed: {(ex.InnerException ?? ex).Message}");
                    return null;
                }
            }

            internal string StringMember(string propertyName) => Member(propertyName) as string;
        }
    }
}

// Producer:Betsy
