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
        // B. Settings (2 skills)
        // ==================================================================================

        public static object SettingsGet()
        {
            if (Gate() is object unavailable) return unavailable;

            var snap = CaptureSettings();
            if (snap == null) return MissingApi("SettingsUtil.HybridCLRSettings");

            var namesExcl = StaticPropStringList(SettingsUtilType, "HotUpdateAssemblyNamesExcludePreserved", out var exclError);
            var namesIncl = StaticPropStringList(SettingsUtilType, "HotUpdateAssemblyNamesIncludePreserved", out var inclError);
            var filesIncl = StaticPropStringList(SettingsUtilType, "HotUpdateAssemblyFilesIncludePreserved", out _);

            var missingAsmdefs = (snap.hotUpdateAssemblyDefinitions ?? Array.Empty<string>())
                .Where(p => AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>(p) == null)
                .ToArray();
            var unsupportedFields = UnsupportedSettingFields();

            return new
            {
                settingsAssetPath = "ProjectSettings/HybridCLRSettings.asset",
                settings = snap,
                resolved = new
                {
                    hotUpdateAssemblyNamesExcludePreserved = namesExcl?.ToArray() ?? Array.Empty<string>(),
                    hotUpdateAssemblyNamesIncludePreserved = namesIncl?.ToArray() ?? Array.Empty<string>(),
                    hotUpdateAssemblyFilesIncludePreserved = filesIncl?.ToArray() ?? Array.Empty<string>(),
                    patchAOTAssemblies = snap.patchAOTAssemblies,
                    resolveErrors = new[] { exclError, inclError }.Where(e => !string.IsNullOrEmpty(e)).ToArray(),
                    unresolvedAssemblyDefinitions = missingAsmdefs
                },
                unsupportedFields,
                notes = new[]
                {
                    "HybridCLRSettings is a ScriptableObject serialized to ProjectSettings/, not an AssetDatabase asset — it will not appear in asset_* skills.",
                    unsupportedFields.Length > 0
                        ? "outputLinkFile and outputAOTGenericReferenceFile are relative to Assets/. unsupportedFields were removed upstream: the output dirs are fixed (hybridclr:paths) and the AOT metadata list is the generated PatchedAOTAssemblyList (hybridclr:aot_generic_refs)."
                        : "outputLinkFile and outputAOTGenericReferenceFile are relative to Assets/; the two output root dirs are relative to the project directory.",
                    "The field name 'externalHotUpdateAssembliyDirs' is spelled that way upstream (typo in HybridCLR source); the skill parameter is spelled 'externalHotUpdateAssemblyDirs'."
                }
            };
        }

        public static object SettingsSet(
            bool? enable = null,
            bool? useGlobalIl2cpp = null,
            string[] hotUpdateAssemblies = null,
            string[] hotUpdateAssemblyDefinitions = null,
            string[] preserveHotUpdateAssemblies = null,
            string[] patchAOTAssemblies = null,
            string[] externalHotUpdateAssemblyDirs = null,
            string hotUpdateDllCompileOutputRootDir = null,
            string strippedAOTDllOutputRootDir = null,
            string outputLinkFile = null,
            string outputAOTGenericReferenceFile = null,
            int? maxGenericReferenceIteration = null,
            int? maxMethodBridgeGenericIteration = null,
            string hybridclrRepoURL = null,
            string il2cppPlusRepoURL = null)
        {
            if (Gate() is object unavailable) return unavailable;

            var settings = SettingsInstance();
            if (settings == null) return MissingApi("SettingsUtil.HybridCLRSettings");

            var before = CaptureSettings();
            if (before == null) return MissingApi("HybridCLRSettings public fields");

            // Rejected as a whole rather than half-applied: a caller that still passes these has the 8.x workflow in mind.
            var removed = new List<string>();
            if (patchAOTAssemblies != null) removed.Add("patchAOTAssemblies");
            if (hotUpdateDllCompileOutputRootDir != null) removed.Add("hotUpdateDllCompileOutputRootDir");
            if (strippedAOTDllOutputRootDir != null) removed.Add("strippedAOTDllOutputRootDir");
            removed.RemoveAll(f => SettingsField(f) != null);
            if (removed.Count > 0)
            {
                return new
                {
                    error = $"{string.Join(", ", removed)} no longer exist{(removed.Count == 1 ? "s" : "")} in hybridclr_unity {InstalledPackageVersion() ?? "9.x"}; nothing was written. " +
                            string.Join(" ", removed.Select(Api9Replacement)),
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = removed[0],
                    unsupportedFields = removed.ToArray(),
                    apiLine = ApiLine()
                };
            }

            if (maxGenericReferenceIteration.HasValue &&
                Validate.InRange(maxGenericReferenceIteration.Value, 1, 20, "maxGenericReferenceIteration") is object genErr)
                return genErr;
            if (maxMethodBridgeGenericIteration.HasValue &&
                Validate.InRange(maxMethodBridgeGenericIteration.Value, 1, 20, "maxMethodBridgeGenericIteration") is object bridgeErr)
                return bridgeErr;

            var unresolved = new List<string>();
            if (hotUpdateAssemblyDefinitions != null)
            {
                foreach (var p in hotUpdateAssemblyDefinitions)
                {
                    if (string.IsNullOrWhiteSpace(p)) continue;
                    if (Validate.SafePath(p, "hotUpdateAssemblyDefinitions") is object pathErr) return pathErr;
                    if (!p.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase))
                        return new { error = $"hotUpdateAssemblyDefinitions entries must be .asmdef asset paths; got '{p}'." };
                }
            }

            if (WorkflowManager.IsRecording)
            {
                WorkflowManager.SnapshotSetting(SettingsKey,
                    JsonConvert.SerializeObject(before),
                    "HybridCLR: Settings");
            }

            // This step only handles the Ctrl+Z in-memory rollback; the file-side rollback is done by the
            // workflow restorer — this object lives under ProjectSettings/, written to disk by
            // HybridCLRSettings.Save(), and isn't driven by Unity's undo stack.
            if (settings is UnityEngine.Object settingsObject)
                Undo.RegisterCompleteObjectUndo(settingsObject, "HybridCLR Settings");

            var changed = new List<string>();
            // Fields this package version doesn't declare used to be skipped with a console-only warning.
            var unsupported = new List<string>();

            void SetField(string field, object value, string label)
            {
                var f = SettingsField(field);
                if (f == null)
                {
                    unsupported.Add(label);
                    return;
                }
                f.SetValue(settings, value);
                changed.Add(label);
            }

            if (enable.HasValue) SetField("enable", enable.Value, "enable");
            if (useGlobalIl2cpp.HasValue) SetField("useGlobalIl2cpp", useGlobalIl2cpp.Value, "useGlobalIl2cpp");
            if (hotUpdateAssemblies != null) SetField("hotUpdateAssemblies", CleanNames(hotUpdateAssemblies), "hotUpdateAssemblies");
            if (preserveHotUpdateAssemblies != null) SetField("preserveHotUpdateAssemblies", CleanNames(preserveHotUpdateAssemblies), "preserveHotUpdateAssemblies");
            if (patchAOTAssemblies != null) SetField("patchAOTAssemblies", CleanNames(patchAOTAssemblies), "patchAOTAssemblies");
            if (externalHotUpdateAssemblyDirs != null) SetField("externalHotUpdateAssembliyDirs", CleanNames(externalHotUpdateAssemblyDirs), "externalHotUpdateAssembliyDirs");
            if (hotUpdateDllCompileOutputRootDir != null) SetField("hotUpdateDllCompileOutputRootDir", hotUpdateDllCompileOutputRootDir, "hotUpdateDllCompileOutputRootDir");
            if (strippedAOTDllOutputRootDir != null) SetField("strippedAOTDllOutputRootDir", strippedAOTDllOutputRootDir, "strippedAOTDllOutputRootDir");
            if (outputLinkFile != null) SetField("outputLinkFile", outputLinkFile, "outputLinkFile");
            if (outputAOTGenericReferenceFile != null) SetField("outputAOTGenericReferenceFile", outputAOTGenericReferenceFile, "outputAOTGenericReferenceFile");
            if (maxGenericReferenceIteration.HasValue) SetField("maxGenericReferenceIteration", maxGenericReferenceIteration.Value, "maxGenericReferenceIteration");
            if (maxMethodBridgeGenericIteration.HasValue) SetField("maxMethodBridgeGenericIteration", maxMethodBridgeGenericIteration.Value, "maxMethodBridgeGenericIteration");
            if (hybridclrRepoURL != null) SetField("hybridclrRepoURL", hybridclrRepoURL, "hybridclrRepoURL");
            if (il2cppPlusRepoURL != null) SetField("il2cppPlusRepoURL", il2cppPlusRepoURL, "il2cppPlusRepoURL");

            if (hotUpdateAssemblyDefinitions != null)
            {
                if (SettingsField("hotUpdateAssemblyDefinitions") == null)
                    unsupported.Add("hotUpdateAssemblyDefinitions");
                else
                {
                    AssignAsmdefs(settings, hotUpdateAssemblyDefinitions, out unresolved);
                    changed.Add("hotUpdateAssemblyDefinitions");
                }
            }

            if (changed.Count == 0 && unsupported.Count > 0)
                return new
                {
                    error = $"This HybridCLR version's settings declare none of: {string.Join(", ", unsupported)}; nothing was written.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = unsupported[0],
                    unsupportedFields = unsupported.ToArray(),
                };

            if (changed.Count == 0)
            {
                return new
                {
                    changed = Array.Empty<string>(),
                    settings = before,
                    note = "No parameters supplied — nothing was written. Pass at least one field to change."
                };
            }

            if (!SaveSettings())
                return new { error = "HybridCLRSettings.Save() could not be invoked; changes are in memory only and will be lost on domain reload." };

            var after = CaptureSettings();
            SkillsLogger.Log($"[HybridCLR] settings updated: {string.Join(", ", changed)}");

            return new
            {
                changed = changed.ToArray(),
                settings = after,
                unresolvedAssemblyDefinitions = unresolved.ToArray(),
                unsupportedFields = unsupported.ToArray(),
                settingsAssetPath = "ProjectSettings/HybridCLRSettings.asset",
                warning = unresolved.Count > 0
                    ? $"{unresolved.Count} asmdef path(s) could not be loaded and were dropped from hotUpdateAssemblyDefinitions."
                    : null
            };
        }

        // Settings fields hybridclr_unity 9.x removed (the 8.x declarations are the reference); absent on 9.x, present on 8.x.
        private static readonly string[] Api9RemovedSettingFields =
            { "patchAOTAssemblies", "hotUpdateDllCompileOutputRootDir", "strippedAOTDllOutputRootDir" };

        private static string[] UnsupportedSettingFields() =>
            Api9RemovedSettingFields.Where(f => SettingsField(f) == null).ToArray();

        private static string Api9Replacement(string field)
        {
            switch (field)
            {
                case "patchAOTAssemblies":
                    return "patchAOTAssemblies: replaced by the generated AOTGenericReferences.PatchedAOTAssemblyList (read it with hybridclr:aot_generic_refs).";
                case "hotUpdateDllCompileOutputRootDir":
                    return "hotUpdateDllCompileOutputRootDir: removed; hot-update DLLs always compile into a fixed per-target directory (hybridclr:paths, hotUpdateDllsDir).";
                case "strippedAOTDllOutputRootDir":
                    return "strippedAOTDllOutputRootDir: removed; stripped AOT DLLs always go to a fixed per-target directory (hybridclr:paths, strippedAotDir).";
                default:
                    return $"{field}: removed.";
            }
        }

        private static string[] CleanNames(string[] values) =>
            (values ?? Array.Empty<string>())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .ToArray();

        // ==================================================================================
        // C. Diagnostics (1 skill)
        // ==================================================================================

        public static object ValidateSetup(string buildTarget = null)
        {
            if (Gate() is object unavailable) return unavailable;
            if (!TryParseBuildTarget(buildTarget, out var target, out var targetError)) return targetError;

            var errors = new List<object>();
            var warnings = new List<object>();
            var checks = new List<object>();

            void Check(string id, bool passed, string detail, string fix)
            {
                checks.Add(new { id, passed, detail });
                if (!passed) errors.Add(new { id, detail, fix });
            }

            void Warn(string id, bool passed, string detail, string advice)
            {
                checks.Add(new { id, passed, detail });
                if (!passed) warnings.Add(new { id, detail, fix = advice });
            }

            var settings = SettingsInstance();
            if (settings == null)
                return MissingApi("SettingsUtil.HybridCLRSettings");

            bool enabled = (StaticProp(SettingsUtilType, "Enable") as bool?) ?? false;
            Check("enable", enabled,
                $"HybridCLRSettings.enable = {enabled}",
                "Call hybridclr:settings_set with enable=true.");

            var backend = ActiveScriptingBackend();
            bool isIl2cpp = string.Equals(backend, "IL2CPP", StringComparison.OrdinalIgnoreCase);
            Check("scriptingBackend", isIl2cpp,
                $"Scripting backend for the active build target is {backend}",
                "HybridCLR requires IL2CPP. Set it in Project Settings > Player > Other Settings > Scripting Backend.");

            var installer = new InstallerHandle();
            if (installer.UnsupportedUnity)
            {
                Check("unityVersionSupported", false,
                    $"Unity {Application.unityVersion} is not supported by this hybridclr_unity release: {installer.Error}",
                    "Use an editor listed in hybridclr:install_status.supportedUnityVersions, or a hybridclr_unity release that supports this one.");
            }

            bool hasInstalled = installer.HasInstalledHybridCLR();
            Check("il2cppInstalled", hasInstalled,
                hasInstalled ? "libil2cpp is patched with hybridclr." : "libil2cpp has NOT been patched.",
                "Open HybridCLR/Installer... in the Editor and run the install once (clones two git repos).");

            if (hasInstalled && installer.Error == null)
            {
                var pkgVersion = installer.StringMember("PackageVersion");
                var installedVersion = installer.StringMember("InstalledLibil2cppVersion")?.Trim();
                Warn("libil2cppVersionMatch",
                    !string.IsNullOrEmpty(pkgVersion) && string.Equals(pkgVersion, installedVersion, StringComparison.Ordinal),
                    $"package {pkgVersion ?? "?"} vs installed libil2cpp {installedVersion ?? "?"}",
                    "Re-run HybridCLR/Installer... — the package was upgraded after the last install.");
            }

            var hotUpdateNames = StaticPropStringList(SettingsUtilType, "HotUpdateAssemblyNamesExcludePreserved", out var hotUpdateError);
            if (!string.IsNullOrEmpty(hotUpdateError))
            {
                errors.Add(new
                {
                    id = "hotUpdateAssemblyResolve",
                    detail = hotUpdateError,
                    fix = "Fix the duplicate/invalid entry via hybridclr:settings_set."
                });
            }
            Check("hotUpdateAssembliesConfigured", hotUpdateNames != null && hotUpdateNames.Count > 0,
                $"{hotUpdateNames?.Count ?? 0} hot-update assemblies configured",
                "Add asmdefs or names via hybridclr:settings_set(hotUpdateAssemblyDefinitions=[...]) — nothing can be hot-updated otherwise.");

            var asmdefField = SettingsField("hotUpdateAssemblyDefinitions");
            var brokenAsmdefs = (asmdefField?.GetValue(settings) as UnityEngine.Object[])
                ?.Select((o, i) => new { o, i })
                .Where(x => x.o == null)
                .Select(x => x.i)
                .ToArray() ?? Array.Empty<int>();
            Check("assemblyDefinitionsResolvable", brokenAsmdefs.Length == 0,
                brokenAsmdefs.Length == 0 ? "All asmdef references resolve." : $"{brokenAsmdefs.Length} null entries at index {string.Join(", ", brokenAsmdefs)}",
                "A referenced asmdef asset was deleted or moved. Re-set hotUpdateAssemblyDefinitions.");

            // 9.x has no patchAOTAssemblies: the generated PatchedAOTAssemblyList is the list, checked below as AOTGenericReferences.cs.
            if (!IsApi9)
            {
                var aotNames = StaticPropStringList(SettingsUtilType, "AOTAssemblyNames", out _);
                Warn("patchAOTAssemblies", (aotNames?.Count ?? 0) > 0,
                    $"{aotNames?.Count ?? 0} AOT assemblies listed for metadata supplementation",
                    "Run hybridclr:generate_step(step=\"aot_generic_reference\") and copy PatchedAOTAssemblyList into patchAOTAssemblies, or generic instantiations will throw at runtime.");
            }

            var linkXml = LinkXmlPath();
            var aotRefs = AotGenericReferencesPath();
            Warn("linkXmlGenerated", !string.IsNullOrEmpty(linkXml) && File.Exists(linkXml),
                $"link.xml: {(string.IsNullOrEmpty(linkXml) ? "not configured" : ToProjectRelative(linkXml))}",
                "Run hybridclr:generate_all or hybridclr:generate_step(step=\"link_xml\").");
            Warn("aotGenericReferencesGenerated", !string.IsNullOrEmpty(aotRefs) && File.Exists(aotRefs),
                $"AOTGenericReferences.cs: {(string.IsNullOrEmpty(aotRefs) ? "not configured" : ToProjectRelative(aotRefs))}",
                "Run hybridclr:generate_all or hybridclr:generate_step(step=\"aot_generic_reference\").");

            var dllDir = ResolveProjectPath(HotUpdateDllsDirFor(target));
            var expectedFiles = StaticPropStringList(SettingsUtilType, "HotUpdateAssemblyFilesIncludePreserved", out _) ?? new List<string>();
            var missingDlls = expectedFiles
                .Where(f => string.IsNullOrEmpty(dllDir) || !File.Exists(Path.Combine(dllDir, f)))
                .ToArray();
            Warn("hotUpdateDllsCompiled", expectedFiles.Count > 0 && missingDlls.Length == 0,
                missingDlls.Length == 0
                    ? $"All {expectedFiles.Count} hot-update DLLs present in {ToProjectRelative(dllDir)}"
                    : $"Missing in {ToProjectRelative(dllDir)}: {string.Join(", ", missingDlls)}",
                $"Run hybridclr:compile_dll(buildTarget=\"{target}\").");

            return new
            {
                ok = errors.Count == 0,
                buildTarget = target.ToString(),
                errorCount = errors.Count,
                warningCount = warnings.Count,
                errors = errors.ToArray(),
                warnings = warnings.ToArray(),
                checks = checks.ToArray(),
                docs = DocsUrl
            };
        }

        private static string ActiveScriptingBackend()
        {
            try
            {
                var target = EditorUserBuildSettings.activeBuildTarget;
                var group = BuildPipeline.GetBuildTargetGroup(target);
                return PlayerSettings
                    .GetScriptingBackend(UnityEditor.Build.NamedBuildTarget.FromBuildTargetGroup(group))
                    .ToString();
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[HybridCLR] scripting backend probe failed: {ex.Message}");
                return "unknown";
            }
        }

        // ==================================================================================
        // D. Compilation and generation (3 skills) — long-running, blocks the main thread
        // ==================================================================================

        public static object CompileDlls(string buildTarget = null, bool developmentBuild = false)
        {
            if (Gate() is object unavailable) return unavailable;
            if (!TryParseBuildTarget(buildTarget, out var target, out var targetError)) return targetError;

            var commandType = HclrType("Commands.CompileDllCommand");
            if (commandType == null) return MissingApi("Commands.CompileDllCommand");

            var method = commandType.GetMethod("CompileDll",
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(BuildTarget), typeof(bool) }, null);
            if (method == null) return MissingApi("CompileDllCommand.CompileDll(BuildTarget, bool)");

            if (EditorApplication.isCompiling)
                return new { error = "Unity is still compiling scripts. Wait for compilation to finish before compiling hot-update DLLs." };

            if (BuildPipeline.isBuildingPlayer)
                return new { error = "A player build is already in progress. Wait for it to finish before compiling hot-update DLLs." };

            var outputDir = ResolveProjectPath(HotUpdateDllsDirFor(target));
            if (string.IsNullOrEmpty(outputDir))
                return MissingApi("SettingsUtil.GetHotUpdateDllsOutputDirByTarget(BuildTarget)");

            if (WorkflowManager.IsRecording)
            {
                var backup = CaptureFileSet("hotUpdateDlls", outputDir, refreshAssetDatabase: false);
                WorkflowManager.SnapshotSetting(FileSetKey,
                    JsonConvert.SerializeObject(backup),
                    $"HybridCLR: Compile hot-update DLLs ({target})");
            }

            var started = DateTime.UtcNow;
            try
            {
                method.Invoke(null, new object[] { target, developmentBuild });
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                return new
                {
                    success = false,
                    buildTarget = target.ToString(),
                    error = inner.Message,
                    exceptionType = inner.GetType().Name,
                    hint = "Hot-update assemblies must compile cleanly for the target platform. Check the Console for the underlying compiler errors."
                };
            }
            finally
            {
                // CompileDllCommand only clears the progress bar on Unity 2022, so clear it unconditionally
                // again here, to avoid leaving the editor stuck on a progress bar after a mid-run failure.
                try { EditorUtility.ClearProgressBar(); } catch { }
            }

            var elapsed = (DateTime.UtcNow - started).TotalSeconds;
            SkillsLogger.Log($"[HybridCLR] compiled hot-update DLLs for {target} in {elapsed:F1}s");

            return new
            {
                success = true,
                buildTarget = target.ToString(),
                developmentBuild,
                outputDir,
                projectRelativeOutputDir = ToProjectRelative(outputDir),
                elapsedSeconds = Math.Round(elapsed, 2),
                files = ListDllArtifacts(outputDir),
                next = "hybridclr:hotupdate_dlls to inspect artifacts, then hybridclr:copy_hotupdate_dlls to stage them for YooAsset."
            };
        }

        public static object GenerateAll()
        {
            if (Gate() is object unavailable) return unavailable;

            var commandType = HclrType("Commands.PrebuildCommand");
            if (commandType == null) return MissingApi("Commands.PrebuildCommand");

            var method = commandType.GetMethod("GenerateAll",
                BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (method == null) return MissingApi("PrebuildCommand.GenerateAll()");

            if (EditorApplication.isCompiling)
                return new { error = "Unity is still compiling scripts. Wait for compilation to finish before running the prebuild pipeline." };

            // GenerateAll's internal aot_dlls stage runs a scripts-only BuildPipeline.BuildPlayer once;
            // it throws if a build is already in progress.
            if (BuildPipeline.isBuildingPlayer)
                return new { error = "A player build is already in progress. GenerateAll runs its own scripts-only player build internally and cannot be nested." };

            var target = EditorUserBuildSettings.activeBuildTarget;
            var outputDir = ResolveProjectPath(HotUpdateDllsDirFor(target));

            if (WorkflowManager.IsRecording)
            {
                WorkflowManager.SnapshotSetting(GeneratedSourcesKey,
                    JsonConvert.SerializeObject(CaptureGeneratedSources()),
                    "HybridCLR: Generate All (Assets-side generated sources)");

                if (!string.IsNullOrEmpty(outputDir))
                {
                    WorkflowManager.SnapshotSetting(FileSetKey,
                        JsonConvert.SerializeObject(CaptureFileSet("hotUpdateDlls", outputDir, refreshAssetDatabase: false)),
                        $"HybridCLR: Generate All (hot-update DLLs, {target})");
                }
            }

            var started = DateTime.UtcNow;
            try
            {
                method.Invoke(null, null);
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                return new
                {
                    success = false,
                    buildTarget = target.ToString(),
                    error = inner.Message,
                    exceptionType = inner.GetType().Name,
                    hint = inner.GetType().Name == "BuildFailedException"
                        ? "GenerateAll refuses to run until libil2cpp is patched — open HybridCLR/Installer... first. Check hybridclr:install_status."
                        : "Run hybridclr:validate_setup to locate the misconfiguration, then retry."
                };
            }
            finally
            {
                try { EditorUtility.ClearProgressBar(); } catch { }
            }

            var elapsed = (DateTime.UtcNow - started).TotalSeconds;
            SkillsLogger.Log($"[HybridCLR] GenerateAll completed for {target} in {elapsed:F1}s");

            return new
            {
                success = true,
                buildTarget = target.ToString(),
                elapsedSeconds = Math.Round(elapsed, 2),
                steps = HasEmptyMethodBridgeStep()
                    ? new[] { "compile_dll", "il2cpp_def", "link_xml", "method_bridge_empty", "aot_dlls", "method_bridge", "aot_generic_reference" }
                    : new[] { "compile_dll", "il2cpp_def", "link_xml", "aot_dlls", "method_bridge", "aot_generic_reference" },
                generatedArtifacts = new
                {
                    linkXml = FileInfoPayload(LinkXmlPath()),
                    aotGenericReferences = FileInfoPayload(AotGenericReferencesPath()),
                    hotUpdateDlls = ListDllArtifacts(outputDir)
                },
                warning = "AOTGenericReferences.cs was rewritten under Assets/ — a domain reload is imminent and the REST server will be briefly unreachable.",
                next = IsApi9
                    ? "Load the AOT DLLs in PatchedAOTAssemblyList (hybridclr:aot_generic_refs) with RuntimeApi.LoadMetadataForAOTAssembly; stage them with hybridclr:copy_hotupdate_dlls(includeAotAssemblies=true). Then rebuild the player."
                    : "Copy PatchedAOTAssemblyList from hybridclr:aot_generic_refs into settings.patchAOTAssemblies, then rebuild the player."
            };
        }

        // Step order matches PrebuildCommand.GenerateAll. "aot_dlls" is the most time-consuming step:
        // it runs a scripts-only BuildPipeline.BuildPlayer against a temp project, temporarily flipping
        // several EditorUserBuildSettings flags along the way and restoring them in a finally block.
        // OnlyLine restricts a step to one API line: 9.x added method_bridge_empty and dropped clean_il2cpp_cache.
        private static readonly Dictionary<string, (string Type, string Method, bool TakesTarget, bool TouchesAssets, string OnlyLine)> GenerateSteps =
            new Dictionary<string, (string Type, string Method, bool TakesTarget, bool TouchesAssets, string OnlyLine)>(StringComparer.OrdinalIgnoreCase)
            {
                ["il2cpp_def"]            = ("Commands.Il2CppDefGeneratorCommand", "GenerateIl2CppDef", false, false, null),
                ["link_xml"]              = ("Commands.LinkGeneratorCommand", "GenerateLinkXml", true, true, null),
                ["method_bridge_empty"]   = ("Commands.MethodBridgeGeneratorCommand", "GenerateEmptyMethodBridgeAndReversePInvokeWrapper", true, false, Line9),
                ["aot_dlls"]              = ("Commands.StripAOTDllCommand", "GenerateStripedAOTDlls", true, false, null),
                ["method_bridge"]         = ("Commands.MethodBridgeGeneratorCommand", "GenerateMethodBridgeAndReversePInvokeWrapper", true, false, null),
                ["aot_generic_reference"] = ("Commands.AOTReferenceGeneratorCommand", "GenerateAOTGenericReference", true, true, null),
                ["clean_il2cpp_cache"]    = ("Commands.MethodBridgeGeneratorCommand", "CleanIl2CppBuildCache", false, false, Line8),
            };

        // 9.0.0 and 9.0.1 predate the empty-bridge step, so the 9.x line alone does not imply it.
        private static bool HasEmptyMethodBridgeStep()
        {
            var spec = GenerateSteps["method_bridge_empty"];
            return IsApi9 && HclrType(spec.Type)?.GetMethod(spec.Method,
                BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(BuildTarget) }, null) != null;
        }

        private static string[] ValidStepNames()
        {
            var line = ApiLine();
            return GenerateSteps
                .Where(kv => kv.Value.OnlyLine == null || kv.Value.OnlyLine == line)
                .Select(kv => kv.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
        }

        public static object GenerateStep(string step, string buildTarget = null)
        {
            if (Gate() is object unavailable) return unavailable;
            if (Validate.Required(step, "step") is object stepErr) return stepErr;

            if (!GenerateSteps.TryGetValue(step.Trim(), out var spec))
                return SkillParamUtil.InvalidValueError(step, "step", ValidStepNames());

            if (spec.OnlyLine != null && spec.OnlyLine != ApiLine())
            {
                var valid = ValidStepNames();
                return new
                {
                    error = $"Invalid value '{step}' for parameter 'step': it exists only on hybridclr_unity {spec.OnlyLine}, and the installed package uses the {ApiLine()} API line. Valid values: {string.Join(", ", valid)}.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "step",
                    validValues = valid,
                    apiLine = ApiLine()
                };
            }

            if (!TryParseBuildTarget(buildTarget, out var target, out var targetError)) return targetError;

            var commandType = HclrType(spec.Type);
            if (commandType == null) return MissingApi(spec.Type);

            var paramTypes = spec.TakesTarget ? new[] { typeof(BuildTarget) } : Type.EmptyTypes;
            var method = commandType.GetMethod(spec.Method, BindingFlags.Public | BindingFlags.Static, null, paramTypes, null);
            if (method == null)
                return MissingApi($"{spec.Type}.{spec.Method}({(spec.TakesTarget ? "BuildTarget" : "")})");

            if (EditorApplication.isCompiling)
                return new { error = "Unity is still compiling scripts. Wait for compilation to finish before running a generation step." };

            if (BuildPipeline.isBuildingPlayer)
                return new { error = "A player build is already in progress. Wait for it to finish before running a generation step." };

            if (spec.TouchesAssets && WorkflowManager.IsRecording)
            {
                WorkflowManager.SnapshotSetting(GeneratedSourcesKey,
                    JsonConvert.SerializeObject(CaptureGeneratedSources()),
                    $"HybridCLR: Generate step '{step}'");
            }

            var started = DateTime.UtcNow;
            try
            {
                method.Invoke(null, spec.TakesTarget ? new object[] { target } : null);
            }
            catch (Exception ex)
            {
                var inner = ex.InnerException ?? ex;
                return new
                {
                    success = false,
                    step,
                    buildTarget = target.ToString(),
                    error = inner.Message,
                    exceptionType = inner.GetType().Name,
                    hint = "Most step failures mean the hot-update DLLs are stale or missing. Run hybridclr:compile_dll, then retry."
                };
            }
            finally
            {
                try { EditorUtility.ClearProgressBar(); } catch { }
            }

            var elapsed = (DateTime.UtcNow - started).TotalSeconds;

            return new
            {
                success = true,
                step,
                buildTarget = spec.TakesTarget ? target.ToString() : null,
                elapsedSeconds = Math.Round(elapsed, 2),
                touchesAssets = spec.TouchesAssets,
                linkXml = FileInfoPayload(LinkXmlPath()),
                aotGenericReferences = FileInfoPayload(AotGenericReferencesPath()),
                warning = spec.TouchesAssets
                    ? "This step called AssetDatabase.Refresh(); a domain reload may follow and the REST server will be briefly unreachable."
                    : null
            };
        }
    }
}

// Producer:Betsy
