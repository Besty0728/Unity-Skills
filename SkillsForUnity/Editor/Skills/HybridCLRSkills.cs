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
    /// <summary>
    /// HybridCLR (com.code-philosophy.hybridclr) editor skills: pre-build orchestration for C# hot-updates —
    /// settings read/write, il2cpp_plus install detection, hot-update assembly compilation, generation pipeline execution.
    ///
    /// The package is optional, and this module keeps zero direct references to it: every call reaches
    /// HybridCLR.Editor via reflection, so the UnitySkills editor assembly compiles the same whether or not
    /// HybridCLR is installed. hybridclr_status works in both cases; every other skill in this module returns
    /// <see cref="NoHybridCLR"/> when the package is missing.
    ///
    /// Two API lines are supported, both through the same editor assembly:
    /// 8.x (anchored to hybridclr_unity 8.12.0) keeps its types under HybridCLR.Editor.* and exposes the settings
    /// object as HybridCLRSettings.Instance; 9.x (anchored to 9.0.3) moved them to HybridCLR.* and made the settings a
    /// ScriptableSingleton. Types resolve under either root, the settings object through SettingsUtil.HybridCLRSettings.
    /// </summary>
    public static class HybridCLRSkills
    {
        private const string EditorAssemblyName = "HybridCLR.Editor";
        private const string PackageId = "com.code-philosophy.hybridclr";
        private const string DocsUrl = "https://hybridclr.doc.code-philosophy.com/docs/beginner/quickstart";

        private const string Line8 = "8.x";
        private const string Line9 = "9.x";

        // Same ordering rule as an asmdef versionDefine: [min, max).
        private const string SupportedMinVersion = "8.12.0";
        private const string SupportedMaxVersion = "10.0.0-0";
        private const string SupportedRange = ">=8.12.0, below 10.0 and its prereleases (hybridclr_unity 8.12+ and 9.x)";

        private const string SettingsKey = "hybridclr.settings";
        private const string GeneratedSourcesKey = "hybridclr.generatedSources";
        private const string FileSetKey = "hybridclr.fileSet";

        // Backups written by hybridclr_compile_dlls / hybridclr_copy_hotupdate_dlls don't live in the workflow
        // blob store, so nothing else cleans them up — keep a bounded ring buffer per label instead.
        private const int MaxBackupGenerations = 5;

        // ==================================================================================
        // Reflection layer — lazily resolves HybridCLR.Editor, never statically linked against it.
        // ==================================================================================

        private static Assembly _editorAssembly;

        private static Assembly EditorAssembly()
        {
            if (_editorAssembly != null)
                return _editorAssembly;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                string name;
                try { name = asm.GetName().Name; }
                catch { continue; }

                if (string.Equals(name, EditorAssemblyName, StringComparison.Ordinal))
                {
                    _editorAssembly = asm;
                    break;
                }
            }
            return _editorAssembly;
        }

        private static bool Installed => EditorAssembly() != null;

        // 9.x roots its types at HybridCLR.*, 8.x at HybridCLR.Editor.*; the same relative name never exists under both.
        private static readonly string[] NamespaceRoots = { "HybridCLR.", "HybridCLR.Editor." };

        /// <summary>Resolves a type by its name relative to the namespace root, e.g. "Commands.CompileDllCommand".</summary>
        private static Type HclrType(string relativeName)
        {
            var asm = EditorAssembly();
            if (asm == null) return null;
            foreach (var root in NamespaceRoots)
            {
                try
                {
                    var type = asm.GetType(root + relativeName, false);
                    if (type != null) return type;
                }
                catch { /* try the next root */ }
            }
            return null;
        }

        private static string _apiLine;

        /// <summary>"9.x" when SettingsUtil lives in HybridCLR, "8.x" when it lives in HybridCLR.Editor, null when neither resolves.</summary>
        private static string ApiLine()
        {
            if (_apiLine != null) return _apiLine;
            var asm = EditorAssembly();
            if (asm == null) return null;
            try
            {
                if (asm.GetType("HybridCLR.SettingsUtil", false) != null) _apiLine = Line9;
                else if (asm.GetType("HybridCLR.Editor.SettingsUtil", false) != null) _apiLine = Line8;
            }
            catch { /* leave unresolved */ }
            return _apiLine;
        }

        private static bool IsApi9 => ApiLine() == Line9;

        private static Type SettingsUtilType => HclrType("SettingsUtil");
        private static Type SettingsType => HclrType("Settings.HybridCLRSettings");
        private static Type InstallerControllerType => HclrType("Installer.InstallerController");

        private static string InstalledPackageVersion()
        {
            var version = PackageManagerHelper.GetInstalledVersion(PackageId);
            if (!string.IsNullOrEmpty(version)) return version;
            try { return UnityEditor.PackageManager.PackageInfo.FindForAssembly(EditorAssembly())?.version; }
            catch { return null; }
        }

        /// <summary>Null when the package is loaded at a supported version; otherwise the error every skill but the probe returns.</summary>
        private static object Gate()
        {
            if (!Installed) return NoHybridCLR();

            var version = InstalledPackageVersion();
            // An unreadable version cannot be judged; the reflection layer then reports whatever it fails to resolve.
            if (string.IsNullOrEmpty(version) ||
                PackageManagerHelper.IsVersionInRange(version, SupportedMinVersion, SupportedMaxVersion))
                return null;

            var hint = PackageManagerHelper.IsVersionInRange(version, "0.0.0", SupportedMinVersion)
                ? "The reflection anchors start at 8.12.0. Ask the user before changing the package version."
                : "Releases from 10.0.0 have not been checked against this module. Ask the user before changing the package version.";
            return SkillErrorResponse.UnsupportedPackageVersion(PackageId, version, SupportedRange, hint);
        }

        private static object NoHybridCLR() => new
        {
            error = $"HybridCLR package ({PackageId}) is not installed — the 'HybridCLR.Editor' assembly could not be resolved. " +
                    "Install it via Window > Package Manager > Add package from git URL > " +
                    "https://github.com/focus-creative-games/hybridclr_unity.git, then run the HybridCLR/Installer window once.",
            errorCode = "MISSING_PACKAGE",
            requiredPackage = PackageId,
            docs = DocsUrl,
            hint = "Call hybridclr:status first — it is the only skill in this module that works without the package."
        };

        // Not MISSING_PACKAGE: the package is loaded and in range, so installing again would change nothing.
        private static object MissingApi(string member) => new
        {
            error = $"HybridCLR.Editor is loaded (hybridclr_unity {InstalledPackageVersion() ?? "?"}, API line {ApiLine() ?? "?"}), " +
                    $"but the member '{member}' could not be resolved by reflection.",
            errorCode = SkillErrorCode.SkillError.ToWireString(),
            retryStrategy = SkillErrorResponse.Abort,
            member,
            apiLine = ApiLine(),
            hint = "This module is anchored to hybridclr_unity 8.12.0 (8.x) and 9.0.3 (9.x); a later release inside the supported range may have moved this member. " +
                   "Report the member name, or run the equivalent HybridCLR menu command via unity-cli -executeMethod.",
            docs = DocsUrl
        };

        /// <summary>Reads a public static property on a HybridCLR type; any failure returns null.</summary>
        private static object StaticProp(Type type, string name)
        {
            try
            {
                var p = type?.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                return p?.GetValue(null);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[HybridCLR] static property '{name}' read failed: {ex.Message}");
                return null;
            }
        }

        private static string StaticPropString(Type type, string name) => StaticProp(type, name) as string;

        private static List<string> StaticPropStringList(Type type, string name, out string error)
        {
            error = null;
            try
            {
                var p = type?.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                if (p == null) return null;
                return (p.GetValue(null) as IEnumerable<string>)?.ToList();
            }
            catch (Exception ex)
            {
                // SettingsUtil.HotUpdateAssemblyNamesIncludePreserved throws when preserved names collide;
                // that's a configuration error worth surfacing to the user, not one to swallow.
                error = (ex.InnerException ?? ex).Message;
                return null;
            }
        }

        /// <summary>The settings object; SettingsUtil.HybridCLRSettings exists on both lines (Instance on 8.x, instance on 9.x).</summary>
        private static object SettingsInstance()
        {
            var prop = SettingsUtilType?.GetProperty("HybridCLRSettings", BindingFlags.Public | BindingFlags.Static);
            if (prop == null) return null;
            try
            {
                var instance = prop.GetValue(null);
                // 8.x only: LoadOrCreate falls back with `s_Instance ?? CreateInstance()`, so once a scene change has
                // unloaded the instance and no settings file exists yet, Instance keeps returning the destroyed object:
                // Undo throws and Save() silently writes nothing. Drop the dead reference so Instance builds a live one.
                // The 9.x ScriptableSingleton recreates a destroyed instance on its own.
                if (instance is UnityEngine.Object unityObject && unityObject == null && !IsApi9)
                {
                    SettingsType?.GetField("s_Instance", BindingFlags.NonPublic | BindingFlags.Static)?.SetValue(null, null);
                    instance = prop.GetValue(null);
                }
                return instance is UnityEngine.Object stillDead && stillDead == null ? null : instance;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"[HybridCLR] SettingsUtil.HybridCLRSettings failed: {(ex.InnerException ?? ex).Message}");
                return null;
            }
        }

        private static bool SaveSettings()
        {
            try
            {
                var m = SettingsType?.GetMethod("Save", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (m == null) return false;
                m.Invoke(null, null);
                return true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"[HybridCLR] HybridCLRSettings.Save failed: {ex.Message}");
                return false;
            }
        }

        private static FieldInfo SettingsField(string name) =>
            SettingsType?.GetField(name, BindingFlags.Public | BindingFlags.Instance);

        private static string HotUpdateDllsDirFor(BuildTarget target)
        {
            try
            {
                var m = SettingsUtilType?.GetMethod("GetHotUpdateDllsOutputDirByTarget",
                    BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(BuildTarget) }, null);
                return m?.Invoke(null, new object[] { target }) as string;
            }
            catch { return null; }
        }

        private static string StrippedAotDirFor(BuildTarget target)
        {
            try
            {
                var m = SettingsUtilType?.GetMethod("GetAssembliesPostIl2CppStripDir",
                    BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(BuildTarget) }, null);
                return m?.Invoke(null, new object[] { target }) as string;
            }
            catch { return null; }
        }

        // ==================================================================================
        // Path helpers
        // ==================================================================================

        private static string ProjectRoot()
        {
            var fromSettings = StaticPropString(SettingsUtilType, "ProjectDir");
            if (!string.IsNullOrEmpty(fromSettings))
                return Normalize(fromSettings);

            return Normalize(Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath);
        }

        private static string Normalize(string path) =>
            string.IsNullOrEmpty(path) ? path : path.Replace('\\', '/').TrimEnd('/');

        /// <summary>
        /// 8.x returns its output dirs as project-relative paths (e.g. "HybridCLRData/HotUpdateDlls/Android") and
        /// accepts an absolute one; 9.x returns absolute paths. Both cases are resolved uniformly against the project root.
        /// </summary>
        private static string ResolveProjectPath(string maybeRelative)
        {
            if (string.IsNullOrEmpty(maybeRelative)) return null;
            var p = maybeRelative.Replace('\\', '/');
            try
            {
                return Normalize(Path.IsPathRooted(p) ? Path.GetFullPath(p) : Path.GetFullPath(Path.Combine(ProjectRoot(), p)));
            }
            catch { return p; }
        }

        private static bool IsInsideProject(string absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath)) return false;
            var root = ProjectRoot();
            if (string.IsNullOrEmpty(root)) return false;
            var p = Normalize(absolutePath);
            return p.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                   p.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase);
        }

        private static string ToProjectRelative(string absolutePath)
        {
            if (string.IsNullOrEmpty(absolutePath)) return null;
            var root = ProjectRoot();
            var p = Normalize(absolutePath);
            if (!string.IsNullOrEmpty(root) && p.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                return p.Substring(root.Length + 1);
            return p;
        }

        internal static string BackupRoot() => $"{ProjectRoot()}/Library/UnitySkills/HybridCLRBackups";

        private static bool TryParseBuildTarget(string value, out BuildTarget target, out object error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                target = EditorUserBuildSettings.activeBuildTarget;
                return true;
            }

            if (Enum.TryParse(value, true, out target) && Enum.IsDefined(typeof(BuildTarget), target))
                return true;

            error = new
            {
                error = $"Unknown buildTarget '{value}'.",
                hint = "Omit buildTarget to use EditorUserBuildSettings.activeBuildTarget.",
                available = new[] { "StandaloneWindows64", "StandaloneOSX", "StandaloneLinux64", "Android", "iOS", "WebGL" }
            };
            target = EditorUserBuildSettings.activeBuildTarget;
            return false;
        }

        private static object FileInfoPayload(string absolutePath)
        {
            bool exists = !string.IsNullOrEmpty(absolutePath) && File.Exists(absolutePath);
            long size = 0;
            string modified = null;
            if (exists)
            {
                try
                {
                    var fi = new FileInfo(absolutePath);
                    size = fi.Length;
                    modified = fi.LastWriteTimeUtc.ToString("o");
                }
                catch { /* best-effort metadata */ }
            }
            return new
            {
                path = Normalize(absolutePath),
                projectRelativePath = ToProjectRelative(absolutePath),
                exists,
                sizeBytes = size,
                lastWriteUtc = modified
            };
        }

        // ==================================================================================
        // Workflow snapshot restorers (registered at domain load)
        // ==================================================================================

        // Fields the 9.x settings no longer declare: they read as null there (patchAOTAssemblies included) and are
        // skipped on restore. linkPreserveLevel is the opposite, 9.x only, and omitted from the JSON on 8.x.
        private sealed class SettingsSnapshot
        {
            public bool enable;
            public bool useGlobalIl2cpp;
            public string hybridclrRepoURL;
            public string il2cppPlusRepoURL;
            public string[] hotUpdateAssemblyDefinitions;
            public string[] hotUpdateAssemblies;
            public string[] preserveHotUpdateAssemblies;
            public string hotUpdateDllCompileOutputRootDir;
            public string[] externalHotUpdateAssembliyDirs;
            public string strippedAOTDllOutputRootDir;
            public string[] patchAOTAssemblies;
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public string linkPreserveLevel;
            public string outputLinkFile;
            public string outputAOTGenericReferenceFile;
            public int maxGenericReferenceIteration;
            public int maxMethodBridgeGenericIteration;
        }

        internal sealed class GeneratedSourceEntry
        {
            public string path;
            public bool existed;
            public string text;
        }

        internal sealed class GeneratedSourceSnapshot
        {
            public GeneratedSourceEntry[] files;
        }

        internal sealed class FileSetBackup
        {
            public string label;
            public string targetDir;
            public bool targetDirExisted;
            public string backupDir;
            public string[] files;
            public bool refreshAssetDatabase;
        }

        [InitializeOnLoadMethod]
        private static void RegisterSettingRestorers()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            WorkflowSettingRestorerRegistry.Register(SettingsKey, CaptureSettingsJson, ApplySettingsJson);
            // Generated source files and DLL file sets have no meaningful "read current value" form — sampling
            // for redo would mean re-running the backup — so both are registered with the restore-only overload.
            WorkflowSettingRestorerRegistry.Register(GeneratedSourcesKey, ApplyGeneratedSources);
            WorkflowSettingRestorerRegistry.Register(FileSetKey, ApplyFileSetBackup);
        }

        private static SettingsSnapshot CaptureSettings()
        {
            var s = SettingsInstance();
            if (s == null) return null;

            string[] Arr(string field)
            {
                var f = SettingsField(field);
                return (f?.GetValue(s) as string[]) ?? Array.Empty<string>();
            }

            T Val<T>(string field, T fallback)
            {
                var f = SettingsField(field);
                var v = f?.GetValue(s);
                return v is T typed ? typed : fallback;
            }

            var asmdefField = SettingsField("hotUpdateAssemblyDefinitions");
            var asmdefPaths = (asmdefField?.GetValue(s) as UnityEngine.Object[])
                ?.Where(o => o != null)
                .Select(o => AssetDatabase.GetAssetPath(o))
                .Where(p => !string.IsNullOrEmpty(p))
                .ToArray() ?? Array.Empty<string>();

            return new SettingsSnapshot
            {
                enable = Val("enable", true),
                useGlobalIl2cpp = Val("useGlobalIl2cpp", false),
                hybridclrRepoURL = Val<string>("hybridclrRepoURL", null),
                il2cppPlusRepoURL = Val<string>("il2cppPlusRepoURL", null),
                hotUpdateAssemblyDefinitions = asmdefPaths,
                hotUpdateAssemblies = Arr("hotUpdateAssemblies"),
                preserveHotUpdateAssemblies = Arr("preserveHotUpdateAssemblies"),
                hotUpdateDllCompileOutputRootDir = Val<string>("hotUpdateDllCompileOutputRootDir", null),
                externalHotUpdateAssembliyDirs = Arr("externalHotUpdateAssembliyDirs"),
                strippedAOTDllOutputRootDir = Val<string>("strippedAOTDllOutputRootDir", null),
                patchAOTAssemblies = SettingsField("patchAOTAssemblies") == null ? null : Arr("patchAOTAssemblies"),
                linkPreserveLevel = SettingsField("linkPreserveLevel")?.GetValue(s)?.ToString(),
                outputLinkFile = Val<string>("outputLinkFile", null),
                outputAOTGenericReferenceFile = Val<string>("outputAOTGenericReferenceFile", null),
                maxGenericReferenceIteration = Val("maxGenericReferenceIteration", 10),
                maxMethodBridgeGenericIteration = Val("maxMethodBridgeGenericIteration", 10)
            };
        }

        private static string CaptureSettingsJson()
        {
            var snap = CaptureSettings();
            return snap == null ? null : JsonConvert.SerializeObject(snap);
        }

        private static bool ApplySettingsJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;

            var s = SettingsInstance();
            if (s == null) return false;

            SettingsSnapshot snap;
            try { snap = JsonConvert.DeserializeObject<SettingsSnapshot>(json); }
            catch { return false; }
            if (snap == null) return false;

            SettingsField("enable")?.SetValue(s, snap.enable);
            SettingsField("useGlobalIl2cpp")?.SetValue(s, snap.useGlobalIl2cpp);
            SettingsField("hybridclrRepoURL")?.SetValue(s, snap.hybridclrRepoURL);
            SettingsField("il2cppPlusRepoURL")?.SetValue(s, snap.il2cppPlusRepoURL);
            SettingsField("hotUpdateAssemblies")?.SetValue(s, snap.hotUpdateAssemblies ?? Array.Empty<string>());
            SettingsField("preserveHotUpdateAssemblies")?.SetValue(s, snap.preserveHotUpdateAssemblies ?? Array.Empty<string>());
            SettingsField("hotUpdateDllCompileOutputRootDir")?.SetValue(s, snap.hotUpdateDllCompileOutputRootDir);
            SettingsField("externalHotUpdateAssembliyDirs")?.SetValue(s, snap.externalHotUpdateAssembliyDirs ?? Array.Empty<string>());
            SettingsField("strippedAOTDllOutputRootDir")?.SetValue(s, snap.strippedAOTDllOutputRootDir);
            SettingsField("patchAOTAssemblies")?.SetValue(s, snap.patchAOTAssemblies ?? Array.Empty<string>());
            var levelField = SettingsField("linkPreserveLevel");
            if (levelField != null && snap.linkPreserveLevel != null && Enum.IsDefined(levelField.FieldType, snap.linkPreserveLevel))
                levelField.SetValue(s, Enum.Parse(levelField.FieldType, snap.linkPreserveLevel));
            SettingsField("outputLinkFile")?.SetValue(s, snap.outputLinkFile);
            SettingsField("outputAOTGenericReferenceFile")?.SetValue(s, snap.outputAOTGenericReferenceFile);
            SettingsField("maxGenericReferenceIteration")?.SetValue(s, snap.maxGenericReferenceIteration);
            SettingsField("maxMethodBridgeGenericIteration")?.SetValue(s, snap.maxMethodBridgeGenericIteration);

            // An unresolved asmdef used to be logged to the console and the restore still reported success,
            // so workflow_undo left hotUpdateAssemblyDefinitions short an entry without saying so.
            bool asmdefsComplete = AssignAsmdefs(s, snap.hotUpdateAssemblyDefinitions, out var missing);
            if (!asmdefsComplete)
                SkillsLogger.LogWarning($"[HybridCLR] settings restore could not resolve asmdef assets: {string.Join(", ", missing)}");

            return SaveSettings() && asmdefsComplete;
        }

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
