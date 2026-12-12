using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace UnitySkills.Tests.OptionalPackages
{
    public sealed class Unity2DLiveTests : OptionalPackageTestBase
    {
        protected override string ProbeSkill => "unity_2d:tilemap_query";
        protected override JObject ProbeArgs => new JObject { ["name"] = "__Tilemap_Probe__" };

        [Test]
        public void PaintRectangleAndBatchThenClear()
        {
            EnsureProbeFolder();
            string path = ProbeFolder + "/Tile.asset";
            var asset = ScriptableObject.CreateInstance(PackageType("UnityEngine.Tilemaps.Tile"));
            AssetDatabase.CreateAsset(asset, path);
            var grid = new GameObject("Grid", typeof(Grid));
            var go = new GameObject("Tile Layer", PackageType("UnityEngine.Tilemaps.Tilemap"));
            go.transform.SetParent(grid.transform);
            Ok(Run("unity_2d:tilemap_paint", new JObject { ["name"] = go.name, ["width"] = 2, ["height"] = 3, ["tilePath"] = path }));
            Ok(Run("unity_2d:tilemap_paint", new JObject
            {
                ["name"] = go.name, ["tilePath"] = path,
                ["items"] = new JArray(new JObject { ["x"] = 3 }, new JObject { ["x"] = 4, ["y"] = 1 })
            }));
            var tiles = Ok(Run("unity_2d:tilemap_query", new JObject { ["name"] = go.name }))["tiles"] as JArray;
            Assert.That(tiles?.Count, Is.EqualTo(8));
            Assert.That(tiles.All(row => (string)row["tilePath"] == path), Is.True);
            Ok(Run("unity_2d:tilemap_clear", new JObject { ["name"] = go.name }));
            Assert.That((JArray)Ok(Run("unity_2d:tilemap_query", new JObject { ["name"] = go.name }))["tiles"], Is.Empty);
        }

        [Test]
        public void TilemapQueryPaginatesOverOccupiedCellsWithoutGapsOrDuplicates()
        {
            EnsureProbeFolder();
            string path = ProbeFolder + "/Tile.asset";
            var asset = ScriptableObject.CreateInstance(PackageType("UnityEngine.Tilemaps.Tile"));
            AssetDatabase.CreateAsset(asset, path);
            var grid = new GameObject("Grid", typeof(Grid));
            var go = new GameObject("Sparse Tile Layer", PackageType("UnityEngine.Tilemaps.Tilemap"));
            go.transform.SetParent(grid.transform);

            // Paint 9 occupied cells across a sparse 7x3 (21-cell) bounding box.
            Ok(Run("unity_2d:tilemap_paint", new JObject { ["name"] = go.name, ["width"] = 2, ["height"] = 3, ["tilePath"] = path }));
            Ok(Run("unity_2d:tilemap_paint", new JObject
            {
                ["name"] = go.name,
                ["tilePath"] = path,
                ["items"] = new JArray(new JObject { ["x"] = 3 }, new JObject { ["x"] = 4, ["y"] = 1 }, new JObject { ["x"] = 6, ["y"] = 2 })
            }));

            var seen = new System.Collections.Generic.HashSet<string>();
            int offset = 0;
            int pageCount = 0;
            while (true)
            {
                var page = Ok(Run("unity_2d:tilemap_query", new JObject { ["name"] = go.name, ["offset"] = offset, ["limit"] = 3 }));
                Assert.That((int)page["totalOccupied"], Is.EqualTo(9));
                Assert.That((int)page["offset"], Is.EqualTo(offset));
                var pageTiles = (JArray)page["tiles"];
                Assert.That(pageTiles.Count, Is.EqualTo(3));

                foreach (var tile in pageTiles)
                {
                    string key = $"{(int)tile["x"]},{(int)tile["y"]},{(int)tile["z"]}";
                    Assert.That(seen.Add(key), Is.True, $"Duplicate tile returned at {key}");
                }

                pageCount++;
                if (pageCount < 3)
                {
                    Assert.That((bool)page["hasMore"], Is.True);
                    Assert.That((int?)page["nextOffset"], Is.EqualTo(offset + 3));
                    offset = (int)page["nextOffset"];
                }
                else
                {
                    Assert.That((bool)page["hasMore"], Is.False);
                    Assert.That(page["nextOffset"].Type, Is.EqualTo(JTokenType.Null));
                    break;
                }
            }

            Assert.That(seen.Count, Is.EqualTo(9));

            var pastEnd = Ok(Run("unity_2d:tilemap_query", new JObject { ["name"] = go.name, ["offset"] = 9, ["limit"] = 3 }));
            Assert.That((JArray)pastEnd["tiles"], Is.Empty);
            Assert.That((bool)pastEnd["hasMore"], Is.False);
            Assert.That(pastEnd["nextOffset"].Type, Is.EqualTo(JTokenType.Null));
        }

        [Test]
        public void RaycastAndCollisionMatrixUseUnityPhysics()
        {
            if (!PackageManagerHelper.IsPackageInstalled("com.unity.modules.physics2d"))
                Assert.Ignore("Physics2D is unavailable.");
            var go = new GameObject("2D Physics Target", PackageType("UnityEngine.BoxCollider2D"));
            var result = Ok(Run("unity_2d:physics2d_query", new JObject { ["originX"] = -2, ["distance"] = 4 }));
            Assert.That(result["hits"].Any(row => (string)row["collider"]["name"] == go.name), Is.True);

            var args = new JObject { ["layer1"] = 10, ["layer2"] = 11 };
            bool initial = (bool)Ok(Run("unity_2d:physics2d_layer_matrix", args))["collisionEnabled"];
            try
            {
                args["enableCollision"] = !initial;
                Assert.That((bool)Ok(Run("unity_2d:physics2d_layer_matrix", args))["collisionEnabled"], Is.EqualTo(!initial));
                args.Remove("enableCollision");
                Assert.That((bool)Ok(Run("unity_2d:physics2d_layer_matrix", args))["collisionEnabled"], Is.EqualTo(!initial));
            }
            finally
            {
                args["enableCollision"] = initial;
                Ok(Run("unity_2d:physics2d_layer_matrix", args));
            }
        }

        [Test]
        public void SpriteAtlasUsesNativePackableReferences()
        {
            EnsureProbeFolder();
            string atlas = ProbeFolder + "/Probe.spriteatlasv2";
            Ok(Run("unity_2d:sprite_atlas", new JObject { ["assetPath"] = atlas, ["mode"] = "create" }));
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder(ProbeFolder, "Sprites"));
            var args = new JObject { ["assetPath"] = atlas, ["mode"] = "add", ["packables"] = new JArray(folder) };
            Assert.That((JArray)Ok(Run("unity_2d:sprite_atlas", args))["packables"], Does.Contain(new JValue(folder)));
            args["mode"] = "remove";
            Assert.That((JArray)Ok(Run("unity_2d:sprite_atlas", args))["packables"], Is.Empty);
        }

        [Test]
        public void Light2DSettingsAreAppliedToTheComponent()
        {
            if (!PackageManagerHelper.IsPackageInstalled("com.unity.render-pipelines.universal"))
                Assert.Ignore("URP is unavailable.");
            var go = new GameObject("Light 2D Target");
            Ok(Run("unity_2d:light2d_configure", new JObject
            {
                ["name"] = go.name, ["lightType"] = "Point", ["intensity"] = 2.5f, ["color"] = "#FFAA11",
                ["sortingLayers"] = new JArray("Default")
            }));
            var component = ComponentNamed(go, "Light2D");
            Assert.That(component, Is.Not.Null);
            Assert.That(Member(component, "lightType").ToString(), Is.EqualTo("Point"));
            Assert.That(Member(component, "intensity"), Is.EqualTo(2.5f));
        }

        [Test]
        public void SortingLayerIsRegisteredAndAssignedToASpriteRenderer()
        {
            var go = new GameObject("Sortable Sprite");
            var renderer = go.AddComponent<SpriteRenderer>();
            string layer = "UnitySkills " + Guid.NewGuid().ToString("N");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                var added = JObject.FromObject(Unity2DSkills.Manage("sorting_layer", mode: "add", layerName: layer));
                Assert.That(added["layers"].Any(item => (string)item["name"] == layer), Is.True, added.ToString());
                GameObjectFinder.InvalidateCache();
                var assigned = JObject.FromObject(Unity2DSkills.Manage("sorting_layer", mode: "set", name: go.name,
                    layerName: layer, sortingOrder: 17));
                Assert.That(assigned["error"], Is.Null, assigned.ToString());
                Assert.That(renderer.sortingLayerName, Is.EqualTo(layer));
                Assert.That(renderer.sortingOrder, Is.EqualTo(17));
            }
            finally
            {
                Undo.RevertAllDownToGroup(group);
                AssetDatabase.SaveAssets();
            }
        }
    }
}

// Producer:Betsy
