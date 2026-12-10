using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnitySkills.Tests.Fixtures;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class AssetTextureQueriesTests
    {
        private const string TextureName = "Visible texture";
        private const int Width = 12;
        private const int Height = 7;
        private string _folder;
        private string _path;
        private SurfaceProfileKind _profile;

        [SetUp]
        public void SetUp()
        {
            _profile = SkillsSurfaceProfile.Current;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            _folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "__UnitySkillsVisibleTexture__"));
            _path = _folder + "/Holder.asset";
            var holder = ScriptableObject.CreateInstance<BoolProbeAsset>();
            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, true) { name = TextureName };
            texture.Apply();
            AssetDatabase.CreateAsset(holder, _path);
            AssetDatabase.AddObjectToAsset(texture, holder);
            AssetDatabase.SetLabels(holder, new[] { "UnitySkillsTextureProbe" });
            AssetDatabase.SaveAssetIfDirty(holder);
            AssetDatabase.ImportAsset(_path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        }

        [TearDown]
        public void TearDown()
        {
            SkillsSurfaceProfile.Current = _profile;
            if (!string.IsNullOrEmpty(_folder))
                AssetDatabase.DeleteAsset(_folder);
        }

        [Test]
        public void GetInfo_Texture2DSelectorPreservesLegacyVisibleSubAssetDetails()
        {
            var legacy = AssetDatabase.LoadAssetAtPath<Texture2D>(_path);
            Assert.That(legacy, Is.Not.Null);
            Assert.That(AssetDatabase.IsSubAsset(legacy), Is.True);
            Assert.That(AssetDatabase.LoadMainAssetAtPath(_path), Is.TypeOf<BoolProbeAsset>());

            var result = ReadAction("get_info", new { assetPath = _path, assetType = "Texture2D" });

            Assert.That(result.Value<string>("path"), Is.EqualTo(_path));
            Assert.That(result.Value<string>("type"), Is.EqualTo("Texture2D"));
            Assert.That(result.Value<string>("name"), Is.EqualTo(legacy.name));
            Assert.That(result.Value<int>("width"), Is.EqualTo(legacy.width));
            Assert.That(result.Value<int>("height"), Is.EqualTo(legacy.height));
            Assert.That(result.Value<string>("format"), Is.EqualTo(legacy.format.ToString()));
            Assert.That(result.Value<int>("mipmapCount"), Is.EqualTo(legacy.mipmapCount));
            Assert.That(result.Value<string>("guid"), Is.EqualTo(AssetDatabase.AssetPathToGUID(_path)));
            Assert.That(result["labels"].Values<string>(), Does.Contain("UnitySkillsTextureProbe"));
        }

        [TestCase("Texture2D", "")]
        [TestCase(null, "t:Texture2D")]
        public void Find_Texture2DFilterReturnsVisibleSubAssetNameAndDimensions(string assetType, string searchFilter)
        {
            var legacyGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { _folder });
            Assert.That(legacyGuids, Is.EquivalentTo(new[] { AssetDatabase.AssetPathToGUID(_path) }));

            var result = ReadAction("find", new { assetType, searchFilter, folder = _folder });

            Assert.That(result.Value<int>("totalFound"), Is.EqualTo(1));
            var asset = result["assets"][0];
            Assert.That(asset.Value<string>("path"), Is.EqualTo(_path));
            Assert.That(asset.Value<string>("name"), Is.EqualTo(TextureName));
            Assert.That(asset.Value<string>("type"), Is.EqualTo("Texture2D"));
            Assert.That(asset.Value<int>("width"), Is.EqualTo(Width));
            Assert.That(asset.Value<int>("height"), Is.EqualTo(Height));
        }

        [Test]
        public void Queries_WithoutTextureFilterStillDescribeTheMainAsset()
        {
            var holder = AssetDatabase.LoadMainAssetAtPath(_path);
            var info = ReadAction("get_info", new { assetPath = _path });
            Assert.That(info.Value<string>("name"), Is.EqualTo(holder.name));
            Assert.That(info.Value<string>("type"), Is.EqualTo(nameof(BoolProbeAsset)));
            Assert.That(info["width"], Is.Null);

            var search = ReadAction("find", new { folder = _folder });
            Assert.That(search["assets"][0].Value<string>("name"), Is.EqualTo(holder.name));
            Assert.That(search["assets"][0].Value<string>("type"), Is.EqualTo(nameof(BoolProbeAsset)));
            Assert.That(search["assets"][0]["width"], Is.Null);
        }

        private static JToken ReadAction(string action, object args)
        {
            var response = JObject.Parse(SkillActionTestCall.Execute("asset:" + action, JsonConvert.SerializeObject(args)));
            Assert.That(response.Value<string>("status"), Is.EqualTo("success"), response.ToString());
            return response["result"];
        }
    }
}

// Producer:Betsy
