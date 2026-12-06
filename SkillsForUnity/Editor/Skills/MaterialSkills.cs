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
    public static class MaterialSkills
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

        #region Action: create

        private static object CreateSingle(string name, string shaderName, string savePath)
        {
            if (Validate.Required(name, "name") is object nameErr) return nameErr;
            if (!string.IsNullOrEmpty(savePath) && Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;

            string resolvedSavePath = null;
            if (!string.IsNullOrEmpty(savePath))
            {
                if (!TryResolveMaterialSavePath(savePath, name, out resolvedSavePath, out var saveErr))
                    return saveErr;
            }

            var requestedShaderName = string.IsNullOrEmpty(shaderName) ? ProjectSkills.GetDefaultShaderName() : shaderName;
            shaderName = requestedShaderName;

            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                var pipeline = ProjectSkills.DetectRenderPipeline();
                var fallbackShaders = pipeline switch
                {
                    ProjectSkills.RenderPipelineType.URP => new[] { "Universal Render Pipeline/Lit", "Universal Render Pipeline/Simple Lit", "Standard" },
                    ProjectSkills.RenderPipelineType.HDRP => new[] { "HDRP/Lit", "Standard" },
                    _ => new[] { "Standard", "Mobile/Diffuse", "Unlit/Color" }
                };

                foreach (var fallback in fallbackShaders)
                {
                    shader = Shader.Find(fallback);
                    if (shader != null)
                    {
                        shaderName = fallback;
                        break;
                    }
                }

                if (shader == null)
                {
                    var pipelineInfo = ProjectSkills.DetectRenderPipeline();
                    return new
                    {
                        error = $"Shader not found: {requestedShaderName}. Detected pipeline: {pipelineInfo}.",
                        detectedPipeline = pipelineInfo.ToString(),
                        recommendedShader = ProjectSkills.GetDefaultShaderName()
                    };
                }
            }

            bool shaderFellBack = shaderName != requestedShaderName;
            var material = new Material(shader) { name = name };

            if (resolvedSavePath != null)
            {
                RenderPipelineSkillsCommon.EnsureAssetFolderExists(resolvedSavePath);

                AssetDatabase.CreateAsset(material, resolvedSavePath);
                WorkflowManager.SnapshotObject(material, SnapshotType.Created);
                AssetDatabase.SaveAssets();
            }
            else
            {
                var pipelineType2 = ProjectSkills.DetectRenderPipeline();
                var inMemoryResult = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["name"] = name,
                    ["shader"] = shaderName,
                    ["path"] = (string)null,
                    ["entityId"] = UnityObjectIdUtility.GetEntityId(material),
                    ["instanceId"] = UnityObjectIdUtility.GetObjectId(material),
                    ["renderPipeline"] = pipelineType2.ToString(),
                    ["colorProperty"] = ProjectSkills.GetColorPropertyName(),
                    ["textureProperty"] = ProjectSkills.GetMainTexturePropertyName(),
                    ["warning"] = "Material created in memory only (no savePath). It will be lost on editor restart. Call material with action='create' and savePath to create it as an asset instead."
                };
                if (shaderFellBack)
                {
                    inMemoryResult["shaderRequested"] = requestedShaderName;
                    inMemoryResult["warnings"] = new[] { $"Shader '{requestedShaderName}' not found; used '{shaderName}' ({pipelineType2} fallback)." };
                }
                return inMemoryResult;
            }

            var pipelineType = ProjectSkills.DetectRenderPipeline();
            var onDiskResult = new Dictionary<string, object>
            {
                ["success"] = true,
                ["name"] = name,
                ["shader"] = shaderName,
                ["path"] = resolvedSavePath,
                ["entityId"] = UnityObjectIdUtility.GetEntityId(material),
                ["renderPipeline"] = pipelineType.ToString(),
                ["colorProperty"] = ProjectSkills.GetColorPropertyName(),
                ["textureProperty"] = ProjectSkills.GetMainTexturePropertyName()
            };
            if (shaderFellBack)
            {
                onDiskResult["shaderRequested"] = requestedShaderName;
                onDiskResult["warnings"] = new[] { $"Shader '{requestedShaderName}' not found; used '{shaderName}' ({pipelineType} fallback)." };
            }
            return onDiskResult;
        }

        private static object CreateBatch(string items)
        {
            return BatchExecutor.Execute<BatchMaterialCreateItem>(items, item =>
            {
                var result = CreateSingle(item.name, item.shaderName, item.savePath);
                if (SkillResultHelper.TryGetError(result, out string errorText))
                    return WithTarget(result, item.name);
                return result;
            }, item => item.name);
        }

        private class BatchMaterialCreateItem
        {
            public string name { get; set; }
            public string shaderName { get; set; }
            public string savePath { get; set; }
        }

        #endregion

        #region Action: get_info & find

        private static object GetInfo(string name, int instanceId, string path, string entityId, bool includeProperties, bool includeKeywords)
        {
            var (material, go, error) = FindMaterial(name, instanceId, path, entityId);
            if (error != null) return error;

            var shader = material.shader;
            var colors = new List<object>();
            var floats = new List<object>();
            var vectors = new List<object>();
            var textures = new List<object>();
            var integers = new List<object>();

            if (includeProperties && shader != null)
            {
                int propertyCount = shader.GetPropertyCount();
                for (int i = 0; i < propertyCount; i++)
                {
                    var propName = shader.GetPropertyName(i);
                    var propType = shader.GetPropertyType(i);
                    var propDesc = shader.GetPropertyDescription(i);

                    switch (propType)
                    {
                        case UnityEngine.Rendering.ShaderPropertyType.Color:
                            var color = material.GetColor(propName);
                            colors.Add(new { name = propName, description = propDesc, value = new { r = color.r, g = color.g, b = color.b, a = color.a } });
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Float:
                            floats.Add(new { name = propName, description = propDesc, value = material.GetFloat(propName), min = 0f, max = 0f });
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Range:
                            var range = shader.GetPropertyRangeLimits(i);
                            floats.Add(new { name = propName, description = propDesc, value = material.GetFloat(propName), min = range.x, max = range.y });
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Vector:
                            var vec = material.GetVector(propName);
                            vectors.Add(new { name = propName, description = propDesc, value = new { x = vec.x, y = vec.y, z = vec.z, w = vec.w } });
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Texture:
                            var tex = material.GetTexture(propName);
                            var scale = material.GetTextureScale(propName);
                            var offset = material.GetTextureOffset(propName);
                            textures.Add(new
                            {
                                name = propName,
                                description = propDesc,
                                value = tex != null ? tex.name : null,
                                texturePath = tex != null ? AssetDatabase.GetAssetPath(tex) : null,
                                tiling = new { x = scale.x, y = scale.y },
                                offset = new { x = offset.x, y = offset.y }
                            });
                            break;
                        case UnityEngine.Rendering.ShaderPropertyType.Int:
                            integers.Add(new { name = propName, description = propDesc, value = material.GetInt(propName) });
                            break;
                    }
                }
            }

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["target"] = go != null ? go.name : path,
                ["name"] = material.name,
                ["materialPath"] = ResolveFeedableMaterialPath(material),
                ["shader"] = shader != null ? shader.name : null,
                ["renderQueue"] = material.renderQueue,
                ["queueCategory"] = QueueCategoryName(material.renderQueue),
                ["giFlags"] = material.globalIlluminationFlags.ToString()
            };
            if (includeKeywords)
            {
                var enabledKeywords = material.shaderKeywords;
                result["keywords"] = enabledKeywords;
                result["enabledKeywords"] = enabledKeywords;
                result["commonKeywordStatus"] = CommonShaderKeywords
                    .Select(kw => new { keyword = kw, enabled = material.IsKeywordEnabled(kw) }).ToArray();
            }
            if (includeProperties)
                result["properties"] = new { colors, floats, vectors, textures, integers };
            return result;
        }

        private static object FindMaterials(string query, string shaderName, string folder, int limit)
        {
            if (limit < 1)
                return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };

            string[] searchFolders = null;
            if (!string.IsNullOrEmpty(folder))
            {
                if (Validate.SafePath(folder, "folder") is object folderErr) return folderErr;
                var normalizedFolder = NormalizeSlashes(folder);
                if (!AssetDatabase.IsValidFolder(normalizedFolder))
                    return new { error = $"Folder not found: {normalizedFolder}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
                searchFolders = new[] { normalizedFolder };
            }

            var guids = searchFolders != null
                ? AssetDatabase.FindAssets("t:Material", searchFolders)
                : AssetDatabase.FindAssets("t:Material");

            var matched = new List<object>();
            int totalMatched = 0;

            foreach (var guid in guids)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
                if (mat == null) continue;

                if (!string.IsNullOrEmpty(query) &&
                    mat.name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    assetPath.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                var matShader = mat.shader != null ? mat.shader.name : string.Empty;
                if (!string.IsNullOrEmpty(shaderName) &&
                    matShader.IndexOf(shaderName, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                totalMatched++;
                if (matched.Count < limit)
                {
                    matched.Add(new
                    {
                        name = mat.name,
                        path = assetPath,
                        shader = matShader,
                        renderQueue = mat.renderQueue,
                        entityId = UnityObjectIdUtility.GetEntityId(mat)
                    });
                }
            }

            return new
            {
                success = true,
                count = matched.Count,
                totalMatched,
                truncated = totalMatched > matched.Count,
                materials = matched.ToArray()
            };
        }

        #endregion

        #region Action: patch

        internal sealed class PatchPayload
        {
            public JToken color { get; set; }
            public JToken baseColor { get; set; }
            public JToken emission { get; set; }
            public JToken floats { get; set; }
            public JToken ints { get; set; }
            public JToken vectors { get; set; }
            public JToken textures { get; set; }
            public JToken tiling { get; set; }
            public JToken offset { get; set; }
            public JToken keywords { get; set; }
            public int? renderQueue { get; set; }
            public string giFlags { get; set; }
            public string shader { get; set; }

            public bool HasAnyField =>
                color != null || baseColor != null || emission != null ||
                floats != null || ints != null || vectors != null ||
                textures != null || tiling != null || offset != null ||
                keywords != null || renderQueue.HasValue ||
                !string.IsNullOrEmpty(giFlags) || !string.IsNullOrEmpty(shader);
        }

        private sealed class BatchMaterialPatchItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public JToken color { get; set; }
            public JToken baseColor { get; set; }
            public JToken emission { get; set; }
            public JToken floats { get; set; }
            public JToken ints { get; set; }
            public JToken vectors { get; set; }
            public JToken textures { get; set; }
            public JToken tiling { get; set; }
            public JToken offset { get; set; }
            public JToken keywords { get; set; }
            public int? renderQueue { get; set; }
            public string giFlags { get; set; }
            public string shader { get; set; }

            public PatchPayload ToPayload() => new PatchPayload
            {
                color = UnwrapStringJson(color),
                baseColor = UnwrapStringJson(baseColor),
                emission = UnwrapStringJson(emission),
                floats = UnwrapStringJson(floats),
                ints = UnwrapStringJson(ints),
                vectors = UnwrapStringJson(vectors),
                textures = UnwrapStringJson(textures),
                tiling = UnwrapStringJson(tiling),
                offset = UnwrapStringJson(offset),
                keywords = UnwrapStringJson(keywords),
                renderQueue = renderQueue,
                giFlags = giFlags,
                shader = shader
            };

            private static JToken UnwrapStringJson(JToken token) =>
                token != null && token.Type == JTokenType.String ? ParseFlexibleToken(token.Value<string>()) : token;
        }

        private sealed class ColorWriteSpec
        {
            public string RequestedProperty;
            public Color Color;
            public float Intensity = 1f;
            public bool ExplicitBaseColor;
        }

        private sealed class EmissionWriteSpec
        {
            public bool DisableOnly;
            public float R;
            public float G;
            public float B;
            public float Intensity = 1f;
            public bool EnableEmission = true;
            public bool AllChannelsOmitted;
        }

        private static object PatchSingle(string name, int instanceId, string path, string entityId, PatchPayload payload, bool deferSave, bool trackSaveNeeded = false, Action markNeedsSave = null, bool batchContext = false, bool previewOnly = false)
        {
            if (payload == null || !payload.HasAnyField)
            {
                return new
                {
                    error = "At least one patch field is required (shader, color, baseColor, emission, floats, ints, vectors, textures, tiling, offset, keywords, renderQueue, giFlags).",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry
                };
            }

            var (material, go, error) = FindMaterial(name, instanceId, path, entityId);
            if (error != null) return error;

            // Validate shader & GI flags upfront before mutating anything.
            Shader newShader = null;
            if (!string.IsNullOrEmpty(payload.shader))
            {
                newShader = Shader.Find(payload.shader);
                if (newShader == null)
                {
                    return new
                    {
                        error = $"Shader not found: {payload.shader}",
                        errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                        suggestion = "Pass a valid full shader name (e.g. 'Universal Render Pipeline/Lit' or 'Standard')."
                    };
                }
            }

            MaterialGlobalIlluminationFlags? parsedGiFlags = null;
            if (!string.IsNullOrEmpty(payload.giFlags))
            {
                if (!Enum.TryParse(payload.giFlags, true, out MaterialGlobalIlluminationFlags gi))
                {
                    return new
                    {
                        error = $"Invalid GI flags: {payload.giFlags}",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        parameter = "giFlags",
                        validOptions = new[] { "None", "RealtimeEmissive", "BakedEmissive", "EmissiveIsBlack", "AnyEmissive" }
                    };
                }
                parsedGiFlags = gi;
            }

            // Parse structured specs before mutation so syntax/type errors never leave partial writes.
            var colorSpecs = new List<ColorWriteSpec>();
            if (payload.baseColor != null && payload.baseColor.Type != JTokenType.Null)
            {
                if (!TryParseSingleColorSpec(payload.baseColor, explicitBaseColor: true, out var baseSpec, out var colorErr))
                    return colorErr;
                colorSpecs.Add(baseSpec);
            }
            if (payload.color != null && payload.color.Type != JTokenType.Null)
            {
                if (!TryParseColorField(payload.color, out var parsedColors, out var colorErr))
                    return colorErr;
                if (colorSpecs.Count > 0 && parsedColors.Any(c => string.IsNullOrEmpty(c.RequestedProperty)))
                {
                    return new
                    {
                        error = "Specify either 'baseColor' or an unnamed 'color', not both (pass propertyName inside 'color' when patching a second color property).",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        parameter = "color"
                    };
                }
                colorSpecs.AddRange(parsedColors);
            }

            EmissionWriteSpec emissionSpec = null;
            if (payload.emission != null && payload.emission.Type != JTokenType.Null)
            {
                if (!TryParseEmissionSpec(payload.emission, batchContext, out emissionSpec, out var emissionErr))
                    return emissionErr;
            }

            var floatUpdates = new List<(string prop, float value)>();
            if (payload.floats != null && payload.floats.Type != JTokenType.Null)
            {
                if (!TryParseFloatMap(payload.floats, out floatUpdates, out var fErr)) return fErr;
            }

            var intUpdates = new List<(string prop, int value)>();
            if (payload.ints != null && payload.ints.Type != JTokenType.Null)
            {
                if (!TryParseIntMap(payload.ints, out intUpdates, out var iErr)) return iErr;
            }

            var vectorUpdates = new List<(string prop, Vector4 value)>();
            if (payload.vectors != null && payload.vectors.Type != JTokenType.Null)
            {
                if (!TryParseVectorMap(payload.vectors, out vectorUpdates, out var vErr)) return vErr;
            }

            var textureUpdates = new List<(string prop, string texPath)>();
            if (payload.textures != null && payload.textures.Type != JTokenType.Null)
            {
                if (!TryParseTextureMap(payload.textures, out textureUpdates, out var tErr)) return tErr;
            }

            var tilingUpdates = new List<(string prop, Vector2 value)>();
            if (payload.tiling != null && payload.tiling.Type != JTokenType.Null)
            {
                if (!TryParseVec2MapOrSingle(payload.tiling, "tiling", out tilingUpdates, out var tiErr)) return tiErr;
            }

            var offsetUpdates = new List<(string prop, Vector2 value)>();
            if (payload.offset != null && payload.offset.Type != JTokenType.Null)
            {
                if (!TryParseVec2MapOrSingle(payload.offset, "offset", out offsetUpdates, out var ofErr)) return ofErr;
            }

            var keywordUpdates = new List<(string keyword, bool enable)>();
            if (payload.keywords != null && payload.keywords.Type != JTokenType.Null)
            {
                if (!TryParseKeywords(payload.keywords, out keywordUpdates, out var kErr)) return kErr;
            }

            // Validate against target shader (if changing shader, validate against a temporary scratch Material of the new shader so the live material stays untouched on error).
            Material validationTarget = material;
            Material scratchMaterial = null;
            try
            {
                if (newShader != null && newShader != material.shader)
                {
                    scratchMaterial = new Material(newShader);
                    validationTarget = scratchMaterial;
                }

                var warnings = new List<string>();
                var resolvedColors = new List<(ColorWriteSpec spec, string resolvedProp, string warning)>();
                foreach (var spec in colorSpecs)
                {
                    if (!TryResolveColorProperty(validationTarget, spec.RequestedProperty, out var resolvedProp, out var warn, out var resolveErr))
                        return resolveErr;
                    resolvedColors.Add((spec, resolvedProp, warn));
                    if (warn != null) warnings.Add(warn);
                }

                string emissionProp = null;
                if (emissionSpec != null)
                {
                    foreach (var candidate in new[] { "_EmissionColor", "_Emission" })
                    {
                        if (validationTarget.HasProperty(candidate)) { emissionProp = candidate; break; }
                    }
                    if (emissionProp == null)
                    {
                        return new
                        {
                            error = "Material does not support emission",
                            shaderName = validationTarget.shader.name,
                            suggestion = "Use a shader that supports emission like Standard, URP/Lit, or HDRP/Lit"
                        };
                    }
                }

                foreach (var (prop, _) in floatUpdates)
                {
                    if (!validationTarget.HasProperty(prop))
                        return MissingPropertyError(prop, validationTarget);
                }

                foreach (var (prop, _) in intUpdates)
                {
                    if (!validationTarget.HasProperty(prop))
                        return MissingPropertyError(prop, validationTarget);
                }

                foreach (var (prop, _) in vectorUpdates)
                {
                    if (!validationTarget.HasProperty(prop))
                        return MissingPropertyError(prop, validationTarget);
                }

                var resolvedTextures = new List<(string prop, Texture texture)>();
                foreach (var (reqProp, texPath) in textureUpdates)
                {
                    if (!TryResolveTextureProperty(validationTarget, reqProp, out var resolvedProp, out var warn, out var texPropErr))
                        return texPropErr;
                    if (warn != null) warnings.Add(warn);

                    Texture tex = null;
                    if (!string.IsNullOrEmpty(texPath))
                    {
                        tex = AssetDatabase.LoadAssetAtPath<Texture>(texPath);
                        if (tex == null)
                            return new { error = $"Texture not found: {texPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
                    }
                    resolvedTextures.Add((resolvedProp, tex));
                }

                var resolvedTiling = new List<(string prop, Vector2 value)>();
                foreach (var (reqProp, val) in tilingUpdates)
                {
                    if (!TryResolveTextureProperty(validationTarget, reqProp, out var resolvedProp, out var warn, out var err))
                        return err;
                    if (warn != null) warnings.Add(warn);
                    resolvedTiling.Add((resolvedProp, val));
                }

                var resolvedOffset = new List<(string prop, Vector2 value)>();
                foreach (var (reqProp, val) in offsetUpdates)
                {
                    if (!TryResolveTextureProperty(validationTarget, reqProp, out var resolvedProp, out var warn, out var err))
                        return err;
                    if (warn != null) warnings.Add(warn);
                    resolvedOffset.Add((resolvedProp, val));
                }

                // Preview shares the same parsing and shader/property checks but must not change the material.
                if (previewOnly)
                    return new { success = true, warnings = warnings.ToArray() };

                // All validations passed -- snapshot and record Undo once, then apply mutations atomically.
                WorkflowManager.SnapshotObject(material);
                Undo.RecordObject(material, "Patch Material");

                var applied = new List<string>();
                bool needsSaveAssets = false;

                if (newShader != null)
                {
                    material.shader = newShader;
                    applied.Add("shader");
                }

                var result = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["target"] = go != null ? go.name : path
                };

                if (resolvedColors.Count > 0)
                {
                    foreach (var (spec, resolvedProp, warn) in resolvedColors)
                    {
                        var c = spec.Intensity != 1f
                            ? new Color(spec.Color.r * spec.Intensity, spec.Color.g * spec.Intensity, spec.Color.b * spec.Intensity, spec.Color.a)
                            : spec.Color;
                        WriteColorProperty(material, resolvedProp, c, enableEmissionIfLanded: spec.Intensity > 0);
                    }
                    applied.Add(payload.baseColor != null && payload.color == null ? "baseColor" : "color");

                    var primary = resolvedColors[0];
                    result["color"] = ColorObject(material.GetColor(primary.resolvedProp));
                    result["propertyUsed"] = primary.resolvedProp;
                    result["intensity"] = primary.spec.Intensity;
                    result["hdrEnabled"] = primary.resolvedProp == "_EmissionColor" && material.IsKeywordEnabled("_EMISSION");
                    if (primary.warning != null && !string.IsNullOrEmpty(primary.spec.RequestedProperty))
                        result["propertyRequested"] = primary.spec.RequestedProperty;
                }

                if (emissionSpec != null)
                {
                    if (emissionSpec.DisableOnly || !emissionSpec.EnableEmission || emissionSpec.Intensity <= 0f)
                    {
                        if (!emissionSpec.DisableOnly)
                        {
                            var hdrOff = new Color(emissionSpec.R * emissionSpec.Intensity, emissionSpec.G * emissionSpec.Intensity, emissionSpec.B * emissionSpec.Intensity, 1f);
                            material.SetColor(emissionProp, hdrOff);
                        }
                        material.DisableKeyword("_EMISSION");
                        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                    }
                    else
                    {
                        var hdrOn = new Color(emissionSpec.R * emissionSpec.Intensity, emissionSpec.G * emissionSpec.Intensity, emissionSpec.B * emissionSpec.Intensity, 1f);
                        material.SetColor(emissionProp, hdrOn);
                        material.EnableKeyword("_EMISSION");
                        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                        if (emissionSpec.AllChannelsOmitted)
                            warnings.Add("emission r/g/b omitted: channels default to 0, so the emission colour is black.");
                    }
                    applied.Add("emission");
                    needsSaveAssets = true;

                    var readHdr = material.GetColor(emissionProp);
                    result["emissionColor"] = new { r = emissionSpec.R, g = emissionSpec.G, b = emissionSpec.B };
                    result["emissionIntensity"] = emissionSpec.Intensity;
                    result["hdrColor"] = new { r = readHdr.r, g = readHdr.g, b = readHdr.b };
                    result["emissionEnabled"] = material.IsKeywordEnabled("_EMISSION");
                }

                if (resolvedTextures.Count > 0)
                {
                    var texSummary = new Dictionary<string, object>();
                    foreach (var (prop, tex) in resolvedTextures)
                    {
                        material.SetTexture(prop, tex);
                        var readTex = material.GetTexture(prop);
                        texSummary[prop] = readTex != null ? AssetDatabase.GetAssetPath(readTex) : null;
                    }
                    applied.Add("textures");
                    result["textures"] = texSummary;
                }

                if (floatUpdates.Count > 0)
                {
                    var floatSummary = new Dictionary<string, float>();
                    foreach (var (prop, val) in floatUpdates)
                    {
                        material.SetFloat(prop, val);
                        floatSummary[prop] = material.GetFloat(prop);
                    }
                    applied.Add("floats");
                    result["floats"] = floatSummary;
                }

                if (intUpdates.Count > 0)
                {
                    var intSummary = new Dictionary<string, int>();
                    foreach (var (prop, val) in intUpdates)
                    {
                        material.SetInt(prop, val);
                        intSummary[prop] = material.GetInt(prop);
                    }
                    applied.Add("ints");
                    result["ints"] = intSummary;
                }

                if (vectorUpdates.Count > 0)
                {
                    var vecSummary = new Dictionary<string, object>();
                    foreach (var (prop, val) in vectorUpdates)
                    {
                        material.SetVector(prop, val);
                        var rv = material.GetVector(prop);
                        vecSummary[prop] = new { x = rv.x, y = rv.y, z = rv.z, w = rv.w };
                    }
                    applied.Add("vectors");
                    result["vectors"] = vecSummary;
                }

                if (resolvedTiling.Count > 0)
                {
                    var tilingSummary = new Dictionary<string, object>();
                    foreach (var (prop, val) in resolvedTiling)
                    {
                        material.SetTextureScale(prop, val);
                        var rs = material.GetTextureScale(prop);
                        tilingSummary[prop] = new { x = rs.x, y = rs.y };
                    }
                    applied.Add("tiling");
                    result["tiling"] = tilingSummary;
                }

                if (resolvedOffset.Count > 0)
                {
                    var offsetSummary = new Dictionary<string, object>();
                    foreach (var (prop, val) in resolvedOffset)
                    {
                        material.SetTextureOffset(prop, val);
                        var ro = material.GetTextureOffset(prop);
                        offsetSummary[prop] = new { x = ro.x, y = ro.y };
                    }
                    applied.Add("offset");
                    result["offset"] = offsetSummary;
                }

                if (keywordUpdates.Count > 0)
                {
                    foreach (var (kw, en) in keywordUpdates)
                    {
                        if (en) material.EnableKeyword(kw);
                        else material.DisableKeyword(kw);
                    }
                    applied.Add("keywords");
                    needsSaveAssets = true;
                    result["keywords"] = material.shaderKeywords;
                }

                if (payload.renderQueue.HasValue)
                {
                    int requestedQueue = payload.renderQueue.Value;
                    material.renderQueue = requestedQueue;
                    applied.Add("renderQueue");
                    needsSaveAssets = true;
                    int actualQueue = material.renderQueue;
                    result["renderQueue"] = actualQueue;
                    result["queueCategory"] = QueueCategoryName(actualQueue);
                    if (actualQueue != requestedQueue)
                        result["valueRequested"] = requestedQueue;
                }

                if (parsedGiFlags.HasValue)
                {
                    material.globalIlluminationFlags = parsedGiFlags.Value;
                    applied.Add("giFlags");
                }

                if (go == null || needsSaveAssets)
                    EditorUtility.SetDirty(material);

                if (needsSaveAssets)
                {
                    if (deferSave)
                    {
                        if (trackSaveNeeded) markNeedsSave?.Invoke();
                    }
                    else
                    {
                        AssetDatabase.SaveAssets();
                    }
                }

                // Resolve the asset and shader before reporting the final material state.
                result["materialPath"] = ResolveFeedableMaterialPath(material);
                result["shader"] = material.shader != null ? material.shader.name : null;

                // Read back after every patch field, including later writes to the same property or keyword.
                if (resolvedColors.Count > 0)
                {
                    result["color"] = ColorObject(material.GetColor(resolvedColors[0].resolvedProp));
                    result["colors"] = resolvedColors.Select(x => x.resolvedProp).Distinct()
                        .ToDictionary(x => x, x => ColorObject(material.GetColor(x)));
                    result["hdrEnabled"] = resolvedColors[0].resolvedProp == "_EmissionColor" && material.IsKeywordEnabled("_EMISSION");
                }
                if (emissionSpec != null)
                {
                    var finalEmission = material.GetColor(emissionProp);
                    result["hdrColor"] = new { r = finalEmission.r, g = finalEmission.g, b = finalEmission.b };
                    result["emissionEnabled"] = material.IsKeywordEnabled("_EMISSION");
                    if (resolvedColors.Count == 0) result["intensity"] = emissionSpec.Intensity;
                }
                result["giFlags"] = material.globalIlluminationFlags.ToString();
                result["applied"] = applied.ToArray();
                if (keywordUpdates.Count > 0)
                {
                    result["keywords"] = material.shaderKeywords;
                    foreach (var (keyword, requested) in keywordUpdates)
                        if (material.IsKeywordEnabled(keyword) != requested)
                            warnings.Add($"Shader normalized keyword '{keyword}' after the requested update.");
                }
                // Shader validation can normalize the queue while the other fields are read.
                if (payload.renderQueue.HasValue)
                {
                    var actualQueue = material.renderQueue;
                    result["renderQueue"] = actualQueue;
                    result["queueCategory"] = QueueCategoryName(actualQueue);
                    if (actualQueue != payload.renderQueue.Value) result["valueRequested"] = payload.renderQueue.Value;
                    else result.Remove("valueRequested");
                }
                if (warnings.Count > 0)
                    result["warnings"] = warnings.ToArray();

                return result;
            }
            finally
            {
                if (scratchMaterial != null)
                    UnityEngine.Object.DestroyImmediate(scratchMaterial);
            }
        }

        internal static object PreviewPatch(JObject args, bool batchContext = false)
        {
            try
            {
                var item = args.ToObject<BatchMaterialPatchItem>(JsonSerializer.Create(SkillsCommon.JsonSettings));
                return PatchSingle(item.name, item.instanceId, item.path, item.entityId, item.ToPayload(),
                    deferSave: true, batchContext: batchContext, previewOnly: true);
            }
            catch (JsonException ex)
            {
                return JObject.Parse(SkillErrorResponse.Build(SkillErrorCode.TypeMismatch, "Invalid material patch: " + ex.Message));
            }
        }

        private static object PatchBatch(string items)
        {
            bool anyNeedsSave = false;
            var savedResults = new List<(BatchMaterialPatchItem item, PatchPayload payload, Dictionary<string, object> result)>();
            var batchResult = BatchExecutor.Execute<BatchMaterialPatchItem>(items, item =>
            {
                var target = item.name ?? item.path ?? item.entityId;
                var payload = item.ToPayload();
                var result = PatchSingle(item.name, item.instanceId, item.path, item.entityId, payload,
                    deferSave: true, trackSaveNeeded: true, markNeedsSave: () => anyNeedsSave = true, batchContext: true);
                if (SkillResultHelper.TryGetError(result, out _))
                    return WithTarget(result, target);
                if (result is Dictionary<string, object> fields)
                    savedResults.Add((item, payload, fields));
                return result;
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);

            if (anyNeedsSave && !SkillResultHelper.TryGetError(batchResult, out _))
            {
                AssetDatabase.SaveAssets();
                foreach (var (item, payload, fields) in savedResults)
                {
                    var (material, _, error) = FindMaterial(item.name, item.instanceId, item.path, item.entityId);
                    if (error == null && material != null) RefreshSavedPatchResult(material, payload, fields);
                }
            }
            return batchResult;
        }

        private static void RefreshSavedPatchResult(Material material, PatchPayload payload, Dictionary<string, object> result)
        {
            if (payload.keywords != null && TryParseKeywords(payload.keywords, out var keywords, out _))
            {
                result["keywords"] = material.shaderKeywords;
                var warnings = result.TryGetValue("warnings", out var existing) && existing is string[] previous
                    ? new List<string>(previous) : new List<string>();
                foreach (var (keyword, requested) in keywords)
                {
                    var warning = $"Shader normalized keyword '{keyword}' after the requested update.";
                    if (material.IsKeywordEnabled(keyword) != requested && !warnings.Contains(warning)) warnings.Add(warning);
                }
                if (warnings.Count > 0) result["warnings"] = warnings.ToArray();
            }
            if (result.TryGetValue("colors", out var colorsValue) && colorsValue is Dictionary<string, object> colors)
            {
                foreach (var key in colors.Keys.ToArray()) colors[key] = ColorObject(material.GetColor(key));
                if (result.TryGetValue("propertyUsed", out var property) && property is string propertyName)
                {
                    result["color"] = ColorObject(material.GetColor(propertyName));
                    result["hdrEnabled"] = propertyName == "_EmissionColor" && material.IsKeywordEnabled("_EMISSION");
                }
            }
            if (payload.emission != null && payload.emission.Type != JTokenType.Null)
            {
                var emissionProperty = new[] { "_EmissionColor", "_Emission" }.FirstOrDefault(material.HasProperty);
                if (emissionProperty != null)
                {
                    var color = material.GetColor(emissionProperty);
                    result["hdrColor"] = new { r = color.r, g = color.g, b = color.b };
                    result["emissionEnabled"] = material.IsKeywordEnabled("_EMISSION");
                }
            }
            result["giFlags"] = material.globalIlluminationFlags.ToString();
            if (payload.renderQueue.HasValue)
            {
                var actualQueue = material.renderQueue;
                result["renderQueue"] = actualQueue;
                result["queueCategory"] = QueueCategoryName(actualQueue);
                if (actualQueue != payload.renderQueue.Value) result["valueRequested"] = payload.renderQueue.Value;
                else result.Remove("valueRequested");
            }
        }

        private static object MissingPropertyError(string prop, Material material) => new
        {
            error = $"Property not found: {prop}",
            errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
            shaderName = material.shader != null ? material.shader.name : null,
            suggestion = "Use material (action='get_info') to see available properties"
        };

        private static bool TryParseColorField(JToken token, out List<ColorWriteSpec> specs, out object error)
        {
            specs = new List<ColorWriteSpec>();
            error = null;

            if (token is JObject obj)
            {
                var singleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "r", "g", "b", "a", "intensity", "propertyName" };
                bool looksLikePropertyMap = obj.Properties().Any() && obj.Properties().All(p => !singleKeys.Contains(p.Name));
                if (looksLikePropertyMap)
                {
                    foreach (var prop in obj.Properties())
                    {
                        if (!TryParseSingleColorSpec(prop.Value, explicitBaseColor: false, out var sub, out error))
                            return false;
                        if (string.IsNullOrEmpty(sub.RequestedProperty))
                            sub.RequestedProperty = prop.Name;
                        specs.Add(sub);
                    }
                    return true;
                }
            }

            if (!TryParseSingleColorSpec(token, explicitBaseColor: false, out var single, out error))
                return false;
            specs.Add(single);
            return true;
        }

        private static bool TryParseSingleColorSpec(JToken token, bool explicitBaseColor, out ColorWriteSpec spec, out object error)
        {
            spec = null;
            error = null;

            if (token.Type == JTokenType.String)
            {
                var text = token.Value<string>();
                if (ColorUtility.TryParseHtmlString(text, out var parsedHtml))
                {
                    spec = new ColorWriteSpec { Color = parsedHtml, Intensity = 1f, ExplicitBaseColor = explicitBaseColor };
                    return true;
                }
                error = new { error = $"Invalid color string '{text}'. Use '#RRGGBB', '#RRGGBBAA', [r,g,b,a?], or {{r,g,b,a?}}.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = explicitBaseColor ? "baseColor" : "color" };
                return false;
            }

            if (token is JArray arr)
            {
                if (arr.Count < 3 || arr.Count > 4 || arr.Any(t => t.Type != JTokenType.Float && t.Type != JTokenType.Integer))
                {
                    error = new { error = "Color array must contain 3 or 4 numeric channels [r, g, b] or [r, g, b, a].", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = explicitBaseColor ? "baseColor" : "color" };
                    return false;
                }
                spec = new ColorWriteSpec
                {
                    Color = new Color(arr[0].Value<float>(), arr[1].Value<float>(), arr[2].Value<float>(), arr.Count == 4 ? arr[3].Value<float>() : 1f),
                    Intensity = 1f,
                    ExplicitBaseColor = explicitBaseColor
                };
                return true;
            }

            if (token is JObject obj)
            {
                bool hasR = TryReadOptionalFloat(obj, "r", out var r, out error);
                if (error != null) return false;
                bool hasG = TryReadOptionalFloat(obj, "g", out var g, out error);
                if (error != null) return false;
                bool hasB = TryReadOptionalFloat(obj, "b", out var b, out error);
                if (error != null) return false;
                bool hasA = TryReadOptionalFloat(obj, "a", out var a, out error);
                if (error != null) return false;
                bool hasIntensity = TryReadOptionalFloat(obj, "intensity", out var intensity, out error);
                if (error != null) return false;

                const float defaultRgb = 1f;
                var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "r", "g", "b", "a", "intensity", "propertyName" };
                var unknown = obj.Properties().FirstOrDefault(p => !allowed.Contains(p.Name));
                if (unknown != null)
                {
                    error = new { error = $"Unknown color field '{unknown.Name}'.", errorCode = SkillErrorCode.UnknownParam.ToWireString(), parameter = explicitBaseColor ? "baseColor" : "color" };
                    return false;
                }
                obj.TryGetValue("propertyName", StringComparison.OrdinalIgnoreCase, out var propertyToken);
                if (propertyToken != null && propertyToken.Type != JTokenType.Null &&
                    (explicitBaseColor || propertyToken.Type != JTokenType.String))
                {
                    error = new { error = explicitBaseColor ? "baseColor cannot specify propertyName; use color for a named shader property." : "color.propertyName must be a string.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = explicitBaseColor ? "baseColor.propertyName" : "color.propertyName" };
                    return false;
                }
                spec = new ColorWriteSpec
                {
                    Color = new Color(hasR ? r : defaultRgb, hasG ? g : defaultRgb, hasB ? b : defaultRgb, hasA ? a : 1f),
                    Intensity = hasIntensity ? intensity : 1f,
                    RequestedProperty = propertyToken?.Type == JTokenType.String ? propertyToken.Value<string>() : null,
                    ExplicitBaseColor = explicitBaseColor
                };
                return true;
            }

            error = new { error = "Color must be an object {r,g,b,a?,intensity?,propertyName?}, array [r,g,b,a?], or '#RRGGBB' string.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = explicitBaseColor ? "baseColor" : "color" };
            return false;
        }

        private static bool TryParseEmissionSpec(JToken token, bool batchContext, out EmissionWriteSpec spec, out object error)
        {
            spec = null;
            error = null;

            if (token.Type == JTokenType.Boolean)
            {
                bool enable = token.Value<bool>();
                spec = new EmissionWriteSpec { DisableOnly = !enable, EnableEmission = enable, Intensity = enable ? 1f : 0f, R = batchContext ? 0f : 1f, G = batchContext ? 0f : 1f, B = batchContext ? 0f : 1f, AllChannelsOmitted = batchContext && enable };
                return true;
            }

            if (token.Type == JTokenType.String)
            {
                var text = token.Value<string>();
                if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(text, "off", StringComparison.OrdinalIgnoreCase))
                {
                    spec = new EmissionWriteSpec { DisableOnly = true, EnableEmission = false, Intensity = 0f };
                    return true;
                }
                if (ColorUtility.TryParseHtmlString(text, out var c))
                {
                    spec = new EmissionWriteSpec { R = c.r, G = c.g, B = c.b, Intensity = 1f, EnableEmission = true };
                    return true;
                }
                error = new { error = $"Invalid emission value '{text}'. Pass {{r,g,b,intensity?,enableEmission?}}, [r,g,b], '#RRGGBB', or false.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "emission" };
                return false;
            }

            if (token is JArray arr)
            {
                if (arr.Count < 3 || arr.Count > 4 || arr.Any(t => t.Type != JTokenType.Float && t.Type != JTokenType.Integer))
                {
                    error = new { error = "Emission array must contain 3 numeric channels [r, g, b].", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "emission" };
                    return false;
                }
                spec = new EmissionWriteSpec { R = arr[0].Value<float>(), G = arr[1].Value<float>(), B = arr[2].Value<float>(), Intensity = 1f, EnableEmission = true };
                return true;
            }

            if (token is JObject obj)
            {
                var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "r", "g", "b", "intensity", "enableEmission", "enabled", "color" };
                var unknown = obj.Properties().FirstOrDefault(p => !allowed.Contains(p.Name));
                if (unknown != null)
                {
                    error = new { error = $"Unknown emission field '{unknown.Name}'.", errorCode = SkillErrorCode.UnknownParam.ToWireString(), parameter = "emission" };
                    return false;
                }
                bool hasR = TryReadOptionalFloat(obj, "r", out var r, out error);
                if (error != null) return false;
                bool hasG = TryReadOptionalFloat(obj, "g", out var g, out error);
                if (error != null) return false;
                bool hasB = TryReadOptionalFloat(obj, "b", out var b, out error);
                if (error != null) return false;
                bool hasIntensity = TryReadOptionalFloat(obj, "intensity", out var intensity, out error);
                if (error != null) return false;

                bool enable = true;
                if (obj.TryGetValue("enableEmission", StringComparison.OrdinalIgnoreCase, out var enTok) && enTok.Type != JTokenType.Null)
                {
                    if (enTok.Type != JTokenType.Boolean)
                    {
                        error = new { error = "emission.enableEmission must be boolean.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "emission" };
                        return false;
                    }
                    enable = enTok.Value<bool>();
                }
                else if (obj.TryGetValue("enabled", StringComparison.OrdinalIgnoreCase, out var enTok2) && enTok2.Type != JTokenType.Null)
                {
                    if (enTok2.Type != JTokenType.Boolean)
                    {
                        error = new { error = "emission.enabled must be boolean.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "emission" };
                        return false;
                    }
                    enable = enTok2.Value<bool>();
                }

                if (obj.TryGetValue("color", StringComparison.OrdinalIgnoreCase, out var nestedColor) && nestedColor.Type != JTokenType.Null)
                {
                    if (hasR || hasG || hasB)
                    {
                        error = new { error = "Specify emission.color or r/g/b, not both.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "emission" };
                        return false;
                    }
                    if (!TryParseSingleColorSpec(nestedColor, explicitBaseColor: true, out var cs, out error))
                        return false;
                    r = cs.Color.r; g = cs.Color.g; b = cs.Color.b;
                    hasR = hasG = hasB = true;
                }

                float defaultChannel = batchContext ? 0f : 1f;
                spec = new EmissionWriteSpec
                {
                    R = hasR ? r : defaultChannel,
                    G = hasG ? g : defaultChannel,
                    B = hasB ? b : defaultChannel,
                    Intensity = hasIntensity ? intensity : 1f,
                    EnableEmission = enable,
                    AllChannelsOmitted = batchContext && !hasR && !hasG && !hasB
                };
                return true;
            }

            error = new { error = "emission must be an object {r?,g?,b?,intensity?,enableEmission?}, array [r,g,b], '#RRGGBB', or boolean.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "emission" };
            return false;
        }

        private static bool TryReadOptionalFloat(JObject obj, string key, out float value, out object error)
        {
            value = 0f;
            error = null;
            if (!obj.TryGetValue(key, StringComparison.OrdinalIgnoreCase, out var tok) || tok.Type == JTokenType.Null)
                return false;
            if (tok.Type != JTokenType.Float && tok.Type != JTokenType.Integer)
            {
                error = new { error = $"'{key}' must be numeric.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = key };
                return false;
            }
            value = tok.Value<float>();
            return true;
        }

        private static bool TryParseFloatMap(JToken token, out List<(string prop, float value)> list, out object error)
        {
            list = new List<(string, float)>();
            error = null;
            if (!(token is JObject obj))
            {
                error = new { error = "floats must be a JSON object mapping shader property names to numeric values.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "floats" };
                return false;
            }
            foreach (var p in obj.Properties())
            {
                if (p.Value.Type != JTokenType.Float && p.Value.Type != JTokenType.Integer)
                {
                    error = new { error = $"floats.{p.Name} must be numeric.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "floats" };
                    return false;
                }
                list.Add((p.Name, p.Value.Value<float>()));
            }
            return true;
        }

        private static bool TryParseIntMap(JToken token, out List<(string prop, int value)> list, out object error)
        {
            list = new List<(string, int)>();
            error = null;
            if (!(token is JObject obj))
            {
                error = new { error = "ints must be a JSON object mapping shader property names to integer values.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "ints" };
                return false;
            }
            foreach (var p in obj.Properties())
            {
                if (p.Value.Type != JTokenType.Integer)
                {
                    error = new { error = $"ints.{p.Name} must be an integer.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "ints" };
                    return false;
                }
                list.Add((p.Name, p.Value.Value<int>()));
            }
            return true;
        }

        private static bool TryParseVectorMap(JToken token, out List<(string prop, Vector4 value)> list, out object error)
        {
            list = new List<(string, Vector4)>();
            error = null;
            if (!(token is JObject obj))
            {
                error = new { error = "vectors must be a JSON object mapping property names to [x,y,z,w] or {x,y,z,w}.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "vectors" };
                return false;
            }
            foreach (var p in obj.Properties())
            {
                if (p.Value is JArray arr && arr.Count >= 2 && arr.Count <= 4 && arr.All(t => t.Type == JTokenType.Float || t.Type == JTokenType.Integer))
                {
                    list.Add((p.Name, new Vector4(
                        arr[0].Value<float>(),
                        arr[1].Value<float>(),
                        arr.Count > 2 ? arr[2].Value<float>() : 0f,
                        arr.Count > 3 ? arr[3].Value<float>() : 0f)));
                }
                else if (p.Value is JObject vo)
                {
                    if (!TryReadOptionalFloat(vo, "x", out var x, out error) && error != null) return false;
                    if (!TryReadOptionalFloat(vo, "y", out var y, out error) && error != null) return false;
                    if (!TryReadOptionalFloat(vo, "z", out var z, out error) && error != null) return false;
                    if (!TryReadOptionalFloat(vo, "w", out var w, out error) && error != null) return false;
                    list.Add((p.Name, new Vector4(x, y, z, w)));
                }
                else
                {
                    error = new { error = $"vectors.{p.Name} must be [x,y,z?,w?] or {{x,y,z?,w?}}.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "vectors" };
                    return false;
                }
            }
            return true;
        }

        private static bool TryParseTextureMap(JToken token, out List<(string prop, string texPath)> list, out object error)
        {
            list = new List<(string, string)>();
            error = null;
            if (token.Type == JTokenType.String)
            {
                list.Add((null, token.Value<string>()));
                return true;
            }
            if (token is JObject obj)
            {
                foreach (var p in obj.Properties())
                {
                    if (p.Value.Type != JTokenType.String && p.Value.Type != JTokenType.Null)
                    {
                        error = new { error = $"textures.{p.Name} must be an asset path string or null.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "textures" };
                        return false;
                    }
                    list.Add((p.Name, p.Value.Type == JTokenType.Null ? null : p.Value.Value<string>()));
                }
                return true;
            }
            error = new { error = "textures must be a texture asset path string or a JSON object {\"_PropName\": \"Assets/...\"}.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "textures" };
            return false;
        }

        private static bool TryParseVec2MapOrSingle(JToken token, string paramName, out List<(string prop, Vector2 value)> list, out object error)
        {
            list = new List<(string, Vector2)>();
            error = null;

            if (token is JArray arr)
            {
                if (arr.Count != 2 || arr.Any(t => t.Type != JTokenType.Float && t.Type != JTokenType.Integer))
                {
                    error = new { error = $"{paramName} array must have 2 numeric elements [x, y].", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = paramName };
                    return false;
                }
                list.Add((null, new Vector2(arr[0].Value<float>(), arr[1].Value<float>())));
                return true;
            }

            if (token is JObject obj)
            {
                var singleKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "x", "y", "propertyName" };
                bool isSingle = obj.Properties().Any() && obj.Properties().All(p => singleKeys.Contains(p.Name));
                if (isSingle)
                {
                    float defaultAxis = paramName == "tiling" ? 1f : 0f;
                    bool hasX = TryReadOptionalFloat(obj, "x", out var x, out error);
                    if (error != null) return false;
                    bool hasY = TryReadOptionalFloat(obj, "y", out var y, out error);
                    if (error != null) return false;
                    obj.TryGetValue("propertyName", StringComparison.OrdinalIgnoreCase, out var propertyToken);
                    if (propertyToken != null && propertyToken.Type != JTokenType.Null && propertyToken.Type != JTokenType.String)
                    {
                        error = new { error = $"{paramName}.propertyName must be a string.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = paramName };
                        return false;
                    }
                    list.Add((propertyToken?.Type == JTokenType.String ? propertyToken.Value<string>() : null, new Vector2(hasX ? x : defaultAxis, hasY ? y : defaultAxis)));
                    return true;
                }

                foreach (var p in obj.Properties())
                {
                    if (!TryParseVec2MapOrSingle(p.Value, paramName, out var sub, out error) || sub.Count != 1)
                        return false;
                    list.Add((p.Name, sub[0].value));
                }
                return true;
            }

            error = new { error = $"{paramName} must be [x, y], {{x, y, propertyName?}}, or {{\"_PropName\": [x, y]}}.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = paramName };
            return false;
        }

        private static bool TryParseKeywords(JToken token, out List<(string keyword, bool enable)> list, out object error)
        {
            list = new List<(string, bool)>();
            error = null;

            if (token is JObject obj)
            {
                foreach (var p in obj.Properties())
                {
                    if (p.Value.Type != JTokenType.Boolean)
                    {
                        error = new { error = $"keywords.{p.Name} must be boolean.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "keywords" };
                        return false;
                    }
                    list.Add((p.Name, p.Value.Value<bool>()));
                }
                return true;
            }

            if (token is JArray arr)
            {
                foreach (var elem in arr)
                {
                    if (elem.Type == JTokenType.String)
                    {
                        var s = elem.Value<string>();
                        if (string.IsNullOrWhiteSpace(s)) continue;
                        if (s.StartsWith("!") || s.StartsWith("-"))
                            list.Add((s.Substring(1).Trim(), false));
                        else
                            list.Add((s.Trim(), true));
                    }
                    else if (elem is JObject ko)
                    {
                        var kw = ko.Value<string>("keyword");
                        if (string.IsNullOrWhiteSpace(kw))
                        {
                            error = new { error = "Each keyword object must specify 'keyword'.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "keywords" };
                            return false;
                        }
                        bool enable = ko["enable"] == null || ko["enable"].Type == JTokenType.Null || ko.Value<bool>("enable");
                        list.Add((kw, enable));
                    }
                    else
                    {
                        error = new { error = "keywords array elements must be strings or {keyword, enable?}.", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "keywords" };
                        return false;
                    }
                }
                return true;
            }

            error = new { error = "keywords must be a JSON object {\"_KW\": bool} or array [\"_KW\", \"!_OTHER\"].", errorCode = SkillErrorCode.TypeMismatch.ToWireString(), parameter = "keywords" };
            return false;
        }

        #endregion

        #region Action: assign, duplicate, delete

        private static object AssignSingle(string name, int instanceId, string path, string materialPath, string entityId)
        {
            if (Validate.Required(materialPath, "materialPath") is object err) return err;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var renderer = go.GetComponent<Renderer>();
            if (renderer == null)
                return new { error = "No Renderer component found" };

            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
                return new { error = $"Material not found: {materialPath}" };

            WorkflowManager.SnapshotObject(renderer);
            Undo.RecordObject(renderer, "Assign Material");
            renderer.sharedMaterial = material;

            var assigned = renderer.sharedMaterial;
            return new
            {
                success = true,
                gameObject = go.name,
                material = assigned != null ? AssetDatabase.GetAssetPath(assigned) : null,
                materialName = assigned != null ? assigned.name : null,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go)
            };
        }

        private static object AssignBatch(string items)
        {
            return BatchExecutor.Execute<BatchMaterialAssignItem>(items, item =>
            {
                var result = AssignSingle(item.name, item.instanceId, item.path, item.materialPath, item.entityId);
                if (SkillResultHelper.TryGetError(result, out _))
                    return WithTarget(result, item.name ?? item.path ?? item.entityId);
                return result;
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        private class BatchMaterialAssignItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string materialPath { get; set; }
        }

        private static object DuplicateSingle(string sourcePath, string newName, string savePath)
        {
            if (Validate.Required(sourcePath, "sourcePath") is object err) return err;
            if (Validate.Required(newName, "newName") is object err2) return err2;
            if (Validate.SafePath(sourcePath, "sourcePath") is object srcErr) return srcErr;
            if (!string.IsNullOrEmpty(savePath) && Validate.SafePath(savePath, "savePath") is object saveErr) return saveErr;

            var sourceMaterial = AssetDatabase.LoadAssetAtPath<Material>(sourcePath);
            if (sourceMaterial == null)
                return new { error = $"Source material not found: {sourcePath}" };

            bool savePathOmitted = string.IsNullOrEmpty(savePath);
            var effectiveSavePath = savePath;
            if (savePathOmitted)
            {
                var sourceDir = Path.GetDirectoryName(sourcePath);
                effectiveSavePath = Path.Combine(sourceDir, newName + ".mat").Replace("\\", "/");
            }

            if (!TryResolveMaterialSavePath(effectiveSavePath, newName, out var resolvedSavePath, out var resolveErr))
            {
                if (savePathOmitted)
                {
                    var json = JObject.FromObject(resolveErr);
                    var packageName = json.Value<string>("packageName");
                    json["error"] = packageName != null
                        ? $"Invalid value '{effectiveSavePath}' for parameter 'savePath': the source material lives in read-only package '{packageName}'; pass savePath."
                        : $"Invalid value '{effectiveSavePath}' for parameter 'savePath': the source material's folder has no writable location for a duplicate; pass savePath.";
                    return json;
                }
                return resolveErr;
            }

            var newMaterial = new Material(sourceMaterial) { name = newName };

            RenderPipelineSkillsCommon.EnsureAssetFolderExists(resolvedSavePath);
            AssetDatabase.CreateAsset(newMaterial, resolvedSavePath);
            WorkflowManager.SnapshotObject(newMaterial, SnapshotType.Created);
            AssetDatabase.SaveAssets();

            return new
            {
                success = true,
                name = newName,
                path = resolvedSavePath,
                sourcePath,
                shader = newMaterial.shader.name
            };
        }

        private static object DuplicateBatch(string items)
        {
            return BatchExecutor.Execute<BatchMaterialDuplicateItem>(items, item =>
            {
                var result = DuplicateSingle(item.sourcePath, item.newName, item.savePath);
                if (SkillResultHelper.TryGetError(result, out _))
                    return WithTarget(result, item.newName ?? item.sourcePath);
                return result;
            }, item => item.newName ?? item.sourcePath);
        }

        private class BatchMaterialDuplicateItem
        {
            public string sourcePath { get; set; }
            public string newName { get; set; }
            public string savePath { get; set; }
        }

        private static object DeleteSingle(string targetPath)
        {
            if (Validate.Required(targetPath, "path") is object reqErr) return reqErr;
            if (Validate.SafePath(targetPath, "path", isDelete: true) is object safeErr) return safeErr;

            if (!SkillsCommon.PathExists(targetPath))
                return new { error = $"Material asset not found: {targetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var material = AssetDatabase.LoadAssetAtPath<Material>(targetPath);
            if (material == null)
            {
                return new
                {
                    error = $"Asset at '{targetPath}' is not a Material asset.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "path"
                };
            }

            if (!WorkflowManager.DeleteAssetToTrash(targetPath))
                return new { error = $"Failed to delete material asset: {targetPath}" };

            return new
            {
                success = true,
                deleted = targetPath
            };
        }

        private static object DeleteBatch(string items)
        {
            return BatchExecutor.Execute<BatchMaterialDeleteItem>(items, item =>
            {
                var target = item.path ?? item.materialPath;
                var result = DeleteSingle(target);
                if (SkillResultHelper.TryGetError(result, out _))
                    return WithTarget(result, target);
                return result;
            }, item => item.path ?? item.materialPath);
        }

        private class BatchMaterialDeleteItem
        {
            public string path { get; set; }
            public string materialPath { get; set; }
        }

        #endregion
    }
}

// Producer:Betsy
