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
    public static class UIToolkitSkills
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

        // ============================ UXML element operations ============================

        private static readonly XNamespace EngineNs = "UnityEngine.UIElements";

        public static object UitkAddElement(
            string filePath, string elementType, string parentName = null,
            string elementName = null, string text = null,
            string classes = null, string style = null,
            string bindingPath = null)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (Validate.Required(elementType, "elementType") is object typeErr) return typeErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
            if (existing != null) WorkflowManager.SnapshotObject(existing);

            var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            var xdoc = XDocument.Parse(content);

            var parent = string.IsNullOrEmpty(parentName)
                ? xdoc.Root
                : FindXmlElementByName(xdoc.Root, parentName);

            if (parent == null)
                return new { error = $"Parent element with name '{parentName}' not found" };

            var newElement = new XElement(EngineNs + elementType);
            if (!string.IsNullOrEmpty(elementName))
                newElement.SetAttributeValue("name", elementName);
            if (!string.IsNullOrEmpty(text))
                newElement.SetAttributeValue("text", text);
            if (!string.IsNullOrEmpty(classes))
                newElement.SetAttributeValue("class", classes);
            if (!string.IsNullOrEmpty(style))
                newElement.SetAttributeValue("style", style);
            if (!string.IsNullOrEmpty(bindingPath))
                newElement.SetAttributeValue("binding-path", bindingPath);

            parent.Add(newElement);
            File.WriteAllText(filePath, xdoc.ToString(), SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(filePath);

            return new { success = true, path = filePath, elementType, elementName, parentName = parentName ?? "(root)" };
        }

        public static object UitkRemoveElement(string filePath, string elementName)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (Validate.Required(elementName, "elementName") is object nameErr) return nameErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
            if (existing != null) WorkflowManager.SnapshotObject(existing);

            var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            var xdoc = XDocument.Parse(content);

            var target = FindXmlElementByName(xdoc.Root, elementName);
            if (target == null)
                return new { error = $"Element with name '{elementName}' not found" };

            target.Remove();
            File.WriteAllText(filePath, xdoc.ToString(), SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(filePath);

            return new { success = true, path = filePath, removedElement = elementName };
        }

        public static object UitkModifyElement(
            string filePath, string elementName,
            string text = null, string classes = null, string style = null,
            string newName = null, string bindingPath = null,
            string setAttribute = null, string setAttributeValue = null)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (Validate.Required(elementName, "elementName") is object nameErr) return nameErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
            if (existing != null) WorkflowManager.SnapshotObject(existing);

            var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            var xdoc = XDocument.Parse(content);

            var target = FindXmlElementByName(xdoc.Root, elementName);
            if (target == null)
                return new { error = $"Element with name '{elementName}' not found" };

            if (text != null) target.SetAttributeValue("text", text);
            if (classes != null) target.SetAttributeValue("class", classes);
            if (style != null) target.SetAttributeValue("style", style);
            if (newName != null) target.SetAttributeValue("name", newName);
            if (bindingPath != null) target.SetAttributeValue("binding-path", bindingPath);
            if (!string.IsNullOrEmpty(setAttribute))
                target.SetAttributeValue(setAttribute, setAttributeValue ?? "");

            File.WriteAllText(filePath, xdoc.ToString(), SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(filePath);

            return new { success = true, path = filePath, element = newName ?? elementName };
        }

        public static object UitkCloneElement(string filePath, string elementName, string newName = null)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (Validate.Required(elementName, "elementName") is object nameErr) return nameErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
            if (existing != null) WorkflowManager.SnapshotObject(existing);

            var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            var xdoc = XDocument.Parse(content);

            var target = FindXmlElementByName(xdoc.Root, elementName);
            if (target == null)
                return new { error = $"Element with name '{elementName}' not found" };

            var clone = new XElement(target);
            if (!string.IsNullOrEmpty(newName))
                clone.SetAttributeValue("name", newName);

            target.AddAfterSelf(clone);
            File.WriteAllText(filePath, xdoc.ToString(), SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(filePath);

            return new { success = true, path = filePath, clonedFrom = elementName, newName = newName ?? "(copy)" };
        }

        // ============================ USS operations ============================

        public static object UitkAddUssRule(string filePath, string selector, string properties)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (Validate.Required(selector, "selector") is object selErr) return selErr;
            if (Validate.Required(properties, "properties") is object propErr) return propErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
            if (existing != null) WorkflowManager.SnapshotObject(existing);

            var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            var normalizedSelector = selector.Trim();

            // Look for an existing rule first; replace it if found
            var pattern = System.Text.RegularExpressions.Regex.Escape(normalizedSelector) + @"\s*\{[^}]*\}";
            var regex = new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.None, System.TimeSpan.FromSeconds(1));
            var newRule = $"{normalizedSelector} {{\n{FormatUssProperties(properties)}\n}}";

            string result;
            bool existed = regex.IsMatch(content);
            if (existed)
            {
                result = regex.Replace(content, newRule, 1);
            }
            else
            {
                result = content.TrimEnd() + "\n\n" + newRule + "\n";
            }

            File.WriteAllText(filePath, result, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(filePath);

            return new { success = true, path = filePath, selector = normalizedSelector, action = existed ? "updated" : "added" };
        }

        public static object UitkRemoveUssRule(string filePath, string selector)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (Validate.Required(selector, "selector") is object selErr) return selErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
            if (existing != null) WorkflowManager.SnapshotObject(existing);

            var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            var normalizedSelector = selector.Trim();

            var pattern = @"\n?" + System.Text.RegularExpressions.Regex.Escape(normalizedSelector) + @"\s*\{[^}]*\}\n?";
            var regex = new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.None, System.TimeSpan.FromSeconds(1));

            if (!regex.IsMatch(content))
                return new { error = $"Selector '{normalizedSelector}' not found in {filePath}" };

            var result = regex.Replace(content, "\n", 1);
            File.WriteAllText(filePath, result, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(filePath);

            return new { success = true, path = filePath, removedSelector = normalizedSelector };
        }

        public static object UitkListUssVariables(string filePath)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var content = File.ReadAllText(filePath, System.Text.Encoding.UTF8);
            var regex = new System.Text.RegularExpressions.Regex(
                @"(--[\w-]+)\s*:\s*([^;]+);",
                System.Text.RegularExpressions.RegexOptions.None,
                System.TimeSpan.FromSeconds(1));

            var variables = new System.Collections.Generic.List<object>();
            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (System.Text.RegularExpressions.Match match in regex.Matches(content))
            {
                var varName = match.Groups[1].Value.Trim();
                var varValue = match.Groups[2].Value.Trim();
                if (seen.Add(varName))
                    variables.Add(new { name = varName, value = varValue });
            }

            // Also count var() reference sites
            var usageRegex = new System.Text.RegularExpressions.Regex(
                @"var\((--[\w-]+)\)",
                System.Text.RegularExpressions.RegexOptions.None,
                System.TimeSpan.FromSeconds(1));
            var usages = new System.Collections.Generic.HashSet<string>();
            foreach (System.Text.RegularExpressions.Match match in usageRegex.Matches(content))
                usages.Add(match.Groups[1].Value.Trim());

            return new
            {
                path = filePath,
                definedCount = variables.Count,
                variables,
                referencedVariables = usages.OrderBy(v => v).ToArray()
            };
        }

        // ============================ Code generation ============================

        public static object UitkCreateEditorWindow(
            string savePath, string className, string windowTitle = null,
            string uxmlPath = null, string ussPath = null,
            string menuPath = null)
        {
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;
            if (Validate.Required(className, "className") is object classErr) return classErr;
            if (File.Exists(savePath))
                return new { error = $"File already exists: {savePath}" };

            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            var title = windowTitle ?? className;
            var menu = menuPath ?? $"Window/{className}";

            var code = $@"using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

public class {className} : EditorWindow
{{
    [MenuItem(""{menu}"")]
    public static void ShowWindow()
    {{
        var wnd = GetWindow<{className}>();
        wnd.titleContent = new GUIContent(""{title}"");
        wnd.minSize = new Vector2(400, 300);
    }}

    public void CreateGUI()
    {{
        var root = rootVisualElement;
{(string.IsNullOrEmpty(ussPath) ? "" : $@"
        var styleSheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(""{ussPath}"");
        if (styleSheet != null) root.styleSheets.Add(styleSheet);
")}
{(string.IsNullOrEmpty(uxmlPath) ? $@"
        // Build UI in code
        root.Add(new Label(""{title}""));
" : $@"
        var visualTree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(""{uxmlPath}"");
        if (visualTree != null) visualTree.CloneTree(root);
")}
        // Query elements and register callbacks
        // var button = root.Q<Button>(""my-button"");
        // button?.RegisterCallback<ClickEvent>(OnButtonClicked);
    }}
}}
";

            File.WriteAllText(savePath, code, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(savePath);

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(savePath);
            if (asset != null) WorkflowManager.SnapshotObject(asset, SnapshotType.Created);

            return new { success = true, path = savePath, className, windowTitle = title, menuPath = menu };
        }

        public static object UitkCreateRuntimeUi(
            string savePath, string className,
            string elementQueries = null)
        {
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;
            if (Validate.Required(className, "className") is object classErr) return classErr;
            if (File.Exists(savePath))
                return new { error = $"File already exists: {savePath}" };

            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            // Parses the element query string: "Button:my-button,Label:score-label" (format is Type:elementName —
            // the type comes first because it becomes the generated field's C# type).
            var queryLines = new System.Text.StringBuilder();
            var fields = new System.Text.StringBuilder();
            if (!string.IsNullOrEmpty(elementQueries))
            {
                foreach (var q in elementQueries.Split(','))
                {
                    var token = q.Trim();
                    if (token.Length == 0) continue;

                    var parts = token.Split(':');
                    if (parts.Length != 2)
                    {
                        // This used to just be a "continue", silently dropping the malformed token from the
                        // generated script with no error indication at all.
                        return new
                        {
                            error = $"Invalid elementQueries entry '{token}'. Each entry must be \"Type:elementName\" (e.g. \"Button:my-button\").",
                            errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                            parameter = "elementQueries"
                        };
                    }

                    var elType = parts[0].Trim();
                    var elName = parts[1].Trim();

                    // The generated script only imports UnityEngine and UnityEngine.UIElements, so elType
                    // must resolve to a real VisualElement-derived type within those — otherwise this would
                    // silently produce C# that fails to compile (CS0246 "type or namespace not found"),
                    // with the error surfacing in the generated file, untraceable back to the
                    // uitk_create_runtime_ui call that caused it (e.g. the type and name swapped as
                    // "my-button:Button", making elType the nonexistent type "my-button").
                    if (ResolveVisualElementType(elType) == null)
                    {
                        return new
                        {
                            error = $"Unknown UI Toolkit element type '{elType}' in elementQueries entry '{token}'. Expected a VisualElement-derived type from UnityEngine.UIElements, e.g. Button, Label, TextField, Toggle, Slider, ScrollView, ListView, DropdownField.",
                            errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                            parameter = "elementQueries",
                            validValues = new[] { "Button", "Label", "TextField", "Toggle", "Slider", "ScrollView", "ListView", "DropdownField", "Foldout", "VisualElement", "Image" }
                        };
                    }

                    var fieldName = "m_" + elName.Replace("-", "").Replace("_", "");
                    if (!ValidIdentifierPattern.IsMatch(fieldName))
                    {
                        return new
                        {
                            error = $"elementQueries entry '{token}' produces an invalid C# field name ('{fieldName}'). elementName must start with a letter or underscore and contain only letters, digits, '-' or '_'.",
                            errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
                            parameter = "elementQueries"
                        };
                    }

                    fields.AppendLine($"    private {elType} {fieldName};");
                    queryLines.AppendLine($"        {fieldName} = root.Q<{elType}>(\"{elName}\");");
                }
            }

            var code = $@"using UnityEngine;
using UnityEngine.UIElements;

[RequireComponent(typeof(UIDocument))]
public class {className} : MonoBehaviour
{{
{fields}
    private void OnEnable()
    {{
        var uiDocument = GetComponent<UIDocument>();
        var root = uiDocument.rootVisualElement;

{queryLines}
        // Register callbacks
        // m_myButton?.RegisterCallback<ClickEvent>(OnButtonClicked);
    }}

    private void OnDisable()
    {{
        // Unregister callbacks to prevent memory leaks
        // m_myButton?.UnregisterCallback<ClickEvent>(OnButtonClicked);
    }}
}}
";

            File.WriteAllText(savePath, code, SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(savePath);

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(savePath);
            if (asset != null) WorkflowManager.SnapshotObject(asset, SnapshotType.Created);

            return new { success = true, path = savePath, className };
        }

        // ============================ Scene inspection ============================

        public static object UitkInspectDocument(
            string name = null, int instanceId = 0, string path = null,
            int depth = 5, string entityId = null)
        {
            var go = GameObjectFinder.Find(name, instanceId, path, entityId: entityId);
            if (go == null)
                return new { error = $"GameObject not found: {name ?? path ?? entityId}" };

            var doc = go.GetComponent<UIDocument>();
            if (doc == null)
                return new { error = $"No UIDocument component on '{go.name}'" };

            var root = doc.rootVisualElement;
            if (root == null)
                return new { error = "UIDocument has no rootVisualElement (document may not be active)" };

            var hierarchy = InspectVisualElement(root, 0, depth);
            return new
            {
                gameObject = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                hierarchy
            };
        }

        // ============================ Runtime data binding (Unity 6000.0+) ============================

        public static object UitkRuntimeBindingAdd(
            string filePath,
            string elementName,
            string property,
            string bindingMode = null,
            string dataSource = null,
            string dataSourcePath = null,
            string extraAttributes = null)
        {
#if !UNITY_6000_0_OR_NEWER
            return RequiresUnity("6000.0", "UI Toolkit runtime data binding (<Bindings> in UXML)",
                new[] { "uitoolkit" });
#else
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (Validate.Required(elementName, "elementName") is object nameErr) return nameErr;
            if (Validate.Required(property, "property") is object propErr) return propErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };
            if (!filePath.EndsWith(".uxml", System.StringComparison.OrdinalIgnoreCase))
                return new { error = $"Runtime bindings can only be written into .uxml files, got: {filePath}" };

            // BindingMode's value is validated here, because an unknown binding-mode would fail the entire UXML asset import.
            var validModes = new[] { "TwoWay", "ToSource", "ToTarget", "ToTargetOnce" };
            string mode = null;
            if (!string.IsNullOrEmpty(bindingMode))
            {
                mode = validModes.FirstOrDefault(m => m.Equals(bindingMode.Trim(), System.StringComparison.OrdinalIgnoreCase));
                if (mode == null)
                    return new { error = $"Invalid bindingMode '{bindingMode}'. Valid values: {string.Join(", ", validModes)}" };
            }

            var extras = ParseAttributeJson(extraAttributes, out var extraErr);
            if (extraErr != null) return new { error = extraErr };

            var existingAsset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(filePath);
            if (existingAsset != null) WorkflowManager.SnapshotObject(existingAsset);

            XDocument xdoc;
            try
            {
                xdoc = XDocument.Parse(File.ReadAllText(filePath, System.Text.Encoding.UTF8));
            }
            catch (System.Exception ex)
            {
                return new { error = $"Failed to parse UXML: {ex.Message}" };
            }

            var target = FindXmlElementByName(xdoc.Root, elementName);
            if (target == null)
                return new { error = $"Element with name '{elementName}' not found in {filePath}" };

            if (dataSource != null) target.SetAttributeValue("data-source", dataSource);
            if (dataSourcePath != null) target.SetAttributeValue("data-source-path", dataSourcePath);

            // <Bindings> is written without a namespace prefix; the importer matches by local name.
            var bindings = target.Elements().FirstOrDefault(e => e.Name.LocalName == "Bindings");
            if (bindings == null)
            {
                bindings = new XElement("Bindings");
                target.AddFirst(bindings);
            }

            var binding = bindings.Elements().FirstOrDefault(e =>
                e.Name.LocalName == "DataBinding" &&
                string.Equals((string)e.Attribute("property"), property, System.StringComparison.Ordinal));

            bool existed = binding != null;
            if (!existed)
            {
                binding = new XElement(EngineNs + "DataBinding");
                bindings.Add(binding);
            }

            binding.SetAttributeValue("property", property);
            if (mode != null) binding.SetAttributeValue("binding-mode", mode);
            foreach (var kv in extras)
                binding.SetAttributeValue(kv.Key, kv.Value);

            File.WriteAllText(filePath, xdoc.ToString(), SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(filePath);

            return new
            {
                success = true,
                path = filePath,
                elementName,
                property,
                bindingMode = mode,
                dataSource,
                dataSourcePath,
                action = existed ? "updated" : "added"
            };
#endif
        }

        public static object UitkRuntimeBindingList(string filePath)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            XDocument xdoc;
            try
            {
                xdoc = XDocument.Parse(File.ReadAllText(filePath, System.Text.Encoding.UTF8));
            }
            catch (System.Exception ex)
            {
                return new { error = $"Failed to parse UXML: {ex.Message}" };
            }

            var elements = new System.Collections.Generic.List<object>();
            if (xdoc.Root != null)
            {
                foreach (var el in xdoc.Root.DescendantsAndSelf())
                {
                    if (el.Name.LocalName == "Bindings") continue;

                    var dataSource = (string)el.Attribute("data-source");
                    var dataSourcePath = (string)el.Attribute("data-source-path");
                    var bindingsNode = el.Elements().FirstOrDefault(e => e.Name.LocalName == "Bindings");
                    if (dataSource == null && dataSourcePath == null && bindingsNode == null) continue;

                    var bindings = bindingsNode == null
                        ? new object[0]
                        : bindingsNode.Elements().Select(b => (object)new
                        {
                            bindingType = b.Name.LocalName,
                            property = (string)b.Attribute("property"),
                            bindingMode = (string)b.Attribute("binding-mode"),
                            attributes = b.Attributes()
                                .Where(a => !a.IsNamespaceDeclaration)
                                .ToDictionary(a => a.Name.LocalName, a => a.Value)
                        }).ToArray();

                    elements.Add(new
                    {
                        elementType = el.Name.LocalName,
                        elementName = (string)el.Attribute("name"),
                        dataSource,
                        dataSourcePath,
                        bindingCount = bindings.Length,
                        bindings
                    });
                }
            }

            return new { path = filePath, count = elements.Count, elements };
        }

        // ============================ UXML upgrade (Unity 6000.3+) ============================

        public static object UitkUxmlUpgrade(
            string filePath = null,
            string folder = null,
            string upgraderNames = null,
            bool listOnly = false,
            int limit = 200)
        {
            // UxmlUpgradeService is documented as available from 6000.3 on, but some 6000.3 builds don't
            // actually have it, so this API is bound via reflection rather than a compile-time reference.
            var serviceType = FindEditorUiType("UnityEditor.UIElements.UxmlUpgradeService");
            var upgraderType = FindEditorUiType("UnityEditor.UIElements.IUxmlUpgrader");
            if (serviceType == null || upgraderType == null)
                return UxmlUpgradeUnavailable(
                    "UnityEditor.UIElements.UxmlUpgradeService is not present. The API is documented for Unity 6000.3+ but only ships in some builds of it.");

            var assetListType = typeof(System.Collections.Generic.List<VisualTreeAsset>);
            var upgraderListType = typeof(System.Collections.Generic.List<>).MakeGenericType(upgraderType);
            var upgradersProp = serviceType.GetProperty("upgraders");
            var applyAllMethod = serviceType.GetMethod("ApplyUpgrades", new[] { assetListType });
            var applySelectedMethod = serviceType.GetMethod("ApplyUpgrades", new[] { assetListType, upgraderListType });
            var getByNameMethod = serviceType.GetMethod("GetUpgraderByName", new[] { typeof(string) });
            var isEnabledMethod = serviceType.GetMethod("IsUpgraderEnabled", new[] { upgraderType });
            if (upgradersProp == null || applyAllMethod == null)
                return UxmlUpgradeUnavailable(
                    "UxmlUpgradeService exists but lacks the expected 'upgraders' property or ApplyUpgrades(List<VisualTreeAsset>) method.");

            var paths = new System.Collections.Generic.List<string>();

            if (!string.IsNullOrEmpty(filePath))
            {
                if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
                if (!File.Exists(filePath))
                    return new { error = $"File not found: {filePath}" };
                paths.Add(filePath);
            }
            else if (!string.IsNullOrEmpty(folder))
            {
                if (Validate.SafePath(folder, "folder") is object folderErr) return folderErr;
                foreach (var guid in AssetDatabase.FindAssets("t:VisualTreeAsset", new[] { folder }))
                {
                    if (paths.Count >= limit) break;
                    var p = AssetDatabase.GUIDToAssetPath(guid);
                    if (p.EndsWith(".uxml", System.StringComparison.OrdinalIgnoreCase))
                        paths.Add(p);
                }
                paths.Sort();
            }
            else if (!listOnly)
            {
                return new { error = "Provide filePath or folder (or set listOnly=true to inspect available upgraders)" };
            }

            object service;
            try
            {
                service = System.Activator.CreateInstance(serviceType);
            }
            catch (System.Exception ex)
            {
                return new { error = $"Failed to create UxmlUpgradeService: {(ex.InnerException ?? ex).Message}" };
            }

            var nameProp = upgraderType.GetProperty("name");
            var descProp = upgraderType.GetProperty("description");

            var registered = new System.Collections.Generic.List<object>();
            if (upgradersProp.GetValue(service) is System.Collections.IEnumerable sequence)
                foreach (var u in sequence)
                    if (u != null) registered.Add(u);

            var enabledNames = new System.Collections.Generic.List<string>();
            var upgraderInfo = new System.Collections.Generic.List<object>();
            foreach (var u in registered)
            {
                var upgraderName = ReadUpgraderString(nameProp, u) ?? u.GetType().Name;
                // A build without IsUpgraderEnabled can't report this flag; treat that kind of upgrader as
                // enabled — that's exactly how ApplyUpgrades treats them anyway.
                bool enabled = isEnabledMethod == null
                    || (isEnabledMethod.Invoke(service, new[] { u }) is bool flag && flag);
                if (enabled) enabledNames.Add(upgraderName);
                upgraderInfo.Add(new { name = upgraderName, description = ReadUpgraderString(descProp, u), enabled });
            }

            if (listOnly)
                return new { listOnly = true, upgraders = upgraderInfo.ToArray(), candidateAssets = paths.ToArray(), count = paths.Count };

            System.Collections.IList selected = null;
            var selectedNames = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrEmpty(upgraderNames))
            {
                if (getByNameMethod == null || applySelectedMethod == null)
                    return UxmlUpgradeUnavailable(
                        "This editor's UxmlUpgradeService cannot run a named subset of upgraders; omit upgraderNames to run every enabled upgrader.");

                selected = (System.Collections.IList)System.Activator.CreateInstance(upgraderListType);
                foreach (var raw in upgraderNames.Split(','))
                {
                    var wanted = raw.Trim();
                    if (wanted.Length == 0) continue;
                    var found = getByNameMethod.Invoke(service, new object[] { wanted });
                    if (found == null)
                        return new
                        {
                            error = $"Upgrader '{wanted}' not found",
                            availableUpgraders = registered.Select(u => ReadUpgraderString(nameProp, u)).ToArray()
                        };
                    selected.Add(found);
                    selectedNames.Add(ReadUpgraderString(nameProp, found) ?? wanted);
                }
                if (selected.Count == 0)
                    return new { error = "upgraderNames contained no usable names" };
            }

            var assets = new System.Collections.Generic.List<VisualTreeAsset>();
            var before = new System.Collections.Generic.Dictionary<string, string>();
            foreach (var p in paths)
            {
                var vta = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(p);
                if (vta == null)
                    return new { error = $"VisualTreeAsset not found (is it a valid .uxml?): {p}" };
                WorkflowManager.SnapshotObject(vta);
                before[p] = File.ReadAllText(p, System.Text.Encoding.UTF8);
                assets.Add(vta);
            }

            if (assets.Count == 0)
                return new { error = "No .uxml assets matched the given filePath/folder" };

            try
            {
                if (selected != null) applySelectedMethod.Invoke(service, new object[] { assets, selected });
                else applyAllMethod.Invoke(service, new object[] { assets });
            }
            catch (System.Exception ex)
            {
                return new { error = $"UXML upgrade failed: {(ex.InnerException ?? ex).Message}" };
            }

            AssetDatabase.SaveAssets();

            // Reports per-file whether the upgrader actually rewrote the .uxml source, rather than assuming it did.
            int changedCount = 0;
            var results = new System.Collections.Generic.List<object>();
            foreach (var p in paths)
            {
                AssetDatabase.ImportAsset(p);
                var after = File.Exists(p) ? File.ReadAllText(p, System.Text.Encoding.UTF8) : null;
                bool changed = after != null && !string.Equals(after, before[p], System.StringComparison.Ordinal);
                if (changed) changedCount++;
                results.Add(new { path = p, changed });
            }

            return new
            {
                success = true,
                listOnly = false,
                upgradersRun = selected != null ? selectedNames.ToArray() : enabledNames.ToArray(),
                upgraders = upgraderInfo.ToArray(),
                assets = results,
                changedCount
            };
        }

        // ============================ World-space panels (Unity 6000.2+) ============================

        public static object UitkWorldspacePanelCreate(
            string name = "WorldSpaceUI",
            string uxmlPath = null,
            string panelSettingsPath = null,
            string sizeMode = null,
            float? worldSpaceSizeX = null,
            float? worldSpaceSizeY = null,
            string pivot = null,
            string pivotReferenceSize = null,
            bool setPanelRenderMode = true,
            string parentName = null,
            int parentInstanceId = 0,
            string parentPath = null, string parentEntityId = null)
        {
#if !UNITY_6000_2_OR_NEWER
            return RequiresUnity("6000.2", "world-space UI Toolkit panels", new[] { "uitoolkit_document" });
#else
            VisualTreeAsset vta = null;
            if (!string.IsNullOrEmpty(uxmlPath))
            {
                if (Validate.SafePath(uxmlPath, "uxmlPath") is object uxmlErr) return uxmlErr;
                vta = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(uxmlPath);
                if (vta == null) return new { error = $"VisualTreeAsset not found: {uxmlPath}" };
            }

            PanelSettings ps = null;
            if (!string.IsNullOrEmpty(panelSettingsPath))
            {
                if (Validate.SafePath(panelSettingsPath, "panelSettingsPath") is object psErr) return psErr;
                ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelSettingsPath);
                if (ps == null) return new { error = $"PanelSettings not found: {panelSettingsPath}" };
            }

            GameObject parent = null;
            if (!string.IsNullOrEmpty(parentName) || parentInstanceId != 0 || !string.IsNullOrEmpty(parentPath) || UnityObjectIdUtility.IsGivenEntityId(parentEntityId))
            {
                parent = GameObjectFinder.Find(parentName, parentInstanceId, parentPath, entityId: parentEntityId);
                if (parent == null)
                    return new { error = $"Parent not found: {parentName ?? parentPath ?? parentEntityId}" };
            }

            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent.transform, false);

#if UNITY_6000_5_OR_NEWER
            Component panel = go.AddComponent<PanelRenderer>();
            const string componentUsed = "PanelRenderer";
#else
            Component panel = go.AddComponent<UIDocument>();
            const string componentUsed = "UIDocument";
#endif
            if (panel == null)
            {
                UnityEngine.Object.DestroyImmediate(go);
                return new { error = $"Failed to add {componentUsed} component to '{name}'" };
            }

            // PanelRenderer and UIDocument share the same property names, but different enum types
            // (UIDocument.WorldSpaceSizeMode is a nested type on 6000.2-6000.4, becoming a top-level type on 6000.5),
            // so every enum/asset assignment goes through reflection to stay version-agnostic.
            if (vta != null) TrySetPanelProperty(panel, "visualTreeAsset", vta);
            if (ps != null) TrySetPanelProperty(panel, "panelSettings", ps);

            foreach (var pair in new[]
                     {
                         new[] { "worldSpaceSizeMode", sizeMode },
                         new[] { "pivot", pivot },
                         new[] { "pivotReferenceSize", pivotReferenceSize }
                     })
            {
                var enumErr = TrySetPanelEnum(panel, pair[0], pair[1]);
                if (enumErr != null)
                {
                    UnityEngine.Object.DestroyImmediate(go);
                    return new { error = enumErr };
                }
            }

            if (worldSpaceSizeX.HasValue || worldSpaceSizeY.HasValue)
            {
                var current = TryGetPanelProperty(panel, "worldSpaceSize") is Vector2 v ? v : Vector2.zero;
                TrySetPanelProperty(panel, "worldSpaceSize",
                    new Vector2(worldSpaceSizeX ?? current.x, worldSpaceSizeY ?? current.y));
            }

            bool renderModeChanged = false;
            if (setPanelRenderMode && ps != null)
                renderModeChanged = TrySetWorldSpaceRenderMode(ps);

            Undo.RegisterCreatedObjectUndo(go, "Create World-Space UI Panel");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            var appliedSize = TryGetPanelProperty(panel, "worldSpaceSize") is Vector2 sz ? sz : Vector2.zero;
            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                component = componentUsed,
                visualTreeAsset = vta != null ? AssetDatabase.GetAssetPath(vta) : null,
                panelSettings = ps != null ? AssetDatabase.GetAssetPath(ps) : null,
                worldSpaceSizeMode = TryGetPanelProperty(panel, "worldSpaceSizeMode")?.ToString(),
                worldSpaceSize = new { x = appliedSize.x, y = appliedSize.y },
                pivot = TryGetPanelProperty(panel, "pivot")?.ToString(),
                pivotReferenceSize = TryGetPanelProperty(panel, "pivotReferenceSize")?.ToString(),
                panelRenderModeSetToWorldSpace = renderModeChanged
            };
#endif
        }

        public static object UitkWorldspacePanelGet(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !UNITY_6000_2_OR_NEWER
            return RequiresUnity("6000.2", "world-space UI Toolkit panels", new[] { "uitoolkit_document" });
#else
            var go = GameObjectFinder.Find(name, instanceId, path, entityId: entityId);
            if (go == null)
                return new { error = $"GameObject not found: {name ?? path ?? entityId}" };

            Component panel = null;
            string componentUsed = null;
#if UNITY_6000_5_OR_NEWER
            panel = go.GetComponent<PanelRenderer>();
            if (panel != null) componentUsed = "PanelRenderer";
#endif
            if (panel == null)
            {
                panel = go.GetComponent<UIDocument>();
                if (panel != null) componentUsed = "UIDocument";
            }

            if (panel == null)
                return new { error = $"No PanelRenderer or UIDocument component on '{go.name}'" };

            var ps = TryGetPanelProperty(panel, "panelSettings") as PanelSettings;
            var vta = TryGetPanelProperty(panel, "visualTreeAsset") as VisualTreeAsset;
            var size = TryGetPanelProperty(panel, "worldSpaceSize") is Vector2 v ? v : Vector2.zero;

            string renderMode = null;
            if (ps != null)
            {
                var rmProp = new SerializedObject(ps).FindProperty("m_RenderMode");
                if (rmProp != null) renderMode = rmProp.intValue == 1 ? "WorldSpace" : "ScreenSpaceOverlay";
            }

            return new
            {
                gameObject = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                component = componentUsed,
                visualTreeAsset = vta != null ? AssetDatabase.GetAssetPath(vta) : null,
                panelSettings = ps != null ? AssetDatabase.GetAssetPath(ps) : null,
                panelRenderMode = renderMode,
                worldSpaceSizeMode = TryGetPanelProperty(panel, "worldSpaceSizeMode")?.ToString(),
                worldSpaceSize = new { x = size.x, y = size.y },
                pivot = TryGetPanelProperty(panel, "pivot")?.ToString(),
                pivotReferenceSize = TryGetPanelProperty(panel, "pivotReferenceSize")?.ToString(),
                worldPosition = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z }
            };
#endif
        }

        // ============================ authoring-id (VisualElementReference input) ============================

        public static object UitkElementReferenceGet(string filePath, int maxTemplateDepth = 3)
        {
            if (Validate.SafePath(filePath, "filePath") is object pathErr) return pathErr;
            if (!File.Exists(filePath))
                return new { error = $"File not found: {filePath}" };

            var references = new System.Collections.Generic.List<object>();
            var unresolved = new System.Collections.Generic.List<string>();
            var visiting = new System.Collections.Generic.HashSet<string>();

            var collectErr = CollectAuthoringIds(filePath, new System.Collections.Generic.List<string>(),
                0, maxTemplateDepth, references, unresolved, visiting);
            if (collectErr != null) return new { error = collectErr };

            return new
            {
                path = filePath,
                count = references.Count,
                references,
                unresolvedTemplates = unresolved.Distinct().OrderBy(u => u).ToArray()
            };
        }

        // ============================ UITK private helpers ============================

        /// <summary>
        /// Gives a structured rejection for APIs that only exist on newer editors, so the caller gets an
        /// actionable response instead of a compile failure or a silent no-op.
        /// </summary>
        private static object RequiresUnity(string minVersion, string feature, string[] relatedSkills = null) => new
        {
            error = $"{feature} requires Unity {minVersion} or newer. This editor is {Application.unityVersion}.",
            errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
            retryStrategy = SkillErrorResponse.Abort,
            suggestedFixes = new[]
            {
                new SuggestedFix
                {
                    action = "abort",
                    reason = $"The underlying Unity API is not present before {minVersion}; upgrade the editor or use an alternative skill."
                }
            },
            relatedSkills = relatedSkills ?? new string[0],
            requiredUnityVersion = minVersion,
            currentUnityVersion = Application.unityVersion
        };

        /// <summary>Parses a JSON object of additional XML attributes, rejecting any key that isn't a valid XML name.</summary>
        private static System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>
            ParseAttributeJson(string json, out string error)
        {
            error = null;
            var result = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>();
            if (string.IsNullOrWhiteSpace(json)) return result;

            Newtonsoft.Json.Linq.JObject parsed;
            try
            {
                parsed = Newtonsoft.Json.Linq.JObject.Parse(json);
            }
            catch (System.Exception ex)
            {
                error = $"extraAttributes must be a JSON object like {{\"update-trigger\":\"OnSourceChanged\"}}: {ex.Message}";
                return result;
            }

            foreach (var prop in parsed.Properties())
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(prop.Name, @"^[A-Za-z_][\w.-]*$"))
                {
                    error = $"extraAttributes key '{prop.Name}' is not a valid XML attribute name";
                    return result;
                }
                result.Add(new System.Collections.Generic.KeyValuePair<string, string>(
                    prop.Name, prop.Value?.ToString() ?? ""));
            }
            return result;
        }

        private static readonly System.Text.RegularExpressions.Regex ValidIdentifierPattern =
            new System.Text.RegularExpressions.Regex(@"^[A-Za-z_][A-Za-z0-9_]*$");

        /// <summary>
        /// Resolves a runtime UI Toolkit element type name (e.g. "Button", "TextField") under
        /// UnityEngine.UIElements — the exact namespace the generated runtime script actually imports.
        /// Falls back to scanning loaded assemblies when that fails, because some controls (ListView,
        /// TreeView, etc.) have changed their owning assembly across Unity versions. Returns null when the
        /// name doesn't resolve to a VisualElement-derived type.
        /// </summary>
        private static System.Type ResolveVisualElementType(string typeName)
        {
            if (string.IsNullOrEmpty(typeName)) return null;

            var type = typeof(VisualElement).Assembly.GetType($"UnityEngine.UIElements.{typeName}");
            if (type == null)
            {
                foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                {
                    type = asm.GetType($"UnityEngine.UIElements.{typeName}", false);
                    if (type != null) break;
                }
            }
            return type != null && typeof(VisualElement).IsAssignableFrom(type) ? type : null;
        }

        /// <summary>
        /// Resolves an editor-side UI Toolkit type by full name. These types have migrated between
        /// UnityEditor.dll and UnityEditor.UIElementsModule.dll across versions, so this falls back to
        /// scanning loaded assemblies before giving up.
        /// </summary>
        private static System.Type FindEditorUiType(string fullName)
        {
            var type = System.Type.GetType($"{fullName}, UnityEditor.UIElementsModule")
                       ?? System.Type.GetType($"{fullName}, UnityEditor");
            if (type != null) return type;

            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                type = asm.GetType(fullName, false);
                if (type != null) return type;
            }
            return null;
        }

        private static string ReadUpgraderString(System.Reflection.PropertyInfo property, object upgrader)
            => property != null && property.CanRead ? property.GetValue(upgrader) as string : null;

        /// <summary>
        /// A structured rejection for the UXML upgrade API: Unity's docs say it's available from 6000.3 on,
        /// but not every 6000.3 build has it, so it can also be missing on an editor whose version is
        /// otherwise new enough.
        /// </summary>
        private static object UxmlUpgradeUnavailable(string detail) => new
        {
            error = $"Batch UXML upgrade is unavailable in this editor ({Application.unityVersion}). {detail}",
            errorCode = SkillErrorCode.SemanticInvalid.ToWireString(),
            retryStrategy = SkillErrorResponse.Abort,
            suggestedFixes = new[]
            {
                new SuggestedFix
                {
                    action = "abort",
                    reason = "Edit the UXML directly with uitoolkit (action='file_read' / 'file_write'), or run the upgrade in an editor whose UI Toolkit module ships UxmlUpgradeService."
                }
            },
            relatedSkills = new[] { "uitoolkit" },
            requiredUnityVersion = "6000.3",
            currentUnityVersion = Application.unityVersion
        };

        private static object TryGetPanelProperty(object target, string propertyName)
        {
            if (target == null) return null;
            var prop = target.GetType().GetProperty(propertyName);
            return (prop == null || !prop.CanRead) ? null : prop.GetValue(target);
        }

        private static bool TrySetPanelProperty(object target, string propertyName, object value)
        {
            if (target == null) return false;
            var prop = target.GetType().GetProperty(propertyName);
            if (prop == null || !prop.CanWrite) return false;
            prop.SetValue(target, value);
            return true;
        }

        /// <summary>Sets an enum-typed property by name. Returns null on success, otherwise an error message.</summary>
        private static string TrySetPanelEnum(object target, string propertyName, string value)
        {
            if (string.IsNullOrEmpty(value)) return null;
            var prop = target?.GetType().GetProperty(propertyName);
            if (prop == null || !prop.PropertyType.IsEnum || !prop.CanWrite)
                return $"'{propertyName}' is not available on this Unity version ({Application.unityVersion})";
            try
            {
                prop.SetValue(target, System.Enum.Parse(prop.PropertyType, value.Trim(), true));
                return null;
            }
            catch (System.Exception)
            {
                return $"Invalid {propertyName} '{value}'. Valid values: {string.Join(", ", System.Enum.GetNames(prop.PropertyType))}";
            }
        }

        /// <summary>Switches a PanelSettings asset to world-space render mode. Returns true if a change occurred.</summary>
        private static bool TrySetWorldSpaceRenderMode(PanelSettings settings)
        {
            var so = new SerializedObject(settings);
            var prop = so.FindProperty("m_RenderMode");
            if (prop == null || prop.intValue == 1) return false;

            WorkflowManager.SnapshotObject(settings);
            Undo.RecordObject(settings, "Set PanelSettings World Space");
            prop.intValue = 1;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return true;
        }

        /// <summary>
        /// Walks a UXML file collecting authoring-ids, and recurses into &lt;Instance&gt; nodes so that nested
        /// elements can report their full authoring-id path.
        /// </summary>
        private static string CollectAuthoringIds(
            string uxmlPath,
            System.Collections.Generic.List<string> prefix,
            int depth,
            int maxDepth,
            System.Collections.Generic.List<object> output,
            System.Collections.Generic.List<string> unresolved,
            System.Collections.Generic.HashSet<string> visiting)
        {
            if (!File.Exists(uxmlPath))
            {
                unresolved.Add(uxmlPath);
                return null;
            }
            if (!visiting.Add(uxmlPath)) return null; // Circular template reference

            try
            {
                XDocument xdoc;
                try
                {
                    xdoc = XDocument.Parse(File.ReadAllText(uxmlPath, System.Text.Encoding.UTF8));
                }
                catch (System.Exception ex)
                {
                    return $"Failed to parse UXML '{uxmlPath}': {ex.Message}";
                }
                if (xdoc.Root == null) return null;

                // A <Template name="X" src="..."/> declaration used to resolve <Instance template="X"/>.
                var templates = new System.Collections.Generic.Dictionary<string, string>();
                foreach (var t in xdoc.Root.DescendantsAndSelf().Where(e => e.Name.LocalName == "Template"))
                {
                    var tName = (string)t.Attribute("name");
                    var src = (string)t.Attribute("src");
                    if (!string.IsNullOrEmpty(tName) && !string.IsNullOrEmpty(src) && !templates.ContainsKey(tName))
                        templates[tName] = src;
                }

                var baseDir = Path.GetDirectoryName(uxmlPath)?.Replace('\\', '/') ?? "";

                foreach (var el in xdoc.Root.DescendantsAndSelf())
                {
                    var idAttr = (string)el.Attribute("authoring-id");
                    if (string.IsNullOrEmpty(idAttr)) continue;

                    var fullPath = new System.Collections.Generic.List<string>(prefix) { idAttr };
                    output.Add(new
                    {
                        elementType = el.Name.LocalName,
                        elementName = (string)el.Attribute("name"),
                        authoringId = idAttr,
                        authoringIdPath = fullPath.ToArray(),
                        depth,
                        sourceFile = uxmlPath
                    });

                    if (el.Name.LocalName != "Instance" || depth >= maxDepth) continue;

                    var templateName = (string)el.Attribute("template");
                    if (string.IsNullOrEmpty(templateName)) continue;
                    if (!templates.TryGetValue(templateName, out var src))
                    {
                        unresolved.Add(templateName);
                        continue;
                    }

                    var resolved = ResolveUxmlSrc(src, baseDir);
                    if (resolved == null)
                    {
                        unresolved.Add(src);
                        continue;
                    }

                    var err = CollectAuthoringIds(resolved, fullPath, depth + 1, maxDepth, output, unresolved, visiting);
                    if (err != null) return err;
                }
            }
            finally
            {
                visiting.Remove(uxmlPath);
            }
            return null;
        }

        /// <summary>Resolves a UXML src attribute (relative path or project path) to an asset path; returns null on failure.</summary>
        private static string ResolveUxmlSrc(string src, string baseDir)
        {
            if (string.IsNullOrEmpty(src)) return null;
            // A project:// URI carries a GUID; prefer it when present.
            if (src.StartsWith("project://", System.StringComparison.OrdinalIgnoreCase))
            {
                var guidMatch = System.Text.RegularExpressions.Regex.Match(src, @"guid=([0-9a-fA-F]{32})");
                if (!guidMatch.Success) return null;
                var byGuid = AssetDatabase.GUIDToAssetPath(guidMatch.Groups[1].Value);
                return string.IsNullOrEmpty(byGuid) ? null : byGuid;
            }

            var trimmed = src.Replace('\\', '/');
            if (trimmed.StartsWith("./", System.StringComparison.Ordinal)) trimmed = trimmed.Substring(2);

            if (trimmed.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("Packages/", System.StringComparison.OrdinalIgnoreCase))
                return File.Exists(trimmed) ? trimmed : null;

            var combined = string.IsNullOrEmpty(baseDir) ? trimmed : $"{baseDir}/{trimmed}";
            while (combined.Contains("/../"))
            {
                var idx = combined.IndexOf("/../", System.StringComparison.Ordinal);
                var head = combined.Substring(0, idx);
                var lastSlash = head.LastIndexOf('/');
                if (lastSlash < 0) return null;
                combined = head.Substring(0, lastSlash) + combined.Substring(idx + 3);
            }
            return File.Exists(combined) ? combined : null;
        }

        private static XElement FindXmlElementByName(XElement root, string elementName)
        {
            if (root == null) return null;
            var nameAttr = root.Attribute("name");
            if (nameAttr != null && nameAttr.Value == elementName)
                return root;
            foreach (var child in root.Elements())
            {
                var found = FindXmlElementByName(child, elementName);
                if (found != null) return found;
            }
            return null;
        }

        private static string FormatUssProperties(string properties)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var prop in properties.Split(';'))
            {
                var trimmed = prop.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                    sb.AppendLine($"    {trimmed};");
            }
            return sb.ToString().TrimEnd();
        }

        private static object InspectVisualElement(UnityEngine.UIElements.VisualElement element, int currentDepth, int maxDepth)
        {
            var typeName = element.GetType().Name;
            var elName = element.name;
            var classes = element.GetClasses().ToArray();
            var childCount = element.childCount;

            if (currentDepth >= maxDepth && childCount > 0)
            {
                return new
                {
                    type = typeName, name = elName,
                    classes, childCount,
                    note = $"[{childCount} children; truncated at depth {maxDepth}]"
                };
            }

            var children = new System.Collections.Generic.List<object>();
            for (int i = 0; i < element.childCount; i++)
                children.Add(InspectVisualElement(element[i], currentDepth + 1, maxDepth));

            return new { type = typeName, name = elName, classes, children };
        }
    }
}

// Producer:Betsy
