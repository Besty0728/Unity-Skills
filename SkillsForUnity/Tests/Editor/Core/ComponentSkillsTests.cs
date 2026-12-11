using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnitySkills.Tests.Fixtures;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// End-to-end EditMode coverage for the consolidated <c>component</c> skill (all 9 actions,
    /// unified reflection + serialized get/set with auto-detect, copy + copy exact, atomic <c>items</c>
    /// batches, semantic <c>dryRun</c>/<c>plan</c>, <c>entityId</c>, and action-level governance).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SingleInstanceProbeComponent : MonoBehaviour { }

    public sealed class ComponentReadProbe : MonoBehaviour
    {
        public int sample = 12;
        public int Score => 34;
        private int PrivateScore => 56;

        public int UnrelatedReads;
        public int Unrelated => ++UnrelatedReads;
        public int this[int index] => index;
    }

    public sealed class ComponentSubtreeProbe : MonoBehaviour
    {
        [System.Serializable]
        public sealed class Branch
        {
            public string label = "visible";
            [HideInInspector] public int hiddenValue = 7;
        }

        public Branch _branch = new Branch();
        public Branch _branchSibling = new Branch();
        [HideInInspector] public Branch hiddenBranch = new Branch();
        public GameObject[] references;
    }

    [TestFixture]
    public class ComponentSkillsTests
    {
        private ModePreferenceSnapshot _modePreferences;
        private SurfaceProfileKind _savedProfile;

        [OneTimeSetUp]
        public void OneTimeSetUp() => _modePreferences = ModePreferenceSnapshot.Capture();

        [OneTimeTearDown]
        public void OneTimeTearDown() => _modePreferences.Restore();

        [SetUp]
        public void SetUp()
        {
            SkillsModeManager.ResetForTests();
            SkillsModeManager.ExistingInstallOverrideForTests = false;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            ConfirmationTokenService.RequireConfirmationOverrideForTests = false;
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
            GameObjectFinder.DrainResolutionNotes();
        }

        [TearDown]
        public void TearDown()
        {
            SkillsSurfaceProfile.Current = _savedProfile;
            ConfirmationTokenService.RequireConfirmationOverrideForTests = null;
            SkillsModeManager.ClearOneShotBypass();
            SkillsModeManager.ResetForTests();
            SkillsModeManager.ExistingInstallOverrideForTests = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
            GameObjectFinder.DrainResolutionNotes();
        }

        [Test]
        public void Add_And_Remove_SingleAndAtomicBatch()
        {
            var a = new GameObject("COMP_A");
            var b = new GameObject("COMP_B");
            GameObjectFinder.InvalidateCache();

            // Single add by entityId
            var addRes = Exec(new JObject { ["action"] = "add", ["entityId"] = Id(a), ["componentType"] = "Rigidbody" });
            Assert.That(addRes["status"]?.ToString(), Is.EqualTo("success"), addRes.ToString(Formatting.None));
            Assert.That(a.GetComponent<Rigidbody>(), Is.Not.Null);

            // A component explicitly marked DisallowMultipleComponent is not added twice.
            a.AddComponent<SingleInstanceProbeComponent>();
            var dupAdd = Exec(new JObject { ["action"] = "add", ["entityId"] = Id(a), ["componentType"] = typeof(SingleInstanceProbeComponent).FullName });
            Assert.That(dupAdd["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(dupAdd["result"]?["alreadyPresent"]?.Value<bool>(), Is.True);
            Assert.That(a.GetComponents<SingleInstanceProbeComponent>(), Has.Length.EqualTo(1));

            // Batch add
            var addBatch = Exec(new JObject
            {
                ["action"] = "add",
                ["items"] = new JArray
                {
                    new JObject { ["entityId"] = Id(a), ["componentType"] = "BoxCollider" },
                    new JObject { ["entityId"] = Id(b), ["componentType"] = "BoxCollider" }
                }
            });
            Assert.That(addBatch["status"]?.ToString(), Is.EqualTo("success"), addBatch.ToString(Formatting.None));
            Assert.That(a.GetComponent<BoxCollider>(), Is.Not.Null);
            Assert.That(b.GetComponent<BoxCollider>(), Is.Not.Null);

            // Single remove
            var remRes = Exec(new JObject { ["action"] = "remove", ["entityId"] = Id(a), ["componentType"] = "Rigidbody" });
            Assert.That(remRes["status"]?.ToString(), Is.EqualTo("success"), remRes.ToString(Formatting.None));
            Assert.That(a.GetComponent<Rigidbody>(), Is.Null);

            // Batch remove
            var remBatch = Exec(new JObject
            {
                ["action"] = "remove",
                ["items"] = new JArray
                {
                    new JObject { ["entityId"] = Id(a), ["componentType"] = "BoxCollider" },
                    new JObject { ["entityId"] = Id(b), ["componentType"] = "BoxCollider" }
                }
            });
            Assert.That(remBatch["status"]?.ToString(), Is.EqualTo("success"), remBatch.ToString(Formatting.None));
            Assert.That(a.GetComponent<BoxCollider>(), Is.Null);
            Assert.That(b.GetComponent<BoxCollider>(), Is.Null);
        }

        [Test]
        public void List_And_Get_MergeListReflectionAndSerialized()
        {
            var go = new GameObject("COMP_Read");
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 4.5f;
            var box = go.AddComponent<BoxCollider>();
            box.enabled = false;
            GameObjectFinder.InvalidateCache();

            // Explicit list action
            var listRes = Exec(new JObject { ["action"] = "list", ["entityId"] = Id(go), ["includeProperties"] = true });
            Assert.That(listRes["status"]?.ToString(), Is.EqualTo("success"), listRes.ToString(Formatting.None));
            var comps = (JArray)listRes["result"]?["components"];
            Assert.That(comps.Any(c => c["type"]?.ToString() == "BoxCollider" && c["enabled"]?.Value<bool>() == false), Is.True);

            // get without componentType falls back to listing components
            var getList = Exec(new JObject { ["action"] = "get", ["entityId"] = Id(go) });
            Assert.That(getList["status"]?.ToString(), Is.EqualTo("success"), getList.ToString(Formatting.None));
            Assert.That(getList["result"]?["componentCount"]?.Value<int>(), Is.GreaterThanOrEqualTo(3));

            // get with serialized=false (reflection C# properties)
            var getProps = Exec(new JObject { ["action"] = "get", ["entityId"] = Id(go), ["componentType"] = "Rigidbody" });
            Assert.That(getProps["status"]?.ToString(), Is.EqualTo("success"), getProps.ToString(Formatting.None));
            var props = (JArray)getProps["result"]?["properties"];
            Assert.That(props.Any(p => p["name"]?.ToString() == "mass" && p["value"]?.ToString() == "4.5"), Is.True);

            // get with serialized=true (SerializedProperties)
            var getSer = Exec(new JObject
            {
                ["action"] = "get",
                ["entityId"] = Id(go),
                ["componentType"] = "Rigidbody",
                ["serialized"] = true,
                ["includeHidden"] = false
            });
            Assert.That(getSer["status"]?.ToString(), Is.EqualTo("success"), getSer.ToString(Formatting.None));
            var serProps = (JArray)getSer["result"]?["properties"];
            Assert.That(serProps.Any(p => p["propertyPath"]?.ToString() == "m_Mass"), Is.True);
        }

        [TestCase("score", "Score", "properties", "fields", "34")]
        [TestCase("sample", "sample", "fields", "properties", "12")]
        public void GetPropertyName_ReadsOneMemberWithoutCallingUnrelatedGetters(
            string selector, string member, string collection, string emptyCollection, string expected)
        {
            var go = new GameObject("COMP_SelectReflect");
            var probe = go.AddComponent<ComponentReadProbe>();
            GameObjectFinder.InvalidateCache();
            var args = new JObject { ["action"] = "get", ["entityId"] = Id(go), ["componentType"] = nameof(ComponentReadProbe) };
            var entireList = (JArray)Exec(args)["result"][collection];
            var expectedEntry = entireList.Single(p => p.Value<string>("name") == member);
            Assert.That(probe.UnrelatedReads, Is.EqualTo(1));

            args["propertyName"] = selector;
            var selected = Exec(args);
            Assert.That(selected.Value<string>("status"), Is.EqualTo("success"), selected.ToString());
            var result = selected["result"];
            Assert.That((JArray)result[emptyCollection], Is.Empty);
            Assert.That((JArray)result[collection], Has.Count.EqualTo(1));
            Assert.That(JToken.DeepEquals(result[collection][0], expectedEntry), Is.True, selected.ToString());
            Assert.That(result[collection][0].Value<string>("value"), Is.EqualTo(expected));
            Assert.That(probe.UnrelatedReads, Is.EqualTo(1));
        }

        [TestCase("settings.speed", "2")]
        [TestCase("values.Array.data[1]", "2")]
        [TestCase("target", null)]
        public void GetPropertyPath_UsesTheMatchingInspectorEntry(string selector, string expectedValue)
        {
            var go = new GameObject("COMP_SelectSerialized");
            go.AddComponent<PrefabAssetProbe>().target = go;
            GameObjectFinder.InvalidateCache();
            var args = new JObject { ["action"] = "get", ["entityId"] = Id(go), ["componentType"] = nameof(PrefabAssetProbe),
                ["serialized"] = true };
            var entireList = (JArray)Exec(args)["result"]["properties"];
            var expectedEntry = entireList.Single(p => p.Value<string>("propertyPath") == selector);

            args.Remove("serialized");
            args["propertyPath"] = selector;
            args["limit"] = 1;
            args["includeChildren"] = false;
            var selected = Exec(args);
            Assert.That(selected.Value<string>("status"), Is.EqualTo("success"), selected.ToString());
            var properties = (JArray)selected["result"]["properties"];
            Assert.That(properties, Has.Count.EqualTo(1));
            Assert.That(JToken.DeepEquals(properties[0], expectedEntry), Is.True, selected.ToString());
            if (expectedValue == null)
                Assert.That(properties[0].Value<string>("referenceState"), Is.EqualTo("assigned"));
            else
                Assert.That(properties[0].Value<string>("value"), Is.EqualTo(expectedValue));
        }

        [Test]
        public void GetPropertyPath_ExpandsOnlyWhenRequested()
        {
            var go = new GameObject("COMP_ExpandSerialized", typeof(PrefabAssetProbe));
            GameObjectFinder.InvalidateCache();
            var args = new JObject { ["action"] = "get", ["entityId"] = Id(go), ["componentType"] = nameof(PrefabAssetProbe),
                ["serialized"] = true };

            var full = ReadSerializedProperties(args);
            var expected = full.Where(p => p.Value<string>("propertyPath") == "settings" ||
                p.Value<string>("propertyPath") == "settings.speed").ToArray();
            Assert.That(expected.Select(p => p.Value<string>("propertyPath")), Is.EqualTo(new[] { "settings", "settings.speed" }));

            args["includeChildren"] = false;
            Assert.That(ReadSerializedProperties(args).Select(p => p.Value<string>("propertyPath")),
                Does.Contain("settings").And.Not.Contain("settings.speed"));

            args.Remove("serialized");
            args["propertyPath"] = "settings";
            Assert.That(JToken.DeepEquals(ReadSerializedProperties(args), new JArray(expected[0])), Is.True);
            args.Remove("includeChildren");
            Assert.That(JToken.DeepEquals(ReadSerializedProperties(args), new JArray(expected[0])), Is.True);

            args["includeChildren"] = true;
            Assert.That(JToken.DeepEquals(ReadSerializedProperties(args), new JArray(expected)), Is.True);
        }

        [Test]
        public void GetPropertyPath_LimitsArrayExpansionAndKeepsReferenceStates()
        {
            var go = new GameObject("COMP_ExpandArray", typeof(ComponentSubtreeProbe));
            var deleted = new GameObject("COMP_DeletedReference");
            var probe = go.GetComponent<ComponentSubtreeProbe>();
            probe.references = new GameObject[4096];
            probe.references[0] = go;
            probe.references[2] = deleted;
            Object.DestroyImmediate(deleted);
            GameObjectFinder.InvalidateCache();

            var args = new JObject { ["action"] = "get", ["entityId"] = Id(go), ["componentType"] = nameof(ComponentSubtreeProbe),
                ["propertyPath"] = "references", ["includeChildren"] = true, ["limit"] = 5 };

            var properties = ReadSerializedProperties(args);
            Assert.That(properties.Select(p => p.Value<string>("propertyPath")), Is.EqualTo(new[]
            {
                "references", "references.Array.size", "references.Array.data[0]", "references.Array.data[1]", "references.Array.data[2]"
            }));
            Assert.That(properties[1].Value<string>("value"), Is.EqualTo("4096"));
            Assert.That(properties.Select(p => p.Value<string>("referenceState")),
                Is.EqualTo(new[] { null, null, "assigned", "none", "missing" }));

            args["limit"] = 0;
            Assert.That(JToken.DeepEquals(ReadSerializedProperties(args), new JArray(properties[0])), Is.True);

            args.Remove("limit");
            args["propertyPath"] = "references.Array.data[0]";
            args["includeHidden"] = true;
            Assert.That(JToken.DeepEquals(ReadSerializedProperties(args), new JArray(properties[2])), Is.True);
        }

        [Test]
        public void GetPropertyPath_ExpandsTheResolvedPathAndRespectsInspectorVisibility()
        {
            var go = new GameObject("COMP_ExpandHidden", typeof(ComponentSubtreeProbe));
            GameObjectFinder.InvalidateCache();
            var args = new JObject { ["action"] = "get", ["entityId"] = Id(go), ["componentType"] = nameof(ComponentSubtreeProbe),
                ["propertyPath"] = "branch", ["includeChildren"] = true };

            Assert.That(ReadSerializedProperties(args).Select(p => p.Value<string>("propertyPath")),
                Is.EqualTo(new[] { "_branch", "_branch.label" }));
            args["includeHidden"] = true;
            Assert.That(ReadSerializedProperties(args).Select(p => p.Value<string>("propertyPath")),
                Is.EqualTo(new[] { "_branch", "_branch.label", "_branch.hiddenValue" }));

            args["propertyPath"] = "hiddenBranch";
            args["includeHidden"] = false;
            AssertReadError(args, "SEMANTIC_INVALID");
            args["includeHidden"] = true;
            Assert.That(ReadSerializedProperties(args).Select(p => p.Value<string>("propertyPath")),
                Is.EqualTo(new[] { "hiddenBranch", "hiddenBranch.label", "hiddenBranch.hiddenValue" }));
        }

        [Test]
        public void GetSelectors_RespectVisibilityAndReadOnlyPermissions()
        {
            var go = new GameObject("COMP_SelectVisibility", typeof(Rigidbody), typeof(HingeJoint), typeof(ComponentReadProbe));
            var connected = new GameObject("COMP_SelectConnected", typeof(Rigidbody));
            go.GetComponent<HingeJoint>().connectedBody = connected.GetComponent<Rigidbody>();
            GameObjectFinder.InvalidateCache();
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Approval;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;
            var args = new JObject { ["action"] = "get", ["entityId"] = Id(go), ["componentType"] = nameof(ComponentReadProbe),
                ["propertyName"] = "PrivateScore" };
            var fix = AssertReadError(args, "SEMANTIC_INVALID")["suggestedFixes"][0];
            Assert.That(fix.Value<string>("skill"), Is.EqualTo("component"));
            Assert.That(fix.Value<string>("reason"), Does.Contain("propertyPath").And.Contain("includePrivate:true"));
            args["includePrivate"] = true;
            Assert.That(Exec(args)["result"]["properties"][0].Value<string>("value"), Is.EqualTo("56"));
            args["propertyName"] = "Item";
            AssertReadError(args, "SEMANTIC_INVALID");

            args.Remove("propertyName");
            args.Remove("includePrivate");
            args["componentType"] = nameof(HingeJoint);
            args["propertyPath"] = "m_ConnectedBody";
            var hidden = AssertReadError(args, "SEMANTIC_INVALID");
            Assert.That(hidden["suggestedFixes"][0].Value<string>("reason"), Does.Contain("includeHidden:true"));
            args["includeHidden"] = true;
            var selected = Exec(args);
            Assert.That(selected.Value<string>("status"), Is.EqualTo("success"), selected.ToString());
            var properties = (JArray)selected["result"]["properties"];
            Assert.That(properties, Has.Count.EqualTo(1));
            Assert.That(properties[0].Value<string>("referenceState"), Is.EqualTo("assigned"));
        }

        [Test]
        public void GetMissingArrayElement_IdentifiesTheCorrespondingSizePath()
        {
            var go = new GameObject("COMP_SelectArray", typeof(PrefabAssetProbe));
            var args = new JObject { ["action"] = "get", ["entityId"] = Id(go), ["componentType"] = nameof(PrefabAssetProbe),
                ["propertyPath"] = "values.Array.data[10]", ["includeChildren"] = true };
            var response = AssertReadError(args, "SEMANTIC_INVALID");
            Assert.That(response["suggestedFixes"][0].Value<string>("reason"), Does.Contain("values.Array.size"));
        }

        [Test]
        public void GetSelectors_ArePublishedAndRequireAComponentAndTarget()
        {
            var schema = JObject.Parse(SkillRouter.GetFilteredSchema("?names=component&action=get&wire=v2"));
            var get = schema["skills"][0]["actions"]["get"];
            Assert.That(get["params"]["propertyName"], Is.Not.Null, schema.ToString());
            Assert.That(get["params"]["propertyPath"], Is.Not.Null, schema.ToString());
            Assert.That(get["params"]["includeChildren"]?.Value<string>("type"), Is.EqualTo("boolean"), schema.ToString());
            Assert.That(get.Value<string>("mode"), Is.EqualTo("SemiAuto"));

            var go = new GameObject("COMP_SelectError");
            GameObjectFinder.InvalidateCache();
            var args = new JObject { ["action"] = "get", ["entityId"] = Id(go), ["propertyName"] = "localPosition" };
            AssertReadError(args, "MISSING_PARAM");
            args["componentType"] = nameof(Transform);
            args["propertyPath"] = "m_LocalPosition";
            AssertReadError(args, "SEMANTIC_INVALID");
            args.Remove("propertyName");
            args["propertyPath"] = "";
            AssertReadError(args, "MISSING_PARAM");
            args.Remove("propertyPath");
            args["propertyName"] = "";
            AssertReadError(args, "MISSING_PARAM");
            args.Remove("propertyName");
            args["propertyPath"] = "m_LocalPosition";
            args["componentType"] = nameof(Camera);
            Assert.That(Exec(args).Value<string>("errorCode"), Is.EqualTo("TARGET_NOT_FOUND"));
            args["componentType"] = nameof(Transform);
            args.Remove("entityId");
            args["name"] = "COMP_SelectDoesNotExist";
            Assert.That(Exec(args).Value<string>("errorCode"), Is.EqualTo("TARGET_NOT_FOUND"));
        }

        [Test]
        public void Set_Reflection_Serialized_AutoDetect_References_AndAtomicBatch()
        {
            var go = new GameObject("COMP_Set");
            var rb = go.AddComponent<Rigidbody>();
            var probe = go.AddComponent<PrefabAssetProbe>();
            var refTarget = new GameObject("COMP_RefTarget");
            GameObjectFinder.InvalidateCache();

            // 1. Reflection C# member name
            var setMass = Exec(new JObject
            {
                ["action"] = "set",
                ["entityId"] = Id(go),
                ["componentType"] = "Rigidbody",
                ["propertyName"] = "mass",
                ["value"] = "7.25"
            });
            Assert.That(setMass["status"]?.ToString(), Is.EqualTo("success"), setMass.ToString(Formatting.None));
            Assert.That(rb.mass, Is.EqualTo(7.25f).Within(1e-3f));

            // 2. Auto-detect SerializedProperty via propertyName (m_Mass & nested path)
            var autoSer = Exec(new JObject
            {
                ["action"] = "set",
                ["entityId"] = Id(go),
                ["componentType"] = "Rigidbody",
                ["propertyName"] = "m_Mass",
                ["value"] = "9.5"
            });
            Assert.That(autoSer["status"]?.ToString(), Is.EqualTo("success"), autoSer.ToString(Formatting.None));
            Assert.That(rb.mass, Is.EqualTo(9.5f).Within(1e-3f));

            var autoNested = Exec(new JObject
            {
                ["action"] = "set",
                ["entityId"] = Id(go),
                ["componentType"] = nameof(PrefabAssetProbe),
                ["propertyName"] = "settings.speed",
                ["value"] = "12.5"
            });
            Assert.That(autoNested["status"]?.ToString(), Is.EqualTo("success"), autoNested.ToString(Formatting.None));
            Assert.That(probe.settings.speed, Is.EqualTo(12.5f).Within(1e-3f));

            // 3. Explicit serialized=true + propertyPath + scene referenceEntityId
            var expSer = Exec(new JObject
            {
                ["action"] = "set",
                ["entityId"] = Id(go),
                ["componentType"] = nameof(PrefabAssetProbe),
                ["propertyPath"] = "target",
                ["serialized"] = true,
                ["referenceEntityId"] = Id(refTarget),
                ["objectType"] = "GameObject"
            });
            Assert.That(expSer["status"]?.ToString(), Is.EqualTo("success"), expSer.ToString(Formatting.None));
            Assert.That(probe.target, Is.EqualTo(refTarget));

            // 4. Atomic batch mixing reflection + serialized items
            var batchSet = Exec(new JObject
            {
                ["action"] = "set",
                ["items"] = new JArray
                {
                    new JObject { ["entityId"] = Id(go), ["componentType"] = "Rigidbody", ["propertyName"] = "useGravity", ["value"] = false },
                    new JObject { ["entityId"] = Id(go), ["componentType"] = nameof(PrefabAssetProbe), ["propertyPath"] = "values.Array.data[0]", ["serialized"] = true, ["value"] = "42" }
                }
            });
            Assert.That(batchSet["status"]?.ToString(), Is.EqualTo("success"), batchSet.ToString(Formatting.None));
            Assert.That(rb.useGravity, Is.False);
            Assert.That(probe.values[0], Is.EqualTo(42));
        }

        [Test]
        public void SetBatch_ValidatesArrayResizesInItemOrderWithoutMutatingDuringPreview()
        {
            var first = new GameObject("COMP_ArrayFirst");
            var second = new GameObject("COMP_ArraySecond");
            var probe = first.AddComponent<PrefabAssetProbe>();
            second.AddComponent<PrefabAssetProbe>();
            GameObjectFinder.InvalidateCache();

            JObject Item(GameObject go, string property, object value) => new JObject
            {
                ["entityId"] = Id(go), ["componentType"] = nameof(PrefabAssetProbe),
                ["serialized"] = true, ["propertyPath"] = property, ["value"] = JToken.FromObject(value)
            };

            var resizeThenSet = new JObject
            {
                ["action"] = "set", ["items"] = new JArray
                {
                    Item(first, "values.Array.size", 4),
                    Item(first, "values.Array.data[3]", 42)
                }
            };
            var dry = DryRun(resizeThenSet);
            Assert.That(dry["valid"]?.Value<bool>(), Is.True, dry.ToString(Formatting.None));
            Assert.That(probe.values, Has.Length.EqualTo(2), "Preview must not resize the live array.");
            var result = Exec(resizeThenSet);
            Assert.That(result["status"]?.ToString(), Is.EqualTo("success"), result.ToString(Formatting.None));
            Assert.That(probe.values, Has.Length.EqualTo(4));
            Assert.That(probe.values[3], Is.EqualTo(42));

            var otherTarget = new JObject
            {
                ["action"] = "set", ["items"] = new JArray
                {
                    Item(second, "values.Array.size", 5),
                    Item(first, "values.Array.data[4]", 7)
                }
            };
            Assert.That(DryRun(otherTarget)["valid"]?.Value<bool>(), Is.False,
                "A resize on another component must not make this index valid.");

            var shrinkThenSet = new JObject
            {
                ["action"] = "set", ["items"] = new JArray
                {
                    Item(first, "values.Array.size", 1),
                    Item(first, "values.Array.data[1]", 7)
                }
            };
            Assert.That(DryRun(shrinkThenSet)["valid"]?.Value<bool>(), Is.False,
                "An earlier shrink makes the later index invalid.");
            Assert.That(probe.values, Has.Length.EqualTo(4));
        }

        [Test]
        public void Copy_StandardAndExact_AndSetEnabled_SingleAndBatch()
        {
            var src = new GameObject("COMP_Src");
            var dst = new GameObject("COMP_Dst");
            var box = src.AddComponent<BoxCollider>();
            box.center = new Vector3(1f, 2f, 3f);
            box.size = new Vector3(4f, 5f, 6f);
            box.isTrigger = true;
            var audio = src.AddComponent<AudioSource>();
            GameObjectFinder.InvalidateCache();

            // Standard copy
            var copyRes = Exec(new JObject
            {
                ["action"] = "copy",
                ["sourceEntityId"] = Id(src),
                ["targetEntityId"] = Id(dst),
                ["componentType"] = "BoxCollider"
            });
            Assert.That(copyRes["status"]?.ToString(), Is.EqualTo("success"), copyRes.ToString(Formatting.None));
            Assert.That(copyRes["result"]?["pasted"]?.Value<bool>(), Is.True);
            var dstBox = dst.GetComponent<BoxCollider>();
            Assert.That(dstBox, Is.Not.Null);
            Assert.That(dstBox.size, Is.EqualTo(new Vector3(4f, 5f, 6f)));

            // Exact copy with field-by-field verification
            var exactDst = new GameObject("COMP_DstExact");
            GameObjectFinder.InvalidateCache();
            var copyExact = Exec(new JObject
            {
                ["action"] = "copy",
                ["sourceEntityId"] = Id(src),
                ["targetEntityId"] = Id(exactDst),
                ["componentType"] = "BoxCollider",
                ["exact"] = true
            });
            Assert.That(copyExact["status"]?.ToString(), Is.EqualTo("success"), copyExact.ToString(Formatting.None));
            Assert.That(copyExact["result"]?["verified"]?.Value<bool>(), Is.True);
            Assert.That(copyExact["result"]?["mismatchCount"]?.Value<int>(), Is.EqualTo(0));

            // set_enabled single + batch
            var enRes = Exec(new JObject
            {
                ["action"] = "set_enabled",
                ["entityId"] = Id(src),
                ["componentType"] = "AudioSource",
                ["enabled"] = false
            });
            Assert.That(enRes["status"]?.ToString(), Is.EqualTo("success"), enRes.ToString(Formatting.None));
            Assert.That(audio.enabled, Is.False);
            Assert.That(enRes["result"]?["isActiveAndEnabled"]?.Value<bool>(), Is.False);

            var enBatch = Exec(new JObject
            {
                ["action"] = "set_enabled",
                ["items"] = new JArray
                {
                    new JObject { ["entityId"] = Id(src), ["componentType"] = "AudioSource", ["enabled"] = true },
                    new JObject { ["entityId"] = Id(dst), ["componentType"] = "BoxCollider", ["enabled"] = false }
                }
            });
            Assert.That(enBatch["status"]?.ToString(), Is.EqualTo("success"), enBatch.ToString(Formatting.None));
            Assert.That(audio.enabled, Is.True);
            Assert.That(dstBox.enabled, Is.False);
        }

        [Test]
        public void GetMethods_And_InvokeDryRun_SingleAndBatch()
        {
            // get_methods static (single + batch)
            var methodsRes = Exec(new JObject
            {
                ["action"] = "get_methods",
                ["componentType"] = "System.Math",
                ["isStatic"] = true,
                ["methodName"] = "Abs"
            });
            Assert.That(methodsRes["status"]?.ToString(), Is.EqualTo("success"), methodsRes.ToString(Formatting.None));
            Assert.That(((JArray)methodsRes["result"]?["methods"]).Count, Is.GreaterThan(0));

            var methodsBatch = Exec(new JObject
            {
                ["action"] = "get_methods",
                ["items"] = new JArray
                {
                    new JObject { ["componentType"] = "System.Math", ["isStatic"] = true, ["methodName"] = "Max" }
                }
            });
            Assert.That(methodsBatch["status"]?.ToString(), Is.EqualTo("success"), methodsBatch.ToString(Formatting.None));

            // invoke dryRun in edit mode produces semantic runtimePreview
            var invokeDry = Plan(new JObject
            {
                ["action"] = "invoke",
                ["componentType"] = "System.Math",
                ["methodName"] = "Abs",
                ["isStatic"] = true,
                ["parameterTypes"] = "[\"System.Int32\"]",
                ["arguments"] = "[-5]",
                ["executionMode"] = "edit"
            });
            Assert.That(invokeDry["valid"]?.Value<bool>(), Is.True, invokeDry.ToString(Formatting.None));
            Assert.That(invokeDry["planLevel"]?.ToString(), Is.EqualTo("semantic"));
            Assert.That(invokeDry["runtimePreview"]?["valid"]?.Value<bool>(), Is.True);
        }

        [Test]
        public void ActionGovernance_RemoveAndInvokeAreHighRiskNeverInSemi_GuideAllowsReads()
        {
            var go = new GameObject("COMP_Gov");
            go.AddComponent<BoxCollider>();
            GameObjectFinder.InvalidateCache();

            Assert.That(SkillRouter.TryGetSkill("component", out var skill), Is.True);
            Assert.That(skill.TryGetAction("remove", out var removeAction), Is.True);
            Assert.That(removeAction.Operation, Is.EqualTo(SkillOperation.Delete));
            Assert.That(removeAction.RiskLevel, Is.EqualTo("high"));
            Assert.That(SkillsModeManager.IsForbiddenInSemi(removeAction), Is.True);

            Assert.That(skill.TryGetAction("invoke", out var invokeAction), Is.True);
            Assert.That(invokeAction.RiskLevel, Is.EqualTo("high"));
            Assert.That(SkillsModeManager.IsForbiddenInSemi(invokeAction), Is.True);

            // Guide allows list/get, blocks add/set/remove
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;
            var listOk = Exec(new JObject { ["action"] = "list", ["entityId"] = Id(go) });
            Assert.That(listOk["status"]?.ToString(), Is.EqualTo("success"), listOk.ToString(Formatting.None));

            var addBlocked = Exec(new JObject { ["action"] = "add", ["entityId"] = Id(go), ["componentType"] = "Rigidbody" });
            Assert.That(addBlocked["errorCode"]?.ToString(), Is.EqualTo("SURFACE_EXCLUDED"), addBlocked.ToString(Formatting.None));

            // Semantic dryRun/plan for add, set, copy, set_enabled
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            var addPlan = Plan(new JObject { ["action"] = "add", ["entityId"] = Id(go), ["componentType"] = "Rigidbody" });
            Assert.That(addPlan["valid"]?.Value<bool>(), Is.True, addPlan.ToString(Formatting.None));
            Assert.That(addPlan["planLevel"]?.ToString(), Is.EqualTo("semantic"));

            var setPlan = Plan(new JObject { ["action"] = "set", ["entityId"] = Id(go), ["componentType"] = "BoxCollider", ["propertyName"] = "isTrigger", ["value"] = "true" });
            Assert.That(setPlan["valid"]?.Value<bool>(), Is.True, setPlan.ToString(Formatting.None));
            Assert.That(setPlan["planLevel"]?.ToString(), Is.EqualTo("semantic"));

            var badEnabledPlan = DryRun(new JObject { ["action"] = "set_enabled", ["entityId"] = Id(go), ["componentType"] = "Transform", ["enabled"] = false });
            Assert.That(badEnabledPlan["valid"]?.Value<bool>(), Is.False, badEnabledPlan.ToString(Formatting.None));

            // wire=v2 single-action schema filter
            var schema = JObject.Parse(SkillRouter.GetFilteredSchema("?names=component&action=set&wire=v2"));
            var actionsObj = schema["skills"]?[0]?["actions"] as JObject;
            Assert.That(actionsObj, Is.Not.Null);
            Assert.That(actionsObj.Properties().Select(p => p.Name).ToArray(), Is.EqualTo(new[] { "set" }));
        }

        private static JArray ReadSerializedProperties(JObject args)
        {
            var response = Exec(args);
            Assert.That(response.Value<string>("status"), Is.EqualTo("success"), response.ToString(Formatting.None));
            return (JArray)response["result"]["properties"];
        }

        private static JObject AssertReadError(JObject args, string code)
        {
            var response = Exec(args);
            Assert.That(response.Value<string>("status"), Is.EqualTo("error"), response.ToString());
            Assert.That(response.Value<string>("errorCode"), Is.EqualTo(code), response.ToString());
            Assert.That(response.Value<string>("retryStrategy"), Is.EqualTo(SkillErrorResponse.RetryFixAndRetry));
            Assert.That((JArray)response["suggestedFixes"], Is.Not.Empty);
            return response;
        }

        private static string Id(Object obj) => UnityObjectIdUtility.GetEntityId(obj);

        private static JObject Exec(JObject args) =>
            JObject.Parse(SkillRouter.Execute("component", args.ToString(Formatting.None)));

        private static JObject DryRun(JObject args) =>
            JObject.Parse(SkillRouter.DryRun("component", args.ToString(Formatting.None)));

        private static JObject Plan(JObject args) =>
            JObject.Parse(SkillRouter.Plan("component", args.ToString(Formatting.None)));
    }
}

// Producer:Betsy
