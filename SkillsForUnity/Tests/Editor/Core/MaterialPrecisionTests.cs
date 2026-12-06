using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.SceneManagement;
using UnityEngine;
using PkgInfo = UnityEditor.PackageManager.PackageInfo;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Precision, URP/Built-in shader adaptation, batch, dryRun/plan, entityId, and full action coverage tests
    /// for the consolidated <c>material</c> skill (create, get_info, find, patch, assign, duplicate, delete).
    /// </summary>
    [TestFixture]
    public class MaterialPrecisionTests
    {
        private string ProbeFolder;

        private SkillsOperatingMode _savedMode;
        private SurfaceProfileKind _savedProfile;

        [SetUp]
        public void SetUp()
        {
            _savedMode = SkillsModeManager.CurrentMode;
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var folderName = "__RB_MaterialProbe_" + System.Guid.NewGuid().ToString("N") + "__";
            ProbeFolder = "Assets/" + folderName;
            Assert.That(AssetDatabase.IsValidFolder(ProbeFolder), Is.False);
            AssetDatabase.CreateFolder("Assets", folderName);
        }

        [TearDown]
        public void TearDown()
        {
            if (WorkflowManager.IsRecording) WorkflowManager.AbortTask();
            if (AssetDatabase.IsValidFolder(ProbeFolder))
                AssetDatabase.DeleteAsset(ProbeFolder);

            SkillsModeManager.CurrentMode = _savedMode;
            SkillsSurfaceProfile.Current = _savedProfile;
        }

        // ---------- B1: material:patch color propertyName resolution & URP/Built-in adaptation ----------

        [Test]
        public void PatchColor_ExplicitMissingProperty_IsRejectedAndWritesNothing()
        {
            var (material, path) = CreateUnlitColorAsset("RB_MissingProp");
            var before = material.GetColor("_Color");

            var json = ToJson(MaterialSkills.ManageMaterial("patch", path: path,
                color: "{\"r\":1,\"g\":0,\"b\":0,\"propertyName\":\"_SpecColour\"}"));

            Assert.That(json["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), json.ToString(Formatting.None));
            Assert.That(json["parameter"]?.ToString(), Is.EqualTo("color.propertyName"));
            Assert.That(json["validValues"]?.Values<string>(), Does.Contain("_Color"));
            Assert.That(material.GetColor("_Color"), Is.EqualTo(before));
        }

        [Test]
        public void PatchColor_ExplicitNonColourProperty_IsRejected()
        {
            var shader = Shader.Find("Standard");
            if (shader == null) Assert.Ignore("Standard shader not found in this project.");
            var material = new Material(shader);
            if (!material.HasProperty("_Metallic")) Assert.Ignore("Standard shader does not declare _Metallic.");

            var before = material.GetFloat("_Metallic");
            var go = new GameObject("RB_NonColourProp");
            go.AddComponent<MeshRenderer>().sharedMaterial = material;

            var json = ToJson(MaterialSkills.ManageMaterial("patch", name: go.name,
                color: "{\"r\":1,\"g\":0,\"b\":0,\"propertyName\":\"_Metallic\"}"));

            Assert.That(json["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), json.ToString(Formatting.None));
            Assert.That(json["error"]?.ToString(), Does.Contain("not a colour"));
            Assert.That(material.GetFloat("_Metallic"), Is.EqualTo(before));
        }

        [Test]
        public void PatchColor_MainColourAlias_FallsBackFromBaseColorToColorOnBuiltin()
        {
            var (material, path) = CreateUnlitColorAsset("RB_AliasFallback");

            var json = ToJson(MaterialSkills.ManageMaterial("patch", path: path,
                color: "{\"r\":1,\"g\":0,\"b\":0,\"propertyName\":\"_BaseColor\"}"));

            Assert.That(json["success"]?.Value<bool>(), Is.True, json.ToString(Formatting.None));
            Assert.That(json["propertyUsed"]?.ToString(), Is.EqualTo("_Color"));
            Assert.That(json["propertyRequested"]?.ToString(), Is.EqualTo("_BaseColor"));
            Assert.That(json["warnings"]?.Values<string>().Count(), Is.EqualTo(1));
            Assert.That(material.GetColor("_Color"), Is.EqualTo(new Color(1, 0, 0, 1)));
        }

        [Test]
        public void PatchBaseColor_AutoAdaptsBuiltinAndUrpShaders()
        {
            var (builtinMat, builtinPath) = CreateUnlitColorAsset("RB_BuiltinAdapt");
            var builtinJson = ToJson(MaterialSkills.ManageMaterial("patch", path: builtinPath,
                baseColor: "{\"r\":0.25,\"g\":0.5,\"b\":0.75,\"a\":1}"));

            Assert.That(builtinJson["success"]?.Value<bool>(), Is.True, builtinJson.ToString(Formatting.None));
            Assert.That(builtinJson["propertyUsed"]?.ToString(), Is.EqualTo("_Color"));
            Assert.That(builtinJson["warnings"], Is.Null);
            Assert.That(builtinMat.GetColor("_Color").r, Is.EqualTo(0.25f).Within(1e-4f));

            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit != null)
            {
                var urpPath = $"{ProbeFolder}/RB_UrpAdapt.mat";
                var urpMat = new Material(urpLit);
                AssetDatabase.CreateAsset(urpMat, urpPath);

                var urpJson = ToJson(MaterialSkills.ManageMaterial("patch", path: urpPath,
                    baseColor: "{\"r\":0.8,\"g\":0.2,\"b\":0.1,\"a\":1}"));

                Assert.That(urpJson["success"]?.Value<bool>(), Is.True, urpJson.ToString(Formatting.None));
                Assert.That(urpJson["propertyUsed"]?.ToString(), Is.EqualTo("_BaseColor"));
                Assert.That(urpMat.GetColor("_BaseColor").r, Is.EqualTo(0.8f).Within(1e-4f));
            }
        }

        [Test]
        public void PatchColor_CaseInsensitiveName_ResolvesWithAWarning()
        {
            var (material, path) = CreateUnlitColorAsset("RB_CaseInsensitive");

            var json = ToJson(MaterialSkills.ManageMaterial("patch", path: path,
                color: "{\"r\":0,\"g\":1,\"b\":0,\"propertyName\":\"_color\"}"));

            Assert.That(json["propertyUsed"]?.ToString(), Is.EqualTo("_Color"), json.ToString(Formatting.None));
            Assert.That(json["warnings"], Is.Not.Null);
            Assert.That(material.GetColor("_Color"), Is.EqualTo(new Color(0, 1, 0, 1)));
        }

        [Test]
        public void PatchBatch_ReportsPropertyUsedPerItem_AndRollsBackOnRejectedItem()
        {
            var (material1, path1) = CreateUnlitColorAsset("RB_BatchA");
            var (_, path2) = CreateUnlitColorAsset("RB_BatchB");

            var ok = ToJson(MaterialSkills.ManageMaterial("patch", items:
                $"[{{\"path\":\"{path1}\",\"color\":{{\"r\":1,\"g\":0,\"b\":0}}}},{{\"path\":\"{path2}\",\"baseColor\":[0,1,0,1]}}]"));

            Assert.That(ok["success"]?.Value<bool>(), Is.True, ok.ToString(Formatting.None));
            var okResults = (JArray)ok["results"];
            Assert.That(okResults[0]["propertyUsed"]?.ToString(), Is.EqualTo("_Color"));
            Assert.That(okResults[1]["propertyUsed"]?.ToString(), Is.EqualTo("_Color"));

            var before = material1.GetColor("_Color");
            var fail = ToJson(MaterialSkills.ManageMaterial("patch", items:
                $"[{{\"path\":\"{path1}\",\"color\":{{\"r\":0,\"g\":0,\"b\":1}}}},{{\"path\":\"{path1}\",\"color\":{{\"propertyName\":\"_Nope\",\"r\":1}}}}]"));

            Assert.That(fail["rolledBack"]?.Value<bool>(), Is.True, fail.ToString(Formatting.None));
            var failResults = (JArray)fail["results"];
            Assert.That(failResults[0]["reverted"]?.Value<bool>(), Is.True);
            Assert.That(material1.GetColor("_Color"), Is.EqualTo(before));
        }

        // ---------- B2 & B3: material:create shader fallback & savePath validation ----------

        [Test]
        public void Create_UnknownShader_FallsBackAndSaysSo()
        {
            var json = ToJson(MaterialSkills.ManageMaterial("create", name: "RB_ShaderFallback", shaderName: "No/Such/Shader_7f3", savePath: ProbeFolder));

            Assert.That(json["success"]?.Value<bool>(), Is.True, json.ToString(Formatting.None));
            Assert.That(json["shader"]?.ToString(), Is.Not.Null.And.Not.EqualTo("No/Such/Shader_7f3"));
            Assert.That(json["shaderRequested"]?.ToString(), Is.EqualTo("No/Such/Shader_7f3"));
            Assert.That(json["warnings"]?[0]?.ToString(), Does.Contain("not found"));
        }

        [Test]
        public void Create_KnownShader_HasNoFallbackKeys()
        {
            var json = ToJson(MaterialSkills.ManageMaterial("create", name: "RB_KnownShader", savePath: ProbeFolder));

            Assert.That(json["success"]?.Value<bool>(), Is.True, json.ToString(Formatting.None));
            Assert.That(json["shaderRequested"], Is.Null);
            Assert.That(json["warnings"], Is.Null);
        }

        [Test]
        public void Create_RejectedPackagePath_LeavesNoMaterialAndNoAsset()
        {
            var info = PkgInfo.FindForAssetPath("Packages/com.unity.test-framework/probe.mat");
            if (info == null || info.source == PackageSource.Embedded || info.source == PackageSource.Local)
                Assert.Ignore("com.unity.test-framework is not a read-only package in this project.");

            int materialsBefore = Resources.FindObjectsOfTypeAll<Material>().Length;

            var json = ToJson(MaterialSkills.ManageMaterial("create", name: "RB_RejectedPkg7f3", savePath: "Packages/com.unity.test-framework/RB_RejectedPkg7f3"));

            Assert.That(json["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), json.ToString(Formatting.None));
            Assert.That(json["parameter"]?.ToString(), Is.EqualTo("savePath"));
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>("Packages/com.unity.test-framework/RB_RejectedPkg7f3.mat"), Is.Null);
            Assert.That(Resources.FindObjectsOfTypeAll<Material>().Length, Is.EqualTo(materialsBefore),
                "A rejected savePath must not leave an orphaned in-memory Material.");
        }

        [Test]
        public void Create_UnknownPackagePath_IsRejected()
        {
            var json = ToJson(MaterialSkills.ManageMaterial("create", name: "RB_UnknownPkg7f3", savePath: "Packages/com.nobody.nothing7f3/M"));

            Assert.That(json["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), json.ToString(Formatting.None));
            Assert.That(json["parameter"]?.ToString(), Is.EqualTo("savePath"));
        }

        [Test]
        public void Create_AssetsRoot_WritesAssetsNotAssetsAssets()
        {
            var name = "RB_AssetsRoot_" + System.Guid.NewGuid().ToString("N");
            var path = "Assets/" + name + ".mat";
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(path), Is.Null);
            try
            {
                var json = ToJson(MaterialSkills.ManageMaterial("create", name: name, savePath: "Assets"));
                Assert.That(json["success"]?.Value<bool>(), Is.True, json.ToString(Formatting.None));
                Assert.That(json["path"]?.ToString(), Is.EqualTo(path));
            }
            finally { AssetDatabase.DeleteAsset(path); }
        }

        [Test]
        public void CreateBatch_CreatesMultipleMaterials()
        {
            var items = new JArray(
                new JObject { ["name"] = "RB_BatchMat1", ["savePath"] = ProbeFolder },
                new JObject { ["name"] = "RB_BatchMat2", ["savePath"] = ProbeFolder });
            var json = ToJson(MaterialSkills.ManageMaterial("create", items: items.ToString(Formatting.None)));

            Assert.That(json["success"]?.Value<bool>(), Is.True, json.ToString(Formatting.None));
            Assert.That(json["successCount"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>($"{ProbeFolder}/RB_BatchMat1.mat"), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>($"{ProbeFolder}/RB_BatchMat2.mat"), Is.Not.Null);
        }

        [Test]
        public void Duplicate_SingleAndBatch_UsesPathResolver()
        {
            var sourcePath = $"{ProbeFolder}/RB_DupSource.mat";
            AssetDatabase.CreateAsset(new Material(Shader.Find("Unlit/Color")), sourcePath);

            var single = ToJson(MaterialSkills.ManageMaterial("duplicate",
                sourcePath: sourcePath,
                newName: "RB_DupTarget",
                savePath: ProbeFolder.Replace("Assets/", "Assets\\") + "\\Sub"));

            Assert.That(single["success"]?.Value<bool>(), Is.True, single.ToString(Formatting.None));
            Assert.That(single["path"]?.ToString(), Is.EqualTo($"{ProbeFolder}/Sub/RB_DupTarget.mat"));

            var batch = ToJson(MaterialSkills.ManageMaterial("duplicate", items: new JArray(
                new JObject { ["sourcePath"] = sourcePath, ["newName"] = "RB_DupBatch1", ["savePath"] = ProbeFolder },
                new JObject { ["sourcePath"] = sourcePath, ["newName"] = "RB_DupBatch2", ["savePath"] = ProbeFolder }
            ).ToString(Formatting.None)));

            Assert.That(batch["successCount"]?.Value<int>(), Is.EqualTo(2), batch.ToString(Formatting.None));
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>($"{ProbeFolder}/RB_DupBatch1.mat"), Is.Not.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>($"{ProbeFolder}/RB_DupBatch2.mat"), Is.Not.Null);
        }

        // ---------- B4: emission semantics inside patch ----------

        [Test]
        public void PatchEmission_ZeroIntensity_DisablesEmission_AndOmittedChannelsWarn()
        {
            var (goBatch, matBatch) = CreateCubeWithMaterial("RB_EmitBatchZero");
            var (goSingle, matSingle) = CreateCubeWithMaterial("RB_EmitSingleZero");

            var batchJson = ToJson(MaterialSkills.ManageMaterial("patch",
                items: $"[{{\"name\":\"{goBatch.name}\",\"emission\":{{\"r\":1,\"intensity\":0}}}}]"));
            MaterialSkills.ManageMaterial("patch", name: goSingle.name, emission: "{\"r\":1,\"intensity\":0}");

            Assert.That(batchJson["success"]?.Value<bool>(), Is.True, batchJson.ToString(Formatting.None));
            Assert.That(matBatch.IsKeywordEnabled("_EMISSION"), Is.False);
            Assert.That(matBatch.globalIlluminationFlags, Is.EqualTo(matSingle.globalIlluminationFlags));
            Assert.That(batchJson["results"][0]["emissionEnabled"]?.Value<bool>(), Is.False);

            var (goWarn, _) = CreateCubeWithMaterial("RB_EmitAllOmittedWarn");
            var warnJson = ToJson(MaterialSkills.ManageMaterial("patch", items: new JArray(
                new JObject { ["name"] = goWarn.name, ["emission"] = new JObject() }).ToString(Formatting.None)));
            Assert.That(warnJson["results"]?[0]?["warnings"]?.Values<string>().Count(), Is.EqualTo(1), warnJson.ToString(Formatting.None));

            var (goNoWarn, _) = CreateCubeWithMaterial("RB_EmitAllOmittedNoWarn");
            var noWarnJson = ToJson(MaterialSkills.ManageMaterial("patch", name: goNoWarn.name, emission: "{\"enableEmission\":false}"));
            Assert.That(noWarnJson["warnings"], Is.Null, noWarnJson.ToString(Formatting.None));
            Assert.That(noWarnJson["emissionEnabled"]?.Value<bool>(), Is.False);
        }

        [Test]
        public void PatchColor_PartialChannelsKeepOriginalDefaults_AndRejectIgnoredFields()
        {
            var (material, path) = CreateUnlitColorAsset("PartialDefaults");
            var partial = ToJson(MaterialSkills.ManageMaterial("patch", path: path, color: "{\"r\":0.25}"));
            Assert.That(partial["success"]?.Value<bool>(), Is.True, partial.ToString(Formatting.None));
            var actual = material.GetColor("_Color");
            Assert.That(actual.r, Is.EqualTo(0.25f).Within(0.001f));
            Assert.That(actual.g, Is.EqualTo(1f).Within(0.001f));
            Assert.That(actual.b, Is.EqualTo(1f).Within(0.001f));
            Assert.That(actual.a, Is.EqualTo(1f).Within(0.001f));
            var before = material.GetColor("_Color");
            var bad = ToJson(MaterialSkills.ManageMaterial("patch", path: path,
                baseColor: "{\"r\":0.5,\"propertyName\":\"_Color\"}"));
            Assert.That(bad["error"]?.ToString(), Does.Contain("propertyName"));
            Assert.That(material.GetColor("_Color"), Is.EqualTo(before));
        }

        [Test]
        public void PatchEmission_DefaultsMatchSingleAndBatchCalls()
        {
            var (single, singleMaterial) = CreateCubeWithMaterial("EmissionDefaultsSingle");
            var (batch, batchMaterial) = CreateCubeWithMaterial("EmissionDefaultsBatch");
            var one = ToJson(MaterialSkills.ManageMaterial("patch", name: single.name, emission: "{}"));
            Assert.That(one["success"]?.Value<bool>(), Is.True, one.ToString(Formatting.None));
            Assert.That(singleMaterial.GetColor("_EmissionColor").r, Is.EqualTo(1f).Within(0.001f));
            var many = ToJson(MaterialSkills.ManageMaterial("patch", items: new JArray(
                new JObject { ["name"] = batch.name, ["emission"] = new JObject() }).ToString(Formatting.None)));
            Assert.That(many["success"]?.Value<bool>(), Is.True, many.ToString(Formatting.None));
            Assert.That(batchMaterial.GetColor("_EmissionColor").r, Is.EqualTo(0f).Within(0.001f));
            Assert.That(many["results"]?[0]?["warnings"], Is.Not.Null);
        }

        [Test]
        public void PatchColor_ReadBackReflectsLaterEmissionAndKeywords()
        {
            var (go, material) = CreateCubeWithMaterial("EmissionReadBack");
            var result = ToJson(MaterialSkills.ManageMaterial("patch", name: go.name,
                color: "{\"_Color\":[1,0,0],\"_EmissionColor\":[0,1,0]}",
                emission: "{\"r\":0.2,\"g\":0.3,\"b\":0.4}", keywords: "{\"_EMISSION\":false}"));
            Assert.That(result["success"]?.Value<bool>(), Is.True, result.ToString(Formatting.None));
            var actual = material.GetColor("_EmissionColor");
            Assert.That(result["colors"]?["_EmissionColor"]?["r"]?.Value<float>(), Is.EqualTo(actual.r).Within(0.001f));
            Assert.That(result["colors"]?["_Color"]?["r"]?.Value<float>(), Is.EqualTo(material.GetColor("_Color").r).Within(0.001f));
            Assert.That(result["emissionEnabled"]?.Value<bool>(), Is.EqualTo(material.IsKeywordEnabled("_EMISSION")));
        }

        [Test]
        public void GetInfo_OmitsDisabledSections()
        {
            var (_, path) = CreateUnlitColorAsset("InfoSections");
            var result = ToJson(MaterialSkills.ManageMaterial("get_info", path: path,
                includeProperties: false, includeKeywords: false));
            Assert.That(result["success"]?.Value<bool>(), Is.True, result.ToString(Formatting.None));
            Assert.That(result["properties"], Is.Null);
            Assert.That(result["keywords"], Is.Null);
            Assert.That(result["enabledKeywords"], Is.Null);
            Assert.That(result["commonKeywordStatus"], Is.Null);
        }

        [Test]
        public void PatchBatch_ReadBackReflectsStateAfterDeferredSave()
        {
            var (material, path) = CreateUnlitColorAsset("DeferredSave");
            var items = new JArray(new JObject
            {
                ["path"] = path, ["shader"] = "Standard", ["renderQueue"] = 3000,
                ["keywords"] = new JObject { ["_EMISSION"] = true }
            });
            var result = ToJson(MaterialSkills.ManageMaterial("patch", items: items.ToString(Formatting.None)));
            Assert.That(result["success"]?.Value<bool>(), Is.True, result.ToString(Formatting.None));
            var row = result["results"]?[0];
            Assert.That(row?["renderQueue"]?.Value<int>(), Is.EqualTo(material.renderQueue));
            var reported = row?["keywords"]?.Values<string>().ToArray() ?? new string[0];
            Assert.That(reported.Contains("_EMISSION"), Is.EqualTo(material.IsKeywordEnabled("_EMISSION")));
            if (material.renderQueue != 3000) Assert.That(row?["valueRequested"]?.Value<int>(), Is.EqualTo(3000));
        }

        [Test]
        public void PatchDryRun_ValidatesPropertiesAndTexturesWithoutWriting()
        {
            var (material, path) = CreateUnlitColorAsset("PreviewPatch");
            var before = material.GetColor("_Color");
            var originalShader = material.shader;
            var requests = new[]
            {
                new JObject { ["floats"] = new JObject { ["_NoSuchShaderProperty"] = 1 } },
                new JObject { ["color"] = "not-a-colour" },
                new JObject { ["textures"] = ProbeFolder + "/missing.png", ["shader"] = "Standard" },
            };
            foreach (var request in requests)
            {
                request["action"] = "patch";
                request["path"] = path;
                var dry = JObject.Parse(SkillRouter.DryRun("material", request.ToString(Formatting.None)));
                Assert.That(dry["valid"]?.Value<bool>(), Is.False, dry.ToString(Formatting.None));
                Assert.That(material.shader, Is.EqualTo(originalShader));
                Assert.That(material.GetColor("_Color"), Is.EqualTo(before));
            }
            var valid = new JObject { ["action"] = "patch", ["path"] = path, ["shader"] = "Standard",
                ["floats"] = new JObject { ["_Metallic"] = 0.5 } };
            var validDry = JObject.Parse(SkillRouter.DryRun("material", valid.ToString(Formatting.None)));
            Assert.That(validDry["valid"]?.Value<bool>(), Is.True, validDry.ToString(Formatting.None));
            Assert.That(material.shader, Is.EqualTo(originalShader));
        }

        [Test]
        public void PatchColor_PropertyNameIsCaseInsensitive()
        {
            var (go, material) = CreateCubeWithMaterial("ColorPropertyCase");
            var result = ToJson(MaterialSkills.ManageMaterial("patch", name: go.name,
                color: "{\"r\":0.2,\"g\":0.3,\"b\":0.4,\"PropertyName\":\"_EmissionColor\"}"));
            Assert.That(result["success"]?.Value<bool>(), Is.True, result.ToString(Formatting.None));
            Assert.That(result["propertyUsed"]?.ToString(), Is.EqualTo("_EmissionColor"));
            Assert.That(material.GetColor("_EmissionColor").r, Is.EqualTo(0.2f).Within(0.001f));
        }

        // ---------- Consolidated patch multi-field, get_info, find, assign, delete, entityId, dryRun/plan ----------

        [Test]
        public void Patch_MultiField_ShaderFloatsTilingOffsetKeywordsQueueGiFlags_AllApplyAtomically()
        {
            var standard = Shader.Find("Standard");
            if (standard == null) Assert.Ignore("Standard shader not found in this project.");

            var (material, path) = CreateUnlitColorAsset("RB_MultiPatch");
            var json = ToJson(MaterialSkills.ManageMaterial("patch",
                path: path,
                shader: "Standard",
                baseColor: "{\"r\":0.2,\"g\":0.4,\"b\":0.6,\"a\":1}",
                emission: "{\"r\":1,\"g\":0,\"b\":0}",
                floats: "{\"_Metallic\":0.75,\"_Glossiness\":0.65}",
                tiling: "[2, 3]",
                offset: "{\"x\":0.25,\"y\":0.5}",
                keywords: "{\"_EMISSION\":true}",
                renderQueue: 3000,
                giFlags: "BakedEmissive"));

            Assert.That(json["success"]?.Value<bool>(), Is.True, json.ToString(Formatting.None));
            Assert.That(material.shader.name, Is.EqualTo("Standard"));
            Assert.That(material.GetColor("_Color").r, Is.EqualTo(0.2f).Within(1e-4f));
            Assert.That(material.GetFloat("_Metallic"), Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(material.GetFloat("_Glossiness"), Is.EqualTo(0.65f).Within(1e-4f));
            Assert.That(material.GetTextureScale("_MainTex"), Is.EqualTo(new Vector2(2f, 3f)));
            Assert.That(material.GetTextureOffset("_MainTex"), Is.EqualTo(new Vector2(0.25f, 0.5f)));
            Assert.That(material.IsKeywordEnabled("_EMISSION"), Is.True, json.ToString(Formatting.None));
            Assert.That(json["keywords"]?.Values<string>(), Does.Contain("_EMISSION"));
            Assert.That(json["renderQueue"]?.Value<int>(), Is.EqualTo(material.renderQueue));
            if (material.renderQueue != 3000)
                Assert.That(json["valueRequested"]?.Value<int>(), Is.EqualTo(3000));
            Assert.That((material.globalIlluminationFlags & MaterialGlobalIlluminationFlags.BakedEmissive) != 0, Is.True);
            Assert.That(json["giFlags"]?.ToString(), Is.EqualTo(material.globalIlluminationFlags.ToString()));

            var info = ToJson(MaterialSkills.ManageMaterial("get_info", path: path));
            Assert.That(info["success"]?.Value<bool>(), Is.True, info.ToString(Formatting.None));
            Assert.That(info["shader"]?.ToString(), Is.EqualTo("Standard"));
            Assert.That(info["renderQueue"]?.Value<int>(), Is.EqualTo(material.renderQueue));
            Assert.That(info["giFlags"]?.ToString(), Is.EqualTo(material.globalIlluminationFlags.ToString()));
            Assert.That(info["enabledKeywords"]?.Values<string>(), Does.Contain("_EMISSION"));
            Assert.That(info["commonKeywordStatus"], Is.Not.Empty);
            Assert.That(info["properties"]?["floats"], Is.Not.Empty);
        }

        [Test]
        public void FindAndDelete_WorkAndDeleteSupportsWorkflowRollbackAndNeverInSemi()
        {
            var (_, path1) = CreateUnlitColorAsset("RB_FindAlpha");
            var (_, path2) = CreateUnlitColorAsset("RB_FindBeta");

            var found = ToJson(MaterialSkills.ManageMaterial("find", query: "RB_Find", folder: ProbeFolder, limit: 10));
            Assert.That(found["success"]?.Value<bool>(), Is.True, found.ToString(Formatting.None));
            Assert.That(found["count"]?.Value<int>(), Is.EqualTo(2));
            Assert.That(found["materials"].Select(m => m["path"]?.ToString()), Is.EquivalentTo(new[] { path1, path2 }));

            var task = WorkflowManager.BeginTask("mat-delete-probe", "Delete material probe");
            var deleted = ToJson(MaterialSkills.ManageMaterial("delete", path: path1));
            WorkflowManager.EndTask();

            Assert.That(deleted["success"]?.Value<bool>(), Is.True, deleted.ToString(Formatting.None));
            Assert.That(deleted["deleted"]?.ToString(), Is.EqualTo(path1));
            Assert.That(File.Exists(path1), Is.False);

            Assert.That(WorkflowManager.UndoTask(task.id).success, Is.True);
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(path1), Is.Not.Null);

            // Governance check: delete is NeverInSemi, reads are SemiAuto/ReadOnly
            Assert.That(SkillRouter.TryGetSkill("material", out var skill), Is.True);
            Assert.That(skill.TryGetAction("delete", out var deleteAction), Is.True);
            Assert.That(deleteAction.Operation.HasFlag(SkillOperation.Delete), Is.True);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(deleteAction), Is.True);

            Assert.That(skill.TryGetAction("get_info", out var getInfoAction), Is.True);
            Assert.That(getInfoAction.ReadOnly, Is.True);
            Assert.That(getInfoAction.Mode, Is.EqualTo(SkillMode.SemiAuto));
            Assert.That(skill.TryGetAction("find", out var findAction), Is.True);
            Assert.That(findAction.ReadOnly, Is.True);
            Assert.That(findAction.Mode, Is.EqualTo(SkillMode.SemiAuto));
        }

        [Test]
        public void AssignAndPatch_ByEntityId_AndRouterDryRunPlan()
        {
            var (_, matPath) = CreateUnlitColorAsset("RB_AssignTarget");
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "RB_EntityCube";
            var entityId = UnityObjectIdUtility.GetEntityId(cube);
            GameObjectFinder.InvalidateCache();

            var assignRes = JObject.Parse(SkillRouter.Execute("material", new JObject
            {
                ["action"] = "assign",
                ["entityId"] = entityId,
                ["materialPath"] = matPath
            }.ToString(Formatting.None)));

            Assert.That(assignRes["status"]?.ToString(), Is.EqualTo("success"), assignRes.ToString(Formatting.None));
            Assert.That(cube.GetComponent<Renderer>().sharedMaterial, Is.EqualTo(AssetDatabase.LoadAssetAtPath<Material>(matPath)));

            var patchRes = JObject.Parse(SkillRouter.Execute("material", new JObject
            {
                ["action"] = "patch",
                ["entityId"] = entityId,
                ["baseColor"] = new JObject { ["r"] = 0.1f, ["g"] = 0.9f, ["b"] = 0.2f }
            }.ToString(Formatting.None)));

            Assert.That(patchRes["status"]?.ToString(), Is.EqualTo("success"), patchRes.ToString(Formatting.None));
            Assert.That(AssetDatabase.LoadAssetAtPath<Material>(matPath).GetColor("_Color").g, Is.EqualTo(0.9f).Within(1e-4f));

            // Semantic dryRun & plan checks
            var createDry = JObject.Parse(SkillRouter.DryRun("material", new JObject
            {
                ["action"] = "create",
                ["name"] = "DryMat",
                ["savePath"] = ProbeFolder
            }.ToString(Formatting.None)));
            Assert.That(createDry["valid"]?.Value<bool>(), Is.True, createDry.ToString(Formatting.None));

            var emptyPatchDry = JObject.Parse(SkillRouter.DryRun("material", new JObject
            {
                ["action"] = "patch",
                ["path"] = matPath
            }.ToString(Formatting.None)));
            Assert.That(emptyPatchDry["valid"]?.Value<bool>(), Is.False, emptyPatchDry.ToString(Formatting.None));

            var deleteDry = JObject.Parse(SkillRouter.DryRun("material", new JObject
            {
                ["action"] = "delete",
                ["path"] = matPath
            }.ToString(Formatting.None)));
            Assert.That(deleteDry["valid"]?.Value<bool>(), Is.True, deleteDry.ToString(Formatting.None));
        }

        // ---------- helpers ----------

        private static JObject ToJson(object result) => JObject.Parse(JsonConvert.SerializeObject(result));

        private (Material material, string path) CreateUnlitColorAsset(string name)
        {
            var shader = Shader.Find("Unlit/Color");
            if (shader == null) Assert.Ignore("Unlit/Color shader not found in this project.");
            var path = $"{ProbeFolder}/{name}.mat";
            var material = new Material(shader);
            AssetDatabase.CreateAsset(material, path);
            return (material, path);
        }

        private static (GameObject go, Material material) CreateCubeWithMaterial(string name)
        {
            var shader = Shader.Find("Standard");
            if (shader == null) Assert.Ignore("Standard shader not found in this project.");
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            var material = new Material(shader);
            go.GetComponent<Renderer>().sharedMaterial = material;
            GameObjectFinder.InvalidateCache();
            return (go, material);
        }
    }
}

// Producer:Betsy
