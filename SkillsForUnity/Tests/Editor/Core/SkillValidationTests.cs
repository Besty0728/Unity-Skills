using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class SkillValidationTests
    {
        [Test]
        public void Execute_WithUnknownTransformParameters_ReturnsStructuredErrorAndSuggestions()
        {
            var response = JObject.Parse(SkillRouter.Execute("gameobject", @"{""action"":""set_transform"",""x"":0,""y"":1,""z"":2}"));

            Assert.That(response["status"]?.ToString(), Is.EqualTo("error"));
            StringAssert.Contains("Unknown parameters", response["error"]?.ToString());

            var unknownParams = (JArray)response["details"]?["unknownParams"];
            Assert.That(unknownParams, Is.Not.Null);
            Assert.That(unknownParams.Count, Is.EqualTo(3));

            AssertSuggestion(unknownParams, "x", "posX");
            AssertSuggestion(unknownParams, "y", "posY");
            AssertSuggestion(unknownParams, "z", "posZ");
        }

        [Test]
        public void Execute_WithUnknownShaderParameter_SuggestsCanonicalParameter()
        {
            var response = JObject.Parse(SkillRouter.Execute("shader", @"{""action"":""list"",""shaderName"":""Standard""}"));

            Assert.That(response["status"]?.ToString(), Is.EqualTo("error"));

            var unknownParams = (JArray)response["details"]?["unknownParams"];
            Assert.That(unknownParams, Is.Not.Null);
            Assert.That(unknownParams.Count, Is.EqualTo(1));
            AssertSuggestion(unknownParams, "shaderName", "searchName");
        }

        [Test]
        public void Plan_WithTimelineAssetPath_ReturnsSemanticValidationError()
        {
            var response = JObject.Parse(SkillRouter.Plan("timeline", @"{""action"":""get_info"",""path"":""Assets/TL.playable""}"));

            Assert.That(response["status"]?.ToString(), Is.EqualTo("plan"));
            Assert.That(response["valid"]?.Value<bool>(), Is.False);

            var validation = (JObject)response["validation"];
            var semanticErrors = (JArray)validation["semanticErrors"];
            Assert.That(semanticErrors, Is.Not.Null);
            Assert.That(semanticErrors.Count, Is.GreaterThan(0));

            var firstError = (JObject)semanticErrors[0];
            Assert.That(firstError["field"]?.ToString(), Is.EqualTo("path"));
            // "field" is SemanticErrors's established key; "parameter" is UnknownParams's. Both must carry the
            // same value now, so a consumer reading either convention gets the right answer.
            Assert.That(firstError["parameter"]?.ToString(), Is.EqualTo("path"));
            StringAssert.Contains("not an Assets resource path", firstError["error"]?.ToString());
        }

        [Test]
        public void Plan_WithUnresolvableEntityId_ReportsFieldAndParameterKeys()
        {
            // An entityId that names nothing is reported under both semanticErrors keys, "field" and "parameter":
            // the router's synthetic locator once emitted only "parameter", so a skill's own analyzer re-reporting the
            // same failed lookup under "field" was never recognized as a duplicate. animator:get_info declares entityId
            // itself, so SkillPlanningService.ApplyEntityIdLocatorChecks reports it, with the synthetic locator's wording.
            var response = JObject.Parse(SkillRouter.Plan("animator", @"{""action"":""get_info"",""entityId"":""does-not-exist""}"));

            Assert.That(response["valid"]?.Value<bool>(), Is.False);

            var validation = (JObject)response["validation"];
            var semanticErrors = (JArray)validation["semanticErrors"];
            Assert.That(semanticErrors, Is.Not.Null.And.Not.Empty);

            var firstError = (JObject)semanticErrors[0];
            Assert.That(firstError["field"]?.ToString(), Is.EqualTo("entityId"));
            Assert.That(firstError["parameter"]?.ToString(), Is.EqualTo("entityId"));
            StringAssert.Contains("Object not found for entityId", firstError["error"]?.ToString());
        }

        [TestCase(@"{""verbose"":""banana""}", "verbose")]
        [TestCase(@"{""offset"":""abc""}", "offset")]
        [TestCase(@"{""limit"":-1}", "limit")]
        [TestCase(@"{""pageOffset"":-1}", "pageOffset")]
        [TestCase(@"{""pageLimit"":0}", "pageLimit")]
        public void DryRun_WithMalformedReservedParameter_MatchesExecuteRejection(string json, string parameterName)
        {
            // editor:tags declares no parameters of its own, so none of these five reserved envelope names
            // can be its literal parameter - the request body is only ever read by the reserved-parameter path.
            var args = JObject.Parse(json);
            args["action"] = "tags";
            string body = args.ToString(Formatting.None);
            var dry = JObject.Parse(SkillRouter.DryRun("editor", body));
            Assert.That(dry["valid"]?.Value<bool>(), Is.False,
                $"dryRun must reject a malformed '{parameterName}' the same way Execute would - " +
                "previewing a call that Execute would refuse is exactly what dryRun is for.");

            var typeErrors = (JArray)dry["validation"]?["typeErrors"];
            Assert.That(typeErrors, Is.Not.Null.And.Not.Empty);
            Assert.That(typeErrors.OfType<JObject>().Select(entry => entry["parameter"]?.ToString()),
                Does.Contain(parameterName));

            // Same body, no ?mode=dryRun: Execute must still refuse it (the contract dryRun is now agreeing with).
            var executed = JObject.Parse(SkillRouter.Execute("editor", body));
            Assert.That(executed["status"]?.ToString(), Is.EqualTo("error"));
            Assert.That(executed["errorCode"]?.ToString(), Is.EqualTo("TYPE_MISMATCH"));
        }

        [Test]
        public void MaterialCreate_DeclaresNameAsRequired()
        {
            // Canary: isolates metadata attachment from the validation-pipeline computation below. If this ever
            // fails, the attribute itself isn't reaching the registry (reflection/registration bug); if only the
            // tests below fail while this one passes, the bug is downstream in IsParameterRequired/ValidateParameters.
            Assert.That(SkillRouter.TryGetSkill("material", out var skill), Is.True, "material is not registered.");
            Assert.That(skill.TryGetAction("create", out var action), Is.True);
            Assert.That(action.RequiredParams, Is.Not.Null.And.Contains("name"));
        }

        [Test]
        public void MaterialCreate_MissingName_ReportsMissingParam()
        {
            // material:create.name has no CLR default and was never declared RequiredParams, so an omitted
            // name used to sail through dryRun as valid and fail deep inside (a null Material.name).
            var dry = JObject.Parse(SkillRouter.DryRun("material", "{\"action\":\"create\"}"));
            Assert.That(dry["valid"]?.Value<bool>(), Is.False, dry.ToString(Formatting.None));
            var missingParams = (JArray)dry["validation"]?["missingParams"];
            Assert.That(missingParams?.Select(token => token.ToString()), Does.Contain("name"),
                dry.ToString(Formatting.None));

            var executed = JObject.Parse(SkillRouter.Execute("material", "{\"action\":\"create\"}"));
            Assert.That(executed["status"]?.ToString(), Is.EqualTo("error"), executed.ToString(Formatting.None));
            Assert.That(executed["errorCode"]?.ToString(), Is.EqualTo("MISSING_PARAM"));
        }

        [Test]
        public void MaterialCreate_WithNameProvided_StillSucceeds()
        {
            // Adding the guard must not touch the behaviour of a call that already provides name: in-memory
            // (no savePath) so the test writes nothing to disk.
            var response = JObject.Parse(SkillRouter.Execute("material",
                @"{""action"":""create"",""name"":""__m7_missing_param_probe__""}"));
            var result = response["result"];
            Assert.That(result?["success"]?.Value<bool>(), Is.True, response.ToString(Formatting.None));
            Assert.That(result?["name"]?.ToString(), Is.EqualTo("__m7_missing_param_probe__"));

            var created = UnityObjectIdUtility.EntityIdToObject(result["entityId"]?.ToString());
            if (created != null)
                UnityEngine.Object.DestroyImmediate(created);
        }

        [Test]
        public void SmartReferenceBind_MissingTargetName_ReportsMissingParam()
        {
            // One of the target locators is required; the planner reports a useful field even when no name is given.
            var dry = JObject.Parse(SkillRouter.DryRun("scene_layout",
                @"{""action"":""auto_bind"",""componentName"":""Transform"",""fieldName"":""spawns""}"));
            Assert.That(dry["valid"]?.Value<bool>(), Is.False);
            var semanticErrors = (JArray)dry["validation"]?["semanticErrors"];
            Assert.That(semanticErrors?.Any(error => (string)error["parameter"] == "targetName"), Is.True);
        }

        [Test]
        public void ScriptReplace_OmittedReplace_DeletesMatchesInsteadOfThrowing()
        {
            // Regex.Replace(input, pattern, replacement, ...) throws ArgumentNullException on a null replacement
            // (confirmed against the .NET docs), unlike string.Replace(old, null) which already treats it as a
            // delete - so isRegex=true with replace omitted used to crash instead of deleting every match.
            // Calls ScriptSkills.ScriptReplace directly (same pattern as ScriptCreateContentTests). Unlike
            // WriteNewScriptFile, ScriptReplace itself runs Validate.SafePath on scriptPath, which rejects
            // anything outside Assets/ or Packages/ - so, unlike that sibling test, this one cannot use a plain
            // OS temp path and must write under Assets/. ".txt" (not ".cs") keeps AssetDatabase.ImportAsset from
            // ever treating it as a script to compile, so there is still no domain-reload risk.
            var relativePath = $"Assets/UnitySkillsTests_Temp/ScriptReplaceProbe_{Guid.NewGuid():N}.txt";
            var absolutePath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolutePath));
            File.WriteAllText(absolutePath, "aXbXc");
            string jobId = null;
            try
            {
                object result = null;
                Assert.DoesNotThrow(() =>
                {
                    result = ScriptSkills.ManageScript("replace", scriptPath: relativePath, find: "X", replace: null, isRegex: true, checkCompile: false);
                });

                Assert.That(File.ReadAllText(absolutePath), Is.EqualTo("abc"),
                    "Omitted replace must delete every match, matching string.Replace's own null-replacement behaviour.");

                var resultObject = JObject.FromObject(result);
                Assert.That(resultObject["replacements"]?.Value<int>(), Is.EqualTo(2), resultObject.ToString(Formatting.None));
                jobId = resultObject["jobId"]?.ToString();
            }
            finally
            {
                if (!string.IsNullOrEmpty(jobId))
                    BatchPersistence.RemoveJob(jobId);
                AssetDatabase.DeleteAsset(relativePath);
                try { File.Delete(absolutePath); } catch { }
            }
        }

        private static void AssertSuggestion(JArray unknownParams, string parameterName, string expectedSuggestion)
        {
            var entry = unknownParams
                .OfType<JObject>()
                .FirstOrDefault(item => item["parameter"]?.ToString() == parameterName);

            Assert.That(entry, Is.Not.Null, $"未找到未知参数 {parameterName}");

            var suggestions = entry["suggestions"] as JArray;
            Assert.That(suggestions, Is.Not.Null.And.Not.Empty, $"参数 {parameterName} 缺少 suggestions");
            Assert.That(suggestions.Select(token => token.ToString()), Does.Contain(expectedSuggestion));
        }
    }
}

// Producer:Betsy
