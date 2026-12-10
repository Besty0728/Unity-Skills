using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Shader skill (<c>shader</c>, v3.5.0): create (Built-in/verbatim or URP Lit/Unlit),
    /// list (or exact find), info (properties and/or source), delete, compile_check, keywords,
    /// global_keywords, and variant_analysis.
    /// </summary>
    public static class ShaderSkills
    {
        private static readonly string[] ValidActions =
        {
            "create", "list", "info", "delete", "compile_check",
            "keywords", "global_keywords", "variant_analysis"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("shader",
            "Create, inspect, search, delete, and analyze shaders via action (create, list, info, delete, compile_check, keywords, global_keywords, variant_analysis).",
            Category = SkillCategory.Shader,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Analyze,
            Tags = new[] { "shader", "hlsl", "urp", "properties", "keywords", "variants", "compile" },
            Outputs = new[] { "shaderName", "path", "count", "shaders", "found", "name", "propertyCount", "properties", "lines", "content", "deleted", "hasErrors", "messageCount", "keywordCount", "keywords", "keyword", "enabled", "subshaderCount", "totalPasses" },
            TracksWorkflow = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a new .shader file: pass template as verbatim ShaderLab/HLSL source, pass urpType='Unlit'|'Lit' for a URP HLSL template, or omit both for a default Built-in unlit template.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "shaderName", "savePath", "template", "urpType" },
            RequiredParams = new[] { "shaderName", "savePath" },
            RequiresInput = new[] { "shaderName", "savePath" },
            Outputs = new[] { "shaderName", "path" })]
        [SkillAction("list",
            "List project .shader assets (optional filter, limit) or look up one shader by exact name via Shader.Find (searchName).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "filter", "searchName", "limit" },
            Outputs = new[] { "count", "shaders" })]
        [SkillAction("info",
            "Inspect a shader's properties (shaderNameOrPath) and/or read its source file (shaderPath or includeSource=true).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "shaderNameOrPath", "shaderPath", "includeSource", "includeProperties" },
            RequiresInput = new[] { "shaderNameOrPath|shaderPath" },
            Outputs = new[] { "path", "shaderName", "propertyCount", "properties", "lines", "content" })]
        [SkillAction("delete",
            "Delete a .shader asset file to trash with workflow rollback snapshot (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, RiskLevel = "high",
            Params = new[] { "shaderPath" },
            RequiredParams = new[] { "shaderPath" },
            RequiresInput = new[] { "shaderPath" },
            Outputs = new[] { "deleted" })]
        [SkillAction("compile_check",
            "Check a shader for compilation messages/errors (shaderNameOrPath is case-sensitive for shader names, e.g. 'Universal Render Pipeline/Lit').",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "shaderNameOrPath" },
            RequiredParams = new[] { "shaderNameOrPath" },
            RequiresInput = new[] { "shaderNameOrPath" },
            Outputs = new[] { "shaderName", "hasErrors", "messageCount" })]
        [SkillAction("keywords",
            "List the keyword space defined by a shader.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "shaderNameOrPath" },
            RequiredParams = new[] { "shaderNameOrPath" },
            RequiresInput = new[] { "shaderNameOrPath" },
            Outputs = new[] { "shaderName", "keywordCount", "keywords" })]
        [SkillAction("global_keywords",
            "Enable or disable a global shader keyword (keyword + enabled), check one keyword's state (keyword only), or list active global keywords (omit keyword).",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, RiskLevel = "low",
            Params = new[] { "keyword", "enabled" },
            Outputs = new[] { "success" })]
        [SkillAction("variant_analysis",
            "Inspect shader subshader and pass counts for variant/performance analysis.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "shaderNameOrPath" },
            RequiredParams = new[] { "shaderNameOrPath" },
            RequiresInput = new[] { "shaderNameOrPath" },
            Outputs = new[] { "shaderName", "subshaderCount", "totalPasses" })]
        public static object ManageShader(
            [SkillParam("Action to perform: create, list, info, delete, compile_check, keywords, global_keywords, or variant_analysis.")]
            string action,
            [SkillParam("Shader display name (e.g. 'Custom/MyShader') for create.")]
            string shaderName = null,
            [SkillParam("Destination .shader asset path under Assets/ for create.")]
            string savePath = null,
            [SkillParam("Full verbatim ShaderLab/HLSL source code for create (not a preset name; use urpType for URP presets).")]
            string template = null,
            [SkillParam("URP shader template preset for create when template is omitted: 'Unlit' or 'Lit'.")]
            string urpType = null,
            [SkillParam("Shader name (case-sensitive, e.g. 'Universal Render Pipeline/Lit') or .shader asset path.")]
            string shaderNameOrPath = null,
            [SkillParam("Project path to a .shader file (for info source read or delete).")]
            string shaderPath = null,
            [SkillParam("Exact shader name for Shader.Find lookup on action='list'.")]
            string searchName = null,
            [SkillParam("Substring filter on shader path for action='list'.")]
            string filter = null,
            [SkillParam("Max shaders returned by list (default 100).")]
            int limit = 100,
            [SkillParam("Include raw UTF-8 shader source code in action='info' when a file path is available.")]
            bool includeSource = false,
            [SkillParam("Include shader property declarations in action='info' (default true).")]
            bool includeProperties = true,
            [SkillParam("Global shader keyword name for action='global_keywords'.")]
            string keyword = null,
            [SkillParam("True to enable or false to disable the global shader keyword (omit to query).")]
            bool? enabled = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return CreateShader(shaderName, savePath, template, urpType);
                case "list":
                    return ListOrFindShaders(filter, searchName, limit);
                case "info":
                    return GetShaderInfo(shaderNameOrPath, shaderPath, includeSource, includeProperties);
                case "delete":
                    return DeleteShader(shaderPath ?? shaderNameOrPath);
                case "compile_check":
                    return CheckErrors(shaderNameOrPath ?? shaderPath);
                case "keywords":
                    return GetKeywords(shaderNameOrPath ?? shaderPath);
                case "global_keywords":
                    return ManageGlobalKeywords(keyword, enabled);
                case "variant_analysis":
                    return GetVariantAnalysis(shaderNameOrPath ?? shaderPath);
                default:
                    return new
                    {
                        error = $"Unknown shader action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
        }

        #endregion

        #region Action Implementations

        private static object CreateShader(string shaderName, string savePath, string template, string urpType)
        {
            if (Validate.Required(shaderName, "shaderName") is object err) return err;
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;

            bool useUrpPreset = string.IsNullOrEmpty(template) && !string.IsNullOrEmpty(urpType);
            if (useUrpPreset &&
                !string.Equals(urpType, "Unlit", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(urpType, "Lit", StringComparison.OrdinalIgnoreCase))
            {
                return SkillParamUtil.InvalidValueError(urpType, "urpType", new[] { "Unlit", "Lit" });
            }

            if (File.Exists(savePath))
                return new { error = $"File already exists: {savePath}" };

            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string content;
            if (!string.IsNullOrEmpty(template))
                content = template;
            else if (useUrpPreset)
                content = BuildUrpTemplate(shaderName, urpType);
            else
                content = BuildBuiltinTemplate(shaderName);

            File.WriteAllText(savePath, content, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(savePath);

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(savePath);
            if (asset != null) WorkflowManager.SnapshotCreatedAsset(asset);

            if (useUrpPreset)
                return new { success = true, shaderName, path = savePath, type = urpType };

            return new { success = true, shaderName, path = savePath };
        }

        private static object ListOrFindShaders(string filter, string searchName, int limit)
        {
            if (!string.IsNullOrWhiteSpace(searchName))
            {
                var shader = Shader.Find(searchName);
                if (shader == null)
                    return new { error = $"Shader not found: {searchName}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

                var assetPath = AssetDatabase.GetAssetPath(shader);
                var resolvedPath = string.IsNullOrEmpty(assetPath) ? "(built-in)" : assetPath;
                return new
                {
                    success = true,
                    found = true,
                    name = shader.name,
                    path = resolvedPath,
                    count = 1,
                    shaders = new[]
                    {
                        new { path = resolvedPath, name = shader.name, propertyCount = shader.GetPropertyCount() }
                    }
                };
            }

            if (limit < 1)
                return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };

            var guids = AssetDatabase.FindAssets("t:Shader");
            var shaders = guids
                .Select(g => AssetDatabase.GUIDToAssetPath(g))
                .Where(p => string.IsNullOrEmpty(filter) || p.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                .Take(limit)
                .Select(p =>
                {
                    var shader = AssetDatabase.LoadAssetAtPath<Shader>(p);
                    return new
                    {
                        path = p,
                        name = shader?.name,
                        propertyCount = shader != null ? shader.GetPropertyCount() : 0
                    };
                })
                .ToArray();

            return new { success = true, count = shaders.Length, shaders };
        }

        private static object GetShaderInfo(string shaderNameOrPath, string shaderPath, bool includeSource, bool includeProperties)
        {
            var target = !string.IsNullOrWhiteSpace(shaderNameOrPath) ? shaderNameOrPath : shaderPath;
            if (Validate.Required(target, "shaderNameOrPath") is object reqErr) return reqErr;

            bool wantSource = includeSource || !string.IsNullOrWhiteSpace(shaderPath);
            string resolvedDiskPath = !string.IsNullOrWhiteSpace(shaderPath)
                ? shaderPath
                : (target.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) ? target : null);

            var shader = FindShaderByNameOrPath(target);
            if (shader != null && string.IsNullOrEmpty(resolvedDiskPath))
            {
                var p = AssetDatabase.GetAssetPath(shader);
                if (!string.IsNullOrEmpty(p) && File.Exists(p))
                    resolvedDiskPath = p;
            }

            if (wantSource && !string.IsNullOrEmpty(resolvedDiskPath))
            {
                if (Validate.SafePath(resolvedDiskPath, "shaderPath") is object pathErr) return pathErr;
            }

            if (shader == null && !(wantSource && !string.IsNullOrEmpty(resolvedDiskPath) && File.Exists(resolvedDiskPath)))
                return new { error = $"Shader not found: {target}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var result = new Dictionary<string, object>
            {
                ["success"] = true,
                ["path"] = !string.IsNullOrEmpty(resolvedDiskPath) ? resolvedDiskPath : "(built-in)"
            };

            if (shader != null)
            {
                result["shaderName"] = shader.name;
                if (includeProperties)
                {
                    var propCount = shader.GetPropertyCount();
                    var properties = Enumerable.Range(0, propCount)
                        .Select(i => new
                        {
                            name = shader.GetPropertyName(i),
                            type = shader.GetPropertyType(i).ToString(),
                            description = shader.GetPropertyDescription(i)
                        })
                        .ToArray();
                    result["propertyCount"] = propCount;
                    result["properties"] = properties;
                }
            }

            if (wantSource && !string.IsNullOrEmpty(resolvedDiskPath) && File.Exists(resolvedDiskPath))
            {
                var content = File.ReadAllText(resolvedDiskPath, Encoding.UTF8);
                result["lines"] = content.Split('\n').Length;
                result["content"] = content;
            }

            return result;
        }

        private static object DeleteShader(string shaderPath)
        {
            if (Validate.Required(shaderPath, "shaderPath") is object reqErr) return reqErr;
            if (Validate.SafePath(shaderPath, "shaderPath", isDelete: true) is object pathErr) return pathErr;
            if (!File.Exists(shaderPath))
                return new { error = $"Shader not found: {shaderPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            if (!WorkflowManager.DeleteAssetToTrash(shaderPath))
                return new { error = $"Failed to delete shader: {shaderPath}" };

            return new { success = true, deleted = shaderPath };
        }

        private static object CheckErrors(string shaderNameOrPath)
        {
            if (Validate.Required(shaderNameOrPath, "shaderNameOrPath") is object reqErr) return reqErr;
            var shader = FindShaderByNameOrPath(shaderNameOrPath);
            if (shader == null)
                return new { error = $"Shader not found: {shaderNameOrPath}. Names are case-sensitive and path-like, e.g. 'Universal Render Pipeline/Lit'.", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            int msgCount = ShaderUtil.GetShaderMessageCount(shader);
            return new { success = true, shaderName = shader.name, hasErrors = msgCount > 0, messageCount = msgCount };
        }

        private static object GetKeywords(string shaderNameOrPath)
        {
            if (Validate.Required(shaderNameOrPath, "shaderNameOrPath") is object reqErr) return reqErr;
            var shader = FindShaderByNameOrPath(shaderNameOrPath);
            if (shader == null)
                return new { error = $"Shader not found: {shaderNameOrPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var keywords = shader.keywordSpace.keywords
                .Select(k => new { name = k.name, type = k.type.ToString() })
                .ToArray();
            return new { success = true, shaderName = shader.name, keywordCount = keywords.Length, keywords };
        }

        private static object ManageGlobalKeywords(string keyword, bool? enabled)
        {
            if (string.IsNullOrWhiteSpace(keyword))
            {
                var enabledGlobals = Shader.enabledGlobalKeywords.Select(k => k.name).ToArray();
                return new { success = true, keywordCount = enabledGlobals.Length, keywords = enabledGlobals };
            }

            if (enabled.HasValue)
            {
                if (enabled.Value) Shader.EnableKeyword(keyword);
                else Shader.DisableKeyword(keyword);
                return new { success = true, keyword, enabled = enabled.Value };
            }

            return new { success = true, keyword, enabled = Shader.IsKeywordEnabled(keyword) };
        }

        private static object GetVariantAnalysis(string shaderNameOrPath)
        {
            if (Validate.Required(shaderNameOrPath, "shaderNameOrPath") is object reqErr) return reqErr;
            var shader = FindShaderByNameOrPath(shaderNameOrPath);
            if (shader == null)
                return new { error = $"Shader not found: {shaderNameOrPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var data = ShaderUtil.GetShaderData(shader);
            int totalPasses = 0;
            int subshaderCount = data.SubshaderCount;
            for (int s = 0; s < subshaderCount; s++)
            {
                var sub = data.GetSubshader(s);
                totalPasses += sub.PassCount;
            }
            return new { success = true, shaderName = shader.name, subshaderCount, totalPasses };
        }

        #endregion

        #region Helpers & Templates

        private static Shader FindShaderByNameOrPath(string shaderNameOrPath)
        {
            if (string.IsNullOrEmpty(shaderNameOrPath)) return null;
            Shader shader = null;
            if (shaderNameOrPath.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
                shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderNameOrPath);
            if (shader == null)
                shader = Shader.Find(shaderNameOrPath);
            return shader;
        }

        private static string BuildBuiltinTemplate(string shaderName) => $@"Shader ""{shaderName}""
{{
    Properties
    {{
        _MainTex (""Texture"", 2D) = ""white"" {{}}
        _Color (""Color"", Color) = (1,1,1,1)
    }}
    SubShader
    {{
        Tags {{ ""RenderType""=""Opaque"" }}
        LOD 100

        Pass
        {{
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include ""UnityCG.cginc""

            struct appdata
            {{
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            }};

            struct v2f
            {{
                float2 uv : TEXCOORD0;
                float4 vertex : SV_POSITION;
            }};

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;

            v2f vert (appdata v)
            {{
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }}

            fixed4 frag (v2f i) : SV_Target
            {{
                fixed4 col = tex2D(_MainTex, i.uv) * _Color;
                return col;
            }}
            ENDCG
        }}
    }}
}}
";

        private static string BuildUrpTemplate(string shaderName, string type)
        {
            return string.Equals(type, "lit", StringComparison.OrdinalIgnoreCase)
                ? $@"Shader ""{shaderName}""
{{
    Properties
    {{
        _BaseMap (""Base Map"", 2D) = ""white"" {{}}
        _BaseColor (""Base Color"", Color) = (1,1,1,1)
    }}
    SubShader
    {{
        Tags {{ ""RenderType""=""Opaque"" ""RenderPipeline""=""UniversalPipeline"" }}
        Pass
        {{
            Name ""ForwardLit""
            Tags {{ ""LightMode""=""UniversalForward"" }}
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl""
            struct Attributes {{ float4 positionOS : POSITION; float2 uv : TEXCOORD0; float3 normalOS : NORMAL; }};
            struct Varyings {{ float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalWS : TEXCOORD1; }};
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial) float4 _BaseMap_ST; half4 _BaseColor; CBUFFER_END
            Varyings vert(Attributes IN) {{ Varyings OUT; OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz); OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap); OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS); return OUT; }}
            half4 frag(Varyings IN) : SV_Target {{ half4 col = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor; return col; }}
            ENDHLSL
        }}
    }}
}}"
                : $@"Shader ""{shaderName}""
{{
    Properties
    {{
        _BaseMap (""Base Map"", 2D) = ""white"" {{}}
        _BaseColor (""Base Color"", Color) = (1,1,1,1)
    }}
    SubShader
    {{
        Tags {{ ""RenderType""=""Opaque"" ""RenderPipeline""=""UniversalPipeline"" }}
        Pass
        {{
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            struct Attributes {{ float4 positionOS : POSITION; float2 uv : TEXCOORD0; }};
            struct Varyings {{ float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; }};
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial) float4 _BaseMap_ST; half4 _BaseColor; CBUFFER_END
            Varyings vert(Attributes IN) {{ Varyings OUT; OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz); OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap); return OUT; }}
            half4 frag(Varyings IN) : SV_Target {{ return SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv) * _BaseColor; }}
            ENDHLSL
        }}
    }}
}}";
        }

        #endregion
    }
}

// Producer:Betsy
