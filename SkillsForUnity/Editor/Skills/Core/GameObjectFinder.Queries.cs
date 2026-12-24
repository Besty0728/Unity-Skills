using UnityEngine;
using UnityEditor;
using UnityEditorInternal;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using Newtonsoft.Json;

namespace UnitySkills
{
    public static partial class GameObjectFinder
    {
        private static List<GameObject> FindByNameFallback(string name, out string strategy)
        {
            var objects = GetAllSceneObjects();
            var wholeWord = objects
                .Where(go => go.name.Split(' ', '_', '-').Any(
                    word => word.Equals(name, System.StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (wholeWord.Count > 0)
            {
                strategy = "whole-word match";
                return wholeWord;
            }

            strategy = "substring";
            return objects
                .Where(go => go.name.IndexOf(name, System.StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
        }

        private static void NoteInexactPath(string requestedPath, GameObject go)
        {
            var normalized = NormalizePathKey(requestedPath);
            var actual = GetPath(go);
            if (string.Equals(normalized, actual, System.StringComparison.Ordinal))
                return;

            var sceneName = go.scene.name;
            if (!string.IsNullOrEmpty(sceneName) &&
                string.Equals(normalized, sceneName + "/" + actual, System.StringComparison.Ordinal))
                return;

            AddResolutionNote($"path '{requestedPath}' matched '{actual}' case-insensitively");
        }

        /// <summary>
        /// Finds a GameObject by Hierarchy path, e.g. "Canvas/Panel/Button".
        /// Uses the warm request-level scene cache in O(1) when already built; otherwise traverses loaded
        /// scene roots directly so cold-cache path lookups stay O(depth * siblings) without indexing the whole scene.
        /// </summary>
        public static GameObject FindByPath(string path)
        {
            var normalizedPath = NormalizePathKey(path);
            if (string.IsNullOrEmpty(normalizedPath))
                return null;

            if (_cachedSceneData != null && _cacheValid)
            {
                var cache = _cachedSceneData;
                if (cache.ExactPathLookup.TryGetValue(normalizedPath, out var cachedGo))
                {
                    if (cachedGo != null)
                        return cachedGo;

                    InvalidateCache();
                }
                else if (cache.PathLookup.TryGetValue(normalizedPath, out cachedGo))
                {
                    if (cachedGo != null)
                        return cachedGo;

                    InvalidateCache();
                }
            }

            return FindByPathDirect(normalizedPath);
        }

        private static GameObject FindByPathDirect(string normalizedPath)
        {
            GameObject firstCaseInsensitive = null;
            List<GameObject> rootBuffer = null;

            foreach (var scene in GetLoadedScenes())
            {
                if (scene.rootCount == 0)
                    continue;

                rootBuffer = rootBuffer ?? new List<GameObject>(scene.rootCount);
                scene.GetRootGameObjects(rootBuffer);

                var exact = MatchPathInRoots(rootBuffer, scene.name, normalizedPath, ref firstCaseInsensitive);
                if (exact != null)
                    return exact;
            }

            if (EditorApplication.isPlaying)
            {
                var ddolRoots = GetDontDestroyOnLoadRoots();
                if (ddolRoots.Count > 0)
                {
                    var exact = MatchPathInRoots(ddolRoots, DontDestroyOnLoadSceneName, normalizedPath, ref firstCaseInsensitive);
                    if (exact != null)
                        return exact;
                }
            }

            return firstCaseInsensitive;
        }

        private static GameObject MatchPathInRoots(
            List<GameObject> roots,
            string sceneName,
            string normalizedPath,
            ref GameObject firstCaseInsensitive)
        {
            bool hasScenePrefix = false;
            bool scenePrefixExact = false;
            int scenePathOffset = 0;

            if (!string.IsNullOrEmpty(sceneName) &&
                normalizedPath.Length > sceneName.Length + 1 &&
                normalizedPath[sceneName.Length] == '/' &&
                TryMatchSegment(normalizedPath, 0, sceneName, true, true, out scenePrefixExact))
            {
                hasScenePrefix = true;
                scenePathOffset = sceneName.Length + 1;
            }

            for (int i = 0; i < roots.Count; i++)
            {
                var root = roots[i];
                if (root == null)
                    continue;

                var rootTransform = root.transform;
                var exact = MatchPathInSubtree(rootTransform, normalizedPath, 0, true, ref firstCaseInsensitive);
                if (exact != null)
                    return exact;

                if (hasScenePrefix && (scenePrefixExact || firstCaseInsensitive == null))
                {
                    exact = MatchPathInSubtree(rootTransform, normalizedPath, scenePathOffset, scenePrefixExact, ref firstCaseInsensitive);
                    if (exact != null)
                        return exact;
                }
            }

            return null;
        }

        private static GameObject MatchPathInSubtree(
            Transform current,
            string fullPath,
            int offset,
            bool exactSoFar,
            ref GameObject firstCaseInsensitive)
        {
            var name = current.name;
            int nameLength = name.Length;
            int remainingLength = fullPath.Length - offset;
            if (nameLength == 0 || nameLength > remainingLength)
                return null;

            bool isLeafMatch = nameLength == remainingLength;
            if (!isLeafMatch && fullPath[offset + nameLength] != '/')
                return null;

            if (!TryMatchSegment(fullPath, offset, name, exactSoFar, firstCaseInsensitive == null, out var nodeExact))
                return null;

            if (isLeafMatch)
            {
                if (nodeExact)
                    return current.gameObject;

                if (firstCaseInsensitive == null)
                    firstCaseInsensitive = current.gameObject;
                return null;
            }

            int nextOffset = offset + nameLength + 1;
            int childCount = current.childCount;
            for (int i = 0; i < childCount; i++)
            {
                var exact = MatchPathInSubtree(current.GetChild(i), fullPath, nextOffset, nodeExact, ref firstCaseInsensitive);
                if (exact != null)
                    return exact;

                if (!nodeExact && firstCaseInsensitive != null)
                    break;
            }

            return null;
        }

        private static bool TryMatchSegment(
            string fullPath,
            int offset,
            string segment,
            bool exactSoFar,
            bool allowCaseInsensitive,
            out bool matchedExact)
        {
            if (exactSoFar && string.Compare(fullPath, offset, segment, 0, segment.Length, System.StringComparison.Ordinal) == 0)
            {
                matchedExact = true;
                return true;
            }

            if (allowCaseInsensitive &&
                string.Compare(fullPath, offset, segment, 0, segment.Length, System.StringComparison.OrdinalIgnoreCase) == 0)
            {
                matchedExact = false;
                return true;
            }

            matchedExact = false;
            return false;
        }

        /// <summary>
        /// Finds a GameObject by name, case-insensitive.
        /// </summary>
        public static GameObject FindByNameCaseInsensitive(string name)
        {
            return GetAllSceneObjects()
                .FirstOrDefault(go => go.name.Equals(name, System.StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Finds a GameObject whose name contains the given substring.
        /// </summary>
        public static GameObject FindByNameContains(string name)
        {
            // Prefer a whole-word match first.
            var exactWord = GetAllSceneObjects()
                .FirstOrDefault(go => go.name.Split(' ', '_', '-').Any(
                    word => word.Equals(name, System.StringComparison.OrdinalIgnoreCase)));
            if (exactWord != null)
                return exactWord;

            // If no whole-word match, fall back to substring containment.
            return GetAllSceneObjects()
                .FirstOrDefault(go => go.name.IndexOf(name, System.StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>
        /// Finds the first GameObject carrying the given component type.
        /// </summary>
        public static GameObject FindByComponent(string componentType)
        {
            var type = ComponentSkills.FindComponentType(componentType);
            if (type == null) return null;

            return GetAllSceneObjects().FirstOrDefault(go => go.GetComponent(type) != null);
        }

        /// <summary>
        /// Finds all GameObjects matching the given criteria.
        /// </summary>
        public static List<GameObject> FindAll(string name = null, string tag = null, string componentType = null, bool includeInactive = false)
        {
            IEnumerable<GameObject> results;

            results = GetAllSceneObjects();

            if (!includeInactive)
                results = results.Where(go => go.activeInHierarchy);

            if (!string.IsNullOrEmpty(tag))
            {
                results = results.Where(go =>
                {
                    try { return go.CompareTag(tag); }
                    catch { return false; }
                });
            }

            if (!string.IsNullOrEmpty(name))
            {
                results = results.Where(go => 
                    go.name.IndexOf(name, System.StringComparison.OrdinalIgnoreCase) >= 0);
            }

            if (!string.IsNullOrEmpty(componentType))
            {
                var type = ComponentSkills.FindComponentType(componentType);
                if (type != null)
                    results = results.Where(go => go.GetComponent(type) != null);
            }

            return results.ToList();
        }

        /// <summary>
        /// Gets a GameObject's full Hierarchy path.
        /// </summary>
        public static string GetPath(GameObject go)
        {
            if (go == null)
                return null;

            var path = go.name;
            var parent = go.transform.parent;
            while (parent != null)
            {
                path = parent.name + "/" + path;
                parent = parent.parent;
            }

            return path;
        }

        /// <summary>
        /// Gets the full Hierarchy path via the request-level cache. Prefer this for large-scale read-only traversal.
        /// </summary>
        public static string GetCachedPath(GameObject go)
        {
            if (go == null)
                return null;

            var entityId = UnityObjectIdUtility.GetEntityId(go);
            if (_cachedSceneData != null && _cacheValid &&
                !string.IsNullOrEmpty(entityId) &&
                _cachedSceneData.PathsByEntityId.TryGetValue(entityId, out var cachedPath))
                return cachedPath;

            var path = GetPath(go);
            if (_cachedSceneData != null && _cacheValid && !string.IsNullOrEmpty(entityId))
                _cachedSceneData.PathsByEntityId[entityId] = path;
            return path;
        }

        /// <summary>
        /// Finds an object, returning an error with close-match suggestions when it can't be found, or with every
        /// candidate when a name has no exact match and its whole-word/substring fallback matches more than one object.
        /// A name containing '/' with no exact match is first resolved as a hierarchy path, so "Root/Hall/Markers" passed as a name works.
        /// An entityId or instanceId that names no GameObject is an error of its own (the id may be stale), never a
        /// fallback to the path or name.
        /// </summary>
        public static (GameObject go, object error) FindOrError(string name = null, int instanceId = 0, string path = null, string tag = null, string componentType = null, string entityId = null)
        {
            var go = Resolve(name, instanceId, path, tag, componentType, entityId, out var ambiguousMatches, out var idMissError);
            if (idMissError != null)
                return (null, idMissError);
            if (ambiguousMatches != null)
                return (null, BuildAmbiguousNameError(name, ambiguousMatches));

            if (go == null)
            {
                // A given id never gets here: it either resolved or produced idMissError above.
                var identifier = !string.IsNullOrEmpty(path) ? $"path '{path}'" :
                    !string.IsNullOrEmpty(tag) ? $"tag '{tag}'" :
                    !string.IsNullOrEmpty(componentType) ? $"component '{componentType}'" :
                    $"name '{name}'";

                var suggestions = GetSuggestions(name, tag, componentType);

                return (null, new {
                    error = $"GameObject not found: {identifier}",
                    sceneObjectMissing = !string.IsNullOrWhiteSpace(name) || NormalizePathKey(path) != null,
                    suggestions = suggestions.Any() ? suggestions : null,
                    errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                    retryStrategy = SkillErrorResponse.RetryFindAndRetry,
                    relatedSkills = new[] { "gameobject", "scene:get_hierarchy" },
                    suggestedFixes = BuildNotFoundFixes(identifier, suggestions)
                });
            }
            return (go, null);
        }

        /// <summary>
        /// A name with no exact match whose word/substring fallback hits several objects: picking one would silently bind
        /// the wrong target ("Room" -> "RoomLight"), so the caller gets every candidate's path and entityId to choose from.
        /// </summary>
        private static object BuildAmbiguousNameError(string name, List<GameObject> matches)
        {
            var candidates = matches.Take(MaxAmbiguityCandidates).Select(go => new
            {
                name = go.name,
                path = GetPath(go),
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go)
            }).ToArray();

            var listed = string.Join(", ", candidates.Select(candidate => $"'{candidate.path}'"));
            var more = matches.Count > candidates.Length ? $" (+{matches.Count - candidates.Length} more)" : string.Empty;

            return new
            {
                error = $"GameObject name '{name}' is ambiguous: no object has exactly that name and {matches.Count} objects contain it: {listed}{more}. Retry with the exact path or entityId of the intended object.",
                errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                retryStrategy = SkillErrorResponse.RetryFindAndRetry,
                candidates,
                relatedSkills = new[] { "gameobject", "scene:get_hierarchy" },
                suggestedFixes = candidates.Take(3).Select(candidate => (object)new
                {
                    action = "fix_param",
                    reason = $"Target '{candidate.path}' explicitly: pass its path or entityId {candidate.entityId}."
                }).ToArray()
            };
        }

        /// <summary>
        /// Converts close-match candidates into suggestedFixes. Without this, computed candidates would still get
        /// dropped by the router — it only reads the error string.
        /// </summary>
        private static object[] BuildNotFoundFixes(string identifier, string[] suggestions)
        {
            var fixes = new List<object>();

            foreach (var candidate in suggestions.Take(3))
            {
                fixes.Add(new
                {
                    action = "find_target",
                    skill = "gameobject",
                    args = new { action = "find" },
                    reason = $"Close match already in an open scene: {candidate}"
                });
            }

            fixes.Add(new
            {
                action = "find_target",
                skill = "scene",
                args = new { action = "get_hierarchy" },
                reason = $"Nothing matched {identifier}. List the open scenes' hierarchy, then retry with the exact path or the entityId it returns."
            });

            return fixes.ToArray();
        }

        /// <summary>
        /// Finds a GameObject and its required component, returning an error if either step fails.
        /// </summary>
        public static (T component, object error) FindComponentOrError<T>(string name = null, int instanceId = 0, string path = null, string entityId = null) where T : Component
        {
            var (go, err) = FindOrError(name, instanceId, path, entityId: entityId);
            if (err != null) return (null, err);
            var comp = go.GetComponent<T>();
            if (comp == null) return (null, new { error = $"No {typeof(T).Name} component on {go.name}" });
            return (comp, null);
        }

        /// <summary>
        /// Provides close-match candidate suggestions when a lookup fails.
        /// </summary>
        private static string[] GetSuggestions(string name, string tag, string componentType)
        {
            var suggestions = new List<string>();

            if (!string.IsNullOrEmpty(name))
            {
                // Fuzzy-match using the first 3 characters of the name.
                var similar = GetAllSceneObjects()
                    .Where(go => go.name.IndexOf(name.Substring(0, System.Math.Min(3, name.Length)),
                        System.StringComparison.OrdinalIgnoreCase) >= 0)
                    .Take(5)
                    .Select(go => $"'{go.name}' (path: {GetPath(go)})");
                suggestions.AddRange(similar);
            }

            if (!string.IsNullOrEmpty(componentType))
            {
                // Also add objects that actually carry this component.
                var type = ComponentSkills.FindComponentType(componentType);
                if (type != null)
                {
                    var withComp = GetAllSceneObjects()
                        .Where(candidate => candidate.GetComponent(type) != null)
                        .Take(3)
                        .Select(candidate => $"'{candidate.name}' has {type.Name}");
                    suggestions.AddRange(withComp);
                }
            }

            return suggestions.Take(5).ToArray();
        }

        /// <summary>
        /// Smart lookup that tries several strategies in sequence, for AI callers unsure of the exact name.
        /// </summary>
        public static GameObject SmartFind(string query)
        {
            if (string.IsNullOrEmpty(query)) return null;

            // Try as an exact name.
            var go = FindByNameCaseInsensitive(query);
            if (go != null) return go;

            // Try as a path.
            go = FindByPath(query);
            if (go != null) return go;

            // Try as a tag.
            go = Find(tag: query);
            if (go != null) return go;

            // Various ways of referring to "Main Camera".
            if (query.Equals("camera", System.StringComparison.OrdinalIgnoreCase) ||
                query.Equals("main camera", System.StringComparison.OrdinalIgnoreCase) ||
                query.Equals("maincamera", System.StringComparison.OrdinalIgnoreCase))
            {
                go = Camera.main?.gameObject;
                if (go != null) return go;

                // If there's no Camera.main, fall back to any camera in the scene.
                var cam = GetAllSceneObjects()
                    .Select(candidate => candidate.GetComponent<Camera>())
                    .FirstOrDefault(component => component != null);
                if (cam != null) return cam.gameObject;
            }

            // Various ways of referring to "Player".
            if (query.IndexOf("player", System.StringComparison.OrdinalIgnoreCase) >= 0)
            {
                go = Find(tag: "Player");
                if (go != null) return go;
            }

            // Case-insensitive substring containment.
            go = FindByNameContains(query);
            if (go != null) return go;

            // Last resort: try as a component type name.
            go = FindByComponent(query);
            return go;
        }
    }
}

// Producer:Betsy
