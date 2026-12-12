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
        private static bool AssignAsmdefs(object settings, string[] assetPaths, out List<string> unresolved)
        {
            unresolved = new List<string>();
            var field = SettingsField("hotUpdateAssemblyDefinitions");
            if (field == null) return false;

            var resolved = new List<AssemblyDefinitionAsset>();
            foreach (var p in assetPaths ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                var asset = AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>(p);
                if (asset == null) unresolved.Add(p);
                else resolved.Add(asset);
            }

            field.SetValue(settings, resolved.ToArray());
            return unresolved.Count == 0;
        }

        private static GeneratedSourceSnapshot CaptureGeneratedSources()
        {
            var entries = new List<GeneratedSourceEntry>();
            foreach (var abs in GeneratedSourceFiles())
            {
                bool exists = File.Exists(abs);
                string text = null;
                if (exists)
                {
                    try { text = File.ReadAllText(abs); }
                    catch (Exception ex)
                    {
                        SkillsLogger.LogWarning($"[HybridCLR] could not read '{abs}' for snapshot: {ex.Message}");
                        exists = false;
                    }
                }
                entries.Add(new GeneratedSourceEntry { path = Normalize(abs), existed = exists, text = text });
            }
            return new GeneratedSourceSnapshot { files = entries.ToArray() };
        }

        /// <summary>
        /// The two Assets-side artifacts HybridCLR regenerates: link.xml and AOTGenericReferences.cs.
        /// Every other pipeline output lands under the HybridCLR data dir (HybridCLRData/ on 8.x, Library/HybridCLR on 9.x),
        /// which is a rebuildable intermediate product, so it's deliberately excluded from the snapshot.
        /// </summary>
        private static List<string> GeneratedSourceFiles()
        {
            var result = new List<string>();
            foreach (var p in new[] { LinkXmlPath(), AotGenericReferencesPath() })
            {
                if (!string.IsNullOrEmpty(p)) result.Add(p);
            }
            return result;
        }

        /// <summary>Resolves a settings field that stores an Assets-relative path; returns null if unset.</summary>
        private static string AssetsRelativeSetting(string fieldName)
        {
            var s = SettingsInstance();
            if (s == null) return null;
            var rel = SettingsField(fieldName)?.GetValue(s) as string;
            return string.IsNullOrWhiteSpace(rel) ? null : Normalize($"{Application.dataPath}/{rel}");
        }

        private static string LinkXmlPath() => AssetsRelativeSetting("outputLinkFile");

        private static string AotGenericReferencesPath() => AssetsRelativeSetting("outputAOTGenericReferenceFile");

        internal static bool ApplyGeneratedSources(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;

            GeneratedSourceSnapshot snap;
            try { snap = JsonConvert.DeserializeObject<GeneratedSourceSnapshot>(json); }
            catch { return false; }
            if (snap?.files == null) return false;

            bool allRestored = true;
            foreach (var entry in snap.files)
            {
                if (entry == null || string.IsNullOrEmpty(entry.path)) continue;
                if (!IsInsideProject(entry.path)) continue;

                try
                {
                    if (entry.existed)
                    {
                        var dir = Path.GetDirectoryName(entry.path);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        File.WriteAllText(entry.path, entry.text ?? string.Empty);
                    }
                    else if (File.Exists(entry.path))
                    {
                        File.Delete(entry.path);
                        var meta = entry.path + ".meta";
                        if (File.Exists(meta)) File.Delete(meta);
                    }
                }
                catch (Exception ex)
                {
                    allRestored = false;
                    SkillsLogger.LogWarning($"[HybridCLR] generated-source restore failed for '{entry.path}': {ex.Message}");
                }
            }

            AssetDatabase.Refresh();
            return allRestored;
        }

        internal static FileSetBackup CaptureFileSet(string label, string targetDir, bool refreshAssetDatabase)
        {
            var snap = new FileSetBackup
            {
                label = label,
                targetDir = Normalize(targetDir),
                targetDirExisted = !string.IsNullOrEmpty(targetDir) && Directory.Exists(targetDir),
                refreshAssetDatabase = refreshAssetDatabase,
                files = Array.Empty<string>(),
                backupDir = null
            };

            if (!snap.targetDirExisted) return snap;

            string[] files;
            try { files = Directory.GetFiles(targetDir, "*", SearchOption.TopDirectoryOnly); }
            catch { return snap; }
            if (files.Length == 0) return snap;

            var backupDir = $"{BackupRoot()}/{label}/{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}";
            // Every pre-existing file is tracked even when its copy fails: ApplyFileSetBackup deletes untracked files
            // as "added by the operation", and now reports a missing backup copy as a failed restore instead.
            snap.files = files.Select(Path.GetFileName).ToArray();
            try
            {
                Directory.CreateDirectory(backupDir);
                foreach (var f in files)
                {
                    var n = Path.GetFileName(f);
                    try { File.Copy(f, Path.Combine(backupDir, n), true); }
                    catch (Exception ex)
                    {
                        SkillsLogger.LogWarning($"[HybridCLR] backup skipped '{n}': {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"[HybridCLR] backup directory '{backupDir}' unavailable: {ex.Message}");
                return snap;
            }

            snap.backupDir = Normalize(backupDir);
            PruneBackups(label);
            return snap;
        }

        private static void PruneBackups(string label)
        {
            try
            {
                var root = $"{BackupRoot()}/{label}";
                if (!Directory.Exists(root)) return;

                var generations = Directory.GetDirectories(root)
                    .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal)
                    .Skip(MaxBackupGenerations)
                    .ToList();

                foreach (var d in generations)
                {
                    try { Directory.Delete(d, true); }
                    catch { /* a locked backup simply survives one extra round */ }
                }
            }
            catch { /* pruning is never load-bearing */ }
        }

        internal static bool ApplyFileSetBackup(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;

            FileSetBackup snap;
            try { snap = JsonConvert.DeserializeObject<FileSetBackup>(json); }
            catch { return false; }
            if (snap == null || string.IsNullOrEmpty(snap.targetDir)) return false;
            if (!IsInsideProject(snap.targetDir)) return false;

            var tracked = new HashSet<string>(snap.files ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
            bool allRestored = true;
            // A backup that was never written (CaptureFileSet's CreateDirectory failed) would leave the
            // overwritten DLLs gone while the restore still reported success.
            if (tracked.Count > 0 && (string.IsNullOrEmpty(snap.backupDir) || !Directory.Exists(snap.backupDir)))
            {
                SkillsLogger.LogWarning($"[HybridCLR] no backup under '{snap.backupDir}' for '{snap.targetDir}'; {tracked.Count} file(s) cannot be restored.");
                allRestored = false;
            }

            // First delete any files this operation added outside the tracked set.
            if (Directory.Exists(snap.targetDir))
            {
                foreach (var f in Directory.GetFiles(snap.targetDir, "*", SearchOption.TopDirectoryOnly))
                {
                    var n = Path.GetFileName(f);
                    if (tracked.Contains(n)) continue;
                    try
                    {
                        File.Delete(f);
                        var meta = f + ".meta";
                        if (File.Exists(meta)) File.Delete(meta);
                    }
                    catch (Exception ex)
                    {
                        allRestored = false;
                        SkillsLogger.LogWarning($"[HybridCLR] could not remove '{n}' during restore: {ex.Message}");
                    }
                }
            }

            // Then put back the files that existed before the operation.
            if (tracked.Count > 0 && !string.IsNullOrEmpty(snap.backupDir) && Directory.Exists(snap.backupDir))
            {
                try { Directory.CreateDirectory(snap.targetDir); } catch { }
                foreach (var n in tracked)
                {
                    var src = Path.Combine(snap.backupDir, n);
                    if (!File.Exists(src))
                    {
                        allRestored = false;
                        SkillsLogger.LogWarning($"[HybridCLR] no backup copy of '{n}'; it cannot be restored.");
                        continue;
                    }
                    try { File.Copy(src, Path.Combine(snap.targetDir, n), true); }
                    catch (Exception ex)
                    {
                        allRestored = false;
                        SkillsLogger.LogWarning($"[HybridCLR] could not restore '{n}': {ex.Message}");
                    }
                }
            }

            if (!snap.targetDirExisted && Directory.Exists(snap.targetDir))
            {
                try
                {
                    if (Directory.GetFileSystemEntries(snap.targetDir).Length == 0)
                    {
                        Directory.Delete(snap.targetDir);
                        var meta = snap.targetDir + ".meta";
                        if (File.Exists(meta)) File.Delete(meta);
                    }
                }
                catch { /* leaving an empty directory behind is harmless */ }
            }

            if (snap.refreshAssetDatabase) AssetDatabase.Refresh();
            return allRestored;
        }

        // ==================================================================================
        // A. Environment (3 skills) — hybridclr_status also works without the package
        // ==================================================================================

        [UnitySkill("hybridclr", "Inspect HybridCLR configuration, run code generation, and compile or copy hot-update DLLs.",
            Category = SkillCategory.HybridCLR, Operation = SkillOperation.Query | SkillOperation.Modify | SkillOperation.Analyze | SkillOperation.Execute | SkillOperation.Create,
            Tags = new[] { "hybridclr", "aot", "hotupdate", "dlls" })]
        [SkillAction("status", "Report HybridCLR installation status, package version and API line (8.x / 9.x), whether HybridCLR is enabled, the configured hot-update assembly list, the AOT-patch assembly list (patchAOTAssemblies on 8.x, the generated PatchedAOTAssemblyList on 9.x), and which generated artifacts already exist. Runs with or without the package installed — call this first.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "installed", "packageVersion", "apiLine", "enable", "hotUpdateAssemblies", "patchAOTAssemblies", "patchedAOTAssemblyList", "il2cppInstalled", "installerError", "generatedArtifacts" })]
        [SkillAction("install_status", "Report the local il2cpp_plus installation state via InstallerController — whether libil2cpp has been patched, the installed libil2cpp version vs the package version, the expected hybridclr / il2cpp_plus branches (tags on 9.x), the Unity versions the installed release supports, and whether the running editor is one of them.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "hasInstalled", "packageVersion", "apiLine", "installedLibil2cppVersion", "versionMatched", "compatibility", "unityVersionSupported", "supportedUnityVersions", "installerError", "localIl2CppDir" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("paths", "Resolve every HybridCLR input/output path for a build target — the HybridCLR data root (HybridCLRData on 8.x, Library/HybridCLR on 9.x), local il2cpp dir, hot-update DLL output dir, stripped AOT assemblies dir, link.xml and AOTGenericReferences.cs. Use this to wire HybridCLR outputs into a YooAsset collector directory.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "buildTarget" },
            Outputs = new[] { "projectDir", "hotUpdateDllsDir", "strippedAotDir", "linkXml", "aotGenericReferences" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("settings_get", "Read HybridCLRSettings (ProjectSettings/HybridCLRSettings.asset) — every configuration field plus the resolved hot-update assembly name/file lists that SettingsUtil derives from asmdef assets and raw names. Fields this hybridclr_unity release no longer declares (patchAOTAssemblies and the two output-root dirs on 9.x) read as null and are listed in unsupportedFields.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "settings", "resolved", "settingsAssetPath", "unsupportedFields" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("settings_set", "Write HybridCLRSettings fields (enable, hot-update assembly names/asmdefs, preserved + AOT-patch assemblies, output dirs, iteration limits, repo URLs) and persist to ProjectSettings/HybridCLRSettings.asset. Only the parameters you pass are changed; the full prior settings object is snapshotted for workflow undo. Array parameters replace the whole list: call hybridclr:settings_get first and pass the full array. On hybridclr_unity 9.x patchAOTAssemblies, hotUpdateDllCompileOutputRootDir and strippedAOTDllOutputRootDir no longer exist: passing one is rejected (SEMANTIC_INVALID) and nothing is written.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true,
            RiskLevel = "medium",
            Params = new[] { "enable", "useGlobalIl2cpp", "hotUpdateAssemblies", "hotUpdateAssemblyDefinitions", "preserveHotUpdateAssemblies", "patchAOTAssemblies", "externalHotUpdateAssemblyDirs", "hotUpdateDllCompileOutputRootDir", "strippedAOTDllOutputRootDir", "outputLinkFile", "outputAOTGenericReferenceFile", "maxGenericReferenceIteration", "maxMethodBridgeGenericIteration", "hybridclrRepoURL", "il2cppPlusRepoURL" },
            Outputs = new[] { "changed", "settings", "unresolvedAssemblyDefinitions", "unsupportedFields" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("validate_setup", "Pre-flight check of the whole HybridCLR setup for a build target — package present, enable flag, IL2CPP backend, libil2cpp patched and version-matched for a supported Unity version, hot-update assemblies configured and resolvable, generated artifacts present and newer than the last compile. Returns categorised errors and warnings with fixes.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "buildTarget" }, Outputs = new[] { "ok", "errors", "warnings", "checks" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("compile_dll", "Compile the hot-update assemblies for a build target via CompileDllCommand.CompileDll(target, developmentBuild). Writes DLL/PDB into the per-target hot-update directory (hybridclr_get_paths: HybridCLRData/HotUpdateDlls on 8.x, Library/HybridCLR/HotUpdateDlls on 9.x). BLOCKS the Editor main thread for the duration of a full player-script compile (tens of seconds to minutes on large projects); prior output is backed up for workflow undo. Returns no jobId; a client timeout does not cancel the compile.",
            Operation = SkillOperation.Execute, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true,
            SupportsDryRun = false, LongRunning = true, RiskLevel = "high",
            Params = new[] { "buildTarget", "developmentBuild" },
            Outputs = new[] { "success", "buildTarget", "outputDir", "files", "elapsedSeconds" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("generate_all", "Run the full HybridCLR prebuild pipeline via PrebuildCommand.GenerateAll() — compile hot-update DLLs, Il2CppDef, link.xml, (9.x: an empty method bridge,) stripped AOT DLLs, method bridges, and AOTGenericReferences.cs, in that order, for the active build target. BLOCKS the Editor main thread for several minutes and rewrites generated C# under Assets/, which triggers a domain reload. Returns no jobId; a client timeout does not cancel it.",
            Operation = SkillOperation.Execute, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true,
            MayTriggerReload = true, SupportsDryRun = false, LongRunning = true, RiskLevel = "high",
            Outputs = new[] { "success", "buildTarget", "elapsedSeconds", "generatedArtifacts" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("generate_step", "Run a single step of the HybridCLR prebuild pipeline instead of the whole thing: il2cpp_def, link_xml, aot_dlls, method_bridge, aot_generic_reference, plus clean_il2cpp_cache (8.x only) or method_bridge_empty (9.x only; generates the empty bridge GenerateAll runs before aot_dlls). Steps that write C#/XML under Assets/ trigger an AssetDatabase refresh and may cause a domain reload. Assumes hot-update DLLs are already compiled — run hybridclr:compile_dll first. Blocks the Editor main thread and returns no jobId; a client timeout does not cancel the step.",
            Operation = SkillOperation.Execute, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true,
            MayTriggerReload = true, SupportsDryRun = false, LongRunning = true, RiskLevel = "high",
            Params = new[] { "step", "buildTarget" }, RequiredParams = new[] { "step" },
            Outputs = new[] { "success", "step", "buildTarget", "elapsedSeconds" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("hotupdate_dlls", "List the compiled hot-update DLL artifacts for a build target with size and UTC timestamp, and reconcile them against the configured hot-update assembly list so missing or stale outputs are obvious. Use before staging DLLs into a YooAsset collector directory.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "buildTarget" },
            Outputs = new[] { "outputDir", "files", "expectedAssemblies", "missing", "unexpected" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("copy_hotupdate_dlls", "Stage compiled hot-update DLLs (and optionally the stripped AOT DLLs) into a directory under Assets/, renaming them to an importable extension (default .bytes) so a YooAsset collector can pack them. includeAotAssemblies stages the stripped AOT DLLs named by patchAOTAssemblies (8.x) or by the generated PatchedAOTAssemblyList (9.x; run hybridclr:generate_all first). Existing files in the destination are backed up for workflow undo.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true,
            RiskLevel = "medium",
            Params = new[] { "destination", "buildTarget", "extension", "assemblies", "includeAotAssemblies", "clearDestination" },
            RequiredParams = new[] { "destination" },
            Outputs = new[] { "destination", "copied", "skipped", "aotAssemblies" },
            RequiresPackages = new[] { PackageId })]
        [SkillAction("aot_generic_refs", "Read the generated AOTGenericReferences.cs — whether it exists, when it was written, and the PatchedAOTAssemblyList it declares, compared against the patchAOTAssemblies currently configured in HybridCLRSettings (8.x only: 9.x has no such setting, so the comparison fields are null and the list itself is the source of truth). Optionally return the raw file content.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "includeContent" },
            Outputs = new[] { "exists", "patchedAOTAssemblyList", "configuredPatchAOTAssemblies", "inSync", "genericTypeCount" },
            RequiresPackages = new[] { PackageId })]
        public static object ManageHybridClr(string action,
            string buildTarget = null, bool? enable = null, bool? useGlobalIl2cpp = null,
            string[] hotUpdateAssemblies = null, string[] hotUpdateAssemblyDefinitions = null,
            string[] preserveHotUpdateAssemblies = null, string[] patchAOTAssemblies = null,
            string[] externalHotUpdateAssemblyDirs = null, string hotUpdateDllCompileOutputRootDir = null,
            string strippedAOTDllOutputRootDir = null, string outputLinkFile = null,
            string outputAOTGenericReferenceFile = null, int? maxGenericReferenceIteration = null,
            int? maxMethodBridgeGenericIteration = null, string hybridclrRepoURL = null,
            string il2cppPlusRepoURL = null, bool developmentBuild = false, string step = null,
            string destination = null, string extension = ".bytes", string[] assemblies = null,
            bool includeAotAssemblies = false, bool clearDestination = false, bool includeContent = false)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "status":
                    return Status();
                case "install_status":
                    return InstallStatus();
                case "paths":
                    return GetPaths(buildTarget);
                case "settings_get":
                    return SettingsGet();
                case "settings_set":
                    return SettingsSet(
                        enable, useGlobalIl2cpp, hotUpdateAssemblies, hotUpdateAssemblyDefinitions,
                        preserveHotUpdateAssemblies, patchAOTAssemblies, externalHotUpdateAssemblyDirs,
                        hotUpdateDllCompileOutputRootDir, strippedAOTDllOutputRootDir, outputLinkFile,
                        outputAOTGenericReferenceFile, maxGenericReferenceIteration, maxMethodBridgeGenericIteration,
                        hybridclrRepoURL, il2cppPlusRepoURL);
                case "validate_setup":
                    return ValidateSetup(buildTarget);
                case "compile_dll":
                    return CompileDlls(buildTarget, developmentBuild);
                case "generate_all":
                    return GenerateAll();
                case "generate_step":
                    return GenerateStep(step, buildTarget);
                case "hotupdate_dlls":
                    return GetHotUpdateDlls(buildTarget);
                case "copy_hotupdate_dlls":
                    return CopyHotUpdateDlls(
                        destination, buildTarget, extension, assemblies, includeAotAssemblies, clearDestination);
                case "aot_generic_refs":
                    return AotGenericRefs(includeContent);
                default:
                    return new { error = $"Unknown hybridclr action: {action}." };
            }
        }

        public static object Status()
        {
            if (!Installed)
            {
                return new
                {
                    installed = false,
                    reason = "Assembly 'HybridCLR.Editor' is not loaded in the current AppDomain.",
                    requiredPackage = PackageId,
                    hint = "Install via Package Manager git URL: https://github.com/focus-creative-games/hybridclr_unity.git, then open HybridCLR/Installer... and click Install.",
                    docs = DocsUrl
                };
            }

            if (Gate() is object unsupported) return unsupported;

            var settings = SettingsInstance();
            var target = EditorUserBuildSettings.activeBuildTarget;
            bool api9 = IsApi9;

            var hotUpdateNames = StaticPropStringList(SettingsUtilType, "HotUpdateAssemblyNamesExcludePreserved", out var hotUpdateError);
            // SettingsUtil.AOTAssemblyNames and the patchAOTAssemblies setting are gone on 9.x.
            var aotNames = api9 ? null : StaticPropStringList(SettingsUtilType, "AOTAssemblyNames", out _);

            var installer = new InstallerHandle();
            bool il2cppInstalled = installer.HasInstalledHybridCLR();
            string installedLibil2cppVersion = installer.StringMember("InstalledLibil2cppVersion");
            var packageVersion = InstalledPackageVersion() ?? installer.StringMember("PackageVersion");

            var linkXml = LinkXmlPath();
            var aotRefs = AotGenericReferencesPath();
            var dllDir = ResolveProjectPath(HotUpdateDllsDirFor(target));

            return new
            {
                installed = true,
                packageId = PackageId,
                packageVersion,
                apiLine = ApiLine(),
                editorAssembly = EditorAssembly()?.GetName().Version?.ToString(),
                enable = settings == null ? (bool?)null : StaticProp(SettingsUtilType, "Enable") as bool?,
                scriptingBackend = ActiveScriptingBackend(),
                activeBuildTarget = target.ToString(),
                il2cppInstalled,
                installedLibil2cppVersion,
                installerError = installer.Error,
                hotUpdateAssemblies = hotUpdateNames?.ToArray() ?? Array.Empty<string>(),
                hotUpdateAssemblyResolveError = hotUpdateError,
                patchAOTAssemblies = api9 ? null : aotNames?.ToArray() ?? Array.Empty<string>(),
                patchedAOTAssemblyList = ReadGeneratedPatchedAotList(out _),
                generatedArtifacts = new
                {
                    linkXml = FileInfoPayload(linkXml),
                    aotGenericReferences = FileInfoPayload(aotRefs),
                    hotUpdateDllDir = new
                    {
                        path = dllDir,
                        projectRelativePath = ToProjectRelative(dllDir),
                        exists = !string.IsNullOrEmpty(dllDir) && Directory.Exists(dllDir)
                    }
                },
                docs = DocsUrl
            };
        }

        public static object InstallStatus()
        {
            if (Gate() is object unavailable) return unavailable;
            if (InstallerControllerType == null) return MissingApi("Installer.InstallerController");

            var installer = new InstallerHandle();
            // A NotSupportedException from the constructor means this release has no entry for the running Unity version;
            // that is an answer about the editor, so it is reported below instead of being treated as a broken installer.
            if (installer.Error != null && !installer.UnsupportedUnity)
            {
                return new
                {
                    error = $"InstallerController could not be constructed: {installer.Error}",
                    hint = "This usually means the package's Data~/hybridclr_version.json or package.json could not be read. Open HybridCLR/Installer... to inspect.",
                    docs = DocsUrl
                };
            }

            var packageVersion = installer.StringMember("PackageVersion") ?? InstalledPackageVersion();
            var installedVersion = installer.StringMember("InstalledLibil2cppVersion");
            bool hasInstalled = installer.HasInstalledHybridCLR();
            var localIl2CppDir = StaticPropString(SettingsUtilType, "LocalIl2CppDir");
            var expectedHybridclr = installer.StringMember("HybridclrLocalVersion");
            bool unityVersionSupported = installer.Error == null && !string.IsNullOrEmpty(expectedHybridclr);

            return new
            {
                hasInstalled,
                packageVersion,
                apiLine = ApiLine(),
                installedLibil2cppVersion = installedVersion,
                versionMatched = hasInstalled && !string.IsNullOrEmpty(packageVersion) &&
                                 string.Equals(packageVersion, installedVersion?.Trim(), StringComparison.Ordinal),
                unityMajorVersion = installer.Member("MajorVersion") ?? UnityMajorVersion(),
                unityVersion = Application.unityVersion,
                // 9.x dropped GetCompatibleType(); whether the installer accepted this editor is the same answer.
                compatibility = installer.Invoke("GetCompatibleType")?.ToString() ?? (unityVersionSupported ? "Compatible" : "Incompatible"),
                unityVersionSupported,
                supportedUnityVersions = SupportedUnityVersions(),
                minCompatibleUnityVersion = installer.Invoke("GetCurrentUnityVersionMinCompatibleVersionStr") as string,
                expectedHybridclrBranch = expectedHybridclr,
                expectedIl2cppPlusBranch = installer.StringMember("Il2cppPlusLocalVersion"),
                installerError = installer.Error,
                localIl2CppDir = Normalize(localIl2CppDir),
                localVersionFile = Normalize(installer.StringMember("LocalVersionFile")),
                note = installer.UnsupportedUnity
                    ? $"Unity {Application.unityVersion} is not supported by this hybridclr_unity release; pick an editor from supportedUnityVersions or a release that lists this one. The installer cannot run here."
                    : hasInstalled
                        ? "Installation present. A versionMatched=false result means the package was upgraded after installing — re-run HybridCLR/Installer."
                        : "libil2cpp has not been patched yet. Installation clones two git repos and copies the editor's il2cpp tree; it is intentionally NOT exposed as a skill (long-running network + filesystem operation). Run it from HybridCLR/Installer... in the Editor.",
                docs = "https://hybridclr.doc.code-philosophy.com/docs/beginner/install"
            };
        }

        private static int? UnityMajorVersion() =>
            int.TryParse(Application.unityVersion.Split('.')[0], out var major) ? major : (int?)null;

        /// <summary>The "unity_version" entries of the package's Data~/hybridclr_version.json; null when the file cannot be read.</summary>
        private static string[] SupportedUnityVersions()
        {
            try
            {
                var packagePath = UnityEditor.PackageManager.PackageInfo.FindForAssembly(EditorAssembly())?.resolvedPath;
                if (string.IsNullOrEmpty(packagePath)) return null;
                var manifest = Path.Combine(packagePath, "Data~", "hybridclr_version.json");
                if (!File.Exists(manifest)) return null;
                return (JObject.Parse(File.ReadAllText(manifest))["versions"] as JArray)
                    ?.Select(v => v["unity_version"]?.ToString())
                    .Where(v => !string.IsNullOrEmpty(v))
                    .ToArray();
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[HybridCLR] hybridclr_version.json read failed: {ex.Message}");
                return null;
            }
        }

        public static object GetPaths(string buildTarget = null)
        {
            if (Gate() is object unavailable) return unavailable;
            if (SettingsUtilType == null) return MissingApi("SettingsUtil");
            if (!TryParseBuildTarget(buildTarget, out var target, out var targetError)) return targetError;

            var dllDir = ResolveProjectPath(HotUpdateDllsDirFor(target));
            var aotDir = ResolveProjectPath(StrippedAotDirFor(target));

            return new
            {
                buildTarget = target.ToString(),
                projectDir = ProjectRoot(),
                hybridCLRDataDir = Normalize(StaticPropString(SettingsUtilType, "HybridCLRDataDir")),
                localUnityDataDir = Normalize(StaticPropString(SettingsUtilType, "LocalUnityDataDir")),
                localIl2CppDir = Normalize(StaticPropString(SettingsUtilType, "LocalIl2CppDir")),
                generatedCppDir = Normalize(StaticPropString(SettingsUtilType, "GeneratedCppDir")),
                // 9.x dropped the setting and the member: the output root is fixed under the data dir.
                hotUpdateDllsRootOutputDir = ResolveProjectPath(StaticPropString(SettingsUtilType, "HotUpdateDllsRootOutputDir")),
                hotUpdateDllsDir = new
                {
                    path = dllDir,
                    projectRelativePath = ToProjectRelative(dllDir),
                    exists = !string.IsNullOrEmpty(dllDir) && Directory.Exists(dllDir)
                },
                strippedAotDir = new
                {
                    path = aotDir,
                    projectRelativePath = ToProjectRelative(aotDir),
                    exists = !string.IsNullOrEmpty(aotDir) && Directory.Exists(aotDir)
                },
                linkXml = FileInfoPayload(LinkXmlPath()),
                aotGenericReferences = FileInfoPayload(AotGenericReferencesPath()),
                note = IsApi9
                    ? "hybridclr_unity 9.x fixes both output roots under hybridCLRDataDir, so hotUpdateDllsRootOutputDir is null; use hotUpdateDllsDir and strippedAotDir."
                    : "hotUpdateDllsRootOutputDir and strippedAOTDllOutputRootDir are stored project-relative in HybridCLRSettings; the absolute forms above are resolved against projectDir."
            };
        }
    }
}

// Producer:Betsy
