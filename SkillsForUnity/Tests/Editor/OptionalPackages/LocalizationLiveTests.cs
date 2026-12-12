using System;
using System.Collections;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using UnitySkills.Internal;
using Object = UnityEngine.Object;

namespace UnitySkills.Tests.OptionalPackages
{
    public sealed class LocalizationLiveTests : OptionalPackageTestBase
    {
        protected override string ProbeSkill => "localization:check";
        private const string Collection = "UnitySkills Translation Probe";
        private const string First = "x-unityskills-1";
        private const string Second = "x-unityskills-2";
        private const string AddressablesConfig = "com.unity.addressableassets";
        private const string AddressablesFolder = "Assets/AddressableAssetsData";
        private const string UnrelatedAsset = AddressablesFolder + "/Unrelated.anim";
        private Type Settings => PackageType("UnityEditor.Localization.LocalizationEditorSettings");

        private static JObject CallAddLocale(string code)
        {
            EnsureProbeFolder();
            return Run("localization:locales", new JObject
            {
                ["mode"] = "add", ["locale"] = code, ["assetPath"] = $"{ProbeFolder}/{code}.asset"
            });
        }

        private static JObject AddLocale(string code) => Ok(CallAddLocale(code));

        private Object PrepareCollection()
        {
            AddLocale(First);
            AddLocale(Second);
            return (Object)Settings.GetMethod("CreateStringTableCollection", new[] { typeof(string), typeof(string) })
                .Invoke(null, new object[] { Collection, ProbeFolder });
        }

        [TearDown]
        public void RemoveTestLocales()
        {
            var type = PackageType("UnityEngine.Localization.Locale");
            var remove = Settings.GetMethod("RemoveLocale", new[] { type, typeof(bool) });
            var locales = ((IEnumerable)Settings.GetMethod("GetLocales").Invoke(null, null)).Cast<Object>().ToArray();
            foreach (var locale in locales)
            {
                string path = AssetDatabase.GetAssetPath(locale);
                if (!string.IsNullOrEmpty(path) && path.StartsWith(ProbeFolder + "/", StringComparison.OrdinalIgnoreCase))
                    remove.Invoke(null, new object[] { locale, false });
            }
        }

        [Test]
        public void LocaleIsRegisteredAtItsAssetPath()
        {
            var result = AddLocale(First);
            var locale = result["locales"].Single(entry => (string)entry["code"] == First);
            Assert.That((string)locale["assetPath"], Is.EqualTo($"{ProbeFolder}/{First}.asset"));
        }

        [Test]
        public void AddLocale_AutoCreatesMissingParentFolders()
        {
            WithIsolatedWorkflow(root =>
            {
                string nestedPath = $"{ProbeFolder}/Nested/Locales/{First}.asset";
                Assert.That(AssetDatabase.IsValidFolder($"{ProbeFolder}/Nested"), Is.False);

                var result = Ok(Run("localization:locales", new JObject
                {
                    ["mode"] = "add",
                    ["locale"] = First,
                    ["assetPath"] = nestedPath
                }));

                Assert.That(AssetDatabase.IsValidFolder($"{ProbeFolder}/Nested/Locales"), Is.True);
                var locale = result["locales"].Single(entry => (string)entry["code"] == First);
                Assert.That((string)locale["assetPath"], Is.EqualTo(nestedPath));

                var step = WorkflowManager.History.tasks.Last();
                WorkflowManager.OverrideRootForTests(root);
                AssertRestored(WorkflowManager.UndoTask(step.id));
                Assert.That(AssetDatabase.LoadMainAssetAtPath(nestedPath), Is.Null);
                Assert.That(AssetDatabase.IsValidFolder($"{ProbeFolder}/Nested"), Is.False);
            });
        }

