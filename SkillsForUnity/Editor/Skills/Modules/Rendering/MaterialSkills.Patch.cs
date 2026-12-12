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
    public static partial class MaterialSkills
    {
        // ===== Action: patch =====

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
    }
}

// Producer:Betsy
