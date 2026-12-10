using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class RuntimeScenarioTests
    {
        private readonly List<string> _jobs = new List<string>();
        private bool _playing, _background;
        private int _frame, _dispatches;
        private JObject _logs;

        [SetUp]
        public void SetUp()
        {
            _playing = false; _background = false; _frame = 0; _dispatches = 0;
            _logs = new JObject { ["complete"] = true, ["Logs"] = new JArray() };
            RuntimeScenarioService.PlayingForTests = () => _playing;
            RuntimeScenarioService.SetPlayingForTests = value => _playing = value;
            RuntimeScenarioService.BackgroundForTests = () => _background;
            RuntimeScenarioService.SetBackgroundForTests = value => _background = value;
            RuntimeScenarioService.FrameForTests = () => _frame;
            RuntimeScenarioService.LogWindowForTests = () => _logs;
            RuntimeScenarioService.LogSeqForTests = () => 10;
            RuntimeScenarioService.ExecuteForTests = (skill, args) => { _dispatches++; return "{\"status\":\"success\",\"result\":{\"value\":12}}"; };
            ServerAvailabilityHelper.CompilationInProgressOverrideForTests = false;
            RuntimeScenarioService.CompileFailedForTests = () => false;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var id in _jobs) BatchPersistence.RemoveJob(id);
            _jobs.Clear();
            RuntimeScenarioService.PlayingForTests = null;
            RuntimeScenarioService.SetPlayingForTests = null;
            RuntimeScenarioService.BackgroundForTests = null;
            RuntimeScenarioService.SetBackgroundForTests = null;
            RuntimeScenarioService.FrameForTests = null;
            RuntimeScenarioService.LogWindowForTests = null;
            RuntimeScenarioService.LogSeqForTests = null;
            RuntimeScenarioService.ExecuteForTests = null;
            ServerAvailabilityHelper.CompilationInProgressOverrideForTests = null;
            RuntimeScenarioService.CompileFailedForTests = null;
            GameObjectFinder.InvalidateCache();
            BatchPersistence.FlushIfDirty();
        }

        private BatchJobRecord Start(string steps)
        {
            var response = JObject.FromObject(RuntimeScenarioService.Start(steps, "edit", 30));
            Assert.That(response["error"], Is.Null, response.ToString());
            string id = response.Value<string>("jobId"); _jobs.Add(id);
            return AsyncJobService.Get(id);
        }
        private const string Assertion = "{\"kind\":\"assert\",\"skill\":\"editor\",\"args\":{\"action\":\"get_state\"},\"select\":\"value\",\"expected\":12}";

        private BatchJobRecord StartPlay(int timeoutSeconds)
        {
            var response = JObject.FromObject(RuntimeScenarioService.Start("[" + Assertion + "]", "play", timeoutSeconds));
            Assert.That(response["error"], Is.Null, response.ToString());
            string id = response.Value<string>("jobId"); _jobs.Add(id);
            _playing = false;
            return AsyncJobService.Get(id);
        }

        [Test]
        public void PreviewHasNoDispatchJobsOrEditorStateChanges()
        {
            int count = BatchPersistence.ListJobs(100).Length;
            var result = JObject.FromObject(RuntimeScenarioService.Preview("[" + Assertion + "]", "play", 30));
            Assert.That(result.Value<bool>("valid"), Is.True);
            Assert.That(_dispatches, Is.Zero);
            Assert.That(_playing, Is.False);
            Assert.That(_background, Is.False);
            Assert.That(BatchPersistence.ListJobs(100).Length, Is.EqualTo(count));
            Assert.That(((JObject)RuntimeScenarioService.Preview("[" + Assertion + "]", "invalid", 30))["error"], Is.Not.Null);
        }

        [Test]
        public void RealRouterReadEnvelopeIsUnwrappedByScenario()
        {
            RuntimeScenarioService.ExecuteForTests = null;
            var steps = new JArray(new JObject { ["kind"] = "assert", ["skill"] = "editor",
                ["args"] = new JObject { ["action"] = "get_state" },
                ["select"] = "isPlaying", ["expected"] = UnityEditor.EditorApplication.isPlaying });
            var job = Start(steps.ToString());
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("completed"), job.error);
            Assert.That(job.resultData["passed"], Is.True);
        }

        [Test]
        public void RealRouterDryRunDoesNotDispatchOrCreateJobs()
        {
            int before = BatchPersistence.ListJobs(100).Length;
            var args = new JObject { ["action"] = "run", ["steps"] = "[" + Assertion + "]", ["executionMode"] = "edit" };
            var preview = JObject.Parse(SkillRouter.DryRun("play_scenario", args.ToString()));
            Assert.That(preview.Value<string>("status"), Is.EqualTo("dryRun"), preview.ToString());
            Assert.That(preview.Value<bool>("valid"), Is.True, preview.ToString());
            Assert.That(_dispatches, Is.Zero);
            Assert.That(BatchPersistence.ListJobs(100).Length, Is.EqualTo(before));
            Assert.That(_playing, Is.False);
        }

        [Test]
        public void RealRouterScenarioInvokesWithNativeArgumentsAndAssertsReturnValue()
        {
            using var prefs = ProjectPrefsTestScope.InMemory();
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            RuntimeScenarioService.ExecuteForTests = null;
            _playing = true;
            var previousPlaying = ComponentInvocationService.PlayingOverrideForTests;
            ComponentInvocationService.PlayingOverrideForTests = true;
            try
            {
                var steps = new JArray(
                    new JObject
                    {
                        ["kind"] = "invoke", ["skill"] = "component",
                        ["args"] = new JObject
                        {
                            ["action"] = "invoke", ["componentType"] = "System.Math", ["methodName"] = "Abs",
                            ["isStatic"] = true, ["executionMode"] = "play", ["parameterTypes"] = "[\"System.Int32\"]",
                            ["arguments"] = new JArray(-7)
                        }
                    },
                    new JObject { ["kind"] = "assert", ["select"] = "returnValue", ["expected"] = 7 });
                var args = new JObject { ["action"] = "run", ["steps"] = steps, ["executionMode"] = "play" };
                var preview = JObject.Parse(SkillRouter.DryRun("play_scenario", args.ToString()));
                Assert.That(preview.Value<bool>("valid"), Is.True, preview.ToString());

                var response = JObject.Parse(SkillRouter.Execute("play_scenario", args.ToString()));
                Assert.That(response.Value<string>("status"), Is.EqualTo("success"), response.ToString());
                string id = response["result"].Value<string>("jobId");
                Assert.That(id, Is.Not.Empty, response.ToString());
                _jobs.Add(id);
                var job = AsyncJobService.Get(id);
                AsyncJobService.Pump(id);
                Assert.That(job.metadata.TryGetValue("childJobId", out var childId), Is.True, job.resultData["steps"].ToString());
                _jobs.Add((string)childId);
                AsyncJobService.Pump((string)childId);
                for (int i = 0; i < 3; i++)
                    AsyncJobService.Pump(id);

                Assert.That(job.status, Is.EqualTo("completed"), job.resultData["steps"].ToString());
                var results = (JArray)job.resultData["steps"];
                Assert.That(results[1].Value<int>("actual"), Is.EqualTo(7));
                Assert.That(job.resultData["passed"], Is.True);
            }
            finally
            {
                ComponentInvocationService.PlayingOverrideForTests = previousPlaying;
            }
        }

        [Test]
        public void ScenarioFindsCloneByNameAfterInvocation()
        {
            using var prefs = ProjectPrefsTestScope.InMemory();
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            RuntimeScenarioService.ExecuteForTests = null;
            var source = new GameObject("ScenarioSource-" + Guid.NewGuid().ToString("N"));
            string cloneName = source.name + "(Clone)";
            GameObject clone = null;
            try
            {
                GameObjectFinder.InvalidateCache();
                Assert.That(GameObjectFinder.GetSceneObjects(), Does.Contain(source));
                var observation = GameObjectCondition("name", cloneName);
                var steps = new JArray(
                    new JObject
                    {
                        ["kind"] = "invoke", ["skill"] = "component",
                        ["args"] = new JObject
                        {
                            ["action"] = "invoke", ["componentType"] = typeof(Object).FullName,
                            ["methodName"] = "Instantiate", ["isStatic"] = true, ["executionMode"] = "edit",
                            ["parameterTypes"] = new JArray(typeof(Object).FullName),
                            ["arguments"] = new JArray(new JObject { ["referencePath"] = source.name })
                        }
                    },
                    observation);
                var job = Start(steps.ToString());
                AsyncJobService.Pump(job.jobId);
                Assert.That(job.metadata.TryGetValue("childJobId", out var childId), Is.True, job.resultData["steps"].ToString());
                _jobs.Add((string)childId);
                AsyncJobService.Pump((string)childId);

                clone = source.scene.GetRootGameObjects().SingleOrDefault(go => go.name == cloneName);
                Assert.That(clone, Is.Not.Null, "Unity must have created the clone before the scenario read.");
                var child = AsyncJobService.Get((string)childId);
                Assert.That(child.status, Is.EqualTo("completed"), child.error);
                var returned = (JObject)child.resultData["returnValue"];
                Assert.That(returned.Value<string>("entityId"), Is.EqualTo(UnityObjectIdUtility.GetEntityId(clone)));
                Assert.That(returned.Value<string>("name"), Is.EqualTo(cloneName));

                AsyncJobService.Pump(job.jobId);
                AsyncJobService.Pump(job.jobId);
                AsyncJobService.Pump(job.jobId);
                Assert.That(job.status, Is.EqualTo("completed"), job.resultData["steps"].ToString());
                Assert.That(((JArray)job.resultData["steps"])[1].Value<string>("actual"), Is.EqualTo(cloneName));
            }
            finally
            {
                if (clone != null) Object.DestroyImmediate(clone);
                Object.DestroyImmediate(source);
            }
        }

        [TestCase("name", SurfaceProfileKind.Guide)]
        [TestCase("path", SurfaceProfileKind.NoSceneAuthoring)]
        public void ScenarioWaitsForObjectCreatedAfterFirstObservation(string locator, SurfaceProfileKind profile)
        {
            using var prefs = ProjectPrefsTestScope.InMemory();
            SkillsSurfaceProfile.Current = profile;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Approval;
            RuntimeScenarioService.ExecuteForTests = null;
            string targetName = "ScenarioLateObject-" + Guid.NewGuid().ToString("N");
            var job = Start(new JArray(GameObjectCondition(locator, targetName)).ToString());

            GameObjectFinder.InvalidateCache();
            AsyncJobService.Pump(job.jobId);
            Assert.That(job.status, Is.EqualTo("queued").Or.EqualTo("running"), job.resultData["steps"].ToString());
            Assert.That(Convert.ToInt32(job.metadata["stepIndex"]), Is.Zero);
            Assert.That((JArray)job.resultData["steps"], Is.Empty);

            var target = new GameObject(targetName);
            try
            {
                AsyncJobService.Pump(job.jobId);
                AsyncJobService.Pump(job.jobId);
                Assert.That(job.status, Is.EqualTo("completed"), job.resultData["steps"].ToString());
                Assert.That(((JArray)job.resultData["steps"])[0].Value<string>("actual"), Is.EqualTo(targetName));
            }
            finally
            {
                Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void ScenarioTimeoutRetainsMissingObjectResponse()
        {
            RuntimeScenarioService.ExecuteForTests = null;
            string targetName = "ScenarioMissing-" + Guid.NewGuid().ToString("N");
            var job = Start(new JArray(GameObjectCondition("name", targetName)).ToString());
            long deadline = Convert.ToInt64(job.metadata["deadlineTicks"]);

            AsyncJobService.Pump(job.jobId);
            Assert.That(job.status, Is.EqualTo("queued").Or.EqualTo("running"), job.resultData["steps"].ToString());
            Assert.That(Convert.ToInt32(job.metadata["stepIndex"]), Is.Zero);
            Assert.That(Convert.ToInt64(job.metadata["deadlineTicks"]), Is.EqualTo(deadline));

            job.metadata["deadlineTicks"] = DateTime.UtcNow.AddSeconds(-1).Ticks;
            AsyncJobService.Pump(job.jobId);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(job.currentStage, Is.EqualTo("timeout"));
            Assert.That((JArray)job.resultData["steps"], Is.Empty);
            var actual = (JObject)job.resultData["lastConditionActual"];
            Assert.That(actual.Value<string>("errorCode"), Is.EqualTo("TARGET_NOT_FOUND"));
            Assert.That(actual.Value<string>("error"), Does.Contain(targetName));
        }

        [Test]
        public void ScenarioAssertionFailsImmediatelyForMissingObject()
        {
            RuntimeScenarioService.ExecuteForTests = null;
            var step = GameObjectCondition("name", "ScenarioMissing-" + Guid.NewGuid().ToString("N"));
            step["kind"] = "assert";
            var job = Start(new JArray(step).ToString());

            AsyncJobService.Pump(job.jobId);
            Assert.That(job.status, Is.EqualTo("failed"));
            var actual = (JObject)((JArray)job.resultData["steps"])[0]["actual"];
            Assert.That(actual.Value<string>("errorCode"), Is.EqualTo("TARGET_NOT_FOUND"));
        }

        [Test]
        public void ScenarioConditionFailsImmediatelyForAmbiguousName()
        {
            RuntimeScenarioService.ExecuteForTests = null;
            string name = "ScenarioAmbiguous-" + Guid.NewGuid().ToString("N");
            var first = new GameObject(name + " Left");
            var second = new GameObject(name + " Right");
            try
            {
                GameObjectFinder.InvalidateCache();
                var job = Start(new JArray(GameObjectCondition("name", name)).ToString());
                AsyncJobService.Pump(job.jobId);
                Assert.That(job.status, Is.EqualTo("failed"));
                var actual = (JObject)((JArray)job.resultData["steps"])[0]["actual"];
                Assert.That(actual.Value<string>("errorCode"), Is.EqualTo("TARGET_NOT_FOUND"));
                Assert.That((JArray)actual["candidates"], Has.Count.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(second);
                Object.DestroyImmediate(first);
            }
        }

        private static JObject GameObjectCondition(string locator, string targetName) => new JObject
        {
            ["kind"] = "wait_condition", ["skill"] = "gameobject",
            ["args"] = new JObject { ["action"] = "get_info", [locator] = targetName },
            ["select"] = "name", ["expected"] = targetName
        };

        [Test]
        public void RuntimeStepsUseTheirFixedSkillsAndFrameCaptureIsSynchronous()
        {
            var steps = new JArray(
                new JObject { ["kind"] = "ui_interact", ["args"] = new JObject { ["operation"] = "click" } },
                new JObject { ["kind"] = "input", ["args"] = new JObject { ["device"] = "Keyboard", ["control"] = "space" } },
                new JObject { ["kind"] = "capture_frame" },
                new JObject { ["kind"] = "assert", ["select"] = "success", ["expected"] = true });
            var targets = new List<string>();
            RuntimeScenarioService.ExecuteForTests = (skill, arguments) =>
            {
                var args = JObject.Parse(arguments);
                targets.Add(skill + ":" + args.Value<string>("action"));
                if (skill == "visual_capture")
                {
                    Assert.That(args.Value<bool>("synchronous"), Is.True);
                    Assert.That(args.Value<bool>("returnImage"), Is.False);
                    Assert.That(args.Value<string>("filename"), Does.EndWith("-2.png"));
                }
                return "{\"status\":\"success\",\"result\":{\"success\":true}}";
            };
            _playing = true;
            var response = JObject.FromObject(RuntimeScenarioService.Start(steps.ToString(), "play", 30));
            var id = response.Value<string>("jobId");
            Assert.That(id, Is.Not.Null, response.ToString());
            _jobs.Add(id);
            var job = AsyncJobService.Get(id);
            for (int i = 0; i <= steps.Count; i++)
                RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("completed"), job.error);
            Assert.That(targets, Is.EqualTo(new[] { "ui_runtime:interact", "play_scenario:input_simulate", "visual_capture:screenshot" }));
        }

        [Test]
        public void RuntimeToolkitPickingHonorsOverlappingPanelOrder()
        {
            var targetObject = new GameObject("UIToolkit target document");
            var overlayObject = new GameObject("UIToolkit overlay document");
            var targetSettings = ScriptableObject.CreateInstance<PanelSettings>();
            var overlaySettings = ScriptableObject.CreateInstance<PanelSettings>();
            try
            {
                overlaySettings.sortingOrder = 20;
                var target = AddPanelContent(targetObject, targetSettings, "target-control");
                var overlay = AddPanelContent(overlayObject, overlaySettings, "covering-element");
                var point = new Vector2(20, 20);
                Assert.That(target.panel.Pick(point), Is.SameAs(target));
                IPanel[] TestedPanels() => UiRuntimeSkills.GetScreenPanels()?.Where(panel =>
                    ReferenceEquals(panel, target.panel) || ReferenceEquals(panel, overlay.panel)).ToArray();

                var panels = TestedPanels();
                Assert.That(panels, Does.Contain(overlay.panel));
                Assert.That(panels, Does.Contain(target.panel));
                Assert.That(UiRuntimeSkills.FindToolkitBlocker(target, point, panels), Does.EndWith("/covering-element"));

                overlaySettings.sortingOrder = -20;
                Assert.That(UiRuntimeSkills.FindToolkitBlocker(target, point, TestedPanels()), Is.Null);

                overlaySettings.sortingOrder = 20;
                overlay.pickingMode = PickingMode.Ignore;
                Assert.That(UiRuntimeSkills.FindToolkitBlocker(target, point, TestedPanels()), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(overlayObject);
                Object.DestroyImmediate(targetObject);
                Object.DestroyImmediate(overlaySettings);
                Object.DestroyImmediate(targetSettings);
            }
        }

        private static VisualElement AddPanelContent(GameObject owner, PanelSettings settings, string name)
        {
            owner.SetActive(false);
            var document = owner.AddComponent<UIDocument>();
            document.panelSettings = settings;
            owner.SetActive(true);
            var root = document.rootVisualElement;
            var panelRoot = root.panel.visualTree;
            foreach (var container in new[] { panelRoot, root })
            {
                container.style.width = 100;
                container.style.height = 100;
                container.pickingMode = PickingMode.Ignore;
            }
            var element = new VisualElement { name = name };
            element.style.width = 40;
            element.style.height = 40;
            root.Add(element);
            return element;
        }

        [Test]
        public void InvocationOnlyCannotClaimValidationPassed()
        {
            Assert.Throws<ArgumentException>(() => RuntimeScenarioService.ValidateSteps(JArray.Parse("[{\"kind\":\"wait_seconds\",\"seconds\":0}]")));
        }

        [Test]
        public void MutableReadAndLifecycleInvocationAreRejectedWithoutExecution()
        {
            Assert.Throws<ArgumentException>(() => RuntimeScenarioService.ValidateSteps(JArray.Parse("[{\"kind\":\"assert\",\"skill\":\"editor\",\"args\":{\"action\":\"play\"},\"expected\":true}]")));
            Assert.Throws<ArgumentException>(() => RuntimeScenarioService.ValidateSteps(JArray.Parse("[{\"kind\":\"invoke\",\"skill\":\"editor\",\"args\":{\"action\":\"play\"}}," + Assertion + "]")));
            Assert.That(_dispatches, Is.Zero);
            Assert.That(_playing, Is.False);
        }

        [Test]
        public void ReadOnlyComponentActionRunsEvenWhenItsSkillAlsoHasWriters()
        {
            string seenAction = null;
            RuntimeScenarioService.ExecuteForTests = (skill, args) =>
            {
                _dispatches++;
                if (skill == "component") seenAction = JObject.Parse(args).Value<string>("action");
                return "{\"status\":\"success\",\"result\":{\"value\":12}}";
            };
            var steps = "[{\"kind\":\"read\",\"skill\":\"component\",\"args\":{\"action\":\"get\",\"name\":\"Probe\"}}," + Assertion + "]";
            var job = Start(steps);
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("completed"), job.error);
            Assert.That(seenAction, Is.EqualTo("get"));
            Assert.That(_dispatches, Is.EqualTo(2));
        }

        [Test]
        public void MutatingComponentActionCannotRunAsAReadStep()
        {
            var steps = JArray.Parse("[{\"kind\":\"read\",\"skill\":\"component\",\"args\":{\"action\":\"set\"}}," + Assertion + "]");
            Assert.Throws<ArgumentException>(() => RuntimeScenarioService.ValidateSteps(steps));

            ((JObject)steps[0]["args"])["action"] = "get";
            var job = Start(steps.ToString());
            ((JObject)steps[0]["args"])["action"] = "set";
            job.metadata["steps"] = steps.ToString();
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(_dispatches, Is.Zero);
        }

        [Test]
        public void AssertionRecordsActualExpectedAndRestoresBackground()
        {
            var job = Start("[" + Assertion + "]");
            Assert.That(_background, Is.True);
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("completed"));
            Assert.That(job.resultData["passed"], Is.True);
            Assert.That(_background, Is.False);
            var step = ((JArray)job.resultData["steps"])[0];
            Assert.That(step.Value<int>("actual"), Is.EqualTo(12));
            Assert.That(step.Value<int>("expected"), Is.EqualTo(12));
        }

        [TestCase("assert", "MODE_FORBIDDEN")]
        [TestCase("wait_condition", "MODE_FORBIDDEN")]
        [TestCase("wait_condition", "SURFACE_EXCLUDED")]
        [TestCase("wait_condition", "SEMANTIC_INVALID")]
        public void RouterErrorStopsScenarioWithoutRetrying(string kind, string code)
        {
            RuntimeScenarioService.ExecuteForTests = (skill, args) =>
            {
                _dispatches++;
                return new JObject { ["status"] = "error", ["errorCode"] = code, ["error"] = "refused" }.ToString();
            };
            var step = JObject.Parse(Assertion);
            step["kind"] = kind;
            var job = Start(new JArray(step).ToString());
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(_dispatches, Is.EqualTo(1));
            Assert.That(job.resultData["passed"], Is.False);
            var actual = (JObject)((JArray)job.resultData["steps"])[0]["actual"];
            Assert.That(actual.Value<string>("errorCode"), Is.EqualTo(code));
        }

        [TestCase("interrupted")]
        [TestCase("timeout")]
        public void ChildUncertaintyPropagatesAndPreventsReplay(string stage)
        {
            var child = AsyncJobService.CreateJob("component_invoke", stage, "fixture", true);
            _jobs.Add(child.jobId);
            child.status = "failed";
            child.currentStage = stage;
            RuntimeScenarioService.ExecuteForTests = (skill, args) => "{\"status\":\"success\",\"result\":{\"jobId\":\"" + child.jobId + "\"}}";
            var job = Start("[{\"kind\":\"invoke\",\"skill\":\"component\",\"args\":{\"action\":\"invoke\"}}," + Assertion + "]");
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(job.currentStage, Is.EqualTo(stage));
            Assert.That(job.resultData["executionUncertain"], Is.True);
        }

        [Test]
        public void AsyncDispatchRestoresCapturedAuditIdentity()
        {
            BatchJobRecord job;
            using (SkillsAuditLog.BeginRequestContext(12345, "fixture-agent", true))
                job = Start("[" + Assertion + "]");
            string seen = null;
            RuntimeScenarioService.ExecuteForTests = (skill, args) =>
            {
                seen = SkillsAuditLog.CaptureRequestContext().FallbackAgentId;
                return "{\"status\":\"success\",\"result\":{\"value\":12}}";
            };
            RuntimeScenarioService.Process(job);
            Assert.That(seen, Is.EqualTo("fixture-agent"));
        }

        [Test]
        public void StartedStepAfterReloadIsInterruptedWithoutDispatch()
        {
            var job = Start("[" + Assertion + "]");
            job.metadata["stepExecuting"] = true;
            RuntimeScenarioService.Process(job);
            Assert.That(job.currentStage, Is.EqualTo("interrupted"));
            Assert.That(_dispatches, Is.Zero);
        }

        [Test]
        public void ReadOnlyStepAdvancesInMemoryWithoutFlushing()
        {
            var job = Start("[" + Assertion + "," + Assertion + "]");
            BatchPersistence.FlushIfDirty();
            RuntimeScenarioService.Process(job);
            Assert.That(Convert.ToInt32(job.metadata["stepIndex"]), Is.EqualTo(1));
            Assert.That(job.metadata.ContainsKey("stepExecuting") && Convert.ToBoolean(job.metadata["stepExecuting"]), Is.False);
            Assert.That(BatchPersistence.HasUnflushedChangesForTests, Is.True);
            BatchPersistence.FlushIfDirty();
            Assert.That(BatchPersistence.HasUnflushedChangesForTests, Is.False);
        }

        [Test]
        public void InvokeStepIsFlushedBeforeDispatchAndAfterIt()
        {
            var job = Start("[{\"kind\":\"invoke\",\"skill\":\"component\",\"args\":{\"action\":\"invoke\"}}," + Assertion + "]");
            bool flushedAtDispatch = false, markedAtDispatch = false;
            RuntimeScenarioService.ExecuteForTests = (skill, args) =>
            {
                flushedAtDispatch = !BatchPersistence.HasUnflushedChangesForTests;
                markedAtDispatch = Convert.ToBoolean(job.metadata["stepExecuting"]);
                return "{\"status\":\"success\",\"result\":{\"value\":12}}";
            };
            RuntimeScenarioService.Process(job);
            Assert.That(flushedAtDispatch, Is.True);
            Assert.That(markedAtDispatch, Is.True);
            Assert.That(Convert.ToInt32(job.metadata["stepIndex"]), Is.EqualTo(1));
            Assert.That(BatchPersistence.HasUnflushedChangesForTests, Is.False);
        }

        [Test]
        public void FramesWaitForActualFrameCounter()
        {
            var job = Start("[{\"kind\":\"wait_frames\",\"frames\":2}," + Assertion + "]");
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            Assert.That(Convert.ToInt32(job.metadata["stepIndex"]), Is.Zero);
            _frame = 2;
            RuntimeScenarioService.Process(job);
            Assert.That(Convert.ToInt32(job.metadata["stepIndex"]), Is.EqualTo(1));
        }

        [Test]
        public void ConditionPollingKeepsActualForTimeoutEvidence()
        {
            var job = Start("[{\"kind\":\"wait_condition\",\"skill\":\"editor\",\"args\":{\"action\":\"get_state\"},\"select\":\"value\",\"expected\":99}]");
            RuntimeScenarioService.Process(job);
            Assert.That(_dispatches, Is.EqualTo(1));
            Assert.That(((JToken)job.resultData["lastConditionActual"]).Value<int>(), Is.EqualTo(12));
            job.metadata["deadlineTicks"] = DateTime.UtcNow.AddSeconds(-1).Ticks;
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(_dispatches, Is.EqualTo(1));
        }

        [Test]
        public void PlayEntryDeadlineIsIndependentOfScenarioBudget()
        {
            var job = StartPlay(1);
            RuntimeScenarioService.Process(job);
            Assert.That(job.metadata["scenarioStage"], Is.EqualTo("entering_play_mode"));
            Assert.That(job.status, Is.Not.EqualTo("failed"));
            long deadline = Convert.ToInt64(job.metadata["deadlineTicks"]);
            Assert.That(Math.Abs(deadline - DateTime.UtcNow.AddSeconds(RuntimeScenarioService.PlayEntryTimeoutSeconds).Ticks), Is.LessThan(TimeSpan.FromSeconds(5).Ticks));
        }

        [Test]
        public void RunningStageResetsDeadlineToScenarioBudget()
        {
            var job = StartPlay(1);
            _playing = true;
            RuntimeScenarioService.Process(job);
            Assert.That(job.metadata["scenarioStage"], Is.EqualTo("running"));
            long deadline = Convert.ToInt64(job.metadata["deadlineTicks"]);
            Assert.That(Math.Abs(deadline - DateTime.UtcNow.AddSeconds(1).Ticks), Is.LessThan(TimeSpan.FromSeconds(5).Ticks));
        }

        [Test]
        public void EnteringPlayModePastDeadlineFailsWithPlayEntryMessage()
        {
            var job = StartPlay(30);
            job.metadata["deadlineTicks"] = DateTime.UtcNow.AddSeconds(-1).Ticks;
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(job.resultData["error"], Is.EqualTo("Play Mode did not start within 300 s; steps will not be replayed."));
            Assert.That(_dispatches, Is.EqualTo(0));
        }

        [Test]
        public void LegacyEnteringJobKeepsScenarioTimeoutMessage()
        {
            var job = StartPlay(30);
            job.metadata.Remove("timeoutSeconds");
            job.metadata["deadlineTicks"] = DateTime.UtcNow.AddSeconds(-1).Ticks;
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(job.resultData["error"], Is.EqualTo("Scenario timeout; steps will not be replayed."));
        }

        [Test]
        public void PlayScenarioIsRejectedWhileScriptsHaveCompileErrors()
        {
            RuntimeScenarioService.CompileFailedForTests = () => true;
            int count = BatchPersistence.ListJobs(int.MaxValue).Length;
            var response = JObject.FromObject(RuntimeScenarioService.Start("[" + Assertion + "]", "play", 30));
            Assert.That(response.Value<string>("error"), Does.Contain("compile errors"), response.ToString());
            Assert.That(BatchPersistence.ListJobs(int.MaxValue).Length, Is.EqualTo(count));
            Assert.That(_playing, Is.False);
            Assert.That(_dispatches, Is.Zero);
            Assert.That(Start("[" + Assertion + "]").status, Is.Not.EqualTo("failed"));
        }

        [TestCase(false, false)]
        [TestCase(true, true)]
        public void ErrorsOrCoverageGapsPreventVerifiedPass(bool complete, bool error)
        {
            _logs["complete"] = complete;
            if (error) ((JArray)_logs["Logs"]).Add(new JObject { ["type"] = "Exception", ["message"] = "fixture" });
            var job = Start("[" + Assertion + "]");
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(job.resultData["passed"], Is.False);
        }

        [Test]
        public void TruncatedCompleteWindowWithoutErrorsStillPasses()
        {
            _logs["hasMore"] = true;
            var job = Start("[" + Assertion + "]");
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("completed"));
            Assert.That(job.resultData["passed"], Is.True);
        }

        [Test]
        public void TruncatedWindowWithExceptionStillFails()
        {
            _logs["hasMore"] = true;
            ((JArray)_logs["Logs"]).Add(new JObject { ["type"] = "Exception", ["message"] = "fixture" });
            var job = Start("[" + Assertion + "]");
            RuntimeScenarioService.Process(job);
            RuntimeScenarioService.Process(job);
            Assert.That(job.status, Is.EqualTo("failed"));
            Assert.That(job.resultData["passed"], Is.False);
        }

        [Test]
        public void CancellationRestoresOwnedPlayAndBackgroundThroughSeams()
        {
            var job = Start("[" + Assertion + "]");
            job.metadata["startedPlayMode"] = true;
            _playing = true;
            RuntimeScenarioService.NotifyCancelled(job);
            Assert.That(_playing, Is.False);
            Assert.That(_background, Is.False);
            Assert.That(job.resultData["notReplayed"], Is.True);
        }

        [Test]
        public void CancellationPreservesPreexistingPlayMode()
        {
            var job = Start("[" + Assertion + "]");
            _playing = true;
            RuntimeScenarioService.NotifyCancelled(job);
            Assert.That(_playing, Is.True);
        }

        [Test]
        public void NumericToleranceAppliesRecursivelyAndMissingIsNotNull()
        {
            Assert.That(RuntimeScenarioService.Matches(JToken.Parse("{\"x\":[1.01,2]}"), JToken.Parse("{\"x\":[1,2]}"), .02), Is.True);
            Assert.That(RuntimeScenarioService.Matches(JToken.Parse("{\"x\":[1.1,2]}"), JToken.Parse("{\"x\":[1,2]}"), .02), Is.False);
            Assert.That(RuntimeScenarioService.Matches(null, JValue.CreateNull(), 0), Is.False);
        }

        [Test]
        public void RuntimeOperationsAreExcludedFromTransactionalBatchesByPureSeam()
        {
            Assert.That(SkillsHttpServer.IsRuntimeInvocationSkill("component", "invoke"), Is.True);
            Assert.That(SkillsHttpServer.IsRuntimeInvocationSkill("play_scenario", "run"), Is.True);
            Assert.That(SkillsHttpServer.IsRuntimeInvocationSkill("component", "get_methods"), Is.False);
        }
    }
}

// Producer:Betsy
