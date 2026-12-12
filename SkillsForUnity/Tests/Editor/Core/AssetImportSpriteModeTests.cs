using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace UnitySkills.Tests.Core
{
    [TestFixture]
    public class AssetImportSpriteModeTests
    {
        private const string ProbeFolder = "Assets/__UnitySkillsSpriteModeProbe__";
        private SkillsOperatingMode _savedMode;
        private SurfaceProfileKind _savedProfile;

        [SetUp]
        public void SetUp()
        {
            _savedMode = SkillsModeManager.CurrentMode;
            _savedProfile = SkillsSurfaceProfile.Current;
            SkillsModeManager.CurrentMode = SkillsOperatingMode.Bypass;
            SkillsSurfaceProfile.Current = SurfaceProfileKind.Full;
            if (!AssetDatabase.IsValidFolder(ProbeFolder))
                AssetDatabase.CreateFolder("Assets", "__UnitySkillsSpriteModeProbe__");
        }

        [TearDown]
        public void TearDown()
        {
            SkillsSurfaceProfile.Current = _savedProfile;
            SkillsModeManager.CurrentMode = _savedMode;
            if (AssetDatabase.IsValidFolder(ProbeFolder))
                AssetDatabase.DeleteAsset(ProbeFolder);
        }

        [TestCase(SpriteImportMode.None)]
        [TestCase(SpriteImportMode.Multiple)]
        public void SetSettings_TextureTypeSpriteWithoutSpriteMode_DefaultsUnslicedTextureToSingle(SpriteImportMode initialMode)
        {
            var path = CreatePngAsset("unsliced_" + initialMode);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Default;
            importer.spriteImportMode = initialMode;
            importer.SaveAndReimport();

            var response = Execute("asset_import:set_settings", new { assetPath = path, textureType = "Sprite" });
            Assert.That(response.Value<string>("status"), Is.EqualTo("success"), response.ToString());
            Assert.That(response["result"].Value<string>("spriteMode"), Is.EqualTo("Single"));

            var reloaded = (TextureImporter)AssetImporter.GetAtPath(path);
            Assert.That(reloaded.textureType, Is.EqualTo(TextureImporterType.Sprite));
            Assert.That(reloaded.spriteImportMode, Is.EqualTo(SpriteImportMode.Single));
            Assert.That(AssetDatabase.LoadAssetAtPath<Sprite>(path), Is.Not.Null,
                "Setting textureType=Sprite on an unsliced texture must produce a Sprite sub-asset.");

            var settings = Execute("asset_import:get_settings", new { assetPath = path });
            Assert.That(settings["result"].Value<string>("spriteMode"), Is.EqualTo("Single"));
        }

        [Test]
        public void SetSettings_TextureTypeSprite_PreservesExistingMultipleSlices()
        {
            var path = CreatePngAsset("sliced");
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Multiple;
#pragma warning disable CS0618
            importer.spritesheet = new[]
            {
                new SpriteMetaData { name = "Slice_0", rect = new Rect(0, 0, 8, 8) },
                new SpriteMetaData { name = "Slice_1", rect = new Rect(8, 0, 8, 8) }
            };
#pragma warning restore CS0618
            importer.SaveAndReimport();

            var response = Execute("asset_import:set_settings", new { assetPath = path, textureType = "Sprite", pixelsPerUnit = 32f });
            Assert.That(response.Value<string>("status"), Is.EqualTo("success"), response.ToString());
            Assert.That(response["result"].Value<string>("spriteMode"), Is.EqualTo("Multiple"));

            var reloaded = (TextureImporter)AssetImporter.GetAtPath(path);
            Assert.That(reloaded.spriteImportMode, Is.EqualTo(SpriteImportMode.Multiple));
#pragma warning disable CS0618
            Assert.That(reloaded.spritesheet.Length, Is.EqualTo(2));
#pragma warning restore CS0618
        }

        [Test]
        public void SetSettings_ExplicitSpriteMode_IsCaseInsensitiveAndValidatesInvalidValues()
        {
            var path = CreatePngAsset("explicit_mode");

            var polygon = Execute("asset_import:set_settings", new { assetPath = path, textureType = "Sprite", spriteMode = "polygon" });
            Assert.That(polygon.Value<string>("status"), Is.EqualTo("success"), polygon.ToString());
            Assert.That(((TextureImporter)AssetImporter.GetAtPath(path)).spriteImportMode, Is.EqualTo(SpriteImportMode.Polygon));

            var invalid = Execute("asset_import:set_settings", new { assetPath = path, textureType = "Sprite", spriteMode = "BogusMode" });
            Assert.That(invalid.Value<string>("status"), Is.EqualTo("error"), invalid.ToString());
            Assert.That(invalid.Value<string>("errorCode"), Is.EqualTo("SEMANTIC_INVALID"));
            Assert.That(((TextureImporter)AssetImporter.GetAtPath(path)).spriteImportMode, Is.EqualTo(SpriteImportMode.Polygon));

            var noneForSprite = Execute("asset_import:set_settings", new { assetPath = path, textureType = "Sprite", spriteMode = "None" });
            Assert.That(noneForSprite.Value<string>("status"), Is.EqualTo("error"), noneForSprite.ToString());
            Assert.That(noneForSprite.Value<string>("errorCode"), Is.EqualTo("SEMANTIC_INVALID"));
        }

        private static string CreatePngAsset(string baseName)
        {
            var assetPath = $"{ProbeFolder}/{baseName}_{Guid.NewGuid():N}.png";
            var fullPath = Path.Combine(Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath, assetPath);
            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            var pixels = new Color32[16 * 16];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(255, 255, 255, 255);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(fullPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            return assetPath;
        }

        private static JObject Execute(string key, object args) =>
            JObject.Parse(SkillActionTestCall.Execute(key, JsonConvert.SerializeObject(args)));
    }
}

// Producer:Betsy
