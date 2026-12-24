using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UnitySkills.Tests.Core
{
    /// <summary>
    /// GameObjectFinder walked the scenes with a stack fed in Hierarchy order, so it ran bottom-up: a name several objects
    /// share bound the bottom-most one, the last loaded scene beat the first, and a path cache hit disagreed with the path
    /// walk. It now walks in Hierarchy order, an exact-case path beats one that matches only ignoring case, and an entityId
    /// or instanceId that names nothing is a miss instead of a fallback to the path or name, which could bind a same-name object.
    /// A name containing '/' with no exact match resolves as a hierarchy path before the word/substring fallback.
    /// </summary>
    [TestFixture]
    public class GameObjectFinderOrderTests
    {
        private const string SceneFolder = "Assets/Temp/FinderOrderScenes";

        private ModePreferenceSnapshot _modePreferences;
        private SurfaceProfileKind _savedProfile;

        [OneTimeSetUp]
        public void OneTimeSetUp() => _modePreferences = ModePreferenceSnapshot.Capture();

        [OneTimeTearDown]
        public void OneTimeTearDown() => _modePreferences.Restore();

        [SetUp]
        public void SetUp()
        {
            SkillsModeManager.ResetForTests();
            SkillsModeManager.ExistingInstallOverrideForTests = false;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            ConfirmationTokenService.RequireConfirmationOverrideForTests = false;
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
            GameObjectFinder.DrainResolutionNotes();
        }

        [TearDown]
        public void TearDown()
        {
            SkillsSurfaceProfile.Current = _savedProfile;
            ConfirmationTokenService.RequireConfirmationOverrideForTests = null;
            SkillsModeManager.ClearOneShotBypass();
            SkillsModeManager.ResetForTests();
            SkillsModeManager.ExistingInstallOverrideForTests = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObjectFinder.InvalidateCache();
            GameObjectFinder.DrainResolutionNotes();
        }

        [Test]
        public void SameNameRoots_BindTheTopMost()
        {
            var top = Create("Twin");
            Create("Twin");

            var (go, error) = GameObjectFinder.FindOrError(name: "Twin");

            Assert.That(error, Is.Null);
            Assert.That(go, Is.EqualTo(top));
            Assert.That(GameObjectFinder.DrainResolutionNotes(), Has.Some.Contains("matches 2 objects"));
        }

        [Test]
        public void SameNameSiblings_BindTheFirst_ByNameAndByPath()
        {
            var shelf = Create("Shelf");
            var first = Create("Book", shelf);
            Create("Book", shelf);

            Assert.That(GameObjectFinder.FindOrError(name: "Book").go, Is.EqualTo(first));
            Assert.That(GameObjectFinder.FindByPath("Shelf/Book"), Is.EqualTo(first));
        }

        [Test]
        public void Cousins_FollowHierarchyOrder()
        {
            var a = Create("A");
            var b = Create("B");
            var underA = Create("X", a);
            Create("X", b);

            Assert.That(GameObjectFinder.FindOrError(name: "X").go, Is.EqualTo(underA));
        }

        [Test]
        public void Ancestor_BeatsASameNameDescendant()
        {
            var outer = Create("Node");
            Create("Node", outer);

            Assert.That(GameObjectFinder.FindOrError(name: "Node").go, Is.EqualTo(outer));
        }

        [Test]
        public void ComponentLookup_TakesTheTopMost()
        {
            var top = Create("Upper");
            top.AddComponent<BoxCollider>();
            Create("Lower").AddComponent<BoxCollider>();

            Assert.That(GameObjectFinder.Find(componentType: "BoxCollider"), Is.EqualTo(top));
        }

        [Test]
        public void SceneObjects_AreListedInHierarchyPreOrder()
        {
            var a = Create("A");
            Create("A1", a);
            var a2 = Create("A2", a);
            Create("A2a", a2);
            var b = Create("B");
            Create("B1", b);
            GameObjectFinder.InvalidateCache();

            var expected = new List<GameObject>();
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                AddPreOrder(root.transform, expected);

            Assert.That(GameObjectFinder.GetSceneObjects().ToList(), Is.EqualTo(expected));
        }

        [Test]
        public void ExactCasePath_BeatsOneThatMatchesOnlyIgnoringCase()
        {
            var root = Create("Root");
            var lower = Create("cube", root);
            var exact = Create("Cube", root);

            Assert.That(GameObjectFinder.FindByPath("Root/Cube"), Is.EqualTo(exact));
            Assert.That(GameObjectFinder.FindByPath("Root/cube"), Is.EqualTo(lower));
            Assert.That(GameObjectFinder.FindByPath("ROOT/CUBE"), Is.EqualTo(lower), "Ignoring case, the first in Hierarchy order.");
        }

        [Test]
        public void PathWalk_AgreesWithTheCache()
        {
            var shelf = Create("Shelf");
            var cachedFirst = Create("Book", shelf);
            Create("Book", shelf);
            GameObjectFinder.InvalidateCache();
            GameObjectFinder.GetSceneObjects();
            Assert.That(GameObjectFinder.FindByPath("Shelf/Book"), Is.EqualTo(cachedFirst));

            // Created after the cache was built, so only the path walk can reach them.
            var late = Create("Late");
            var walkedFirst = Create("Leaf", late);
            Create("Leaf", late);

            Assert.That(GameObjectFinder.FindByPath("Late/Leaf"), Is.EqualTo(walkedFirst));
        }

        [Test]
        public void FirstLoadedScene_Wins_AndAScenePrefixedPathPicksTheOther()
        {
            var createdTemp = EnsureSceneFolder();
            try
            {
                var mainScene = SceneManager.GetActiveScene();
                var first = Create("Shared");
                // An additive scene can only be created once the untitled main scene has a file.
                Assert.That(EditorSceneManager.SaveScene(mainScene, SceneFolder + "/FinderOrderMain.unity"), Is.True);
                var extra = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                Assert.That(EditorSceneManager.SaveScene(extra, SceneFolder + "/FinderOrderExtra.unity"), Is.True);
                var second = new GameObject("Shared");
                SceneManager.MoveGameObjectToScene(second, extra);
                GameObjectFinder.InvalidateCache();

                Assert.That(GameObjectFinder.FindOrError(name: "Shared").go, Is.EqualTo(first));
                Assert.That(GameObjectFinder.FindByPath("Shared"), Is.EqualTo(first));
                Assert.That(GameObjectFinder.FindByPath(extra.name + "/Shared"), Is.EqualTo(second));
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                DeleteSceneFolder(createdTemp);
            }
        }

        [Test]
        public void GameObjectFind_ListsObjectsTopDown()
        {
            Create("OrderProbe_A");
            var b = Create("OrderProbe_B");
            Create("OrderProbe_B1", b);
            Create("OrderProbe_C");
            GameObjectFinder.InvalidateCache();

            var response = Execute("gameobject", new JObject { ["action"] = "find", ["name"] = "OrderProbe_" });

            Assert.That(response["status"]?.ToString(), Is.EqualTo("success"), response.ToString(Formatting.None));
            Assert.That(response["result"]?["objects"]?.Select(item => item["name"]?.ToString()),
                Is.EqualTo(new[] { "OrderProbe_A", "OrderProbe_B", "OrderProbe_B1", "OrderProbe_C" }));
        }

        [Test]
        public void StaleEntityId_IsAMiss_NeverTheSameNameObject()
        {
            var doomed = Create("Crate");
            var staleId = Id(doomed);
            Object.DestroyImmediate(doomed);
            var survivor = Create("Crate");
            GameObjectFinder.InvalidateCache();

            var (go, error) = GameObjectFinder.FindOrError(name: "Crate", path: "Crate", entityId: staleId);

            Assert.That(go, Is.Null);
            var json = JObject.FromObject(error);
            Assert.That(json["errorCode"]?.ToString(), Is.EqualTo("TARGET_NOT_FOUND"));
            Assert.That(json["error"]?.ToString(), Is.EqualTo($"GameObject not found: entityId {staleId}"));
            Assert.That(json["suggestedFixes"]?[0]?["reason"]?.ToString(), Does.Contain("stale").And.Contain("path or name"));
            Assert.That(GameObjectFinder.Find(name: "Crate", entityId: staleId), Is.Null);
            Assert.That(survivor, Is.Not.Null);
        }

        [Test]
        public void StaleEntityId_LeavesTheSameNameObjectUntouched()
        {
            var doomed = Create("Crate");
            var staleId = Id(doomed);
            Object.DestroyImmediate(doomed);
            var survivor = Create("Crate");
            GameObjectFinder.InvalidateCache();

            var response = Execute("gameobject", new JObject { ["action"] = "set_active", ["entityId"] = staleId, ["name"] = "Crate", ["active"] = false });

            Assert.That(response["status"]?.ToString(), Is.EqualTo("error"), response.ToString(Formatting.None));
            Assert.That(response["error"]?.ToString(), Does.Contain("entityId").And.Contain(staleId));
            Assert.That(survivor.activeSelf, Is.True, "A stale id must not land on the same-name object.");
        }

        [Test]
        public void StaleInstanceId_IsAMiss_AndSaysItMayBeStale()
        {
            var doomed = Create("Crate");
            var staleId = UnityObjectIdUtility.GetObjectId(doomed);
            if (staleId == 0) Assert.Ignore("This Unity version has no legacy instance ids.");
            Object.DestroyImmediate(doomed);
            Create("Crate");
            GameObjectFinder.InvalidateCache();

            var (go, error) = GameObjectFinder.FindOrError(name: "Crate", instanceId: staleId);

            Assert.That(go, Is.Null);
            var json = JObject.FromObject(error);
            Assert.That(json["errorCode"]?.ToString(), Is.EqualTo("TARGET_NOT_FOUND"));
            Assert.That(json["error"]?.ToString(), Is.EqualTo($"GameObject not found: instanceId {staleId}"));
            Assert.That(json["suggestedFixes"]?[0]?["reason"]?.ToString(), Does.Contain("stale").And.Contain("path or name"));
        }

        [Test]
        public void InstanceId_WithoutLegacyIds_PointsToTheEntityId()
        {
            var crate = Create("Crate");
            if (UnityObjectIdUtility.GetObjectId(crate) != 0) Assert.Ignore("Only Unity 6000.4+ has no legacy instance ids.");

            var (go, error) = GameObjectFinder.FindOrError(name: "Crate", instanceId: 12345);

            Assert.That(go, Is.Null);
            Assert.That(JObject.FromObject(error)["suggestedFixes"]?[0]?["reason"]?.ToString(), Does.Contain("entityId"));
        }

        [Test]
        public void EntityIdOfANonGameObject_NamesItsKind()
        {
            var texture = new Texture2D(2, 2);
            try
            {
                Create("Crate");
                var (go, error) = GameObjectFinder.FindOrError(name: "Crate", entityId: Id(texture));

                Assert.That(go, Is.Null);
                var json = JObject.FromObject(error);
                Assert.That(json["errorCode"]?.ToString(), Is.EqualTo("TARGET_NOT_FOUND"));
                Assert.That(json["error"]?.ToString(), Does.Contain("names a Texture2D"));
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void EntityIdOfAComponent_ResolvesItsGameObject()
        {
            var holder = Create("Holder");
            var box = holder.AddComponent<BoxCollider>();

            Assert.That(GameObjectFinder.Find(entityId: Id(box)), Is.EqualTo(holder));
        }

        [Test]
        public void EntityId_OutranksAConflictingName_AndSaysSo()
        {
            var target = Create("Left");
            Create("Right");

            var (go, _) = GameObjectFinder.FindOrError(name: "Right", entityId: Id(target));

            Assert.That(go, Is.EqualTo(target));
            Assert.That(GameObjectFinder.DrainResolutionNotes(), Has.Some.Contains($"entityId {Id(target)} outranks name 'Right'"));
        }

        [TestCase("")]
        [TestCase("  ")]
        [TestCase("0")]
        public void BlankOrZeroEntityId_IsNotALocator(string entityId)
        {
            var solo = Create("Solo");

            Assert.That(GameObjectFinder.Find(name: "Solo", entityId: entityId), Is.EqualTo(solo));
        }

        [Test]
        public void NameWithSlash_ResolvesAsHierarchyPath_AndSaysSo()
        {
            var root = Create("Root");
            var hall = Create("Hall", root);
            var markers = Create("Markers", hall);

            var (go, error) = GameObjectFinder.FindOrError(name: "Root/Hall/Markers");

            Assert.That(error, Is.Null);
            Assert.That(go, Is.EqualTo(markers));
            Assert.That(GameObjectFinder.DrainResolutionNotes(),
                Has.Some.Contains("name 'Root/Hall/Markers' has no exact match; resolved as a hierarchy path (path: Root/Hall/Markers)"));
            Assert.That(GameObjectFinder.Find(name: "Root/Hall/Markers"), Is.EqualTo(markers));
        }

        [Test]
        public void NameWithSlash_ExactNameStillWins()
        {
            var root = Create("Root");
            Create("Hall", root);
            var literal = Create("Root/Hall");

            var (go, error) = GameObjectFinder.FindOrError(name: "Root/Hall");

            Assert.That(error, Is.Null);
            Assert.That(go, Is.EqualTo(literal));
            Assert.That(GameObjectFinder.DrainResolutionNotes(), Has.None.Contains("hierarchy path"));
        }

        [Test]
        public void NameWithSlash_MatchingNeitherNameNorPath_IsStillNotFound()
        {
            Create("Root");

            var (go, error) = GameObjectFinder.FindOrError(name: "Root/Missing");

            Assert.That(go, Is.Null);
            var json = JObject.FromObject(error);
            Assert.That(json["errorCode"]?.ToString(), Is.EqualTo("TARGET_NOT_FOUND"));
            Assert.That(json["error"]?.ToString(), Is.EqualTo("GameObject not found: name 'Root/Missing'"));
            Assert.That(GameObjectFinder.DrainResolutionNotes(), Has.None.Contains("hierarchy path"));
        }

        [Test]
        public void NameWithSlash_PathBeatsASubstringHit()
        {
            var root = Create("Root");
            var hall = Create("Hall", root);
            Create("xRoot/Hallx");

            var (go, error) = GameObjectFinder.FindOrError(name: "Root/Hall");

            Assert.That(error, Is.Null);
            Assert.That(go, Is.EqualTo(hall));
            Assert.That(GameObjectFinder.DrainResolutionNotes(), Has.Some.Contains("resolved as a hierarchy path"));
        }

        [Test]
        public void NameWithSlash_NoPathMatch_FallsBackToSubstring()
        {
            var lookalike = Create("xRoot/Hallx");

            var (go, error) = GameObjectFinder.FindOrError(name: "Root/Hall");

            Assert.That(error, Is.Null);
            Assert.That(go, Is.EqualTo(lookalike));
            var notes = GameObjectFinder.DrainResolutionNotes();
            Assert.That(notes, Has.Some.Contains("resolved by substring to 'xRoot/Hallx'"));
            Assert.That(notes, Has.None.Contains("hierarchy path"));
        }

        [Test]
        public void NameWithSlash_ReachesInactiveObjects_ThroughALeadingSlash()
        {
            var root = Create("Root");
            var hall = Create("Hall", root);
            hall.SetActive(false);

            Assert.That(GameObjectFinder.FindOrError(name: "/Root/Hall").go, Is.EqualTo(hall));
            Assert.That(GameObjectFinder.DrainResolutionNotes(), Has.Some.Contains("resolved as a hierarchy path (path: Root/Hall)"));
        }

        [Test]
        public void NameWithSlash_MatchingOnlyIgnoringCase_NotesThat()
        {
            var root = Create("Root");
            var hall = Create("Hall", root);

            Assert.That(GameObjectFinder.FindOrError(name: "root/HALL").go, Is.EqualTo(hall));

            var notes = GameObjectFinder.DrainResolutionNotes();
            Assert.That(notes, Has.Some.Contains("resolved as a hierarchy path (path: Root/Hall)"));
            Assert.That(notes, Has.Some.Contains("path 'root/HALL' matched 'Root/Hall' case-insensitively"));
        }

        [Test]
        public void NameWithSlash_AfterAMissedPath_NotesBothSteps()
        {
            var root = Create("Root");
            var hall = Create("Hall", root);

            Assert.That(GameObjectFinder.FindOrError(name: "Root/Hall", path: "Nope/Nowhere").go, Is.EqualTo(hall));

            var notes = GameObjectFinder.DrainResolutionNotes();
            Assert.That(notes, Has.Some.Contains("resolved as a hierarchy path"));
            Assert.That(notes, Has.Some.Contains("path 'Nope/Nowhere' not found; resolved by name 'Root/Hall' instead"));
        }

        [Test]
        public void NameWithSlash_EntityIdStillDecidesAlone()
        {
            var root = Create("Root");
            Create("Hall", root);
            var target = Create("Target");
            var doomed = Create("Doomed");
            var staleId = Id(doomed);
            Object.DestroyImmediate(doomed);
            GameObjectFinder.InvalidateCache();

            var (hit, hitError) = GameObjectFinder.FindOrError(name: "Root/Hall", entityId: Id(target));
            Assert.That(hitError, Is.Null);
            Assert.That(hit, Is.EqualTo(target));
            var notes = GameObjectFinder.DrainResolutionNotes();
            Assert.That(notes, Has.Some.Contains("outranks name 'Root/Hall'"));
            Assert.That(notes, Has.None.Contains("hierarchy path"));

            var (miss, missError) = GameObjectFinder.FindOrError(name: "Root/Hall", entityId: staleId);
            Assert.That(miss, Is.Null, "A stale id must not fall back to the path in the name.");
            Assert.That(JObject.FromObject(missError)["error"]?.ToString(), Is.EqualTo($"GameObject not found: entityId {staleId}"));
        }

        [Test]
        public void NameWithoutSlash_BehavesAsBefore()
        {
            var root = Create("Root");
            var hall = Create("Hall", root);

            Assert.That(GameObjectFinder.FindOrError(name: "Hall").go, Is.EqualTo(hall));
            Assert.That(GameObjectFinder.DrainResolutionNotes(), Is.Empty);

            Assert.That(GameObjectFinder.FindOrError(name: "Hal").go, Is.EqualTo(hall));
            var notes = GameObjectFinder.DrainResolutionNotes();
            Assert.That(notes, Has.Some.Contains("resolved by substring to 'Hall'"));
            Assert.That(notes, Has.None.Contains("hierarchy path"));
        }

        [Test]
        public void GetCachedPath_ColdCache_DoesNotBuildFullSceneCache()
        {
            var root = Create("ColdRoot");
            var child = Create("ColdChild", root);
            GameObjectFinder.InvalidateCache();

            Assert.That(GameObjectFinder.GetCachedPath(child), Is.EqualTo("ColdRoot/ColdChild"));
            Assert.That(IsFinderCacheValid(), Is.False,
                "GetCachedPath on a cold cache must walk parents directly instead of indexing the whole scene.");
        }

        [Test]
        public void GetCachedPath_WarmCache_ScalesLinearlyAcrossLargeScene()
        {
            var root = Create("PerfRoot");
            const int count = 2000;
            for (int i = 0; i < count; i++)
                Create("Node_" + i, root);

            GameObjectFinder.InvalidateCache();
            var all = GameObjectFinder.GetSceneObjects();
            Assert.That(all.Count, Is.GreaterThanOrEqualTo(count + 1));

            var sw = Stopwatch.StartNew();
            int matched = 0;
            for (int i = 0; i < all.Count; i++)
            {
                var path = GameObjectFinder.GetCachedPath(all[i]);
                if (path != null && path.StartsWith("PerfRoot/Node_"))
                    matched++;
            }
            sw.Stop();

            Assert.That(matched, Is.EqualTo(count));
            Assert.That(IsFinderCacheValid(), Is.True);
            Assert.That(sw.ElapsedMilliseconds, Is.LessThan(5000),
                $"GetCachedPath loop over {all.Count} objects took {sw.ElapsedMilliseconds}ms (expected linear O(N)).");
        }

        [Test]
        public void SynchronousDestroyImmediate_WithoutManualInvalidation_DoesNotThrowOnSubsequentLookups()
        {
            var victim = Create("SyncVictim");
            var survivor = Create("SyncSurvivor");

            // Prime the cache and destroy synchronously without calling InvalidateCache().
            GameObjectFinder.GetSceneObjects();
            Assert.That(GameObjectFinder.FindByPath("SyncVictim"), Is.EqualTo(victim));
            Object.DestroyImmediate(victim);

            Assert.That(GameObjectFinder.FindByPath("SyncVictim"), Is.Null);
            Assert.That(GameObjectFinder.Find(name: "SyncSurvivor"), Is.EqualTo(survivor));
            Assert.That(GameObjectFinder.FindByNameCaseInsensitive("syncsurvivor"), Is.EqualTo(survivor));
            Assert.That(GameObjectFinder.FindAll(name: "SyncSurvivor"), Is.EquivalentTo(new[] { survivor }));
        }

        [Test]
        public void RegisterCreated_IsIdempotentAndUpdatesCachedPaths()
        {
            Create("Base");
            GameObjectFinder.GetSceneObjects();

            var extra = Create("ExtraRoot");
            var child = Create("ExtraChild", extra);

            GameObjectFinder.RegisterCreated(extra);
            GameObjectFinder.RegisterCreated(extra);

            var all = GameObjectFinder.GetSceneObjects();
            Assert.That(all.Count(o => o == extra), Is.EqualTo(1));
            Assert.That(all.Count(o => o == child), Is.EqualTo(1));
            Assert.That(GameObjectFinder.GetCachedPath(child), Is.EqualTo("ExtraRoot/ExtraChild"));
        }

        [Test]
        public void FindByPath_ColdCache_ResolvesNestedAndMissingPathsWithoutBuildingCache()
        {
            var root = Create("Root");
            var mid = Create("Mid", root);
            var leaf = Create("Leaf", mid);
            GameObjectFinder.InvalidateCache();

            Assert.That(GameObjectFinder.FindByPath("Root/Mid/Leaf"), Is.EqualTo(leaf));
            Assert.That(GameObjectFinder.FindByPath("/Root/Mid/Leaf/"), Is.EqualTo(leaf));
            Assert.That(GameObjectFinder.Find(path: "Root/Mid/Leaf"), Is.EqualTo(leaf));
            Assert.That(GameObjectFinder.FindOrError(path: "Root/Mid/Leaf").go, Is.EqualTo(leaf));
            Assert.That(GameObjectFinder.FindByPath("NoSuchRoot/Child"), Is.Null);
            Assert.That(GameObjectFinder.FindByPath("Root/Mid/Missing"), Is.Null);
            var (missingGo, missingError) = GameObjectFinder.FindOrError(path: "Root/Mid/Missing");
            Assert.That(missingGo, Is.Null);
            Assert.That(missingError, Is.Not.Null);

            AssertFinderCacheIsCold();
        }

        [Test]
        public void FindByPath_ColdCache_FindsInactiveObjectsWithoutBuildingCache()
        {
            var root = Create("InactiveRoot");
            var branch = Create("Branch", root);
            var leaf = Create("HiddenLeaf", branch);
            branch.SetActive(false);
            leaf.SetActive(false);
            root.SetActive(false);
            GameObjectFinder.InvalidateCache();

            Assert.That(GameObjectFinder.FindByPath("InactiveRoot/Branch/HiddenLeaf"), Is.EqualTo(leaf));
            AssertFinderCacheIsCold();
        }

        [Test]
        public void FindByPath_ColdCache_ResolvesScenePrefixedPathsExactAndCaseInsensitiveWithoutBuildingCache()
        {
            var createdTemp = EnsureSceneFolder();
            try
            {
                var mainScene = SceneManager.GetActiveScene();
                var mainRoot = Create("Shared");
                Create("Leaf", mainRoot);
                Assert.That(EditorSceneManager.SaveScene(mainScene, SceneFolder + "/ColdPathMain.unity"), Is.True);

                var extra = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                Assert.That(EditorSceneManager.SaveScene(extra, SceneFolder + "/ColdPathExtra.unity"), Is.True);
                var extraRoot = new GameObject("Shared");
                SceneManager.MoveGameObjectToScene(extraRoot, extra);
                var extraLeaf = Create("Leaf", extraRoot);
                GameObjectFinder.InvalidateCache();

                Assert.That(GameObjectFinder.FindByPath(extra.name + "/Shared/Leaf"), Is.EqualTo(extraLeaf));
                Assert.That(GameObjectFinder.FindByPath(extra.name.ToLowerInvariant() + "/shared/leaf"), Is.EqualTo(extraLeaf));
                AssertFinderCacheIsCold();
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                DeleteSceneFolder(createdTemp);
            }
        }

        [Test]
        public void FindByPath_ColdCache_PrefersExactCaseOverCaseInsensitiveAcrossRootsAndSiblings()
        {
            var lowerRoot = Create("group");
            var lowerTarget = Create("Target", lowerRoot);
            var exactRoot = Create("Group");
            var exactLowerChild = Create("target", exactRoot);
            var exactTarget = Create("Target", exactRoot);
            GameObjectFinder.InvalidateCache();

            Assert.That(GameObjectFinder.FindByPath("Group/Target"), Is.EqualTo(exactTarget));
            Assert.That(GameObjectFinder.FindByPath("Group/target"), Is.EqualTo(exactLowerChild));
            Assert.That(GameObjectFinder.FindByPath("GROUP/TARGET"), Is.EqualTo(lowerTarget),
                "When no exact-case path exists, the first case-insensitive match in Hierarchy order wins.");
            AssertFinderCacheIsCold();
        }

        [Test]
        public void FindByPath_ColdCache_BacktracksAcrossDuplicateSiblingPrefixes()
        {
            var firstGroup = Create("Group");
            Create("Other", firstGroup);
            var firstSub = Create("Sub", firstGroup);
            Create("Wrong", firstSub);

            var secondGroup = Create("Group");
            var targetUnderSecondRoot = Create("Target", secondGroup);
            var secondSub = Create("Sub", firstGroup);
            var leafUnderSecondSub = Create("Leaf", secondSub);
            GameObjectFinder.InvalidateCache();

            Assert.That(GameObjectFinder.FindByPath("Group/Target"), Is.EqualTo(targetUnderSecondRoot));
            Assert.That(GameObjectFinder.FindByPath("Group/Sub/Leaf"), Is.EqualTo(leafUnderSecondSub));
            AssertFinderCacheIsCold();
        }

        [Test]
        public void FindByPath_ColdCache_SupportsLiteralSlashesInGameObjectNames()
        {
            var slashRoot = Create("UI/Overlay");
            var slashMid = Create("Panel/Grid", slashRoot);
            var slashLeaf = Create("Slot/1", slashMid);
            GameObjectFinder.InvalidateCache();

            Assert.That(GameObjectFinder.FindByPath("UI/Overlay"), Is.EqualTo(slashRoot));
            Assert.That(GameObjectFinder.FindByPath("UI/Overlay/Panel/Grid/Slot/1"), Is.EqualTo(slashLeaf));
            Assert.That(GameObjectFinder.FindByPath("ui/overlay/panel/grid/slot/1"), Is.EqualTo(slashLeaf));
            AssertFinderCacheIsCold();
        }

        [Test]
        public void FindByPath_WarmCache_UsesCacheAndHandlesDestroyedCachedEntriesCleanly()
        {
            var root = Create("WarmRoot");
            var lower = Create("item", root);
            var exact = Create("Item", root);
            var solo = Create("Solo", root);
            GameObjectFinder.InvalidateCache();

            // Explicitly warm the scene cache.
            GameObjectFinder.GetSceneObjects();
            Assert.That(IsFinderCacheValid(), Is.True);
            Assert.That(IsFinderCacheAllocated(), Is.True);

            Assert.That(GameObjectFinder.FindByPath("WarmRoot/Item"), Is.EqualTo(exact));
            Assert.That(GameObjectFinder.FindByPath("WARMROOT/ITEM"), Is.EqualTo(lower));
            Assert.That(GameObjectFinder.FindByPath("WarmRoot/Solo"), Is.EqualTo(solo));
            Assert.That(IsFinderCacheValid(), Is.True);

            // Destroy cached exact target synchronously without invalidating cache:
            // FindByPath must invalidate and fall back cleanly to the live scene's case-insensitive match.
            Object.DestroyImmediate(exact);
            Assert.That(GameObjectFinder.FindByPath("WarmRoot/Item"), Is.EqualTo(lower));
            AssertFinderCacheIsCold();

            // Re-warm, destroy the only matching target, and confirm null return + clean invalidation.
            GameObjectFinder.GetSceneObjects();
            Assert.That(IsFinderCacheValid(), Is.True);
            Object.DestroyImmediate(solo);
            Assert.That(GameObjectFinder.FindByPath("WarmRoot/Solo"), Is.Null);
            AssertFinderCacheIsCold();
        }

        private static void AssertFinderCacheIsCold()
        {
            Assert.That(IsFinderCacheValid(), Is.False, "FindByPath must not mark the full scene cache valid.");
            Assert.That(IsFinderCacheAllocated(), Is.False, "FindByPath must not allocate _cachedSceneData.");
        }

        private static bool IsFinderCacheAllocated()
        {
            var field = typeof(GameObjectFinder).GetField("_cachedSceneData", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null);
            return field.GetValue(null) != null;
        }

        private static bool IsFinderCacheValid()
        {
            var field = typeof(GameObjectFinder).GetField("_cacheValid", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(field, Is.Not.Null);
            return (bool)field.GetValue(null);
        }

        private static GameObject Create(string name, GameObject parent = null)
        {
            var go = new GameObject(name);
            if (parent != null)
                go.transform.SetParent(parent.transform, false);
            return go;
        }

        private static void AddPreOrder(Transform transform, List<GameObject> into)
        {
            into.Add(transform.gameObject);
            foreach (Transform child in transform)
                AddPreOrder(child, into);
        }

        private static string Id(Object obj) => UnityObjectIdUtility.GetEntityId(obj);

        private static JObject Execute(string skill, JObject args) =>
            JObject.Parse(SkillRouter.Execute(skill, args.ToString(Formatting.None)));

        /// <summary>Creates the scene folder; true when Assets/Temp had to be created for it, so cleanup removes that too.</summary>
        private static bool EnsureSceneFolder()
        {
            var createdTemp = !AssetDatabase.IsValidFolder("Assets/Temp");
            if (createdTemp)
                AssetDatabase.CreateFolder("Assets", "Temp");
            if (!AssetDatabase.IsValidFolder(SceneFolder))
                AssetDatabase.CreateFolder("Assets/Temp", "FinderOrderScenes");
            return createdTemp;
        }

        private static void DeleteSceneFolder(bool createdTemp)
        {
            if (AssetDatabase.IsValidFolder(SceneFolder))
                AssetDatabase.DeleteAsset(SceneFolder);
            if (createdTemp && AssetDatabase.IsValidFolder("Assets/Temp"))
                AssetDatabase.DeleteAsset("Assets/Temp");
        }
    }
}

// Producer:Betsy
