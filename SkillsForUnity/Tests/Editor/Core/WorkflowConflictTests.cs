using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Conflict detection of workflow restores: a restore refuses with WORKFLOW_CONFLICT while changes it would overwrite are
    /// unanswered, skips them under "keep", or overwrites the listed ids. Changes the editor made outside a REST call come from
    /// the journal; another agent's changes come from its steps.
    /// </summary>
    [TestFixture]
    public class WorkflowConflictTests
    {
        private const string AssetRoot = "Assets/__WorkflowTests__";
        private const string AgentA = "WorkflowConflictAgentA";
        private const string AgentB = "WorkflowConflictAgentB";
        private string _tempRoot;
        private bool _autoCleanEnabled;

        [SetUp]
        public void SetUp()
        {
            _autoCleanEnabled = WorkflowAutoCleanConfig.Enabled;
            WorkflowAutoCleanConfig.Enabled = false;

            _tempRoot = Path.Combine(Path.GetTempPath(), "UnitySkillsWorkflowConflictTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
            WorkflowManager.OverrideRootForTests(Path.Combine(_tempRoot, "workflow"));

            if (!AssetDatabase.IsValidFolder(AssetRoot)) AssetDatabase.CreateFolder("Assets", "__WorkflowTests__");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.That(EditorSceneManager.SaveScene(scene, AssetRoot + "/ConflictScene.unity"), Is.True);
        }

        [TearDown]
        public void TearDown()
        {
            WorkflowManager.AbortTask();
            WorkflowManager.OverrideRootForTests(null);
            // The scene that holds the test objects must be closed before its folder can be deleted.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (AssetDatabase.IsValidFolder(AssetRoot)) AssetDatabase.DeleteAsset(AssetRoot);
            AssetDatabase.Refresh();
            try { if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true); } catch { }

            WorkflowAutoCleanConfig.Enabled = _autoCleanEnabled;
        }

        [Test]
        public void UserEdit_RefusesUntilTheConflictIsAnswered()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("gameobject", Args(("action", "create"), ("name", "WcUser"), ("x", 0f)));
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcUser")));
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcUser"), ("posX", 5f)));
                UserEdit("WcUser", 9f);

                var refused = RestoreRaw("wcUser");

                Assert.That(refused.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.WorkflowConflict.ToWireString()), refused.ToString());
                var conflicts = refused.Value<JArray>("conflicts");
                Assert.That(conflicts.Count, Is.EqualTo(1), refused.ToString());
                Assert.That(conflicts[0].Value<string>("by"), Is.EqualTo("user"));
                Assert.That(conflicts[0].Value<string>("target"), Does.StartWith("WcUser"));
                Assert.That(conflicts[0].Value<string>("confidence"), Is.EqualTo("logged"));
                Assert.That(refused.Value<string>("coverage"), Is.EqualTo("full"));
                Assert.That(refused.Value<string>("guard"), Is.Null, "A refused restore takes no guard.");
            }
            Assert.That(X("WcUser"), Is.EqualTo(9f).Within(0.001f), "A refused restore changes nothing.");
        }

        [Test]
        public void UserEdit_KeepLeavesTheUsersProperty()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("gameobject", Args(("action", "create"), ("name", "WcKeep"), ("x", 0f)));
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcKeep")));
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcKeep"), ("posX", 5f)));
                UserEdit("WcKeep", 9f);

                // The user's change is to the position the step also moved: the restore runs and keeps that property, not the target.
                var kept = RestoreOk("wcKeep", "keep");

                Assert.That(kept.Value<int>("merged"), Is.EqualTo(1), kept.ToString());
                Assert.That(kept.Value<int>("skipped"), Is.EqualTo(0), kept.ToString());
                Assert.That(kept.Value<JArray>("skippedItems").ToString(), Does.Contain("(kept: user change k"));
            }
            Assert.That(X("WcKeep"), Is.EqualTo(9f).Within(0.001f), "The user's value stays.");
        }

        [Test]
        public void UserEdit_OverwriteByTheReturnedId_TakesTheCheckpointValue()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("gameobject", Args(("action", "create"), ("name", "WcOverwrite"), ("x", 0f)));
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcOverwrite")));
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcOverwrite"), ("posX", 5f)));
                UserEdit("WcOverwrite", 9f);

                string id = RestoreRaw("wcOverwrite").Value<JArray>("conflicts")[0].Value<string>("id");
                var restored = RestoreOk("wcOverwrite", id);

                Assert.That(restored.Value<int>("failed"), Is.EqualTo(0), restored.ToString());
            }
            Assert.That(X("WcOverwrite"), Is.EqualTo(0f).Within(0.001f));
        }

        [Test]
        public void OtherAgentsStep_IsAStepConflictOfTheRestore()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("gameobject", Args(("action", "create"), ("name", "WcB"), ("x", 0f)));
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcB")));
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcB"), ("posX", 5f)));
            }
            using (SkillsAuditLog.BeginRequestContext(-1, AgentB, true))
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcB"), ("posX", 7f)));

            JArray conflicts;
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                var refused = RestoreRaw("wcB");
                Assert.That(refused.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.WorkflowConflict.ToWireString()), refused.ToString());
                conflicts = refused.Value<JArray>("conflicts");
            }

            Assert.That(conflicts.Count, Is.EqualTo(1), "The journal entry of the other agent's change is covered by its step.");
            Assert.That(conflicts[0].Value<string>("by"), Is.EqualTo(AgentB));
            Assert.That(conflicts[0].Value<string>("what"), Does.Contain("m_LocalPosition.x"), "The step's change is a property conflict now.");
            Assert.That(conflicts[0].Value<string>("confidence"), Is.Null, "A step conflict is not a logged one.");
            Assert.That(X("WcB"), Is.EqualTo(7f).Within(0.001f));
        }

        [Test]
        public void KeepOnACreatedObjectChangedByAnotherAgent_KeepsTheObject()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcCreated")));
                Call("gameobject", Args(("action", "create"), ("name", "WcCreated"), ("x", 0f)));
                WorkflowManager.EndTask();
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcCreated"), ("posX", 5f)));
            }
            using (SkillsAuditLog.BeginRequestContext(-1, AgentB, true))
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcCreated"), ("posX", 7f)));

            JObject restored;
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
                restored = RestoreOk("wcCreated", "keep");

            Assert.That(GameObject.Find("WcCreated"), Is.Not.Null, "Keeping a conflict keeps the created object. " + restored);
            Assert.That(X("WcCreated"), Is.EqualTo(7f).Within(0.001f), "The other agent's position stays.");
            Assert.That(restored.Value<JArray>("skippedItems").ToString(), Does.Contain("WcCreated").And.Contain("(kept: "), restored.ToString());
        }

        [Test]
        public void OverwritingTheLeafOnACreatedObject_DeletesIt()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcCreatedOver")));
                Call("gameobject", Args(("action", "create"), ("name", "WcCreatedOver"), ("x", 0f)));
                WorkflowManager.EndTask();
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcCreatedOver"), ("posX", 5f)));
            }
            using (SkillsAuditLog.BeginRequestContext(-1, AgentB, true))
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcCreatedOver"), ("posX", 7f)));

            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                var refused = RestoreRaw("wcCreatedOver");
                Assert.That(refused.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.WorkflowConflict.ToWireString()), refused.ToString());
                string ids = string.Join(",", refused.Value<JArray>("conflicts").Select(conflict => conflict.Value<string>("id")));

                var restored = RestoreOk("wcCreatedOver", ids);

                Assert.That(restored.Value<int>("failed"), Is.EqualTo(0), restored.ToString());
            }
            Assert.That(GameObject.Find("WcCreatedOver"), Is.Null, "Overwriting the conflict lets the restore delete the object.");
        }

        [Test]
        public void ComponentChangeOnACreatedObjectByAnotherAgent_IsAConflict()
        {
            CreateLampWithIntensityChangedByAgentB("WcLamp", "wcLamp");

            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                var refused = RestoreRaw("wcLamp");
                Assert.That(refused.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.WorkflowConflict.ToWireString()), refused.ToString());
                var conflicts = refused.Value<JArray>("conflicts");
                Assert.That(conflicts.Any(conflict => conflict.Value<string>("target").EndsWith("/Light", StringComparison.Ordinal)), Is.True,
                    refused.ToString());

                var kept = RestoreOk("wcLamp", "keep");
                Assert.That(kept.Value<JArray>("skippedItems").ToString(), Does.Contain("/Light (kept: "), kept.ToString());
            }
            Assert.That(GameObject.Find("WcLamp"), Is.Not.Null, "Keeping the conflict keeps the object.");
            Assert.That(GameObject.Find("WcLamp").GetComponent<Light>().intensity, Is.EqualTo(3f).Within(0.001f), "The other agent's intensity stays.");
        }

        [Test]
        public void ComponentChangeOnACreatedObjectByAnotherAgent_OverwriteDeletesIt()
        {
            CreateLampWithIntensityChangedByAgentB("WcLampOver", "wcLampOver");

            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                var refused = RestoreRaw("wcLampOver");
                Assert.That(refused.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.WorkflowConflict.ToWireString()), refused.ToString());
                string ids = string.Join(",", refused.Value<JArray>("conflicts").Select(conflict => conflict.Value<string>("id")));

                var restored = RestoreOk("wcLampOver", ids);

                Assert.That(restored.Value<int>("failed"), Is.EqualTo(0), restored.ToString());
            }
            Assert.That(GameObject.Find("WcLampOver"), Is.Null, "Overwriting the conflicts lets the restore delete the object.");
        }

        [Test]
        public void ChildCreatedUnderACreatedObjectByAnotherAgent_IsAConflict()
        {
            string lampId;
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcLampChild")));
                var lamp = Call("light", Args(("action", "create"), ("name", "WcLampParent"), ("lightType", "Point")));
                Assert.That(lamp.Value<string>("error"), Is.Null, lamp.ToString());
                WorkflowManager.EndTask();
                lampId = lamp.Value<JObject>("result").Value<string>("entityId");
            }
            using (SkillsAuditLog.BeginRequestContext(-1, AgentB, true))
            {
                // Addressed by entity id: an object created earlier in this test is not always in the name cache.
                var child = Call("gameobject", Args(("action", "create"), ("name", "WcChildOfLamp")));
                Assert.That(child.Value<string>("error"), Is.Null, child.ToString());
                WorkflowManager.EndTask();
                string childId = child.Value<JObject>("result").Value<string>("entityId");
                var parented = Call("gameobject", Args(("action", "set_parent"), ("childEntityId", childId), ("parentEntityId", lampId)));
                Assert.That(parented.Value<string>("error"), Is.Null, parented.ToString());
                WorkflowManager.EndTask();
            }
            Assert.That(GameObject.Find("WcLampParent").transform.Find("WcChildOfLamp"), Is.Not.Null, "The child is parented before the restore.");

            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                var refused = RestoreRaw("wcLampChild");
                Assert.That(refused.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.WorkflowConflict.ToWireString()),
                    refused + "\n" + DescribeHistory());

                var kept = RestoreOk("wcLampChild", "keep");
                Assert.That(kept.Value<JArray>("skippedItems").ToString(), Does.Contain("WcChildOfLamp"), kept.ToString());
            }
            Assert.That(GameObject.Find("WcLampParent"), Is.Not.Null, "Keeping the conflict keeps the object.");
            Assert.That(GameObject.Find("WcLampParent").transform.Find("WcChildOfLamp"), Is.Not.Null, "Keeping the conflict keeps the child.");
        }

        // The steps of the history, for a failure message: seq, agent, tag and the kinds of the snapshots it holds.
        private static string DescribeHistory() =>
            string.Join("\n", WorkflowManager.History.tasks.Select(task =>
                $"s{task.seq} agent={task.agent} tag={task.tag} snapshots=[{string.Join(", ", task.snapshots.Where(snapshot => snapshot != null).Select(snapshot => snapshot.type + ":" + snapshot.objectName + ":" + snapshot.componentTypeName))}]"));

        // A light created after a checkpoint, then given an intensity of 3 by another agent.
        private static void CreateLampWithIntensityChangedByAgentB(string name, string checkpoint)
        {
            string lightId;
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("workflow", Args(("action", "checkpoint"), ("label", checkpoint)));
                var created = Call("light", Args(("action", "create"), ("name", name), ("lightType", "Point")));
                Assert.That(created.Value<string>("error"), Is.Null, created.ToString());
                WorkflowManager.EndTask();
                lightId = created.Value<JObject>("result").Value<string>("entityId");
            }
            using (SkillsAuditLog.BeginRequestContext(-1, AgentB, true))
            {
                var changed = Call("light", Args(("action", "configure"), ("entityId", lightId), ("intensity", 3f)));
                Assert.That(changed.Value<string>("error"), Is.Null, changed.ToString());
            }
        }

        [Test]
        public void NoOtherChange_RestoresInOneCallWithFullCoverage()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("gameobject", Args(("action", "create"), ("name", "WcFree"), ("x", 0f)));
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcFree")));
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcFree"), ("posX", 5f)));

                var restored = RestoreOk("wcFree");

                Assert.That(restored.Value<string>("coverage"), Is.EqualTo("full"));
                Assert.That(restored.Value<int>("failed"), Is.EqualTo(0), restored.ToString());
            }
            Assert.That(X("WcFree"), Is.EqualTo(0f).Within(0.001f));
        }

        [Test]
        public void UndoOfAMiddleStep_ConflictsWithALaterStepOfTheSameCaller()
        {
            string middle;
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("gameobject", Args(("action", "create"), ("name", "WcMid"), ("x", 0f)));
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcMid"), ("posX", 1f)));
                middle = WorkflowManager.History.tasks.Last().DisplayId;
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcMid"), ("posX", 2f)));

                var refused = Call("workflow", Args(("action", "undo_task"), ("taskId", middle)));

                Assert.That(refused.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.WorkflowConflict.ToWireString()), refused.ToString());
                var conflicts = refused.Value<JArray>("conflicts");
                Assert.That(conflicts.Count, Is.EqualTo(1), refused.ToString());
                Assert.That(conflicts[0].Value<string>("by"), Is.EqualTo(AgentA));
                Assert.That(conflicts[0].Value<string>("what"), Does.Contain("m_LocalPosition.x"), "The step's change is a property conflict now.");
            }
            Assert.That(X("WcMid"), Is.EqualTo(2f).Within(0.001f), "The refused undo changes nothing.");
        }

        [Test]
        public void AssetWrittenByTheTask_NoConflictEvenWithAnEditorImport()
        {
            string matPath = AssetRoot + "/ConflictMat.mat";
            JObject restored;
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcMat")));
                Call("material", Args(("action", "create"), ("name", "ConflictMat"), ("savePath", matPath)));
                // The import of the file the task wrote is in the journal, but the file still has the fingerprint the task recorded.
                EditorChangeTrackerService.ResetRestWindowForTests();
                AssetDatabase.Refresh();
                EditorChangeTrackerService.FlushPendingProperties();

                restored = RestoreOk("wcMat");
            }
            Assert.That(restored.Value<int>("failed"), Is.EqualTo(0), restored.ToString());
            Assert.That(File.Exists(matPath), Is.False, "The restore removes the material the task created.");
        }

        [Test]
        public void JournalRotatedPastTheCheckpoint_CoverageIsPartial()
        {
            string savedLogPath = EditorChangeTrackerService.OverrideLogPathForTests;
            EditorChangeTrackerService.OverrideLogPathForTests = Path.Combine(_tempRoot, "editor_changes.jsonl");
            EditorChangeTrackerService.ResetForTests(deleteFile: true);
            try
            {
                // Entries before the checkpoint, so its cursor and the step's are not 0 (0 means the journal has no position to read from).
                for (int i = 0; i < 5; i++)
                    EditorChangeTrackerService.PublishForTests("rotation_probe", "editor");
                using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
                {
                    Call("gameobject", Args(("action", "create"), ("name", "WcPart"), ("x", 0f)));
                    Call("workflow", Args(("action", "checkpoint"), ("label", "wcPart")));
                    Call("gameobject", Args(("action", "set_transform"), ("name", "WcPart"), ("posX", 3f)));
                }
                EditorChangeTrackerService.ResetRestWindowForTests();

                // Enough unrelated entries to rotate the checkpoint's cursor out of the ring and out of the kept segments.
                EditorChangeTrackerService.OverrideSegmentMaxEntriesForTests = 5;
                for (int i = 0; i < 600; i++)
                    EditorChangeTrackerService.PublishForTests("rotation_probe", "editor");

                using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
                {
                    var restored = RestoreOk("wcPart");
                    Assert.That(restored.Value<string>("coverage"), Is.EqualTo("partial"), restored.ToString());
                }
            }
            finally
            {
                EditorChangeTrackerService.OverrideSegmentMaxEntriesForTests = 0;
                EditorChangeTrackerService.ResetForTests(deleteFile: true);
                EditorChangeTrackerService.OverrideLogPathForTests = savedLogPath;
                EditorChangeTrackerService.ReloadForTests();
            }
        }

        [Test]
        public void UnknownConflictsValue_IsSemanticInvalid()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcBad")));
                var response = RestoreRaw("wcBad", "maybe");
                Assert.That(response.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.SemanticInvalid.ToWireString()), response.ToString());
            }
        }

        // Changes the transform the way a person in the Inspector does: outside any REST call, so the journal records it as an editor change.
        [Test]
        public void EditInAWindowTwoCallersShared_IsNotAConflict()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("gameobject", Args(("action", "create"), ("name", "WcMixed"), ("x", 0f)));
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcMixed")));
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcMixed"), ("posX", 5f)));
            }

            try
            {
                // Two callers in one window: the journal cannot tell whose edit it was, so it counts as the caller's own.
                EditorChangeTrackerService.ResetRestWindowForTests();
                using (SkillsAuditLog.BeginRequestContext(-1, AgentB, true))
                    EditorChangeTrackerService.BeginRestExecution();
                using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
                    EditorChangeTrackerService.BeginRestExecution();
                var go = GameObject.Find("WcMixed");
                Undo.RecordObject(go.transform, "Conflict test shared window edit");
                go.transform.position = new Vector3(7f, 0f, 0f);
                Undo.FlushUndoRecordObjects();
                EditorChangeTrackerService.FlushPendingProperties();
            }
            finally
            {
                EditorChangeTrackerService.ResetRestWindowForTests();
            }

            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
                RestoreOk("wcMixed");
            Assert.That(X("WcMixed"), Is.EqualTo(0f).Within(0.001f));
        }

        [Test]
        public void ChangeWithNoJournalTrace_IsAConflictByUnknown()
        {
            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                Call("gameobject", Args(("action", "create"), ("name", "WcTrace"), ("x", 0f)));
                Call("workflow", Args(("action", "checkpoint"), ("label", "wcTrace")));
                Call("gameobject", Args(("action", "set_transform"), ("name", "WcTrace"), ("posX", 5f)));
            }

            // A write that bypasses Undo leaves no journal entry; only the state shows it.
            EditorChangeTrackerService.ResetRestWindowForTests();
            GameObject.Find("WcTrace").transform.position = new Vector3(7f, 0f, 0f);

            using (SkillsAuditLog.BeginRequestContext(-1, AgentA, true))
            {
                var refused = RestoreRaw("wcTrace");
                Assert.That(refused.Value<string>("errorCode"), Is.EqualTo(SkillErrorCode.WorkflowConflict.ToWireString()), refused.ToString());
                Assert.That(refused.Value<JArray>("conflicts")[0].Value<string>("by"), Is.EqualTo("unknown"), refused.ToString());
                RestoreOk("wcTrace", "keep");
            }
            Assert.That(X("WcTrace"), Is.EqualTo(7f).Within(0.001f), "The kept value stays.");
        }

        private static void UserEdit(string name, float x)
        {
            EditorChangeTrackerService.ResetRestWindowForTests();
            var go = GameObject.Find(name);
            Undo.RecordObject(go.transform, "Conflict test user edit");
            go.transform.position = new Vector3(x, 0f, 0f);
            Undo.FlushUndoRecordObjects();
            EditorChangeTrackerService.FlushPendingProperties();
        }

        private static JObject Call(string skill, string json) => JObject.Parse(SkillRouter.Execute(skill, json));

        // The whole response, refusals included.
        private static JObject RestoreRaw(string to, string conflicts = null) =>
            Call("workflow", Args(("action", "restore"), ("to", to), ("conflicts", conflicts)));

        // The success result of a restore, failing the test when the call was refused.
        private static JObject RestoreOk(string to, string conflicts = null)
        {
            var response = RestoreRaw(to, conflicts);
            Assert.That(response.Value<string>("error"), Is.Null, response.ToString());
            return response.Value<JObject>("result");
        }

        private static string Args(params (string Key, object Value)[] values)
        {
            var args = new JObject();
            foreach (var (key, value) in values)
                args[key] = value == null ? null : JToken.FromObject(value);
            return args.ToString();
        }

        private static float X(string name) => GameObject.Find(name).transform.position.x;
    }
}

// Producer:Betsy