        [TestCase(false), TestCase(true), Order(0)]
        public void UndoAndRedoFirstLocaleRestoresAddressablesBootstrap(bool existingFolder)
        {
            RequireAddressablesNotConfigured();
            WithIsolatedWorkflow(root =>
            {
                try
                {
                    if (existingFolder)
                    {
                        AssetDatabase.CreateFolder("Assets", "AddressableAssetsData");
                        AssetDatabase.CreateAsset(new AnimationClip { frameRate = 37f }, UnrelatedAsset);
                    }
                    var original = existingFolder ? AddressablesAssets() : Array.Empty<string>();
                    AddLocale(First);
                    var step = WorkflowManager.History.tasks.Last();
                    var paths = AddressablesAssets();
                    var files = Directory.EnumerateFiles(AddressablesFolder, "*.asset", SearchOption.AllDirectories)
                        .ToDictionary(path => path, File.ReadAllBytes);
                    var localePath = $"{ProbeFolder}/{First}.asset";
                    string localeId = AssetDatabase.AssetPathToGUID(localePath);
                    Assert.That(EditorBuildSettings.TryGetConfigObject(AddressablesConfig, out Object originalConfig), Is.True);
                    string configId = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(originalConfig));
                    Assert.That(paths.Length, Is.GreaterThan(3));
                    Assert.That(NativeLocaleCodes(), Does.Contain(First));

                    WorkflowManager.OverrideRootForTests(root);
                    AssertRestored(WorkflowManager.UndoTask(step.id));
                    Assert.That(AssetDatabase.LoadMainAssetAtPath(localePath), Is.Null);
                    Assert.That(Directory.Exists(AddressablesFolder), Is.EqualTo(existingFolder));
                    if (existingFolder)
                    {
                        Assert.That(AddressablesAssets(), Is.EquivalentTo(original));
                        Assert.That(AssetDatabase.LoadAssetAtPath<AnimationClip>(UnrelatedAsset).frameRate, Is.EqualTo(37f));
                    }
                    Assert.That(EditorBuildSettings.TryGetConfigObject(AddressablesConfig, out Object _), Is.False);
                    Assert.That(NativeLocaleCodes(), Does.Not.Contain(First));

                    WorkflowManager.OverrideRootForTests(root);
                    LocaleRestoreObserver.LocalePath = localePath;
                    LocaleRestoreObserver.ConfigGuidAtImport = null;
                    try
                    {
                        AssertRestored(WorkflowManager.RedoTask(step.id));
                    }
                    finally { LocaleRestoreObserver.LocalePath = null; }
                    Assert.That(AddressablesAssets(), Is.EquivalentTo(paths));
                    foreach (var file in files)
                        Assert.That(File.ReadAllBytes(file.Key), Is.EqualTo(file.Value), file.Key);
                    if (existingFolder)
                        Assert.That(AssetDatabase.LoadAssetAtPath<AnimationClip>(UnrelatedAsset).frameRate, Is.EqualTo(37f));
                    Assert.That(AssetDatabase.AssetPathToGUID(localePath), Is.EqualTo(localeId));
                    Assert.That(EditorBuildSettings.TryGetConfigObject(AddressablesConfig, out Object _), Is.True);
                    Assert.That(LocaleRestoreObserver.ConfigGuidAtImport, Is.EqualTo(configId));
                    Assert.That(NativeLocaleCodes(), Does.Contain(First));
                    AssertRestored(WorkflowManager.UndoTask(step.id));
                }
                finally { RemoveBootstrap(); }
            });
        }

        private sealed class LocaleRestoreObserver : AssetPostprocessor
        {
            public static string LocalePath;
            public static string ConfigGuidAtImport;

