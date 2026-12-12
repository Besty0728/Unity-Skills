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
    public static partial class HybridCLRSkills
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
    }
}

// Producer:Betsy
