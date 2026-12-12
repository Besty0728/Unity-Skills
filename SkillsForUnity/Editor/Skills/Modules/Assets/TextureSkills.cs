using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnitySkills
{
    /// <summary>
    /// Internal Texture and Sprite importer helpers invoked by the consolidated <c>asset_import</c> skill.
    /// </summary>
    internal static class TextureSkills
    {
        /// <summary>
        /// The platform ID strings <c>TextureImporter.Get/SetPlatformTextureSettings</c> actually recognizes.
        /// They are not <c>BuildTarget</c>/<c>BuildTargetGroup</c> enum names — the importer keeps its own
        /// historical word list, most notably "iPhone" (not "iOS") and "Windows Store Apps" (not "WSA").
        /// "DefaultTexturePlatform" is Unity's own sentinel value for the shared/default group.
        /// </summary>
        internal static readonly string[] ValidTexturePlatforms =
        {
            "DefaultTexturePlatform", "Standalone", "iPhone", "Android", "WebGL", "Windows Store Apps",
            "PS4", "PS5", "XboxOne", "GameCoreXboxOne", "GameCoreXboxSeries", "Switch", "tvOS",
            "VisionOS", "EmbeddedLinux", "QNX", "Lumin", "WiiU", "Nintendo 3DS", "PSP2",
        };

        internal static object InvalidPlatformError(string platform) =>
            SkillParamUtil.InvalidValueError(platform, "platform", ValidTexturePlatforms);

        internal static object GetSettings(TextureImporter importer, string assetPath)
        {
            var platformSettings = importer.GetDefaultPlatformTextureSettings();

            return new
            {
                success = true,
                importerType = "Texture",
                assetPath,
                path = assetPath,
                textureType = importer.textureType.ToString(),
                textureShape = importer.textureShape.ToString(),
                sRGB = importer.sRGBTexture,
                alphaSource = importer.alphaSource.ToString(),
                alphaIsTransparency = importer.alphaIsTransparency,
                readable = importer.isReadable,
                mipmapEnabled = importer.mipmapEnabled,
                mipmaps = importer.mipmapEnabled,
                filterMode = importer.filterMode.ToString(),
                wrapMode = importer.wrapMode.ToString(),
                maxTextureSize = platformSettings.maxTextureSize,
                maxSize = platformSettings.maxTextureSize,
                compression = platformSettings.textureCompression.ToString(),
                spriteMode = importer.spriteImportMode.ToString(),
                spritePixelsPerUnit = importer.spritePixelsPerUnit,
                pixelsPerUnit = importer.spritePixelsPerUnit,
                npotScale = importer.npotScale.ToString()
            };
        }

        internal static object SetSettings(
            TextureImporter importer,
            string assetPath,
            string textureType = null,
            int? maxSize = null,
            string filterMode = null,
            string compression = null,
            bool? mipmapEnabled = null,
            bool? sRGB = null,
            bool? readable = null,
            bool? alphaIsTransparency = null,
            float? pixelsPerUnit = null,
            string wrapMode = null,
            string npotScale = null,
            string spriteMode = null,
            string targetForError = null)
        {
            // Every enum is parsed before the first assignment and before snapshotting.
            if (!SkillParamUtil.TryParseOptionalEnum<TextureImporterType>(
                    textureType, "textureType", SkillParamUtil.TextureTypeAliases,
                    out var tt, out var ttError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<TextureImporterType>(textureType, "textureType", SkillParamUtil.TextureTypeAliases, targetForError)
                    : ttError;
            if (!SkillParamUtil.TryParseOptionalEnum<SpriteImportMode>(
                    spriteMode, "spriteMode", out var sm, out var smError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<SpriteImportMode>(spriteMode, "spriteMode", targetForError)
                    : smError;
            if (tt.HasValue && tt.Value == TextureImporterType.Sprite && sm.HasValue && sm.Value == SpriteImportMode.None)
            {
                var validSpriteModes = new[] { "Single", "Multiple", "Polygon" };
                return targetForError != null
                    ? SkillParamUtil.InvalidValueError(spriteMode, "spriteMode", validSpriteModes, targetForError)
                    : SkillParamUtil.InvalidValueError(spriteMode, "spriteMode", validSpriteModes);
            }
            if (!SkillParamUtil.TryParseOptionalEnum<FilterMode>(
                    filterMode, "filterMode", out var fm, out var fmError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<FilterMode>(filterMode, "filterMode", targetForError)
                    : fmError;
            if (!SkillParamUtil.TryParseOptionalEnum<TextureWrapMode>(
                    wrapMode, "wrapMode", out var wm, out var wmError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<TextureWrapMode>(wrapMode, "wrapMode", targetForError)
                    : wmError;
            if (!SkillParamUtil.TryParseOptionalEnum<TextureImporterNPOTScale>(
                    npotScale, "npotScale", out var ns, out var nsError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<TextureImporterNPOTScale>(npotScale, "npotScale", targetForError)
                    : nsError;
            if (!SkillParamUtil.TryParseOptionalEnum<TextureImporterCompression>(
                    compression, "compression", SkillParamUtil.TextureCompressionAliases,
                    out var tc, out var tcError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<TextureImporterCompression>(compression, "compression", SkillParamUtil.TextureCompressionAliases, targetForError)
                    : tcError;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            var changes = new List<string>();

            if (tt.HasValue)
            {
                importer.textureType = tt.Value;
                changes.Add($"textureType={tt.Value}");
            }
            if (sm.HasValue)
            {
                if (!tt.HasValue && sm.Value != SpriteImportMode.None && importer.textureType != TextureImporterType.Sprite)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    changes.Add("textureType=Sprite");
                }
                importer.spriteImportMode = sm.Value;
                changes.Add($"spriteMode={sm.Value}");
            }
            else if (tt.HasValue && tt.Value == TextureImporterType.Sprite &&
                     (importer.spriteImportMode == SpriteImportMode.None ||
                      (importer.spriteImportMode == SpriteImportMode.Multiple && !HasSpriteSlices(importer))))
            {
                // Newly imported 3D/URP textures often start as Multiple with 0 slices or None;
                // default to Single so Sprite sub-assets are created without clobbering sliced sheets.
                importer.spriteImportMode = SpriteImportMode.Single;
                changes.Add("spriteMode=Single");
            }
            if (fm.HasValue)
            {
                importer.filterMode = fm.Value;
                changes.Add($"filterMode={fm.Value}");
            }
            if (wm.HasValue)
            {
                importer.wrapMode = wm.Value;
                changes.Add($"wrapMode={wm.Value}");
            }
            if (ns.HasValue)
            {
                importer.npotScale = ns.Value;
                changes.Add($"npotScale={ns.Value}");
            }
            if (mipmapEnabled.HasValue)
            {
                importer.mipmapEnabled = mipmapEnabled.Value;
                changes.Add($"mipmapEnabled={mipmapEnabled.Value}");
            }
            if (sRGB.HasValue)
            {
                importer.sRGBTexture = sRGB.Value;
                changes.Add($"sRGB={sRGB.Value}");
            }
            if (readable.HasValue)
            {
                importer.isReadable = readable.Value;
                changes.Add($"readable={readable.Value}");
            }
            if (alphaIsTransparency.HasValue)
            {
                importer.alphaIsTransparency = alphaIsTransparency.Value;
                changes.Add($"alphaIsTransparency={alphaIsTransparency.Value}");
            }
            if (pixelsPerUnit.HasValue)
            {
                importer.spritePixelsPerUnit = pixelsPerUnit.Value;
                changes.Add($"pixelsPerUnit={SkillParamUtil.FormatFloatR(pixelsPerUnit.Value)}");
            }

            if (maxSize.HasValue || tc.HasValue)
            {
                var platformSettings = importer.GetDefaultPlatformTextureSettings();
                if (maxSize.HasValue)
                {
                    platformSettings.maxTextureSize = maxSize.Value;
                    changes.Add($"maxSize={maxSize.Value}");
                }
                if (tc.HasValue)
                {
                    platformSettings.textureCompression = tc.Value;
                    changes.Add($"compression={tc.Value}");
                }
                importer.SetPlatformTextureSettings(platformSettings);
            }

            if (changes.Count > 0)
                importer.SaveAndReimport();

            return new
            {
                success = true,
                importerType = "Texture",
                assetPath,
                path = assetPath,
                textureType = importer.textureType.ToString(),
                spriteMode = importer.spriteImportMode.ToString(),
                maxSize = importer.maxTextureSize,
                compression = importer.textureCompression.ToString(),
                readable = importer.isReadable,
                mipmaps = importer.mipmapEnabled,
                changesApplied = changes.Count,
                changes
            };
        }

        internal static object PlatformSettings(
            string assetPath,
            string platform,
            int? maxSize = null,
            string format = null,
            int? compressionQuality = null,
            bool? overridden = null)
        {
            if (Validate.Required(assetPath, "assetPath") is object err) return err;
            if (Validate.Required(platform, "platform") is object err2) return err2;
            if (Array.IndexOf(ValidTexturePlatforms, platform) < 0) return InvalidPlatformError(platform);

            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
                return new { error = $"Not a texture or asset not found: {assetPath}" };

            bool isWrite = maxSize.HasValue || !string.IsNullOrEmpty(format) || compressionQuality.HasValue || overridden.HasValue;
            if (!isWrite)
            {
                var cur = importer.GetPlatformTextureSettings(platform);
                return new
                {
                    success = true,
                    assetPath,
                    path = assetPath,
                    platform,
                    overridden = cur.overridden,
                    maxTextureSize = cur.maxTextureSize,
                    maxSize = cur.maxTextureSize,
                    format = cur.format.ToString(),
                    compressionQuality = cur.compressionQuality
                };
            }

            if (!SkillParamUtil.TryParseOptionalEnum<TextureImporterFormat>(format, "format", out var tf, out var tfError))
                return tfError;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            var ps = importer.GetPlatformTextureSettings(platform);
            ps.overridden = overridden ?? true;
            if (maxSize.HasValue) ps.maxTextureSize = maxSize.Value;
            if (tf.HasValue) ps.format = tf.Value;
            if (compressionQuality.HasValue) ps.compressionQuality = compressionQuality.Value;

            importer.SetPlatformTextureSettings(ps);
            importer.SaveAndReimport();

            return new
            {
                success = true,
                assetPath,
                path = assetPath,
                platform,
                overridden = ps.overridden,
                maxTextureSize = ps.maxTextureSize,
                maxSize = ps.maxTextureSize,
                format = ps.format.ToString(),
                compressionQuality = ps.compressionQuality
            };
        }

        internal static object SpriteSettings(
            string assetPath,
            string spriteMode = null,
            float? pixelsPerUnit = null,
            string packingTag = null,
            string pivotX = null,
            string pivotY = null)
        {
            if (Validate.Required(assetPath, "assetPath") is object err) return err;

            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer == null)
                return new { error = $"Not a texture or asset not found: {assetPath}" };

            if ((pivotX == null) != (pivotY == null))
            {
                return new
                {
                    error = "pivotX and pivotY go together: pass both, or neither to keep the current pivot.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = pivotX == null ? "pivotX" : "pivotY"
                };
            }

            Vector2? pivot = null;
            if (pivotX != null)
            {
                var style = NumberStyles.Float;
                var culture = CultureInfo.InvariantCulture;
                if (!float.TryParse(pivotX, style, culture, out var px))
                    return new { error = $"pivotX '{pivotX}' is not a number.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "pivotX" };
                if (!float.TryParse(pivotY, style, culture, out var py))
                    return new { error = $"pivotY '{pivotY}' is not a number.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "pivotY" };
                pivot = new Vector2(px, py);
            }

            // Must be validated before forcing textureType=Sprite below.
            if (!SkillParamUtil.TryParseOptionalEnum<SpriteImportMode>(spriteMode, "spriteMode", out var parsedSpriteMode, out var spriteModeError))
                return spriteModeError;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            // spriteMode=None means "this texture has no sprite", so textureType=Sprite must not be forced
            // in that case; Single/Multiple/Polygon force textureType=Sprite as callers expect.
            if (parsedSpriteMode.HasValue && parsedSpriteMode.Value != SpriteImportMode.None)
                importer.textureType = TextureImporterType.Sprite;
            else if (!parsedSpriteMode.HasValue && (pivot.HasValue || !string.IsNullOrEmpty(packingTag)))
                importer.textureType = TextureImporterType.Sprite;

            if (parsedSpriteMode.HasValue)
                importer.spriteImportMode = parsedSpriteMode.Value;

            if (pixelsPerUnit.HasValue)
                importer.spritePixelsPerUnit = pixelsPerUnit.Value;

            if (!string.IsNullOrEmpty(packingTag))
            {
#if !UNITY_2023_1_OR_NEWER
#pragma warning disable CS0618
                importer.spritePackingTag = packingTag;
#pragma warning restore CS0618
#endif
            }

            if (pivot.HasValue)
                importer.spritePivot = pivot.Value;

            importer.SaveAndReimport();

            return new
            {
                success = true,
                assetPath,
                path = assetPath,
                spriteMode = importer.spriteImportMode.ToString(),
                pixelsPerUnit = importer.spritePixelsPerUnit,
                textureType = importer.textureType.ToString()
            };
        }

        private static bool HasSpriteSlices(TextureImporter importer)
        {
            if (importer == null) return false;

            var factoriesType = Type.GetType("UnityEditor.U2D.Sprites.SpriteDataProviderFactories, Unity.2D.Sprite.Editor");
            if (factoriesType != null)
            {
                try
                {
                    var factories = Activator.CreateInstance(factoriesType);
                    factoriesType.GetMethod("Init")?.Invoke(factories, null);
                    var getProvider = factoriesType.GetMethod("GetSpriteEditorDataProviderFromObject", new[] { typeof(UnityEngine.Object) });
                    var provider = getProvider?.Invoke(factories, new object[] { importer });
                    if (provider != null)
                    {
                        var providerType = provider.GetType();
                        providerType.GetMethod("InitSpriteEditorDataProvider")?.Invoke(provider, null);
                        var rects = providerType.GetMethod("GetSpriteRects")?.Invoke(provider, null) as Array;
                        if (rects != null)
                            return rects.Length > 0;
                    }
                }
                catch
                {
                    // Fall back to TextureImporter.spritesheet below.
                }
            }

#pragma warning disable CS0618
            var sheet = importer.spritesheet;
#pragma warning restore CS0618
            return sheet != null && sheet.Length > 0;
        }
    }
}

// Producer:Betsy