            [UnityEditor.Callbacks.RunBeforePackage("com.unity.localization")]
            private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
                string[] movedAssets, string[] movedFromAssetPaths)
            {
                if (ImportWorkerGate.IsWorkerProcess) return;
                if (LocalePath == null || ConfigGuidAtImport != null || !importedAssets.Contains(LocalePath))
                    return;
                ConfigGuidAtImport = EditorBuildSettings.TryGetConfigObject(AddressablesConfig, out Object config)
                    ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(config))
                    : "";
            }
        }

        [TestCase(false), TestCase(true), Order(1)]
        public void FailedLocaleRestoresAssetsAndConfig(bool initialized)
        {
            RequireAddressablesNotConfigured();
            WithIsolatedWorkflow(root =>
            {
                if (initialized)
                    AddLocale(First);
                string requested = initialized ? Second : First;
                var paths = initialized ? AddressablesAssets() : Array.Empty<string>();
                var originalLocales = NativeLocaleCodes();
                EditorBuildSettings.TryGetConfigObject(AddressablesConfig, out Object originalConfig);
                var current = PackageType("UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject")
                    .GetProperty("Settings").GetValue(null);
                var getLabels = current?.GetType().GetMethod("GetLabels");
                var originalLabels = (getLabels?.Invoke(current, null) as IEnumerable)?.Cast<string>().ToArray();
                var addLabel = current?.GetType().GetMethod("AddLabel", new[] { typeof(string), typeof(bool) });
                var events = Settings.GetProperty("EditorEvents").GetValue(null);
                var added = events.GetType().GetEvent("LocaleAdded");
                var remove = Settings.GetMethod("RemoveLocale", new[] { PackageType("UnityEngine.Localization.Locale"), typeof(bool) });
                // Unity 2022's Locale importer can register the asset before the skill calls AddLocale explicitly.
                // Cancel either registration so the project's native read-back cannot report success.
                Action<Object> reject = locale =>
                {
                    addLabel?.Invoke(current, new object[] { "UnitySkillsFailedRegistration", false });
                    remove.Invoke(null, new object[] { locale, false });
                };
                var callback = Delegate.CreateDelegate(added.EventHandlerType, reject.Target, reject.Method);
                added.AddEventHandler(events, callback);
                try
                {
                    var response = CallAddLocale(requested);
                    AssertError(response);
                    Assert.That((string)response["error"], Does.Contain("could not register Locale"));
                    Assert.That(AssetDatabase.LoadMainAssetAtPath($"{ProbeFolder}/{requested}.asset"), Is.Null);
                    Assert.That(Directory.Exists(AddressablesFolder), Is.EqualTo(initialized));
                    EditorBuildSettings.TryGetConfigObject(AddressablesConfig, out Object restoredConfig);
                    Assert.That(restoredConfig, Is.EqualTo(originalConfig));
                    Assert.That(NativeLocaleCodes(), Is.EquivalentTo(originalLocales));
                    Assert.That(WorkflowManager.History.tasks.Count, Is.EqualTo(initialized ? 1 : 0));
                    if (initialized)
                    {
                        Assert.That(AddressablesAssets(), Is.EquivalentTo(paths));
                        Assert.That((IEnumerable)getLabels.Invoke(current, null), Is.EquivalentTo(originalLabels));
                    }
                }
                finally
                {
                    added.RemoveEventHandler(events, callback);
                    RemoveBootstrap();
                }
            });
        }

        [Test]
        public void UndoAndRedoWithExistingLocaleGroupKeepsItsOtherEntries()
        {
            WithIsolatedWorkflow(root =>
            {
                AddLocale(First);
                var existing = NativeLocaleCodes();
                AddLocale(Second);
                var step = WorkflowManager.History.tasks.Last();
                Assert.That(step.snapshots.Count(snapshot => snapshot.typeName == "AddressableAssetGroup"), Is.EqualTo(1));
                Assert.That(step.snapshots.Any(snapshot => snapshot.type == SnapshotType.Setting), Is.False);
                Assert.That(NativeLocaleCodes(), Is.EquivalentTo(existing.Append(Second)));

                WorkflowManager.OverrideRootForTests(root);
                AssertRestored(WorkflowManager.UndoTask(step.id));
                Assert.That(NativeLocaleCodes(), Is.EquivalentTo(existing));

                WorkflowManager.OverrideRootForTests(root);
                AssertRestored(WorkflowManager.RedoTask(step.id));
                Assert.That(NativeLocaleCodes(), Is.EquivalentTo(existing.Append(Second)));
            });
        }

        private string[] NativeLocaleCodes() =>
            ((IEnumerable)Settings.GetMethod("GetLocales").Invoke(null, null)).Cast<Object>()
                .Select(locale => (string)Member(Member(locale, "Identifier"), "Code")).ToArray();

        private static string[] AddressablesAssets()
        {
            var paths = AssetDatabase.FindAssets("", new[] { AddressablesFolder }).Select(AssetDatabase.GUIDToAssetPath);
            var folders = Directory.EnumerateDirectories(AddressablesFolder, "*", SearchOption.AllDirectories)
                .Select(path => path.Replace('\\', '/')).Append(AddressablesFolder);
            return paths.Concat(folders).Distinct().Select(path => AssetDatabase.AssetPathToGUID(path) + " " + path).ToArray();
        }

        private static void AssertRestored(TaskUndoResult result) =>
            Assert.That(result.success, Is.True, result.error ?? string.Join("\n", result.details.Select(detail => detail.error)));

        private static void RequireAddressablesNotConfigured()
        {
            if (Directory.Exists(AddressablesFolder) ||
                EditorBuildSettings.TryGetConfigObject(AddressablesConfig, out Object _) ||
                EditorBuildSettings.TryGetConfigObject("AddressableAssetSettings", out Object _))
                Assert.Ignore("This test requires a project without Addressables settings.");
        }

        private void RemoveBootstrap()
        {
            RemoveTestLocales();
            EditorBuildSettings.RemoveConfigObject(AddressablesConfig);
            if (AssetDatabase.IsValidFolder(AddressablesFolder))
                AssetDatabase.DeleteAsset(AddressablesFolder);
        }

        private static void WithIsolatedWorkflow(Action<string> run)
        {
            string root = Path.Combine(Path.GetTempPath(), "UnitySkillsLocalization_" + Guid.NewGuid().ToString("N"));
            WorkflowManager.OverrideRootForTests(root);
            try { run(root); }
            finally
            {
                WorkflowManager.OverrideRootForTests(null);
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        [Test]
        public void BatchWritesShareStableKeyAndCollectionIds()
        {
            var collection = PrepareCollection();
            var data = Member(collection, "SharedData");
            var guid = Member(data, "TableCollectionNameGuid");
            var request = new JObject
            {
                ["table"] = Collection,
                ["items"] = new JArray(
                    new JObject { ["locale"] = First, ["key"] = "greeting", ["value"] = "hello" },
                    new JObject { ["locale"] = Second, ["key"] = "greeting", ["value"] = "bonjour" })
            };
            var result = Ok(Run("localization:entry_set", request));
            Assert.That(result["entries"].Select(row => (long)row["keyId"]).Distinct().Count(), Is.EqualTo(1));
            Assert.That(Member(data, "TableCollectionNameGuid"), Is.EqualTo(guid));
            var translations = Ok(Run("localization:entry_get", new JObject { ["table"] = Collection, ["key"] = "greeting" }));
            Assert.That(translations["entries"].Where(row => (bool)row["exists"]).Select(row => (string)row["value"]),
                Is.EquivalentTo(new[] { "hello", "bonjour" }));
        }

        [Test]
        public void AuditAndTextBindingUseTheSameSharedKey()
        {
            PrepareCollection();
            Ok(Run("localization:entry_set", new JObject
            {
                ["table"] = Collection, ["key"] = "title", ["locale"] = First, ["value"] = "Title"
            }));
            var audit = Ok(Run("localization:audit_missing", new JObject { ["table"] = Collection }));
            Assert.That(audit["missing"].Any(row => (string)row["key"] == "title" && (string)row["locale"] == Second), Is.True);

            var go = new GameObject("Localized Text Probe", typeof(RectTransform));
            go.SetActive(false);
            go.AddComponent(PackageType("TMPro.TextMeshProUGUI"));
            var args = new JObject { ["table"] = Collection, ["key"] = "title", ["name"] = go.name };
            Ok(Run("localization:bind_tmp", args));
            Ok(Run("localization:bind_tmp", args));
            var listener = ComponentNamed(go, "LocalizeStringEvent");
            var evt = (UnityEvent<string>)Member(listener, "OnUpdateString");
            Assert.That(evt.GetPersistentEventCount(), Is.EqualTo(1));
            Assert.That(evt.GetPersistentTarget(0), Is.SameAs(ComponentNamed(go, "TextMeshProUGUI")));
            var localized = Member(listener, "StringReference");
            Assert.That(Member(Member(localized, "TableEntryReference"), "KeyId"), Is.GreaterThan(0L));
        }

        [Test]
        public void TableCreate_AutoCreatesParentFolder_AndSupportsEntrySetAndEntryGet()
        {
            if (NativeLocaleCodes().Length == 0)
            {
                var noLocales = Run("localization:table_create", new JObject
                {
                    ["tableName"] = Collection,
                    ["savePath"] = $"{ProbeFolder}/NoLocaleTables"
                });
                AssertError(noLocales);
                Assert.That((string)noLocales["errorCode"], Is.EqualTo("SEMANTIC_INVALID"));
                Assert.That(noLocales.ToString(), Does.Contain("localization:locales"));
            }

            AddLocale(First);
            AddLocale(Second);

            string tablesFolder = $"{ProbeFolder}/Nested/Tables";
            Assert.That(AssetDatabase.IsValidFolder(tablesFolder), Is.False);

            var created = Ok(Run("localization:table_create", new JObject
            {
                ["tableName"] = Collection,
                ["savePath"] = tablesFolder,
                ["localeCodes"] = new JArray(First, Second)
            }));

            Assert.That(AssetDatabase.IsValidFolder(tablesFolder), Is.True);
            Assert.That((bool)created["created"], Is.True);
            Assert.That((int)created["entryCount"], Is.EqualTo(0));
            Assert.That((string)created["tableName"], Is.EqualTo(Collection));
            Assert.That((string)created["guid"], Is.Not.Null.And.Not.Empty);
            Assert.That((string)created["assetPath"], Does.StartWith(tablesFolder + "/"));
            Assert.That((string)created["sharedDataPath"], Does.StartWith(tablesFolder + "/"));
            Assert.That(created["locales"].Select(row => (string)row["locale"]), Is.EquivalentTo(new[] { First, Second }));

            Ok(Run("localization:entry_set", new JObject
            {
                ["table"] = Collection,
                ["locale"] = First,
                ["key"] = "welcome",
                ["value"] = "Hello"
            }));

            var read = Ok(Run("localization:entry_get", new JObject
            {
                ["table"] = Collection,
                ["key"] = "welcome",
                ["locale"] = First
            }));
            Assert.That((string)read["entries"].Single()["value"], Is.EqualTo("Hello"));
            Assert.That((bool)read["entries"].Single()["exists"], Is.True);
        }

        [Test]
        public void TableCreate_DefaultsToAllProjectLocales_WhenLocaleCodesOmitted()
        {
            AddLocale(First);
            AddLocale(Second);
            var expected = NativeLocaleCodes();

            var created = Ok(Run("localization:table_create", new JObject
            {
                ["tableName"] = Collection,
                ["savePath"] = $"{ProbeFolder}/DefaultLocaleTables"
            }));

            Assert.That(created["locales"].Select(row => (string)row["locale"]), Is.EquivalentTo(expected));
        }

        [Test]
        public void TableCreate_RejectsDuplicateCollectionName_AndUnknownLocaleCode()
        {
            AddLocale(First);

            Ok(Run("localization:table_create", new JObject
            {
                ["tableName"] = Collection,
                ["savePath"] = $"{ProbeFolder}/Tables"
            }));

            var duplicate = Run("localization:table_create", new JObject
            {
                ["tableName"] = Collection,
                ["savePath"] = $"{ProbeFolder}/Tables"
            });
            AssertSemanticInvalid(duplicate, "tableName");
            Assert.That((string)duplicate["error"], Does.Contain("already exists"));

            var unknownLocale = Run("localization:table_create", new JObject
            {
                ["tableName"] = Collection + " Secondary",
                ["savePath"] = $"{ProbeFolder}/Tables",
                ["localeCodes"] = new JArray("x-nonexistent-locale")
            });
            AssertSemanticInvalid(unknownLocale, "localeCodes");
        }
    }
}

// Producer:Betsy
