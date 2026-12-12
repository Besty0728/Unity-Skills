using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using PkgInfo = UnityEditor.PackageManager.PackageInfo;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Material skill (v3.5.0): create, get_info, find, patch, assign, duplicate, delete.
    /// Supports lookup by name, entityId, instanceId, or path, auto-detects URP/HDRP/Built-in shader
    /// properties (_BaseColor vs _Color, _BaseMap vs _MainTex), and supports batch execution via items.
    /// </summary>
    public static partial class MaterialSkills
    {
        private const string MaterialPathNote = "'Assets/...' or '*.mat' = that material asset; any other value is a hierarchy path, targeting its Renderer's sharedMaterial (the shared asset); writes change every object that shares it.";

        private static readonly string[] CommonShaderKeywords =
        {
            "_EMISSION", "_NORMALMAP", "_METALLICGLOSSMAP", "_SPECGLOSSMAP",
            "_ALPHATEST_ON", "_ALPHABLEND_ON", "_ALPHAPREMULTIPLY_ON",
            "_DETAIL_MULX2", "_PARALLAXMAP", "_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A",
            "_SPECULARHIGHLIGHTS_OFF", "_ENVIRONMENTREFLECTIONS_OFF",
            "_RECEIVE_SHADOWS_OFF", "_SURFACE_TYPE_TRANSPARENT"
        };

        private static readonly string[] MainColorFamily = { "_BaseColor", "_Color", "_MainColor", "_TintColor" };
        private static readonly string[] MainTextureFamily = { "_BaseMap", "_BaseColorMap", "_MainTex" };

        #region Consolidated Skill Entry Point

        [UnitySkill("material", "Manage materials (create, get_info, find, patch, assign, duplicate, delete). Auto-adapts URP/HDRP/Built-in shader properties and supports name/entityId/instanceId/path and batch items.",
            Category = SkillCategory.Material,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "material", "shader", "color", "texture", "emission", "pipeline", "asset" },
            Outputs = new[] { "name", "shader", "path", "materialPath", "properties", "materials", "applied", "deleted", "results" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "high")]
        [SkillAction("create", "Create a material (auto-detects render pipeline shader when shaderName is omitted). Supports items batch.",
            Operation = SkillOperation.Create,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true,
            Params = new[] { "name", "shaderName", "savePath" },
            RequiredParams = new[] { "name" },
            Outputs = new[] { "name", "shader", "path", "entityId", "renderPipeline", "colorProperty", "textureProperty" })]
        [SkillAction("get_info", "Inspect a material's properties (colors, floats, vectors, textures, integers), renderQueue, giFlags, and enabled/common shader keywords.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "entityId", "instanceId", "path", "includeProperties", "includeKeywords" },
            RequiresInput = new[] { "gameObject|path" },
            Outputs = new[] { "materialPath", "shader", "renderQueue", "keywords", "enabledKeywords", "commonKeywordStatus", "giFlags", "properties" })]
        [SkillAction("find", "Find material assets in the project by name/path query, shaderName, or folder.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "query", "shaderName", "folder", "limit" },
            Outputs = new[] { "count", "totalMatched", "truncated", "materials" })]
        [SkillAction("patch", "Modify material properties in one structured call: shader, color/baseColor, emission, floats, ints, vectors, textures, tiling, offset, keywords, renderQueue, giFlags. Auto-adapts URP (_BaseColor/_BaseMap) and Built-in (_Color/_MainTex). Supports atomic items batch.",
            Operation = SkillOperation.Modify,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true,
            Params = new[] { "name", "entityId", "instanceId", "path", "color", "baseColor", "emission", "floats", "ints", "vectors", "textures", "tiling", "offset", "keywords", "renderQueue", "giFlags", "shader" },
            RequiresInput = new[] { "gameObject|path" },
            Outputs = new[] { "target", "materialPath", "shader", "applied" })]
        [SkillAction("assign", "Assign a material asset to a Renderer's first slot (supports name/entityId/instanceId/path and atomic items batch).",
            Operation = SkillOperation.Modify,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true,
            Params = new[] { "name", "entityId", "instanceId", "path", "materialPath" },
            RequiredParams = new[] { "materialPath" },
            RequiresInput = new[] { "gameObject", "materialPath" },
            Outputs = new[] { "gameObject", "material", "materialName", "entityId", "instanceId" })]
        [SkillAction("duplicate", "Duplicate an existing material asset to a new name and optional savePath. Supports items batch.",
            Operation = SkillOperation.Create,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true,
            Params = new[] { "sourcePath", "newName", "savePath" },
            RequiredParams = new[] { "sourcePath", "newName" },
            Outputs = new[] { "name", "path", "sourcePath", "shader" })]
        [SkillAction("delete", "Delete a material asset (.mat) to trash with workflow rollback snapshot (NeverInSemi). Supports items batch.",
            Operation = SkillOperation.Delete,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, SupportsBatchItems = true,
            RiskLevel = "high",
            Params = new[] { "path", "materialPath" },
            Outputs = new[] { "deleted" })]
        public static object ManageMaterial(
            [SkillParam("Action to perform: create, get_info, find, patch, assign, duplicate, delete.")]
            string action,
            [SkillParam("Material name (create) or target GameObject name (get_info, patch, assign).")]
            string name = null,
            [SkillParam("Exact entityId of the target GameObject (preferred when known).")]
            string entityId = null,
            int instanceId = 0,
            [SkillParam(MaterialPathNote)]
            string path = null,
            [SkillParam("Full shader name, e.g. 'Universal Render Pipeline/Lit' or 'Standard'.")]
            string shaderName = null,
            [SkillParam("Assets/... or a folder inside an embedded/local package (Packages/<id>/...); read-only packages are rejected. A folder gets '<name>.mat'; '.mat' is appended if missing. Omit on create for an unsaved in-memory material.")]
            string savePath = null,
            [SkillParam("Project path of a material asset, e.g. Assets/Materials/Red.mat.")]
            string materialPath = null,
            [SkillParam("Source material asset path for duplicate.")]
            string sourcePath = null,
            [SkillParam("New material name for duplicate.")]
            string newName = null,
            [SkillParam("Case-insensitive substring filter on material name or path (find).")]
            string query = null,
            [SkillParam("Optional folder scope under Assets/ (or writable Packages/) for find.")]
            string folder = null,
            [SkillParam("Max materials returned by find (default 50).")]
            int limit = 50,
            [SkillParam("Include shader properties map in get_info (default true).")]
            bool includeProperties = true,
            [SkillParam("Include enabledKeywords and commonKeywordStatus in get_info (default true).")]
            bool includeKeywords = true,
            [SkillParam("Color patch: {r, g, b, a?, intensity?, propertyName?}, [r,g,b,a?], '#RRGGBB[AA]', or {\"_Prop\": color}. 0-1 floats; intensity multiplies r/g/b (not a). Auto-adapts _BaseColor/_Color.")]
            string color = null,
            [SkillParam("Main/base color patch ({r, g, b, a?, intensity?}, [r,g,b,a?], or '#RRGGBB[AA]'). Automatically targets _BaseColor on URP/HDRP shaders and _Color on Built-in shaders.")]
            string baseColor = null,
            [SkillParam("Emission patch: {r?, g?, b?, intensity?, enableEmission?|enabled?}, [r,g,b], '#RRGGBB', or false. Omitted r/g/b default to 1 on single calls and 0 per batch item.")]
            string emission = null,
            [SkillParam("JSON object of float/range shader properties, e.g. {\"_Metallic\": 0.8, \"_Smoothness\": 0.6}.")]
            string floats = null,
            [SkillParam("JSON object of integer shader properties, e.g. {\"_SrcBlend\": 5}.")]
            string ints = null,
            [SkillParam("JSON object of Vector4 shader properties, e.g. {\"_Offset\": [1,0,0,0]} or {\"_Offset\": {\"x\":1,\"y\":0,\"z\":0,\"w\":0}}.")]
            string vectors = null,
            [SkillParam("Texture patch: either a single texture asset path for the main texture, or a JSON object {\"_PropName\": \"Assets/...\"|null}. Auto-adapts _BaseMap/_BaseColorMap/_MainTex.")]
            string textures = null,
            [SkillParam("Texture scale/tiling patch: [x,y], {x, y, propertyName?}, or {\"_PropName\": [x,y]|{x,y}}.")]
            string tiling = null,
            [SkillParam("Texture offset patch: [x,y], {x, y, propertyName?}, or {\"_PropName\": [x,y]|{x,y}}.")]
            string offset = null,
            [SkillParam("Shader keywords patch: {\"_EMISSION\": true, \"_NORMALMAP\": false}, [\"_EMISSION\", \"!_NORMALMAP\"], or [{\"keyword\":\"_EMISSION\",\"enable\":true}].")]
            string keywords = null,
            [SkillParam("Material render queue (-1 for shader default, 2000=Geometry, 2450=AlphaTest, 3000=Transparent).")]
            int? renderQueue = null,
            [SkillParam("Global illumination flags: None, RealtimeEmissive, BakedEmissive, EmissiveIsBlack, AnyEmissive.")]
            string giFlags = null,
            [SkillParam("Target shader name for patch (applied before property updates so new shader properties are available in the same call).")]
            string shader = null,
            [SkillParam("JSON array of per-item objects for batch execution on write actions (create, patch, assign, duplicate, delete).")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return !string.IsNullOrEmpty(items)
                        ? CreateBatch(items)
                        : CreateSingle(name, shaderName, savePath);
                case "get_info":
                    return GetInfo(name, instanceId, path, entityId, includeProperties, includeKeywords);
                case "find":
                    return FindMaterials(query, shaderName, folder, limit);
                case "patch":
                    return !string.IsNullOrEmpty(items)
                        ? PatchBatch(items)
                        : PatchSingle(name, instanceId, path, entityId, new PatchPayload
                        {
                            color = ParseFlexibleToken(color),
                            baseColor = ParseFlexibleToken(baseColor),
                            emission = ParseFlexibleToken(emission),
                            floats = ParseFlexibleToken(floats),
                            ints = ParseFlexibleToken(ints),
                            vectors = ParseFlexibleToken(vectors),
                            textures = ParseFlexibleToken(textures),
                            tiling = ParseFlexibleToken(tiling),
                            offset = ParseFlexibleToken(offset),
                            keywords = ParseFlexibleToken(keywords),
                            renderQueue = renderQueue,
                            giFlags = giFlags,
                            shader = shader
                        }, deferSave: false);
                case "assign":
                    return !string.IsNullOrEmpty(items)
                        ? AssignBatch(items)
                        : AssignSingle(name, instanceId, path, materialPath, entityId);
                case "duplicate":
                    return !string.IsNullOrEmpty(items)
                        ? DuplicateBatch(items)
                        : DuplicateSingle(sourcePath, newName, savePath);
                case "delete":
                    return !string.IsNullOrEmpty(items)
                        ? DeleteBatch(items)
                        : DeleteSingle(path ?? materialPath);
                default:
                    return new
                    {
                        error = $"Unknown material action '{action}'. Valid actions: create, get_info, find, patch, assign, duplicate, delete.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = new[] { "create", "get_info", "find", "patch", "assign", "duplicate", "delete" }
                    };
            }
        }

        #endregion

        #region Shared Internal Helpers (Preserved for Cross-Module Callers & Tests)

        internal static (Material material, GameObject go, object error) FindMaterial(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            if (!UnityObjectIdUtility.IsGivenEntityId(entityId) && !string.IsNullOrEmpty(path) && (path.StartsWith("Assets/") || path.EndsWith(".mat")))
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                    return (null, null, new { error = $"Material asset not found: {path}" });
                return (material, null, null);
            }

            var result = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (result.error != null)
                return (null, null, result.error);

            var go = result.go;
            var renderer = go.GetComponent<Renderer>();
            if (renderer == null)
                return (null, null, new { error = "No Renderer component found" });
            if (renderer.sharedMaterial == null)
                return (null, null, new { error = "No material assigned to renderer" });

            return (renderer.sharedMaterial, go, null);
        }

        private static string ResolveFeedableMaterialPath(Material material)
        {
            var path = AssetDatabase.GetAssetPath(material);
            if (string.IsNullOrEmpty(path))
                return string.Empty;

            return AssetDatabase.LoadAssetAtPath<Material>(path) == material ? path : string.Empty;
        }

        private static string NormalizeSlashes(string path)
        {
            var normalized = path.Replace('\\', '/');
            while (normalized.Contains("//")) normalized = normalized.Replace("//", "/");
            if (normalized.StartsWith("./")) normalized = normalized.Substring(2);
            return normalized.TrimEnd('/');
        }

        private static string NormalizeMaterialSavePath(string savePath, string materialName)
        {
            if (string.IsNullOrEmpty(savePath))
                return null;

            var normalized = NormalizeSlashes(savePath);

            if (Directory.Exists(normalized) || !Path.HasExtension(normalized))
            {
                string fileName = string.IsNullOrEmpty(materialName) ? "NewMaterial" : materialName;
                normalized = Path.Combine(normalized, fileName + ".mat").Replace("\\", "/");
            }
            else if (!normalized.EndsWith(".mat"))
            {
                normalized += ".mat";
            }

            return normalized;
        }

        /// <summary>Which package (if any) owns a resolved Packages/ asset path, and whether it's writable.</summary>
        internal readonly struct PackageWriteCheck
        {
            internal readonly bool Found;
            internal readonly bool Writable;
            internal readonly string PackageName;
            internal readonly string PackageSource;

            internal PackageWriteCheck(bool found, bool writable, string packageName, string packageSource)
            {
                Found = found;
                Writable = writable;
                PackageName = packageName;
                PackageSource = packageSource;
            }
        }

        internal static PackageWriteCheck CheckPackageWritability(string assetPath)
        {
            var info = PkgInfo.FindForAssetPath(assetPath);
            if (info == null)
                return new PackageWriteCheck(found: false, writable: false, packageName: null, packageSource: null);

            bool writable = info.source == PackageSource.Embedded || info.source == PackageSource.Local;
            return new PackageWriteCheck(found: true, writable, info.name, info.source.ToString());
        }

        /// <summary>
        /// Structured error for a savePath inside a read-only or nonexistent package.
        /// Reused by PhysicsSkills for physics material creation.
        /// </summary>
        internal static object BuildPackagePathError(string savePath, string reason, string packageName, string packageSource,
            string subject = "Materials", string fallbackFolder = "Assets/Materials", string fixReason = "Save the material under Assets/ instead.")
        {
            return new
            {
                error = $"Invalid value '{savePath}' for parameter 'savePath': {reason}. {subject} can be saved under Assets/ or inside an embedded/local package.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                parameter = "savePath",
                packageName,
                packageSource,
                suggestedFixes = new object[]
                {
                    new { action = "fix_param", args = new { savePath = fallbackFolder }, reason = fixReason }
                },
            };
        }

        internal static bool TryResolveMaterialSavePath(string savePath, string materialName, out string resolved, out object error) =>
            TryResolveMaterialSavePath(savePath, materialName, CheckPackageWritability, out resolved, out error);

        internal static bool TryResolveMaterialSavePath(string savePath, string materialName,
            Func<string, PackageWriteCheck> packageWritabilityCheck, out string resolved, out object error)
        {
            error = null;
            resolved = null;

            if (string.IsNullOrEmpty(savePath))
                return true;

            if (string.Equals(NormalizeSlashes(savePath), "Packages", StringComparison.Ordinal))
            {
                error = BuildPackagePathError(savePath, "the Packages root is not a folder", null, null);
                return false;
            }

            var candidate = NormalizeMaterialSavePath(savePath, materialName);
            if (candidate.StartsWith("Packages/", StringComparison.Ordinal))
            {
                var check = packageWritabilityCheck(candidate);
                if (!check.Writable)
                {
                    var reason = check.Found
                        ? $"package '{check.PackageName}' is a {check.PackageSource} package (read-only)"
                        : $"no installed package owns '{candidate}'";
                    error = BuildPackagePathError(savePath, reason, check.PackageName, check.PackageSource);
                    return false;
                }
            }

            resolved = candidate;
            return true;
        }

        private static JObject WithTarget(object error, string target)
        {
            var json = error as JObject ?? JObject.FromObject(error);
            json["target"] = target;
            return json;
        }

        private static string[] ShaderColourProperties(Shader shader)
        {
            var colors = new List<string>();
            var vectors = new List<string>();
            int count = shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                var type = shader.GetPropertyType(i);
                if (type == UnityEngine.Rendering.ShaderPropertyType.Color) colors.Add(shader.GetPropertyName(i));
                else if (type == UnityEngine.Rendering.ShaderPropertyType.Vector) vectors.Add(shader.GetPropertyName(i));
            }
            colors.AddRange(vectors);
            return colors.ToArray();
        }

        private static object ColourPropertyError(Material material, string requested, string[] colourProps, string reason)
        {
            var closest = SkillsCommon.ClosestMatch(requested, colourProps);
            var fixes = new List<object>();
            if (closest != null)
                fixes.Add(new { action = "fix_param", reason = $"Use color.propertyName '{closest}' for the closest colour property on this shader." });
            fixes.Add(new { action = "fix_param", skill = "material", args = new { action = "get_info" }, reason = "List the shader's properties and their types." });
            fixes.Add(new { action = "fix_param", reason = "Omit color.propertyName to auto-detect the main colour; propertyUsed reports it." });

            return new
            {
                error = $"Invalid value '{requested}' for parameter 'color.propertyName': {reason}. Valid values: {string.Join(", ", colourProps)}.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                parameter = "color.propertyName",
                validValues = colourProps,
                shaderName = material.shader.name,
                suggestedFixes = fixes.ToArray(),
            };
        }

        /// <summary>
        /// Resolves a shader colour property with automatic URP (_BaseColor) vs Built-in (_Color) adaptation.
        /// Rejects explicit missing or non-colour property names with structured validValues.
        /// </summary>
        internal static bool TryResolveColorProperty(Material material, string requested, out string used, out string warning, out object error)
        {
            used = null;
            warning = null;
            error = null;

            bool IsColourProperty(string n) => material.HasColor(n) || material.HasVector(n);

            if (string.IsNullOrEmpty(requested))
            {
                // Prefer _BaseColor on URP/HDRP shaders even when they also expose a legacy _Color property,
                // and naturally resolve to _Color on Built-in Standard/Unlit shaders.
                var autoChain = new[] { "_BaseColor", ProjectSkills.GetColorPropertyName(), "_Color", "_TintColor", "_EmissionColor" };
                foreach (var candidate in autoChain)
                {
                    if (!string.IsNullOrEmpty(candidate) && IsColourProperty(candidate))
                    {
                        used = candidate;
                        return true;
                    }
                }
                error = new
                {
                    error = $"Material does not have a color property. Tried: {string.Join(", ", autoChain.Distinct())}",
                    shaderName = material.shader.name,
                    suggestion = "Use material (action='get_info') to see available properties"
                };
                return false;
            }

            var colourProps = ShaderColourProperties(material.shader);

            if (material.HasProperty(requested))
            {
                if (IsColourProperty(requested)) { used = requested; return true; }
                var typeName = material.shader.GetPropertyType(material.shader.FindPropertyIndex(requested)).ToString();
                error = ColourPropertyError(material, requested, colourProps, $"'{requested}' is a {typeName} property, not a colour");
                return false;
            }

            var caseInsensitiveMatches = colourProps.Where(p => string.Equals(p, requested, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (caseInsensitiveMatches.Length == 1)
            {
                used = caseInsensitiveMatches[0];
                warning = $"'{requested}' matched shader property '{used}' case-insensitively.";
                return true;
            }

            if (MainColorFamily.Any(n => string.Equals(n, requested, StringComparison.OrdinalIgnoreCase)))
            {
                var fallback = MainColorFamily.FirstOrDefault(IsColourProperty);
                if (fallback != null)
                {
                    used = fallback;
                    warning = $"'{requested}' is not on shader '{material.shader.name}'; wrote its main-colour equivalent '{fallback}'.";
                    return true;
                }
            }

            error = ColourPropertyError(material, requested, colourProps, $"shader '{material.shader.name}' has no colour property named '{requested}'");
            return false;
        }

        private static bool TryResolveTextureProperty(Material material, string requested, out string used, out string warning, out object error)
        {
            used = null;
            warning = null;
            error = null;

            if (string.IsNullOrEmpty(requested))
            {
                var autoChain = new[] { "_BaseMap", "_BaseColorMap", ProjectSkills.GetMainTexturePropertyName(), "_MainTex" };
                foreach (var candidate in autoChain)
                {
                    if (!string.IsNullOrEmpty(candidate) && material.HasProperty(candidate))
                    {
                        used = candidate;
                        return true;
                    }
                }
                error = new
                {
                    error = $"Material does not have a main texture property. Tried: {string.Join(", ", autoChain.Distinct())}",
                    shaderName = material.shader.name,
                    suggestion = "Use material (action='get_info') to see available properties"
                };
                return false;
            }

            if (material.HasProperty(requested))
            {
                used = requested;
                return true;
            }

            if (MainTextureFamily.Any(n => string.Equals(n, requested, StringComparison.OrdinalIgnoreCase)))
            {
                var fallback = MainTextureFamily.FirstOrDefault(material.HasProperty);
                if (fallback != null)
                {
                    used = fallback;
                    warning = $"'{requested}' is not on shader '{material.shader.name}'; used main-texture equivalent '{fallback}'.";
                    return true;
                }
            }

            error = new
            {
                error = $"Property not found: {requested}",
                shaderName = material.shader.name,
                suggestion = "Use material (action='get_info') to see available properties"
            };
            return false;
        }

        private static void WriteColorProperty(Material material, string property, Color color, bool enableEmissionIfLanded)
        {
            material.SetColor(property, color);
            if (property == "_EmissionColor" && enableEmissionIfLanded)
            {
                material.EnableKeyword("_EMISSION");
                material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
        }

        private static object ColorObject(Color c) => new { r = c.r, g = c.g, b = c.b, a = c.a };

        private static string QueueCategoryName(int queue) => queue switch
        {
            -1 => "ShaderDefault",
            < 2000 => "Background",
            < 2450 => "Geometry",
            < 2500 => "AlphaTest",
            < 3000 => "GeometryLast",
            < 4000 => "Transparent",
            _ => "Overlay"
        };

        private static JToken ParseFlexibleToken(string raw)
        {
            if (raw == null) return null;
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) return new JValue(string.Empty);

            char first = trimmed[0];
            if (first == '{' || first == '[' || first == '"' ||
                string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
            {
                try { return JToken.Parse(trimmed); }
                catch (JsonException) { return new JValue(raw); }
            }

            return new JValue(raw);
        }

        #endregion

    }
}

// Producer:Betsy
