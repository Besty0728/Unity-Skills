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
            ("light_create", "x"),
            ("camera_set_transform", "posX"),
            // Units, ranges and allowed values.
            ("gameobject:create", "primitiveType"),
            ("light_create", "lightType"), ("light_create", "r"), ("light_create", "shadows"),
            ("light_set_properties", "r"), ("light_set_properties", "intensity"),
            ("light_set_properties", "range"), ("light_set_properties", "spotAngle"), ("light_set_properties", "shadows"),
            ("material:patch", "color"), ("material:patch", "color"),
            ("physics_raycast", "layerMask"),
            // Value encodings and references.
            ("component:add", "componentType"),
            ("component:set", "value"), ("component:set", "propertyName"),
            ("component:set", "assetPath"), ("component:set", "referencePath"),
            ("component:set", "propertyPath"), ("component:set", "value"),
            ("component:set", "objectType"),
            ("batch_preview_set_property", "value"),
            ("material:assign", "materialPath"), ("material:patch", "path"), ("material:create", "savePath"),
            ("script_create", "scriptName"), ("script_create", "template"), ("script_create", "content"),
            // JSON payload shapes.
            ("gameobject:create", "items"), ("gameobject:set_transform", "items"),
            ("component:set", "items"), ("batch_query_gameobjects", "queryJson"),
            // Prefab/Scene/Asset/Animator/UI parameter semantics (round5 M9): locator precedence, value
            // encodings, enum allowed values and value-application order.
            ("prefab:instantiate", "x"), ("prefab_edit", "ops"), ("prefab_edit", "ops"),
            ("scene_load", "additive"), ("scene_save", "scenePath"), ("scene_screenshot", "maxDimension"), ("scene_unload", "sceneName"),
            ("asset_find", "searchFilter"), ("asset_import", "sourcePath"),
            ("animator_add_parameter", "paramType"), ("animator_set_parameter", "paramType"), ("animator_play", "stateName"),
            ("ui_create_canvas", "renderMode"), ("ui_create_panel", "r"), ("ui_find_all", "uiType"),
            ("ui_set_rect_transform", "anchoredPosX"), ("ui_set_rect_transform", "offsetMinX"), ("ui_set_rect_transform", "width"),
            ("ui_create_scrollbar", "direction"), ("ui_set_image", "fillMethod"), ("ui_set_image", "fillOrigin"),
            ("ui_configure_selectable", "normalR"),
            // Agent-eval misuses: values outside the allowed set or format, and params guessed on skills that do not take them.
            ("console_get_logs", "type"), ("console_get_logs", "fromUtc"), ("console_get_logs", "toUtc"),
            ("component:invoke", "executionMode"), ("component:get", "componentType"),
            ("asset_create_folder", "folderPath"), ("gameobject:find", "tag"),
            ("scene_get_hierarchy", "maxDepth"),
            ("hierarchy_describe", "maxDepth"), ("hierarchy_describe", "includeInactive"), ("hierarchy_describe", "maxItemsPerLevel"),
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
