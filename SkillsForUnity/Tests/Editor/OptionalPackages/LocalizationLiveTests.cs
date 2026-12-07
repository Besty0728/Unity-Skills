using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;
using Object = UnityEngine.Object;

namespace UnitySkills.Tests.OptionalPackages
{
    public sealed class LocalizationLiveTests : OptionalPackageTestBase
    {
        protected override string ProbeSkill => "localization:check";
        private const string Collection = "UnitySkills Translation Probe";
        private const string First = "x-unityskills-1";
        private const string Second = "x-unityskills-2";
        private Type Settings => PackageType("UnityEditor.Localization.LocalizationEditorSettings");

        private JObject AddLocale(string code)
        {
            EnsureProbeFolder();
            return Ok(Run("localization:locales", new JObject
            {
                ["mode"] = "add", ["locale"] = code, ["assetPath"] = $"{ProbeFolder}/{code}.asset"
            }));
        }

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
            foreach (var code in new[] { First, Second })
            {
                var locale = AssetDatabase.LoadAssetAtPath($"{ProbeFolder}/{code}.asset", type);
                if (locale != null) Settings.GetMethod("RemoveLocale", new[] { type, typeof(bool) })
                    .Invoke(null, new object[] { locale, false });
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
    }
}

// Producer:Betsy
