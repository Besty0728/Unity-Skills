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

    }
}

// Producer:Betsy
