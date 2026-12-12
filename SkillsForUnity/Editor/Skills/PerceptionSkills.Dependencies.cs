using UnityEngine;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditorInternal;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class PerceptionSkills
    {
        private static object IsComponentEnabled(Component comp)
        {
            if (comp is Behaviour b) return b.enabled;
            if (comp is Renderer r) return r.enabled;
            if (comp is Collider c) return c.enabled;
            return null;
        }

        public static object SceneExportReport(
            string savePath = "Assets/Docs/SceneReport.md",
            int maxDepth = 10,
            int maxObjects = 500)
        {
            if (Validate.SafePath(savePath, "savePath") is object pathErr0) return pathErr0;

            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            // Include the DontDestroyOnLoad pseudo-scene roots, which SceneManager never lists.
            var roots = scene.GetRootGameObjects().Select(g => g.transform)
                .Concat(GameObjectFinder.GetDontDestroyOnLoadRoots().Select(g => g.transform))
                .ToArray();

            var objList = new List<(GameObject go, int depth)>();
            var queue = new Queue<(Transform t, int depth)>();
            foreach (var r in roots) queue.Enqueue((r, 0));
            while (queue.Count > 0 && objList.Count < maxObjects)
            {
                var (t, depth) = queue.Dequeue();
                objList.Add((t.gameObject, depth));
                if (depth + 1 <= maxDepth)
                    foreach (Transform child in t) queue.Enqueue((child, depth + 1));
            }

            var allObjects = new GameObject[objList.Count];
            for (int i = 0; i < objList.Count; i++)
                allObjects[i] = objList[i].go;
            var edges = CollectDependencyEdges(allObjects);

            var codeEdges = CollectCodeDependencies();

            var allEdges = new List<DependencyEdge>(edges);
            allEdges.AddRange(codeEdges);
            var reverseIndex = allEdges.GroupBy(e => e.toObject).ToDictionary(g => g.Key, g => g.ToList());

            var sb = new StringBuilder();
            sb.AppendLine($"# Scene Report: {scene.name}");
            int userScriptCount = 0;
            var userMonos = new List<(string objPath, MonoBehaviour mb)>();
            var componentBuffer = new List<Component>(8);
            var componentNamesBuilder = new StringBuilder(64);
            foreach (var (go, _) in objList)
            {
                componentBuffer.Clear();
                go.GetComponents(componentBuffer);
                foreach (var component in componentBuffer)
                {
                    if (component is MonoBehaviour mono && mono != null && IsUserScript(mono.GetType()))
                    {
                        userScriptCount++;
                        userMonos.Add((GameObjectFinder.GetCachedPath(go), mono));
                    }
                }
            }
            sb.AppendLine($"> Generated: {DateTime.Now:yyyy-MM-dd HH:mm} | Objects: {objList.Count} | User Scripts: {userScriptCount} | References: {allEdges.Count}");
            sb.AppendLine();

            // Built-in components emit only the name; user scripts emit name*
            sb.AppendLine("## Hierarchy");
            sb.AppendLine();
            foreach (var (go, depth) in objList)
            {
                var indent = new string(' ', depth * 2);
                componentBuffer.Clear();
                go.GetComponents(componentBuffer);
                componentNamesBuilder.Clear();
                bool isFirstComponent = true;
                foreach (var component in componentBuffer)
                {
                    if (component == null || component is Transform)
                        continue;

                    var typeName = component.GetType().Name;
                    if (component is MonoBehaviour mono && mono != null && IsUserScript(mono.GetType()))
                        typeName += "*";

                    if (!isFirstComponent)
                        componentNamesBuilder.Append(", ");
                    componentNamesBuilder.Append(typeName);
                    isFirstComponent = false;
                }

                var compStr = componentNamesBuilder.ToString();
                sb.AppendLine($"{indent}{go.name}{(compStr.Length > 0 ? $" [{compStr}]" : "")}");
            }
            sb.AppendLine();

            // List only user scripts, with field values
            if (userMonos.Count > 0)
            {
                sb.AppendLine("## Script Fields");
                sb.AppendLine();
                foreach (var (objPath, mb) in userMonos)
                {
                    sb.AppendLine($"### {mb.GetType().Name} (on: {objPath})");
                    sb.AppendLine();
                    sb.AppendLine("| Field | Type | Value |");
                    sb.AppendLine("|-------|------|-------|");
                    var so = new SerializedObject(mb);
                    var prop = so.GetIterator();
                    bool enter = true;
                    while (prop.NextVisible(enter))
                    {
                        enter = false;
                        if (SkipFields.Contains(prop.name) || prop.propertyType == SerializedPropertyType.ArraySize) continue;
                        string ft = prop.propertyType.ToString();
                        string val = "";
                        if (prop.propertyType == SerializedPropertyType.ObjectReference)
                        {
                            if (prop.objectReferenceValue != null)
                            {
                                var refObj = prop.objectReferenceValue;
                                ft = refObj.GetType().Name;
                                val = GetObjectReferencePath(refObj) ?? refObj.name;
                            }
                            else val = "null";
                        }
                        else val = GetSerializedValue(prop);
                        sb.AppendLine($"| {prop.name} | {ft} | {val} |");
                    }
                    sb.AppendLine();
                }
            }

            if (codeEdges.Count > 0)
            {
                sb.AppendLine("## Code Dependencies (C# source analysis)");
                sb.AppendLine();
                var byFrom = codeEdges.GroupBy(e => e.fromScript);
                foreach (var g in byFrom.OrderBy(g => g.Key))
                {
                    sb.AppendLine($"### {g.Key}");
                    foreach (var e in g)
                        sb.AppendLine($"- → **{e.toObject}** via `{e.fieldName}` ({e.fieldType})");
                    sb.AppendLine();
                }
            }

            // Dependency graph: serialized references and code dependencies merged
            if (allEdges.Count > 0)
            {
                sb.AppendLine("## Dependency Graph");
                sb.AppendLine();
                sb.AppendLine("| From | To | Type | Source | Detail |");
                sb.AppendLine("|------|----|------|--------|--------|");
                foreach (var e in allEdges.OrderBy(e => e.fromObject).ThenBy(e => e.toObject))
                    sb.AppendLine($"| {e.fromScript} | {e.toObject} | {e.fieldType} | {e.source} | {e.fieldName} |");
                sb.AppendLine();
            }

            sb.AppendLine("---");
            sb.AppendLine($"*Generated: {DateTime.Now:yyyy-MM-dd HH:mm}*");

            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(savePath, sb.ToString(), SkillsCommon.Utf8NoBom);
            AssetDatabase.ImportAsset(savePath);

            return new
            {
                success = true,
                savedTo = savePath,
                objectCount = objList.Count,
                userScriptCount,
                referenceCount = allEdges.Count,
                codeReferenceCount = codeEdges.Count
            };
        }

        private static bool IsUserScript(Type type)
        {
            if (type == null) return false;
            var ns = type.Namespace;
            if (string.IsNullOrEmpty(ns)) return true; // No namespace is treated as a user script
            return !ns.StartsWith("UnityEngine") && !ns.StartsWith("Unity.") &&
                   !ns.StartsWith("TMPro") && !ns.StartsWith("UnityEditor");
        }

        private static string GetSerializedValue(SerializedProperty prop)
        {
            switch (prop.propertyType)
            {
                case SerializedPropertyType.Integer: return prop.intValue.ToString();
                case SerializedPropertyType.Float: return prop.floatValue.ToString("G4");
                case SerializedPropertyType.Boolean: return prop.boolValue.ToString();
                case SerializedPropertyType.String:
                    var s = prop.stringValue;
                    return s != null && s.Length > 60 ? s.Substring(0, 57) + "..." : (s ?? "");
                case SerializedPropertyType.Enum:
                    return prop.enumDisplayNames != null && prop.enumValueIndex >= 0 && prop.enumValueIndex < prop.enumDisplayNames.Length
                        ? prop.enumDisplayNames[prop.enumValueIndex] : prop.enumValueIndex.ToString();
                case SerializedPropertyType.Vector2: return FormatVec(prop.vector2Value);
                case SerializedPropertyType.Vector3: return FormatVec(prop.vector3Value);
                case SerializedPropertyType.Vector4: return FormatVec(prop.vector4Value);
                case SerializedPropertyType.Color: var c = prop.colorValue; return $"({c.r:F2},{c.g:F2},{c.b:F2},{c.a:F2})";
                case SerializedPropertyType.LayerMask: return prop.intValue.ToString();
                default:
                    return prop.isArray ? $"{prop.arrayElementType}[{prop.arraySize}]" : prop.propertyType.ToString();
            }
        }

        private static string GetObjectReferencePath(UnityEngine.Object referenceObject)
        {
            if (referenceObject is GameObject referenceGameObject)
                return GameObjectFinder.GetCachedPath(referenceGameObject);
            if (referenceObject is Component referenceComponent)
                return GameObjectFinder.GetCachedPath(referenceComponent.gameObject);
            return null;
        }

        private static int CountSubtreeObjects(Transform root)
        {
            int count = 0;
            var stack = new Stack<Transform>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                count++;
                foreach (Transform child in current)
                    stack.Push(child);
            }

            return count;
        }

        // Regexes used for C# code-level dependency detection
        private static readonly System.Text.RegularExpressions.Regex RxGetComponent =
            new System.Text.RegularExpressions.Regex(@"(?:Get|Add)Component(?:InChildren|InParent|s)?<(\w+)>", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxFindObject =
            new System.Text.RegularExpressions.Regex(@"FindObject(?:OfType|sOfType|sByType)?<(\w+)>", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxSendMessage =
            new System.Text.RegularExpressions.Regex(@"(?:SendMessage|BroadcastMessage)\s*\(\s*""(\w+)""", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxFieldRef =
            new System.Text.RegularExpressions.Regex(@"(?:public|private|protected|\[SerializeField\])\s+(\w+)\s+\w+\s*[;=]", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxSingleton =
            new System.Text.RegularExpressions.Regex(@"([A-Z]\w+)\s*\.\s*[Ii]nstance\b", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxStaticAccess =
            new System.Text.RegularExpressions.Regex(@"([A-Z]\w+)\s*\.\s*[A-Z]\w*\s*[\(;,\)]", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxNewInstance =
            new System.Text.RegularExpressions.Regex(@"new\s+(\w+)\s*\(", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxGenericArg =
            new System.Text.RegularExpressions.Regex(@"<(\w+)>\s*\(", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxInheritance =
            new System.Text.RegularExpressions.Regex(@"class\s+(\w+)\s*:\s*([\w\s,]+?)\s*\{", System.Text.RegularExpressions.RegexOptions.Compiled);
        private static readonly System.Text.RegularExpressions.Regex RxTypeCheck =
            new System.Text.RegularExpressions.Regex(@"(?:typeof|is|as)\s*[\(<]\s*(\w+)\s*[\)>]?", System.Text.RegularExpressions.RegexOptions.Compiled);
        // Matches strings (group 1) or comments (groups 2/3): strings are kept, comments are stripped.
        private static readonly System.Text.RegularExpressions.Regex RxComment =
            new System.Text.RegularExpressions.Regex(@"(""(?:[^""\\]|\\.)*"")|(/\*[\s\S]*?\*/)|(//.*?$)",
                System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.Multiline);
        private static readonly System.Text.RegularExpressions.Regex RxMethodDecl =
            new System.Text.RegularExpressions.Regex(@"(?:(?:public|private|protected|internal|static|virtual|override|abstract|async)\s+)*(?:void|bool|int|float|string|IEnumerator|object|[A-Z]\w*)\s+([A-Z]\w*)\s*\(", System.Text.RegularExpressions.RegexOptions.Compiled);

        private static List<DependencyEdge> CollectCodeDependenciesLegacy()
        {
            var edges = new List<DependencyEdge>();
            var scriptGuids = AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets" });

            // First collect all user class names (MonoBehaviour, ScriptableObject, plain classes, etc.)
            var userClassNames = new HashSet<string>();
            var userScriptPaths = new List<(string path, string className)>();
            foreach (var guid in scriptGuids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (script == null) continue;
                var scriptClass = script.GetClass();
                if (scriptClass != null && IsUserScript(scriptClass))
                {
                    userClassNames.Add(scriptClass.Name);
                    userScriptPaths.Add((path, scriptClass.Name));
                }
            }
            if (userClassNames.Count == 0) return edges;

            foreach (var (path, className) in userScriptPaths)
            {
                string rawSource;
                try { rawSource = File.ReadAllText(path, System.Text.Encoding.UTF8); } catch { continue; }

                // Strip comments to avoid false positives (string literals kept, character offsets unchanged)
                var source = RxComment.Replace(rawSource, m => m.Groups[1].Success ? m.Value : new string(' ', m.Length));

                // Build a line->method index for method-level granularity
                var methodAtLine = BuildMethodIndex(source);

                void AddEdge(string target, string pattern, string edgeType, int charIndex)
                {
                    if (target != className && userClassNames.Contains(target))
                    {
                        var method = GetMethodAtPos(source, charIndex, methodAtLine);
                        var location = method != null ? $"{className}.{method}" : className;
                        edges.Add(new DependencyEdge { fromObject = className, fromScript = location, fieldName = pattern, fieldType = edgeType, toObject = target, source = "code" });
                    }
                }

                // GetComponent<T> / GetComponentInChildren<T>
                foreach (System.Text.RegularExpressions.Match m in RxGetComponent.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value, "GetComponent", m.Index);

                // FindObjectOfType<T>
                foreach (System.Text.RegularExpressions.Match m in RxFindObject.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value, "FindObject", m.Index);

                // SendMessage / BroadcastMessage
                foreach (System.Text.RegularExpressions.Match m in RxSendMessage.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value, "Message", m.Index);

                // References a field of another user class
                foreach (System.Text.RegularExpressions.Match m in RxFieldRef.Matches(source))
                    AddEdge(m.Groups[1].Value, $"field:{m.Groups[1].Value}", "FieldReference", m.Index);

                // Singleton access: ClassName.Instance (PascalCase only)
                foreach (System.Text.RegularExpressions.Match m in RxSingleton.Matches(source))
                    AddEdge(m.Groups[1].Value, $"{m.Groups[1].Value}.Instance", "Singleton", m.Index);

                // Static member access: PascalCase.PascalCase (both sides must start uppercase)
                foreach (System.Text.RegularExpressions.Match m in RxStaticAccess.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value.TrimEnd('(', ';', ',', ')').Trim(), "StaticAccess", m.Index);

                // new ClassName()
                foreach (System.Text.RegularExpressions.Match m in RxNewInstance.Matches(source))
                    AddEdge(m.Groups[1].Value, $"new {m.Groups[1].Value}()", "Instantiation", m.Index);

                // Generic type argument: SomeMethod<ClassName>()
                foreach (System.Text.RegularExpressions.Match m in RxGenericArg.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value.TrimEnd('('), "GenericArg", m.Index);

                // Inheritance: class X : BaseClass, IInterface (use Matches for full matching in multi-class files)
                foreach (System.Text.RegularExpressions.Match inhMatch in RxInheritance.Matches(source))
                {
                    var declaredClass = inhMatch.Groups[1].Value;
                    foreach (var baseType in inhMatch.Groups[2].Value.Split(','))
                    {
                        var trimmed = baseType.Trim();
                        if (trimmed != declaredClass && userClassNames.Contains(trimmed))
                            edges.Add(new DependencyEdge { fromObject = declaredClass, fromScript = declaredClass, fieldName = $"extends:{trimmed}", fieldType = "Inheritance", toObject = trimmed, source = "code" });
                    }
                }

                // typeof(T) / is T / as T
                foreach (System.Text.RegularExpressions.Match m in RxTypeCheck.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value.Trim(), "TypeCheck", m.Index);
            }

            return edges.GroupBy(e => $"{e.fromScript}→{e.toObject}:{e.fieldName}")
                .Select(g => g.First()).ToList();
        }

        private static CodeDependencyCache GetOrBuildCodeDependencyInventory()
        {
            if (_codeDependencyCache != null && !_codeDependencyCacheDirty)
                return _codeDependencyCache;

            var cache = new CodeDependencyCache();
            var scriptGuids = AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets" });
            foreach (var guid in scriptGuids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (script == null) continue;

                var scriptClass = script.GetClass();
                if (scriptClass == null || !IsUserScript(scriptClass))
                    continue;

                cache.UserClassNames.Add(scriptClass.Name);
                cache.Scripts.Add(new CodeDependencyScriptInfo
                {
                    Path = path,
                    ClassName = scriptClass.Name
                });
            }

            _codeDependencyCache = cache;
            _codeDependencyCacheDirty = false;
            return cache;
        }

        private static List<DependencyEdge> CollectCodeDependencies()
        {
            var cache = GetOrBuildCodeDependencyInventory();
            if (cache.UserClassNames.Count == 0)
                return new List<DependencyEdge>();

            if (cache.AllEdges == null)
                cache.AllEdges = ParseCodeDependencies(cache.Scripts, cache.UserClassNames);

            return cache.AllEdges;
        }

        private static List<DependencyEdge> CollectCodeDependencies(HashSet<string> relevantScriptNames)
        {
            if (relevantScriptNames == null || relevantScriptNames.Count == 0)
                return new List<DependencyEdge>();

            var cache = GetOrBuildCodeDependencyInventory();
            if (cache.UserClassNames.Count == 0)
                return new List<DependencyEdge>();

            if (cache.AllEdges != null)
                return FilterCodeDependencies(cache.AllEdges, relevantScriptNames);

            var scopedScripts = cache.Scripts
                .Where(script => relevantScriptNames.Contains(script.ClassName))
                .ToList();

            if (scopedScripts.Count == 0)
                return new List<DependencyEdge>();

            return ParseCodeDependencies(scopedScripts, cache.UserClassNames);
        }

        private static List<DependencyEdge> ParseCodeDependencies(
            IReadOnlyList<CodeDependencyScriptInfo> scriptInfos,
            HashSet<string> userClassNames)
        {
            var edges = new List<DependencyEdge>();
            foreach (var scriptInfo in scriptInfos)
            {
                var path = scriptInfo.Path;
                var className = scriptInfo.ClassName;
                string rawSource;
                try { rawSource = File.ReadAllText(path, System.Text.Encoding.UTF8); } catch { continue; }

                var source = RxComment.Replace(rawSource, m => m.Groups[1].Success ? m.Value : new string(' ', m.Length));
                var methodAtLine = BuildMethodIndex(source);

                void AddEdge(string target, string pattern, string edgeType, int charIndex)
                {
                    if (target != className && userClassNames.Contains(target))
                    {
                        var method = GetMethodAtPos(source, charIndex, methodAtLine);
                        var location = method != null ? $"{className}.{method}" : className;
                        edges.Add(new DependencyEdge
                        {
                            fromObject = className,
                            fromScript = location,
                            fieldName = pattern,
                            fieldType = edgeType,
                            toObject = target,
                            source = "code"
                        });
                    }
                }

                foreach (System.Text.RegularExpressions.Match m in RxGetComponent.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value, "GetComponent", m.Index);

                foreach (System.Text.RegularExpressions.Match m in RxFindObject.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value, "FindObject", m.Index);

                foreach (System.Text.RegularExpressions.Match m in RxSendMessage.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value, "Message", m.Index);

                foreach (System.Text.RegularExpressions.Match m in RxFieldRef.Matches(source))
                    AddEdge(m.Groups[1].Value, $"field:{m.Groups[1].Value}", "FieldReference", m.Index);

                foreach (System.Text.RegularExpressions.Match m in RxSingleton.Matches(source))
                    AddEdge(m.Groups[1].Value, $"{m.Groups[1].Value}.Instance", "Singleton", m.Index);

                foreach (System.Text.RegularExpressions.Match m in RxStaticAccess.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value.TrimEnd('(', ';', ',', ')').Trim(), "StaticAccess", m.Index);

                foreach (System.Text.RegularExpressions.Match m in RxNewInstance.Matches(source))
                    AddEdge(m.Groups[1].Value, $"new {m.Groups[1].Value}()", "Instantiation", m.Index);

                foreach (System.Text.RegularExpressions.Match m in RxGenericArg.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value.TrimEnd('('), "GenericArg", m.Index);

                foreach (System.Text.RegularExpressions.Match inhMatch in RxInheritance.Matches(source))
                {
                    var declaredClass = inhMatch.Groups[1].Value;
                    foreach (var baseType in inhMatch.Groups[2].Value.Split(','))
                    {
                        var trimmed = baseType.Trim();
                        if (trimmed != declaredClass && userClassNames.Contains(trimmed))
                        {
                            edges.Add(new DependencyEdge
                            {
                                fromObject = declaredClass,
                                fromScript = declaredClass,
                                fieldName = $"extends:{trimmed}",
                                fieldType = "Inheritance",
                                toObject = trimmed,
                                source = "code"
                            });
                        }
                    }
                }

                foreach (System.Text.RegularExpressions.Match m in RxTypeCheck.Matches(source))
                    AddEdge(m.Groups[1].Value, m.Value.Trim(), "TypeCheck", m.Index);
            }

            return DeduplicateDependencyEdges(edges);
        }

        private static List<DependencyEdge> FilterCodeDependencies(
            IReadOnlyList<DependencyEdge> edges,
            HashSet<string> relevantScriptNames)
        {
            return DeduplicateDependencyEdges(edges.Where(edge =>
                relevantScriptNames.Contains(edge.fromObject) ||
                relevantScriptNames.Contains(edge.toObject)));
        }

        private static List<DependencyEdge> DeduplicateDependencyEdges(IEnumerable<DependencyEdge> edges)
        {
            return edges
                .GroupBy(e => $"{e.fromScript}->{e.toObject}:{e.fieldName}:{e.fieldType}")
                .Select(g => g.First())
                .ToList();
        }

        private static List<(int lineStart, string methodName)> BuildMethodIndex(string source)
        {
            var result = new List<(int lineStart, string methodName)>();
            foreach (System.Text.RegularExpressions.Match m in RxMethodDecl.Matches(source))
                result.Add((m.Index, m.Groups[1].Value));
            result.Sort((a, b) => a.lineStart.CompareTo(b.lineStart));
            return result;
        }

        private static string GetMethodAtPos(string source, int charIndex, List<(int lineStart, string methodName)> methods)
        {
            string best = null;
            foreach (var (pos, name) in methods)
            {
                if (pos <= charIndex) best = name;
                else break;
            }
            return best;
        }

        private static List<DependencyEdge> CollectDependencyEdges(IReadOnlyList<GameObject> allObjects)
        {
            var edges = new List<DependencyEdge>(allObjects.Count);
            var componentBuffer = new List<Component>(8);
            foreach (var go in allObjects)
            {
                var objPath = GameObjectFinder.GetCachedPath(go);
                componentBuffer.Clear();
                go.GetComponents(componentBuffer);
                foreach (var comp in componentBuffer)
                {
                    if (comp == null) continue;
                    var so = new SerializedObject(comp);
                    var prop = so.GetIterator();
                    bool enter = true;
                    while (prop.NextVisible(enter))
                    {
                        enter = false;
                        if (prop.propertyType != SerializedPropertyType.ObjectReference) continue;
                        if (prop.objectReferenceValue == null) continue;

                        string refTarget = null;
                        var refObj = prop.objectReferenceValue;
                        refTarget = GetObjectReferencePath(refObj);
                        if (refTarget == null || refTarget == objPath) continue;

                        edges.Add(new DependencyEdge
                        {
                            fromObject = objPath,
                            fromScript = comp.GetType().Name,
                            fieldName = prop.name,
                            fieldType = refObj.GetType().Name,
                            toObject = refTarget,
                            source = "scene"
                        });
                    }
                }
            }
            return edges;
        }

        public static object SceneDependencyAnalyze(
            string targetPath = null,
            string savePath = null)
        {
            if (!string.IsNullOrEmpty(savePath) && Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;

            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var allObjects = GameObjectFinder.GetSceneObjects();

            var edges = CollectDependencyEdges(allObjects);

            // Reverse index: who depends on each object
            var reverseIndex = edges.GroupBy(e => e.toObject)
                .ToDictionary(g => g.Key, g => g.ToList());

            // When targetPath is given, only analyze that subtree
            List<object> analysis;
            if (!string.IsNullOrEmpty(targetPath))
            {
                var targetGo = GameObjectFinder.FindByPath(targetPath);
                if (targetGo == null)
                    return new { success = false, error = $"Target '{targetPath}' not found" };

                var targetPaths = new HashSet<string>();
                var stack = new Stack<Transform>();
                stack.Push(targetGo.transform);
                while (stack.Count > 0)
                {
                    var t = stack.Pop();
                    targetPaths.Add(GameObjectFinder.GetCachedPath(t.gameObject));
                    foreach (Transform child in t) stack.Push(child);
                }

                analysis = BuildAnalysis(targetPaths, reverseIndex, edges);
            }
            else
            {
                var allTargets = new HashSet<string>(reverseIndex.Keys);
                analysis = BuildAnalysis(allTargets, reverseIndex, edges);
            }

            var md = BuildDependencyMarkdown(scene.name, targetPath, analysis, edges);

            string savedPath = null;
            if (!string.IsNullOrEmpty(savePath))
            {
                var dir = Path.GetDirectoryName(savePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(savePath, md, SkillsCommon.Utf8NoBom);
                AssetDatabase.ImportAsset(savePath);
                savedPath = savePath;
            }

            return new
            {
                success = true,
                sceneName = scene.name,
                target = targetPath,
                totalReferences = edges.Count,
                objectsAnalyzed = analysis.Count,
                analysis,
                savedTo = savedPath,
                markdown = savedPath == null ? md : null
            };
        }
    }
}

// Producer:Betsy
