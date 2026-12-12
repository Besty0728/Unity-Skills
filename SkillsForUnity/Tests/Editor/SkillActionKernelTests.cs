using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnitySkills.Tests.Core;

namespace UnitySkills.Tests
{
    /// <summary>
    /// End-to-end and unit coverage for the v3.5.0 <c>skill:action</c> governance kernel:
    /// <list type="bullet">
    /// <item><see cref="SkillActionAttribute"/> / <see cref="UnitySkillAttribute.SharedParams"/> discovery and metadata validation</item>
    /// <item>Backwards compatibility for single-action <c>[UnitySkill]</c> methods</item>
    /// <item>Action resolution, fuzzy suggestions, scoped parameter validation, and <c>SupportsBatchItems</c> <c>items[]</c> validation</item>
    /// <item>Exact gate ordering in <c>SkillRouter.Execute</c></item>
    /// <item><see cref="SkillsSurfaceProfile"/> action-level gating, visible-action pruning, and <c>editor:execute_menu</c> escape hatch</item>
    /// <item><see cref="SkillsModeManager"/> <c>skill:action</c> + wildcard allowlist, NeverInSemi, and Plan B one-shot grants</item>
    /// <item><see cref="DryRunPolicyService"/>, <see cref="ConfirmationTokenService"/>, <see cref="SkillsAuditLog"/> (<c>action</c> + <c>permissionKey</c>), and <see cref="WorkflowManager"/> (<c>policy.PermissionKey</c>)</item>
    /// <item><c>wire=v2</c> action-grouped schema, <c>?action=</c> single-action pruning, and <c>/skills/recommend</c> action indexing + <c>recommendedDocs</c></item>
    /// <item><see cref="SkillPlanningService"/> <c>skillName:action</c> registration with <c>skillName</c> fallback</item>
    /// </list>
    /// </summary>
    [TestFixture]
    public class SkillActionKernelTests
    {
        private const string ProbeSkillName = "kernel_probe_resource";
        private const string WriteOnlyProbeName = "kernel_probe_writeonly";
        private const string EditorProbeName = "editor";
        private const string SingleProbeName = "kernel_probe_single";

        private ModePreferenceSnapshot _modePreferences;
        private SurfaceProfileKind _savedProfile;
        private string _tempWorkflowRoot;

        // Track invocations on the probe skills so tests verify side effects never run past a rejecting gate.
        private static readonly List<(string action, string name, string items)> _invocations =
            new List<(string action, string name, string items)>();

        [OneTimeSetUp]
        public void OneTimeSetUp() => _modePreferences = ModePreferenceSnapshot.Capture();

        [OneTimeTearDown]
        public void OneTimeTearDown() => _modePreferences.Restore();

        [SetUp]
        public void SetUp()
        {
            _invocations.Clear();
            SkillsModeManager.ResetForTests();
            SkillsModeManager.ExistingInstallOverrideForTests = false;
            SkillsAuditLog.ResetForTests();
            DryRunPolicyService.OverrideForTests = DryRunPolicy.Off;
            DryRunPolicyService.ResetTokensForTests();
            ConfirmationTokenService.RequireConfirmationOverrideForTests = false;

            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
        }

