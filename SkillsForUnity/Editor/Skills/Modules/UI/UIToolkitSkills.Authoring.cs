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
    }
}

// Producer:Betsy
