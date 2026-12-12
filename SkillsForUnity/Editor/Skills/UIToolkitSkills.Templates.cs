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
        // ============================ Templates ============================

        public static object UitkCreateFromTemplate(string template, string savePath, string name = null)
        {
            if (Validate.Required(template, "template") is object tErr) return tErr;
            if (Validate.SafePath(savePath, "savePath") is object pErr) return pErr;
            if (!TemplateNames.Contains(template.Trim().ToLowerInvariant()))
                return SkillParamUtil.InvalidValueError(template, "template", TemplateNames);

            var dir = savePath.TrimEnd('/', '\\');
            var uiName = !string.IsNullOrEmpty(name)
                ? name
                : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(template.ToLower());

            var ussFilePath = $"{dir}/{uiName}.uss";
            var uxmlFilePath = $"{dir}/{uiName}.uxml";

            if (File.Exists(ussFilePath) || File.Exists(uxmlFilePath))
                return new { error = $"Files already exist at {dir}/{uiName}.[uss|uxml]" };

            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            GetTemplateContent(template.Trim().ToLowerInvariant(), uiName, $"{uiName}.uss", out var ussContent, out var uxmlContent);

            File.WriteAllText(ussFilePath, ussContent, SkillsCommon.Utf8NoBom);
            File.WriteAllText(uxmlFilePath, uxmlContent, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(ussFilePath);
            AssetDatabase.ImportAsset(uxmlFilePath);

            var ussAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ussFilePath);
            var uxmlAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(uxmlFilePath);
            if (ussAsset != null) WorkflowManager.SnapshotObject(ussAsset, SnapshotType.Created);
            if (uxmlAsset != null) WorkflowManager.SnapshotObject(uxmlAsset, SnapshotType.Created);

            return new { success = true, template, ussPath = ussFilePath, uxmlPath = uxmlFilePath, name = uiName };
        }

        // ============================ Batch ============================

        public static object UitkCreateBatch(string items)
        {
            return BatchExecutor.Execute<UitkFileItem>(
                items,
                item =>
                {
                    var targetPath = !string.IsNullOrEmpty(item.filePath) ? item.filePath : item.savePath;
                    if (string.IsNullOrEmpty(targetPath))
                        return new { error = "savePath or filePath is required" };
                    var ext = Path.GetExtension(targetPath);
                    var resolvedType = !string.IsNullOrWhiteSpace(item.type)
                        ? item.type.Trim().ToLowerInvariant()
                        : ext.TrimStart('.').ToLowerInvariant();
                    if (string.IsNullOrEmpty(resolvedType))
                        return new { error = "type is required ('uss' or 'uxml')" };

                    return UitkFileWrite(item.filePath, item.savePath, resolvedType, item.content, item.ussPath, item.overwrite);
                },
                item => item.filePath ?? item.savePath,
                AssetDatabase.StartAssetEditing,
                AssetDatabase.StopAssetEditing
            );
        }

        // ============================ PanelSettings helpers ============================

        // PanelSettings.renderMode and .colliderUpdateMode are internal, writable only as numeric values via SerializedObject.
        // The enums below mirror the serialized ordering; the point of having them is to turn the accepted
        // vocabulary into a genuine enum: that lets SkillParamUtil reject invalid values and list candidates,
        // instead of falling through an old string.Equals chain into a silent no-op.
        private enum PanelRenderModeOption
        {
            ScreenSpaceOverlay = 0,
            WorldSpace = 1,
        }

        private enum ColliderUpdateModeOption
        {
            Match3DBoundingBox = 0,
            Match2DDocumentRect = 1,
            KeepExistingCollider = 2,
        }

        /// <summary>
        /// A comma-separated flag list, plus the "Everything" alias that the enum itself doesn't declare.
        /// Every segment must parse successfully: the old code would OR in whatever parsed and drop the
        /// rest, so one misspelled flag in the list would silently produce a narrower filter set than the
        /// caller asked for.
        ///
        /// <para>Here, blank means "not supplied", which is the one semantic
        /// <see cref="SkillParamUtil.TryParseFlagsParam{TEnum}"/> can't express on its own (it treats blank
        /// as a missing required parameter); everything past that check is still the shared implementation,
        /// so this also gets the same mask validation that keeps "999" out of activeFilters.</para>
        /// </summary>
        private static bool TryParseDynamicAtlasFilters(string filters, out DynamicAtlasFilters result, out object error)
        {
            result = DynamicAtlasFilters.None;
            error = null;
            if (string.IsNullOrWhiteSpace(filters)) return true;

            return SkillParamUtil.TryParseFlagsParam<DynamicAtlasFilters>(
                filters, "dynamicAtlasFilters", out result, out error);
        }

        private struct PanelSettingsArgs
        {
            public string textSettingsPath;
            public string targetTexturePath;
            public int? targetDisplay;
            public float? sortOrder;
            public float? scale;
            public float? match;
            public float? referenceDpi;
            public float? fallbackDpi;
            public float? referenceSpritePixelsPerUnit;
            public int? dynamicAtlasMinSize;
            public int? dynamicAtlasMaxSize;
            public int? dynamicAtlasMaxSubTextureSize;
            public string dynamicAtlasFilters;
            public bool? clearColor;
            public float? colorClearR;
            public float? colorClearG;
            public float? colorClearB;
            public float? colorClearA;
            public bool? clearDepthStencil;
            public string renderMode;
            public bool? forceGammaRendering;
            public string bindingLogLevel;
            public string colliderUpdateMode;
            public bool? colliderIsTrigger;
            public int? vertexBudget;
            public int? textureSlotCount;
        }

        /// <summary>
        /// Everything <see cref="ApplyPanelSettings"/> needs pre-validated, guaranteeing that no field in
        /// <see cref="PanelSettingsArgs"/> gets resolved only after the write has already landed.
        /// </summary>
        private struct PanelSettingsResolved
        {
            public DynamicAtlasFilters atlasFilters;
            public PanelRenderModeOption? renderMode;
            public ColliderUpdateModeOption? colliderUpdateMode;
            public PanelTextSettings textSettings;
            public RenderTexture targetTexture;
#if UNITY_6000_0_OR_NEWER
            public UnityEngine.UIElements.BindingLogLevel? bindingLogLevel;
#endif
        }

        /// <summary>
        /// Resolves every value-typed parameter, and rejects any that the current Unity version can't
        /// honor, before the caller writes anything at all.
        ///
        /// <para>This split fixes a real half-write that used to happen. bindingLogLevel used to be
        /// resolved roughly three-quarters of the way through the apply flow, meaning an invalid value
        /// wasn't reported until scaleMode, referenceResolution, screenMatchMode, themeStyleSheet, and a
        /// dozen-plus numeric properties had already been committed to the asset — the caller got an error
        /// and a half-modified PanelSettings. Moving those two "no serialized field" checks up front is for
        /// the same reason.</para>
        ///
        /// <para><paramref name="settings"/> is only ever read (via SerializedObject), to confirm that
        /// internal fields exist; pass the instance in before writing to it.</para>
        /// </summary>
        private static bool TryResolvePanelSettingsArgs(PanelSettings settings, in PanelSettingsArgs a,
            out PanelSettingsResolved resolved, out object error)
        {
            resolved = default(PanelSettingsResolved);
            error = null;

            // --- Version gate. These parameters exist in the method signature on every Unity version, but
            // the properties behind them don't all exist, so on an older editor a value used to be accepted
            // and then discarded — exactly the kind of silent data loss the enum rejection mechanism guards against. ---
#if !UNITY_6000_0_OR_NEWER
            var needsUnity6 =
                !string.IsNullOrEmpty(a.renderMode) ? "renderMode" :
                a.forceGammaRendering.HasValue ? "forceGammaRendering" :
                !string.IsNullOrEmpty(a.bindingLogLevel) ? "bindingLogLevel" :
                !string.IsNullOrEmpty(a.colliderUpdateMode) ? "colliderUpdateMode" :
                a.colliderIsTrigger.HasValue ? "colliderIsTrigger" :
                a.vertexBudget.HasValue ? "vertexBudget" :
                a.textureSlotCount.HasValue ? "textureSlotCount" : null;
            if (needsUnity6 != null)
            {
                error = UnsupportedInThisUnityVersion(needsUnity6, "Unity 6.0");
                return false;
            }
#elif !UNITY_6000_3_OR_NEWER
            if (a.textureSlotCount.HasValue)
            {
                error = UnsupportedInThisUnityVersion("textureSlotCount", "Unity 6000.3");
                return false;
            }
#endif

            // --- Value-typed parameters that used to be silently discarded ---
            if (!TryParseDynamicAtlasFilters(a.dynamicAtlasFilters, out resolved.atlasFilters, out error))
                return false;
            if (!SkillParamUtil.TryParseOptionalEnum<PanelRenderModeOption>(a.renderMode, "renderMode", out resolved.renderMode, out error))
                return false;
            if (!SkillParamUtil.TryParseOptionalEnum<ColliderUpdateModeOption>(a.colliderUpdateMode, "colliderUpdateMode", out resolved.colliderUpdateMode, out error))
                return false;

            // --- Asset references. Loaded here rather than in the apply flow, so a misspelled path also can't land mid-write. ---
            if (!string.IsNullOrEmpty(a.textSettingsPath))
            {
                if (Validate.SafePath(a.textSettingsPath, "textSettingsPath") is object tsErr)
                {
                    error = tsErr;
                    return false;
                }
                resolved.textSettings = AssetDatabase.LoadAssetAtPath<PanelTextSettings>(a.textSettingsPath);
                if (resolved.textSettings == null)
                {
                    error = new { error = $"PanelTextSettings not found: {a.textSettingsPath}" };
                    return false;
                }
            }

            if (!string.IsNullOrEmpty(a.targetTexturePath))
            {
                if (Validate.SafePath(a.targetTexturePath, "targetTexturePath") is object ttErr)
                {
                    error = ttErr;
                    return false;
                }
                resolved.targetTexture = AssetDatabase.LoadAssetAtPath<RenderTexture>(a.targetTexturePath);
                if (resolved.targetTexture == null)
                {
                    error = new { error = $"RenderTexture not found: {a.targetTexturePath}" };
                    return false;
                }
            }

#if UNITY_6000_0_OR_NEWER
            if (!SkillParamUtil.TryParseOptionalEnum<UnityEngine.UIElements.BindingLogLevel>(
                    a.bindingLogLevel, "bindingLogLevel", out resolved.bindingLogLevel, out error))
                return false;

            // renderMode and colliderUpdateMode are internal properties, accessible only via their
            // serialized fields. Whether these fields exist depends on the Unity version, not on the value
            // itself, so it's judged here rather than left to happen mid-write.
            if (resolved.renderMode.HasValue || resolved.colliderUpdateMode.HasValue)
            {
                var probe = new SerializedObject(settings);
                if (resolved.renderMode.HasValue && probe.FindProperty("m_RenderMode") == null)
                {
                    error = new { error = "Cannot set renderMode: PanelSettings has no serialized m_RenderMode field in this Unity version." };
                    return false;
                }
                if (resolved.colliderUpdateMode.HasValue && probe.FindProperty("m_ColliderUpdateMode") == null)
                {
                    error = new { error = "Cannot set colliderUpdateMode: PanelSettings has no serialized m_ColliderUpdateMode field in this Unity version." };
                    return false;
                }
            }
#endif

            return true;
        }

        /// <summary>
        /// The caller passed a parameter that has no backing property on the current editor. Reports it as
        /// SEMANTIC_INVALID and names the parameter, making the fix unambiguously "remove this one
        /// parameter" rather than something to guess at.
        /// </summary>
        private static object UnsupportedInThisUnityVersion(string paramName, string minimumVersion)
        {
            return new
            {
                error = $"Invalid value for parameter '{paramName}': it requires {minimumVersion} or newer, " +
                        $"and this editor is {Application.unityVersion}. Omit the parameter.",
                errorCode = SkillParamUtil.SemanticInvalidCode,
                parameter = paramName,
            };
        }

        /// <summary>
        /// The shared writer for PanelSettings' extended properties (used by both create and set). Every
        /// value it writes has already been validated by <see cref="TryResolvePanelSettingsArgs"/>, and the
        /// caller must run that validation before the first write — that's both why this method can never
        /// fail, and why this skill can no longer "report an error while the asset is half-modified."
        /// </summary>
        private static void ApplyPanelSettings(PanelSettings settings, in PanelSettingsArgs a, in PanelSettingsResolved r)
        {
            // --- Asset references ---
            if (r.textSettings != null)  settings.textSettings = r.textSettings;
            if (r.targetTexture != null) settings.targetTexture = r.targetTexture;

            // --- Numeric properties ---
            if (a.targetDisplay.HasValue)  settings.targetDisplay = a.targetDisplay.Value;
            if (a.sortOrder.HasValue)      settings.sortingOrder = a.sortOrder.Value;
            if (a.scale.HasValue)          settings.scale = a.scale.Value;
            if (a.match.HasValue)          settings.match = a.match.Value;
            if (a.referenceDpi.HasValue)   settings.referenceDpi = a.referenceDpi.Value;
            if (a.fallbackDpi.HasValue)    settings.fallbackDpi = a.fallbackDpi.Value;
            if (a.referenceSpritePixelsPerUnit.HasValue)
            {
                var rsppu = typeof(PanelSettings).GetProperty("referenceSpritePixelsPerUnit");
                rsppu?.SetValue(settings, a.referenceSpritePixelsPerUnit.Value);
            }

            // --- Dynamic atlas settings (a struct: read -> modify -> write back) ---
            if (a.dynamicAtlasMinSize.HasValue || a.dynamicAtlasMaxSize.HasValue ||
                a.dynamicAtlasMaxSubTextureSize.HasValue || !string.IsNullOrEmpty(a.dynamicAtlasFilters))
            {
                var atlas = settings.dynamicAtlasSettings;
                if (a.dynamicAtlasMinSize.HasValue)        atlas.minAtlasSize = a.dynamicAtlasMinSize.Value;
                if (a.dynamicAtlasMaxSize.HasValue)        atlas.maxAtlasSize = a.dynamicAtlasMaxSize.Value;
                if (a.dynamicAtlasMaxSubTextureSize.HasValue) atlas.maxSubTextureSize = a.dynamicAtlasMaxSubTextureSize.Value;
                if (!string.IsNullOrEmpty(a.dynamicAtlasFilters)) atlas.activeFilters = r.atlasFilters;
                settings.dynamicAtlasSettings = atlas;
            }

            // --- Clear color ---
            if (a.clearColor.HasValue)        settings.clearColor = a.clearColor.Value;
            if (a.clearDepthStencil.HasValue) settings.clearDepthStencil = a.clearDepthStencil.Value;

            if (a.colorClearR.HasValue || a.colorClearG.HasValue || a.colorClearB.HasValue || a.colorClearA.HasValue)
            {
                var c = settings.colorClearValue;
                settings.colorClearValue = new Color(
                    a.colorClearR ?? c.r, a.colorClearG ?? c.g, a.colorClearB ?? c.b, a.colorClearA ?? c.a);
            }

            // --- Unity 6+ exclusive properties ---
#if UNITY_6000_0_OR_NEWER
            if (a.forceGammaRendering.HasValue) settings.forceGammaRendering = a.forceGammaRendering.Value;
            if (r.bindingLogLevel.HasValue) settings.bindingLogLevel = r.bindingLogLevel.Value;
            if (a.vertexBudget.HasValue)     settings.vertexBudget = (uint)a.vertexBudget.Value;
#if UNITY_6000_3_OR_NEWER
            if (a.textureSlotCount.HasValue) settings.textureSlotCount = (TextureSlotCount)a.textureSlotCount.Value;
#endif

            // renderMode, colliderUpdateMode, and colliderIsTrigger are all internal; they need to be updated via SerializedObject.
            if (!string.IsNullOrEmpty(a.renderMode) || !string.IsNullOrEmpty(a.colliderUpdateMode) || a.colliderIsTrigger.HasValue)
            {
                var so = new SerializedObject(settings);
                if (r.renderMode.HasValue)
                    so.FindProperty("m_RenderMode").intValue = (int)r.renderMode.Value;
                if (r.colliderUpdateMode.HasValue)
                    so.FindProperty("m_ColliderUpdateMode").intValue = (int)r.colliderUpdateMode.Value;
                if (a.colliderIsTrigger.HasValue)
                {
                    var prop = so.FindProperty("m_ColliderIsTrigger");
                    if (prop != null) prop.boolValue = a.colliderIsTrigger.Value;
                }
                so.ApplyModifiedProperties();
            }
#endif
        }

        // ============================ Private helpers ============================

        private class UitkFileItem
        {
            public string type { get; set; }
            public string filePath { get; set; }
            public string savePath { get; set; }
            public string content { get; set; }
            public string ussPath { get; set; }
            public bool? overwrite { get; set; }
        }

        private static object ParseXmlNode(XElement element, int currentDepth, int maxDepth)
        {
            var tag = element.Name.LocalName;
            var attrs = element.Attributes()
                .Where(a => !a.IsNamespaceDeclaration)
                .ToDictionary(a => a.Name.LocalName, a => a.Value);

            var childElements = element.Elements().ToArray();
            if (currentDepth >= maxDepth && childElements.Length > 0)
                return new { tag, attributes = attrs, children = new[] { new { note = $"[{childElements.Length} children; truncated at depth {maxDepth}]" } } };

            var children = childElements
                .Select(c => ParseXmlNode(c, currentDepth + 1, maxDepth))
                .ToArray();

            return new { tag, attributes = attrs, children };
        }

        private static readonly string[] TemplateNames =
            { "menu", "hud", "dialog", "settings", "inventory", "list", "tab-view", "toolbar", "card", "notification" };

        private static void GetTemplateContent(string template, string uiName, string ussFilePath,
            out string ussContent, out string uxmlContent)
        {
            switch (template)
            {
                case "menu":    ussContent = MenuUss(uiName);      uxmlContent = MenuUxml(uiName, ussFilePath);      break;
                case "hud":     ussContent = HudUss(uiName);       uxmlContent = HudUxml(uiName, ussFilePath);       break;
                case "dialog":  ussContent = DialogUss(uiName);    uxmlContent = DialogUxml(uiName, ussFilePath);    break;
                case "settings":ussContent = SettingsUss(uiName);  uxmlContent = SettingsUxml(uiName, ussFilePath);  break;
                case "inventory":ussContent = InventoryUss(uiName);uxmlContent = InventoryUxml(uiName, ussFilePath); break;
                case "list":    ussContent = ListUss(uiName);      uxmlContent = ListUxml(uiName, ussFilePath);      break;
                case "tab-view":ussContent = TabViewUss(uiName);   uxmlContent = TabViewUxml(uiName, ussFilePath);   break;
                case "toolbar": ussContent = ToolbarUss(uiName);   uxmlContent = ToolbarUxml(uiName, ussFilePath);   break;
                case "card":    ussContent = CardUss(uiName);      uxmlContent = CardUxml(uiName, ussFilePath);      break;
                case "notification": ussContent = NotificationUss(uiName); uxmlContent = NotificationUxml(uiName, ussFilePath); break;
                default:        ussContent = DefaultUss(uiName);   uxmlContent = DefaultUxml(ussFilePath);           break;
            }
        }

        // Default templates
        private static string DefaultUss(string name) =>
