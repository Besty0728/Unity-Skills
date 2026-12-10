using UnityEngine;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine.Rendering;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Project info and configuration skills: detect render pipeline, read/write project settings, etc.
    /// </summary>
    public static class ProjectSkills
    {
        /// <summary>
        /// Registers a restorer for the project's Tags list, so project_add_tag can be rolled back via workflow undo/redo
        /// (undo removes the newly added entry by restoring the previous tag set). Runs on domain load.
        /// </summary>
        [InitializeOnLoadMethod]
        private static void RegisterSettingRestorers()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            WorkflowSettingRestorerRegistry.Register("project.tags",
                CaptureTags,
                ApplyTags);
            WorkflowSettingRestorerRegistry.Register("project.layers",
                CaptureLayers,
                ApplyLayers);
        }

        private static SerializedObject GetTagManager()
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
            return (assets != null && assets.Length > 0) ? new SerializedObject(assets[0]) : null;
        }

        private static string CaptureTags()
        {
            var tagManager = GetTagManager();
            var tagsProp = tagManager?.FindProperty("tags");
            var tags = new List<string>();
            if (tagsProp != null)
            {
                for (int i = 0; i < tagsProp.arraySize; i++)
                    tags.Add(tagsProp.GetArrayElementAtIndex(i).stringValue);
            }
            return Newtonsoft.Json.JsonConvert.SerializeObject(tags);
        }

        private static bool ApplyTags(string json)
        {
            var tags = Newtonsoft.Json.JsonConvert.DeserializeObject<List<string>>(json) ?? new List<string>();
            var tagManager = GetTagManager();
            var tagsProp = tagManager?.FindProperty("tags");
            if (tagsProp == null)
                return false;

            tagsProp.ClearArray();
            for (int i = 0; i < tags.Count; i++)
            {
                tagsProp.InsertArrayElementAtIndex(i);
                tagsProp.GetArrayElementAtIndex(i).stringValue = tags[i];
            }
            tagManager.ApplyModifiedProperties();
            return true;
        }

        private static string CaptureLayers()
        {
            var tagManager = GetTagManager();
            var layersProp = tagManager?.FindProperty("layers");
            var layers = new List<string>();
            if (layersProp != null)
            {
                for (int i = 0; i < layersProp.arraySize; i++)
                    layers.Add(layersProp.GetArrayElementAtIndex(i).stringValue);
            }
            return Newtonsoft.Json.JsonConvert.SerializeObject(layers);
        }

        private static bool ApplyLayers(string json)
        {
            var layers = Newtonsoft.Json.JsonConvert.DeserializeObject<List<string>>(json) ?? new List<string>();
            var tagManager = GetTagManager();
            var layersProp = tagManager?.FindProperty("layers");
            if (layersProp == null)
                return false;

            // The layer table is a fixed 32-slot array, so entries are restored by index rather than resized.
            for (int i = 0; i < layersProp.arraySize && i < layers.Count; i++)
                layersProp.GetArrayElementAtIndex(i).stringValue = layers[i];
            tagManager.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            return true;
        }

        /// <summary>Render pipeline type.</summary>
        public enum RenderPipelineType
        {
            BuiltIn,
            URP,
            HDRP,
            Custom
        }

        /// <summary>Detects the render pipeline currently used by the project.</summary>
        public static RenderPipelineType DetectRenderPipeline()
        {
            var currentRP = GraphicsSettings.currentRenderPipeline;
            
            if (currentRP == null)
                return RenderPipelineType.BuiltIn;
            
            var rpTypeName = currentRP.GetType().Name;
            
            if (rpTypeName.Contains("Universal") || rpTypeName.Contains("URP"))
                return RenderPipelineType.URP;
            
            if (rpTypeName.Contains("HDRender") || rpTypeName.Contains("HDRP"))
                return RenderPipelineType.HDRP;
            
            return RenderPipelineType.Custom;
        }

        /// <summary>Gets the recommended default shader for the current render pipeline.</summary>
        public static string GetDefaultShaderName()
        {
            var pipeline = DetectRenderPipeline();
            
            return pipeline switch
            {
                RenderPipelineType.URP => "Universal Render Pipeline/Lit",
                RenderPipelineType.HDRP => "HDRP/Lit",
                RenderPipelineType.BuiltIn => "Standard",
                _ => "Standard"
            };
        }

        /// <summary>Gets the recommended unlit shader for the current render pipeline.</summary>
        public static string GetUnlitShaderName()
        {
            var pipeline = DetectRenderPipeline();
            
            return pipeline switch
            {
                RenderPipelineType.URP => "Universal Render Pipeline/Unlit",
                RenderPipelineType.HDRP => "HDRP/Unlit",
                RenderPipelineType.BuiltIn => "Unlit/Color",
                _ => "Unlit/Color"
            };
        }

        /// <summary>Gets the correct color property name for the current render pipeline.</summary>
        public static string GetColorPropertyName()
        {
            var pipeline = DetectRenderPipeline();
            
            return pipeline switch
            {
                RenderPipelineType.URP => "_BaseColor",
                RenderPipelineType.HDRP => "_BaseColor",
                RenderPipelineType.BuiltIn => "_Color",
                _ => "_Color"
            };
        }

        /// <summary>Gets the correct main-texture property name for the current render pipeline.</summary>
        public static string GetMainTexturePropertyName()
        {
            var pipeline = DetectRenderPipeline();
            
            return pipeline switch
            {
                RenderPipelineType.URP => "_BaseMap",
                RenderPipelineType.HDRP => "_BaseColorMap",
                RenderPipelineType.BuiltIn => "_MainTex",
                _ => "_MainTex"
            };
        }

        [UnitySkill("project", "Read project, build, player and render settings, manage layers and tags, and start a player build.",
            Category = SkillCategory.Project, Operation = SkillOperation.Query | SkillOperation.Execute | SkillOperation.Create,
            Tags = new[] { "project", "settings", "build", "layer", "render" })]
        [SkillAction("info", "Get project information including render pipeline, Unity version, and settings",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "unityVersion", "productName", "renderPipeline", "recommendedShaders", "projectPath", "isPlaying" })]
        [SkillAction("render_pipeline", "Get current render pipeline type and recommended shaders",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "pipelineType", "pipelineName", "defaultShader", "unlitShader", "availableShaders" })]
        [SkillAction("list_shaders", "List all available shaders in the project",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "filter", "limit" }, Outputs = new[] { "count", "shaders" })]
        [SkillAction("build_settings", "Get build settings (platform, scenes)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "activeBuildTarget", "buildTargetGroup", "sceneCount", "scenes" })]
        [SkillAction("build_profile_list", "On Unity 6, list Build Profile assets and identify the active profile.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "profiles", "activeProfilePath" })]
        [SkillAction("build_profile_get", "On Unity 6, read a Build Profile by profilePath or inspect the active profile.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "profilePath" }, Outputs = new[] { "profile" })]
        [SkillAction("build_profile", "On Unity 6, activate or build a Build Profile. Activation may switch platform and reload the Editor. Use build_profile_list and build_profile_get for queries.",
            Operation = SkillOperation.Query | SkillOperation.Execute, MutatesAssets = true, MayTriggerReload = true,
            SupportsDryRun = false, RiskLevel = "high", LongRunning = true,
            Params = new[] { "mode", "profilePath", "outputPath", "overwrite" },
            Outputs = new[] { "profiles", "profile", "activeProfilePath", "jobId", "waitUrl" })]
        [SkillAction("build_player", "Build a standalone or mobile player asynchronously. Returns a jobId; poll /jobs/{id} or job:status for the BuildReport summary.",
            Operation = SkillOperation.Execute, MutatesAssets = true, SupportsDryRun = false, RiskLevel = "high",
            Params = new[] { "outputPath", "target", "scenes", "development", "overwrite" },
            Outputs = new[] { "jobId", "kind", "platform", "outputPath", "scenes", "waitUrl" })]
        [SkillAction("packages", "List installed UPM packages",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Outputs = new[] { "manifest" })]
        [SkillAction("layers", "Get all Layer definitions",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "count", "layers" })]
        [SkillAction("tags", "Get all Tag definitions",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "count", "tags" })]
        [SkillAction("add_tag", "Add a custom Tag",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, Params = new[] { "tagName" },
            RequiredParams = new[] { "tagName" }, Outputs = new[] { "tag" })]
        [SkillAction("add_layer", "Define a named Layer in Tags & Layers. layerName is required; index (8-31) picks the slot, otherwise the first empty user slot is used.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true,
            Params = new[] { "layerName", "index" }, RequiredParams = new[] { "layerName" },
            Outputs = new[] { "layer", "index" })]
        [SkillAction("player_settings", "Get Player Settings",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "productName", "companyName", "bundleVersion", "scriptingBackend", "apiCompatibility" })]
        public static object ManageProject(string action,
            string filter = null, int limit = 50, string outputPath = null, string target = null,
            string[] scenes = null, bool development = false, bool overwrite = false, string tagName = null,
            string layerName = null, int index = -1,
            [SkillParam("Build Profile mode: list, get, activate, or build.")] string mode = "list",
            [SkillParam("Path to a Build Profile asset. Get defaults to the active profile.")] string profilePath = null)
        {
            switch (action?.ToLowerInvariant())
            {
                case "info":
                    return ProjectGetInfo();
                case "render_pipeline":
                    return ProjectGetRenderPipeline();
                case "list_shaders":
                    return ProjectListShaders(filter, limit);
                case "build_settings":
                    return ProjectGetBuildSettings();
                case "build_profile_list":
                    return BuildProfileService.Dispatch("list", null, null, false);
                case "build_profile_get":
                    return BuildProfileService.Dispatch("get", profilePath, null, false);
                case "build_profile":
                    return BuildProfileService.Dispatch(mode, profilePath, outputPath, overwrite);
                case "build_player":
                    return BuildPlayer(outputPath, target, scenes, development, overwrite);
                case "packages":
                    return ProjectGetPackages();
                case "layers":
                    return ProjectGetLayers();
                case "tags":
                    return ProjectGetTags();
                case "add_tag":
                    return ProjectAddTag(tagName);
                case "add_layer":
                    return ProjectAddLayer(layerName, index);
                case "player_settings":
                    return ProjectGetPlayerSettings();
                default:
                    return new { error = $"Unknown project action: {action}." };
            }
        }

        public static object ProjectGetInfo()
        {
            var pipeline = DetectRenderPipeline();
            var currentRP = GraphicsSettings.currentRenderPipeline;
            
            return new
            {
                success = true,
                unityVersion = Application.unityVersion,
                productName = Application.productName,
                companyName = Application.companyName,
                platform = Application.platform.ToString(),
                renderPipeline = new
                {
                    type = pipeline.ToString(),
                    name = currentRP != null ? currentRP.name : "Built-in Render Pipeline",
                    assetType = currentRP != null ? currentRP.GetType().Name : null
                },
                recommendedShaders = new
                {
                    defaultLit = GetDefaultShaderName(),
                    unlit = GetUnlitShaderName(),
                    colorProperty = GetColorPropertyName(),
                    mainTextureProperty = GetMainTexturePropertyName()
                },
                projectPath = Application.dataPath,
                isPlaying = Application.isPlaying
            };
        }

        public static object ProjectGetRenderPipeline()
        {
            var pipeline = DetectRenderPipeline();
            var currentRP = GraphicsSettings.currentRenderPipeline;
            
            var availableShaders = new List<object>();
            
            string[] shadersToCheck = pipeline switch
            {
                RenderPipelineType.URP => new[] 
                {
                    "Universal Render Pipeline/Lit",
                    "Universal Render Pipeline/Simple Lit",
                    "Universal Render Pipeline/Unlit",
                    "Universal Render Pipeline/Particles/Lit",
                    "Universal Render Pipeline/Particles/Unlit"
                },
                RenderPipelineType.HDRP => new[]
                {
                    "HDRP/Lit",
                    "HDRP/Unlit",
                    "HDRP/LitTessellation"
                },
                _ => new[]
                {
                    "Standard",
                    "Standard (Specular setup)",
                    "Unlit/Color",
                    "Unlit/Texture",
                    "Mobile/Diffuse"
                }
            };
            
            foreach (var shaderName in shadersToCheck)
            {
                var shader = Shader.Find(shaderName);
                availableShaders.Add(new
                {
                    name = shaderName,
                    available = shader != null
                });
            }
            
            return new
            {
                success = true,
                pipelineType = pipeline.ToString(),
                pipelineName = currentRP != null ? currentRP.name : "Built-in Render Pipeline",
                defaultShader = GetDefaultShaderName(),
                unlitShader = GetUnlitShaderName(),
                colorProperty = GetColorPropertyName(),
                textureProperty = GetMainTexturePropertyName(),
                availableShaders = availableShaders
            };
        }

        public static object ProjectListShaders(string filter = null, int limit = 50)
        {
            var shaderNames = new List<string>();
            
            var guids = AssetDatabase.FindAssets("t:Shader");
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader != null)
                {
                    if (string.IsNullOrEmpty(filter) || shader.name.ToLower().Contains(filter.ToLower()))
                    {
                        shaderNames.Add(shader.name);
                    }
                }
            }
            
            var builtInShaders = new[]
            {
                "Standard", "Standard (Specular setup)",
                "Unlit/Color", "Unlit/Texture", "Unlit/Transparent",
                "Mobile/Diffuse", "Mobile/Bumped Diffuse",
                "Particles/Standard Unlit", "Particles/Standard Surface",
                "Skybox/6 Sided", "Skybox/Procedural",
                "Universal Render Pipeline/Lit",
                "Universal Render Pipeline/Simple Lit",
                "Universal Render Pipeline/Unlit",
                "HDRP/Lit", "HDRP/Unlit"
            };
            
            foreach (var shaderName in builtInShaders)
            {
                var shader = Shader.Find(shaderName);
                if (shader != null && !shaderNames.Contains(shaderName))
                {
                    if (string.IsNullOrEmpty(filter) || shaderName.ToLower().Contains(filter.ToLower()))
                    {
                        shaderNames.Add(shaderName);
                    }
                }
            }
            
            var sortedShaders = shaderNames.Distinct().OrderBy(s => s).Take(limit).ToList();
            
            return new
            {
                success = true,
                count = sortedShaders.Count,
                filter = filter,
                shaders = sortedShaders
            };
        }

        public static object ProjectGetBuildSettings()
        {
            var scenes = EditorBuildSettings.scenes.Select((s, i) => new { index = i, path = s.path, enabled = s.enabled }).ToArray();
            return new
            {
                success = true,
                activeBuildTarget = EditorUserBuildSettings.activeBuildTarget.ToString(),
                buildTargetGroup = EditorUserBuildSettings.selectedBuildTargetGroup.ToString(),
                sceneCount = scenes.Length,
                scenes
            };
        }

        public static object BuildPlayer(string outputPath = null, string target = null, string[] scenes = null,
            bool development = false, bool overwrite = false)
        {
            return BuildPlayerService.Start(outputPath, target, scenes, development, overwrite);
        }

        public static object ProjectGetPackages()
        {
            var manifestPath = "Packages/manifest.json";
            if (!File.Exists(manifestPath)) return new { error = "manifest.json not found" };
            var json = File.ReadAllText(manifestPath, System.Text.Encoding.UTF8);
            var manifest = Newtonsoft.Json.Linq.JObject.Parse(json);
            return new { success = true, manifest };
        }

        public static object ProjectGetLayers()
        {
            var layers = UnityEditorInternal.InternalEditorUtility.layers;
            return new { success = true, count = layers.Length, layers };
        }

        public static object ProjectGetTags()
        {
            var tags = UnityEditorInternal.InternalEditorUtility.tags;
            return new { success = true, count = tags.Length, tags };
        }

        public static object ProjectAddTag(string tagName)
        {
            if (Validate.Required(tagName, "tagName") is object err) return err;

            var tagManager = GetTagManager();
            if (tagManager == null)
                return new { error = "ProjectSettings/TagManager.asset could not be loaded." };
            var tagsProp = tagManager.FindProperty("tags");
            for (int i = 0; i < tagsProp.arraySize; i++)
            {
                if (tagsProp.GetArrayElementAtIndex(i).stringValue == tagName)
                    return new { error = $"Tag '{tagName}' already exists" };
            }

            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("project.tags", CaptureTags(), "Project: Tags");

            tagsProp.InsertArrayElementAtIndex(tagsProp.arraySize);
            tagsProp.GetArrayElementAtIndex(tagsProp.arraySize - 1).stringValue = tagName;
            tagManager.ApplyModifiedProperties();
            return new { success = true, tag = tagName };
        }

        private const int FirstUserLayerIndex = 8;
        private const int LastLayerIndex = 31;

        public static object ProjectAddLayer(string layerName, int index = -1)
        {
            if (Validate.Required(layerName, "layerName") is object err) return err;
            if (index != -1 && (index < FirstUserLayerIndex || index > LastLayerIndex))
                return LayerError($"Layer index {index} is outside the user range {FirstUserLayerIndex}-{LastLayerIndex}",
                    "Slots 0-7 are built-in; pass index 8-31, or omit index to use the first empty user slot.");

            var tagManager = GetTagManager();
            var layersProp = tagManager?.FindProperty("layers");
            if (layersProp == null)
                return new { error = "ProjectSettings/TagManager.asset could not be loaded." };

            for (int i = 0; i < layersProp.arraySize; i++)
            {
                if (layersProp.GetArrayElementAtIndex(i).stringValue == layerName)
                    return LayerError($"Layer '{layerName}' already exists at index {i}", "Choose a different layer name.");
            }

            int chosenIndex = index;
            if (chosenIndex == -1)
            {
                chosenIndex = FindFirstEmptyUserLayer(layersProp);
                if (chosenIndex == -1)
                    return LayerError($"No empty user layer slot in {FirstUserLayerIndex}-{LastLayerIndex}",
                        "Remove an unused user layer, then retry.");
            }
            else
            {
                var occupiedBy = layersProp.GetArrayElementAtIndex(chosenIndex).stringValue;
                if (!string.IsNullOrEmpty(occupiedBy))
                    return LayerError($"Layer index {chosenIndex} is already used by '{occupiedBy}'",
                        "Omit index to use the first empty user slot, or pass a free index.");
            }

            if (WorkflowManager.IsRecording)
                WorkflowManager.SnapshotSetting("project.layers", CaptureLayers(), "Project: Layers");

            layersProp.GetArrayElementAtIndex(chosenIndex).stringValue = layerName;
            tagManager.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            return new { success = true, layer = layerName, index = chosenIndex };
        }

        private static int FindFirstEmptyUserLayer(SerializedProperty layersProp)
        {
            for (int i = FirstUserLayerIndex; i <= LastLayerIndex && i < layersProp.arraySize; i++)
            {
                if (string.IsNullOrEmpty(layersProp.GetArrayElementAtIndex(i).stringValue))
                    return i;
            }
            return -1;
        }

        private static object LayerError(string message, string reason) => new
        {
            error = message,
            errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
            retryStrategy = SkillErrorResponse.RetryFixAndRetry,
            suggestedFixes = new[] { new { action = "fix_param", reason } }
        };

        public static object ProjectGetPlayerSettings()
        {
            return new
            {
                success = true,
                productName = PlayerSettings.productName,
                companyName = PlayerSettings.companyName,
                bundleVersion = PlayerSettings.bundleVersion,
                defaultScreenWidth = PlayerSettings.defaultScreenWidth,
                defaultScreenHeight = PlayerSettings.defaultScreenHeight,
                fullscreen = PlayerSettings.fullScreenMode.ToString(),
                apiCompatibility = PlayerSettings.GetApiCompatibilityLevel(NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup)).ToString(),
                scriptingBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.FromBuildTargetGroup(EditorUserBuildSettings.selectedBuildTargetGroup)).ToString()
            };
        }

    }
}

// Producer:Betsy
