using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// End-to-end EditMode coverage for the consolidated <c>gameobject</c> skill (all 12 actions,
    /// atomic <c>items</c> batches, semantic <c>dryRun</c>/<c>plan</c>, <c>entityId</c>, slash-path
    /// resolution in <c>name</c>, and action-level governance).
    /// </summary>
    [TestFixture]
    public class GameObjectSkillsTests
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
        public void Create_SingleAndWorldSpace_AndAtomicBatchWithInBatchParenting()
        {
            var rootRes = Exec(new JObject
            {
                ["action"] = "create",
                ["name"] = "GO_Root",
                ["x"] = 10f, ["y"] = 0f, ["z"] = 0f
            });
            Assert.That(rootRes["status"]?.ToString(), Is.EqualTo("success"), rootRes.ToString(Formatting.None));
            var rootId = rootRes["result"]?["entityId"]?.ToString();
            Assert.That(rootId, Is.Not.Null.And.Not.Empty);

            var childRes = Exec(new JObject
            {
                ["action"] = "create",
                ["name"] = "GO_WorldChild",
                ["primitiveType"] = "Cube",
                ["parentEntityId"] = rootId,
                ["x"] = 2f, ["y"] = 3f, ["z"] = 4f,
                ["space"] = "world"
            });
            Assert.That(childRes["status"]?.ToString(), Is.EqualTo("success"), childRes.ToString(Formatting.None));
            Assert.That(childRes["result"]?["position"]?["x"]?.Value<float>(), Is.EqualTo(2f).Within(1e-3f));
            Assert.That(childRes["result"]?["localPosition"]?["x"]?.Value<float>(), Is.EqualTo(-8f).Within(1e-3f));

            // Batch create with top-down in-batch parenting
            var batchRes = Exec(new JObject
            {
                ["action"] = "create",
                ["items"] = new JArray
                {
                    new JObject { ["name"] = "GO_BatchParent", ["x"] = 1f },
                    new JObject { ["name"] = "GO_BatchChild", ["parentName"] = "GO_BatchParent", ["primitiveType"] = "Sphere", ["y"] = 2f }
                }
            });
            Assert.That(batchRes["status"]?.ToString(), Is.EqualTo("success"), batchRes.ToString(Formatting.None));
            Assert.That(batchRes["result"]?["successCount"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(GameObjectFinder.FindByPath("GO_BatchParent/GO_BatchChild"), Is.Not.Null);

            // Atomic rollback when second item fails
            var failBatch = Exec(new JObject
            {
                ["action"] = "create",
                ["items"] = new JArray
                {
                    new JObject { ["name"] = "GO_RolledBack" },
                    new JObject { ["name"] = "GO_BadPrim", ["primitiveType"] = "NotAPrimitive" }
                }
            });
            Assert.That(failBatch["status"]?.ToString(), Is.EqualTo("error"), failBatch.ToString(Formatting.None));
            GameObjectFinder.InvalidateCache();
            Assert.That(GameObjectFinder.FindByPath("GO_RolledBack"), Is.Null, "Atomic rollback must remove earlier batch item.");
        }

        [Test]
        public void Find_And_GetInfo_SupportEntityIdAndSlashPathInName()
        {
            var parent = new GameObject("GO_InfoRoot");
            var child = new GameObject("GO_Leaf");
            child.transform.SetParent(parent.transform, false);
            child.AddComponent<BoxCollider>();
            GameObjectFinder.InvalidateCache();

            var findRes = Exec(new JObject
            {
                ["action"] = "find",
                ["name"] = "GO_Leaf",
                ["component"] = "BoxCollider"
            });
            Assert.That(findRes["status"]?.ToString(), Is.EqualTo("success"), findRes.ToString(Formatting.None));
            Assert.That(findRes["result"]?["count"]?.Value<int>(), Is.EqualTo(1));
            var entityId = findRes["result"]?["objects"]?[0]?["entityId"]?.ToString();
            Assert.That(entityId, Is.Not.Null.And.Not.Empty);

            // get_info via entityId
            var infoById = Exec(new JObject { ["action"] = "get_info", ["entityId"] = entityId });
            Assert.That(infoById["status"]?.ToString(), Is.EqualTo("success"), infoById.ToString(Formatting.None));
            Assert.That(infoById["result"]?["path"]?.ToString(), Is.EqualTo("GO_InfoRoot/GO_Leaf"));
            Assert.That(infoById["result"]?["components"]?.Values<string>(), Does.Contain("BoxCollider"));

            // get_info via name containing '/' resolves as hierarchy path cleanly
            var infoBySlashName = Exec(new JObject { ["action"] = "get_info", ["name"] = "GO_InfoRoot/GO_Leaf" });
            Assert.That(infoBySlashName["status"]?.ToString(), Is.EqualTo("success"), infoBySlashName.ToString(Formatting.None));
            Assert.That(infoBySlashName["result"]?["entityId"]?.ToString(), Is.EqualTo(entityId));
        }

        [Test]
        public void SetTransform_3D_UI_AndBatch_PreservesOmittedAxes()
        {
            var go = new GameObject("GO_Xform");
            go.transform.position = new Vector3(1f, 2f, 3f);
            go.transform.localScale = new Vector3(2f, 2f, 2f);
            var id = Id(go);
            GameObjectFinder.InvalidateCache();

            var res = Exec(new JObject
            {
                ["action"] = "set_transform",
                ["entityId"] = id,
                ["posX"] = 10f,
                ["rotY"] = 90f
            });
            Assert.That(res["status"]?.ToString(), Is.EqualTo("success"), res.ToString(Formatting.None));
            Assert.That(go.transform.position.x, Is.EqualTo(10f).Within(1e-3f));
            Assert.That(go.transform.position.y, Is.EqualTo(2f).Within(1e-3f), "Omitted posY must stay unchanged.");
            Assert.That(go.transform.localScale.x, Is.EqualTo(2f).Within(1e-3f), "Omitted scale must stay unchanged.");

            // UI RectTransform
            var uiGo = new GameObject("GO_UI", typeof(RectTransform));
            GameObjectFinder.InvalidateCache();
            var uiRes = Exec(new JObject
            {
                ["action"] = "set_transform",
                ["name"] = "GO_UI",
                ["anchoredPosX"] = 25f,
                ["width"] = 120f,
                ["height"] = 40f
            });
            Assert.That(uiRes["status"]?.ToString(), Is.EqualTo("success"), uiRes.ToString(Formatting.None));
            Assert.That(uiRes["result"]?["isUI"]?.Value<bool>(), Is.True);
            Assert.That(uiGo.GetComponent<RectTransform>().anchoredPosition.x, Is.EqualTo(25f).Within(1e-3f));

            // Batch set_transform
            var batchRes = Exec(new JObject
            {
                ["action"] = "set_transform",
                ["items"] = new JArray
                {
                    new JObject { ["entityId"] = id, ["posZ"] = 7f },
                    new JObject { ["name"] = "GO_UI", ["anchoredPosY"] = -15f }
                }
            });
            Assert.That(batchRes["status"]?.ToString(), Is.EqualTo("success"), batchRes.ToString(Formatting.None));
            Assert.That(go.transform.position.z, Is.EqualTo(7f).Within(1e-3f));
            Assert.That(uiGo.GetComponent<RectTransform>().anchoredPosition.y, Is.EqualTo(-15f).Within(1e-3f));
        }

        [Test]
        public void SetParent_SharedAndChildLocators_Unparent_AndBatch()
        {
            var p = new GameObject("GO_Parent");
            var a = new GameObject("GO_ChildA");
            var b = new GameObject("GO_ChildB");
            GameObjectFinder.InvalidateCache();

            // Shared target locator (`entityId` / `name`) + `parentEntityId`
            var resA = Exec(new JObject
            {
                ["action"] = "set_parent",
                ["entityId"] = Id(a),
                ["parentEntityId"] = Id(p)
            });
            Assert.That(resA["status"]?.ToString(), Is.EqualTo("success"), resA.ToString(Formatting.None));
            Assert.That(a.transform.parent, Is.EqualTo(p.transform));

            // Explicit `childName` + `parentName`
            var resB = Exec(new JObject
            {
                ["action"] = "set_parent",
                ["childName"] = "GO_ChildB",
                ["parentName"] = "GO_Parent"
            });
            Assert.That(resB["status"]?.ToString(), Is.EqualTo("success"), resB.ToString(Formatting.None));
            Assert.That(b.transform.parent, Is.EqualTo(p.transform));

            // Unparent by omitting parent*
            var unparent = Exec(new JObject { ["action"] = "set_parent", ["entityId"] = Id(a) });
            Assert.That(unparent["status"]?.ToString(), Is.EqualTo("success"), unparent.ToString(Formatting.None));
            Assert.That(a.transform.parent, Is.Null);

            // Batch set_parent mixing `name` and `childName`
            var batch = Exec(new JObject
            {
                ["action"] = "set_parent",
                ["items"] = new JArray
                {
                    new JObject { ["name"] = "GO_ChildA", ["parentName"] = "GO_Parent" },
                    new JObject { ["childEntityId"] = Id(b) }
                }
            });
            Assert.That(batch["status"]?.ToString(), Is.EqualTo("success"), batch.ToString(Formatting.None));
            Assert.That(a.transform.parent, Is.EqualTo(p.transform));
            Assert.That(b.transform.parent, Is.Null);
        }

        [Test]
        public void SetActive_SetLayer_SetTag_Rename_Duplicate_SetSiblingIndex_Delete()
        {
            var root = new GameObject("GO_OpsRoot");
            var c0 = new GameObject("GO_C0");
            var c1 = new GameObject("GO_C1");
            c0.transform.SetParent(root.transform, false);
            c1.transform.SetParent(root.transform, false);
            GameObjectFinder.InvalidateCache();

            // set_active (single + batch)
            var activeRes = Exec(new JObject { ["action"] = "set_active", ["entityId"] = Id(c0), ["active"] = false });
            Assert.That(activeRes["status"]?.ToString(), Is.EqualTo("success"), activeRes.ToString(Formatting.None));
            Assert.That(c0.activeSelf, Is.False);

            var activeBatch = Exec(new JObject
            {
                ["action"] = "set_active",
                ["items"] = new JArray { new JObject { ["entityId"] = Id(c0), ["active"] = true } }
            });
            Assert.That(activeBatch["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(c0.activeSelf, Is.True);

            // set_layer (single recursive + batch)
            int uiLayer = LayerMask.NameToLayer("UI");
            if (uiLayer >= 0)
            {
                var layerRes = Exec(new JObject
                {
                    ["action"] = "set_layer",
                    ["entityId"] = Id(root),
                    ["layer"] = "UI",
                    ["recursive"] = true
                });
                Assert.That(layerRes["status"]?.ToString(), Is.EqualTo("success"), layerRes.ToString(Formatting.None));
                Assert.That(root.layer, Is.EqualTo(uiLayer));
                Assert.That(c0.layer, Is.EqualTo(uiLayer));
                Assert.That(layerRes["result"]?["childrenUpdated"]?.Value<int>(), Is.EqualTo(2));

                var layerBatch = Exec(new JObject
                {
                    ["action"] = "set_layer",
                    ["items"] = new JArray { new JObject { ["entityId"] = Id(c1), ["layer"] = "Default" } }
                });
                Assert.That(layerBatch["status"]?.ToString(), Is.EqualTo("success"));
                Assert.That(c1.layer, Is.EqualTo(0));
            }

            // set_tag (single + invalid rejected + batch)
            var tagRes = Exec(new JObject { ["action"] = "set_tag", ["entityId"] = Id(c0), ["tag"] = "MainCamera" });
            Assert.That(tagRes["status"]?.ToString(), Is.EqualTo("success"), tagRes.ToString(Formatting.None));
            Assert.That(c0.tag, Is.EqualTo("MainCamera"));

            var badTag = Exec(new JObject { ["action"] = "set_tag", ["entityId"] = Id(c0), ["tag"] = "NoSuchTag_XYZ" });
            Assert.That(badTag["status"]?.ToString(), Is.EqualTo("error"));

            var tagBatch = Exec(new JObject
            {
                ["action"] = "set_tag",
                ["items"] = new JArray { new JObject { ["entityId"] = Id(c1), ["tag"] = "Player" } }
            });
            Assert.That(tagBatch["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(c1.tag, Is.EqualTo("Player"));

            // rename (single + batch)
            var renameRes = Exec(new JObject { ["action"] = "rename", ["entityId"] = Id(c0), ["newName"] = "GO_C0_Renamed" });
            Assert.That(renameRes["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(c0.name, Is.EqualTo("GO_C0_Renamed"));

            var renameBatch = Exec(new JObject
            {
                ["action"] = "rename",
                ["items"] = new JArray { new JObject { ["entityId"] = Id(c1), ["newName"] = "GO_C1_Renamed" } }
            });
            Assert.That(renameBatch["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(c1.name, Is.EqualTo("GO_C1_Renamed"));

            // set_sibling_index (single with clamp + batch)
            var sibRes = Exec(new JObject { ["action"] = "set_sibling_index", ["entityId"] = Id(c0), ["index"] = 99 });
            Assert.That(sibRes["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(sibRes["result"]?["clamped"]?.Value<bool>(), Is.True);
            Assert.That(c0.transform.GetSiblingIndex(), Is.EqualTo(1));

            var sibBatch = Exec(new JObject
            {
                ["action"] = "set_sibling_index",
                ["items"] = new JArray { new JObject { ["entityId"] = Id(c0), ["index"] = 0 } }
            });
            Assert.That(sibBatch["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(c0.transform.GetSiblingIndex(), Is.EqualTo(0));

            // duplicate (single + batch)
            var dupRes = Exec(new JObject { ["action"] = "duplicate", ["entityId"] = Id(c0) });
            Assert.That(dupRes["status"]?.ToString(), Is.EqualTo("success"));
            var copyId = dupRes["result"]?["copyEntityId"]?.ToString();
            Assert.That(dupRes["result"]?["copyName"]?.ToString(), Is.EqualTo("GO_C0_Renamed_Copy"));

            var dupBatch = Exec(new JObject
            {
                ["action"] = "duplicate",
                ["items"] = new JArray { new JObject { ["entityId"] = Id(c1) } }
            });
            Assert.That(dupBatch["status"]?.ToString(), Is.EqualTo("success"));
            var copy2Id = dupBatch["result"]?["results"]?[0]?["copyEntityId"]?.ToString();
            Assert.That(copy2Id, Is.Not.Null.And.Not.Empty);

            // delete (single + batch)
            var delSingle = Exec(new JObject { ["action"] = "delete", ["entityId"] = copyId });
            Assert.That(delSingle["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(UnityObjectIdUtility.EntityIdToObject(copyId), Is.Null);

            var delBatch = Exec(new JObject
            {
                ["action"] = "delete",
                ["items"] = new JArray
                {
                    new JObject { ["entityId"] = copy2Id },
                    new JObject { ["entityId"] = Id(c1) }
                }
            });
            Assert.That(delBatch["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(UnityObjectIdUtility.EntityIdToObject(copy2Id), Is.Null);
        }

        [Test]
        public void DeleteBatch_AcceptsNamesAsWellAsLocators()
        {
            var first = new GameObject("GO_DeleteNameA");
            var second = new GameObject("GO_DeleteNameB");
            GameObjectFinder.InvalidateCache();
            var request = new JObject { ["action"] = "delete", ["items"] = new JArray(first.name, second.name) };
            var preview = DryRun(request);
            Assert.That(preview["valid"]?.Value<bool>(), Is.True, preview.ToString(Formatting.None));
            var result = Exec(request);
            Assert.That(result["status"]?.ToString(), Is.EqualTo("success"), result.ToString(Formatting.None));
            Assert.That(first == null, Is.True);
            Assert.That(second == null, Is.True);
        }

        [Test]
        public void DryRun_And_Plan_ProvideSemanticPlansForWriteActions()
        {
            var target = new GameObject("GO_PlanTarget");
            GameObjectFinder.InvalidateCache();

            var createPlan = Plan(new JObject { ["action"] = "create", ["name"] = "GO_Planned", ["primitiveType"] = "Cube" });
            Assert.That(createPlan["valid"]?.Value<bool>(), Is.True, createPlan.ToString(Formatting.None));
            Assert.That(createPlan["planLevel"]?.ToString(), Is.EqualTo("semantic"));
            Assert.That(createPlan["changes"]?["create"]?.Count(), Is.EqualTo(1));

            var renamePlan = Plan(new JObject { ["action"] = "rename", ["entityId"] = Id(target), ["newName"] = "GO_New" });
            Assert.That(renamePlan["valid"]?.Value<bool>(), Is.True, renamePlan.ToString(Formatting.None));
            Assert.That(renamePlan["planLevel"]?.ToString(), Is.EqualTo("semantic"));

            var badLayerDry = DryRun(new JObject { ["action"] = "set_layer", ["name"] = "GO_PlanTarget", ["layer"] = "NoSuchLayer_Plan" });
            Assert.That(badLayerDry["valid"]?.Value<bool>(), Is.False, badLayerDry.ToString(Formatting.None));

            var badTagDry = DryRun(new JObject { ["action"] = "set_tag", ["name"] = "GO_PlanTarget", ["tag"] = "NoSuchTag_Plan" });
            Assert.That(badTagDry["valid"]?.Value<bool>(), Is.False, badTagDry.ToString(Formatting.None));

            var deletePlan = Plan(new JObject { ["action"] = "delete", ["entityId"] = Id(target) });
            Assert.That(deletePlan["valid"]?.Value<bool>(), Is.True, deletePlan.ToString(Formatting.None));
            Assert.That(deletePlan["planLevel"]?.ToString(), Is.EqualTo("semantic"));
            Assert.That(deletePlan["changes"]?["delete"]?.Count(), Is.EqualTo(1));
        }

        [Test]
        public void ActionGovernance_GuideAllowsReadsBlocksWrites_DeleteIsNeverInSemi()
        {
            new GameObject("GO_Gov");
            GameObjectFinder.InvalidateCache();

            // SemiAuto mode: find/get_info run; delete is NeverInSemi (forbid)
            Assert.That(SkillRouter.TryGetSkill("gameobject", out var skill), Is.True);
            Assert.That(skill.TryGetAction("delete", out var deleteAction), Is.True);
            Assert.That(deleteAction.Operation, Is.EqualTo(SkillOperation.Delete));
            Assert.That(SkillsModeManager.IsForbiddenInSemi(deleteAction), Is.True);

            Assert.That(skill.TryGetAction("find", out var findAction), Is.True);
            Assert.That(findAction.ReadOnly, Is.True);
            Assert.That(findAction.Mode, Is.EqualTo(SkillMode.SemiAuto));

            // Guide profile allows find & get_info, blocks create & delete
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;
            var findRes = Exec(new JObject { ["action"] = "find", ["name"] = "GO_Gov" });
            Assert.That(findRes["status"]?.ToString(), Is.EqualTo("success"), findRes.ToString(Formatting.None));

            var createBlocked = Exec(new JObject { ["action"] = "create", ["name"] = "GO_Blocked" });
            Assert.That(createBlocked["errorCode"]?.ToString(), Is.EqualTo("SURFACE_EXCLUDED"), createBlocked.ToString(Formatting.None));

            // wire=v2 single-action schema filter
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            var schema = JObject.Parse(SkillRouter.GetFilteredSchema("?names=gameobject&action=create&wire=v2"));
            var actionsObj = schema["skills"]?[0]?["actions"] as JObject;
            Assert.That(actionsObj, Is.Not.Null);
            Assert.That(actionsObj.Properties().Select(p => p.Name).ToArray(), Is.EqualTo(new[] { "create" }));
        }

        private static string Id(Object obj) => UnityObjectIdUtility.GetEntityId(obj);

        private static JObject Exec(JObject args) =>
            JObject.Parse(SkillRouter.Execute("gameobject", args.ToString(Formatting.None)));

        private static JObject DryRun(JObject args) =>
            JObject.Parse(SkillRouter.DryRun("gameobject", args.ToString(Formatting.None)));

        private static JObject Plan(JObject args) =>
            JObject.Parse(SkillRouter.Plan("gameobject", args.ToString(Formatting.None)));
    }
}

// Producer:Betsy
