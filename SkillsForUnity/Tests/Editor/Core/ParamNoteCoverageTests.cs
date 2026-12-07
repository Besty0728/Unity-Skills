using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// Parameters whose meaning agents used to look up in a whole module doc -- coordinate spaces, units, value
    /// encodings, allowed values, JSON payload shapes -- must answer from the schema itself: each carries a
    /// <see cref="SkillParamAttribute"/> note, emitted as a non-empty <c>description</c> on both wires.
    /// </summary>
    [TestFixture]
    public class ParamNoteCoverageTests
    {
        private static readonly (string Skill, string Parameter)[] Curated =
        {
            // Coordinate space and application order.
            ("gameobject:create", "x"), ("gameobject:create", "y"), ("gameobject:create", "z"),
            ("gameobject:create", "rotX"), ("gameobject:create", "scaleX"), ("gameobject:create", "space"),
            ("gameobject:create", "parentPath"),
            ("gameobject:set_transform", "posX"), ("gameobject:set_transform", "localPosX"),
            ("gameobject:set_transform", "rotX"), ("gameobject:set_transform", "scaleX"),
            ("gameobject:set_transform", "name"), ("gameobject:set_transform", "path"),
            ("light:create", "x"),
            ("camera:sceneview_control", "posX"),
            // Units, ranges and allowed values.
            ("gameobject:create", "primitiveType"),
            ("light:create", "lightType"), ("light:create", "r"), ("light:create", "shadows"),
            ("light:configure", "r"), ("light:configure", "intensity"),
            ("light:configure", "range"), ("light:configure", "spotAngle"), ("light:configure", "shadows"),
            ("material:patch", "color"),
            ("physics:raycast", "layerMask"),
            // Value encodings and references.
            ("component:add", "componentType"),
            ("component:set", "value"), ("component:set", "propertyName"),
            ("component:set", "assetPath"), ("component:set", "referencePath"),
            ("component:set", "propertyPath"),
            ("component:set", "objectType"),
            ("batch_job:preview_set_property", "value"),
            ("material:assign", "materialPath"), ("material:patch", "path"), ("material:create", "savePath"),
            ("script:create", "scriptName"), ("script:create", "template"), ("script:create", "content"),
            // JSON payload shapes.
            ("gameobject:create", "items"), ("gameobject:set_transform", "items"),
            ("component:set", "items"), ("batch_job:query_objects", "queryJson"),
            // Prefab/Scene/Asset/Animator/UI parameter semantics (round5 M9): locator precedence, value
            // encodings, enum allowed values and value-application order.
            ("prefab:instantiate", "x"), ("prefab_edit", "ops"),
            ("scene:load", "additive"), ("scene:save", "scenePath"), ("visual_capture:sceneview_screenshot", "maxDimension"), ("scene:unload", "sceneName"),
            ("asset:find", "searchFilter"), ("asset:import", "sourcePath"),
            ("animator:parameter", "paramType"), ("animator:play", "stateName"),
            ("ui:create", "renderMode"), ("ui:create", "r"), ("ui:find", "uiType"),
            ("ui:configure", "anchoredPosX"), ("ui:configure", "offsetMinX"), ("ui:configure", "width"),
            ("ui:create", "direction"), ("ui:configure", "fillMethod"), ("ui:configure", "fillOrigin"),
            ("ui:configure", "normalR"),
            // Agent-eval misuses: values outside the allowed set or format, and params guessed on skills that do not take them.
            ("console:get_logs", "type"), ("console:get_logs", "fromUtc"), ("console:get_logs", "toUtc"),
            ("component:invoke", "executionMode"), ("component:get", "componentType"),
            ("asset:create_folder", "folderPath"), ("gameobject:find", "tag"),
            ("scene:get_hierarchy", "maxDepth"),
            ("scene_query:describe_hierarchy", "maxDepth"), ("scene_query:describe_hierarchy", "includeInactive"), ("scene_query:describe_hierarchy", "maxItemsPerLevel"),
        };

        // In these classes a JSON payload parameter is a bare string in the schema, so its note is the only place its shape is stated.
        private static readonly Type[] PayloadCoveredTypes =
        {
            typeof(GameObjectSkills), typeof(ComponentSkills), typeof(MaterialSkills),
            typeof(LightSkills), typeof(ScriptSkills), typeof(BatchSkills),
            typeof(PrefabSkills), typeof(SceneSkills), typeof(AssetSkills), typeof(AnimatorSkills), typeof(UISkills),
        };

        private static readonly string[] PayloadParameterNames = { "items", "queryJson" };

        private SurfaceProfileKind _savedProfile;

        [SetUp]
        public void SetUp()
        {
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
        }

        [TearDown]
        public void TearDown() => SkillsSurfaceProfile.Current = _savedProfile;

        [Test]
        public void CuratedParameters_ReportADescription_OnBothWires()
        {
            var names = string.Join(",", Curated.Select(c => c.Skill.Split(':')[0]).Distinct(StringComparer.Ordinal));
            var issues = new List<string>();

            foreach (var wire in new[] { "", "&wire=v2" })
            {
                var schema = JObject.Parse(SkillRouter.GetFilteredSchema("?names=" + names + wire));
                var skills = ((JArray)schema["skills"]).Cast<JObject>()
                    .ToDictionary(s => (string)s["name"], StringComparer.Ordinal);

                foreach (var (skill, parameter) in Curated)
                {
                    var parts = skill.Split(':');
                    if (!skills.TryGetValue(parts[0], out var entry))
                    {
                        issues.Add($"schema{wire}: {skill} is not listed");
                        continue;
                    }

                    JToken listed;
                    string description;
                    if (parts.Length == 2)
                    {
                        var shared = entry["sharedParams"] as JObject;
                        var actions = entry["actions"] as JObject;
                        var action = actions?[parts[1]] as JObject;
                        var parameters = action?["params"] as JObject;
                        listed = shared?[parameter] ?? parameters?[parameter];
                        description = (listed as JObject)?.Value<string>("desc");
                    }
                    else
                    {
                        listed = (entry["parameters"] as JArray)?.Cast<JObject>()
                            .FirstOrDefault(p => (string)p["name"] == parameter);
                        description = (string)listed?["description"];
                    }
                    if (listed == null)
                        issues.Add($"schema{wire}: {skill} has no parameter '{parameter}'");
                    else if (string.IsNullOrWhiteSpace(description))
                        issues.Add($"schema{wire}: {skill}.{parameter} carries no description");
                }
            }

            Assert.That(issues, Is.Empty,
                "Each listed parameter needs a [SkillParam] note stating its space, unit, encoding or shape; without one the " +
                "agent falls back to reading the whole module doc:\n" + string.Join("\n", issues));
        }

        [Test]
        public void JsonPayloadParameters_OfCoveredModules_CarryANote()
        {
            var payloads = SkillRouter.GetAllSkillsSnapshot()
                .Where(s => PayloadCoveredTypes.Contains(s.Method.DeclaringType))
                .SelectMany(s => s.Parameters
                    .Where(p => PayloadParameterNames.Contains(p.Name, StringComparer.Ordinal))
                    .Select(p => (skill: s.Name, parameter: p)))
                .ToList();
            // Assert, not Assume: an inconclusive precondition passes a gate that only reads red and green.
            Assert.That(payloads, Is.Not.Empty, "No JSON payload parameter found in the covered modules.");

            var bare = payloads
                .Where(x => string.IsNullOrWhiteSpace(x.parameter.GetCustomAttribute<SkillParamAttribute>()?.Description))
                .Select(x => $"{x.skill}.{x.parameter.Name}")
                .ToList();

            Assert.That(bare, Is.Empty,
                "The schema types these as plain strings; the note must list the element fields (derive them from the " +
                "item class passed to BatchExecutor.Execute<T>, or BatchTargetQuery for queryJson):\n" + string.Join("\n", bare));
        }
    }
}

// Producer:Betsy
