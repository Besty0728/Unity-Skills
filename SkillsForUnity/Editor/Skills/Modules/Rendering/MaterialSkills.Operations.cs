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

        // ===== End Action: patch =====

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
