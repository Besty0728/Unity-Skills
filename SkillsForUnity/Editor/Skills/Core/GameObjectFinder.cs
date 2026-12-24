using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using UnityEngine.SceneManagement;
using Newtonsoft.Json;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Unified GameObject lookup utility, supporting lookup by name, entityId, legacy instanceId,
    /// Hierarchy path, tag, or component type. An id decides alone; a missed path falls back to the name.
    /// Scenes are walked in Hierarchy order, so the top-most of several matches wins.
    /// </summary>
    public static partial class GameObjectFinder
    {
        private sealed class SceneObjectCache
        {
            // Hierarchy order: scenes in load order, then DontDestroyOnLoad; roots and children top-down, parents first.
            public readonly List<GameObject> Objects = new List<GameObject>();
            public readonly HashSet<GameObject> ObjectSet = new HashSet<GameObject>();
            public readonly Dictionary<string, string> PathsByEntityId =
                new Dictionary<string, string>(System.StringComparer.Ordinal);
            public readonly Dictionary<string, int> DepthsByEntityId =
                new Dictionary<string, int>(System.StringComparer.Ordinal);
            // The first object at each path in Hierarchy order; an exact-case path wins over one that matches only ignoring case.
            public readonly Dictionary<string, GameObject> ExactPathLookup =
                new Dictionary<string, GameObject>(System.StringComparer.Ordinal);
            public readonly Dictionary<string, GameObject> PathLookup =
                new Dictionary<string, GameObject>(System.StringComparer.OrdinalIgnoreCase);
        }

        // Request-level cache of scene traversal metadata, invalidated by InvalidateCache() at the end of each request
        // and by editor hierarchy/scene lifecycle callbacks.
        private static SceneObjectCache _cachedSceneData;
        private static bool _cacheValid = false;

        static GameObjectFinder()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            EditorApplication.hierarchyChanged += InvalidateCache;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
            Undo.undoRedoPerformed += InvalidateCache;
            EditorSceneManager.newSceneCreated += OnNewSceneCreated;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnObjectChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (!_cacheValid)
                return;

            for (int i = 0; i < stream.length; i++)
            {
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                    case ObjectChangeKind.DestroyGameObjectHierarchy:
                    case ObjectChangeKind.ChangeGameObjectParent:
                    case ObjectChangeKind.ChangeGameObjectStructure:
                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                    case ObjectChangeKind.ChangeChildrenOrder:
#if UNITY_6000_0_OR_NEWER
                    case ObjectChangeKind.ChangeRootOrder:
#endif
                        InvalidateCache();
                        return;
                }
            }
        }

        private static void OnNewSceneCreated(Scene scene, NewSceneSetup setup, NewSceneMode mode) => InvalidateCache();
        private static void OnSceneOpened(Scene scene, OpenSceneMode mode) => InvalidateCache();
        private static void OnSceneClosed(Scene scene) => InvalidateCache();
        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InvalidateCache();
        private static void OnSceneUnloaded(Scene scene) => InvalidateCache();
        private static void OnPlayModeStateChanged(PlayModeStateChange state) => InvalidateCache();

        // Lookups that bind a loose reference (case-insensitive name, word/substring fallback, a path that only matched
        // case-insensitively, several same-named objects) record one line here; the router drains them into the response
        // as resolutionNotes, so the caller can see which object a fuzzy reference actually landed on.
        private const int MaxResolutionNotes = 20;
        private const int MaxAmbiguityCandidates = 10;
        [System.ThreadStatic] private static List<string> _resolutionNotes;
        [System.ThreadStatic] private static int _omittedResolutionNotes;

        internal static void AddResolutionNote(string note)
        {
            if (string.IsNullOrEmpty(note))
                return;
            if (_resolutionNotes == null)
                _resolutionNotes = new List<string>();
            if (_resolutionNotes.Contains(note))
                return;
            if (_resolutionNotes.Count >= MaxResolutionNotes)
            {
                _omittedResolutionNotes++;
                return;
            }
            _resolutionNotes.Add(note);
        }

        /// <summary>
        /// Returns the resolution notes recorded on this thread since the last drain, and clears them. Never null.
        /// </summary>
        internal static List<string> DrainResolutionNotes()
        {
            var notes = _resolutionNotes ?? new List<string>();
            if (_omittedResolutionNotes > 0)
                notes.Add($"(+{_omittedResolutionNotes} more resolution note(s) omitted)");
            _resolutionNotes = null;
            _omittedResolutionNotes = 0;
            return notes;
        }

        /// <summary>
        /// Invalidates the scene object cache; should be called at the end of every request cycle.
        /// </summary>
        public static void InvalidateCache()
        {
            _cachedSceneData = null;
            _cacheValid = false;
        }

        /// <summary>
        /// Builds and caches scene traversal metadata once per request.
        /// </summary>
        private static SceneObjectCache GetOrBuildSceneCache()
        {
            if (_cachedSceneData != null && _cacheValid)
                return _cachedSceneData;

            var cache = new SceneObjectCache();
            var roots = GetLoadedSceneRoots().ToList();
            // Pushed in reverse so the stack pops in Hierarchy order.
            var stack = new Stack<(Transform transform, string path, string sceneName, int depth)>();
            for (int i = roots.Count - 1; i >= 0; i--)
                stack.Push((roots[i].transform, roots[i].name, roots[i].scene.name, 0));

            while (stack.Count > 0)
            {
                var (transform, path, sceneName, depth) = stack.Pop();
                var gameObject = transform.gameObject;
                var entityId = UnityObjectIdUtility.GetEntityId(gameObject);

                cache.Objects.Add(gameObject);
                cache.ObjectSet.Add(gameObject);
                if (!string.IsNullOrEmpty(entityId))
                {
                    cache.PathsByEntityId[entityId] = path;
                    cache.DepthsByEntityId[entityId] = depth;
                }
                AddPathLookup(cache, path, gameObject);

                if (!string.IsNullOrEmpty(sceneName))
                    AddPathLookup(cache, sceneName + "/" + path, gameObject);

                for (int i = transform.childCount - 1; i >= 0; i--)
                {
                    var child = transform.GetChild(i);
                    stack.Push((child, path + "/" + child.name, sceneName, depth + 1));
                }
            }

            _cachedSceneData = cache;
            _cacheValid = true;
            return cache;
        }

        /// <summary>
        /// Efficiently enumerates all GameObjects in the scene via root-node traversal (faster than FindObjectsOfType).
        /// Results are cached per request to avoid repeated traversal within the same skill execution.
        /// </summary>
        private static IEnumerable<GameObject> GetAllSceneObjects()
        {
            foreach (var go in GetOrBuildSceneCache().Objects)
            {
                if (go != null)
                    yield return go;
            }
        }

        /// <summary>
        /// Gets the cached list of scene objects for the current request.
        /// </summary>
        public static IReadOnlyList<GameObject> GetSceneObjects()
        {
            return GetOrBuildSceneCache().Objects;
        }

        /// <summary>
        /// Enumerates root GameObjects across all loaded scenes (and DontDestroyOnLoad in Play mode)
        /// in Hierarchy order without building the full scene object cache.
        /// </summary>
        internal static IEnumerable<GameObject> GetSceneRoots()
        {
            return GetLoadedSceneRoots();
        }

        /// <summary>
        /// Gets a scene object's depth in the hierarchy (via cache). For non-scene objects, falls back to walking up parents one by one.
        /// </summary>
        public static int GetDepth(GameObject go)
        {
            if (go == null)
                return 0;

            var entityId = UnityObjectIdUtility.GetEntityId(go);
            if (_cachedSceneData != null && _cacheValid &&
                !string.IsNullOrEmpty(entityId) &&
                _cachedSceneData.DepthsByEntityId.TryGetValue(entityId, out var depth))
                return depth;

            depth = 0;
            var parent = go.transform.parent;
            while (parent != null)
            {
                depth++;
                parent = parent.parent;
            }

            if (_cachedSceneData != null && _cacheValid && !string.IsNullOrEmpty(entityId))
                _cachedSceneData.DepthsByEntityId[entityId] = depth;

            return depth;
        }

        private static void AddPathLookup(SceneObjectCache cache, string path, GameObject go)
        {
            if (string.IsNullOrEmpty(path))
                return;

            if (!cache.ExactPathLookup.ContainsKey(path))
                cache.ExactPathLookup[path] = go;
            if (!cache.PathLookup.ContainsKey(path))
                cache.PathLookup[path] = go;
        }

        /// <summary>
        /// Adds a GameObject created during the current request, with its children, to the request cache, so later lookups
        /// in the same request see it without a full rebuild. No-op when no cache has been built yet (the next build walks the live scene).
        /// </summary>
        internal static void RegisterCreated(GameObject go)
        {
            if (go == null || _cachedSceneData == null || !_cacheValid)
                return;

            var cache = _cachedSceneData;
            if (cache.ObjectSet.Contains(go))
                return;

            int depth = 0;
            for (var parent = go.transform.parent; parent != null; parent = parent.parent)
                depth++;

            var sceneName = go.scene.name;
            var stack = new Stack<(Transform transform, string path, int depth)>();
            stack.Push((go.transform, GetPath(go), depth));
            while (stack.Count > 0)
            {
                var (transform, path, level) = stack.Pop();
                var current = transform.gameObject;
                if (!cache.ObjectSet.Add(current))
                    continue;
                var entityId = UnityObjectIdUtility.GetEntityId(current);

                cache.Objects.Add(current);
                if (!string.IsNullOrEmpty(entityId))
                {
                    cache.PathsByEntityId[entityId] = path;
                    cache.DepthsByEntityId[entityId] = level;
                }
                AddPathLookup(cache, path, current);
                if (!string.IsNullOrEmpty(sceneName))
                    AddPathLookup(cache, sceneName + "/" + path, current);

                for (int i = transform.childCount - 1; i >= 0; i--)
                {
                    var child = transform.GetChild(i);
                    stack.Push((child, path + "/" + child.name, level + 1));
                }
            }
        }

        internal static string NormalizePathKey(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;

            var parts = path
                .Split(new[] { '/' }, System.StringSplitOptions.RemoveEmptyEntries)
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .ToArray();

            return parts.Length == 0 ? null : string.Join("/", parts);
        }

        private static IEnumerable<Scene> GetLoadedScenes()
        {
#if UNITY_6000_4_OR_NEWER
            // On Unity 6000.4+ the sceneCount/GetSceneAt scan can skip a freshly created active scene,
            // so enumerate the active scene as a fallback when the scan did not reach it (never double counts).
            var activeScene = SceneManager.GetActiveScene();
            bool activeSceneEnumerated = false;
#endif

            for (int sceneIndex = 0; sceneIndex < SceneManager.sceneCount; sceneIndex++)
            {
                var scene = SceneManager.GetSceneAt(sceneIndex);
                if (!scene.IsValid() || !scene.isLoaded)
                    continue;

#if UNITY_6000_4_OR_NEWER
                if (scene == activeScene)
                    activeSceneEnumerated = true;
#endif

                yield return scene;
            }

#if UNITY_6000_4_OR_NEWER
            if (!activeSceneEnumerated && activeScene.IsValid() && activeScene.isLoaded)
                yield return activeScene;
#endif
        }

        private static IEnumerable<GameObject> GetLoadedSceneRoots()
        {
            foreach (var scene in GetLoadedScenes())
            {
                foreach (var root in scene.GetRootGameObjects())
                    yield return root;
            }

            foreach (var root in GetDontDestroyOnLoadRoots())
                yield return root;
        }

        /// <summary>
        /// Scene name Unity assigns to the DontDestroyOnLoad pseudo-scene (Play mode only).
        /// SceneManager never lists it, so it cannot be reached through sceneCount/GetSceneAt.
        /// </summary>
        internal const string DontDestroyOnLoadSceneName = "DontDestroyOnLoad";

        /// <summary>
        /// Root GameObjects of the DontDestroyOnLoad pseudo-scene. Empty outside Play mode,
        /// where that scene does not exist. Assets are excluded by the scene validity check.
        /// </summary>
        internal static List<GameObject> GetDontDestroyOnLoadRoots()
        {
            var roots = new List<GameObject>();
            // Outside Play mode the scan below would walk every loaded object to find nothing.
            if (!EditorApplication.isPlaying)
                return roots;

            foreach (var go in Internal.FindHelper.FindAll<GameObject>(includeInactive: true))
            {
                if (go == null)
                    continue;

                var scene = go.scene;
                if (scene.IsValid() && scene.name == DontDestroyOnLoadSceneName && go.transform.parent == null)
                    roots.Add(go);
            }
            return roots;
        }

        /// <summary>
        /// Finds a GameObject using a flexible set of parameters.
        /// Priority order: entityId &gt; instanceId &gt; path &gt; name (exact) &gt; name (as a hierarchy path, only when it contains '/') &gt; name (whole word, then contains) &gt; tag &gt; component type.
        /// An id decides alone: one that names no GameObject or component returns null instead of falling back to a lower
        /// locator, which could land on a same-name object. A missed path still falls back to the name.
        /// Non-exact resolutions are recorded for <see cref="DrainResolutionNotes"/>.
        /// </summary>
        /// <param name="name">Simple name (exact match first; a name containing '/' with no exact match is tried as a hierarchy path, e.g. "Root/Hall/Markers"; then falls back to whole-word, then contains match; when that fallback is ambiguous the first match is returned — <see cref="FindOrError"/> rejects it instead)</param>
        /// <param name="instanceId">Legacy Unity instance ID</param>
        /// <param name="path">Hierarchy path, e.g. "Parent/Child/Target"</param>
        /// <param name="tag">Look up by tag, e.g. "MainCamera", "Player"</param>
        /// <param name="componentType">Find the first object carrying this component, e.g. "Camera"</param>
        /// <param name="entityId">Unity EntityId, represented as a decimal ulong string</param>
        /// <returns>The found GameObject, or null if not found</returns>
        public static GameObject Find(string name = null, int instanceId = 0, string path = null, string tag = null, string componentType = null, string entityId = null)
        {
            var go = Resolve(name, instanceId, path, tag, componentType, entityId, out var ambiguousMatches, out _);
            // Find has no error channel, so an ambiguous word/substring match keeps its historical first-match
            // result; the note makes that choice visible instead of silent. FindOrError rejects it outright.
            if (ambiguousMatches != null)
                AddResolutionNote($"name '{name}' has no exact match and {ambiguousMatches.Count} objects contain it; used the first, '{go.name}' (path: {GetPath(go)})");
            return go;
        }

        /// <summary>
        /// The shared lookup behind <see cref="Find"/> and <see cref="FindOrError"/>. A name with no exact match that
        /// contains '/' is resolved as a hierarchy path (<see cref="FindByPath"/>: inactive objects, a leading '/' and a
        /// scene-name prefix are accepted) before the word/substring fallback runs, and the note says so. Ids never get here.
        /// When the name's word/substring fallback matches several objects, <paramref name="ambiguousMatches"/> lists
        /// them and the first is returned.
        /// When a given id names no GameObject, null is returned and <paramref name="idMissError"/> is the error to report.
        /// </summary>
        private static GameObject Resolve(string name, int instanceId, string path, string tag, string componentType, string entityId,
            out List<GameObject> ambiguousMatches, out object idMissError)
        {
            ambiguousMatches = null;
            idMissError = null;

            // Priority 1: EntityId (most precise, and compatible with Unity 6000.5).
            if (UnityObjectIdUtility.IsGivenEntityId(entityId))
                return ResolveId("entityId", entityId.Trim(), UnityObjectIdUtility.EntityIdToObject(entityId), name, path, out idMissError);

            // Priority 2: legacy instance ID.
            if (instanceId != 0)
                return ResolveId("instanceId", instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    UnityObjectIdUtility.ObjectIdToObject(instanceId), name, path, out idMissError);

            // Priority 3: Hierarchy path (can locate nested objects).
            bool pathMissed = false;
            if (!string.IsNullOrEmpty(path))
            {
                var go = FindByPath(path);
                if (go != null)
                {
                    NoteInexactPath(path, go);
                    return go;
                }
                pathMissed = true;
            }

            // Priority 4: look up by simple name, exact match first, then a hierarchy path (only for a name containing '/'),
            // then whole-word, then substring.
            if (!string.IsNullOrEmpty(name))
            {
                var go = FindByExactName(name);
                // Callers often pass "Root/Hall/Markers" as a name. Unity names may contain '/', so an exact match wins;
                // trying the path before the fuzzy tiers keeps a substring hit from binding the wrong object.
                if (go == null && name.IndexOf('/') >= 0)
                {
                    go = FindByPath(name);
                    if (go != null)
                    {
                        AddResolutionNote($"name '{name}' has no exact match; resolved as a hierarchy path (path: {GetPath(go)})");
                        NoteInexactPath(name, go);
                    }
                }
                if (go == null)
                {
                    var matches = FindByNameFallback(name, out var strategy);
                    if (matches.Count > 1)
                    {
                        ambiguousMatches = matches;
                        return matches[0];
                    }
                    if (matches.Count == 1)
                    {
                        go = matches[0];
                        AddResolutionNote($"name '{name}' has no exact match; resolved by {strategy} to '{go.name}' (path: {GetPath(go)})");
                    }
                }

                if (go != null)
                {
                    if (pathMissed)
                        AddResolutionNote($"path '{path}' not found; resolved by name '{name}' instead (path: {GetPath(go)})");
                    return go;
                }
            }

            // Priority 5: look up by tag.
            if (!string.IsNullOrEmpty(tag))
            {
                var go = GetAllSceneObjects().FirstOrDefault(candidate =>
                {
                    try { return candidate.CompareTag(tag); }
                    catch { return false; }
                });
                if (go != null)
                    return go;
            }

            // Priority 6: look up by component type.
            if (!string.IsNullOrEmpty(componentType))
            {
                var go = FindByComponent(componentType);
                if (go != null)
                    return go;
            }

            return null;
        }

        /// <summary>
        /// An id names its object or nothing. A miss becomes <paramref name="idMissError"/> and is never handed on to the
        /// path or name, which could bind a same-name object; a name or path given alongside a hit is only noted.
        /// </summary>
        private static GameObject ResolveId(string kind, string id, UnityEngine.Object found, string name, string path, out object idMissError)
        {
            var go = found as GameObject ?? (found as Component)?.gameObject;
            if (go == null)
            {
                idMissError = BuildIdMissError(kind, id, found);
                return null;
            }

            idMissError = null;
            var outranked = new List<string>();
            if (!string.IsNullOrEmpty(name) && !string.Equals(name, go.name, System.StringComparison.OrdinalIgnoreCase))
                outranked.Add($"name '{name}'");
            if (!string.IsNullOrEmpty(path) && !PathNamesObject(path, go))
                outranked.Add($"path '{path}'");
            if (outranked.Count > 0)
                AddResolutionNote($"{kind} {id} outranks {string.Join(" and ", outranked)}; used '{GetPath(go)}'");
            if (!IsInOpenScene(go))
                AddResolutionNote($"{kind} {id} names '{go.name}' outside the open scenes (Prefab Mode or a prefab asset)");
            return go;
        }

        private static bool PathNamesObject(string path, GameObject go)
        {
            var key = NormalizePathKey(path);
            var actual = GetPath(go);
            var sceneName = go.scene.name;
            return string.Equals(key, actual, System.StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(sceneName) && string.Equals(key, sceneName + "/" + actual, System.StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Whether the object lives in a loaded scene (or DontDestroyOnLoad), not in Prefab Mode or an asset.</summary>
        internal static bool IsInOpenScene(GameObject go)
        {
            if (go == null)
                return false;

            var scene = go.scene;
            if (!scene.IsValid())
                return false;
            if (scene.name == DontDestroyOnLoadSceneName)
                return true;

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).handle == scene.handle)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The answer for an id that names no GameObject or component. A stale id is the usual cause: ids last one editor
        /// session, and a deleted, reloaded or re-created object gets a new one.
        /// </summary>
        private static object BuildIdMissError(string kind, string id, UnityEngine.Object found)
        {
            string error;
            string reason;
            if (found != null)
            {
                error = $"{kind} {id} names a {found.GetType().Name}, not a GameObject or a component";
                reason = "Pass the id of a scene GameObject or of one of its components; gameobject:find and scene:get_hierarchy return them.";
            }
            else if (kind == "instanceId" && !UnityObjectIdUtility.HasLegacyInstanceIds)
            {
                error = $"GameObject not found: {kind} {id}";
                reason = "This Unity version has no legacy instance ids (responses report instanceId 0): retry with the object's entityId, path or name.";
            }
            else
            {
                error = $"GameObject not found: {kind} {id}";
                reason = $"The {kind} may be stale: ids last one editor session, and a deleted, reloaded or re-created object gets a new one. " +
                         "Retry with the object's path or name, or look up its current entityId with gameobject:find.";
            }

            return new
            {
                error,
                errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
                retryStrategy = SkillErrorResponse.RetryFindAndRetry,
                relatedSkills = new[] { "gameobject", "scene:get_hierarchy" },
                suggestedFixes = new[] { new { action = "find_target", skill = "gameobject", args = new { action = "find" }, reason } }
            };
        }

        /// <summary>
        /// The exact-name tier: a case-sensitive match wins, otherwise the first case-insensitive one. Records a note when
        /// the match differs in case or when several objects share the name (the first in hierarchy order is used).
        /// </summary>
        private static GameObject FindByExactName(string name)
        {
            GameObject first = null;
            GameObject sameCase = null;
            int count = 0;
            foreach (var candidate in GetAllSceneObjects())
            {
                if (!candidate.name.Equals(name, System.StringComparison.OrdinalIgnoreCase))
                    continue;
                count++;
                if (first == null)
                    first = candidate;
                if (sameCase == null && string.Equals(candidate.name, name, System.StringComparison.Ordinal))
                    sameCase = candidate;
            }

            var go = sameCase ?? first;
            if (go == null)
                return null;

            if (sameCase == null)
                AddResolutionNote($"name '{name}' matched '{go.name}' case-insensitively (path: {GetPath(go)})");
            if (count > 1)
                AddResolutionNote($"name '{name}' matches {count} objects; used '{GetPath(go)}' — pass path or entityId to target another");
            return go;
        }

        /// <summary>
        /// The fallback tiers for a name with no exact match: objects having it as a whole word ("Room" in "Room_Light"),
        /// or failing that, objects containing it as a substring. Returns every match of the first tier that has any.
        /// </summary>
    }

    /// <summary>
}

// Producer:Betsy
