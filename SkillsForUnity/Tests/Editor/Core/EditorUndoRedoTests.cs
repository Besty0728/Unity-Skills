using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class EditorUndoRedoTests
    {
        private SurfaceProfileKind _savedProfile;

        [SetUp]
        public void SetUp()
        {
            // gameobject:create is withdrawn under the Guide / NoSceneAuthoring profiles, and the
            // profile pref is global to the machine. Pin Full so the probe exercises undo/redo
            // rather than the surface gate; restore afterward.
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
        }

        [TearDown]
        public void TearDown()
        {
            SkillsSurfaceProfile.Current = _savedProfile;
        }

        [Test]
        public void EditorUndoRedo_RestoresLatestSkillMutation()
        {
            var create = Execute("gameobject", @"{""action"":""create"",""name"":""UndoProbe"",""primitiveType"":""Cube""}");
            Assert.That(create["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(GameObject.Find("UndoProbe"), Is.Not.Null);

            var undo = Execute("editor", "{\"action\":\"undo\"}");
            Assert.That(undo["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(GameObject.Find("UndoProbe"), Is.Null);

            var redo = Execute("editor", "{\"action\":\"redo\"}");
            Assert.That(redo["status"]?.ToString(), Is.EqualTo("success"));
            Assert.That(GameObject.Find("UndoProbe"), Is.Not.Null);
        }

        private static JObject Execute(string skillName, string jsonBody)
        {
            return JObject.Parse(SkillRouter.Execute(skillName, jsonBody));
        }
    }
}

// Producer:Betsy
