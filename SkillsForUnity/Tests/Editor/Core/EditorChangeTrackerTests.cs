using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class EditorChangeTrackerTests
    {
        private string _tempPath;
        private string _savedOverride;
        private int? _savedMaxCatalogOverride;

        [SetUp]
        public void SetUp()
        {
            _savedOverride = EditorChangeTrackerService.OverrideLogPathForTests;
            _savedMaxCatalogOverride = EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests;
            _tempPath = Path.Combine(Path.GetTempPath(), "UnitySkillsEditorChanges_" + Guid.NewGuid().ToString("N") + ".jsonl");
            EditorChangeTrackerService.OverrideLogPathForTests = _tempPath;
            EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = null;
            EditorChangeTrackerService.ResetForTests(deleteFile: true);
        }

        [TearDown]
        public void TearDown()
        {
            EditorChangeTrackerService.ResetForTests(deleteFile: true);
            EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = _savedMaxCatalogOverride;
            EditorChangeTrackerService.OverrideLogPathForTests = _savedOverride;
            // Hand the live journal back with its own ring and seq, not the emptied state ResetForTests leaves behind.
            EditorChangeTrackerService.ReloadForTests();
            EditorChangeTrackerService.RebuildCatalog();
        }

        [Test]
        public void ReadChanges_ReturnsHistoryAndCursor()
        {
            EditorChangeTrackerService.PublishForTests("file_changes", "editor",
                new JObject { ["imported"] = new JArray("Assets/Player.cs") });

            var result = ToJson(EditorSkills.EditorGetChanges());

            Assert.IsTrue(result.Value<bool>("success"));
            Assert.IsTrue(result.Value<bool>("hasChanges"));
            Assert.AreEqual(1, result.Value<long>("cursor"));
            Assert.AreEqual("Assets/Player.cs", result["changes"]?[0]?["payload"]?["imported"]?[0]?.ToString());
        }

        [Test]
        public void ReadChanges_FiltersTypeAndSource()
        {
            EditorChangeTrackerService.PublishForTests("scene_changes", "rest");
            EditorChangeTrackerService.PublishForTests("file_changes", "editor");
            EditorChangeTrackerService.PublishForTests("scene_saved", "editor");

            var result = ToJson(EditorSkills.EditorGetChanges(types: "scene", source: "manual"));
            var changes = (JArray)result["changes"];

            Assert.AreEqual(1, changes.Count);
            Assert.AreEqual("scene_saved", changes[0]?["type"]?.ToString());
            Assert.AreEqual(3, result.Value<long>("cursor"));
        }

        [Test]
        public void ReadChanges_LimitKeepsNewestAndReportsTruncation()
        {
            for (int i = 0; i < 5; i++)
                EditorChangeTrackerService.PublishForTests("file_changes", "editor", new JObject { ["index"] = i });

            var result = ToJson(EditorSkills.EditorGetChanges(limit: 2));
            var changes = (JArray)result["changes"];

            Assert.IsTrue(result.Value<bool>("truncated"));
            Assert.AreEqual(2, changes.Count);
            Assert.AreEqual(4, changes[0]?["seq"]?.Value<int>());
            Assert.AreEqual(5, changes[1]?["seq"]?.Value<int>());
        }

        [Test]
        public void Journal_ReloadsFromDiskAcrossDomainStyleReset()
        {
            EditorChangeTrackerService.PublishForTests("file_changes", "editor",
                new JObject { ["deleted"] = new JArray("Assets/Old.cs") });

            EditorChangeTrackerService.ReloadForTests();
            var result = ToJson(EditorSkills.EditorGetChanges());

            Assert.AreEqual(1, result.Value<long>("cursor"));
            Assert.AreEqual("Assets/Old.cs", result["changes"]?[0]?["payload"]?["deleted"]?[0]?.ToString());
            Assert.IsTrue(File.ReadLines(_tempPath).Any());
        }

        [Test]
        public void ReadChanges_ReportsDroppedWhenRetentionWasExceeded()
        {
            for (int i = 0; i <= EditorChangeTrackerService.BufferCapacity; i++)
                EditorChangeTrackerService.PublishForTests("file_changes", "editor");

            var result = ToJson(EditorSkills.EditorGetChanges(since: 0, limit: 1));

            Assert.IsTrue(result.Value<bool>("dropped"));
            Assert.AreEqual(2, result.Value<long>("oldestSeq"));
            Assert.AreEqual(EditorChangeTrackerService.BufferCapacity + 1, result.Value<long>("cursor"));

            EditorChangeTrackerService.ReloadForTests();
            var reloaded = ToJson(EditorSkills.EditorGetChanges(since: 0, limit: 1));
            Assert.AreEqual(2, reloaded.Value<long>("oldestSeq"));
            Assert.AreEqual(EditorChangeTrackerService.BufferCapacity + 1, reloaded.Value<long>("cursor"));
        }

        [Test]
        public void ReadChanges_RejectsUnknownFilters()
        {
            var typeError = ToJson(EditorSkills.EditorGetChanges(types: "prefab_magic"));
            var sourceError = ToJson(EditorSkills.EditorGetChanges(source: "external_only"));

            StringAssert.Contains("Unknown change type", typeError.Value<string>("error"));
            StringAssert.Contains("Unknown source", sourceError.Value<string>("error"));
        }

        [Test]
        public void RebuildCatalog_WithinThreshold_PopulatesFullCatalogSynchronously()
        {
            var root = new GameObject("EctCatalogRoot");
            var child = new GameObject("EctCatalogChild");
            var grandChild = new GameObject("EctCatalogGrandChild");
            child.transform.SetParent(root.transform);
            grandChild.transform.SetParent(child.transform);
            grandChild.AddComponent<Light>();
            try
            {
                int totalObjects = CountTrackableSceneObjects();
                EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = totalObjects;
                EditorChangeTrackerService.RebuildCatalog();

                Assert.IsFalse(EditorChangeTrackerService.IsLargeSceneOnDemandCatalog);
                Assert.AreEqual(totalObjects, EditorChangeTrackerService.CatalogCountForTests);

                var destroyed = EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(grandChild));
                Assert.AreEqual("EctCatalogGrandChild", destroyed.Value<string>("name"));
                Assert.AreEqual("EctCatalogRoot/EctCatalogChild/EctCatalogGrandChild", destroyed.Value<string>("path"));
                var components = ((JArray)destroyed["components"]).Select(token => token.Value<string>()).ToArray();
                CollectionAssert.Contains(components, nameof(Transform));
                CollectionAssert.Contains(components, nameof(Light));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RebuildCatalog_ExceedingThreshold_SwitchesToOnDemandWithoutRetainingCatalog()
        {
            var root = new GameObject("EctLargeRoot");
            var child = new GameObject("EctLargeChild");
            child.transform.SetParent(root.transform);
            try
            {
                int totalObjects = CountTrackableSceneObjects();
                Assert.GreaterOrEqual(totalObjects, 2);

                EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = totalObjects - 1;
                EditorChangeTrackerService.RebuildCatalog();

                Assert.IsTrue(EditorChangeTrackerService.IsLargeSceneOnDemandCatalog);
                Assert.AreEqual(0, EditorChangeTrackerService.CatalogCountForTests);
                Assert.AreEqual(0, EditorChangeTrackerService.CatalogChildrenIndexCountForTests);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void LargeSceneOnDemand_SelectionWarmupAllowsDestroyedToEmitFullMetadata()
        {
            var parent = new GameObject("EctWarmParent");
            var child = new GameObject("EctWarmChild");
            child.transform.SetParent(parent.transform);
            child.AddComponent<Light>();
            var savedSelection = Selection.objects;
            try
            {
                EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = 0;
                EditorChangeTrackerService.RebuildCatalog();
                Assert.IsTrue(EditorChangeTrackerService.IsLargeSceneOnDemandCatalog);
                Assert.AreEqual(0, EditorChangeTrackerService.CatalogCountForTests);

                Selection.activeGameObject = child;
                EditorChangeTrackerService.OnSelectionChanged();

                Assert.AreEqual(1, EditorChangeTrackerService.CatalogCountForTests,
                    "selection warm-up should catalog selected objects shallowly without walking the full scene");

                var destroyed = EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(child));
                Assert.AreEqual("EctWarmChild", destroyed.Value<string>("name"));
                Assert.AreEqual("EctWarmParent/EctWarmChild", destroyed.Value<string>("path"));
                var components = ((JArray)destroyed["components"]).Select(token => token.Value<string>()).ToArray();
                CollectionAssert.Contains(components, nameof(Transform));
                CollectionAssert.Contains(components, nameof(Light));
                Assert.AreEqual(0, EditorChangeTrackerService.CatalogCountForTests);
            }
            finally
            {
                Selection.objects = savedSelection;
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [Test]
        public void LargeSceneOnDemand_UpsertCatalogAllowsDestroyedToEmitFullMetadata()
        {
            var go = new GameObject("EctOnDemandUpsert");
            go.AddComponent<Light>();
            try
            {
                EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = 0;
                EditorChangeTrackerService.RebuildCatalog();
                Assert.IsTrue(EditorChangeTrackerService.IsLargeSceneOnDemandCatalog);

                EditorChangeTrackerService.UpsertCatalog(go);
                var destroyed = EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(go));

                Assert.AreEqual("EctOnDemandUpsert", destroyed.Value<string>("name"));
                Assert.AreEqual("EctOnDemandUpsert", destroyed.Value<string>("path"));
                var components = ((JArray)destroyed["components"]).Select(token => token.Value<string>()).ToArray();
                CollectionAssert.Contains(components, nameof(Light));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void CaptureDestroyed_RemovesEntireCatalogedSubtreeWithoutTouchingSiblings()
        {
            var root = new GameObject("EctSubtreeRoot");
            var childA = new GameObject("EctSubtreeChildA");
            var grandChildA = new GameObject("EctSubtreeGrandChildA");
            var childB = new GameObject("EctSubtreeChildB");
            var sibling = new GameObject("EctSubtreeSibling");
            childA.transform.SetParent(root.transform);
            grandChildA.transform.SetParent(childA.transform);
            childB.transform.SetParent(root.transform);
            try
            {
                int totalObjects = CountTrackableSceneObjects();
                EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = totalObjects;
                EditorChangeTrackerService.RebuildCatalog();

                var rootDestroyed = EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(root));
                Assert.AreEqual("EctSubtreeRoot", rootDestroyed.Value<string>("path"));

                // All descendants under root must have been removed from the catalog.
                Assert.IsNull(EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(childA))["path"]);
                Assert.IsNull(EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(grandChildA))["path"]);
                Assert.IsNull(EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(childB))["path"]);

                // Unrelated siblings must remain cataloged.
                var siblingDestroyed = EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(sibling));
                Assert.AreEqual("EctSubtreeSibling", siblingDestroyed.Value<string>("path"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(sibling);
            }
        }

        [Test]
        public void CaptureReparented_UpdatesParentIndexSoOldParentDestroyPreservesMovedChild()
        {
            var parentA = new GameObject("EctMoveParentA");
            var parentB = new GameObject("EctMoveParentB");
            var child = new GameObject("EctMoveChild");
            child.transform.SetParent(parentA.transform);
            try
            {
                int totalObjects = CountTrackableSceneObjects();
                EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = totalObjects;
                EditorChangeTrackerService.RebuildCatalog();

                child.transform.SetParent(parentB.transform);
                var reparented = EditorChangeTrackerService.CaptureReparented(
                    UnityObjectIdUtility.GetEntityId(child),
                    UnityObjectIdUtility.GetEntityId(parentB));
                Assert.AreEqual("EctMoveParentA/EctMoveChild", reparented.Value<string>("fromPath"));
                Assert.AreEqual("EctMoveParentB/EctMoveChild", reparented.Value<string>("toPath"));

                EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(parentA));

                var childDestroyed = EditorChangeTrackerService.CaptureDestroyed(UnityObjectIdUtility.GetEntityId(child));
                Assert.AreEqual("EctMoveParentB/EctMoveChild", childDestroyed.Value<string>("path"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parentA);
                UnityEngine.Object.DestroyImmediate(parentB);
            }
        }

        [Test]
        public void LargeSceneOnDemand_CaptureReparentedCapsSubtreeTraversal()
        {
            var parent = new GameObject("EctCapNewParent");
            var root = new GameObject("EctCapLargeSubtree");
            int extraChildren = EditorChangeTrackerService.LargeSceneSubtreeCap + 10;
            for (int i = 0; i < extraChildren; i++)
            {
                var child = new GameObject("Child_" + i);
                child.transform.SetParent(root.transform);
            }
            try
            {
                EditorChangeTrackerService.OverrideMaxFullCatalogObjectsForTests = 0;
                EditorChangeTrackerService.RebuildCatalog();
                Assert.IsTrue(EditorChangeTrackerService.IsLargeSceneOnDemandCatalog);

                root.transform.SetParent(parent.transform);
                EditorChangeTrackerService.CaptureReparented(
                    UnityObjectIdUtility.GetEntityId(root),
                    UnityObjectIdUtility.GetEntityId(parent));

                Assert.AreEqual(EditorChangeTrackerService.LargeSceneSubtreeCap,
                    EditorChangeTrackerService.CatalogCountForTests);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
                if (root != null)
                    UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static int CountTrackableSceneObjects()
        {
            int count = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded)
                    continue;
                foreach (var root in scene.GetRootGameObjects())
                    count += CountTrackableSubtree(root);
            }
            return count;
        }

        private static int CountTrackableSubtree(GameObject go)
        {
            if (go == null || !go.scene.IsValid() ||
                (go.hideFlags & (HideFlags.DontSave | HideFlags.HideAndDontSave)) != 0)
            {
                return 0;
            }

            int total = 1;
            var transform = go.transform;
            for (int i = 0; i < transform.childCount; i++)
                total += CountTrackableSubtree(transform.GetChild(i).gameObject);
            return total;
        }

        private static JObject ToJson(object value)
        {
            return JObject.Parse(JsonConvert.SerializeObject(value));
        }
    }
}

// Producer:Betsy