$@"/* {name} Stylesheet */
:root {{
    --primary-color: #2D2D2D;
    --text-color: #E0E0E0;
    --accent-color: #4A90D9;
}}
";

        private static string DefaultUxml(string ussPath = null)
        {
            if (ussPath != null)
                return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<engine:UXML xmlns:engine=\"UnityEngine.UIElements\">\n    <Style src=\"{ussPath}\" />\n</engine:UXML>\n";
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<engine:UXML xmlns:engine=\"UnityEngine.UIElements\">\n</engine:UXML>\n";
        }

        // --- Main menu ---
        private static string MenuUss(string n) =>
$@"/* {n} Menu */
:root {{ --bg: #1A1A2E; --btn-bg: #16213E; --btn-hover: #0F3460; --text: #E0E0E0; --accent: #E94560; }}
.menu-root {{ width: 100%; height: 100%; background-color: var(--bg); align-items: center; justify-content: center; }}
.menu-title {{ font-size: 48px; color: var(--text); margin-bottom: 40px; -unity-font-style: bold; }}
.menu-btn {{ width: 200px; height: 50px; margin-bottom: 10px; background-color: var(--btn-bg); border-color: var(--accent); border-width: 1px; border-radius: 4px; color: var(--text); font-size: 18px; }}
.menu-btn:hover {{ background-color: var(--btn-hover); }}
";

        private static string MenuUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""menu-root"">
        <engine:Label class=""menu-title"" text=""{n}"" />
        <engine:Button class=""menu-btn"" text=""Play"" name=""btn-play"" />
        <engine:Button class=""menu-btn"" text=""Settings"" name=""btn-settings"" />
        <engine:Button class=""menu-btn"" text=""Quit"" name=""btn-quit"" />
    </engine:VisualElement>
</engine:UXML>
";

        // --- HUD ---
        private static string HudUss(string n) =>
$@"/* {n} HUD */
.hud-root {{ width: 100%; height: 100%; position: absolute; }}
.minimap {{ position: absolute; top: 10px; left: 10px; width: 150px; height: 150px; background-color: rgba(0,0,0,0.6); border-width: 2px; border-color: rgba(255,255,255,0.3); border-radius: 4px; }}
.score-label {{ position: absolute; top: 10px; right: 20px; color: white; font-size: 24px; -unity-font-style: bold; }}
.health-bar-bg {{ position: absolute; left: 20px; bottom: 20px; width: 200px; height: 20px; background-color: rgba(0,0,0,0.5); border-radius: 4px; }}
.health-bar-fill {{ width: 100%; height: 100%; background-color: #4CAF50; border-radius: 4px; }}
";

        private static string HudUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""hud-root"" name=""{n}"">
        <engine:VisualElement class=""minimap"" name=""minimap"" />
        <engine:Label class=""score-label"" text=""Score: 0"" name=""score-label"" />
        <engine:VisualElement class=""health-bar-bg"">
            <engine:VisualElement class=""health-bar-fill"" name=""health-bar"" />
        </engine:VisualElement>
    </engine:VisualElement>
</engine:UXML>
";

        // --- Dialog ---
        private static string DialogUss(string n) =>
$@"/* {n} Dialog */
.dialog-overlay {{ width: 100%; height: 100%; background-color: rgba(0,0,0,0.5); align-items: center; justify-content: center; }}
.dialog-box {{ width: 400px; background-color: #2D2D2D; border-radius: 8px; padding: 24px; border-width: 1px; border-color: #555; }}
.dialog-title {{ font-size: 20px; color: white; -unity-font-style: bold; margin-bottom: 12px; }}
.dialog-msg {{ font-size: 14px; color: #CCC; white-space: normal; margin-bottom: 24px; }}
.dialog-btns {{ flex-direction: row; justify-content: flex-end; }}
.dialog-btn {{ height: 36px; padding-left: 16px; padding-right: 16px; margin-left: 8px; border-radius: 4px; font-size: 14px; }}
.dialog-btn-ok {{ background-color: #4A90D9; color: white; border-width: 0; }}
.dialog-btn-cancel {{ background-color: transparent; color: #AAA; border-color: #555; border-width: 1px; }}
";

        private static string DialogUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""dialog-overlay"">
        <engine:VisualElement class=""dialog-box"">
            <engine:Label class=""dialog-title"" text=""{n}"" name=""dialog-title"" />
            <engine:Label class=""dialog-msg"" text=""Are you sure?"" name=""dialog-msg"" />
            <engine:VisualElement class=""dialog-btns"">
                <engine:Button class=""dialog-btn dialog-btn-cancel"" text=""Cancel"" name=""btn-cancel"" />
                <engine:Button class=""dialog-btn dialog-btn-ok"" text=""OK"" name=""btn-ok"" />
            </engine:VisualElement>
        </engine:VisualElement>
    </engine:VisualElement>
</engine:UXML>
";

        // --- Settings page ---
        private static string SettingsUss(string n) =>
$@"/* {n} Settings */
.settings-root {{ width: 100%; height: 100%; background-color: #1E1E1E; padding: 24px; }}
.settings-title {{ font-size: 28px; color: white; -unity-font-style: bold; margin-bottom: 24px; }}
.settings-row {{ flex-direction: row; align-items: center; margin-bottom: 16px; height: 40px; }}
.settings-label {{ width: 150px; color: #CCC; font-size: 14px; }}
.settings-control {{ flex-grow: 1; }}
";

        private static string SettingsUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""settings-root"">
        <engine:Label class=""settings-title"" text=""{n}"" />
        <engine:VisualElement class=""settings-row"">
            <engine:Label class=""settings-label"" text=""Music Volume"" />
            <engine:Slider class=""settings-control"" name=""music-vol"" low-value=""0"" high-value=""1"" value=""0.8"" />
        </engine:VisualElement>
        <engine:VisualElement class=""settings-row"">
            <engine:Label class=""settings-label"" text=""SFX Volume"" />
            <engine:Slider class=""settings-control"" name=""sfx-vol"" low-value=""0"" high-value=""1"" value=""1"" />
        </engine:VisualElement>
        <engine:VisualElement class=""settings-row"">
            <engine:Label class=""settings-label"" text=""Fullscreen"" />
            <engine:Toggle class=""settings-control"" name=""fullscreen"" value=""true"" />
        </engine:VisualElement>
        <engine:VisualElement class=""settings-row"">
            <engine:Label class=""settings-label"" text=""Quality"" />
            <engine:DropdownField class=""settings-control"" name=""quality"" />
        </engine:VisualElement>
    </engine:VisualElement>
</engine:UXML>
";

        // --- Inventory ---
        private static string InventoryUss(string n) =>
$@"/* {n} Inventory */
.inv-root {{ width: 100%; height: 100%; background-color: rgba(20,20,20,0.95); padding: 16px; }}
.inv-title {{ font-size: 22px; color: #E0E0E0; -unity-font-style: bold; margin-bottom: 12px; }}
.inv-scroll {{ flex-grow: 1; }}
.inv-grid {{ flex-direction: row; flex-wrap: wrap; }}
.inv-slot {{ width: 64px; height: 64px; margin: 4px; background-color: #2A2A2A; border-color: #444; border-width: 1px; border-radius: 4px; align-items: center; justify-content: center; }}
.inv-slot:hover {{ border-color: #4A90D9; }}
";

        private static string InventoryUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""inv-root"">
        <engine:Label class=""inv-title"" text=""{n}"" />
        <engine:ScrollView class=""inv-scroll"" name=""scroll"">
            <engine:VisualElement class=""inv-grid"" name=""grid"">
                <engine:VisualElement class=""inv-slot"" name=""slot-0"" />
                <engine:VisualElement class=""inv-slot"" name=""slot-1"" />
                <engine:VisualElement class=""inv-slot"" name=""slot-2"" />
                <engine:VisualElement class=""inv-slot"" name=""slot-3"" />
                <engine:VisualElement class=""inv-slot"" name=""slot-4"" />
                <engine:VisualElement class=""inv-slot"" name=""slot-5"" />
                <engine:VisualElement class=""inv-slot"" name=""slot-6"" />
                <engine:VisualElement class=""inv-slot"" name=""slot-7"" />
                <engine:VisualElement class=""inv-slot"" name=""slot-8"" />
            </engine:VisualElement>
        </engine:ScrollView>
    </engine:VisualElement>
</engine:UXML>
";

        // --- List ---
        private static string ListUss(string n) =>
$@"/* {n} List */
.list-root {{ width: 100%; height: 100%; background-color: #1A1A1A; padding: 16px; }}
.list-title {{ font-size: 20px; color: #E0E0E0; -unity-font-style: bold; margin-bottom: 12px; }}
.list-scroll {{ flex-grow: 1; background-color: #222; border-radius: 4px; }}
.list-item {{ height: 48px; padding-left: 16px; padding-right: 16px; border-bottom-width: 1px; border-color: #333; align-items: center; flex-direction: row; }}
.list-item:hover {{ background-color: #2A3A4A; }}
.list-item-label {{ color: #CCC; font-size: 14px; flex-grow: 1; }}
";

        private static string ListUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""list-root"">
        <engine:Label class=""list-title"" text=""{n}"" />
        <engine:ScrollView class=""list-scroll"" name=""scroll"">
            <engine:VisualElement class=""list-item""><engine:Label class=""list-item-label"" text=""Item 1"" /></engine:VisualElement>
            <engine:VisualElement class=""list-item""><engine:Label class=""list-item-label"" text=""Item 2"" /></engine:VisualElement>
            <engine:VisualElement class=""list-item""><engine:Label class=""list-item-label"" text=""Item 3"" /></engine:VisualElement>
        </engine:ScrollView>
    </engine:VisualElement>
</engine:UXML>
";

        // --- Tabs ---
        private static string TabViewUss(string n) =>
$@"/* {n} Tab View */
.tab-root {{ width: 100%; height: 100%; background-color: #1E1E1E; }}
.tab-bar {{ flex-direction: row; background-color: #2D2D2D; border-bottom-width: 2px; border-color: #444; }}
.tab {{ padding: 8px 16px; color: #999; font-size: 14px; border-bottom-width: 2px; border-color: transparent; }}
.tab:hover {{ color: #CCC; }}
.tab--active {{ color: #FFF; border-color: #4A90D9; }}
.tab-content {{ flex-grow: 1; padding: 16px; display: none; }}
.tab-content--active {{ display: flex; }}
";

        private static string TabViewUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""tab-root"">
        <engine:VisualElement class=""tab-bar"">
            <engine:Label class=""tab tab--active"" text=""Tab 1"" name=""tab-1"" />
            <engine:Label class=""tab"" text=""Tab 2"" name=""tab-2"" />
            <engine:Label class=""tab"" text=""Tab 3"" name=""tab-3"" />
        </engine:VisualElement>
        <engine:VisualElement class=""tab-content tab-content--active"" name=""content-1"">
            <engine:Label text=""Tab 1 content"" />
        </engine:VisualElement>
        <engine:VisualElement class=""tab-content"" name=""content-2"">
            <engine:Label text=""Tab 2 content"" />
        </engine:VisualElement>
        <engine:VisualElement class=""tab-content"" name=""content-3"">
            <engine:Label text=""Tab 3 content"" />
        </engine:VisualElement>
    </engine:VisualElement>
</engine:UXML>
";

        // --- Toolbar ---
        private static string ToolbarUss(string n) =>
$@"/* {n} Toolbar */
.toolbar-root {{ width: 100%; flex-direction: row; background-color: #333; height: 40px; align-items: center; padding: 0 8px; border-bottom-width: 1px; border-color: #555; }}
.toolbar-btn {{ height: 28px; padding: 0 12px; margin-right: 4px; background-color: #444; border-width: 0; border-radius: 4px; color: #DDD; font-size: 12px; }}
.toolbar-btn:hover {{ background-color: #555; }}
.toolbar-separator {{ width: 1px; height: 24px; background-color: #555; margin: 0 8px; }}
.toolbar-spacer {{ flex-grow: 1; }}
.toolbar-label {{ color: #AAA; font-size: 12px; margin-right: 8px; }}
";

        private static string ToolbarUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""toolbar-root"" name=""{n}"">
        <engine:Button class=""toolbar-btn"" text=""File"" name=""btn-file"" />
        <engine:Button class=""toolbar-btn"" text=""Edit"" name=""btn-edit"" />
        <engine:Button class=""toolbar-btn"" text=""View"" name=""btn-view"" />
        <engine:VisualElement class=""toolbar-separator"" />
        <engine:Button class=""toolbar-btn"" text=""Build"" name=""btn-build"" />
        <engine:VisualElement class=""toolbar-spacer"" />
        <engine:Label class=""toolbar-label"" text=""Ready"" name=""status-label"" />
    </engine:VisualElement>
</engine:UXML>
";

        // --- Card ---
        private static string CardUss(string n) =>
$@"/* {n} Card */
.card-container {{ flex-direction: row; flex-wrap: wrap; padding: 16px; }}
.card {{ width: 240px; margin: 8px; background-color: #2A2A2A; border-radius: 8px; border-width: 1px; border-color: #444; overflow: hidden; }}
.card:hover {{ border-color: #4A90D9; }}
.card-image {{ width: 100%; height: 140px; background-color: #3A3A3A; }}
.card-body {{ padding: 12px; }}
.card-title {{ font-size: 16px; color: #E0E0E0; -unity-font-style: bold; margin-bottom: 6px; }}
.card-desc {{ font-size: 12px; color: #999; white-space: normal; }}
.card-footer {{ flex-direction: row; padding: 8px 12px; border-top-width: 1px; border-color: #444; }}
.card-tag {{ padding: 2px 8px; background-color: #3A3A5A; border-radius: 10px; color: #8A8ACA; font-size: 10px; margin-right: 4px; }}
";

        private static string CardUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""card-container"">
        <engine:VisualElement class=""card"">
            <engine:VisualElement class=""card-image"" />
            <engine:VisualElement class=""card-body"">
                <engine:Label class=""card-title"" text=""Card Title"" />
                <engine:Label class=""card-desc"" text=""A short description of this card item."" />
            </engine:VisualElement>
            <engine:VisualElement class=""card-footer"">
                <engine:Label class=""card-tag"" text=""Tag 1"" />
                <engine:Label class=""card-tag"" text=""Tag 2"" />
            </engine:VisualElement>
        </engine:VisualElement>
    </engine:VisualElement>
</engine:UXML>
";

        // --- Notification ---
        private static string NotificationUss(string n) =>
$@"/* {n} Notification */
.notif-container {{ position: absolute; top: 16px; right: 16px; width: 320px; }}
.notif {{ padding: 12px 16px; margin-bottom: 8px; border-radius: 6px; border-left-width: 4px; flex-direction: row; align-items: center; }}
.notif--info {{ background-color: rgba(74,144,217,0.15); border-color: #4A90D9; }}
.notif--success {{ background-color: rgba(76,175,80,0.15); border-color: #4CAF50; }}
.notif--warning {{ background-color: rgba(255,152,0,0.15); border-color: #FF9800; }}
.notif--error {{ background-color: rgba(244,67,54,0.15); border-color: #F44336; }}
.notif-text {{ flex-grow: 1; color: #E0E0E0; font-size: 13px; white-space: normal; }}
.notif-close {{ width: 20px; height: 20px; color: #888; font-size: 16px; -unity-text-align: middle-center; }}
.notif-close:hover {{ color: #FFF; }}
";

        private static string NotificationUxml(string n, string uss) =>
$@"<?xml version=""1.0"" encoding=""utf-8""?>
<engine:UXML xmlns:engine=""UnityEngine.UIElements"">
    <Style src=""{uss}"" />
    <engine:VisualElement class=""notif-container"" name=""{n}"">
        <engine:VisualElement class=""notif notif--info"">
            <engine:Label class=""notif-text"" text=""Information message."" />
            <engine:Label class=""notif-close"" text=""x"" />
        </engine:VisualElement>
        <engine:VisualElement class=""notif notif--success"">
            <engine:Label class=""notif-text"" text=""Operation completed!"" />
            <engine:Label class=""notif-close"" text=""x"" />
        </engine:VisualElement>
        <engine:VisualElement class=""notif notif--warning"">
            <engine:Label class=""notif-text"" text=""Something needs attention."" />
            <engine:Label class=""notif-close"" text=""x"" />
        </engine:VisualElement>
    </engine:VisualElement>
</engine:UXML>
";
    }
}

// Producer:Betsy
