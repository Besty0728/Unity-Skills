using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Globalization;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class UIToolkitSkills
    {
        // ============================ File operations (internal / non-skill helpers) ============================

        private static object UitkFileWrite(string filePath, string savePath, string type, string content, string ussPath, bool? overwrite)
        {
            var targetPath = !string.IsNullOrEmpty(filePath) ? filePath : savePath;
            if (Validate.SafePath(targetPath, !string.IsNullOrEmpty(filePath) ? "filePath" : "savePath") is object pathErr)
                return pathErr;

            // Enforce .uss/.uxml extension BEFORE any directory is created so file_write can never write a .cs file.
            var extension = Path.GetExtension(targetPath);
            if (!string.Equals(extension, ".uss", System.StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".uxml", System.StringComparison.OrdinalIgnoreCase))
            {
                return new
                {
                    error = $"Invalid value '{targetPath}' for parameter '{(!string.IsNullOrEmpty(filePath) ? "filePath" : "savePath")}': this action writes UI Toolkit " +
                            $"markup, so the extension must be .uss or .uxml (got " +
                            $"'{(string.IsNullOrEmpty(extension) ? "no extension" : extension)}'). " +
                            "Use script (action='create') or uitoolkit (action='generate_script') for C# files.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = !string.IsNullOrEmpty(filePath) ? "filePath" : "savePath",
                    validValues = new[] { ".uss", ".uxml" },
                    relatedSkills = new[] { "script" },
                };
            }

            bool allowOverwrite = overwrite ?? (!string.IsNullOrEmpty(filePath) && string.IsNullOrEmpty(savePath));
            var inferredType = !string.IsNullOrWhiteSpace(type)
                ? type.Trim().ToLowerInvariant()
                : extension.TrimStart('.').ToLowerInvariant();

            if (inferredType != "uss" && inferredType != "uxml")
                return SkillParamUtil.InvalidValueError(type, "type", new[] { "uss", "uxml" });

            if (!allowOverwrite)
            {
                return inferredType == "uss"
                    ? UitkCreateUss(targetPath, content)
                    : UitkCreateUxml(targetPath, content, ussPath);
            }

            if (content == null)
            {
                if (inferredType == "uss")
                {
                    content = DefaultUss(Path.GetFileNameWithoutExtension(targetPath));
                }
                else
                {
                    string relUss = null;
                    if (!string.IsNullOrEmpty(ussPath))
                    {
                        var uxmlDir = Path.GetDirectoryName(targetPath)?.Replace('\\', '/') ?? "";
                        var ussDir = Path.GetDirectoryName(ussPath)?.Replace('\\', '/') ?? "";
                        relUss = (uxmlDir == ussDir) ? Path.GetFileName(ussPath) : ussPath;
                    }
                    content = relUss != null ? DefaultUxml(relUss) : DefaultUxml();
                }
            }

            return UitkWriteFile(targetPath, content);
        }

        public static object UitkCreateUss(string savePath, string content = null)
        {
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;
            if (File.Exists(savePath))
                return new { error = $"File already exists: {savePath}" };

            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var fileContent = content ?? DefaultUss(Path.GetFileNameWithoutExtension(savePath));
            File.WriteAllText(savePath, fileContent, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(savePath);

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(savePath);
            if (asset != null) WorkflowManager.SnapshotObject(asset, SnapshotType.Created);

            return new { success = true, path = savePath, lines = fileContent.Split('\n').Length };
        }

        public static object UitkCreateUxml(string savePath, string content = null, string ussPath = null)
        {
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;
            if (File.Exists(savePath))
                return new { error = $"File already exists: {savePath}" };

            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            string relUss = null;
            if (!string.IsNullOrEmpty(ussPath))
            {
                var uxmlDir = Path.GetDirectoryName(savePath)?.Replace('\\', '/') ?? "";
                var ussDir  = Path.GetDirectoryName(ussPath)?.Replace('\\', '/') ?? "";
                relUss = (uxmlDir == ussDir) ? Path.GetFileName(ussPath) : ussPath;
            }
            string fileContent = content ?? (relUss != null ? DefaultUxml(relUss) : DefaultUxml());
            File.WriteAllText(savePath, fileContent, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(savePath);

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(savePath);
            if (asset != null) WorkflowManager.SnapshotObject(asset, SnapshotType.Created);

            return new { success = true, path = savePath, lines = fileContent.Split('\n').Length };
        }

        public static object UitkReadFile(string filePath)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            return new
            {
                path = filePath,
                type = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant(),
                lines = content.Split('\n').Length,
                content
            };
        }

        public static object UitkWriteFile(string filePath, string content)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (Validate.Required(content, "content") is object contentErr) return contentErr;

            // The extension is a contract, not a formality. Reject any non-.uss/.uxml path before creating any directory.
            var extension = Path.GetExtension(filePath);
            if (!string.Equals(extension, ".uss", System.StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(extension, ".uxml", System.StringComparison.OrdinalIgnoreCase))
            {
                return new
                {
                    error = $"Invalid value '{filePath}' for parameter 'filePath': this skill writes UI Toolkit " +
                            $"markup, so the extension must be .uss or .uxml (got " +
                            $"'{(string.IsNullOrEmpty(extension) ? "no extension" : extension)}'). " +
                            "Use script (action='create') for C# files.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "filePath",
                    validValues = new[] { ".uss", ".uxml" },
                    relatedSkills = new[] { "script" },
                };
            }

            var dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            bool overwriting = File.Exists(filePath);
            if (overwriting)
            {
                var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
                if (existing != null) WorkflowManager.SnapshotObject(existing);
            }

            File.WriteAllText(filePath, content, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(filePath);

            // A newly-created file gets a Created snapshot (undo means delete), making it just as revertible as an overwrite.
            if (!overwriting)
            {
                var created = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
                if (created != null) WorkflowManager.SnapshotCreatedAsset(created);
            }

            return new { success = true, path = filePath, lines = content.Split('\n').Length };
        }

        public static object UitkDeleteFile(string filePath)
        {
            if (Validate.SafePath(filePath, "filePath", isDelete: true) is object pathErr) return pathErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            if (!WorkflowManager.DeleteAssetToTrash(filePath))
                return new { error = $"Failed to delete file: {filePath}" };
            return new { success = true, deleted = filePath };
        }

        public static object UitkFindFiles(string type = "all", string folder = null, string filter = null, int limit = 200)
        {
            var searchFolder = string.IsNullOrEmpty(folder) ? "Assets" : folder;
            var typeLower = type.ToLowerInvariant();
            var ussGuids = (typeLower == "uxml") ? new string[0] : AssetDatabase.FindAssets("t:StyleSheet", new[] { searchFolder });
            var uxmlGuids = (typeLower == "uss") ? new string[0] : AssetDatabase.FindAssets("t:VisualTreeAsset", new[] { searchFolder });

            var seen = new System.Collections.Generic.HashSet<string>();
            var filteredPaths = new System.Collections.Generic.List<string>();

            foreach (var g in ussGuids.Concat(uxmlGuids))
            {
                if (filteredPaths.Count >= limit) break;
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (!seen.Add(p)) continue;
                var ext = Path.GetExtension(p).TrimStart('.').ToLowerInvariant();
                if (typeLower == "uss" && ext != "uss") continue;
                if (typeLower == "uxml" && ext != "uxml") continue;
                if (ext != "uss" && ext != "uxml") continue;
                if (!string.IsNullOrEmpty(filter) && !p.Contains(filter)) continue;
                filteredPaths.Add(p);
            }

            filteredPaths.Sort();
            var files = filteredPaths.Select(p => new
            {
                path = p,
                type = Path.GetExtension(p).TrimStart('.').ToLowerInvariant(),
                name = Path.GetFileNameWithoutExtension(p)
            }).ToArray();

            return new { count = files.Length, files };
        }

        // ============================ Scene operations ============================

        public static object UitkCreateDocument(
            string name = "UIDocument",
            string uxmlPath = null,
            string panelSettingsPath = null,
            int sortOrder = 0,
            string parentName = null,
            int parentInstanceId = 0,
            string parentPath = null, string parentEntityId = null)
        {
            var go = new GameObject(name);

            if (!string.IsNullOrEmpty(parentName) || parentInstanceId != 0 || !string.IsNullOrEmpty(parentPath) || UnityObjectIdUtility.IsGivenEntityId(parentEntityId))
            {
                var parent = GameObjectFinder.Find(parentName, parentInstanceId, parentPath, entityId: parentEntityId);
                if (parent == null)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    return new { error = $"Parent not found: {parentName ?? parentPath ?? parentEntityId}" };
                }
                go.transform.SetParent(parent.transform, false);
            }

            var doc = go.AddComponent<UIDocument>();

            if (!string.IsNullOrEmpty(uxmlPath))
            {
                if (Validate.SafePath(uxmlPath, "uxmlPath") is object uxmlErr)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    return uxmlErr;
                }
                var vta = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(uxmlPath);
                if (vta == null)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    return new { error = $"VisualTreeAsset not found: {uxmlPath}" };
                }
                doc.visualTreeAsset = vta;
            }

            if (!string.IsNullOrEmpty(panelSettingsPath))
            {
                if (Validate.SafePath(panelSettingsPath, "panelSettingsPath") is object psErr)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    return psErr;
                }
                var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelSettingsPath);
                if (ps == null)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    return new { error = $"PanelSettings not found: {panelSettingsPath}" };
                }
                doc.panelSettings = ps;
            }

            doc.sortingOrder = sortOrder;
            Undo.RegisterCreatedObjectUndo(go, "Create UIDocument");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                hasUxml = doc.visualTreeAsset != null,
                hasPanelSettings = doc.panelSettings != null,
                sortOrder
            };
        }

        public static object UitkSetDocument(
            string name = null,
            int instanceId = 0,
            string path = null,
            string uxmlPath = null,
            string panelSettingsPath = null,
            int? sortOrder = null, string entityId = null)
        {
            var go = GameObjectFinder.Find(name, instanceId, path, entityId: entityId);
            if (go == null)
                return new { error = $"GameObject not found: {name ?? path ?? entityId}" };

            var doc = go.GetComponent<UIDocument>() ?? go.AddComponent<UIDocument>();
            Undo.RecordObject(doc, "Set UIDocument");

            if (!string.IsNullOrEmpty(uxmlPath))
            {
                if (Validate.SafePath(uxmlPath, "uxmlPath") is object uxmlErr) return uxmlErr;
                var vta = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(uxmlPath);
                if (vta == null) return new { error = $"VisualTreeAsset not found: {uxmlPath}" };
                doc.visualTreeAsset = vta;
            }

            if (!string.IsNullOrEmpty(panelSettingsPath))
            {
                if (Validate.SafePath(panelSettingsPath, "panelSettingsPath") is object psErr) return psErr;
                var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelSettingsPath);
                if (ps == null) return new { error = $"PanelSettings not found: {panelSettingsPath}" };
                doc.panelSettings = ps;
            }

            if (sortOrder.HasValue)
                doc.sortingOrder = sortOrder.Value;

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                visualTreeAsset = doc.visualTreeAsset != null ? AssetDatabase.GetAssetPath(doc.visualTreeAsset) : null,
                panelSettings = doc.panelSettings != null ? AssetDatabase.GetAssetPath(doc.panelSettings) : null,
                sortingOrder = doc.sortingOrder
            };
        }

        public static object UitkCreatePanelSettings(
            string savePath,
            string scaleMode = "ScaleWithScreenSize",
            int referenceResolutionX = 1920,
            int referenceResolutionY = 1080,
            string screenMatchMode = "MatchWidthOrHeight",
            string themeStyleSheetPath = null,
            // General properties
            string textSettingsPath = null,
            string targetTexturePath = null,
            int? targetDisplay = null,
            float? sortOrder = null,
            float? scale = null,
            float? match = null,
            float? referenceDpi = null,
            float? fallbackDpi = null,
            float? referenceSpritePixelsPerUnit = null,
            // Dynamic atlas
            int? dynamicAtlasMinSize = null,
            int? dynamicAtlasMaxSize = null,
            int? dynamicAtlasMaxSubTextureSize = null,
            string dynamicAtlasFilters = null,
            // Clear color
            bool? clearColor = null,
            float? colorClearR = null,
            float? colorClearG = null,
            float? colorClearB = null,
            float? colorClearA = null,
            bool? clearDepthStencil = null,
            // Unity 6+ exclusive (older versions reject these outright by parameter name — see TryResolvePanelSettingsArgs)
            string renderMode = null,
            bool? forceGammaRendering = null,
            string bindingLogLevel = null,
            string colliderUpdateMode = null,
            bool? colliderIsTrigger = null,
            int? vertexBudget = null,
            int? textureSlotCount = null)
        {
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;
            if (File.Exists(savePath))
                return new { error = $"File already exists: {savePath}" };

            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            // Resolved before the asset instance is created, so a rejected value leaves nothing behind.
            if (!SkillParamUtil.TryParseOptionalEnum<PanelScaleMode>(scaleMode, "scaleMode", out var parsedScale, out var scaleModeError))
                return scaleModeError;
            if (!SkillParamUtil.TryParseOptionalEnum<PanelScreenMatchMode>(screenMatchMode, "screenMatchMode", out var parsedMatch, out var screenMatchModeError))
                return screenMatchModeError;

            var settings = ScriptableObject.CreateInstance<PanelSettings>();

            var args = new PanelSettingsArgs
            {
                textSettingsPath = textSettingsPath, targetTexturePath = targetTexturePath,
                targetDisplay = targetDisplay, sortOrder = sortOrder, scale = scale, match = match,
                referenceDpi = referenceDpi, fallbackDpi = fallbackDpi, referenceSpritePixelsPerUnit = referenceSpritePixelsPerUnit,
                dynamicAtlasMinSize = dynamicAtlasMinSize, dynamicAtlasMaxSize = dynamicAtlasMaxSize,
                dynamicAtlasMaxSubTextureSize = dynamicAtlasMaxSubTextureSize, dynamicAtlasFilters = dynamicAtlasFilters,
                clearColor = clearColor, colorClearR = colorClearR, colorClearG = colorClearG,
                colorClearB = colorClearB, colorClearA = colorClearA, clearDepthStencil = clearDepthStencil,
                renderMode = renderMode, forceGammaRendering = forceGammaRendering, bindingLogLevel = bindingLogLevel,
                colliderUpdateMode = colliderUpdateMode, colliderIsTrigger = colliderIsTrigger,
                vertexBudget = vertexBudget, textureSlotCount = textureSlotCount
            };

            // This instance's only purpose is to let the resolver probe its serialized fields; nothing gets
            // written to it until every value is confirmed valid, and it's destroyed on rejection instead
            // of being left as an orphaned ScriptableObject that makes the GC log a warning.
            if (!TryResolvePanelSettingsArgs(settings, args, out var resolved, out var resolveErr))
            {
                Object.DestroyImmediate(settings);
                return resolveErr;
            }

            if (parsedScale.HasValue) settings.scaleMode = parsedScale.Value;

            settings.referenceResolution = new Vector2Int(referenceResolutionX, referenceResolutionY);

            if (parsedMatch.HasValue) settings.screenMatchMode = parsedMatch.Value;

            if (!string.IsNullOrEmpty(themeStyleSheetPath))
            {
                if (Validate.SafePath(themeStyleSheetPath, "themeStyleSheetPath") is object tssErr)
                {
                    Object.DestroyImmediate(settings);
                    return tssErr;
                }
                var tss = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(themeStyleSheetPath);
                if (tss != null) settings.themeStyleSheet = tss;
            }

            ApplyPanelSettings(settings, args, resolved);

            AssetDatabase.CreateAsset(settings, savePath);
            AssetDatabase.SaveAssets();
            WorkflowManager.SnapshotObject(settings, SnapshotType.Created);

            return new
            {
                success = true,
                path = savePath,
                scaleMode = settings.scaleMode.ToString(),
                referenceResolution = $"{referenceResolutionX}x{referenceResolutionY}",
                screenMatchMode = settings.screenMatchMode.ToString()
            };
        }

        public static object UitkGetPanelSettings(string assetPath)
        {
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(assetPath);
            if (settings == null)
                return new { error = $"PanelSettings not found: {assetPath}" };

            var atlas = settings.dynamicAtlasSettings;
            var cc = settings.colorClearValue;

#if UNITY_6000_0_OR_NEWER
            // renderMode, colliderUpdateMode, and colliderIsTrigger are all internal, and need to be read via SerializedObject.
            var so = new SerializedObject(settings);
            var rmProp = so.FindProperty("m_RenderMode");
            int rmVal = rmProp != null ? rmProp.intValue : 0;
            string renderModeStr = rmVal == 1 ? "WorldSpace" : "ScreenSpaceOverlay";
            var cuProp = so.FindProperty("m_ColliderUpdateMode");
            int cuVal = cuProp != null ? cuProp.intValue : 0;
            string colliderUpdateStr = cuVal == 2 ? "KeepExistingCollider" : cuVal == 1 ? "Match2DDocumentRect" : "Match3DBoundingBox";
            var ctProp = so.FindProperty("m_ColliderIsTrigger");
            bool colliderIsTriggerVal = ctProp != null ? ctProp.boolValue : true;

            return new
            {
                path = assetPath,
                scaleMode = settings.scaleMode.ToString(),
                referenceResolution = new { x = settings.referenceResolution.x, y = settings.referenceResolution.y },
                screenMatchMode = settings.screenMatchMode.ToString(),
                themeStyleSheet = settings.themeStyleSheet != null ? AssetDatabase.GetAssetPath(settings.themeStyleSheet) : null,
                textSettings = settings.textSettings != null ? AssetDatabase.GetAssetPath(settings.textSettings) : null,
                targetTexture = settings.targetTexture != null ? AssetDatabase.GetAssetPath(settings.targetTexture) : null,
                targetDisplay = settings.targetDisplay,
                sortingOrder = settings.sortingOrder,
                scale = settings.scale,
                match = settings.match,
                referenceDpi = settings.referenceDpi,
                fallbackDpi = settings.fallbackDpi,
                referenceSpritePixelsPerUnit = settings.referenceSpritePixelsPerUnit,
                dynamicAtlasSettings = new
                {
                    minAtlasSize = atlas.minAtlasSize,
                    maxAtlasSize = atlas.maxAtlasSize,
                    maxSubTextureSize = atlas.maxSubTextureSize,
                    activeFilters = atlas.activeFilters.ToString()
                },
                clearColor = settings.clearColor,
                colorClearValue = new { r = cc.r, g = cc.g, b = cc.b, a = cc.a },
                clearDepthStencil = settings.clearDepthStencil,
                // Unity 6+ properties (renderMode/collider* read via SerializedObject)
                renderMode = renderModeStr,
                forceGammaRendering = settings.forceGammaRendering,
                bindingLogLevel = settings.bindingLogLevel.ToString(),
                colliderUpdateMode = colliderUpdateStr,
                colliderIsTrigger = colliderIsTriggerVal,
#if UNITY_6000_3_OR_NEWER
                vertexBudget = settings.vertexBudget,
                textureSlotCount = (int)settings.textureSlotCount
#else
                vertexBudget = settings.vertexBudget
#endif
            };
#else
            return new
            {
                path = assetPath,
                scaleMode = settings.scaleMode.ToString(),
                referenceResolution = new { x = settings.referenceResolution.x, y = settings.referenceResolution.y },
                screenMatchMode = settings.screenMatchMode.ToString(),
                themeStyleSheet = settings.themeStyleSheet != null ? AssetDatabase.GetAssetPath(settings.themeStyleSheet) : null,
                textSettings = settings.textSettings != null ? AssetDatabase.GetAssetPath(settings.textSettings) : null,
                targetTexture = settings.targetTexture != null ? AssetDatabase.GetAssetPath(settings.targetTexture) : null,
                targetDisplay = settings.targetDisplay,
                sortingOrder = settings.sortingOrder,
                scale = settings.scale,
                match = settings.match,
                referenceDpi = settings.referenceDpi,
                fallbackDpi = settings.fallbackDpi,
                referenceSpritePixelsPerUnit = typeof(PanelSettings).GetProperty("referenceSpritePixelsPerUnit")?.GetValue(settings),
                dynamicAtlasSettings = new
                {
                    minAtlasSize = atlas.minAtlasSize,
                    maxAtlasSize = atlas.maxAtlasSize,
                    maxSubTextureSize = atlas.maxSubTextureSize,
                    activeFilters = atlas.activeFilters.ToString()
                },
                clearColor = settings.clearColor,
                colorClearValue = new { r = cc.r, g = cc.g, b = cc.b, a = cc.a },
                clearDepthStencil = settings.clearDepthStencil
            };
#endif
        }

        public static object UitkSetPanelSettings(
            string assetPath,
            string scaleMode = null,
            int? referenceResolutionX = null,
            int? referenceResolutionY = null,
            string screenMatchMode = null,
            string themeStyleSheetPath = null,
            string textSettingsPath = null,
            string targetTexturePath = null,
            int? targetDisplay = null,
            float? sortOrder = null,
            float? scale = null,
            float? match = null,
            float? referenceDpi = null,
            float? fallbackDpi = null,
            float? referenceSpritePixelsPerUnit = null,
            int? dynamicAtlasMinSize = null,
            int? dynamicAtlasMaxSize = null,
            int? dynamicAtlasMaxSubTextureSize = null,
            string dynamicAtlasFilters = null,
            bool? clearColor = null,
            float? colorClearR = null,
            float? colorClearG = null,
            float? colorClearB = null,
            float? colorClearA = null,
            bool? clearDepthStencil = null,
            string renderMode = null,
            bool? forceGammaRendering = null,
            string bindingLogLevel = null,
            string colliderUpdateMode = null,
            bool? colliderIsTrigger = null,
            int? vertexBudget = null,
            int? textureSlotCount = null)
        {
            if (Validate.SafePath(assetPath, "assetPath") is object pathErr) return pathErr;
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(assetPath);
            if (settings == null)
                return new { error = $"PanelSettings not found: {assetPath}" };

            // Every value-typed parameter in this call is resolved before Undo.RecordObject — two enums
            // here, plus the four handled by TryResolvePanelSettingsArgs inside the args block. If any of
            // them is invalid, the asset is never touched: bindingLogLevel used to be resolved deep inside
            // the apply flow, so by the time an invalid value returned an error, a dozen-plus fields had
            // already been written.
            if (!SkillParamUtil.TryParseOptionalEnum<PanelScaleMode>(scaleMode, "scaleMode", out var parsedScale, out var scaleModeError))
                return scaleModeError;
            if (!SkillParamUtil.TryParseOptionalEnum<PanelScreenMatchMode>(screenMatchMode, "screenMatchMode", out var parsedMatch, out var screenMatchModeError))
                return screenMatchModeError;

            var args = new PanelSettingsArgs
            {
                textSettingsPath = textSettingsPath, targetTexturePath = targetTexturePath,
                targetDisplay = targetDisplay, sortOrder = sortOrder, scale = scale, match = match,
                referenceDpi = referenceDpi, fallbackDpi = fallbackDpi, referenceSpritePixelsPerUnit = referenceSpritePixelsPerUnit,
                dynamicAtlasMinSize = dynamicAtlasMinSize, dynamicAtlasMaxSize = dynamicAtlasMaxSize,
                dynamicAtlasMaxSubTextureSize = dynamicAtlasMaxSubTextureSize, dynamicAtlasFilters = dynamicAtlasFilters,
                clearColor = clearColor, colorClearR = colorClearR, colorClearG = colorClearG,
                colorClearB = colorClearB, colorClearA = colorClearA, clearDepthStencil = clearDepthStencil,
                renderMode = renderMode, forceGammaRendering = forceGammaRendering, bindingLogLevel = bindingLogLevel,
                colliderUpdateMode = colliderUpdateMode, colliderIsTrigger = colliderIsTrigger,
                vertexBudget = vertexBudget, textureSlotCount = textureSlotCount
            };
            if (!TryResolvePanelSettingsArgs(settings, args, out var resolved, out var resolveErr))
                return resolveErr;

            // themeStyleSheetPath is the last point that can fail, and it fails before any write happens.
            ThemeStyleSheet themeStyleSheet = null;
            if (!string.IsNullOrEmpty(themeStyleSheetPath))
            {
                if (Validate.SafePath(themeStyleSheetPath, "themeStyleSheetPath") is object tssErr) return tssErr;
                themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(themeStyleSheetPath);
                if (themeStyleSheet == null) return new { error = $"ThemeStyleSheet not found: {themeStyleSheetPath}" };
            }

            Undo.RecordObject(settings, "Set PanelSettings");

            if (parsedScale.HasValue) settings.scaleMode = parsedScale.Value;

            if (referenceResolutionX.HasValue || referenceResolutionY.HasValue)
            {
                var cur = settings.referenceResolution;
                settings.referenceResolution = new Vector2Int(
                    referenceResolutionX ?? cur.x,
                    referenceResolutionY ?? cur.y);
            }

            if (parsedMatch.HasValue) settings.screenMatchMode = parsedMatch.Value;

            if (themeStyleSheet != null) settings.themeStyleSheet = themeStyleSheet;

            ApplyPanelSettings(settings, args, resolved);

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            WorkflowManager.SnapshotObject(settings);

            return new
            {
                success = true,
                path = assetPath,
                scaleMode = settings.scaleMode.ToString(),
                referenceResolution = $"{settings.referenceResolution.x}x{settings.referenceResolution.y}",
                screenMatchMode = settings.screenMatchMode.ToString()
            };
        }

        public static object UitkListDocuments()
        {
            var docs = FindHelper.FindAll<UIDocument>();
            var result = docs.Select(doc => new
            {
                name = doc.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(doc.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(doc.gameObject),
                visualTreeAsset = doc.visualTreeAsset != null ? AssetDatabase.GetAssetPath(doc.visualTreeAsset) : null,
                panelSettings = doc.panelSettings != null ? AssetDatabase.GetAssetPath(doc.panelSettings) : null,
                sortingOrder = doc.sortingOrder,
                active = doc.gameObject.activeInHierarchy
            }).ToArray();

            return new { count = result.Length, documents = result };
        }

        // ============================ Inspection ============================

        public static object UitkInspectUxml(string filePath, int depth = 5, bool includeAuthoringIds = false, int maxTemplateDepth = 3)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            try
            {
                var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
                var xdoc = XDocument.Parse(content);
                var hierarchy = ParseXmlNode(xdoc.Root, 0, depth);
                if (!includeAuthoringIds)
                    return new { path = filePath, hierarchy };

                var references = new System.Collections.Generic.List<object>();
                var unresolved = new System.Collections.Generic.List<string>();
                var visiting = new System.Collections.Generic.HashSet<string>();
                var collectErr = CollectAuthoringIds(filePath, new System.Collections.Generic.List<string>(),
                    0, maxTemplateDepth, references, unresolved, visiting);
                if (collectErr != null) return new { error = collectErr };

                return new
                {
                    path = filePath,
                    hierarchy,
                    authoringIdCount = references.Count,
                    references,
                    unresolvedTemplates = unresolved.Distinct().OrderBy(u => u).ToArray()
                };
            }
            catch (System.Exception ex)
            {
                return new { error = $"Failed to parse UXML: {ex.Message}" };
            }
        }
    }
}

// Producer:Betsy
