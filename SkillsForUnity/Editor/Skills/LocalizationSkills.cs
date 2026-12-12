using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills
{
    public static class LocalizationSkills
    {
        private const string Package = "com.unity.localization";
        private const string RuntimeNamespace = "UnityEngine.Localization.";
        private const string SettingsType = "UnityEditor.Localization.LocalizationEditorSettings";
        private const string AddressablesConfigType = "UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject";
        private const string AddressablesConfig = "com.unity.addressableassets";
        private const string LegacyAddressablesConfig = "AddressableAssetSettings";
        private const string AddressablesFolder = "Assets/AddressableAssetsData";
        private static readonly string[] AddressablesConfigKeys = { AddressablesConfig, LegacyAddressablesConfig };

        [InitializeOnLoadMethod]
        private static void RegisterRestorers()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;
            foreach (string key in AddressablesConfigKeys)
                WorkflowSettingRestorerRegistry.Register(ConfigSnapshotKey(key),
                    () => CaptureConfig(key), value => RestoreConfig(key, value), dependentAssetType: "Locale");
            WorkflowManager.AssetRestoreStarting += DetachRestoredAddressables;
            WorkflowManager.AssetRestoreCompleted += InvalidateRestoredLocales;
        }

        [UnitySkill("localization", "List locales and string tables, edit translations, audit missing languages and bind TextMeshPro text.",
            Category = SkillCategory.Localization, Operation = SkillOperation.Query | SkillOperation.Modify,
            Tags = new[] { "localization", "translation", "locale", "string table", "i18n", "TextMeshPro" },
            RequiresPackages = new[] { Package })]
        [SkillAction("check", "Check the installed Unity Localization package and report its version.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "installed", "version" })]
        [SkillAction("locales", "List registered locales, or add a Locale asset and register it with Localization.",
            Operation = SkillOperation.Query | SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, SkipAutoPresnapshot = true,
            Params = new[] { "mode", "locale", "assetPath" }, Outputs = new[] { "locales" })]
        [SkillAction("table_list", "List string table collections and their existing locale tables.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Outputs = new[] { "tables" })]
        [SkillAction("table_create", "Create a new string table collection under Assets/ for the requested or project locales.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, SkipAutoPresnapshot = true,
            Params = new[] { "tableName", "savePath", "localeCodes" }, RequiredParams = new[] { "tableName" },
            Outputs = new[] { "tableName", "guid", "assetPath", "sharedDataPath", "locales", "entryCount", "created" })]
        [SkillAction("entry_get", "Read translations for a shared key in one or all existing locale tables.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "table", "key", "locale" }, RequiredParams = new[] { "table", "key" }, Outputs = new[] { "entries" })]
        [SkillAction("entry_set", "Write a key and string value to an existing locale table. Use items to validate and write multiple translations together.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true,
            Params = new[] { "table", "key", "locale", "value", "items" }, Outputs = new[] { "entries" }, BatchOutputs = new[] { "entries" })]
        [SkillAction("audit_missing", "Report missing or empty translations across the project's registered locales.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "table", "limit" }, Outputs = new[] { "missing", "totalMissing", "truncated" })]
        [SkillAction("bind_tmp", "Bind a string table key to a scene TMP_Text through a persistent LocalizeStringEvent listener.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "table", "key", "name", "path", "entityId", "instanceId" },
            RequiredParams = new[] { "table", "key" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "table", "key", "gameObject", "entityId" })]
        public static object Manage(string action,
            [SkillParam("String table collection name or GUID.")] string table = null,
            string key = null, string locale = null, string value = null,
            [SkillParam("Translation rows with locale, key, value and optional table overriding the top-level table.")] EntryWrite[] items = null,
            [SkillParam("Locale mode: list or add.")] string mode = "list",
            [SkillParam("New Locale asset path under Assets/.")] string assetPath = null,
            [SkillParam("New string table collection name for table_create.")] string tableName = null,
            [SkillParam("Folder under Assets/ for table_create.")] string savePath = "Assets/Localization/Tables",
            [SkillParam("Optional locale codes for table_create; defaults to all project locales.")] string[] localeCodes = null,
            int limit = 100, string name = null, string path = null, string entityId = null, int instanceId = 0)
        {
            var settings = SkillsCommon.FindTypeByName(SettingsType);
            if (settings == null)
                return new
                {
                    error = $"Install {Package} to work with Unity Localization data.",
                    errorCode = SkillErrorCode.MissingPackage.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryInstallAndRetry,
                    suggestedFixes = new[] { SkillErrorResponse.AskUserBeforeInstall() }
                };

            try
            {
                switch (action?.ToLowerInvariant())
                {
                    case "check":
                        return new { installed = true, version = PackageManagerHelper.GetInstalledVersion(Package) };
                    case "locales":
                        return ManageLocales(settings, mode, locale, assetPath);
                    case "table_list":
                        return new { tables = Collections(settings).Select(DescribeCollection).ToArray() };
                    case "table_create":
                        return CreateTableCollection(settings, tableName, savePath, localeCodes);
                    case "entry_get":
                        return GetEntry(settings, table, key, locale);
                    case "entry_set":
                        return SetEntries(settings, table, key, locale, value, items);
                    case "audit_missing":
                        return Audit(settings, table, limit);
                    case "bind_tmp":
                        return Bind(settings, table, key, name, path, entityId, instanceId);
                    default:
                        return Bad($"Unknown localization action '{action}'.");
                }
            }
            catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException || ex.InnerException is InvalidOperationException)
            {
                return Bad(ex.InnerException.Message);
            }
        }

        public sealed class EntryWrite
        {
            public string table { get; set; }
            public string locale { get; set; }
            public string key { get; set; }
            public string value { get; set; }
        }

        private static object ManageLocales(Type settings, string mode, string code, string path)
        {
            mode = mode?.Trim().ToLowerInvariant() ?? "list";
            if (mode == "list") return new { locales = Locales(settings).Select(DescribeLocale).ToArray() };
            if (mode != "add") return SkillParamUtil.InvalidValueError(mode, "mode", new[] { "list", "add" });
            if (Validate.Required(code, "locale") is object missingCode) return missingCode;
            if (Validate.Required(path, "assetPath") is object missingPath) return missingPath;
            if (Validate.SafePath(path, "assetPath") is object pathError) return pathError;
            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                return Bad("Use a new Assets/*.asset path for the Locale.");
            if (File.Exists(path) || AssetDatabase.LoadMainAssetAtPath(path) != null)
                return Bad($"An asset already exists at '{path}'.");

            string parentFolder = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(parentFolder))
                return Bad("Use a new Assets/*.asset path for the Locale.");
            if (File.Exists(parentFolder))
                return Bad($"Parent path '{parentFolder}' is an existing file, not a folder.");
            if (Locales(settings).Any(item => Equal(LocaleCode(item, "Identifier"), code)))
                return Bad($"Locale '{code}' is already registered.");

            var localeType = SkillsCommon.FindTypeByName(RuntimeNamespace + "Locale");
            var scope = BeginAddressablesScope("Register Localization Locale");
            var createdFolders = new List<string>();
            bool committed = false;
            try
            {
                createdFolders = EnsureAssetFolderExists(parentFolder);
                var locale = (Object)Method(localeType, "CreateLocale", typeof(string)).Invoke(null, new object[] { code });
                AssetDatabase.CreateAsset(locale, path);
                Method(settings, "AddLocale", localeType, typeof(bool)).Invoke(null, new object[] { locale, true });
                var locales = Locales(settings);
                if (!locales.Contains(locale))
                    return Bad($"Unity Localization could not register Locale '{code}'.");
                AssetDatabase.SaveAssets();

                CommitAddressablesScope(scope, createdFolders, new[] { locale }, excludeAddressablesPath: path);
                var result = new { locales = locales.Select(DescribeLocale).ToArray() };
                // On failure, let the asset deletion callback see the live Locale before Unity Undo can destroy it.
                Undo.RegisterCreatedObjectUndo(locale, "Create Localization Locale");
                Undo.CollapseUndoOperations(scope.UndoGroup);
                committed = true;
                return result;
            }
            finally
            {
                if (!committed)
                    RollbackAddressablesScope(scope, new[] { path }, createdFolders, invalidateLocales: true);
            }
        }

        private static object CreateTableCollection(Type settings, string tableName, string savePath, string[] localeCodes)
        {
            if (Validate.Required(tableName, "tableName") is object missingName) return missingName;
            if (string.IsNullOrWhiteSpace(tableName) || tableName != tableName.Trim())
                return BadParam("tableName", "tableName cannot be blank or have leading/trailing whitespace.");
            if ((tableName.Contains('[') && tableName.Contains(']')) ||
                tableName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return BadParam("tableName", $"tableName '{tableName}' contains characters not allowed in Localization table names.");
            if (FindCollection(settings, tableName) != null)
                return new
                {
                    error = $"String table collection '{tableName}' already exists.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "tableName",
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    relatedSkills = new[] { "localization:table_list" }
                };

            string folder = string.IsNullOrWhiteSpace(savePath)
                ? "Assets/Localization/Tables"
                : savePath.Trim().Replace('\\', '/');
            while (folder.Length > "Assets".Length && folder.EndsWith("/", StringComparison.Ordinal))
                folder = folder.Substring(0, folder.Length - 1);
            if (Validate.SafePath(folder, "savePath") is object savePathError) return savePathError;
            if (!folder.Equals("Assets", StringComparison.OrdinalIgnoreCase) &&
                !folder.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                return BadParam("savePath", $"savePath '{folder}' must be under Assets/.");
            if (File.Exists(folder))
                return BadParam("savePath", $"savePath '{folder}' points to an existing file, expected a folder under Assets/.");

            var projectLocales = Locales(settings);
            if (projectLocales.Length == 0)
            {
                return new
                {
                    error = "No project locales are registered. Add at least one Locale before creating a string table collection.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    relatedSkills = new[] { "localization:locales" },
                    suggestedFixes = new[]
                    {
                        new SuggestedFix
                        {
                            action = "fix_param",
                            skill = "localization",
                            args = new { action = "locales", mode = "add", locale = "en", assetPath = "Assets/Localization/Locales/en.asset" },
                            reason = "Register at least one Locale with localization:locales (mode: \"add\") first."
                        }
                    }
                };
            }

            var selectedLocales = ResolveSelectedLocales(projectLocales, localeCodes, out var localeError);
            if (localeError != null) return localeError;

            var localeType = SkillsCommon.FindTypeByName(RuntimeNamespace + "Locale");
            var listType = typeof(List<>).MakeGenericType(localeType);
            var localeList = (IList)Activator.CreateInstance(listType);
            foreach (var item in selectedLocales)
                localeList.Add(item);

            var createMethod = Method(settings, "CreateStringTableCollection",
                typeof(string), typeof(string), typeof(IList<>).MakeGenericType(localeType));
            if (createMethod == null)
                return Bad("The installed Localization package does not expose CreateStringTableCollection.");

            var scope = BeginAddressablesScope("Create Localization String Table Collection");
            var createdFolders = new List<string>();
            var createdAssetPaths = new List<string>();
            bool committed = false;
            try
            {
                createdFolders = EnsureAssetFolderExists(folder);
                var collection = (Object)createMethod.Invoke(null, new object[] { tableName, folder, localeList });
                if (collection == null)
                    return Bad($"Unity Localization could not create string table collection '{tableName}'.");

                var sharedData = (Object)Property(collection, "SharedData");
                var tables = Tables(collection);
                var createdAssets = new List<Object>();
                if (sharedData != null) createdAssets.Add(sharedData);
                createdAssets.AddRange(tables);
                createdAssets.Add(collection);

                foreach (var asset in createdAssets)
                {
                    string assetPath = AssetDatabase.GetAssetPath(asset);
                    if (!string.IsNullOrEmpty(assetPath))
                        createdAssetPaths.Add(assetPath);
                }

                AssetDatabase.SaveAssets();
                CommitAddressablesScope(scope, createdFolders, createdAssets, excludeAddressablesPath: null);
                Undo.CollapseUndoOperations(scope.UndoGroup);
                committed = true;

                return new
                {
                    tableName = (string)Property(collection, "TableCollectionName"),
                    guid = sharedData != null ? Property(sharedData, "TableCollectionNameGuid")?.ToString() : null,
                    assetPath = AssetDatabase.GetAssetPath(collection),
                    sharedDataPath = sharedData != null ? AssetDatabase.GetAssetPath(sharedData) : null,
                    locales = tables.Select(table => new
                    {
                        locale = LocaleCode(table),
                        assetPath = AssetDatabase.GetAssetPath(table)
                    }).ToArray(),
                    entryCount = 0,
                    created = true
                };
            }
            finally
            {
                if (!committed)
                    RollbackAddressablesScope(scope, createdAssetPaths, createdFolders, invalidateLocales: false);
            }
        }

        private static List<Object> ResolveSelectedLocales(Object[] projectLocales, string[] localeCodes, out object error)
        {
            error = null;
            if (localeCodes == null)
                return projectLocales.ToList();

            if (localeCodes.Length == 0)
            {
                error = BadParam("localeCodes", "Provide at least one locale code or omit localeCodes to use all project locales.");
                return null;
            }

            var availableCodes = projectLocales.Select(item => LocaleCode(item, "Identifier")).ToArray();
            var resolved = new List<Object>(localeCodes.Length);
            var seen = new HashSet<Object>();
            foreach (string rawCode in localeCodes)
            {
                if (string.IsNullOrWhiteSpace(rawCode))
                {
                    error = BadParam("localeCodes", "localeCodes entries cannot be null or whitespace.");
                    return null;
                }

                string code = rawCode.Trim();
                var match = projectLocales.FirstOrDefault(item => Equal(LocaleCode(item, "Identifier"), code));
                if (match == null)
                {
                    error = new
                    {
                        error = $"Locale '{code}' is not registered in the project.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        parameter = "localeCodes",
                        validValues = availableCodes,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        relatedSkills = new[] { "localization:locales" },
                        suggestedFixes = new[]
                        {
                            new SuggestedFix
                            {
                                action = "fix_param",
                                skill = "localization",
                                args = new { action = "locales", mode = "add", locale = code, assetPath = $"Assets/Localization/Locales/{code}.asset" },
                                reason = $"Register locale '{code}' with localization:locales (mode: \"add\") or choose one of the registered locales."
                            }
                        }
                    };
                    return null;
                }

                if (seen.Add(match))
                    resolved.Add(match);
            }

            return resolved;
        }

        private static List<string> EnsureAssetFolderExists(string folderPath)
        {
            var created = new List<string>();
            if (string.IsNullOrEmpty(folderPath) || AssetDatabase.IsValidFolder(folderPath))
                return created;

            var parts = folderPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !string.Equals(parts[0], "Assets", StringComparison.OrdinalIgnoreCase))
                return created;

            string current = "Assets";
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    if (Directory.Exists(next))
                        AssetDatabase.ImportAsset(next);
                    else
                    {
                        string guid = AssetDatabase.CreateFolder(current, parts[i]);
                        if (!string.IsNullOrEmpty(guid))
                            created.Add(next);
                    }
                }
                current = next;
            }
            return created;
        }

        private sealed class AddressablesTransactionScope
        {
            public Dictionary<string, string> PreviousConfig;
            public Object Addressables;
            public string[] Folders;
            public HashSet<string> PreviousPaths;
            public ObjectSnapshot[] PreviousAssets;
            public int UndoGroup;
        }

        private static AddressablesTransactionScope BeginAddressablesScope(string undoName)
        {
            var previousConfig = AddressablesConfigKeys.ToDictionary(key => key, CaptureConfig);
            var addressables = ReadAddressableSettings();
            string groupsFolder = (addressables?.GetType().GetProperty("GroupFolder")?.GetValue(addressables) as string)?.Replace('\\', '/');
            var folders = new[] { groupsFolder, ReadConfig(AddressablesConfig) == null || addressables == null ? AddressablesFolder : null };
            var previousPaths = AddressablesPaths(folders);
            var existingAssets = addressables == null ? Array.Empty<Object>()
                : Objects(Property(addressables, "groups")).Append(addressables).Distinct().ToArray();
            var previousAssets = WorkflowManager.IsRecording
                ? existingAssets.Select(asset => WorkflowManager.CaptureObjectSnapshot(asset)).Where(snapshot => snapshot != null).ToArray()
                : Array.Empty<ObjectSnapshot>();

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            // Localization's asset postprocessor can mutate Addressables during CreateAsset without recording Undo.
            if (existingAssets.Length > 0)
                Undo.RecordObjects(existingAssets, undoName);

            return new AddressablesTransactionScope
            {
                PreviousConfig = previousConfig,
                Addressables = addressables,
                Folders = folders,
                PreviousPaths = previousPaths,
                PreviousAssets = previousAssets,
                UndoGroup = undoGroup
            };
        }

        private static void CommitAddressablesScope(AddressablesTransactionScope scope, IEnumerable<string> createdFolders,
            IEnumerable<Object> createdAssets, string excludeAddressablesPath)
        {
            foreach (var snapshot in scope.PreviousAssets)
                if (snapshot.liveTarget != null && EditorJsonUtility.ToJson(snapshot.liveTarget) != snapshot.originalJson)
                    WorkflowManager.AddCapturedObjectSnapshot(snapshot);

            foreach (string createdPath in CreatedAddressablesPaths(scope.Folders, scope.PreviousPaths))
            {
                if (excludeAddressablesPath != null && Equal(createdPath, excludeAddressablesPath))
                    continue;
                if (AssetDatabase.IsValidFolder(createdPath))
                    WorkflowManager.SnapshotCreatedFolder(createdPath);
                else
                    WorkflowManager.SnapshotCreatedAsset(AssetDatabase.LoadMainAssetAtPath(createdPath));
            }

            if (createdFolders != null)
                foreach (string folder in createdFolders)
                    WorkflowManager.SnapshotCreatedFolder(folder);

            if (createdAssets != null)
                foreach (var asset in createdAssets)
                    if (asset != null)
                        WorkflowManager.SnapshotCreatedAsset(asset);

            foreach (var config in scope.PreviousConfig)
                if (CaptureConfig(config.Key) != config.Value)
                    WorkflowManager.SnapshotSetting(ConfigSnapshotKey(config.Key), config.Value, "Addressables: " + config.Key);
        }

        private static void RollbackAddressablesScope(AddressablesTransactionScope scope, IEnumerable<string> createdAssetPaths,
            IEnumerable<string> createdFolders, bool invalidateLocales)
        {
            if (scope.Addressables == null)
                DetachAddressablesPostprocessor(ReadAddressableSettings());
            Undo.FlushUndoRecordObjects();
            Undo.RevertAllDownToGroup(scope.UndoGroup);
            foreach (var config in scope.PreviousConfig)
                if (CaptureConfig(config.Key) != config.Value)
                    RestoreConfig(config.Key, config.Value);
            foreach (string createdPath in CreatedAddressablesPaths(scope.Folders, scope.PreviousPaths).Reverse())
                AssetDatabase.DeleteAsset(createdPath);
            if (createdAssetPaths != null)
                foreach (string assetPath in createdAssetPaths.Reverse())
                    if (!string.IsNullOrEmpty(assetPath) && (File.Exists(assetPath) || AssetDatabase.LoadMainAssetAtPath(assetPath) != null))
                        AssetDatabase.DeleteAsset(assetPath);
            if (createdFolders != null)
                foreach (string folder in createdFolders.Reverse())
                    if (AssetDatabase.IsValidFolder(folder))
                        AssetDatabase.DeleteAsset(folder);
            if (invalidateLocales)
                InvalidateLocaleCache();
            AssetDatabase.SaveAssets();
        }

        private static string ConfigSnapshotKey(string key) => "localization.addressables." + key;

        private static Object ReadConfig(string key) => EditorBuildSettings.TryGetConfigObject(key, out Object asset) ? asset : null;

        private static string CaptureConfig(string key)
        {
            var asset = ReadConfig(key);
            return JsonConvert.SerializeObject(asset == null ? null : GlobalObjectId.GetGlobalObjectIdSlow(asset).ToString(),
                SkillsCommon.JsonSettings);
        }

        private static bool RestoreConfig(string key, string valueJson)
        {
            string id = JsonConvert.DeserializeObject<string>(valueJson, SkillsCommon.JsonSettings);
            if (id == null)
                EditorBuildSettings.RemoveConfigObject(key);
            else
            {
                if (!GlobalObjectId.TryParse(id, out var globalId) ||
                    GlobalObjectId.GlobalObjectIdentifierToObjectSlow(globalId) is not Object asset || asset == null)
                    return false;
                EditorBuildSettings.AddConfigObject(key, asset, true);
            }

            // The package caches the default object separately from EditorBuildSettings.
            SkillsCommon.FindTypeByName(AddressablesConfigType)?.GetField("s_DefaultSettingsObject", BindingFlags.Static | BindingFlags.NonPublic)
                ?.SetValue(null, ReadConfig(AddressablesConfig) == null ? ReadConfig(LegacyAddressablesConfig) : null);
            return true;
        }

        private static Object ReadAddressableSettings()
        {
            var type = SkillsCommon.FindTypeByName("UnityEditor.AddressableAssets.Settings.AddressableAssetSettings");
            if (type == null) return null;

            // The package's Settings getter migrates the legacy key, so read the pointers without invoking it.
            var config = ReadConfig(AddressablesConfig);
            if (config != null)
            {
                using var serialized = new SerializedObject(config);
                string guid = (serialized.FindProperty("m_AddressableAssetSettingsGuid") ??
                    serialized.FindProperty("m_addressableAssetSettingsGuid"))?.stringValue;
                if (!string.IsNullOrEmpty(guid))
                {
                    var settings = AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(guid), type);
                    if (settings != null) return settings;
                }
            }

            return ReadConfig(LegacyAddressablesConfig) ??
                AssetDatabase.LoadAssetAtPath(AddressablesFolder + "/AddressableAssetSettings.asset", type);
        }

        private static HashSet<string> AddressablesPaths(IEnumerable<string> folders)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folders)
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                    continue;
                paths.Add(folder);
                foreach (string path in Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories))
                    if (!path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                        paths.Add(path.Replace('\\', '/'));
            }
            return paths;
        }

        private static IEnumerable<string> CreatedAddressablesPaths(IEnumerable<string> folders, HashSet<string> previousPaths) =>
            AddressablesPaths(folders).Where(path => !previousPaths.Contains(path))
                // Restore deletes these in reverse. Back up settings and groups before deletion of their dependencies can dirty them.
                .OrderBy(path => !Directory.Exists(path))
                .ThenBy(path => AssetDatabase.GetMainAssetTypeAtPath(path)?.Name == "AddressableAssetGroup")
                .ThenBy(path => path.EndsWith("/AddressableAssetSettings.asset", StringComparison.OrdinalIgnoreCase))
                .ThenBy(path => path.EndsWith("/DefaultObject.asset", StringComparison.OrdinalIgnoreCase))
                .ThenBy(path => path, StringComparer.Ordinal);

        private static void InvalidateRestoredLocales(IReadOnlyList<ObjectSnapshot> snapshots)
        {
            if (!snapshots.Any(snapshot => snapshot.typeName == "Locale" || snapshot.typeName == "AddressableAssetGroup"))
                return;
            InvalidateLocaleCache();
            // The Locale importer can repair a group's entry in memory during redo.
            if (!snapshots.Any(snapshot => snapshot.typeName == "Locale" && snapshot.type == SnapshotType.Created))
                return;
            foreach (var snapshot in snapshots.Where(item => item.typeName == "AddressableAssetGroup" && item.type != SnapshotType.Deleted))
            {
                var group = AssetDatabase.LoadMainAssetAtPath(snapshot.assetPath);
                if (group != null)
                    AssetDatabase.SaveAssetIfDirty(group);
            }
        }

        private static void DetachRestoredAddressables(IReadOnlyList<ObjectSnapshot> snapshots)
        {
            if (!snapshots.Any(snapshot => snapshot.type == SnapshotType.Created && snapshot.typeName == "AddressableAssetSettings"))
                return;
            var addressables = ReadAddressableSettings();
            string settingsPath = addressables != null ? AssetDatabase.GetAssetPath(addressables) : null;
            if (settingsPath != null && snapshots.Any(snapshot => snapshot.type == SnapshotType.Created && Equal(snapshot.assetPath, settingsPath)))
                DetachAddressablesPostprocessor(addressables);
        }

        private static void DetachAddressablesPostprocessor(Object settings)
        {
            if (settings == null) return;
            // Addressables registers an instance callback that can outlive deletion of its settings asset.
            // Detach that instance before it can deduplicate entries in the groups recreated during redo.
            var type = SkillsCommon.FindTypeByName("UnityEditor.AddressableAssets.Settings.AddressablesAssetPostProcessor");
            var dispatcher = type?.GetProperty("OnPostProcess", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
            var unregister = dispatcher?.GetType().GetMethod("Unregister");
            var method = settings.GetType().GetMethod("OnPostprocessAllAssets", BindingFlags.Instance | BindingFlags.NonPublic);
            if (unregister == null || method == null) return;
            var callback = Delegate.CreateDelegate(unregister.GetParameters()[0].ParameterType, settings, method, false);
            if (callback != null)
                unregister.Invoke(dispatcher, new object[] { callback });
        }

        private static void InvalidateLocaleCache()
        {
            var settings = SkillsCommon.FindTypeByName(SettingsType);
            var instance = settings?.GetProperty("Instance", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
            if (instance == null) return;

            var addressables = ReadAddressableSettings();
            addressables?.GetType().GetMethod("ClearFindAssetEntryCache", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(addressables, null);
            const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
            settings.GetField("m_ProjectLocales", instanceFields)?.SetValue(instance, null);
            settings.GetField("m_ProjectPseudoLocales", instanceFields)?.SetValue(instance, null);
        }

        private static object DescribeLocale(Object locale) => new
        {
            code = LocaleCode(locale, "Identifier"), name = Property(locale, "LocaleName"), assetPath = AssetDatabase.GetAssetPath(locale)
        };

        private static object DescribeCollection(Object collection) => new
        {
            name = Property(collection, "TableCollectionName"),
            guid = Property(Property(collection, "SharedData"), "TableCollectionNameGuid"),
            assetPath = AssetDatabase.GetAssetPath(collection),
            locales = Tables(collection).Select(table => new { locale = LocaleCode(table), assetPath = AssetDatabase.GetAssetPath(table) }).ToArray()
        };

        private static object GetEntry(Type settings, string name, string key, string locale)
        {
            if (Validate.Required(key, "key") is object keyError) return keyError;
            var collection = FindCollection(settings, name);
            if (collection == null) return Bad($"String table collection '{name}' was not found.");
            var rows = Tables(collection);
            if (locale != null) rows = rows.Where(table => Equal(LocaleCode(table), locale)).ToArray();
            if (rows.Length == 0 && locale != null) return Bad($"Collection '{name}' has no table for '{locale}'.");
            return new { entries = rows.Select(table => DescribeEntry(collection, table, key)).ToArray() };
        }

        private static object SetEntries(Type settings, string name, string key, string locale, string value, EntryWrite[] items)
        {
            var requested = items ?? new[] { new EntryWrite { table = name, locale = locale, key = key, value = value } };
            if (requested.Length == 0 || requested.Length > 256) return Bad("Provide 1 to 256 translation entries.");
            var known = Collections(settings);
            var writes = new List<(Object collection, Object table, string key, string value)>();
            var assets = new HashSet<Object>();
            var unique = new HashSet<(Object table, string key)>();
            for (int i = 0; i < requested.Length; i++)
            {
                var row = requested[i];
                if (row == null || string.IsNullOrWhiteSpace(row.locale) || string.IsNullOrWhiteSpace(row.key) || row.value == null)
                    return Bad($"Translation entry {i} needs locale, key and value. An empty string is allowed.");
                string tableName = row.table ?? name;
                var target = FindCollection(known, tableName);
                if (target == null) return Bad($"String table collection '{tableName}' was not found.");
                var table = Tables(target).FirstOrDefault(item => Equal(LocaleCode(item), row.locale));
                if (table == null)
                    return Bad($"Create the '{row.locale}' locale table in '{tableName}' before writing translations.");
                if (!unique.Add((table, row.key)))
                    return Bad($"Supply one value for key '{row.key}' in locale '{row.locale}'.");
                var shared = (Object)Property(target, "SharedData");
                assets.Add(shared);
                assets.Add(table);
                writes.Add((target, table, row.key, row.value));
            }

            foreach (var item in assets)
            {
                var path = AssetDatabase.GetAssetPath(item);
                if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) || !AssetDatabase.IsOpenForEdit(path))
                    return Bad($"Translation asset '{path}' is read-only.");
                WorkflowManager.SnapshotObject(item);
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.RegisterCompleteObjectUndo(assets.ToArray(), "Set Localization Translations");
            try
            {
                foreach (var write in writes)
                {
                    var entry = FindEntry(write.table, write.key);
                    if (entry == null)
                        Method(write.table.GetType(), "AddEntry", typeof(string), typeof(string))
                            .Invoke(write.table, new object[] { write.key, write.value });
                    else
                        entry.GetType().GetProperty("Value").SetValue(entry, write.value);
                }
                foreach (var item in assets)
                {
                    EditorUtility.SetDirty(item);
                    AssetDatabase.SaveAssetIfDirty(item);
                }
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }

            return new { entries = writes.Select(write => DescribeEntry(write.collection, write.table, write.key)).ToArray() };
        }

        private static object Audit(Type settings, string name, int limit)
        {
            if (Validate.InRange(limit, 1, 1000, "limit") is object limitError) return limitError;
            var collections = Collections(settings);
            if (name != null)
            {
                var selected = FindCollection(collections, name);
                if (selected == null) return Bad($"String table collection '{name}' was not found.");
                collections = new[] { selected };
            }

            var locales = Locales(settings).Select(item => LocaleCode(item, "Identifier")).ToArray();
            var missing = new List<object>(limit);
            int totalMissing = 0;
            foreach (var collection in collections)
            {
                var keys = (IEnumerable)Property(Property(collection, "SharedData"), "Entries");
                var tables = Tables(collection).ToDictionary(item => LocaleCode(item), StringComparer.OrdinalIgnoreCase);
                foreach (var key in keys)
                {
                    string keyName = (string)Property(key, "Key");
                    foreach (string code in locales)
                    {
                        bool hasTable = tables.TryGetValue(code, out var table);
                        var entry = hasTable ? FindEntry(table, keyName) : null;
                        if (entry != null && !string.IsNullOrEmpty((string)Property(entry, "Value"))) continue;
                        totalMissing++;
                        if (missing.Count < limit)
                            missing.Add(new { table = Property(collection, "TableCollectionName"), key = keyName, locale = code, tableExists = hasTable });
                    }
                }
            }
            return new { missing, totalMissing, truncated = totalMissing > missing.Count };
        }

        private static object Bind(Type settings, string name, string key, string objectName, string path, string entityId, int instanceId)
        {
            if (Validate.Required(key, "key") is object keyError) return keyError;
            var collection = FindCollection(settings, name);
            if (collection == null) return Bad($"String table collection '{name}' was not found.");
            var shared = Property(collection, "SharedData");
            var sharedEntry = Method(shared.GetType(), "GetEntry", typeof(string)).Invoke(shared, new object[] { key });
            if (sharedEntry == null) return Bad($"Shared key '{key}' was not found in '{name}'.");
            var (go, error) = GameObjectFinder.FindOrError(objectName, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var tmpType = SkillsCommon.FindTypeByName("TMPro.TMP_Text");
            var tmp = tmpType == null ? null : go.GetComponent(tmpType);
            if (tmp == null) return Bad("The GameObject needs a TextMeshPro text component.");
            var setter = tmpType.GetProperty("text")?.GetSetMethod();
            var localizerType = SkillsCommon.FindTypeByName(RuntimeNamespace + "Components.LocalizeStringEvent");
            var localizedString = SkillsCommon.FindTypeByName(RuntimeNamespace + "LocalizedString");
            var reference = SkillsCommon.FindTypeByName(RuntimeNamespace + "Tables.TableReference");
            var entryRef = SkillsCommon.FindTypeByName(RuntimeNamespace + "Tables.TableEntryReference");
            if (setter == null || localizerType == null || localizedString == null || reference == null || entryRef == null)
                return Bad("The installed packages do not expose the expected text localization APIs.");

            var tableRef = Method(reference, "op_Implicit", typeof(Guid))
                .Invoke(null, new[] { Property(shared, "TableCollectionNameGuid") });
            var keyRef = Method(entryRef, "op_Implicit", typeof(long)).Invoke(null, new[] { Property(sharedEntry, "Id") });
            var localized = Activator.CreateInstance(localizedString);
            Method(localizedString, "SetReference", reference, entryRef).Invoke(localized, new[] { tableRef, keyRef });
            var callback = (UnityAction<string>)Delegate.CreateDelegate(typeof(UnityAction<string>), tmp, setter);

            var localizer = go.GetComponent(localizerType);
            if (localizer == null)
            {
                localizer = Undo.AddComponent(go, localizerType);
                WorkflowManager.SnapshotCreatedComponent(localizer);
            }
            else
            {
                WorkflowManager.SnapshotObject(localizer);
                Undo.RecordObject(localizer, "Bind Localized Text");
            }

            var evt = (UnityEvent<string>)Property(localizer, "OnUpdateString");
            bool alreadyBound = Enumerable.Range(0, evt.GetPersistentEventCount())
                .Any(index => evt.GetPersistentTarget(index) == tmp && evt.GetPersistentMethodName(index) == setter.Name);
            if (!alreadyBound) UnityEventTools.AddPersistentListener(evt, callback);
            localizerType.GetProperty("StringReference").SetValue(localizer, localized);
            EditorUtility.SetDirty(localizer);
            PrefabUtility.RecordPrefabInstancePropertyModifications(localizer);
            return new { table = Property(collection, "TableCollectionName"), key, gameObject = go.name, entityId = UnityObjectIdUtility.GetEntityId(go) };
        }

        private static object DescribeEntry(Object collection, Object table, string key)
        {
            var entry = FindEntry(table, key);
            return new
            {
                table = Property(collection, "TableCollectionName"), locale = LocaleCode(table), key,
                keyId = entry == null ? null : Property(entry, "KeyId"),
                value = entry == null ? null : Property(entry, "Value"),
                exists = entry != null
            };
        }

        private static string LocaleCode(object target, string property = "LocaleIdentifier") => (string)Property(Property(target, property), "Code");
        private static object FindEntry(Object table, string key) => Method(table.GetType(), "GetEntry", typeof(string)).Invoke(table, new object[] { key });
        private static Object[] Tables(Object collection) => Objects(Property(collection, "StringTables"));
        private static Object[] Collections(Type settings) => Objects(Method(settings, "GetStringTableCollections").Invoke(null, null));
        private static Object[] Locales(Type settings) => Objects(Method(settings, "GetLocales").Invoke(null, null));
        private static Object[] Objects(object list) => ((IEnumerable)list).Cast<Object>().Where(item => item != null).ToArray();
        private static object Property(object target, string name) => target.GetType().GetProperty(name).GetValue(target);
        private static MethodInfo Method(Type type, string name, params Type[] parameters) => type.GetMethod(name, parameters);
        private static bool Equal(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

        private static Object FindCollection(Type settings, string name) => FindCollection(Collections(settings), name);
        private static Object FindCollection(IEnumerable<Object> collections, string name) =>
            collections.FirstOrDefault(item => Equal((string)Property(item, "TableCollectionName"), name) ||
                Equal(Property(Property(item, "SharedData"), "TableCollectionNameGuid").ToString(), name));
        private static object Bad(string error) => new { error, errorCode = SkillParamUtil.SemanticInvalidCode };
        private static object BadParam(string parameter, string error) => new
        {
            error,
            errorCode = SkillParamUtil.SemanticInvalidCode,
            parameter,
            retryStrategy = SkillErrorResponse.RetryFixAndRetry
        };
    }
}

// Producer:Betsy
