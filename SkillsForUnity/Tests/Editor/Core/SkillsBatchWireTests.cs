using System;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// POST /skills/batch accepts ?wire=: a dry run hands it to every step's SkillRouter.DryRun (v2 step payloads and a
    /// "wire":"v2" envelope), execution accepts and ignores it, and v1 stays byte-for-byte what it was.
    /// </summary>
    [TestFixture]
    public class SkillsBatchWireTests
    {
        private SkillsOperatingMode _savedMode;
        private SurfaceProfileKind _savedProfile;

        [SetUp]
        public void SetUp()
        {
            _savedMode = SkillsModeManager.CurrentMode;
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
        }

        [TearDown]
        public void TearDown()
        {
            SkillsModeManager.CurrentMode = _savedMode;
            SkillsSurfaceProfile.Current = _savedProfile;
        }

        [Test]
        public void DryRunWithWireV2_ReturnsV2StepPayloads()
        {
            var response = SkillsHttpServer.ExecuteBatchCore(OneReadOnlyStep(), null, continueOnError: false,
                dryRun: true, transactional: false, agentId: "tests", wire: 2);

            Assert.That(response["wire"]?.ToString(), Is.EqualTo("v2"));
            var payload = StepPayload(response);
            Assert.That(payload["wire"]?.ToString(), Is.EqualTo("v2"), payload.ToString(Formatting.None));
            Assert.That(payload["skill"]?["flags"], Is.Not.Null, "The v2 skill echo carries a flags array.");
            Assert.That(payload["skill"]?["description"], Is.Null, "The v2 skill echo drops the description.");
        }

        [Test]
        public void DryRunWithoutWire_IsUnchangedV1()
        {
            var response = SkillsHttpServer.ExecuteBatchCore(OneReadOnlyStep(), null, continueOnError: false,
                dryRun: true, transactional: false, agentId: "tests");

            Assert.That(response.Property("wire"), Is.Null);
            var payload = StepPayload(response);
            Assert.That(payload.Property("wire"), Is.Null);
            Assert.That(payload["skill"]?["description"], Is.Not.Null);
        }

        [Test]
        public void ExecutionWithWireV2_IsAcceptedAndIgnored()
        {
            var response = SkillsHttpServer.ExecuteBatchCore(OneReadOnlyStep(), null, continueOnError: false,
                dryRun: false, transactional: false, agentId: "tests", wire: 2);

            Assert.That(response["mode"]?.ToString(), Is.EqualTo("execute"));
            Assert.That(response.Property("wire"), Is.Null,
                "Step results are the skills' own shapes; nothing in an executed batch is v2-shaped.");
            Assert.That(response["executed"]?.Value<int>(), Is.EqualTo(1), response.ToString(Formatting.None));
        }

        [Test]
        public void SummaryRequest_CompactsOnlyRecoverableParameterErrors()
        {
            const string args = "{\"action\":\"set\",\"name\":\"MissingSummaryTarget\",\"componentType\":\"Transform\",\"propertyName\":\"position\",\"vlaue\":\"1,2,3\"}";
            var (fullCode, fullJson) = ProcessRequest("POST", "/skill/component", "", args);
            var (summaryCode, summaryJson) = ProcessRequest("POST", "/skill/component", "?summary=1", args);
            var full = JObject.Parse(fullJson);
            var summary = JObject.Parse(summaryJson);

            Assert.That(summaryCode, Is.EqualTo(fullCode));
            Assert.That(summary["errorCode"]?.ToString(), Is.EqualTo(full["errorCode"]?.ToString()));
            Assert.That(summary["errorCode"]?.ToString(), Is.EqualTo("UNKNOWN_PARAM"));
            Assert.That(summary["details"]?["unknownParams"]?.ToString(), Is.EqualTo(full["details"]?["unknownParams"]?.ToString()));
            Assert.That(summary["details"]?["signatureRef"]?["endpoint"]?.ToString(), Does.Contain("component:set"));
            Assert.That((summary["details"] as JObject)?.Property("parameters"), Is.Null);
            Assert.That(summary["details"]?["allowedParams"]?.ToString(), Is.EqualTo(full["details"]?["allowedParams"]?.ToString()),
                "Summary validation error must keep the lightweight allowedParams list so callers can self-correct in one turn.");
            Assert.That((summary["details"] as JObject)?.Property("validation"), Is.Null);
            Assert.That(summary["suggestedFixes"]?.ToString(), Is.EqualTo(full["suggestedFixes"]?.ToString()));
            Assert.That(summary["retryStrategy"]?.ToString(), Is.EqualTo(full["retryStrategy"]?.ToString()));
            Assert.That(full["details"]?["parameters"], Is.Not.Null, "Omitting summary must keep the legacy complete error.");
        }

        [Test]
        public void BatchSummary_KeepsFourStepTransactionEvidenceAndResolvesRefsBeforeProjection()
        {
            string rootName = "Rig_" + Guid.NewGuid().ToString("N");
            string armName = "Arm_" + Guid.NewGuid().ToString("N");
            const string body = @"{
                'steps':[
                    {'skill':'gameobject','args':{'action':'create','name':'__summary_transaction_rig__'}},
                    {'skill':'gameobject','args':{'action':'create','name':'__summary_transaction_arm__','parentName':{'$ref':'$0.name'}}},
                    {'skill':'component','args':{'action':'add','name':'__summary_transaction_arm__','componentType':'Rigidbody'}},
                    {'skill':'component','args':{'action':'set','name':'__summary_transaction_arm__','componentType':'Rigidbody','propertyName':'mass','value':'9'}}
                ]
            }";
            string request = body.Replace("__summary_transaction_rig__", rootName).Replace("__summary_transaction_arm__", armName);
            try
            {
                var (code, json) = ProcessRequest("POST", "/skills/batch", "?mode=transactional&summary=1", request);
                var response = JObject.Parse(json);
                Assert.That(code, Is.EqualTo(200), json);
                Assert.That(response["status"]?.ToString(), Is.EqualTo("completed"), json);
                Assert.That(response["transactional"]?.Value<bool>(), Is.True, json);
                Assert.That(response["rolledBack"]?.Value<bool>(), Is.False, json);
                Assert.That(response["executed"]?.Value<int>(), Is.EqualTo(4), json);
                Assert.That(response["failed"]?.Value<int>(), Is.Zero, json);
                Assert.That(response["results"]?[0]?["result"]?["entityId"], Is.Not.Null, json);
                Assert.That(response["results"]?[1]?["result"]?["entityId"], Is.Not.Null, json);
                Assert.That(response["results"]?[3]?["result"]?["valueSet"], Is.Not.Null, json);
                Assert.That(response["results"]?[0]?["result"]?["position"], Is.Null,
                    "Root simple create omits default transform readback in summary mode.");
                Assert.That(response["results"]?[1]?["result"]?["position"], Is.Not.Null,
                    "Parented create retains inherited world position in summary mode.");
                var arm = UnityEngine.GameObject.Find(armName);
                Assert.That(arm, Is.Not.Null, "$ref must resolve against the unprojected first step result.");
                Assert.That(arm.transform.parent?.name, Is.EqualTo(rootName));
                Assert.That(arm.GetComponent<UnityEngine.Rigidbody>()?.mass, Is.EqualTo(9f).Within(0.001f));
            }
            finally
            {
                var cleanup = UnityEngine.GameObject.Find(rootName);
                if (cleanup != null) UnityEngine.Object.DestroyImmediate(cleanup);
                var orphan = UnityEngine.GameObject.Find(armName);
                if (orphan != null) UnityEngine.Object.DestroyImmediate(orphan);
            }
        }

        [Test]
        public void BatchSummary_PreservesResolutionNotesAndParentEntityIdWorldPosition()
        {
            string tag = Guid.NewGuid().ToString("N").Substring(0, 8);
            string dupName = "DupParent_" + tag;
            string childA = "AmbigChild_" + tag;
            string childB = "RefChild_" + tag;
            var rootA = new UnityEngine.GameObject("RootA_" + tag);
            var rootB = new UnityEngine.GameObject("RootB_" + tag);
            var p1 = new UnityEngine.GameObject(dupName);
            var p2 = new UnityEngine.GameObject(dupName);
            p1.transform.SetParent(rootA.transform, false);
            p2.transform.SetParent(rootB.transform, false);
            p1.transform.position = new UnityEngine.Vector3(3f, 4f, 5f);
            p2.transform.position = new UnityEngine.Vector3(-1f, -2f, -3f);
            GameObjectFinder.InvalidateCache();
            try
            {
                string body = JsonConvert.SerializeObject(new
                {
                    steps = new object[]
                    {
                        new { skill = "gameobject", args = new { action = "create", name = childA, parentName = dupName } },
                        new { skill = "gameobject", args = new { action = "create", name = childB, parentEntityId = new JObject { ["$ref"] = "$0.entityId" } } }
                    }
                });
                var (code, json) = ProcessRequest("POST", "/skills/batch", "?summary=1", body);
                var response = JObject.Parse(json);
                Assert.That(code, Is.EqualTo(200), json);
                var step0 = response["results"][0];
                Assert.That(step0["resolutionNotes"], Is.Not.Null, "Ambiguous parentName must surface resolutionNotes in batch entry.");
                Assert.That(step0["result"]?["rotation"], Is.Not.Null, "Ambiguous create with resolutionNotes must not be compacted.");

                var step1 = response["results"][1];
                Assert.That(step1["result"]?["entityId"], Is.Not.Null, json);
                Assert.That(step1["result"]?["path"], Is.Not.Null, json);
                Assert.That(step1["result"]?["position"]?["x"]?.Value<float>(), Is.EqualTo(3f).Within(0.01f),
                    "Parented create via parentEntityId must keep inherited world position.");
                Assert.That(step1["result"]?["rotation"], Is.Null,
                    "Unambiguous parentEntityId create should still compact away redundant rotation/scale fields.");
            }
            finally
            {
                if (rootA != null) UnityEngine.Object.DestroyImmediate(rootA);
                if (rootB != null) UnityEngine.Object.DestroyImmediate(rootB);
            }
        }

        [Test]
        public void Summary_PreservesReadResultsAndAllNonemptyValidationBuckets()
        {
            const string body = @"{'steps':[
                {'skill':'gameobject','args':{'action':'find','name':'NoMatchesForSummaryTest'}},
                {'skill':'component','args':{'action':'set','name':'MissingSummaryTarget','vlaue':2}}
            ]}";
            var full = JObject.Parse(ProcessRequest("POST", "/skills/batch", "", body).ResponseJson);
            var brief = JObject.Parse(ProcessRequest("POST", "/skills/batch", "?summary=true", body).ResponseJson);
            Assert.That(JToken.DeepEquals(full["results"][0], brief["results"][0]), Is.True);
            var original = (JObject)full["results"][1]["error"]["details"]["validation"];
            var details = brief["results"][1]["error"]["details"];
            foreach (var field in original.Properties())
                if (field.Value.Type != JTokenType.Null)
                    Assert.That(JToken.DeepEquals(field.Value, details[field.Name]), Is.True, field.Name);
            Assert.That(details["parameters"], Is.Null);
            Assert.That(details["unknownParams"], Is.Not.Null);
        }

        [Test]
        public void SummaryParameterOnDryRun_LeavesPreviewPayloadComplete()
        {
            var (code, json) = ProcessRequest("POST", "/skills/batch", "?mode=dryRun&summary=1",
                "{ 'steps':[{'skill':'scene','args':{'action':'get_info'}}] }");
            var response = JObject.Parse(json);
            Assert.That(code, Is.EqualTo(200), json);
            Assert.That(response["dryRun"]?.Value<bool>(), Is.True, json);
            Assert.That(StepPayload(response)["skill"]?["description"], Is.Not.Null);
        }

        [Test]
        public void BatchEndpoint_AcceptsWireInTheQueryString()
        {
            var (statusCode, responseJson) = ProcessRequest("POST", "/skills/batch", "?mode=dryRun&wire=v2", OneReadOnlyStepBody());

            Assert.That(statusCode, Is.EqualTo(200), "wire used to be rejected as UNKNOWN_PARAM: " + responseJson);
            Assert.That(JObject.Parse(responseJson)["wire"]?.ToString(), Is.EqualTo("v2"));
        }

        [Test]
        public void WireInTheBody_IsRejectedWithAHint()
        {
            string body = JsonConvert.SerializeObject(new
            {
                steps = new[] { new { skill = "scene", args = new { action = "get_info" } } },
                wire = "v2",
            });

            var (statusCode, responseJson) = ProcessRequest("POST", "/skills/batch", "?mode=dryRun", body);
            var response = JObject.Parse(responseJson);

            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(response["errorCode"]?.ToString(), Is.EqualTo("UNKNOWN_PARAM"));
            StringAssert.Contains("query parameter", response["details"]?["unknownParams"]?[0]?["hint"]?.ToString());
        }

        // ---------- helpers ----------

        [Test]
        public void PreviewChecksReferencesAgainstTheSelectedAction()
        {
            var steps = JArray.Parse(@"[
                { 'skill':'gameobject', 'args':{ 'action':{ '$param':'query' }, 'name':'Probe' } },
                { 'skill':'gameobject', 'args':{ 'action':'get_info', 'entityId':{ '$ref':'$0.entityId' } } }
            ]");
            var response = SkillsHttpServer.ExecuteBatchCore(steps, new JObject { ["query"] = " find " },
                continueOnError: false, dryRun: true, transactional: false, agentId: "tests", wire: 2);
            var warnings = response["results"][1]["result"]?["validation"]?["warnings"];
            Assert.That(warnings?.ToString(), Does.Contain("field 'entityId'"), response.ToString());
        }

        [TestCase("ui_runtime", "interact")]
        [TestCase("play_scenario", "input_simulate")]
        public void RuntimeEventsCannotBeRolledBack(string skill, string action)
        {
            Assert.That(SkillsHttpServer.IsRuntimeInvocationSkill(skill, action), Is.True);
        }

        [TestCase("ui_runtime", "{\"action\":\"interact\",\"operation\":\"click\",\"uiDocument\":\"Menu\",\"elementName\":\"Confirm\"}")]
        [TestCase("play_scenario", "{\"action\":\"input_simulate\",\"device\":\"Keyboard\",\"control\":\"space\"}")]
        [TestCase("play_scenario", "{\"action\":\"play_capture\"}")]
        public void RuntimeEventPlansUseTheirOwnParameters(string skill, string args)
        {
            var plan = JObject.Parse(SkillRouter.Plan(skill, args));
            Assert.That(plan.Value<bool>("valid"), Is.True, plan.ToString());
            Assert.That(plan["runtimePreview"], Is.Null, plan.ToString());
        }

        [Test]
        public void TransactionPrecheckResolvesStaticActionSlots()
        {
            const string body = @"{ 'params':{ 'op':' read ' }, 'steps':[
                { 'skill':'script','args':{ 'action':{ '$param':'op' },'scriptPath':'Assets/Missing.cs' } }
            ] }";
            var (code, response) = ProcessRequest("POST", "/skills/batch", "?mode=transactional", body);
            Assert.That(code, Is.EqualTo(200), response);
            Assert.That(JObject.Parse(response)["transactional"]?.Value<bool>(), Is.True, response);
        }

        [TestCase("unity_2d", "tilemap_paint", "changed", "painted")]
        [TestCase("localization", "entry_set", "entries")]
        public void SchemaReportsTheActualBatchResult(string skill, string action, params string[] fields)
        {
            foreach (var query in new[] { "?wire=v2", $"?wire=v2&names={skill}&action={action}" })
            {
                var schema = JObject.Parse(SkillRouter.GetFilteredSchema(query));
                var entries = (JArray)schema["skills"];
                var entry = System.Linq.Enumerable.Single(entries, row => (string)row["name"] == skill);
                var outputs = (entry["actions"][action]["batchOutputs"] ?? schema["batchOutputs"]) as JArray;
                Assert.That(outputs?.Values<string>(), Is.EquivalentTo(fields), query);
            }
        }

        private static JArray OneReadOnlyStep() => new JArray
        {
            new JObject { ["skill"] = "scene", ["args"] = new JObject { ["action"] = "get_info" } },
        };

        private static string OneReadOnlyStepBody() => new JObject { ["steps"] = OneReadOnlyStep() }.ToString(Formatting.None);

        private static JObject StepPayload(JObject response)
        {
            var step = (JObject)((JArray)response["results"])[0];
            var payload = (step["result"] ?? step["error"]) as JObject;
            Assert.That(payload, Is.Not.Null, step.ToString(Formatting.None));
            return payload;
        }

        /// <summary>Drives the real main-thread handler (SkillsHttpServer.ProcessJob), as ReviewFixRouterTests does.</summary>
        private static (int StatusCode, string ResponseJson) ProcessRequest(string httpMethod, string path, string query, string body)
        {
            var jobType = typeof(SkillsHttpServer).GetNestedType("RequestJob", BindingFlags.NonPublic);
            Assert.That(jobType, Is.Not.Null, "SkillsHttpServer.RequestJob was renamed.");

            var job = Activator.CreateInstance(jobType, nonPublic: true);
            jobType.GetField("HttpMethod").SetValue(job, httpMethod);
            jobType.GetField("Path").SetValue(job, path);
            jobType.GetField("QueryString").SetValue(job, query);
            jobType.GetField("Body").SetValue(job, body);
            jobType.GetField("StatusCode").SetValue(job, 200);

            var processJob = typeof(SkillsHttpServer).GetMethod("ProcessJob", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(processJob, Is.Not.Null, "SkillsHttpServer.ProcessJob was renamed.");
            processJob.Invoke(null, new[] { job });

            return ((int)jobType.GetField("StatusCode").GetValue(job), (string)jobType.GetField("ResponseJson").GetValue(job));
        }
    }
}

// Producer:Betsy