        [TearDown]
        public void TearDown()
        {
            SkillsSurfaceProfile.Current = _savedProfile;
            DryRunPolicyService.OverrideForTests = null;
            DryRunPolicyService.ResetTokensForTests();
            ConfirmationTokenService.RequireConfirmationOverrideForTests = null;
            SkillsModeManager.ClearOneShotBypass();
            SkillsModeManager.ResetForTests();
            SkillsModeManager.ExistingInstallOverrideForTests = null;
            SkillsAuditLog.ResetForTests();

            if (_tempWorkflowRoot != null)
            {
                WorkflowManager.OverrideRootForTests(null);
                try
                {
                    if (Directory.Exists(_tempWorkflowRoot))
                        Directory.Delete(_tempWorkflowRoot, recursive: true);
                }
                catch { }
                _tempWorkflowRoot = null;
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
        }

        [Test]
        public void UssRuleRemoval_CannotBypassTheDeleteActionGate()
        {
            var path = "Assets/UnitySkillsGuard_" + Guid.NewGuid().ToString("N") + ".uss";
            const string original = ".guarded { color: red; }\n";
            File.WriteAllText(path, original);
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Auto;
            try
            {
                var disguised = new JObject { ["action"] = "uss_rule", ["mode"] = "remove", ["filePath"] = path, ["selector"] = ".guarded" };
                var response = JObject.Parse(SkillRouter.Execute("uitoolkit", disguised.ToString()));
                Assert.That(response["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), response.ToString());
                Assert.That(response.ToString(), Does.Contain("remove_uss_rule"));
                Assert.That(File.ReadAllText(path), Is.EqualTo(original));

                var explicitRemoval = new JObject { ["action"] = "remove_uss_rule", ["filePath"] = path, ["selector"] = ".guarded" };
                var forbidden = JObject.Parse(SkillRouter.Execute("uitoolkit", explicitRemoval.ToString()));
                Assert.That(forbidden["errorCode"]?.ToString(), Is.EqualTo("MODE_FORBIDDEN"), forbidden.ToString());
                Assert.That(File.ReadAllText(path), Is.EqualTo(original));
            }
            finally
            {
                File.Delete(path);
                File.Delete(path + ".meta");
            }
        }

        [TestCase("camera", "bookmark", "delete", "bookmark_delete")]
        [TestCase("lighting", "lightmap_bake", "clear", "clear_lightmaps")]
        public void DestructiveSubOperations_RequireTheirDeleteAction(string skillName, string ordinaryAction, string operation, string deleteAction)
        {
            Assert.That(SkillRouter.TryGetSkill(skillName, out var skill), Is.True);
            Assert.That(skill.TryGetAction(ordinaryAction, out var ordinary), Is.True);
            Assert.That(skill.TryGetAction(deleteAction, out var destructive), Is.True);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(ordinary), Is.False);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(destructive), Is.True);

            SkillsModeManager.CurrentMode = SkillsOperatingMode.Auto;
            var disguised = new JObject { ["action"] = ordinaryAction, ["operation"] = operation };
            var explicitDelete = new JObject { ["action"] = deleteAction };
            if (skillName == "camera")
            {
                disguised["bookmarkName"] = "Guarded";
                explicitDelete["bookmarkName"] = "Guarded";
            }

            var rejected = JObject.Parse(SkillRouter.Execute(skillName, disguised.ToString()));
            Assert.That(rejected["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), rejected.ToString());
            var forbidden = JObject.Parse(SkillRouter.Execute(skillName, explicitDelete.ToString()));
            Assert.That(forbidden["errorCode"]?.ToString(), Is.EqualTo("MODE_FORBIDDEN"), forbidden.ToString());
        }

        [TestCase("blackboard", "remove_property", "blackboard_remove")]
        [TestCase("blackboard", "remove_keyword", "blackboard_remove")]
        [TestCase("node", "remove", "node_remove")]
        public void ShaderGraphRemoval_UsesADedicatedDeleteAction(string ordinaryAction, string operation, string deleteAction)
        {
            Assert.That(SkillRouter.TryGetSkill("shadergraph", out var skill), Is.True);
            Assert.That(skill.TryGetAction(ordinaryAction, out var ordinary), Is.True);
            Assert.That(skill.TryGetAction(deleteAction, out var destructive), Is.True);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(ordinary), Is.False);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(destructive), Is.True);

            var result = JObject.FromObject(ShaderGraphSkills.ManageShaderGraph(
                ordinaryAction, assetPath: "Assets/Unused.shadergraph", operation: operation, nodeId: "unused"));
            Assert.That(result["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), result.ToString());
            Assert.That(result.ToString(), Does.Contain(deleteAction));
        }

        [TestCase(SurfaceProfileKind.Full)]
        [TestCase(SurfaceProfileKind.Guide)]
        [TestCase(SurfaceProfileKind.NoSceneAuthoring)]
        public void SceneDependencyReport_RequiresTheWriteAction(SurfaceProfileKind profile)
        {
            SkillsSurfaceProfile.Current = profile;
            Assert.That(SkillRouter.TryGetSkill("scene", out var skill), Is.True);
            Assert.That(skill.TryGetAction("dependencies", out var read), Is.True);
            Assert.That(skill.TryGetAction("export_dependencies", out var write), Is.True);
            Assert.That(read.Mode, Is.EqualTo(SkillMode.SemiAuto));
            Assert.That(read.ReadOnly, Is.True);
            Assert.That(read.MutatesAssets, Is.False);
            Assert.That(write.Mode, Is.EqualTo(SkillMode.FullAuto));
            Assert.That(write.MutatesAssets, Is.True);

            var path = "Assets/UnitySkillsForbiddenDependencyReport_" + Guid.NewGuid().ToString("N") + ".md";
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Approval;
            var disguised = JObject.Parse(SkillRouter.Execute("scene", new JObject
            {
                ["action"] = "dependencies", ["savePath"] = path
            }.ToString()));
            Assert.That(disguised["errorCode"]?.ToString(), Is.EqualTo("UNKNOWN_PARAM"), disguised.ToString());
            var forbidden = JObject.Parse(SkillRouter.Execute("scene", new JObject
            {
                ["action"] = "export_dependencies", ["savePath"] = path
            }.ToString()));
            Assert.That(forbidden["errorCode"]?.ToString(), Is.EqualTo("MODE_RESTRICTED"), forbidden.ToString());
            Assert.That(File.Exists(path), Is.False);
        }

        [TestCase(SurfaceProfileKind.Full)]
        [TestCase(SurfaceProfileKind.Guide)]
        [TestCase(SurfaceProfileKind.NoSceneAuthoring)]
        public void SceneDependencyReport_WriteActionStillExports(SurfaceProfileKind profile)
        {
            SkillsSurfaceProfile.Current = profile;
            var path = "Assets/UnitySkillsDependencyReport_" + Guid.NewGuid().ToString("N") + ".md";
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            try
            {
                var response = JObject.Parse(SkillRouter.Execute("scene", new JObject
                {
                    ["action"] = "export_dependencies", ["savePath"] = path
                }.ToString()));
                Assert.That(response["status"]?.ToString(), Is.EqualTo("success"), response.ToString());
                Assert.That(response["result"]?["savedTo"]?.ToString(), Is.EqualTo(path));
                Assert.That(File.Exists(path), Is.True);
            }
            finally
            {
                UnityEditor.AssetDatabase.DeleteAsset(path);
                if (File.Exists(path)) File.Delete(path);
                if (File.Exists(path + ".meta")) File.Delete(path + ".meta");
            }
        }

        [TestCase("clear_trees")]
        [TestCase("clear_details")]
        public void TerrainClearing_UsesADedicatedDeleteAction(string mode)
        {
            Assert.That(SkillRouter.TryGetSkill("terrain", out var skill), Is.True);
            Assert.That(skill.TryGetAction("trees_details", out var ordinary), Is.True);
            Assert.That(skill.TryGetAction("clear_vegetation", out var destructive), Is.True);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(ordinary), Is.False);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(destructive), Is.True);

            SkillsModeManager.CurrentMode = SkillsOperatingMode.Auto;
            var disguised = JObject.Parse(SkillRouter.Execute("terrain", new JObject
            {
                ["action"] = "trees_details", ["mode"] = mode
            }.ToString()));
            Assert.That(disguised["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), disguised.ToString());
            var forbidden = JObject.Parse(SkillRouter.Execute("terrain", new JObject
            {
                ["action"] = "clear_vegetation", ["mode"] = mode
            }.ToString()));
            Assert.That(forbidden["errorCode"]?.ToString(), Is.EqualTo("MODE_FORBIDDEN"), forbidden.ToString());
        }

        [Test]
        public void UrpFeatureRemoval_UsesADedicatedDeleteAction()
        {
            Assert.That(SkillRouter.TryGetSkill("graphics", out var skill), Is.True);
            Assert.That(skill.TryGetAction("urp_feature", out var ordinary), Is.True);
            Assert.That(skill.TryGetAction("urp_feature_remove", out var destructive), Is.True);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(ordinary), Is.False);
            Assert.That(SkillsModeManager.IsForbiddenInSemi(destructive), Is.True);

            var result = JObject.FromObject(GraphicsSkills.ManageGraphics("urp_feature", operation: "remove"));
            Assert.That(result["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"), result.ToString());
            Assert.That(result.ToString(), Does.Contain("urp_feature_remove"));
        }

        // ========== Probe Methods (intentionally NOT decorated with [UnitySkill] so TypeCache ignores them) ==========

        [SkillAction("find", "Search objects by pattern.",
            Operation = SkillOperation.Query,
            Mode = SkillMode.SemiAuto,
            ReadOnly = true,
            Params = new[] { "pattern" },
            Outputs = new[] { "objects", "count" })]
        [SkillAction("create", "Create one or more scene objects.",
            Operation = SkillOperation.Create,
            Mode = SkillMode.FullAuto,
            MutatesScene = true,
            TracksWorkflow = true,
            SupportsBatchItems = true,
            Params = new[] { "primitiveType", "count" },
            RequiredParams = new[] { "name" },
            Outputs = new[] { "name", "instanceId" })]
        [SkillAction("modify", "Modify an existing scene object.",
            Operation = SkillOperation.Modify,
            Mode = SkillMode.FullAuto,
            MutatesScene = true,
            TracksWorkflow = true,
            Params = new[] { "label" },
            RequiredParams = new[] { "name" },
            Outputs = new[] { "name", "label" })]
        [SkillAction("delete", "Delete a scene object (NeverInSemi).",
            Operation = SkillOperation.Delete,
            Mode = SkillMode.FullAuto,
            MutatesScene = true,
            TracksWorkflow = true,
            RiskLevel = "high",
            RequiredParams = new[] { "name" },
            Outputs = new[] { "deleted" })]
        [SkillAction("wipe", "Wipe all temporary objects (high risk).",
            Operation = SkillOperation.Modify,
            Mode = SkillMode.FullAuto,
            MutatesScene = true,
            RiskLevel = "high",
            Outputs = new[] { "wiped" })]
        [SkillAction("pkg_write", "Write requiring an uninstalled package.",
            Operation = SkillOperation.Modify,
            Mode = SkillMode.FullAuto,
            MutatesAssets = true,
            RequiresPackages = new[] { "com.unityskills.nonexistent.testpkg" },
            Outputs = new[] { "ok" })]
        [SkillAction("pkg_read", "Read probe requiring an uninstalled package.",
            Operation = SkillOperation.Query,
            Mode = SkillMode.SemiAuto,
            ReadOnly = true,
            RequiresPackages = new[] { "com.unityskills.nonexistent.testpkg" },
            Outputs = new[] { "installed" })]
        private static object ProbeMultiAction(
            [SkillParam("Action to execute")] string action,
            [SkillParam("Target GameObject name")] string name = null,
            string entityId = null,
            string pattern = null,
            string primitiveType = "Empty",
            int count = 1,
            string label = null,
            string items = null)
        {
            _invocations.Add((action, name, items));
            if (action == "create" && !string.IsNullOrEmpty(name))
            {
                var go = new GameObject(name);
                WorkflowManager.SnapshotCreatedGameObject(go);
                return new { success = true, action, name, instanceId = UnityObjectIdUtility.GetObjectId(go) };
            }
            return new { success = true, action, name, primitiveType, count, label, items };
        }

        [SkillAction("create", "Write-only create action.",
            Operation = SkillOperation.Create,
            Mode = SkillMode.FullAuto,
            MutatesScene = true,
            RequiredParams = new[] { "name" })]
        private static object ProbeWriteOnly(string action, string name = null)
        {
            _invocations.Add((action, name, null));
            return new { success = true, action, name };
        }

        [SkillAction("get_state", "Read editor state.",
            Operation = SkillOperation.Query,
            Mode = SkillMode.SemiAuto,
            ReadOnly = true,
            Outputs = new[] { "isPlaying" })]
        [SkillAction("execute_menu", "Execute an arbitrary Editor menu item.",
            Operation = SkillOperation.Execute,
            Mode = SkillMode.FullAuto,
            RequiredParams = new[] { "menuPath" },
            Outputs = new[] { "executed" })]
        private static object ProbeEditorActions(string action, string menuPath = null)
        {
            _invocations.Add((action, menuPath, null));
            return new { success = true, action, menuPath };
        }

        private static object ProbeSingleAction(string name, [SkillParam("Probe count.")] int count = 1)
        {
            _invocations.Add((null, name, null));
            return new { success = true, name, count };
        }

        [SkillAction("bad_read", "Contradictory read action.",
            Operation = SkillOperation.Create,
            ReadOnly = true,
            TracksWorkflow = true,
            MutatesScene = true,
            SupportsBatchItems = true,
            Params = new[] { "nonexistentParam" },
            RequiredParams = new[] { "missingReqParam" })]
        [SkillAction("bad_read", "Duplicate action name.",
            Operation = SkillOperation.Query,
            ReadOnly = true)]
        private static object ProbeInvalidMetadata(string notAction = null) => new { ok = true };

        private static IDisposable RegisterMultiProbe(SkillCategory category = SkillCategory.GameObject)
        {
            var method = typeof(SkillActionKernelTests).GetMethod(nameof(ProbeMultiAction), BindingFlags.Static | BindingFlags.NonPublic);
            var attr = new UnitySkillAttribute(ProbeSkillName, "Multi-action probe resource for kernel tests.")
            {
                Category = category,
                Tags = new[] { "probe", "kernel" },
                SharedParams = new[] { "name", "entityId" }
            };
            return SkillRouter.RegisterSkillForTests(method, attr);
        }

        private static IDisposable RegisterWriteOnlyProbe(SkillCategory category = SkillCategory.GameObject)
        {
            var method = typeof(SkillActionKernelTests).GetMethod(nameof(ProbeWriteOnly), BindingFlags.Static | BindingFlags.NonPublic);
            var attr = new UnitySkillAttribute(WriteOnlyProbeName, "Write-only multi-action probe.")
            {
                Category = category,
                Tags = new[] { "probe" }
            };
            return SkillRouter.RegisterSkillForTests(method, attr);
        }

        private static IDisposable RegisterEditorProbe()
        {
            var method = typeof(SkillActionKernelTests).GetMethod(nameof(ProbeEditorActions), BindingFlags.Static | BindingFlags.NonPublic);
            var attr = new UnitySkillAttribute(EditorProbeName, "Editor probe with execute_menu escape hatch.")
            {
                Category = SkillCategory.Editor,
                Tags = new[] { "editor", "menu" }
            };
            return SkillRouter.RegisterSkillForTests(method, attr);
        }

        private static IDisposable RegisterSingleProbe()
        {
            var method = typeof(SkillActionKernelTests).GetMethod(nameof(ProbeSingleAction), BindingFlags.Static | BindingFlags.NonPublic);
            var attr = new UnitySkillAttribute(SingleProbeName, "Single-action probe skill.")
            {
                Category = SkillCategory.Debug,
                Operation = SkillOperation.Query,
                Mode = SkillMode.SemiAuto,
                ReadOnly = true,
                Tags = new[] { "probe" },
                Outputs = new[] { "name", "count" }
            };
            return SkillRouter.RegisterSkillForTests(method, attr);
        }

        // ========== 1. Backwards compatibility & Registry / Metadata ==========

        [Test]
        public void SingleActionSkill_BackwardsCompatible_PolicyAndSchemaUnchanged()
        {
            using (RegisterSingleProbe())
            {
                Assert.That(SkillRouter.TryGetSkill(SingleProbeName, out var skill), Is.True);
                Assert.That(skill.HasActions, Is.False);

                var policy = skill.ResolvePolicy();
                Assert.That(policy.Action, Is.Null);
                Assert.That(policy.PermissionKey, Is.EqualTo(SingleProbeName));
                Assert.That(policy.ReadOnly, Is.True);
                Assert.That(policy.Mode, Is.EqualTo(SkillMode.SemiAuto));

                var exec = JObject.Parse(SkillRouter.Execute(SingleProbeName, "{\"name\":\"Alpha\",\"count\":3}"));
                Assert.That(exec["status"]?.ToString(), Is.EqualTo("success"));
                Assert.That(exec["result"]?["name"]?.ToString(), Is.EqualTo("Alpha"));

                var query = $"?names={SingleProbeName}&wire=v2";
                var schemaV2 = JObject.Parse(SkillRouter.GetFilteredSchema(query));
                var entry = schemaV2["skills"]?[0] as JObject;
                Assert.That(entry, Is.Not.Null);
                Assert.That(entry["parameters"], Is.Not.Null, "Single-action v2 entry must keep flat parameters array.");
                Assert.That(entry["actions"], Is.Null, "Single-action v2 entry must not emit actions map.");

                var shortSchema = JObject.Parse(SkillRouter.GetFilteredSchema(query + "&notes=0"));
                var countParameter = entry["parameters"].OfType<JObject>().Single(p => (string)p["name"] == "count");
                Assert.That(countParameter.Remove("description"), Is.True);
                Assert.That(entry.Remove("description"), Is.True);
                Assert.That(entry.Remove("tags"), Is.True);
                Assert.That(JToken.DeepEquals(shortSchema, schemaV2), Is.True);
            }
        }

        [Test]
        public void MultiActionRegistry_CollectsActionsCaseInsensitively_AndValidatesMetadata()
        {
            using (RegisterMultiProbe())
            {
                Assert.That(SkillRouter.HasSkill(ProbeSkillName), Is.True);
                Assert.That(SkillRouter.HasSkill($"{ProbeSkillName}:create"), Is.True);
                Assert.That(SkillRouter.HasSkill($"{ProbeSkillName}:DELETE"), Is.True);
                Assert.That(SkillRouter.HasSkill($"{ProbeSkillName}:nonexistent"), Is.False);
                Assert.That(SkillRouter.TryGetSkill(ProbeSkillName, out var skill), Is.True);
                Assert.That(skill.HasActions, Is.True);
                Assert.That(skill.TryGetAction("CREATE", out var createInfo), Is.True);
                Assert.That(createInfo.Action, Is.EqualTo("create"));
                Assert.That(createInfo.PermissionKey, Is.EqualTo($"{ProbeSkillName}:create"));

                var errors = SkillRouter.ValidateMetadata()
                    .Where(issue => issue.StartsWith("[ERROR]", StringComparison.Ordinal) && issue.Contains(ProbeSkillName))
                    .ToArray();
                Assert.That(errors, Is.Empty, "Well-formed multi-action skill must report zero metadata errors.");
            }

            // Invalid metadata probe must trigger ERROR diagnostics for missing 'action', duplicates, unknown params,
            // SupportsBatchItems without 'items', and ReadOnly contradictions.
            var badMethod = typeof(SkillActionKernelTests).GetMethod(nameof(ProbeInvalidMetadata), BindingFlags.Static | BindingFlags.NonPublic);
            var badAttr = new UnitySkillAttribute("kernel_probe_invalid_meta", "Invalid metadata probe.")
            {
                Category = SkillCategory.Debug,
                SharedParams = new[] { "unknownShared" }
            };
            using (SkillRouter.RegisterSkillForTests(badMethod, badAttr))
            {
                var errors = SkillRouter.ValidateMetadata()
                    .Where(issue => issue.StartsWith("[ERROR]", StringComparison.Ordinal) && issue.Contains("kernel_probe_invalid_meta"))
                    .ToList();

                Assert.That(errors.Any(e => e.Contains("no 'action' parameter")), Is.True, string.Join("\n", errors));
                Assert.That(errors.Any(e => e.Contains("duplicate [SkillAction(\"bad_read\")]")), Is.True, string.Join("\n", errors));
                Assert.That(errors.Any(e => e.Contains("SharedParams declares 'unknownShared'")), Is.True, string.Join("\n", errors));
                Assert.That(errors.Any(e => e.Contains("ReadOnly=true conflicts with TracksWorkflow=true")), Is.True, string.Join("\n", errors));
                Assert.That(errors.Any(e => e.Contains("ReadOnly=true conflicts with MutatesScene=true")), Is.True, string.Join("\n", errors));
                Assert.That(errors.Any(e => e.Contains("no 'items' parameter")), Is.True, string.Join("\n", errors));
                Assert.That(errors.Any(e => e.Contains("Params declares 'nonexistentParam'")), Is.True, string.Join("\n", errors));
                Assert.That(errors.Any(e => e.Contains("RequiredParams declares 'missingReqParam'")), Is.True, string.Join("\n", errors));
            }
        }

        // ========== 2. Action Resolution & Scoped Parameter Validation ==========

        [Test]
        public void Validation_MissingAndInvalidAction_ReturnStructuredErrorsWithAllowedActionsAndSuggestions()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            using (RegisterMultiProbe())
            {
                var missing = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{}"));
                Assert.That(missing["errorCode"]?.ToString(), Is.EqualTo("MISSING_PARAM"));
                var allowed = missing.SelectToken("details.allowedActions")?.Values<string>().ToArray();
                Assert.That(allowed, Is.Not.Null);
                Assert.That(allowed, Does.Contain("find"));
                Assert.That(allowed, Does.Contain("create"));
                Assert.That(allowed, Does.Contain("delete"));

                var invalid = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"cretae\"}"));
                Assert.That(invalid["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"));
                var suggestions = invalid.SelectToken("details.semanticErrors[0].suggestions")?.Values<string>().ToArray();
                Assert.That(suggestions, Does.Contain("create"));
                var fixActions = invalid["suggestedFixes"]?.Select(f => f["args"]?["action"]?.ToString()).ToArray();
                Assert.That(fixActions, Does.Contain("create"));

                var wrongType = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":123}"));
                Assert.That(wrongType["errorCode"]?.ToString(), Is.EqualTo("TYPE_MISMATCH"));

