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
