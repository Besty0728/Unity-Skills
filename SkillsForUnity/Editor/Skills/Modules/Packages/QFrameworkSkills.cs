using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// QFramework (https://github.com/liangxiegame/QFramework) editor skills: architecture-layer code generation,
    /// the UIKit/ResKit toolchain, LocaleKit localization, and runtime architecture scanning.
    ///
    /// QFramework can be installed two ways: the Toolkits unitypackage (asmdef: QFramework / QFramework.CoreKit /
    /// UIKit / UIKit.Editor / ResKit / ResKit.Editor / AudioKit), or the single-file QFramework.cs (dropped directly
    /// into Assembly-CSharp, no asmdef, containing only the core architecture interfaces, no Toolkits). This module keeps zero compile-time
    /// dependency on either: every call is resolved via reflection by fully-qualified type name (<see cref="SkillsCommon.FindTypeByName"/>
    /// searches all loaded assemblies and doesn't assume a fixed assembly name), so regardless of whether the project has QFramework installed,
    /// or which form is installed, the UnitySkills editor assembly compiles the same either way. <c>qframework_get_status</c>
    /// is available under all circumstances; every other skill returns a structured MISSING_PACKAGE error when its corresponding capability is missing.
    ///
    /// The APIs used via reflection are based on the QFramework v1.0.257 (liangxiegame/QFramework, 2026-08 snapshot) source code.
    /// </summary>
    public static partial class QFrameworkSkills
    {
        private const string RequiredPackageDisplay = "QFramework (https://github.com/liangxiegame/QFramework)";
        private const string DocsUrl = "https://qframework.cn";
        private const string CoreArchitectureTypeName = "QFramework.IArchitecture";

        // ArchitectureCodeGenerator's validation/overwrite-rejection messages are hardcoded in Chinese (e.g. "请输入名字" / "文件已存在，
        // QFramework 不会覆盖已有代码：…" and the like), and passing those straight through to a caller working in an English context can easily catch them off guard,
        // so every failure branch attaches a fixed English hint explaining the nature of the message and where to look to fix it.
        private const string UpstreamPreviewValidationHint =
            "Upstream QFramework validation message (may be in Chinese) — check codeType/inputName/namespaceName/outputRoot against ArchitectureCodeGenerator's naming rules (valid C# identifier, not a C# keyword, outputRoot must live under Assets/).";
        private const string UpstreamGenerateOverwriteHint =
            "Upstream QFramework validation message (may be in Chinese); the file-exists error means QFramework refuses to overwrite existing code.";

        private const string UIKitSettingsKey = "qframework.uikitSettings";

        // ==================================================================================
        // Reflection layer -- everything is lazily resolved by fully-qualified name, never statically linked against QFramework.
        // SkillsCommon.FindTypeByName has its own built-in cache (including a miss cache), so this module doesn't need to build a redundant cache.
        // ==================================================================================

        private static Type QType(string fullName) => SkillsCommon.FindTypeByName(fullName);

        private static object StaticGet(Type type, string name)
        {
            if (type == null) return null;
            try
            {
                var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                if (prop != null) return prop.GetValue(null);
                var field = type.GetField(name, BindingFlags.Public | BindingFlags.Static);
                return field?.GetValue(null);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[QFramework] static member '{name}' on {type.FullName} failed: {ex.Message}");
                return null;
            }
        }

        private static bool StaticSet(Type type, string name, object value)
        {
            if (type == null) return false;
            try
            {
                var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                if (prop != null && prop.CanWrite) { prop.SetValue(null, value); return true; }
                var field = type.GetField(name, BindingFlags.Public | BindingFlags.Static);
                if (field != null) { field.SetValue(null, value); return true; }
                return false;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"[QFramework] static set '{name}' on {type.FullName} failed: {ex.Message}");
                return false;
            }
        }

        private static object InstanceGet(object instance, string name)
        {
            if (instance == null) return null;
            try
            {
                var type = instance.GetType();
                var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (prop != null) return prop.GetValue(instance);
                var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
                return field?.GetValue(instance);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[QFramework] instance member '{name}' failed: {ex.Message}");
                return null;
            }
        }

        private static bool InstanceCanSet(object instance, string name)
        {
            var type = instance?.GetType();
            if (type == null) return false;
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return (prop != null && prop.CanWrite) || type.GetField(name, BindingFlags.Public | BindingFlags.Instance) != null;
        }

        private static bool InstanceSet(object instance, string name, object value)
        {
            if (instance == null) return false;
            try
            {
                var type = instance.GetType();
                var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (prop != null && prop.CanWrite) { prop.SetValue(instance, value); return true; }
                var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (field != null) { field.SetValue(instance, value); return true; }
                return false;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"[QFramework] instance set '{name}' failed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Unified error response for a missing package/capability. <paramref name="missingApi"/> is used to pinpoint
        /// exactly which anchor API (type or member) failed to resolve -- more useful than a generic "not installed" when the core is installed but the corresponding Toolkits aren't.
        /// </summary>
        private static object NoQFramework(string missingApi = null) => new
        {
            error = missingApi != null
                ? $"QFramework capability unavailable — anchor API '{missingApi}' could not be resolved by reflection in any loaded assembly."
                : "QFramework is not installed — no 'QFramework.IArchitecture' type could be resolved in any loaded assembly.",
            errorCode = "MISSING_PACKAGE",
            requiredPackage = RequiredPackageDisplay,
            docs = DocsUrl,
            hint = "Call qframework:check first — it is the only skill in this module that works without QFramework installed."
        };

        private static bool TryParseCodeType(Type enumType, string value, out object parsed, out object error)
        {
            parsed = null;
            error = null;
            var names = Enum.GetNames(enumType);
            if (!names.Any(n => string.Equals(n, value, StringComparison.OrdinalIgnoreCase)))
            {
                error = new
                {
                    error = $"Unknown codeType '{value}'.",
                    errorCode = "SEMANTIC_INVALID",
                    available = names,
                    hint = "Use qframework:list_code_types to see the available values."
                };
                return false;
            }
            parsed = Enum.Parse(enumType, value, true);
            return true;
        }

        private static string ReadPackageVersion()
        {
            try
            {
                var path = Path.Combine(Application.dataPath, "QFramework/Framework/PackageVersion.json");
                if (!File.Exists(path)) return null;
                var json = File.ReadAllText(path);
                var obj = JsonConvert.DeserializeObject<Dictionary<string, object>>(json);
                return obj != null && obj.TryGetValue("Version", out var v) ? v?.ToString() : null;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"[QFramework] PackageVersion.json read failed: {ex.Message}");
                return null;
            }
        }

        // ==================================================================================
        // Workflow restorers for ResKit / UIKit / LocaleKit settings (registered on domain load).
        // getter/setter are both lazily reflected; safely does nothing when QFramework isn't installed.
        // ==================================================================================

        [InitializeOnLoadMethod]
        private static void RegisterSettingRestorers()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            WorkflowSettingRestorerRegistry.Register("qframework.simulationMode",
                () => JsonConvert.SerializeObject(GetSimulationMode()),
                json => SetSimulationModeRaw(JsonConvert.DeserializeObject<bool>(json)));

            WorkflowSettingRestorerRegistry.Register("qframework.reskitAppendHash",
                () => JsonConvert.SerializeObject(GetResKitEditorPrefBool(AppendHashKey())),
                json => SetResKitEditorPrefBool(AppendHashKey(), JsonConvert.DeserializeObject<bool>(json)));

            WorkflowSettingRestorerRegistry.Register("qframework.reskitAutoGenerateClass",
                () => JsonConvert.SerializeObject(GetResKitEditorPrefBool(AutoGenerateClassKey())),
                json => SetResKitEditorPrefBool(AutoGenerateClassKey(), JsonConvert.DeserializeObject<bool>(json)));

            WorkflowSettingRestorerRegistry.Register("qframework.editorLocaleIsCN",
                () => JsonConvert.SerializeObject(GetEditorLocaleIsCN()),
                json => SetEditorLocaleIsCNRaw(JsonConvert.DeserializeObject<bool>(json)));

            WorkflowSettingRestorerRegistry.Register(UIKitSettingsKey, CaptureUIKitSettingsJson, ApplyUIKitSettingsJson);
        }

        private static bool GetSimulationMode()
        {
            var v = StaticGet(QType("QFramework.ResKitEditorAPI"), "SimulationMode");
            return v is bool b && b;
        }

        private static bool SetSimulationModeRaw(bool value) =>
            StaticSet(QType("QFramework.ResKitEditorAPI"), "SimulationMode", value);

        // ResKitView.KEY_APPEND_HASH / KEY_AUTOGENERATE_CLASS are public const strings with no public
        // setter wrapper -- ResKitEditorWindow.EnableGenerateClass only exposes a read-only getter either. Reading and writing EditorPrefs directly against these two
        // constant keys is the only write path that exists in QFramework's own source, not a workaround for the convention.
        private static string AppendHashKey() => StaticGet(QType("QFramework.ResKitView"), "KEY_APPEND_HASH") as string;
        private static string AutoGenerateClassKey() => StaticGet(QType("QFramework.ResKitView"), "KEY_AUTOGENERATE_CLASS") as string;

        private static bool GetResKitEditorPrefBool(string key) => !string.IsNullOrEmpty(key) && EditorPrefs.GetBool(key, false);
        private static bool SetResKitEditorPrefBool(string key, bool value)
        {
            if (string.IsNullOrEmpty(key)) return false;
            EditorPrefs.SetBool(key, value);
            return true;
        }

        private static bool GetEditorLocaleIsCN()
        {
            var prop = StaticGet(QType("QFramework.LocaleKitEditor"), "IsCN");
            return InstanceGet(prop, "Value") is bool b && b;
        }

        private static bool SetEditorLocaleIsCNRaw(bool value)
        {
            var prop = StaticGet(QType("QFramework.LocaleKitEditor"), "IsCN");
            return InstanceSet(prop, "Value", value);
        }

        private sealed class UIKitSettingsSnapshot
        {
            public string Namespace;
            public string UIScriptDir;
            public string UIPrefabDir;
            public List<string> AssemblyNamesToSearch;
        }

        private static object LoadUIKitSettings()
        {
            var settingsType = QType("QFramework.UIKitSettingData");
            return settingsType?.GetMethod("Load", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null)?.Invoke(null, null);
        }

        private static void SaveUIKitSettings(object settings)
        {
            settings?.GetType().GetMethod("Save", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null)?.Invoke(settings, null);
        }

        private static string CaptureUIKitSettingsJson()
        {
            var settings = LoadUIKitSettings();
            if (settings == null) return null;
            var snap = new UIKitSettingsSnapshot
            {
                Namespace = InstanceGet(settings, "Namespace") as string,
                UIScriptDir = InstanceGet(settings, "UIScriptDir") as string,
                UIPrefabDir = InstanceGet(settings, "UIPrefabDir") as string,
                AssemblyNamesToSearch = (InstanceGet(settings, "AssemblyNamesToSearch") as System.Collections.IEnumerable)?
                    .Cast<string>().ToList() ?? new List<string>()
            };
            return JsonConvert.SerializeObject(snap);
        }

        private static bool ApplyUIKitSettingsJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return false;
            UIKitSettingsSnapshot snap;
            try { snap = JsonConvert.DeserializeObject<UIKitSettingsSnapshot>(json); }
            catch { return false; }
            if (snap == null) return false;

            var settings = LoadUIKitSettings();
            if (settings == null) return false;

            // Every field is attempted; a restore that could not write one of them fails instead of saving a half-restored config.
            bool restored = InstanceSet(settings, "Namespace", snap.Namespace)
                            & InstanceSet(settings, "UIScriptDir", snap.UIScriptDir)
                            & InstanceSet(settings, "UIPrefabDir", snap.UIPrefabDir)
                            & InstanceSet(settings, "AssemblyNamesToSearch", snap.AssemblyNamesToSearch ?? new List<string>());
            if (!restored) return false;
            SaveUIKitSettings(settings);
            return true;
        }

        // ==================================================================================
        // Per-path dynamic restorer for AssetBundle marking -- ResKitAssetsMenu.MarkAB is a toggle,
        // so restoring must first check the current state before deciding whether to click it again, otherwise the state gets flipped the wrong way.
        // ==================================================================================

        private static string AssetBundleMarkKey(string folderPath) => "qframework.assetBundleMark:" + folderPath;

        private static bool IsAssetBundleMarked(string folderPath)
        {
            var menuType = QType("QFramework.ResKitAssetsMenu");
            var m = menuType?.GetMethod("Marked", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            return m != null && (bool)m.Invoke(null, new object[] { folderPath });
        }

        private static void ApplyAssetBundleMark(string folderPath, bool desired)
        {
            if (IsAssetBundleMarked(folderPath) == desired) return;
            var menuType = QType("QFramework.ResKitAssetsMenu");
            var m = menuType?.GetMethod("MarkAB", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            m?.Invoke(null, new object[] { folderPath });
        }

        private static void EnsureAssetBundleMarkRestorer(string folderPath)
        {
            WorkflowSettingRestorerRegistry.Register(AssetBundleMarkKey(folderPath),
                () => JsonConvert.SerializeObject(IsAssetBundleMarked(folderPath)),
                json => { ApplyAssetBundleMark(folderPath, JsonConvert.DeserializeObject<bool>(json)); return true; });
        }

        // ==================================================================================
        // A. Environment (1 skill) -- qframework_get_status also works when the package is missing
        // ==================================================================================

        [UnitySkill("qframework", "Inspect installed QFramework code, generate architecture and UI scripts, and configure UIKit.",
            Category = SkillCategory.QFramework, Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify,
            Tags = new[] { "qframework", "architecture", "uikit", "codegen" })]
        [SkillAction("check", "Report QFramework installation status — install kind (Toolkits vs single-file core-only vs none), detected assemblies, package version, editor locale (LocaleKitEditor.IsCN), and ResKit simulation mode. Runs with or without QFramework installed — call this first.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "installed", "installKind", "assemblies", "version", "editorLocaleIsCN", "simulationMode" })]
        [SkillAction("list_code_types", "List QFramework ArchitectureCodeType values (Architecture/System/Model/Command/Utility/Query) with whether each supports interface generation and its Architecture registration method name.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "count", "types" })]
        [SkillAction("preview_code", "Preview the QFramework architecture-layer code (Architecture/System/Model/Command/Utility/Query) that ArchitectureCodeGenerator.CreatePreview would generate for a name, without writing any file.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "codeType", "inputName", "namespaceName", "outputRoot", "generateInterface" },
            RequiredParams = new[] { "codeType", "inputName", "namespaceName", "outputRoot" },
            Outputs = new[] { "isValid", "error", "codeType", "className", "namespaceName", "assetPath", "code" })]
        [SkillAction("codegen_layer", "Generate QFramework architecture-layer code (Architecture/System/Model/Command/Utility/Query) to disk via ArchitectureCodeGenerator.CreatePreview + Generate. Refuses to overwrite an existing file at the target path.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            RiskLevel = "medium",
            Params = new[] { "codeType", "inputName", "namespaceName", "outputRoot", "generateInterface" },
            RequiredParams = new[] { "codeType", "inputName", "namespaceName", "outputRoot" },
            Outputs = new[] { "success", "error", "assetPath", "codeType", "className" })]
        [SkillAction("codegen_batch", "Generate multiple QFramework architecture-layer code files in one request. items: JSON array of {codeType, name, namespaceName, outputRoot, generateInterface}.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            RiskLevel = "medium", Params = new[] { "items" }, RequiredParams = new[] { "items" },
            Outputs = new[] { "totalItems", "successCount", "failCount", "results" })]
        [SkillAction("codegen_controller", "Generate the bound-view code for a GameObject's QFramework ViewController component via CodeGenKit.Generate(IBindGroup). This writes the .cs/.Designer.cs files immediately and returns before compilation — a [DidReloadScripts] callback (after the next domain reload) later adds the compiled component to the GameObject. Poll script:analyze before reading the GameObject.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            RiskLevel = "medium", Params = new[] { "name", "instanceId", "path", "tag", "componentType", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "pendingCompile", "error", "expectedScriptPath", "expectedDesignerScriptPath", "className", "namespaceName", "scriptsFolder" })]
        [SkillAction("codegen_ui", "Generate QFramework UIKit panel + Designer code for a UI prefab via UICodeGenerator.DoCreateCode. The target must already be a regular Prefab asset — QFramework silently no-ops for anything else (Model prefabs, missing assets, non-prefabs), so this skill pre-validates and reports a real error instead.",
            Operation = SkillOperation.Create, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true,
            MayTriggerReload = true, RiskLevel = "medium", Params = new[] { "prefabPath" },
            RequiredParams = new[] { "prefabPath" },
            Outputs = new[] { "pendingCompile", "error", "expectedScriptPath", "expectedDesignerPath", "prefabPath", "uiScriptDir", "uiPrefabDir", "namespaceName" })]
        [SkillAction("uikit_settings", "Read QFramework UIKit project settings (Assets/QFrameworkData/ProjectConfig/ProjectConfig.json) — default namespace, UI script/prefab output directories, and the assembly names UICodeGenerator searches for bind types.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "namespaceName", "uiScriptDir", "uiPrefabDir", "assemblyNamesToSearch", "isDefaultNamespace" })]
        [SkillAction("set_uikit_settings", "Write QFramework UIKit project settings and persist to Assets/QFrameworkData/ProjectConfig/ProjectConfig.json. Only the parameters you pass are changed; assemblyNamesToSearch replaces the whole list, so assemblies not passed are dropped.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true,
            Params = new[] { "namespaceName", "uiScriptDir", "uiPrefabDir", "assemblyNamesToSearch" },
            Outputs = new[] { "changed", "namespaceName", "uiScriptDir", "uiPrefabDir", "assemblyNamesToSearch", "isDefaultNamespace" })]
        [SkillAction("scan_architecture", "Scan loaded assemblies (excluding QFramework's own assemblies and system assemblies) for non-abstract types implementing QFramework's architecture roles — IArchitecture, ISystem, IModel, ICommand/ICommand<T>, IQuery<T>, IController. Read-only type metadata inspection; does not enter Play Mode.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "architectures", "systems", "models", "commands", "queries", "controllers", "totalCount" })]
        [SkillAction("api_doc", "Search QFramework's built-in API documentation attributes (ClassAPIAttribute/MethodAPIAttribute/PropertyAPIAttribute + APIDescriptionCN/EN + APIExampleCode) across loaded assemblies. Optional search/groupName/className filters; results are capped by limit to avoid huge payloads.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "search", "groupName", "className", "limit" },
            Outputs = new[] { "count", "truncated", "classes" })]
        [SkillAction("set_editor_locale", "Set QFramework's editor UI locale via LocaleKitEditor.IsCN (backed by EditorPrefs key EDITOR_CN). Affects QFramework's own editor windows (ResKit, UIKit, etc), not runtime localization.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, Params = new[] { "isCN" },
            RequiredParams = new[] { "isCN" }, Outputs = new[] { "isCN", "changed" })]
        [SkillAction("set_language_defines", "Replace the QFramework LocaleKit LanguageDefineConfig.LanguageDefines list (Assets/QFrameworkData/LocaleKit/Resources/LanguageDefineConfig.asset). languages: JSON array of QFramework.Language enum names (mirrors UnityEngine.SystemLanguage, e.g. English, ChineseSimplified). Creates the asset if it does not exist yet.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true,
            Params = new[] { "languages" }, RequiredParams = new[] { "languages" },
            Outputs = new[] { "error", "languages", "assetPath" })]
        public static object ManageQFramework(string action,
            string codeType = null, string inputName = null, string namespaceName = null, string outputRoot = null,
            bool generateInterface = false, string items = null, string name = null, int instanceId = 0,
            string path = null, string tag = null, string componentType = null, string entityId = null,
            string prefabPath = null, string uiScriptDir = null, string uiPrefabDir = null,
            string assemblyNamesToSearch = null, string search = null, string groupName = null,
            string className = null, int limit = 50, bool? isCN = null, string languages = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "check":
                    return GetStatus();
                case "list_code_types":
                    return ListArchitectureCodeTypes();
                case "preview_code":
                    return PreviewArchitectureCode(codeType, inputName, namespaceName, outputRoot, generateInterface);
                case "codegen_layer":
                    return GenerateArchitectureCode(codeType, inputName, namespaceName, outputRoot, generateInterface);
                case "codegen_batch":
                    return GenerateArchitectureCodeBatch(items);
                case "codegen_controller":
                    return GenerateViewControllerCode(name, instanceId, path, tag, componentType, entityId);
                case "codegen_ui":
                    return GenerateUIPanelCode(prefabPath);
                case "uikit_settings":
                    return GetUIKitSettings();
                case "set_uikit_settings":
                    return SetUIKitSettings(namespaceName, uiScriptDir, uiPrefabDir, assemblyNamesToSearch);
                case "scan_architecture":
                    return ScanArchitecture();
                case "api_doc":
                    return QueryApiDocs(search, groupName, className, limit);
                case "set_editor_locale":
                    return SetEditorLocale(isCN.GetValueOrDefault());
                case "set_language_defines":
                    return SetLanguageDefines(languages);
                default:
                    return new { error = $"Unknown qframework action: {action}." };
            }
        }

        [UnitySkill("qframework_reskit", "Inspect and change ResKit marks or build options and run bundle builds.",
            Category = SkillCategory.QFramework, Operation = SkillOperation.Modify | SkillOperation.Query | SkillOperation.Create | SkillOperation.Delete,
            Tags = new[] { "qframework", "reskit", "assetbundle", "build", "marks" })]
        [SkillAction("mark", "Mark or unmark a project folder as a QFramework ResKit AssetBundle via ResKitAssetsMenu.MarkAB. MarkAB itself toggles — this skill checks the current state first so calling it repeatedly with the same 'marked' value is a no-op.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true,
            Params = new[] { "folderPath", "marked" }, RequiredParams = new[] { "folderPath" },
            Outputs = new[] { "path", "marked", "assetBundleName", "changed" })]
        [SkillAction("mark_batch", "Mark or unmark multiple project folders as QFramework ResKit AssetBundles in one request. items: JSON array of {folderPath, marked}.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, Params = new[] { "items" },
            RequiredParams = new[] { "items" }, Outputs = new[] { "totalItems", "successCount", "failCount", "results" })]
        [SkillAction("status", "List all AssetBundle names registered in AssetDatabase together with the asset paths assigned to each. Includes any AssetBundle name, not only ones created via QFramework's ResKitAssetsMenu.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "count", "assetBundles" })]
        [SkillAction("options", "Read QFramework ResKit build-time options: SimulationMode (ResKitEditorAPI.SimulationMode), and the two AssetBundle-build EditorPrefs toggles — append hash to bundle names, auto-generate the resource-name constant class.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "simulationMode", "appendHash", "autoGenerateClass" })]
        [SkillAction("set_options", "Set QFramework ResKit build-time options. simulationMode goes through ResKitEditorAPI.SimulationMode; appendHash/autoGenerateClass have no public setter in QFramework and are written directly to the EditorPrefs keys ResKitView itself reads (ResKitView.KEY_APPEND_HASH / KEY_AUTOGENERATE_CLASS) — the only write path QFramework exposes for them.",
            Operation = SkillOperation.Modify, TracksWorkflow = true,
            Params = new[] { "simulationMode", "appendHash", "autoGenerateClass" },
            Outputs = new[] { "changed", "simulationMode", "appendHash", "autoGenerateClass" })]
        [SkillAction("build", "Build AssetBundles for a build target via QFramework.BuildScript.BuildAssetBundles. The output directory is fixed by QFramework to AssetBundles/<platform> at the project root, mirrored into StreamingAssets/AssetBundles/<platform> — not configurable through this skill. BLOCKS the Editor main thread for the duration of the build.",
            Operation = SkillOperation.Create, TracksWorkflow = false, MutatesAssets = true, SupportsDryRun = false,
            LongRunning = true, RiskLevel = "high", Params = new[] { "buildTarget" },
            Outputs = new[] { "success", "error", "buildTarget", "outputDir", "streamingAssetsDir", "elapsedSeconds" })]
        [SkillAction("clear", "Delete all built QFramework ResKit AssetBundle output via ResKitEditorAPI.ForceClearAssetBundles — removes the AssetBundles/ folder at the project root and StreamingAssets/AssetBundles. Not reversible.",
            Operation = SkillOperation.Delete, TracksWorkflow = false, MutatesAssets = true, RiskLevel = "high",
            Outputs = new[] { "success", "error", "clearedDirs" })]
        public static object ManageResKit(string action,
            string folderPath = null, bool marked = true, string items = null, bool? simulationMode = null,
            bool? appendHash = null, bool? autoGenerateClass = null, string buildTarget = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "mark":
                    return MarkAssetBundle(folderPath, marked);
                case "mark_batch":
                    return MarkAssetBundleBatch(items);
                case "status":
                    return ListAssetBundleMarks();
                case "options":
                    return GetResKitBuildOptions();
                case "set_options":
                    return SetResKitBuildOptions(simulationMode, appendHash, autoGenerateClass);
                case "build":
                    return BuildAssetBundles(buildTarget);
                case "clear":
                    return ClearAssetBundles();
                default:
                    return new { error = $"Unknown qframework_reskit action: {action}." };
            }
        }

        public static object GetStatus()
        {
            bool installed = QType(CoreArchitectureTypeName) != null;

            bool hasToolkitsAnchor = QType("QFramework.ArchitectureCodeGenerator") != null
                || QType("QFramework.UIKitSettingData") != null
                || QType("QFramework.ResKitEditorAPI") != null;

            string installKind = !installed ? "none" : (hasToolkitsAnchor ? "toolkits" : "coreOnly");

            var knownAssemblyNames = new[] { "QFramework", "QFramework.CoreKit", "UIKit", "UIKit.Editor", "ResKit", "ResKit.Editor", "AudioKit" };
            var loadedNames = new HashSet<string>(
                AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => { try { return a.GetName().Name; } catch { return null; } })
                    .Where(n => n != null),
                StringComparer.Ordinal);
            var assemblies = knownAssemblyNames.Where(loadedNames.Contains).ToArray();

            string version = ReadPackageVersion();

            bool? editorLocaleIsCN = null;
            if (QType("QFramework.LocaleKitEditor") != null)
                editorLocaleIsCN = GetEditorLocaleIsCN();

            bool? simulationMode = null;
            if (QType("QFramework.ResKitEditorAPI") != null)
                simulationMode = GetSimulationMode();

            return new
            {
                installed,
                installKind,
                assemblies,
                version,
                editorLocaleIsCN,
                simulationMode,
                docs = DocsUrl,
                note = installed && installKind == "coreOnly"
                    ? "Core QFramework interfaces found but no Toolkits anchor type — architecture codegen, UIKit, ResKit and LocaleKit skills will report MISSING_PACKAGE until the Toolkits are installed."
                    : (installed ? null : "Install via Package Manager (Toolkits, asmdef-based) or by dropping QFramework.cs into Assets/ (single-file core only)."),
                versionNote = (installed && version == null)
                    ? "PackageVersion.json is part of the Toolkits install layout at Assets/QFramework/Framework/PackageVersion.json; single-file or relocated installs have no readable version metadata here."
                    : null
            };
        }
    }
}

// Producer:Betsy