                Assert.That(_invocations, Is.Empty);
            }
        }

        [Test]
        public void Validation_RestrictsAllowedAndRequiredParamsPerAction_AndNormalizesActionCase()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            using (RegisterMultiProbe())
            {
                // primitiveType belongs to 'create', NOT 'delete'
                var unknown = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    "{\"action\":\"delete\",\"name\":\"Target\",\"primitiveType\":\"Cube\"}"));
                Assert.That(unknown["errorCode"]?.ToString(), Is.EqualTo("UNKNOWN_PARAM"));
                Assert.That(unknown.SelectToken("details.unknownParams[0].parameter")?.ToString(), Is.EqualTo("primitiveType"));

                // 'create' requires 'name'
                var missingName = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"create\"}"));
                Assert.That(missingName["errorCode"]?.ToString(), Is.EqualTo("MISSING_PARAM"));
                Assert.That(missingName.SelectToken("details.missingParams[0]")?.ToString(), Is.EqualTo("name"));

                // 'find' does NOT require 'name'
                var findOk = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"FIND\",\"pattern\":\"Hero\"}"));
                Assert.That(findOk["status"]?.ToString(), Is.EqualTo("success"));
                Assert.That(_invocations.Last().action, Is.EqualTo("find"), "Router must pass canonical action name to method.");
            }
        }

        [Test]
        public void Validation_SupportsBatchItems_SkipsTopLevelRequiredAndValidatesEachItem()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            using (RegisterMultiProbe())
            {
                // Valid batch items (native JSON array) skips top-level 'name' requirement
                var ok = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    "{\"action\":\"create\",\"items\":[{\"name\":\"A\",\"primitiveType\":\"Cube\",\"count\":2},{\"name\":\"B\"}]}"));
                Assert.That(ok["status"]?.ToString(), Is.EqualTo("success"));
                Assert.That(_invocations.Count, Is.EqualTo(1));
                Assert.That(_invocations[0].items, Does.Contain("\"A\""));

                // Missing required 'name' inside items[1]
                var missingItemParam = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    "{\"action\":\"create\",\"items\":[{\"name\":\"A\"},{\"primitiveType\":\"Sphere\"}]}"));
                Assert.That(missingItemParam["errorCode"]?.ToString(), Is.EqualTo("MISSING_PARAM"));
                Assert.That(missingItemParam.SelectToken("details.missingParams")?.Values<string>().ToArray(),
                    Does.Contain("items[1].name"));

                // Unknown param inside items[0]
                var unknownItemParam = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    "{\"action\":\"create\",\"items\":[{\"name\":\"A\",\"bogusKey\":1}]}"));
                Assert.That(unknownItemParam["errorCode"]?.ToString(), Is.EqualTo("UNKNOWN_PARAM"));
                Assert.That(unknownItemParam.SelectToken("details.unknownParams[0].parameter")?.ToString(),
                    Is.EqualTo("items[0].bogusKey"));

                // Type error inside items[0]
                var badItemType = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    "{\"action\":\"create\",\"items\":[{\"name\":\"A\",\"count\":\"not_an_int\"}]}"));
                Assert.That(badItemType["errorCode"]?.ToString(), Is.EqualTo("TYPE_MISMATCH"));
                Assert.That(badItemType.SelectToken("details.typeErrors[0].parameter")?.ToString(),
                    Is.EqualTo("items[0].count"));

                // Empty items array -> SEMANTIC_INVALID
                var emptyItems = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    "{\"action\":\"create\",\"items\":[]}"));
                Assert.That(emptyItems["errorCode"]?.ToString(), Is.EqualTo("SEMANTIC_INVALID"));

                // Passing items on action where SupportsBatchItems=false -> UNKNOWN_PARAM
                var unsupportedBatch = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    "{\"action\":\"delete\",\"items\":[{\"name\":\"A\"}]}"));
                Assert.That(unsupportedBatch["errorCode"]?.ToString(), Is.EqualTo("UNKNOWN_PARAM"));
            }
        }

        // ========== 3. SurfaceProfile Action-Level Exclusion & Escape Hatch ==========

        [Test]
        public void SurfaceProfile_Guide_AllowsReadAction_BlocksWriteActionWithManualDoc_AndHidesWriteOnlySkill()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            using (RegisterMultiProbe(SkillCategory.GameObject))
            using (RegisterWriteOnlyProbe(SkillCategory.GameObject))
            {
                SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;

                Assert.That(SkillRouter.TryGetSkill(ProbeSkillName, out var mixedSkill), Is.True);
                Assert.That(SkillRouter.TryGetSkill(WriteOnlyProbeName, out var writeOnlySkill), Is.True);

                // Mixed skill stays visible because 'find' is ReadOnly; write-only skill is completely hidden.
                Assert.That(SkillsSurfaceProfile.IsExcluded(mixedSkill), Is.False);
                Assert.That(SkillsSurfaceProfile.IsExcluded(writeOnlySkill), Is.True);

                var visibleNames = SkillRouter.GetAllSkillsSnapshot().Select(s => s.Name).ToArray();
                Assert.That(visibleNames, Does.Contain(ProbeSkillName));
                Assert.That(visibleNames, Does.Not.Contain(WriteOnlyProbeName));

                var visibleActions = SkillsSurfaceProfile.VisibleActions(mixedSkill).Select(a => a.Action).ToArray();
                Assert.That(visibleActions, Does.Contain("find"));
                Assert.That(visibleActions, Does.Not.Contain("create"));
                Assert.That(visibleActions, Does.Not.Contain("delete"));

                // Executing read-only action succeeds under Guide
                var findRes = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"find\"}"));
                Assert.That(findRes["status"]?.ToString(), Is.EqualTo("success"));

                // Executing write action fails with SURFACE_EXCLUDED and manual-gameobject doc
                var createRes = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"create\",\"name\":\"Box\"}"));
                Assert.That(createRes["errorCode"]?.ToString(), Is.EqualTo("SURFACE_EXCLUDED"));
                Assert.That(createRes.SelectToken("details.manualDoc")?.ToString(),
                    Is.EqualTo("skills/manual-gameobject/MODULE.md"));
            }
        }

        [Test]
        public void SurfaceProfile_EscapeHatch_BlocksEditorExecuteMenuAction_AllowsEditorReadAction()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            using (RegisterEditorProbe())
            {
                SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;

                Assert.That(SkillRouter.TryGetSkill(EditorProbeName, out var editorSkill), Is.True);
                Assert.That(SkillsSurfaceProfile.IsExcluded(editorSkill), Is.False,
                    "editor skill has read-only get_state so whole skill must stay visible.");
                Assert.That(SkillsSurfaceProfile.VisibleActions(editorSkill).Select(a => a.Action).ToArray(),
                    Is.EquivalentTo(new[] { "get_state" }));

                var readRes = JObject.Parse(SkillRouter.Execute(EditorProbeName, "{\"action\":\"get_state\"}"));
                Assert.That(readRes["status"]?.ToString(), Is.EqualTo("success"));

                var escapeRes = JObject.Parse(SkillRouter.Execute(EditorProbeName,
                    "{\"action\":\"execute_menu\",\"menuPath\":\"GameObject/Create Empty\"}"));
                Assert.That(escapeRes["errorCode"]?.ToString(), Is.EqualTo("SURFACE_EXCLUDED"));
                Assert.That(escapeRes.SelectToken("details.manualDoc")?.Type == JTokenType.Null ||
                            escapeRes.SelectToken("details.manualDoc") == null, Is.True,
                    "Escape hatch exclusion must not point at a category manual doc.");
                Assert.That(escapeRes["error"]?.ToString(), Does.Contain("editor:execute_menu"));
            }
        }

        [Test]
        public void SurfaceProfile_NoSceneAuthoring_BlocksMutatesSceneActionInNonHiddenCategory_AllowsReadAction()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            using (RegisterMultiProbe(SkillCategory.Debug))
            {
                SkillsSurfaceProfile.Current = SurfaceProfileKind.NoSceneAuthoring;

                var readRes = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"find\"}"));
                Assert.That(readRes["status"]?.ToString(), Is.EqualTo("success"));

                var mutatesSceneRes = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"create\",\"name\":\"Blocked\"}"));
                Assert.That(mutatesSceneRes["errorCode"]?.ToString(), Is.EqualTo("SURFACE_EXCLUDED"));
            }
        }

        [Test]
        public void PerActionRequiresPackages_WriteBlockedBeforeDryRunAndMode_ReadOnlyWarnsAndRuns()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Approval;
            DryRunPolicyService.OverrideForTests = DryRunPolicy.AllWrites;

            using (RegisterMultiProbe(SkillCategory.Debug))
            {
                // Read-only action with missing package always succeeds and warns instead of blocking
                var readValidation = SkillRouter.ValidateParameters(
                    SkillRouter.TryGetSkill(ProbeSkillName, out var skill) ? skill : null,
                    "{\"action\":\"pkg_read\"}");
                Assert.That(readValidation.MissingPackages, Is.Empty);
                Assert.That(readValidation.Warnings, Has.Some.Contains("com.unityskills.nonexistent.testpkg"));
                var readExec = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"pkg_read\"}"));
                Assert.That(readExec["status"]?.ToString(), Is.EqualTo("success"));

                // Write action with missing package: when InstalledPackages list is ready, MISSING_PACKAGE fires before DryRun & Mode gates
                var writeValidation = SkillRouter.ValidateParameters(skill, "{\"action\":\"pkg_write\"}");
                if (PackageManagerHelper.InstalledPackages == null)
                {
                    Assert.That(writeValidation.MissingPackages, Is.Empty);
                    Assert.That(writeValidation.Warnings, Has.Some.Contains("com.unityskills.nonexistent.testpkg"));
                }
                else
                {
                    Assert.That(writeValidation.MissingPackages, Is.EqualTo(new[] { "com.unityskills.nonexistent.testpkg" }));
                    var writeExec = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"pkg_write\"}",
                        captureDiff: false, new DryRunGateContext(null, "")));
                    Assert.That(writeExec["errorCode"]?.ToString(), Is.EqualTo("MISSING_PACKAGE"));
                }
            }
        }

        // ========== 4. ModeManager Allowlist, NeverInSemi, One-Shot Grant ==========

        [Test]
        public void ModeManager_ActionAllowlist_ExactAndWildcard_AndNeverInSemi()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Auto;
            using (RegisterMultiProbe())
            {
                // Auto mode: find (SemiAuto) and create (FullAuto non-delete) run; delete & wipe are MODE_FORBIDDEN.
                Assert.That(JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"find\"}"))["status"]?.ToString(),
                    Is.EqualTo("success"));
                Assert.That(JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"create\",\"name\":\"Box\"}"))["status"]?.ToString(),
                    Is.EqualTo("success"));
                Assert.That(JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"delete\",\"name\":\"Box\"}"))["errorCode"]?.ToString(),
                    Is.EqualTo("MODE_FORBIDDEN"));
                Assert.That(JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"wipe\"}"))["errorCode"]?.ToString(),
                    Is.EqualTo("MODE_FORBIDDEN"));

                // Exact action allowlist lifts ONLY probe:delete, NOT probe:wipe
                Assert.That(SkillsModeManager.AddToAllowlist(ProbeSkillName, "delete"), Is.True);
                Assert.That(SkillsModeManager.IsInAllowlist(ProbeSkillName, "delete"), Is.True);
                Assert.That(SkillsModeManager.IsExactInAllowlist($"{ProbeSkillName}:delete"), Is.True);
                Assert.That(SkillsModeManager.IsInAllowlist(ProbeSkillName, "wipe"), Is.False);

                Assert.That(JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"delete\",\"name\":\"Box\"}"))["status"]?.ToString(),
                    Is.EqualTo("success"));
                Assert.That(JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"wipe\"}"))["errorCode"]?.ToString(),
                    Is.EqualTo("MODE_FORBIDDEN"));

                // Whole-skill wildcard lifts every action on that skill
                SkillsModeManager.ClearAllowlist();
                SkillsModeManager.AddToAllowlist(ProbeSkillName);
                Assert.That(SkillsModeManager.IsInAllowlist(ProbeSkillName, "wipe"), Is.True);
                Assert.That(SkillsModeManager.IsExactInAllowlist($"{ProbeSkillName}:wipe"), Is.False);
                Assert.That(JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"wipe\"}"))["status"]?.ToString(),
                    Is.EqualTo("success"));
            }
        }

        [Test]
        public void ModeManager_ApprovalMode_OneShotGrantBoundToPermissionKey()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Approval;
            using (RegisterMultiProbe())
            {
                // SemiAuto read action runs directly without grant
                var findRes = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"find\"}"));
                Assert.That(findRes["status"]?.ToString(), Is.EqualTo("success"));

                // FullAuto create action returns MODE_RESTRICTED with grant token
                var body = "{\"action\":\"create\",\"name\":\"GrantTarget\"}";
                var restricted = JObject.Parse(SkillRouter.Execute(ProbeSkillName, body));
                Assert.That(restricted["errorCode"]?.ToString(), Is.EqualTo("MODE_RESTRICTED"));
                Assert.That(restricted.SelectToken("details.permissionKey")?.ToString(),
                    Is.EqualTo($"{ProbeSkillName}:create"));
                var token = restricted.SelectToken("details.grantRequestToken")?.ToString();
                Assert.That(token, Is.Not.Null.And.Not.Empty);

                // Plan B grant replay: accepts base skill name, returns base skill name for Execute, sets one-shot on probe:create
                var (outcome, baseSkill, cachedArgs) = SkillsModeManager.TryGrantAndReturnArgs(ProbeSkillName, token, body);
                Assert.That(outcome, Is.EqualTo(GrantOutcome.Granted));
                Assert.That(baseSkill, Is.EqualTo(ProbeSkillName));

                try
                {
                    // Different action on same skill must NOT consume the one-shot bypass for probe:create
                    var otherAction = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"modify\",\"name\":\"GrantTarget\"}"));
                    Assert.That(otherAction["errorCode"]?.ToString(), Is.EqualTo("MODE_RESTRICTED"));

                    // Matching probe:create consumes the one-shot bypass and succeeds once
                    var grantedExec = JObject.Parse(SkillRouter.Execute(baseSkill, cachedArgs));
                    Assert.That(grantedExec["status"]?.ToString(), Is.EqualTo("success"));

                    // Second call to probe:create requires a fresh grant
                    var secondCall = JObject.Parse(SkillRouter.Execute(baseSkill, cachedArgs));
                    Assert.That(secondCall["errorCode"]?.ToString(), Is.EqualTo("MODE_RESTRICTED"));
                }
                finally
                {
                    SkillsModeManager.ClearOneShotBypass();
                }
            }
        }

        // ========== 5. Gate Order, DryRunPolicy, Confirmation, AuditLog, Workflow ==========

        [Test]
        public void GateOrder_PreservedAcrossAllGates_ForActionPolicies()
        {
            using (RegisterMultiProbe(SkillCategory.GameObject))
            {
                // 1. Validation BEFORE SurfaceGate (Guide mode + missing required 'name' -> MISSING_PARAM, not SURFACE_EXCLUDED)
                SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;
                SkillsModeManager.CurrentMode = SkillsOperatingMode.Approval;
                DryRunPolicyService.OverrideForTests = DryRunPolicy.AllWrites;
                ConfirmationTokenService.RequireConfirmationOverrideForTests = true;

                var step1 = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"create\"}", captureDiff: false, new DryRunGateContext(null, "")));
                Assert.That(step1["errorCode"]?.ToString(), Is.EqualTo("MISSING_PARAM"));

                // 2. SurfaceGate BEFORE MissingPackages / DryRun / Mode / Confirmation
                var step2 = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"pkg_write\"}", captureDiff: false, new DryRunGateContext(null, "")));
                Assert.That(step2["errorCode"]?.ToString(), Is.EqualTo("SURFACE_EXCLUDED"));

                // 3. DryRunPolicyGate BEFORE ModeGate (Full profile, Approval mode, AllWrites policy -> DRYRUN_REQUIRED first)
                SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
                var createBody = "{\"action\":\"create\",\"name\":\"Ordered\"}";
                var step3 = JObject.Parse(SkillRouter.Execute(ProbeSkillName, createBody, captureDiff: false, new DryRunGateContext(null, "")));
                Assert.That(step3["errorCode"]?.ToString(), Is.EqualTo("DRYRUN_REQUIRED"));

                // 4. After presenting valid dryRunToken, ModeGate runs BEFORE ConfirmationGate
                var dryRunToken = step3.SelectToken("details.dryRunToken")?.ToString();
                Assert.That(dryRunToken, Is.Not.Null.And.Not.Empty);
                var step4 = JObject.Parse(SkillRouter.Execute(ProbeSkillName, createBody, captureDiff: false, new DryRunGateContext(dryRunToken, "")));
                Assert.That(step4["errorCode"]?.ToString(), Is.EqualTo("MODE_RESTRICTED"));

                // 5. ConfirmationGate runs in Bypass mode on high-risk action, bound to policy.PermissionKey
                SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
                DryRunPolicyService.OverrideForTests = DryRunPolicy.Off;
                var deleteBody = "{\"action\":\"delete\",\"name\":\"Ordered\"}";
                var step5 = JObject.Parse(SkillRouter.Execute(ProbeSkillName, deleteBody));
                Assert.That(step5["errorCode"]?.ToString(), Is.EqualTo("CONFIRMATION_REQUIRED"));
                var confirmToken = step5.SelectToken("details._confirm")?.ToString();
                Assert.That(confirmToken, Is.Not.Null.And.Not.Empty);

                // Replaying delete's confirmToken against wipe must fail (INVALID_TOKEN)
                var wrongActionConfirm = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    $"{{\"action\":\"wipe\",\"_confirm\":\"{confirmToken}\"}}"));
                Assert.That(wrongActionConfirm["errorCode"]?.ToString(), Is.EqualTo("INVALID_TOKEN"));

                // Replaying with matching action & args succeeds
                var confirmed = JObject.Parse(SkillRouter.Execute(ProbeSkillName,
                    $"{{\"action\":\"delete\",\"name\":\"Ordered\",\"_confirm\":\"{confirmToken}\"}}"));
                Assert.That(confirmed["status"]?.ToString(), Is.EqualTo("success"));
            }
        }

        [Test]
        public void DryRunPolicy_AllWrites_SkipsReadOnlyAction_GatesWriteActionWithPermissionKeyToken()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            DryRunPolicyService.OverrideForTests = DryRunPolicy.AllWrites;

            using (RegisterMultiProbe())
            {
                // Read-only action bypasses AllWrites dryRun policy
                var findRes = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"find\"}", captureDiff: false, new DryRunGateContext(null, "")));
                Assert.That(findRes["status"]?.ToString(), Is.EqualTo("success"));

                // Write action gets dryRunToken from DryRun and succeeds when replayed
                var createBody = "{\"action\":\"create\",\"name\":\"DryRunBox\"}";
                var preview = JObject.Parse(SkillRouter.DryRun(ProbeSkillName, createBody, wire: 2, issuePolicyToken: true));
                Assert.That(preview["valid"]?.Value<bool>(), Is.True);
                Assert.That(preview.SelectToken("skill.action")?.ToString(), Is.EqualTo("create"));
                var token = preview["dryRunToken"]?.ToString();
                Assert.That(token, Is.Not.Null.And.Not.Empty);

                var exec = JObject.Parse(SkillRouter.Execute(ProbeSkillName, createBody, captureDiff: false, new DryRunGateContext(token, "")));
                Assert.That(exec["status"]?.ToString(), Is.EqualTo("success"));
            }
        }

        [Test]
        public void AuditLog_And_WorkflowManager_RecordActionAndPermissionKey()
        {
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            _tempWorkflowRoot = Path.Combine(Path.GetTempPath(), "UnitySkills_KernelTest_" + Guid.NewGuid().ToString("N"));
            WorkflowManager.OverrideRootForTests(_tempWorkflowRoot);

            using (RegisterMultiProbe())
            using (RegisterSingleProbe())
            {
                var createRes = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"create\",\"name\":\"TrackedObj\"}"));
                Assert.That(createRes["status"]?.ToString(), Is.EqualTo("success"));

                var findRes = JObject.Parse(SkillRouter.Execute(ProbeSkillName, "{\"action\":\"find\"}"));
                Assert.That(findRes["status"]?.ToString(), Is.EqualTo("success"));

                var singleRes = JObject.Parse(SkillRouter.Execute(SingleProbeName, "{\"name\":\"Single\"}"));
                Assert.That(singleRes["status"]?.ToString(), Is.EqualTo("success"));

                // WorkflowManager recorded a task tagged with policy.PermissionKey for create, and none for read-only find
                Assert.That(WorkflowManager.History.tasks.Count, Is.EqualTo(1));
                Assert.That(WorkflowManager.History.tasks[0].tag, Is.EqualTo($"{ProbeSkillName}:create"));

                // AuditLog records carry nullable action + permissionKey for both multi-action and single-action skills
                var entries = SkillsAuditLog.ReadRecent(50).OfType<JObject>().ToList();
                var createAudit = entries.LastOrDefault(e => e["type"]?.ToString() == "call" && e["permissionKey"]?.ToString() == $"{ProbeSkillName}:create");
                Assert.That(createAudit, Is.Not.Null);
                Assert.That(createAudit["skill"]?.ToString(), Is.EqualTo(ProbeSkillName));
                Assert.That(createAudit["action"]?.ToString(), Is.EqualTo("create"));

                var singleAudit = entries.LastOrDefault(e => e["type"]?.ToString() == "call" && e["permissionKey"]?.ToString() == SingleProbeName);
                Assert.That(singleAudit, Is.Not.Null);
                Assert.That(singleAudit["skill"]?.ToString(), Is.EqualTo(SingleProbeName));
                Assert.That(singleAudit.ContainsKey("action"), Is.True);
                Assert.That(singleAudit["action"]?.Type, Is.EqualTo(JTokenType.Null));
            }
        }

        // ========== 6. Wire v2 Action-Grouped Schema, ?action= Filter, and Recommend ==========

        [Test]
        public void SchemaV2_EmitsSharedParamsAndActions_SupportsActionFilter_AndPrunesHiddenActions()
        {
            using (RegisterMultiProbe(SkillCategory.GameObject))
            {
                // Full schema v2 for multi-action skill
                var full = JObject.Parse(SkillRouter.GetFilteredSchema($"?names={ProbeSkillName}&wire=v2"));
                var skillObj = full["skills"]?[0] as JObject;
                Assert.That(skillObj, Is.Not.Null);
                Assert.That(skillObj["sharedParams"]?["name"]?["type"]?.ToString(), Is.EqualTo("string"));
                Assert.That(skillObj["sharedParams"]?["name"]?["desc"]?.ToString(), Is.EqualTo("Target GameObject name"));

                var actions = skillObj["actions"] as JObject;
                Assert.That(actions, Is.Not.Null);
                Assert.That(actions["create"]?["op"]?.ToString(), Is.EqualTo("Create"));
                Assert.That(actions["create"]?["flags"]?.Values<string>().ToArray(), Does.Contain("batchItems"));
                Assert.That(actions["create"]?["flags"]?.Values<string>().ToArray(), Does.Contain("mutatesScene"));
                Assert.That(actions["create"]?["params"]?["items"]?["type"]?.ToString(), Is.EqualTo("array"));
                Assert.That(actions["create"]?["params"]?["name"], Is.Null, "Shared params must not be duplicated in action params.");
                Assert.That(actions["create"]?["required"]?.Values<string>().ToArray(), Does.Contain("name"));
                Assert.That(actions["create"]?["outputs"]?.Values<string>(), Does.Contain("name"));
                Assert.That(actions["create"]?["batchOutputs"]?.Values<string>().ToArray(),
                    Is.EqualTo(new[] { "totalItems", "successCount", "failCount", "results" }));
                Assert.That(actions["find"]?["batchOutputs"], Is.Null, "Non-batch actions must omit batchOutputs.");
                Assert.That(actions["create"]?["risk"], Is.Null, "Default risk must still be omitted on batch actions.");
                Assert.That(actions["create"]?["supportsDryRun"], Is.Null, "Default dryRun support must still be omitted.");
                var v1 = JObject.Parse(SkillRouter.GetFilteredSchema($"?names={ProbeSkillName}&wire=v1"));
                Assert.That(v1["skills"]?[0]?["actions"]?["create"]?["batchOutputs"], Is.Null,
                    "The v1 action schema remains unchanged.");

                Assert.That(actions["delete"]?["risk"]?.ToString(), Is.EqualTo("high"));
                Assert.That(actions["delete"]?["approvalBehavior"]?.ToString(), Is.EqualTo("forbid"));

                Assert.That(actions["find"]?["mode"]?.ToString(), Is.EqualTo("SemiAuto"));
                Assert.That(actions["find"]?["flags"]?.Values<string>().ToArray(), Does.Contain("readOnly"));
                Assert.That(actions["find"]?["risk"], Is.Null, "Default low risk must be omitted in wire=v2.");

                // Single-action pruning via ?action=create
                var singleAction = JObject.Parse(SkillRouter.GetFilteredSchema($"?names={ProbeSkillName}&action=create&wire=v2"));
                var prunedActions = singleAction["skills"]?[0]?["actions"] as JObject;
                Assert.That(prunedActions, Is.Not.Null);
                Assert.That(prunedActions.Properties().Select(p => p.Name).ToArray(), Is.EqualTo(new[] { "create" }));
                Assert.That(singleAction["skills"]?[0]?["sharedParams"]?["name"], Is.Not.Null);

                // Under Guide profile, schema prunes write actions and ?action=create returns 0 matches
                SkillsSurfaceProfile.Current = SurfaceProfileKind.Guide;
                var guideSchema = JObject.Parse(SkillRouter.GetFilteredSchema($"?names={ProbeSkillName}&wire=v2"));
                var guideActions = guideSchema["skills"]?[0]?["actions"] as JObject;
                Assert.That(guideActions, Is.Not.Null);
                Assert.That(guideActions.Properties().Select(p => p.Name).ToArray(), Does.Contain("find"));
                Assert.That(guideActions.Properties().Select(p => p.Name).ToArray(), Does.Not.Contain("create"));

                var guideWriteFilter = JObject.Parse(SkillRouter.GetFilteredSchema($"?names={ProbeSkillName}&action=create&wire=v2"));
                Assert.That(guideWriteFilter["totalSkills"]?.Value<int>(), Is.EqualTo(0));
            }
        }

        [Test]
        public void Recommend_IndexesActions_AndAttachesAdvisoryRecommendedDocs()
        {
            using (RegisterMultiProbe())
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                ResolvedPackageVersions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["com.tuyoogame.yooasset"] = "3.0.7"
                },
                DocExistsPredicate = _ => true
            }))
            {
                // Action name/description indexing + inline v2 action schema
                var rec = JObject.Parse(SkillRouter.GetRecommendations(
                    $"intent={ProbeSkillName}+wipe+temporary&includeSchema=true&topN=5&wire=v2"));
                var hit = rec["results"]?.OfType<JObject>()
                    .FirstOrDefault(r => r["name"]?.ToString() == ProbeSkillName);
                Assert.That(hit, Is.Not.Null);
                var matchedActions = hit["matchedActions"]?.Values<string>().ToArray();
                Assert.That(matchedActions, Is.Not.Null);
                Assert.That(matchedActions[0], Is.EqualTo("wipe"));
                var schemaActions = (hit["schema"]?["actions"] as JObject)?.Properties().Select(p => p.Name).ToArray();
                Assert.That(schemaActions, Is.Not.Null);
                Assert.That(schemaActions, Is.EqualTo(matchedActions), "The v2 recommend schema should contain precisely the matched actions in rank order.");

                // AdvisoryRouter Trigger point 2: recommendedDocs populated when intent matches an advisory/design doc
                var docRec = JObject.Parse(SkillRouter.GetRecommendations("intent=yooasset+asset+bundle+loading&wire=v2"));
                var docs = docRec["recommendedDocs"] as JArray;
                Assert.That(docs, Is.Not.Null.And.Not.Empty);
                Assert.That(docs.Any(d => d["id"]?.ToString() == "yooasset-design"), Is.True);
            }
        }

        [Test]
        public void Recommend_DecodesPlusSeparatedIntentForMultiWordAdvisoryDocs()
        {
            using (AdvisoryRouter.BeginTestScope(new AdvisoryRouter.ProjectDetectionInput
            {
                DocExistsPredicate = _ => true
            }))
            {
                var inputRec = JObject.Parse(SkillRouter.GetRecommendations("?intent=input+system&wire=v2"));
                Assert.That(inputRec["intent"]?.ToString(), Is.EqualTo("input system"));
                var inputDocs = inputRec["recommendedDocs"] as JArray;
                Assert.That(inputDocs, Is.Not.Null.And.Not.Empty);
                Assert.That(inputDocs.Any(d => d["id"]?.ToString() == "inputsystem-design"), Is.True);

                var combinedRec = JObject.Parse(SkillRouter.GetRecommendations("?intent=cinemachine+camera+input+system&wire=v2"));
                Assert.That(combinedRec["intent"]?.ToString(), Is.EqualTo("cinemachine camera input system"));
                var combinedDocs = combinedRec["recommendedDocs"] as JArray;
                Assert.That(combinedDocs, Is.Not.Null.And.Not.Empty);
                Assert.That(combinedDocs.Any(d => d["id"]?.ToString() == "cinemachine-design"), Is.True);
                Assert.That(combinedDocs.Any(d => d["id"]?.ToString() == "inputsystem-design"), Is.True);

                var plusRec = JObject.Parse(SkillRouter.GetRecommendations("?intent=c%2B%2B&wire=v2"));
                Assert.That(plusRec["intent"]?.ToString(), Is.EqualTo("c++"));
            }
        }

        [Test]
        public void Recommend_PrefersAvailableMatchedActionWithinAMixedSkill()
        {
            using (RegisterMultiProbe(SkillCategory.Debug))
            {
                const string packageName = "com.unityskills.nonexistent.testpkg";
                var cache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) { [packageName] = false };
                string query = $"?intent={ProbeSkillName}+modify+pkg_write+set&includeSchema=true&topN=50&wire=v2";
                var response = JObject.Parse(SkillRouter.GetRecommendationsWithPackageCacheForTests(query, cache));
                var hit = response["results"].First(r => (string)r["name"] == ProbeSkillName);

                Assert.That((string)hit["matchedActions"].First, Is.EqualTo("modify"));
                Assert.That(hit["unavailable"], Is.Null);
                Assert.That(hit["unavailableActions"]["pkg_write"].Values<string>(), Is.EqualTo(new[] { packageName }));

                cache[packageName] = true;
                response = JObject.Parse(SkillRouter.GetRecommendationsWithPackageCacheForTests(query, cache));
                hit = response["results"].First(r => (string)r["name"] == ProbeSkillName);
                Assert.That((string)hit["matchedActions"].First, Is.EqualTo("pkg_write"));
                Assert.That(hit["unavailableActions"], Is.Null);
            }
        }

        // ========== 7. SkillPlanningService skillName:action Registration + Fallback ==========

        [Test]
        public void PlanningService_DispatchesExactActionPlanner_WithSkillFallback()
        {
            var invokedPlanners = new List<string>();
            SkillPlanningService.RegisterPlanner(ProbeSkillName, "create", (validation, plan) =>
            {
                invokedPlanners.Add("exact:create");
                if (plan != null)
                {
                    plan["planLevel"] = "semantic";
                    plan["steps"] = new object[] { new { index = 1, action = "Exact Create Planner" } };
                    plan["changes"] = new Dictionary<string, object>
                    {
                        ["create"] = new object[] { new { name = validation.Args?["name"]?.ToString() } },
                        ["modify"] = Array.Empty<object>(),
                        ["delete"] = Array.Empty<object>()
                    };
                }
            });
            SkillPlanningService.RegisterPlanner(ProbeSkillName, (validation, plan) =>
            {
                invokedPlanners.Add("fallback:" + validation.EffectivePolicy?.Action);
                if (plan != null)
                {
                    plan["planLevel"] = "semantic";
                    plan["steps"] = new object[] { new { index = 1, action = "Fallback Skill Planner" } };
                    plan["changes"] = new Dictionary<string, object>
                    {
                        ["create"] = Array.Empty<object>(),
                        ["modify"] = new object[] { new { target = validation.Args?["name"]?.ToString() } },
                        ["delete"] = Array.Empty<object>()
                    };
                }
            });

            try
            {
                using (RegisterMultiProbe())
                {
                    // Exact action planner wins for probe:create
                    var createPlan = JObject.Parse(SkillRouter.Plan(ProbeSkillName, "{\"action\":\"create\",\"name\":\"Hero\"}"));
                    Assert.That(createPlan["planLevel"]?.ToString(), Is.EqualTo("semantic"));
                    Assert.That(createPlan.SelectToken("skill.action")?.ToString(), Is.EqualTo("create"));
                    Assert.That(createPlan.SelectToken("steps[0].action")?.ToString(), Is.EqualTo("Exact Create Planner"));
                    Assert.That(invokedPlanners, Does.Contain("exact:create"));
                    Assert.That(invokedPlanners, Does.Not.Contain("fallback:create"));

                    // Fallback skill planner handles probe:modify (no exact registration)
                    invokedPlanners.Clear();
                    var modifyPlan = JObject.Parse(SkillRouter.Plan(ProbeSkillName, "{\"action\":\"modify\",\"name\":\"Hero\"}"));
                    Assert.That(modifyPlan["planLevel"]?.ToString(), Is.EqualTo("semantic"));
                    Assert.That(modifyPlan.SelectToken("steps[0].action")?.ToString(), Is.EqualTo("Fallback Skill Planner"));
                    Assert.That(invokedPlanners, Does.Contain("fallback:modify"));

                    // Plan workflow descriptor reflects action's own TracksWorkflow & ReadOnly
                    var findPlan = JObject.Parse(SkillRouter.Plan(ProbeSkillName, "{\"action\":\"find\"}"));
                    Assert.That(findPlan.SelectToken("skill.readOnly")?.Value<bool>(), Is.True);
                    Assert.That(findPlan.SelectToken("workflow.tracksWorkflow")?.Value<bool>(), Is.False);
                }
            }
            finally
            {
                SkillPlanningService.UnregisterPlanner($"{ProbeSkillName}:create");
                SkillPlanningService.UnregisterPlanner(ProbeSkillName);
            }
        }
    }
}

// Producer:Betsy
