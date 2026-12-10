using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnitySkills.Internal;
using UnitySkills.Tests.Fixtures;
using Object = UnityEngine.Object;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Comprehensive tests for consolidated <c>prefab</c> and <c>prefab_edit</c>
    /// (atomic transactional asset ops, variant/nested preservation, Undo/Workflow rollback, multi-asset items, dryRun/plan, entityId).
    /// </summary>
    [TestFixture]
    public class PrefabAssetEditingTests
    {
        private const string Folder = "Assets/__UnitySkillsPrefabAssetProbe__";
        private string _path;
        private SkillsOperatingMode _mode;
        private SurfaceProfileKind _profile;

        [SetUp]
        public void SetUp()
        {
            _mode = SkillsModeManager.CurrentMode;
            _profile = SkillsSurfaceProfile.Current;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder("Assets", "__UnitySkillsPrefabAssetProbe__");
            _path = Create("Root");
            Undo.ClearAll();
        }

        [TearDown]
        public void TearDown()
        {
            PrefabAssetEditor.SaveOverrideForTests = null;
            if (WorkflowManager.IsRecording) WorkflowManager.AbortTask();
            Undo.ClearAll();
            if (AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.DeleteAsset(Folder);
            SkillsModeManager.CurrentMode = _mode;
            SkillsSurfaceProfile.Current = _profile;
        }

        private static JObject Json(object result) => result is string text ? JObject.Parse(text) : JObject.FromObject(result, JsonSerializer.Create(SkillsCommon.JsonSettings));

        private static JObject Success(object result)
        {
            var json = Json(result);
            Assert.That(json["error"] == null || json["error"].Type == JTokenType.Null, Is.True, json.ToString());
            Assert.That(json.Value<bool>("success"), Is.True, json.ToString());
            return json;
        }

        private static JObject Failure(object result)
        {
            var json = Json(result);
            Assert.That(json["error"]?.ToString(), Is.Not.Null.And.Not.Empty, json.ToString());
            return json;
        }

        private static GameObject Asset(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(path);

        private string Create(string name, Action<GameObject> setup = null)
        {
            var go = new GameObject(name);
            try
            {
                var child = new GameObject("Child");
                child.transform.SetParent(go.transform, false);
                child.AddComponent<BoxCollider>();
                setup?.Invoke(go);
                var path = Folder + "/" + name + ".prefab";
                PrefabUtility.SaveAsPrefabAsset(go, path);
                return path;
            }
            finally { Object.DestroyImmediate(go); }
        }

        private static JObject Op(string op, object fields = null)
        {
            var obj = fields != null ? JObject.FromObject(fields) : new JObject();
            obj["op"] = op;
            return obj;
        }

        private object Edit(params JObject[] ops) => EditAsset(_path, ops);
        private static object EditAsset(string assetPath, params JObject[] ops) =>
            PrefabSkills.PrefabEdit(assetPath, new JArray(ops).ToString(Formatting.None));

        [Test]
        public void Queries_ReportInactiveNodesComponentsAndNestedProperties()
        {
            Success(Edit(
                Op("add_component", new { gameObjectPath = "Child", componentType = typeof(PrefabAssetProbe).FullName }),
                Op("set_active", new { gameObjectPath = "Child", active = false })));

            var hierarchy = Success(PrefabSkills.Prefab("get_hierarchy", prefabPath: _path, limit: 1));
            Assert.That(hierarchy.Value<int>("total"), Is.EqualTo(2));
            Assert.That(hierarchy.Value<bool>("truncated"), Is.True);

            var info = Success(PrefabSkills.Prefab("get_info", prefabPath: _path, gameObjectPath: "Child"));
            Assert.That(info.Value<bool>("activeSelf"), Is.False);

            var components = Success(PrefabSkills.Prefab("list_components", prefabPath: _path, gameObjectPath: "Child", includeProperties: true));
            Assert.That(((JArray)components["components"]).Count, Is.EqualTo(3));

            var properties = Success(PrefabSkills.Prefab("get_serialized", prefabPath: _path, componentType: typeof(PrefabAssetProbe).FullName, gameObjectPath: "Child"));
            Assert.That(properties["properties"].Any(p => p.Value<string>("propertyPath") == "settings.speed"), Is.True);
        }

        [Test]
        public void AddThenConfigure_UsesNewChildAndReadsFinalRenamedPath()
        {
            var result = Success(Edit(
                Op("create_gameobject", new { name = "Body" }),
                Op("add_component", new { gameObjectPath = "Body", componentType = "BoxCollider" }),
                Op("set_serialized_property", new { gameObjectPath = "Body", componentType = "BoxCollider", propertyPath = "m_IsTrigger", value = "true" }),
                Op("rename_gameobject", new { gameObjectPath = "Body", newName = "Final" })));

            Assert.That(result["results"][0].Value<string>("gameObjectPath"), Is.EqualTo("Final"));
            Assert.That(Asset(_path).transform.Find("Final").GetComponent<BoxCollider>().isTrigger, Is.True);
        }

        [Test]
        public void ComponentIndex_TargetsSecondMatchingComponent()
        {
            Success(Edit(
                Op("add_component", new { gameObjectPath = "Child", componentType = "BoxCollider" }),
                Op("set_serialized_property", new { gameObjectPath = "Child", componentType = "BoxCollider", componentIndex = 1, propertyPath = "m_IsTrigger", value = "true" })));

            var colliders = Asset(_path).transform.Find("Child").GetComponents<BoxCollider>();
            Assert.That(colliders[0].isTrigger, Is.False);
            Assert.That(colliders[1].isTrigger, Is.True);

            Success(Edit(Op("remove_component", new { gameObjectPath = "Child", componentType = "BoxCollider", componentIndex = 0 })));
            Assert.That(Asset(_path).transform.Find("Child").GetComponent<BoxCollider>().isTrigger, Is.True);
        }

        [Test]
        public void ComponentDependency_IsAddedAndCannotBeRemovedWhileRequired()
        {
            Success(Edit(Op("add_component", new { componentType = typeof(RequiresLeafProbe).FullName })));
            Assert.That(Asset(_path).GetComponent<RequiredLeafProbe>(), Is.Not.Null);
            Failure(Edit(Op("remove_component", new { componentType = typeof(RequiredLeafProbe).FullName })));
            Success(Edit(
                Op("remove_component", new { componentType = typeof(RequiresLeafProbe).FullName }),
                Op("remove_component", new { componentType = typeof(RequiredLeafProbe).FullName })));
            Assert.That(Asset(_path).GetComponent<RequiredLeafProbe>(), Is.Null);
        }

        [Test]
        public void Enabled_ReadsSavedValue()
        {
            var result = Success(Edit(Op("set_component_enabled", new { gameObjectPath = "Child", componentType = "BoxCollider", enabled = false })));
            Assert.That(result["results"][0].Value<string>("valueSet"), Is.EqualTo("False"));
            Assert.That(Asset(_path).transform.Find("Child").GetComponent<BoxCollider>().enabled, Is.False);
        }

        [Test]
        public void SerializedNestedArrayAndEmptyString_ArePersisted()
        {
            Success(Edit(
                Op("add_component", new { componentType = typeof(PrefabAssetProbe).FullName }),
                Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "settings.speed", value = "5.5" }),
                Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "values.Array.size", value = "3" }),
                Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "values.Array.data[2]", value = "9" }),
                Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "label", value = "" })));

            var probe = Asset(_path).GetComponent<PrefabAssetProbe>();
            Assert.That(probe.settings.speed, Is.EqualTo(5.5f));
            Assert.That(probe.values, Is.EqualTo(new[] { 1, 2, 9 }));
            Assert.That(probe.label, Is.Empty);
        }

        [TestCase("Default", 1)]
        [TestCase("32", 32)]
        [TestCase("-1", -1)]
        public void PrefabAssetEdit_LayerMaskAcceptsNameAndSignedNumericValues(string value, int expected)
        {
            var path = Create("Masks", root => root.AddComponent<PrefabAssetProbe>());
            var before = File.ReadAllBytes(path);
            var ops = new JArray(Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "layerMask", value }));
            var args = JsonConvert.SerializeObject(new { prefabPath = path, ops });

            var dry = JObject.Parse(SkillActionTestCall.DryRun("prefab:edit", args));
            Assert.That(dry.Value<bool>("valid"), Is.True, dry.ToString());
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));

            var result = JObject.Parse(SkillActionTestCall.Execute("prefab:edit", args));
            Assert.That(result.Value<string>("status"), Is.EqualTo("success"), result.ToString());
            Assert.That(result["result"]["results"][0].Value<int>("valueSet"), Is.EqualTo(expected));
            Assert.That(Asset(path).GetComponent<PrefabAssetProbe>().layerMask.value, Is.EqualTo(expected));
        }

        [Test]
        public void PrefabAssetEdit_UnknownLayerFailsPreviewAndRollsBackEarlierOperations()
        {
            var path = Create("InvalidMask", root => root.AddComponent<PrefabAssetProbe>());
            var before = File.ReadAllBytes(path);
            var invalid = Op("set_serialized_property", new
            {
                componentType = nameof(PrefabAssetProbe),
                propertyPath = "layerMask",
                value = "__UnitySkillsMissingLayer__"
            });
            var dry = JObject.Parse(SkillActionTestCall.DryRun("prefab:edit", JsonConvert.SerializeObject(new { prefabPath = path, ops = new JArray(invalid) })));
            Assert.That(dry.Value<bool>("valid"), Is.False, dry.ToString());
            Assert.That(dry.ToString(), Does.Contain("existing Unity layer name").And.Contain("__UnitySkillsMissingLayer__"));

            var ops = new JArray(Op("set_active", new { gameObjectPath = "Child", active = false }), invalid);
            var failure = Failure(PrefabSkills.Prefab("edit", prefabPath: path, ops: ops.ToString(Formatting.None)));
            Assert.That(failure.Value<bool>("rolledBack"), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            Assert.That(Asset(path).transform.Find("Child").gameObject.activeSelf, Is.True);
        }

        [Test]
        public void PrefabAssetEdit_SerializedPropertyResolvesUniqueInactiveDescendantByName()
        {
            var path = Create("Deep", root =>
            {
                var leaf = new GameObject("Leaf");
                leaf.transform.SetParent(root.transform.Find("Child"), false);
                leaf.SetActive(false);
                leaf.AddComponent<BoxCollider>();
            });
            var before = File.ReadAllBytes(path);
            var ops = new JArray(Op("set_serialized_property", new
            {
                gameObjectPath = "Leaf",
                componentType = "BoxCollider",
                propertyPath = "m_IsTrigger",
                value = "true"
            }));
            var args = JsonConvert.SerializeObject(new { prefabPath = path, ops });

            var dry = JObject.Parse(SkillActionTestCall.DryRun("prefab:edit", args));
            Assert.That(dry.Value<bool>("valid"), Is.True, dry.ToString());
            Assert.That(dry.ToString(), Does.Contain("Child/Leaf"));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));

            var result = JObject.Parse(SkillActionTestCall.Execute("prefab:edit", args));
            Assert.That(result.Value<string>("status"), Is.EqualTo("success"), result.ToString());
            Assert.That(result["result"]["results"][0].Value<string>("gameObjectPath"), Is.EqualTo("Child/Leaf"));
            var leafAsset = Asset(path).transform.Find("Child/Leaf");
            Assert.That(leafAsset.gameObject.activeSelf, Is.False);
            Assert.That(leafAsset.GetComponent<BoxCollider>().isTrigger, Is.True);
        }

        [Test]
        public void PrefabAssetEdit_SerializedPropertyPrefersExactPathToMatchingDescendantNames()
        {
            var path = Create("Exact", root =>
            {
                var branch = new GameObject("Branch");
                branch.transform.SetParent(root.transform, false);
                var child = new GameObject("Child");
                child.transform.SetParent(branch.transform, false);
                child.AddComponent<BoxCollider>();
            });
            var ops = new JArray(Op("set_serialized_property", new
            {
                gameObjectPath = "Child",
                componentType = "BoxCollider",
                propertyPath = "m_IsTrigger",
                value = "true"
            }));
            var args = JsonConvert.SerializeObject(new { prefabPath = path, ops });
            var result = JObject.Parse(SkillActionTestCall.Execute("prefab:edit", args));

            Assert.That(result.Value<string>("status"), Is.EqualTo("success"), result.ToString());
            var asset = Asset(path).transform;
            Assert.That(asset.Find("Child").GetComponent<BoxCollider>().isTrigger, Is.True);
            Assert.That(asset.Find("Branch/Child").GetComponent<BoxCollider>().isTrigger, Is.False);
        }

        [Test]
        public void PrefabAssetEdit_AmbiguousDescendantNameReportsCandidatePathsAndLeavesAssetUnchanged()
        {
            var path = Create("AmbiguousDescendants", root =>
            {
                foreach (var branchName in new[] { "Left", "Right" })
                {
                    var branch = new GameObject(branchName);
                    branch.transform.SetParent(root.transform, false);
                    var leaf = new GameObject("Leaf");
                    leaf.transform.SetParent(branch.transform, false);
                    leaf.AddComponent<BoxCollider>();
                }
            });
            var before = File.ReadAllBytes(path);
            var ops = new JArray(Op("set_serialized_property", new
            {
                gameObjectPath = "Leaf",
                componentType = "BoxCollider",
                propertyPath = "m_IsTrigger",
                value = "true"
            }));
            var args = JsonConvert.SerializeObject(new { prefabPath = path, ops });

            var dry = JObject.Parse(SkillActionTestCall.DryRun("prefab:edit", args));
            Assert.That(dry.Value<bool>("valid"), Is.False, dry.ToString());
            Assert.That(dry.ToString(), Does.Contain("Left/Leaf").And.Contain("Right/Leaf"));

            var failure = Failure(PrefabSkills.Prefab("edit", prefabPath: path, ops: ops.ToString(Formatting.None)));
            Assert.That(failure.Value<bool>("rolledBack"), Is.True);
            Assert.That(failure["details"]["candidates"].Select(candidate => candidate.Value<string>("gameObjectPath")),
                Is.EquivalentTo(new[] { "Left/Leaf", "Right/Leaf" }));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        [Test]
        public void InternalReferences_SurviveSaveAndCanBeCleared()
        {
            Success(Edit(
                Op("add_component", new { componentType = nameof(PrefabAssetProbe) }),
                Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "target", referenceGameObjectPath = "Child" })));

            var componentResult = Success(Edit(Op("set_serialized_property", new
            {
                componentType = nameof(PrefabAssetProbe),
                propertyPath = "component",
                referenceGameObjectPath = "Child",
                referenceComponentType = "BoxCollider"
            })));

            var asset = Asset(_path);
            var probe = asset.GetComponent<PrefabAssetProbe>();
            Assert.That(probe.target, Is.EqualTo(asset.transform.Find("Child").gameObject));
            Assert.That(probe.component, Is.EqualTo(asset.transform.Find("Child").GetComponent<BoxCollider>()));
            Assert.That(componentResult["results"][0].Value<string>("valueSet"), Does.StartWith("Child:UnityEngine.BoxCollider"));

            Success(Edit(Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "target", clearReference = true })));
            Assert.That(Asset(_path).GetComponent<PrefabAssetProbe>().target, Is.Null);

            Success(Edit(Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "target", referenceGameObjectPath = "" })));
            Assert.That(Asset(_path).GetComponent<PrefabAssetProbe>().target, Is.EqualTo(Asset(_path)));
        }

        [Test]
        public void AssetReference_SurvivesSaveAndWrongTypeIsRejected()
        {
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            var materialPath = Folder + "/Probe.mat";
            AssetDatabase.CreateAsset(material, materialPath);

            Success(Edit(
                Op("add_component", new { componentType = nameof(PrefabAssetProbe) }),
                Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "material", assetPath = materialPath })));
            Assert.That(Asset(_path).GetComponent<PrefabAssetProbe>().material, Is.EqualTo(material));

            var before = File.ReadAllBytes(_path);
            Failure(Edit(Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "target", assetPath = materialPath })));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
        }

        [Test]
        public void SceneReferenceArguments_AreRejectedWithoutSaving()
        {
            var before = File.ReadAllBytes(_path);
            Failure(Edit(Op("set_serialized_property", new { componentType = "Transform", propertyPath = "m_Father", referenceName = "SceneObject" })));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
        }

        [Test]
        public void NodeEdits_KeepLocalAxesAndSupportReparentDuplicateDelete()
        {
            Success(Edit(
                Op("set_transform", new { gameObjectPath = "Child", posX = 3f, posY = 4f }),
                Op("set_transform", new { gameObjectPath = "Child", posZ = 5f }),
                Op("create_gameobject", new { name = "Parent" }),
                Op("set_parent", new { gameObjectPath = "Child", parentPath = "Parent" })));

            Assert.That(Asset(_path).transform.Find("Parent/Child").localPosition, Is.EqualTo(new Vector3(3, 4, 5)));

            Success(Edit(
                Op("duplicate_gameobject", new { gameObjectPath = "Parent/Child", newName = "Copy" }),
                Op("set_sibling_index", new { gameObjectPath = "Parent/Copy", index = 0 })));
            Assert.That(Asset(_path).transform.Find("Parent/Copy").GetSiblingIndex(), Is.Zero);

            Success(Edit(Op("delete_gameobject", new { gameObjectPath = "Parent/Child" })));
            Assert.That(Asset(_path).transform.Find("Parent/Child"), Is.Null);
        }

        [Test]
        public void RectTransform_LayoutPersistsAndNonRectFieldsFail()
        {
            Success(Edit(
                Op("create_gameobject", new { name = "UI", rectTransform = true }),
                Op("set_transform", new { gameObjectPath = "UI", anchorMinX = 0.2f, pivotY = 0.8f, sizeDeltaX = 123f, anchoredPosY = 17f })));

            var rect = (RectTransform)Asset(_path).transform.Find("UI");
            Assert.That(rect.anchorMin.x, Is.EqualTo(0.2f));
            Assert.That(rect.pivot.y, Is.EqualTo(0.8f));
            Assert.That(rect.sizeDelta.x, Is.EqualTo(123f));
            Assert.That(rect.anchoredPosition.y, Is.EqualTo(17f));

            Failure(Edit(Op("set_transform", new { gameObjectPath = "Child", pivotX = 0f })));
        }

        [Test]
        public void RootStructuralChangesAndCycles_AreRejected()
        {
            var before = File.ReadAllBytes(_path);
            Failure(Edit(Op("delete_gameobject", new { gameObjectPath = "" })));
            Failure(Edit(Op("set_parent", new { gameObjectPath = "", parentPath = "Child" })));
            Failure(Edit(Op("remove_component", new { componentType = "Transform" })));
            Failure(Edit(Op("set_parent", new { gameObjectPath = "Child", parentPath = "Child" })));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
        }

        [Test]
        public void DuplicateSiblingPaths_ReturnCandidatesAndWriteNothing()
        {
            var path = Create("Ambiguous", root => { var child = new GameObject("Child"); child.transform.SetParent(root.transform, false); });
            var before = File.ReadAllBytes(path);
            var result = Failure(EditAsset(path, Op("add_component", new { gameObjectPath = "Child", componentType = "Rigidbody" })));
            Assert.That(((JArray)result["details"]["candidates"]).Count, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        [Test]
        public void FailedOp_DiscardsWholeAssetAndUnloadsPreviewScene()
        {
            var before = File.ReadAllBytes(_path);
            var count = EditorSceneManager.previewSceneCount;
            var failure = Failure(Edit(
                Op("create_gameobject", new { name = "New" }),
                Op("add_component", new { componentType = "MissingType" })));

            Assert.That(failure.Value<bool>("rolledBack"), Is.True);
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(count));
        }

        [Test]
        public void CrossAssetItemsBatch_PreservesSuccessfulAssetAndRollsBackFailedAssetAtomically()
        {
            var other = Create("Other");
            var before = File.ReadAllBytes(_path);
            var items = new JArray(
                new JObject
                {
                    ["prefabPath"] = _path,
                    ["ops"] = new JArray(
                        Op("add_component", new { componentType = "Rigidbody" }),
                        Op("add_component", new { componentType = "MissingType" }))
                },
                new JObject
                {
                    ["prefabPath"] = other,
                    ["ops"] = new JArray(Op("add_component", new { componentType = "Rigidbody" }))
                });

            var result = Json(PrefabSkills.PrefabEdit(items: items.ToString(Formatting.None)));
            Assert.That(result.Value<int>("successCount"), Is.EqualTo(1));
            Assert.That(result.Value<int>("failCount"), Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
            Assert.That(Asset(other).GetComponent<Rigidbody>(), Is.Not.Null);
        }

        [TestCase("prefab_edit")]
        [TestCase("prefab:edit")]
        public void CrossAssetItemsBatch_ThroughRouterKeepsSuccessfulWorkflowAndUndo(string permissionKey)
        {
            var other = Create("RouterOther");
            var items = new JArray(
                new JObject { ["prefabPath"] = _path, ["ops"] = new JArray(Op("add_component", new { componentType = "Rigidbody" })) },
                new JObject { ["prefabPath"] = other, ["ops"] = new JArray(Op("add_component", new { componentType = "MissingType" })) });

            var result = JObject.Parse(SkillActionTestCall.Execute(permissionKey, JsonConvert.SerializeObject(new { items })));
            Assert.That(result.Value<string>("status"), Is.EqualTo("success"), result.ToString());
            Assert.That(Asset(_path).GetComponent<Rigidbody>(), Is.Not.Null);
            Undo.PerformUndo();
            Assert.That(Asset(_path).GetComponent<Rigidbody>(), Is.Null);
            Undo.PerformRedo();
            Assert.That(Asset(_path).GetComponent<Rigidbody>(), Is.Not.Null);
        }

        [Test]
        public void PrefabAssetEdit_RegularOperationRunsInAuto()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Auto;
            var args = JsonConvert.SerializeObject(new
            {
                prefabPath = _path,
                ops = new JArray(Op("set_active", new { gameObjectPath = "Child", active = false }))
            });
            var result = JObject.Parse(SkillActionTestCall.Execute("prefab:edit", args));
            Assert.That(result.Value<string>("status"), Is.EqualTo("success"), result.ToString());
            Assert.That(Asset(_path).transform.Find("Child").gameObject.activeSelf, Is.False);
        }

        [TestCase("delete_gameobject")]
        [TestCase("remove_component")]
        public void PrefabAssetEdit_RejectsDeletionInLaterAssetGroupBeforeMakingAnyChange(string op)
        {
            var other = Create("DeleteGuardSecond");
            var before = File.ReadAllBytes(_path);
            var otherBefore = File.ReadAllBytes(other);
            var remove = op == "remove_component"
                ? Op(op, new { gameObjectPath = "Child", componentType = "BoxCollider" })
                : Op(op, new { gameObjectPath = "Child" });
            var items = new JArray(
                new JObject { ["prefabPath"] = _path, ["ops"] = new JArray(Op("set_active", new { active = false })) },
                new JObject { ["prefabPath"] = other, ["ops"] = new JArray(remove) });
            var args = JsonConvert.SerializeObject(new { items });
            var dry = JObject.Parse(SkillActionTestCall.DryRun("prefab:edit", args));
            Assert.That(dry.Value<bool>("valid"), Is.False, dry.ToString());
            Assert.That(dry.ToString(), Does.Contain($"'{op}' requires prefab_edit"));

            // Exercise the asset executor directly so a working dryRun cannot mask a failed write guard.
            var direct = Failure(PrefabSkills.Prefab("edit", items: items.ToString(Formatting.None)));
            Assert.That(direct.Value<string>("error"), Does.Contain($"'{op}' requires prefab_edit"));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
            Assert.That(File.ReadAllBytes(other), Is.EqualTo(otherBefore));
        }

        [Test]
        public void NativeUndoRedo_RestoresWholeAssetAndMeta()
        {
            var before = File.ReadAllBytes(_path);
            var meta = File.ReadAllBytes(_path + ".meta");
            Success(Edit(Op("add_component", new { componentType = "Rigidbody" })));
            var after = File.ReadAllBytes(_path);

            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
            Undo.PerformRedo();
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(after));
            Assert.That(File.ReadAllBytes(_path + ".meta"), Is.EqualTo(meta));
        }

        [Test]
        public void NativeUndoRedo_MultipleEditsInOneGroupUseCorrectBoundary()
        {
            var before = File.ReadAllBytes(_path);
            Success(Edit(Op("add_component", new { componentType = "Rigidbody" })));
            Success(Edit(Op("set_active", new { gameObjectPath = "Child", active = false })));
            var after = File.ReadAllBytes(_path);

            Undo.IncrementCurrentGroup();
            Undo.PerformUndo();
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
            Undo.PerformRedo();
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(after));
        }

        [Test]
        public void WorkflowRollbackRedo_RestoresStructureAndInternalReferences()
        {
            var task = WorkflowManager.BeginTask("prefab-probe", "Prefab asset editing test");
            Success(Edit(
                Op("add_component", new { componentType = nameof(PrefabAssetProbe) }),
                Op("set_serialized_property", new { componentType = nameof(PrefabAssetProbe), propertyPath = "target", referenceGameObjectPath = "Child" })));
            WorkflowManager.EndTask();

            Assert.That(WorkflowManager.UndoTask(task.id).success, Is.True);
            Assert.That(Asset(_path).GetComponent<PrefabAssetProbe>(), Is.Null);
            Assert.That(WorkflowManager.RedoTask(task.id).success, Is.True);
            var root = Asset(_path);
            Assert.That(root.GetComponent<PrefabAssetProbe>().target, Is.EqualTo(root.transform.Find("Child").gameObject));
        }

        [Test]
        public void SaveFailure_RestoresBytesAndDoesNotLeaveWorkflowSnapshots()
        {
            var before = File.ReadAllBytes(_path);
            WorkflowManager.BeginTask("save-failure", "Save failure test");
            PrefabAssetEditor.SaveOverrideForTests = (root, path) => { File.WriteAllText(path, "partial save"); return false; };

            Failure(Edit(Op("add_component", new { componentType = "Rigidbody" })));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
            Assert.That(WorkflowManager.CurrentTask.snapshots, Is.Empty);
        }

        [Test]
        public void VariantEdits_PreserveBaseAndInheritance()
        {
            var variant = Folder + "/Variant.prefab";
            Success(PrefabSkills.Prefab("create_variant", sourcePrefabPath: _path, variantPath: variant));
            var before = File.ReadAllBytes(_path);

            Success(EditAsset(variant,
                Op("add_component", new { componentType = "Rigidbody" }),
                Op("set_active", new { gameObjectPath = "Child", active = false })));

            Assert.That(PrefabUtility.GetPrefabAssetType(Asset(variant)), Is.EqualTo(PrefabAssetType.Variant));
            Assert.That(Asset(variant).GetComponent<Rigidbody>(), Is.Not.Null);
            Assert.That(Asset(variant).transform.Find("Child").gameObject.activeSelf, Is.False);
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
            Failure(EditAsset(variant, Op("delete_gameobject", new { gameObjectPath = "Child" })));
        }

        [Test]
        public void NestedEdits_PreserveSourceAndInstanceConnection()
        {
            var source = Create("NestedSource");
            var outer = Create("Outer", root =>
            {
                var nested = (GameObject)PrefabUtility.InstantiatePrefab(Asset(source));
                nested.transform.SetParent(root.transform, false);
            });
            var before = File.ReadAllBytes(source);

            Success(EditAsset(outer, Op("add_component", new { gameObjectPath = "NestedSource/Child", componentType = "Rigidbody" })));
            Assert.That(Asset(outer).transform.Find("NestedSource/Child").GetComponent<Rigidbody>(), Is.Not.Null);
            Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(Asset(outer).transform.Find("NestedSource").gameObject), Is.EqualTo(Asset(source)));
            Assert.That(File.ReadAllBytes(source), Is.EqualTo(before));

            var outerBytes = File.ReadAllBytes(outer);
            Failure(EditAsset(outer, Op("delete_gameobject", new { gameObjectPath = "NestedSource/Child" })));
            Assert.That(File.ReadAllBytes(outer), Is.EqualTo(outerBytes));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NestedDuplication_PreservesConnectionAndInternalReferences(bool removedCollider)
        {
            var source = Create("DuplicateSource", root => root.AddComponent<PrefabAssetProbe>().target = root.transform.Find("Child").gameObject);
            var outer = Create("DuplicateOuter", root =>
            {
                var nested = (GameObject)PrefabUtility.InstantiatePrefab(Asset(source));
                nested.transform.SetParent(root.transform, false);
                if (removedCollider) Object.DestroyImmediate(nested.transform.Find("Child").GetComponent<BoxCollider>());
                var body = nested.AddComponent<Rigidbody>();
                var extra = new GameObject("Extra");
                extra.transform.SetParent(nested.transform, false);
                nested.GetComponent<PrefabAssetProbe>().component = body;
                PrefabUtility.RecordPrefabInstancePropertyModifications(nested.GetComponent<PrefabAssetProbe>());
            });

            Success(EditAsset(outer, Op("duplicate_gameobject", new { gameObjectPath = "DuplicateSource", newName = "Copy" })));
            var copy = Asset(outer).transform.Find("Copy").gameObject;
            Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(copy), Is.EqualTo(Asset(source)));
            Assert.That(copy.GetComponent<PrefabAssetProbe>().target, Is.EqualTo(copy.transform.Find("Child").gameObject));
            Assert.That(copy.GetComponent<PrefabAssetProbe>().component, Is.EqualTo(copy.GetComponent<Rigidbody>()));
            Assert.That(copy.transform.Find("Extra"), Is.Not.Null);
            Assert.That(copy.transform.Find("Child").GetComponent<BoxCollider>() == null, Is.EqualTo(removedCollider));
        }

        [Test]
        public void PrefabEditDeleteRisk_AndReadOnlyActions_HaveExactGovernanceMetadata()
        {
            var skills = SkillRouter.GetAllSkillsSnapshotUnfiltered().ToDictionary(s => s.Name);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(skills["prefab_edit"]), Is.True);

            var prefabSkill = skills["prefab"];
            Assert.That(prefabSkill.TryGetAction("edit", out var edit), Is.True);
            Assert.That(SkillsModeManager.ApprovalBehaviorForAction(edit), Is.EqualTo("grant"));
            Assert.That(prefabSkill.TryGetAction("get_hierarchy", out var getHierarchy), Is.True);
            Assert.That(getHierarchy.ReadOnly, Is.True);
            Assert.That(getHierarchy.Mode, Is.EqualTo(SkillMode.SemiAuto));
        }

        [Test]
        public void SerializedProperty_AliasLookupAndAbstractBaseType_WorkInPrefabEdit()
        {
            var aliasRes = Success(Edit(Op("set_serialized_property", new
            {
                gameObjectPath = "Child",
                componentType = "Collider",
                propertyPath = "isTrigger",
                value = "true"
            })));
            Assert.That(aliasRes["results"][0].Value<string>("propertyPath"), Is.EqualTo("m_IsTrigger"));
            Assert.That(Asset(_path).transform.Find("Child").GetComponent<BoxCollider>().isTrigger, Is.True);

            var absPath = Create("AbstractBase", root => root.AddComponent<RequiredLeafProbe>());
            var absRes = Success(EditAsset(absPath, Op("set_serialized_property", new
            {
                componentType = nameof(RequiredBaseProbe),
                propertyPath = "m_Enabled",
                value = "false"
            })));
            Assert.That(absRes["results"][0].Value<string>("componentType"), Does.Contain(nameof(RequiredLeafProbe)));
            Assert.That(Asset(absPath).GetComponent<RequiredLeafProbe>().enabled, Is.False);
        }

        [TestCase("[]")]
        [TestCase("not-json")]
        [TestCase("[null]")]
        [TestCase("[{\"op\":\"gameobject_create\",\"name\":\"BAD\"}]")]
        [TestCase("[{\"op\":\"set_active\",\"active\":false,\"extra\":1}]")]
        public void InvalidOps_DoNotWrite(string ops)
        {
            var before = File.ReadAllBytes(_path);
            Failure(PrefabSkills.PrefabEdit(_path, ops));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
        }

        [Test]
        public void DryRun_RejectsBookkeepingRootDeletionAndInvalidReferenceSourcesWithoutMutating()
        {
            Success(Edit(Op("add_component", new { componentType = nameof(PrefabAssetProbe) })));
            var before = File.ReadAllBytes(_path);

            var script = JObject.Parse(SkillRouter.DryRun("prefab_edit", JsonConvert.SerializeObject(new
            {
                prefabPath = _path,
                ops = new[] { new { op = "set_serialized_property", componentType = nameof(PrefabAssetProbe), propertyPath = "m_Script", assetPath = _path } }
            })));
            Assert.That(script.Value<bool>("valid"), Is.False);

            var sources = JObject.Parse(SkillRouter.DryRun("prefab_edit", JsonConvert.SerializeObject(new
            {
                prefabPath = _path,
                ops = new[] { new { op = "set_serialized_property", componentType = nameof(PrefabAssetProbe), propertyPath = "target", referenceGameObjectPath = "Child", clearReference = true } }
            })));
            Assert.That(sources.Value<bool>("valid"), Is.False);

            var rootDelete = JObject.Parse(SkillRouter.DryRun("prefab_edit", JsonConvert.SerializeObject(new
            {
                prefabPath = _path,
                ops = new[] { new { op = "delete_gameobject", gameObjectPath = "" } }
            })));
            Assert.That(rootDelete.Value<bool>("valid"), Is.False);

            var good = JObject.Parse(SkillRouter.DryRun("prefab_edit", JsonConvert.SerializeObject(new
            {
                prefabPath = _path,
                ops = new[] { new { op = "add_component", componentType = "Rigidbody" } }
            })));
            Assert.That(good.Value<bool>("valid"), Is.True, good.ToString());
            Assert.That(good.ToString(), Does.Contain(_path));
            Assert.That(File.ReadAllBytes(_path), Is.EqualTo(before));
        }

        [Test]
        public void SceneActions_CreateInstantiateBatchUnpackAndEntityId_EndToEnd()
        {
            var parent = new GameObject("SpawnParent");
            var parentEntityId = UnityObjectIdUtility.GetEntityId(parent);
            var raw = new GameObject("NewAssetSource");
            var rawEntityId = UnityObjectIdUtility.GetEntityId(raw);
            GameObjectFinder.InvalidateCache();

            var createdPath = Folder + "/FromScene.prefab";
            var created = Success(PrefabSkills.Prefab("create", entityId: rawEntityId, savePath: createdPath));
            Assert.That(created.Value<string>("prefabPath"), Is.EqualTo(createdPath));
            Assert.That(created.Value<bool>("connected"), Is.True);

            var instBatch = Success(PrefabSkills.Prefab("instantiate", items: new JArray(
                new JObject { ["prefabPath"] = createdPath, ["name"] = "SpawnA", ["x"] = 1, ["parentEntityId"] = parentEntityId },
                new JObject { ["prefabPath"] = createdPath, ["name"] = "SpawnB", ["x"] = 2, ["parentEntityId"] = parentEntityId }
            ).ToString(Formatting.None)));
            Assert.That(instBatch.Value<int>("successCount"), Is.EqualTo(2));
            Assert.That(parent.transform.Find("SpawnA"), Is.Not.Null);
            Assert.That(parent.transform.Find("SpawnB"), Is.Not.Null);

            var spawnAEntityId = instBatch["results"][0].Value<string>("entityId");
            GameObjectFinder.InvalidateCache();

            var unpacked = Success(PrefabSkills.Prefab("unpack", entityId: spawnAEntityId, completely: true));
            Assert.That(unpacked.Value<string>("unpacked"), Is.EqualTo("SpawnA"));
            Assert.That(PrefabUtility.IsPartOfPrefabInstance(parent.transform.Find("SpawnA").gameObject), Is.False);

            // DryRun for prefab:create and prefab:instantiate
            var dryInst = JObject.Parse(SkillRouter.DryRun("prefab", new JObject
            {
                ["action"] = "instantiate",
                ["prefabPath"] = createdPath,
                ["parentEntityId"] = parentEntityId
            }.ToString(Formatting.None)));
            Assert.That(dryInst["valid"]?.Value<bool>(), Is.True, dryInst.ToString(Formatting.None));
        }
    }
}

// Producer:Betsy
