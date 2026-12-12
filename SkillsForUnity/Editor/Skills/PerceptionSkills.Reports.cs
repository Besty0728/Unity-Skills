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
        public static object ScriptDependencyGraph(
            string scriptName,
            int maxHops = 2,
            bool includeDetails = true)
        {
            if (string.IsNullOrEmpty(scriptName))
                return new { success = false, error = "scriptName is required" };

            var allTypes = SkillsCommon.GetAllLoadedTypes()
                .Where(t => t.IsClass && IsUserScript(t))
                .ToList();

            var entryType = allTypes.FirstOrDefault(t => t.Name.Equals(scriptName, StringComparison.OrdinalIgnoreCase));
            if (entryType == null)
                return new { success = false, error = $"Script '{scriptName}' not found among user scripts" };

            var entryName = entryType.Name;

            var codeEdges = CollectCodeDependencies();

            // Bidirectional adjacency list: outgoing means A depends on B, incoming means B is depended on by A
            var outgoing = new Dictionary<string, HashSet<string>>();
            var incoming = new Dictionary<string, HashSet<string>>();

            foreach (var e in codeEdges)
            {
                if (!outgoing.ContainsKey(e.fromObject)) outgoing[e.fromObject] = new HashSet<string>();
                outgoing[e.fromObject].Add(e.toObject);

                if (!incoming.ContainsKey(e.toObject)) incoming[e.toObject] = new HashSet<string>();
                incoming[e.toObject].Add(e.fromObject);
            }

            // Bidirectional BFS spreading out from the entry, up to maxHops hops
            var visited = new Dictionary<string, int>(); // script name -> hop count
            var queue = new Queue<(string name, int hop)>();
            visited[entryName] = 0;
            queue.Enqueue((entryName, 0));

            while (queue.Count > 0)
            {
                var (current, hop) = queue.Dequeue();
                if (hop >= maxHops) continue;

                if (outgoing.TryGetValue(current, out var outs))
                {
                    foreach (var neighbor in outs)
                    {
                        if (!visited.ContainsKey(neighbor))
                        {
                            visited[neighbor] = hop + 1;
                            queue.Enqueue((neighbor, hop + 1));
                        }
                    }
                }

                if (incoming.TryGetValue(current, out var ins))
                {
                    foreach (var neighbor in ins)
                    {
                        if (!visited.ContainsKey(neighbor))
                        {
                            visited[neighbor] = hop + 1;
                            queue.Enqueue((neighbor, hop + 1));
                        }
                    }
                }
            }

            // Build a file-path lookup table via MonoScript assets
            var filePathMap = new Dictionary<string, string>();
            var scriptGuids = AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets" });
            foreach (var guid in scriptGuids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var ms = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (ms == null) continue;
                var cls = ms.GetClass();
                if (cls != null && visited.ContainsKey(cls.Name))
                    filePathMap[cls.Name] = path;
            }

            var typeMap = new Dictionary<string, Type>();
            foreach (var t in allTypes)
            {
                if (visited.ContainsKey(t.Name) && !typeMap.ContainsKey(t.Name))
                    typeMap[t.Name] = t;
            }

            var scripts = new List<object>();
            foreach (var kv in visited.OrderBy(k => k.Value).ThenBy(k => k.Key))
            {
                var sName = kv.Key;
                var hop = kv.Value;
                var type = typeMap.ContainsKey(sName) ? typeMap[sName] : null;

                var dependsOn = outgoing.ContainsKey(sName)
                    ? outgoing[sName].Where(visited.ContainsKey).OrderBy(n => n).ToList()
                    : new List<string>();
                var dependedBy = incoming.ContainsKey(sName)
                    ? incoming[sName].Where(visited.ContainsKey).OrderBy(n => n).ToList()
                    : new List<string>();

                string kind = null, baseClass = null;
                List<object> fields = null;
                List<string> callbacks = null;

                if (type != null)
                {
                    kind = typeof(MonoBehaviour).IsAssignableFrom(type) ? "MonoBehaviour"
                        : typeof(ScriptableObject).IsAssignableFrom(type) ? "ScriptableObject"
                        : "Class";
                    baseClass = type.BaseType?.Name;

                    if (includeDetails)
                    {
                        fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                            .Where(f => !f.Name.StartsWith("<"))
                            .Select(f => (object)new
                            {
                                name = f.Name,
                                type = GetFriendlyTypeName(f.FieldType),
                                serializable = f.IsPublic || f.GetCustomAttribute<SerializeField>() != null
                            }).ToList();

                        if (typeof(MonoBehaviour).IsAssignableFrom(type))
                        {
                            callbacks = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                                .Where(m => UnityCallbacks.Contains(m.Name))
                                .Select(m => m.Name).ToList();
                        }
                    }
                }

                scripts.Add(new
                {
                    name = sName,
                    hop,
                    kind,
                    baseClass,
                    filePath = filePathMap.ContainsKey(sName) ? filePathMap[sName] : null,
                    dependsOn,
                    dependedBy,
                    fields,
                    unityCallbacks = callbacks
                });
            }

            var reachedEdges = codeEdges
                .Where(e => visited.ContainsKey(e.fromObject) && visited.ContainsKey(e.toObject))
                .Select(e => (object)new { from = e.fromObject, to = e.toObject, type = e.fieldType, detail = e.fieldName })
                .ToList();

            // Topological sort for suggestedReadOrder (Kahn's algorithm)
            var readOrder = TopologicalSort(visited.Keys.ToList(), codeEdges.Where(e => visited.ContainsKey(e.fromObject) && visited.ContainsKey(e.toObject)).ToList(), entryName);

            return new
            {
                success = true,
                entryScript = entryName,
                totalScriptsReached = visited.Count,
                maxHops,
                scripts,
                edges = reachedEdges,
                suggestedReadOrder = readOrder
            };
        }

        /// <summary>
        /// Kahn's topological sort over the dependency subgraph: leaves with no outgoing edges come
        /// first, the entry script is placed last, and nodes stuck in a cycle are appended alphabetically.
        /// </summary>
        private static List<string> TopologicalSort(List<string> nodes, List<DependencyEdge> edges, string entryScript)
        {
            var inDegree = nodes.ToDictionary(n => n, n => 0);
            var adj = nodes.ToDictionary(n => n, n => new List<string>());

            foreach (var e in edges)
            {
                if (!adj.ContainsKey(e.toObject) || !inDegree.ContainsKey(e.fromObject)) continue;
                adj[e.toObject].Add(e.fromObject); // Dependency direction: A depends on B means B should be read first, so build the edge B->A
                inDegree[e.fromObject] = inDegree.TryGetValue(e.fromObject, out var d) ? d + 1 : 1;
            }

            var queue = new Queue<string>(nodes.Where(n => inDegree[n] == 0).OrderBy(n => n));
            var result = new List<string>();

            while (queue.Count > 0)
            {
                var node = queue.Dequeue();
                result.Add(node);
                foreach (var neighbor in adj[node].OrderBy(n => n))
                {
                    inDegree[neighbor]--;
                    if (inDegree[neighbor] == 0) queue.Enqueue(neighbor);
                }
            }

            // Remaining nodes are stuck in a cycle; append them alphabetically
            var remaining = nodes.Where(n => !result.Contains(n)).OrderBy(n => n).ToList();
            result.AddRange(remaining);

            // Move the entry script to the end: read dependencies first, entry last
            if (result.Remove(entryScript))
                result.Add(entryScript);

            return result;
        }

        private class DependencyEdge
        {
            public string fromObject, fromScript, fieldName, fieldType, toObject, source;
        }

        private static List<object> BuildAnalysis(HashSet<string> targets, Dictionary<string, List<DependencyEdge>> reverseIndex, List<DependencyEdge> allEdges)
        {
            var result = new List<object>();
            foreach (var path in targets.OrderBy(p => p))
            {
                var dependedBy = reverseIndex.ContainsKey(path)
                    ? reverseIndex[path].Select(e => new { source = e.fromObject, script = e.fromScript, field = e.fieldName, fieldType = e.fieldType }).ToList()
                    : null;
                var dependsOn = allEdges.Where(e => e.fromObject == path)
                    .Select(e => new { target = e.toObject, script = e.fromScript, field = e.fieldName, fieldType = e.fieldType }).ToList();

                int incomingCount = dependedBy?.Count ?? 0;
                string risk = incomingCount == 0 ? "safe" : incomingCount <= 2 ? "low" : incomingCount <= 5 ? "medium" : "high";

                result.Add(new
                {
                    path,
                    risk,
                    dependedByCount = incomingCount,
                    dependedBy,
                    dependsOnCount = dependsOn.Count,
                    dependsOn = dependsOn.Count > 0 ? dependsOn : null
                });
            }
            return result;
        }

        private static string BuildDependencyMarkdown(string sceneName, string targetPath, List<object> analysis, List<DependencyEdge> edges)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"# Dependency Analysis: {sceneName}");
            sb.AppendLine();
            if (!string.IsNullOrEmpty(targetPath))
                sb.AppendLine($"> Target: `{targetPath}`");
            sb.AppendLine($"> Total references: {edges.Count} | Objects analyzed: {analysis.Count}");
            sb.AppendLine();

            sb.AppendLine("## Risk Summary");
            sb.AppendLine();
            sb.AppendLine("| Object | Risk | Depended By | Depends On |");
            sb.AppendLine("|--------|------|-------------|------------|");
            foreach (dynamic item in analysis)
            {
                sb.AppendLine($"| `{item.path}` | {item.risk} | {item.dependedByCount} | {item.dependsOnCount} |");
            }
            sb.AppendLine();

            var withDeps = analysis.Where(a => ((dynamic)a).dependedByCount > 0).ToList();
            if (withDeps.Count > 0)
            {
                sb.AppendLine("## Dependency Details");
                sb.AppendLine();
                sb.AppendLine("Objects below are referenced by other scripts. **Disabling/deleting them may cause errors.**");
                sb.AppendLine();
                foreach (dynamic item in withDeps)
                {
                    sb.AppendLine($"### `{item.path}` (risk: {item.risk})");
                    sb.AppendLine();
                    sb.AppendLine("**Referenced by:**");
                    if (item.dependedBy != null)
                    {
                        foreach (dynamic dep in item.dependedBy)
                            sb.AppendLine($"- `{dep.source}` → `{dep.script}.{dep.field}` ({dep.fieldType})");
                    }
                    sb.AppendLine();
                }
            }

            sb.AppendLine("---");
            sb.AppendLine($"*Generated: {DateTime.Now:yyyy-MM-dd HH:mm}*");
            return sb.ToString();
        }

        private static string GetFriendlyTypeName(Type type)
        {
            if (type == typeof(void)) return "void";
            if (type == typeof(int)) return "int";
            if (type == typeof(float)) return "float";
            if (type == typeof(bool)) return "bool";
            if (type == typeof(string)) return "string";
            if (type.IsGenericType)
            {
                var baseName = type.Name.Split('`')[0];
                var args = string.Join(", ", type.GetGenericArguments().Select(GetFriendlyTypeName));
                return $"{baseName}<{args}>";
            }
            if (type.IsArray)
            {
                return GetFriendlyTypeName(type.GetElementType()) + "[]";
            }
            return type.Name;
        }

        public static object SceneTagLayerStats()
        {
            var allObjects = GameObjectFinder.GetSceneObjects();
            var tagCounts = new Dictionary<string, int>();
            var layerCounts = new Dictionary<string, int>();
            var usedLayers = new HashSet<int>();
            int untaggedCount = 0;

            foreach (var go in allObjects)
            {
                var tag = go.tag ?? "Untagged";
                if (tag == "Untagged") untaggedCount++;
                tagCounts[tag] = tagCounts.TryGetValue(tag, out var tc) ? tc + 1 : 1;
                var layerName = LayerMask.LayerToName(go.layer);
                if (string.IsNullOrEmpty(layerName)) layerName = $"Layer {go.layer}";
                layerCounts[layerName] = layerCounts.TryGetValue(layerName, out var lc) ? lc + 1 : 1;
                usedLayers.Add(go.layer);
            }

            // Find layers involved in physics interaction that have no objects
            var emptyLayers = new List<string>();
            for (int i = 0; i < 32; i++)
            {
                var layerName = LayerMask.LayerToName(i);
                if (!string.IsNullOrEmpty(layerName) && !usedLayers.Contains(i))
                    emptyLayers.Add(layerName);
            }

            return new { success = true, totalObjects = allObjects.Count, untaggedCount,
                tags = tagCounts.OrderByDescending(kv => kv.Value).Select(kv => new { tag = kv.Key, count = kv.Value }).ToArray(),
                layers = layerCounts.OrderByDescending(kv => kv.Value).Select(kv => new { layer = kv.Key, count = kv.Value }).ToArray(),
                emptyDefinedLayers = emptyLayers.ToArray() };
        }

        public static object ScenePerformanceHints()
        {
            var hints = new List<object>();

            // 1. Real-time shadow lights
            var lights = FindHelper.FindAll<Light>();
            var shadowLights = lights.Where(l => l.shadows != LightShadows.None).ToArray();
            if (shadowLights.Length > 4)
                hints.Add(new { priority = 1, category = "Lighting", issue = $"{shadowLights.Length} shadow-casting lights",
                    suggestion = "Reduce to <=4 or use baked lighting", fixSkill = "light" });

            // 2. Non-static renderers
            var renderers = FindHelper.FindAll<Renderer>();
            int nonStaticCount = renderers.Count(r => !r.gameObject.isStatic);
            if (nonStaticCount > 100)
                hints.Add(new { priority = 2, category = "Batching", issue = $"{nonStaticCount} non-static renderers",
                    suggestion = "Mark static objects with project_optimize (action='static_flags')", fixSkill = "project_optimize" });

            // 3. High-poly meshes without LOD
            var meshFilters = FindHelper.FindAll<MeshFilter>();
            var highPoly = meshFilters.Where(mf => mf.sharedMesh != null && SkillsCommon.GetTriangleCount(mf.sharedMesh) > 10000
                && mf.GetComponent<LODGroup>() == null).ToArray();
            if (highPoly.Length > 0)
                hints.Add(new { priority = 2, category = "Geometry", issue = $"{highPoly.Length} high-poly meshes (>10k tris) without LOD",
                    suggestion = "Add LOD groups via project_optimize (action='lod')", fixSkill = "project_optimize" });

            // 4. Duplicate materials
            var mats = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).ToArray();
            var uniqueShaders = mats.Select(m => m.shader?.name).Distinct().Count();
            var duplicateCount = mats.Length - mats.Select(UnityObjectIdUtility.GetEntityId).Distinct().Count();
            if (duplicateCount > 10)
                hints.Add(new { priority = 3, category = "Materials", issue = $"{duplicateCount} duplicate material references",
                    suggestion = "Consolidate materials via project_optimize (action='duplicate_materials')", fixSkill = "project_optimize" });

            // 5. Particle systems (a project without the built-in Particle System module has none to count)
