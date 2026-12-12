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
    /// <summary>
    /// Unified UI Toolkit skills (<c>uitoolkit</c> and <c>uitoolkit_document</c>) — create/edit USS and UXML files,
    /// templates, C# UI scripts, runtime bindings, UXML upgrades, world-space panels, UIDocuments, and PanelSettings.
    /// Requires Unity 2022.3+ (the minimum version this package supports).
    /// </summary>
    public static partial class UIToolkitSkills
    {
        private static readonly string[] ValidUitoolkitActions =
        {
            "file_read", "file_write", "file_delete", "file_find",
            "template", "generate_script",
            "inspect_uxml", "element_references",
            "add_element", "clone_element", "modify_element", "remove_element",
            "uss_rule", "remove_uss_rule", "list_uss_variables",
            "upgrade_uxml",
            "data_binding", "list_bindings",
            "world_panel", "get_world_panel"
        };

        private static readonly string[] ValidDocumentActions =
        {
            "create", "get_info", "configure", "panel_settings", "get_panel_settings"
        };

        private static readonly string[] ValidScriptKinds = { "editor_window", "runtime_ui" };
        private static readonly string[] ValidUssRuleModes = { "add", "list" };
        private static readonly string[] ValidBindingModesAction = { "add", "list" };
        private static readonly string[] ValidWorldPanelModes = { "create", "get" };
        private static readonly string[] ValidPanelSettingsModes = { "create", "get", "set" };

        [UnitySkill("uitoolkit",
            "Manage UI Toolkit assets, UXML/USS authoring, templates, C# UI script generation, runtime data bindings, UXML upgrades, and world-space panels via action. Query /skills/schema?names=uitoolkit&action=<act>&wire=v2 for per-action parameters.",
            Category = SkillCategory.UIToolkit,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "uitoolkit", "uxml", "uss", "stylesheet", "visual-tree", "binding", "world-space" },
            Outputs = new[] { "path" },
            TracksWorkflow = true,
            MutatesAssets = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("file_read",
            "Read USS or UXML file content.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "filePath" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "path", "type", "lines", "content" })]
        [SkillAction("file_write",
            "Create or overwrite a USS or UXML file (or batch-create multiple via items JSON array). Path must end in .uss or .uxml; any other extension is rejected before any directory is created.",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "filePath", "savePath", "type", "content", "ussPath", "overwrite", "items" },
            Outputs = new[] { "path", "lines" })]
        [SkillAction("file_delete",
            "Delete a USS or UXML file to trash with Workflow snapshot (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, RiskLevel = "high",
            Params = new[] { "filePath" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "deleted" })]
        [SkillAction("file_find",
            "Search for USS and/or UXML files in the project (type: uss/uxml/all).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "type", "folder", "filter", "limit" },
            Outputs = new[] { "count", "files" })]
        [SkillAction("template",
            "Create a starter UXML+USS file pair from a template (menu/hud/dialog/settings/inventory/list/tab-view/toolbar/card/notification).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "template", "savePath", "name" },
            RequiredParams = new[] { "template", "savePath" },
            RequiresInput = new[] { "template", "savePath" },
            Outputs = new[] { "template", "ussPath", "uxmlPath", "name" })]
        [SkillAction("generate_script",
            "Generate an EditorWindow (scriptKind='editor_window') or runtime MonoBehaviour (scriptKind='runtime_ui') C# script for UI Toolkit (NeverInSemi; triggers domain reload).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true, RiskLevel = "medium",
            Params = new[] { "scriptKind", "savePath", "className", "windowTitle", "uxmlPath", "ussPath", "menuPath", "elementQueries" },
            RequiredParams = new[] { "savePath", "className" },
            RequiresInput = new[] { "savePath", "className" },
            Outputs = new[] { "path", "className" })]
        [SkillAction("inspect_uxml",
            "Parse and display UXML element hierarchy (depth controls max traversal; set includeAuthoringIds=true to also resolve nested authoring-id paths).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "filePath", "depth", "includeAuthoringIds", "maxTemplateDepth" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "path", "hierarchy" })]
        [SkillAction("element_references",
            "List authoring-id values in a UXML file and resolve nested authoring-id paths through <Instance> templates (VisualElementReference input on Unity 6000.5+).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "filePath", "maxTemplateDepth" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "path", "count", "references", "unresolvedTemplates" })]
        [SkillAction("add_element",
            "Add an element to a UXML file (Label/Button/Toggle/Slider/TextField/VisualElement/etc.), or clone an existing element when cloneFrom is given.",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "filePath", "elementType", "parentName", "elementName", "text", "classes", "style", "bindingPath", "cloneFrom", "newName" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "path" })]
        [SkillAction("clone_element",
            "Clone (duplicate) an element in a UXML file by name.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "filePath", "elementName", "newName" },
            RequiredParams = new[] { "filePath", "elementName" },
            RequiresInput = new[] { "filePath", "elementName" },
            Outputs = new[] { "path", "clonedFrom", "newName" })]
        [SkillAction("modify_element",
            "Modify attributes of a UXML element by name.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "filePath", "elementName", "text", "classes", "style", "newName", "bindingPath", "setAttribute", "setAttributeValue" },
            RequiredParams = new[] { "filePath", "elementName" },
            RequiresInput = new[] { "filePath", "elementName" },
            Outputs = new[] { "path", "element" })]
        [SkillAction("remove_element",
            "Remove an element from a UXML file by name (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "filePath", "elementName" },
            RequiredParams = new[] { "filePath", "elementName" },
            RequiresInput = new[] { "filePath", "elementName" },
            Outputs = new[] { "path", "removedElement" })]
        [SkillAction("uss_rule",
            "Add or update a USS rule by selector (mode='add' default; mode='list' lists CSS variables). Use remove_uss_rule to delete a selector.",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "filePath", "mode", "selector", "properties" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "path" })]
        [SkillAction("remove_uss_rule",
            "Remove a USS rule by selector from a stylesheet file (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "filePath", "selector" },
            RequiredParams = new[] { "filePath", "selector" },
            RequiresInput = new[] { "filePath", "selector" },
            Outputs = new[] { "path", "removedSelector" })]
        [SkillAction("list_uss_variables",
            "Extract all CSS custom properties (--var-name) and var() references from a USS file.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "filePath" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "path", "definedCount", "variables", "referencedVariables" })]
        [SkillAction("upgrade_uxml",
            "Run registered UXML upgraders over .uxml assets (filePath or folder; listOnly=true inspects upgraders without writing). Requires an editor shipping UxmlUpgradeService (Unity 6000.3+).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "filePath", "folder", "upgraderNames", "listOnly", "limit" },
            Outputs = new[] { "upgraders", "assets", "changedCount", "listOnly" })]
        [SkillAction("data_binding",
            "Add/update (mode='add', requires Unity 6000.0+) or list (mode='list') runtime data bindings (<Bindings>/<DataBinding> and data-source attributes) in a UXML file.",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "filePath", "mode", "elementName", "property", "bindingMode", "dataSource", "dataSourcePath", "extraAttributes" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "path" })]
        [SkillAction("list_bindings",
            "List runtime data bindings declared in a UXML file (<Bindings> blocks plus data-source / data-source-path attributes).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "filePath" },
            RequiredParams = new[] { "filePath" },
            RequiresInput = new[] { "filePath" },
            Outputs = new[] { "path", "count", "elements" })]
        [SkillAction("world_panel",
            "Create (mode='create', default) or inspect (mode='get') a world-space UI Toolkit panel GameObject (PanelRenderer on Unity 6000.5+, world-space UIDocument on 6000.2-6000.4). Requires Unity 6000.2+.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[]
            {
                "mode", "name", "entityId", "instanceId", "path",
                "uxmlPath", "panelSettingsPath", "sizeMode", "worldSpaceSizeX", "worldSpaceSizeY",
                "pivot", "pivotReferenceSize", "setPanelRenderMode",
                "parentName", "parentInstanceId", "parentPath", "parentEntityId"
            },
            Outputs = new[] { "component", "worldSpaceSizeMode", "worldSpaceSize" })]
        [SkillAction("get_world_panel",
            "Read the world-space UI panel settings on a scene GameObject (PanelRenderer on Unity 6000.5+, UIDocument on 6000.2-6000.4). Requires Unity 6000.2+.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "entityId", "instanceId", "component", "worldSpaceSizeMode", "worldSpaceSize", "panelSettings" })]
        public static object Uitoolkit(
            [SkillParam("Action: file_read, file_write, file_delete, file_find, template, generate_script, inspect_uxml, element_references, add_element, clone_element, modify_element, remove_element, uss_rule, remove_uss_rule, list_uss_variables, upgrade_uxml, data_binding, list_bindings, world_panel, or get_world_panel.")]
            string action,
            // File & search params
            [SkillParam("Asset path to a .uss or .uxml file (on file_write, any other extension is rejected with SEMANTIC_INVALID).")]
            string filePath = null,
            string savePath = null,
            [SkillParam("On file_write: 'uss' or 'uxml' (inferred from extension if omitted). On file_find: 'all' (default), 'uss', or 'uxml'.")]
            string type = null,
            string content = null,
            string ussPath = null,
            [SkillParam("On file_write: true overwrites an existing file; false errors if it already exists. Defaults to true when filePath is given and false when savePath is given.")]
            bool? overwrite = null,
            string folder = null,
            string filter = null,
            int limit = 200,
            // Template & codegen params
            [SkillParam("Starter template: menu, hud, dialog, settings, inventory, list, tab-view, toolbar, card, or notification.")]
            string template = null,
            [SkillParam("On generate_script: 'editor_window' (default) or 'runtime_ui' (auto-selected when elementQueries is provided).")]
            string scriptKind = null,
            string className = null,
            string windowTitle = null,
            string uxmlPath = null,
            string menuPath = null,
            [SkillParam("On generate_script (runtime_ui): comma-separated \"Type:elementName\" pairs, e.g. \"Button:my-button,Label:score-label\".")]
            string elementQueries = null,
            // UXML inspection & editing params
            int depth = 5,
            bool includeAuthoringIds = false,
            int maxTemplateDepth = 3,
            string elementType = null,
            string parentName = null,
            string elementName = null,
            string cloneFrom = null,
            string text = null,
            string classes = null,
            string style = null,
            string newName = null,
            [SkillParam("binding-path is the old SerializedObject editor binding, not runtime data binding; use uitoolkit (action='data_binding') for runtime data.")]
            string bindingPath = null,
            string setAttribute = null,
            string setAttributeValue = null,
            // USS rule & multi-mode params
            [SkillParam("Sub-mode for uss_rule ('add'/'remove'/'list'), data_binding ('add'/'list'), or world_panel ('create'/'get').")]
            string mode = null,
            string selector = null,
            string properties = null,
            // UXML upgrade params
            string upgraderNames = null,
            bool listOnly = false,
            // Runtime data binding params (Unity 6000.0+)
            string property = null,
            [SkillParam("TwoWay, ToSource, ToTarget, or ToTargetOnce (case-insensitive).")]
            string bindingMode = null,
            string dataSource = null,
            string dataSourcePath = null,
            [SkillParam("JSON object of extra XML attributes written verbatim onto <DataBinding>, e.g. {\"update-trigger\":\"OnSourceChanged\"}.")]
            string extraAttributes = null,
            // World-space panel & scene locator params
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            string panelSettingsPath = null,
            string sizeMode = null,
            float? worldSpaceSizeX = null,
            float? worldSpaceSizeY = null,
            string pivot = null,
            string pivotReferenceSize = null,
            bool setPanelRenderMode = true,
            int parentInstanceId = 0,
            string parentPath = null,
            string parentEntityId = null,
            // Batch payload
            [SkillParam("On file_write: JSON array of {type, savePath|filePath, content?, ussPath?, overwrite?} objects for batch USS/UXML authoring.")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            bool hasItems = !string.IsNullOrEmpty(items);
            switch (action.Trim().ToLowerInvariant())
            {
                case "file_read":
                    return UitkReadFile(filePath);

                case "file_write":
                    if (hasItems) return UitkCreateBatch(items);
                    return UitkFileWrite(filePath, savePath, type, content, ussPath, overwrite);

                case "file_delete":
                    return UitkDeleteFile(filePath);

                case "file_find":
                    return UitkFindFiles(type ?? "all", folder, filter, limit);

                case "template":
                    return UitkCreateFromTemplate(template, savePath, name);

                case "generate_script":
                {
                    var kind = string.IsNullOrWhiteSpace(scriptKind)
                        ? (!string.IsNullOrEmpty(elementQueries) ? "runtime_ui" : "editor_window")
                        : scriptKind.Trim().ToLowerInvariant();
                    if (kind == "editor_window")
                        return UitkCreateEditorWindow(savePath, className, windowTitle, uxmlPath, ussPath, menuPath);
                    if (kind == "runtime_ui")
                        return UitkCreateRuntimeUi(savePath, className, elementQueries);
                    return SkillParamUtil.InvalidValueError(scriptKind, "scriptKind", ValidScriptKinds);
                }

                case "inspect_uxml":
                    return UitkInspectUxml(filePath, depth, includeAuthoringIds, maxTemplateDepth);

                case "element_references":
                    return UitkElementReferenceGet(filePath, maxTemplateDepth);

                case "add_element":
                    if (!string.IsNullOrEmpty(cloneFrom))
                        return UitkCloneElement(filePath, cloneFrom, newName ?? elementName);
                    return UitkAddElement(filePath, elementType, parentName, elementName, text, classes, style, bindingPath);

                case "clone_element":
                    return UitkCloneElement(filePath, elementName, newName);

                case "modify_element":
                    return UitkModifyElement(filePath, elementName, text, classes, style, newName, bindingPath, setAttribute, setAttributeValue);

                case "remove_element":
                    return UitkRemoveElement(filePath, elementName);

                case "uss_rule":
                {
                    var ruleMode = string.IsNullOrWhiteSpace(mode) ? "add" : mode.Trim().ToLowerInvariant();
                    if (ruleMode == "add")
                        return UitkAddUssRule(filePath, selector, properties);
                    if (ruleMode == "remove")
                        return Newtonsoft.Json.Linq.JObject.Parse(SkillErrorResponse.Build(
                            SkillErrorCode.SemanticInvalid, "Use uitoolkit action 'remove_uss_rule' to remove a selector.",
                            skill: "uitoolkit", suggestedFixes: new[]
                            {
                                new SuggestedFix { action = "retry", skill = "uitoolkit", args = new { action = "remove_uss_rule" }, reason = "Rule removal requires the delete action's permission gate." }
                            }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));
                    if (ruleMode == "list")
                        return UitkListUssVariables(filePath);
                    return SkillParamUtil.InvalidValueError(mode, "mode", ValidUssRuleModes);
                }

                case "remove_uss_rule":
                    return UitkRemoveUssRule(filePath, selector);

                case "list_uss_variables":
                    return UitkListUssVariables(filePath);

                case "upgrade_uxml":
                    return UitkUxmlUpgrade(filePath, folder, upgraderNames, listOnly, limit);

                case "data_binding":
                {
                    var bMode = string.IsNullOrWhiteSpace(mode) ? "add" : mode.Trim().ToLowerInvariant();
                    if (bMode == "add")
                        return UitkRuntimeBindingAdd(filePath, elementName, property, bindingMode, dataSource, dataSourcePath, extraAttributes);
                    if (bMode == "list")
                        return UitkRuntimeBindingList(filePath);
                    return SkillParamUtil.InvalidValueError(mode, "mode", ValidBindingModesAction);
                }

                case "list_bindings":
                    return UitkRuntimeBindingList(filePath);

                case "world_panel":
                {
                    var wpMode = string.IsNullOrWhiteSpace(mode) ? "create" : mode.Trim().ToLowerInvariant();
                    if (wpMode == "create")
                        return UitkWorldspacePanelCreate(name ?? "WorldSpaceUI", uxmlPath, panelSettingsPath,
                            sizeMode, worldSpaceSizeX, worldSpaceSizeY, pivot, pivotReferenceSize, setPanelRenderMode,
                            parentName, parentInstanceId, parentPath, parentEntityId);
                    if (wpMode == "get")
                        return UitkWorldspacePanelGet(name, instanceId, path, entityId);
                    return SkillParamUtil.InvalidValueError(mode, "mode", ValidWorldPanelModes);
                }

                case "get_world_panel":
                    return UitkWorldspacePanelGet(name, instanceId, path, entityId);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidUitoolkitActions);
            }
        }

        [UnitySkill("uitoolkit_document",
            "Manage scene UIDocument components and PanelSettings assets via action (create, get_info, configure, panel_settings, get_panel_settings). Locates scene targets by entityId > instanceId > path > name.",
            Category = SkillCategory.UIToolkit,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify,
            Tags = new[] { "uitoolkit", "ui-document", "panel-settings", "scene", "scaling" },
            Outputs = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RiskLevel = "low")]
        [SkillAction("create",
            "Create a GameObject with a UIDocument component in the active scene.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "uxmlPath", "panelSettingsPath", "sortOrder", "parentName", "parentInstanceId", "parentPath", "parentEntityId" },
            Outputs = new[] { "name", "entityId", "instanceId", "hasUxml", "hasPanelSettings", "sortOrder" })]
        [SkillAction("get_info",
            "Inspect the live VisualElement hierarchy of a specific UIDocument (when name/entityId/instanceId/path is supplied) or list all UIDocuments in the active scene (when omitted or list=true).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path", "depth", "list" },
            Outputs = new[] { "count", "documents", "gameObject", "hierarchy" })]
        [SkillAction("configure",
            "Set UIDocument properties (uxmlPath, panelSettingsPath, sortOrder) on an existing scene GameObject.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path", "uxmlPath", "panelSettingsPath", "sortOrder" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "visualTreeAsset", "panelSettings", "sortingOrder" })]
        [SkillAction("panel_settings",
            "Create (mode='create'), read (mode='get'), or modify (mode='set') a PanelSettings asset. Every value is validated before writing; Unity 6+ parameters are rejected by name on older editors.",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[]
            {
                "mode", "savePath", "assetPath",
                "scaleMode", "referenceResolutionX", "referenceResolutionY", "screenMatchMode",
                "themeStyleSheetPath", "textSettingsPath", "targetTexturePath",
                "targetDisplay", "sortOrder", "scale", "match", "referenceDpi", "fallbackDpi",
                "referenceSpritePixelsPerUnit",
                "dynamicAtlasMinSize", "dynamicAtlasMaxSize", "dynamicAtlasMaxSubTextureSize", "dynamicAtlasFilters",
                "clearColor", "colorClearR", "colorClearG", "colorClearB", "colorClearA", "clearDepthStencil",
                "renderMode", "forceGammaRendering", "bindingLogLevel",
                "colliderUpdateMode", "colliderIsTrigger", "vertexBudget", "textureSlotCount"
            },
            Outputs = new[] { "path", "scaleMode", "referenceResolution", "screenMatchMode" })]
        [SkillAction("get_panel_settings",
            "Read all properties of a PanelSettings asset (read-only SemiAuto).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "path", "scaleMode", "referenceResolution", "screenMatchMode", "dynamicAtlasSettings" })]
        public static object UitoolkitDocument(
            [SkillParam("Action: create, get_info, configure, panel_settings, or get_panel_settings.")]
            string action,
            // Scene UIDocument locators & params
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            string uxmlPath = null,
            string panelSettingsPath = null,
            [SkillParam("Sorting order (int on UIDocument create/configure, float on PanelSettings create/set).")]
            float? sortOrder = null,
            string parentName = null,
            int parentInstanceId = 0,
            string parentPath = null,
            string parentEntityId = null,
            int depth = 5,
            bool list = false,
            // PanelSettings params
            [SkillParam("On panel_settings: 'create', 'get', or 'set' (auto-inferred from savePath/assetPath if omitted).")]
            string mode = null,
            string savePath = null,
            string assetPath = null,
            string scaleMode = null,
            int? referenceResolutionX = null,
            int? referenceResolutionY = null,
            string screenMatchMode = null,
            string themeStyleSheetPath = null,
            string textSettingsPath = null,
            string targetTexturePath = null,
            int? targetDisplay = null,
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
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return UitkCreateDocument(
                        name ?? "UIDocument", uxmlPath, panelSettingsPath,
                        sortOrder.HasValue ? (int)System.Math.Round(sortOrder.Value) : 0,
                        parentName, parentInstanceId, parentPath, parentEntityId);

                case "get_info":
                {
                    bool hasTarget = !string.IsNullOrEmpty(name) || instanceId != 0 ||
                                     !string.IsNullOrEmpty(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);
                    if (list || !hasTarget)
                        return UitkListDocuments();
                    return UitkInspectDocument(name, instanceId, path, depth, entityId);
                }

                case "configure":
                    return UitkSetDocument(
                        name, instanceId, path, uxmlPath, panelSettingsPath,
                        sortOrder.HasValue ? (int?)System.Math.Round(sortOrder.Value) : null,
                        entityId);

                case "get_panel_settings":
                    return UitkGetPanelSettings(assetPath ?? savePath);

                case "panel_settings":
                {
                    string psMode = mode;
                    if (string.IsNullOrWhiteSpace(psMode))
                    {
                        if (!string.IsNullOrEmpty(savePath) && string.IsNullOrEmpty(assetPath))
                        {
                            psMode = "create";
                        }
                        else if (!string.IsNullOrEmpty(assetPath))
                        {
                            bool hasWriteParam = !string.IsNullOrEmpty(scaleMode) || referenceResolutionX.HasValue || referenceResolutionY.HasValue ||
                                !string.IsNullOrEmpty(screenMatchMode) || !string.IsNullOrEmpty(themeStyleSheetPath) ||
                                !string.IsNullOrEmpty(textSettingsPath) || !string.IsNullOrEmpty(targetTexturePath) ||
                                targetDisplay.HasValue || sortOrder.HasValue || scale.HasValue || match.HasValue ||
                                referenceDpi.HasValue || fallbackDpi.HasValue || referenceSpritePixelsPerUnit.HasValue ||
                                dynamicAtlasMinSize.HasValue || dynamicAtlasMaxSize.HasValue || dynamicAtlasMaxSubTextureSize.HasValue ||
                                !string.IsNullOrEmpty(dynamicAtlasFilters) || clearColor.HasValue ||
                                colorClearR.HasValue || colorClearG.HasValue || colorClearB.HasValue || colorClearA.HasValue ||
                                clearDepthStencil.HasValue || !string.IsNullOrEmpty(renderMode) || forceGammaRendering.HasValue ||
                                !string.IsNullOrEmpty(bindingLogLevel) || !string.IsNullOrEmpty(colliderUpdateMode) ||
                                colliderIsTrigger.HasValue || vertexBudget.HasValue || textureSlotCount.HasValue;
                            psMode = hasWriteParam ? "set" : "get";
                        }
                        else
                        {
                            psMode = "create";
                        }
                    }

                    switch (psMode.Trim().ToLowerInvariant())
                    {
                        case "create":
                            return UitkCreatePanelSettings(
                                savePath ?? assetPath,
                                scaleMode ?? "ScaleWithScreenSize",
                                referenceResolutionX ?? 1920,
                                referenceResolutionY ?? 1080,
                                screenMatchMode ?? "MatchWidthOrHeight",
                                themeStyleSheetPath, textSettingsPath, targetTexturePath,
                                targetDisplay, sortOrder, scale, match, referenceDpi, fallbackDpi,
                                referenceSpritePixelsPerUnit, dynamicAtlasMinSize, dynamicAtlasMaxSize,
                                dynamicAtlasMaxSubTextureSize, dynamicAtlasFilters, clearColor,
                                colorClearR, colorClearG, colorClearB, colorClearA, clearDepthStencil,
                                renderMode, forceGammaRendering, bindingLogLevel, colliderUpdateMode,
                                colliderIsTrigger, vertexBudget, textureSlotCount);
                        case "get":
                            return UitkGetPanelSettings(assetPath ?? savePath);
                        case "set":
                            return UitkSetPanelSettings(
                                assetPath ?? savePath,
                                scaleMode, referenceResolutionX, referenceResolutionY, screenMatchMode,
                                themeStyleSheetPath, textSettingsPath, targetTexturePath,
                                targetDisplay, sortOrder, scale, match, referenceDpi, fallbackDpi,
                                referenceSpritePixelsPerUnit, dynamicAtlasMinSize, dynamicAtlasMaxSize,
                                dynamicAtlasMaxSubTextureSize, dynamicAtlasFilters, clearColor,
                                colorClearR, colorClearG, colorClearB, colorClearA, clearDepthStencil,
                                renderMode, forceGammaRendering, bindingLogLevel, colliderUpdateMode,
                                colliderIsTrigger, vertexBudget, textureSlotCount);
                        default:
                            return SkillParamUtil.InvalidValueError(mode, "mode", ValidPanelSettingsModes);
                    }
                }

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidDocumentActions);
            }
        }
    }
}

// Producer:Betsy