#if COM_UNITY_MODULES_PARTICLESYSTEM
            var particles = FindHelper.FindAll<ParticleSystem>();
            if (particles.Length > 20)
                hints.Add(new { priority = 3, category = "Particles", issue = $"{particles.Length} particle systems",
                    suggestion = "Consider reducing or pooling particle systems", fixSkill = (string)null });
#endif

            if (hints.Count == 0)
                hints.Add(new { priority = 0, category = "OK", issue = "No obvious performance issues",
                    suggestion = "Scene looks good", fixSkill = (string)null });

            return new { success = true, hintCount = hints.Count, hints };
        }

        // ==================================================================================
        // Scene diff
        // ==================================================================================

        public static object SceneDiff(string snapshotJson = null)
        {
            if (string.IsNullOrWhiteSpace(snapshotJson))
            {
                // Capture mode: return the current scene snapshot
                var snapshot = CaptureSceneSnapshot();
                return new
                {
                    success = true,
                    mode = "snapshot",
                    sceneName = SceneManager.GetActiveScene().name,
                    objectCount = snapshot.Count,
                    snapshot
                };
            }

            // Compare mode: parse the previous snapshot and diff
            JArray previousSnapshot;
            try { previousSnapshot = JArray.Parse(snapshotJson); }
            catch (Exception ex) { return new { error = $"Invalid snapshotJson: {ex.Message}" }; }

            var previousMap = new Dictionary<string, JObject>(StringComparer.Ordinal);
            foreach (var item in previousSnapshot)
            {
                var id = GetSnapshotIdentity(item as JObject);
                if (!string.IsNullOrEmpty(id))
                    previousMap[id] = item as JObject;
            }

            var currentSnapshot = CaptureSceneSnapshot();
            var currentMap = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach (var item in currentSnapshot)
            {
                var id = GetSnapshotIdentity(item);
                if (!string.IsNullOrEmpty(id))
                    currentMap[id] = item as Dictionary<string, object> ?? new Dictionary<string, object>();
            }

            var added = new List<object>();
            var removed = new List<object>();
            var modified = new List<object>();

            // added: present in current but not in the previous snapshot
            foreach (var kvp in currentMap)
            {
                if (!previousMap.ContainsKey(kvp.Key))
                {
                    added.Add(new
                    {
                        entityId = GetPropertyValue<string>(kvp.Value, "entityId", null),
                        instanceId = GetPropertyValue<int>(kvp.Value, "instanceId", 0),
                        name = GetPropertyValue<string>(kvp.Value, "name", ""),
                        path = GetPropertyValue<string>(kvp.Value, "path", "")
                    });
                }
            }

            // removed: present in the previous snapshot but not in current
            foreach (var kvp in previousMap)
            {
                if (!currentMap.ContainsKey(kvp.Key))
                {
                    removed.Add(new
                    {
                        entityId = kvp.Value["entityId"]?.ToString(),
                        instanceId = kvp.Value["instanceId"]?.Value<int>() ?? 0,
                        name = kvp.Value["name"]?.ToString() ?? "",
                        path = kvp.Value["path"]?.ToString() ?? ""
                    });
                }
            }

            // modified: same instanceId but differing properties
            foreach (var kvp in currentMap)
            {
                if (previousMap.TryGetValue(kvp.Key, out var prev))
                {
                    var changes = new List<string>();
                    var curName = GetPropertyValue<string>(kvp.Value, "name", "");
                    var prevName = prev["name"]?.ToString() ?? "";
                    if (!string.Equals(curName, prevName, StringComparison.Ordinal))
                        changes.Add("name");

                    var curPath = GetPropertyValue<string>(kvp.Value, "path", "");
                    var prevPath = prev["path"]?.ToString() ?? "";
                    if (!string.Equals(curPath, prevPath, StringComparison.Ordinal))
                        changes.Add("path");

                    var curComponents = GetPropertyValue<string>(kvp.Value, "componentList", "");
                    var prevComponents = prev["componentList"]?.ToString() ?? "";
                    if (!string.Equals(curComponents, prevComponents, StringComparison.Ordinal))
                        changes.Add("components");

                    if (HasVectorDifference(kvp.Value, prev, "position"))
                        changes.Add("position");

                    if (HasVectorDifference(kvp.Value, prev, "rotation"))
                        changes.Add("rotation");

                    if (HasVectorDifference(kvp.Value, prev, "scale"))
                        changes.Add("scale");

                    if (changes.Count > 0)
                    {
                        modified.Add(new
                        {
                            entityId = GetPropertyValue<string>(kvp.Value, "entityId", null),
                            instanceId = GetPropertyValue<int>(kvp.Value, "instanceId", 0),
                            name = curName,
                            path = curPath,
                            changes = changes.ToArray()
                        });
                    }
                }
            }

            return new
            {
                success = true,
                mode = "diff",
                sceneName = SceneManager.GetActiveScene().name,
                summary = new { addedCount = added.Count, removedCount = removed.Count, modifiedCount = modified.Count },
                added = added.ToArray(),
                removed = removed.ToArray(),
                modified = modified.ToArray()
            };
        }

        private static List<object> CaptureSceneSnapshot()
        {
            var snapshot = new List<object>();
            var activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid() || !activeScene.isLoaded)
                return snapshot;

            var rootObjects = Resources.FindObjectsOfTypeAll<GameObject>()
                .Where(go =>
                    go != null &&
                    go.hideFlags == HideFlags.None &&
                    !EditorUtility.IsPersistent(go) &&
                    go.scene.IsValid() &&
                    go.scene.handle == activeScene.handle &&
                    go.transform.parent == null)
                .OrderBy(go => go.transform.GetSiblingIndex())
                .ThenBy(go => go.name, StringComparer.Ordinal)
                .ToArray();

            foreach (var root in rootObjects)
            {
                CaptureSceneSnapshotRecursive(root, activeScene, snapshot);
            }

            return snapshot;
        }

        private static void CaptureSceneSnapshotRecursive(GameObject go, Scene activeScene, List<object> snapshot)
        {
            if (go == null || go.hideFlags != HideFlags.None)
                return;
            if (!go.scene.IsValid() || go.scene.handle != activeScene.handle)
                return;

            var components = go.GetComponents<Component>()
                .Where(c => c != null)
                .Select(c => c.GetType().Name)
                .ToArray();
            var t = go.transform;

            snapshot.Add(new Dictionary<string, object>
            {
                ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                ["instanceId"] = UnityObjectIdUtility.GetObjectId(go),
                ["name"] = go.name,
                ["path"] = GameObjectFinder.GetPath(go),
                ["componentList"] = string.Join(",", components),
                ["components"] = components,
                ["position"] = new { x = t.localPosition.x, y = t.localPosition.y, z = t.localPosition.z },
                ["rotation"] = new { x = t.localEulerAngles.x, y = t.localEulerAngles.y, z = t.localEulerAngles.z },
                ["scale"] = new { x = t.localScale.x, y = t.localScale.y, z = t.localScale.z }
            });

            for (var i = 0; i < t.childCount; i++)
            {
                CaptureSceneSnapshotRecursive(t.GetChild(i).gameObject, activeScene, snapshot);
            }
        }

        private static string GetSnapshotIdentity(JObject item)
        {
            if (item == null)
                return null;

            var entityId = item["entityId"]?.ToString();
            if (!string.IsNullOrWhiteSpace(entityId))
                return "entity:" + entityId.Trim();

            var instanceId = item["instanceId"]?.Value<int>() ?? 0;
            return instanceId != 0 ? "instance:" + instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        }

        private static string GetSnapshotIdentity(object item)
        {
            if (item is IDictionary<string, object> dictionary)
            {
                var entityId = GetPropertyValue<string>(dictionary, "entityId", null);
                if (!string.IsNullOrWhiteSpace(entityId))
                    return "entity:" + entityId.Trim();

                var instanceId = GetPropertyValue<int>(dictionary, "instanceId", 0);
                return instanceId != 0 ? "instance:" + instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
            }

            return null;
        }

        private static bool HasVectorDifference(
            IDictionary<string, object> current,
            JObject previous,
            string propertyName,
            float tolerance = 0.0001f)
        {
            if (current == null || previous == null)
                return false;

            var currentToken = current.TryGetValue(propertyName, out var currentValue)
                ? JToken.FromObject(currentValue)
                : null;
            var previousToken = previous[propertyName];
            if (currentToken == null || previousToken == null)
                return false;

            return HasNumericDifference(currentToken["x"], previousToken["x"], tolerance) ||
                   HasNumericDifference(currentToken["y"], previousToken["y"], tolerance) ||
                   HasNumericDifference(currentToken["z"], previousToken["z"], tolerance);
        }

        private static bool HasNumericDifference(JToken current, JToken previous, float tolerance)
        {
            if (current == null || previous == null)
                return false;

            var currentValue = current.Value<float>();
            var previousValue = previous.Value<float>();
            return Mathf.Abs(currentValue - previousValue) > tolerance;
        }
    }
}

// Producer:Betsy
