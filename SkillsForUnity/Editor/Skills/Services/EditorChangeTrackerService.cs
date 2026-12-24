using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// The persisted, bounded editor-change log behind editor:change_journal. It continuously observes scene structure,
    /// serialized properties, and imported files, with no need to start a recording session. Entries are stored under Library:
    /// that lets them survive domain reloads while staying out of version control and the user's Assets folder.
    ///
    /// Disk history is a chain of segments: the active <c>editor_changes.jsonl</c> plus rotated <c>editor_changes.1.jsonl</c>
    /// (newest) to <c>editor_changes.10.jsonl</c>. A segment is rotated once it holds <see cref="SegmentMaxEntries"/> entries or
    /// <see cref="SegmentMaxBytes"/> bytes; files are only ever appended to or renamed, never rewritten. The in-memory ring
    /// (<see cref="BufferCapacity"/>) is what <see cref="ReadChanges"/> serves.
    /// </summary>
    [InitializeOnLoad]
    public static partial class EditorChangeTrackerService
    {
        internal const int BufferCapacity = 500;
        internal const int DefaultReadLimit = 100;
        internal const int MaxReadLimit = 500;

        internal const int SegmentMaxEntries = 2000;
        internal const long SegmentMaxBytes = 8L * 1024 * 1024;
        internal const int MaxRotatedSegments = 10;

        internal const string AgentMixed = "mixed";
        internal const string AgentUnknown = "unknown";

        private const double PropertyDebounceSeconds = 0.25;

        /// <summary>Changes per scene_changes entry, and paths per list of a file_changes entry.</summary>
        internal const int MaxChangesPerEvent = 200;

        /// <summary>
        /// Safety bound of one flush (an ObjectChangeEvents batch, a debounced property flush, an asset postprocess callback).
        /// A flush goes out as consecutive entries of at most <see cref="MaxChangesPerEvent"/>, so nothing is dropped until it
        /// would take more than this many entries: only then does its last entry count the rest in <c>omitted</c>. The bound
        /// keeps one huge operation from pushing everything else out of the in-memory ring and the rotated files.
        /// </summary>
        internal const int MaxEventsPerFlush = 50;

        /// <summary>Changes one flush lists (per list for file_changes) before the rest is only counted.</summary>
        internal const int MaxChangesPerFlush = MaxChangesPerEvent * MaxEventsPerFlush;

        private const int MaxValueChars = 300;
        private const string RelativeLogPath = "Library/UnitySkills/editor_changes.jsonl";

        /// <summary>
        /// Loaded scenes with more GameObjects than this skip the synchronous full-scene catalog walk on domain reload,
        /// scene open, and undo/redo, switching to on-demand cataloging of touched and selected objects instead.
        /// </summary>
        internal const int DefaultMaxFullCatalogObjects = 5000;
        internal const int MaxSelectionWarmupObjects = 256;
        internal const int LargeSceneSubtreeCap = 256;

        /// <summary>Same shape as <see cref="ClientProcessResolver.TryGetAgentId"/>, so the attribution rule can be tested with a fake.</summary>
        internal delegate bool AgentLookup(int remotePort, out string agentId);

        private sealed class CatalogEntry
        {
            public string EntityId;
            public int InstanceId;
            public string ParentEntityId;
            public string Name;
            public string Path;
            public string ScenePath;
            public List<string> ComponentTypes;
        }

        private sealed class PendingPropertyChange
        {
            public string Source;
            public string Agent;
            public bool IsPlaying;
            public JObject Change;
        }

        private static readonly Queue<JObject> Buffer = new Queue<JObject>(BufferCapacity + 1);
        private static readonly Dictionary<string, CatalogEntry> Catalog =
            new Dictionary<string, CatalogEntry>(StringComparer.Ordinal);
        private static readonly Dictionary<string, HashSet<string>> CatalogChildren =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        private static readonly List<Component> SharedComponents = new List<Component>(8);
        private static readonly List<GameObject> SharedRootObjects = new List<GameObject>(64);
        private static readonly Dictionary<string, PendingPropertyChange> PendingProperties =
            new Dictionary<string, PendingPropertyChange>(StringComparer.Ordinal);

        private static bool _loaded;
        private static bool _largeSceneOnDemandCatalog;
        private static bool _propertyFlushScheduled;
        private static double _propertyFlushDue;
        private static long _seq;
        private static int _restDepth;
        private static string _restAgent;
        private static int _activeEntries;
        private static long _activeBytes;
        private static bool _rotationFailureLogged;

        internal static string OverrideLogPathForTests;
        internal static int OverrideSegmentMaxEntriesForTests;
        internal static long OverrideSegmentMaxBytesForTests;
        internal static bool? OverrideIsPlayingForTests;
        internal static int? OverrideMaxFullCatalogObjectsForTests;

        internal static bool IsLargeSceneOnDemandCatalog => _largeSceneOnDemandCatalog;
        internal static int CatalogCountForTests => Catalog.Count;
        internal static int CatalogChildrenIndexCountForTests => CatalogChildren.Count;

        static EditorChangeTrackerService()
        {
            if (ImportWorkerGate.IsWorkerProcess) return;

            try
            {
                EnsureLoaded();
                RebuildCatalog();
                ObjectChangeEvents.changesPublished += OnChangesPublished;
                Undo.postprocessModifications += OnPostprocessModifications;
                Undo.undoRedoPerformed += OnUndoRedoPerformed;
                EditorSceneManager.sceneOpened += OnSceneOpened;
                EditorSceneManager.sceneSaved += OnSceneSaved;
                Selection.selectionChanged += OnSelectionChanged;
                AssemblyReloadEvents.beforeAssemblyReload += FlushPendingProperties;
                EditorApplication.quitting += FlushPendingProperties;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogError("EditorChangeTrackerService init failed: " + ex);
            }
        }

        /// <summary>
        /// Marks changes triggered by a REST skill, so callers can distinguish them from manual edits. Also decides which
        /// caller the journal attributes them to: the first request of a depth window sets it, a different caller joining
        /// the same window turns it into <see cref="AgentMixed"/>.
        /// </summary>
        public static void BeginRestExecution()
        {
            string agent = ResolveRestAgent(SkillsAuditLog.CaptureRequestContext(), ClientProcessResolver.TryGetAgentId);
            if (_restDepth == 0)
                _restAgent = agent;
            else if (!string.Equals(_restAgent, agent, StringComparison.Ordinal))
                _restAgent = AgentMixed;
            _restDepth++;
        }

        public static void EndRestExecution()
        {
            EditorApplication.CallbackFunction tick = null;
            tick = () =>
            {
                EditorApplication.update -= tick;
                EndRestWindowStep();
            };
            EditorApplication.update += tick;
        }

        private static void EndRestWindowStep()
        {
            if (_restDepth > 0)
                _restDepth--;
            if (_restDepth == 0)
                _restAgent = null;
        }

        /// <summary>
        /// The REST caller's agent id. An explicit X-Agent-Id wins; otherwise the process resolver's answer for the remote
        /// port, then the header/User-Agent guess. No request context (panel, tests) or no usable id gives
        /// <see cref="AgentUnknown"/>.
        /// </summary>
        internal static string ResolveRestAgent(SkillsAuditLog.AmbientContext context, AgentLookup lookup)
        {
            if (!context.Active)
                return AgentUnknown;

            string agent = context.FallbackAgentId;
            if (!context.AgentIdIsExplicit && context.RemotePort > 0 &&
                lookup(context.RemotePort, out var resolved) && !string.IsNullOrEmpty(resolved))
            {
                agent = resolved;
            }
            return string.IsNullOrEmpty(agent) ? AgentUnknown : agent;
        }

        /// <summary>The seq of the newest journal entry, after pending property changes are flushed; a workflow step records it as its cursor.</summary>
        internal static long CurrentCursor
        {
            get
            {
                FlushPendingProperties();
                EnsureLoaded();
                return _seq;
            }
        }

        /// <summary>
        /// The entries with seq above <paramref name="cursor"/>, oldest first. <paramref name="coverage"/> is "full" when nothing
        /// after the cursor was dropped, "partial" when rotation dropped some of it, and "unknown" when the cursor names no
        /// position of this journal (0, or past its newest seq after a reset).
        /// </summary>
        internal static List<JObject> ReadSince(long cursor, out string coverage)
        {
            EnsureLoaded();
            FlushPendingProperties();

            if (cursor > _seq)
            {
                coverage = "unknown";
                return new List<JObject>();
            }
            if (cursor <= 0)
            {
                coverage = "unknown";
                return Buffer.ToList();
            }

            long bufferOldest = Buffer.Count > 0 ? Buffer.Peek().Value<long>("seq") : _seq + 1;
            if (bufferOldest <= cursor + 1)
            {
                coverage = "full";
                return Buffer.Where(e => e.Value<long>("seq") > cursor).ToList();
            }

            // The ring no longer reaches the cursor: scan the segments from the newest, and stop at the one holding the cursor.
            var found = new List<JObject>();
            coverage = "partial";
            foreach (string file in new[] { LogPath }.Concat(Enumerable.Range(1, MaxRotatedSegments).Select(SegmentPath)))
            {
                if (!File.Exists(file))
                    continue;
                List<JObject> entries;
                try { entries = ReadSegmentEntries(file); }
                catch (IOException) { continue; }

                var seqs = entries.Select(e => e.Value<long?>("seq") ?? 0).Where(seq => seq > 0).ToList();
                if (seqs.Count == 0)
                    continue;
                found.AddRange(entries.Where(e => (e.Value<long?>("seq") ?? 0) > cursor));
                if (seqs.Min() <= cursor + 1)
                {
                    coverage = "full";
                    break;
                }
            }
            return found.OrderBy(e => e.Value<long>("seq")).ToList();
        }

        private static List<JObject> ReadSegmentEntries(string path)
        {
            var entries = new List<JObject>();
            foreach (string line in ReadLinesShared(path))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                try { entries.Add(JObject.Parse(line)); }
                catch (JsonReaderException) { }
            }
            return entries;
        }

        public static object ReadChanges(long since = 0, string types = null, string source = "all", int limit = DefaultReadLimit)
        {
            EnsureLoaded();
            FlushPendingProperties();

            if (since < 0)
                return new { error = "'since' must be a non-negative cursor." };
            if (limit < 1 || limit > MaxReadLimit)
                return new { error = $"'limit' must be between 1 and {MaxReadLimit}." };

            if (!TryParseTypes(types, out var typeFilter, out var typeError))
                return new { error = typeError };
            if (!TryNormalizeSource(source, out var normalizedSource, out var sourceError))
                return new { error = sourceError };

            var matching = Buffer
                .Where(e => e.Value<long>("seq") > since)
                .Where(e => typeFilter == null || typeFilter.Contains(e.Value<string>("type")))
                .Where(e => normalizedSource == "all" || string.Equals(e.Value<string>("source"), normalizedSource, StringComparison.Ordinal))
                .ToList();

            bool truncated = matching.Count > limit;
            if (truncated)
                matching = matching.Skip(matching.Count - limit).ToList();

            long oldestSeq = Buffer.Count > 0 ? Buffer.Peek().Value<long>("seq") : _seq + 1;
            bool dropped = since + 1 < oldestSeq;

            return new
            {
                success = true,
                hasChanges = matching.Count > 0,
                since,
                cursor = _seq,
                oldestSeq,
                dropped,
                truncated,
                returned = matching.Count,
                retention = BufferCapacity,
                changes = new JArray(matching.Select(e => e.DeepClone()))
            };
        }

        /// <summary>
        /// One asset postprocess callback as consecutive file_changes entries listing at most <see cref="MaxChangesPerEvent"/>
        /// paths per list. Each entry's <c>importedTotal</c> / <c>deletedTotal</c> / <c>movedTotal</c> count the paths it
        /// accounts for: the listed ones, plus on the last entry those past <see cref="MaxChangesPerFlush"/>, which only
        /// <c>omitted</c> counts. A split callback numbers its entries with <c>part</c> / <c>parts</c>.
        /// </summary>
        internal static void RecordFileChanges(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            var importedPaths = CleanPaths(imported, out int importedTotal);
            var deletedPaths = CleanPaths(deleted, out int deletedTotal);
            var movedPaths = CleanPaths(moved, out int movedToTotal);
            var movedFromPaths = CleanPaths(movedFrom, out int movedFromTotal);
            if (importedPaths.Length == 0 && deletedPaths.Length == 0 && movedPaths.Length == 0 && movedFromPaths.Length == 0)
                return;

            var movePairs = new List<JObject>();
            int pairCount = Math.Min(movedPaths.Length, movedFromPaths.Length);
            for (int i = 0; i < pairCount; i++)
                movePairs.Add(new JObject { ["from"] = movedFromPaths[i], ["to"] = movedPaths[i] });

            int movedTotal = Math.Min(movedToTotal, movedFromTotal);
            int longest = Math.Max(importedPaths.Length, Math.Max(deletedPaths.Length, pairCount));
            int parts = Math.Max(1, (longest + MaxChangesPerEvent - 1) / MaxChangesPerEvent);
            string source = CurrentSource();
            for (int part = 0; part < parts; part++)
            {
                bool last = part == parts - 1;
                var importedChunk = importedPaths.Skip(part * MaxChangesPerEvent).Take(MaxChangesPerEvent).ToArray();
                var deletedChunk = deletedPaths.Skip(part * MaxChangesPerEvent).Take(MaxChangesPerEvent).ToArray();
                var movedChunk = movePairs.Skip(part * MaxChangesPerEvent).Take(MaxChangesPerEvent).ToArray();
                int importedCounted = importedChunk.Length + (last ? importedTotal - importedPaths.Length : 0);
                int deletedCounted = deletedChunk.Length + (last ? deletedTotal - deletedPaths.Length : 0);
                int movedCounted = movedChunk.Length + (last ? movedTotal - pairCount : 0);
                int listed = importedChunk.Length + deletedChunk.Length + movedChunk.Length;
                var payload = new JObject
                {
                    ["imported"] = JArray.FromObject(importedChunk),
                    ["deleted"] = JArray.FromObject(deletedChunk),
                    ["moved"] = new JArray(movedChunk),
                    ["count"] = listed,
                    ["omitted"] = importedCounted + deletedCounted + movedCounted - listed,
                    ["importedTotal"] = importedCounted,
                    ["deletedTotal"] = deletedCounted,
                    ["movedTotal"] = movedCounted
                };
                if (parts > 1)
                {
                    payload["part"] = part + 1;
                    payload["parts"] = parts;
                }
                Publish("file_changes", source, payload);
            }
        }

        private static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            try
            {
                var changes = new List<JObject>();
                var vanished = new HashSet<string>(StringComparer.Ordinal);
                int omitted = 0;

                for (int i = 0; i < stream.length; i++)
                {
                    JObject change = null;
                    switch (stream.GetEventType(i))
                    {
                        case ObjectChangeKind.CreateGameObjectHierarchy:
                            stream.GetCreateGameObjectHierarchyEvent(i, out var createArgs);
#if UNITY_6000_4_OR_NEWER
                            change = CaptureCreatedInStream(UnityObjectIdUtility.EntityKey(createArgs.entityId), vanished);
#else
                            change = CaptureCreatedInStream(UnityObjectIdUtility.EntityKey(createArgs.instanceId), vanished);
#endif
                            break;

                        case ObjectChangeKind.DestroyGameObjectHierarchy:
                            stream.GetDestroyGameObjectHierarchyEvent(i, out var destroyArgs);
#if UNITY_6000_4_OR_NEWER
                            change = CaptureDestroyedInStream(UnityObjectIdUtility.EntityKey(destroyArgs.entityId), vanished);
#else
                            change = CaptureDestroyedInStream(UnityObjectIdUtility.EntityKey(destroyArgs.instanceId), vanished);
#endif
                            break;

                        case ObjectChangeKind.ChangeGameObjectParent:
                            stream.GetChangeGameObjectParentEvent(i, out var parentArgs);
#if UNITY_6000_4_OR_NEWER
                            change = CaptureReparented(UnityObjectIdUtility.EntityKey(parentArgs.entityId), UnityObjectIdUtility.EntityKey(parentArgs.newParentEntityId));
#else
                            change = CaptureReparented(UnityObjectIdUtility.EntityKey(parentArgs.instanceId), UnityObjectIdUtility.EntityKey(parentArgs.newParentInstanceId));
#endif
                            break;

                        case ObjectChangeKind.ChangeGameObjectStructure:
                            stream.GetChangeGameObjectStructureEvent(i, out var structureArgs);
#if UNITY_6000_4_OR_NEWER
                            change = CaptureStructure(UnityObjectIdUtility.EntityKey(structureArgs.entityId));
#else
                            change = CaptureStructure(UnityObjectIdUtility.EntityKey(structureArgs.instanceId));
#endif
                            break;

                        case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                            stream.GetChangeGameObjectStructureHierarchyEvent(i, out var hierarchyArgs);
#if UNITY_6000_4_OR_NEWER
                            change = CaptureStructure(UnityObjectIdUtility.EntityKey(hierarchyArgs.entityId));
#else
                            change = CaptureStructure(UnityObjectIdUtility.EntityKey(hierarchyArgs.instanceId));
#endif
                            break;

                        case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                            stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var propertyArgs);
#if UNITY_6000_4_OR_NEWER
                            RefreshCatalogForObject(UnityObjectIdUtility.EntityKey(propertyArgs.entityId));
#else
                            RefreshCatalogForObject(UnityObjectIdUtility.EntityKey(propertyArgs.instanceId));
#endif
                            break;

                        case ObjectChangeKind.ChangeChildrenOrder:
                            stream.GetChangeChildrenOrderEvent(i, out var orderArgs);
#if UNITY_6000_4_OR_NEWER
                            change = CaptureReordered(UnityObjectIdUtility.EntityKey(orderArgs.entityId));
#else
                            change = CaptureReordered(UnityObjectIdUtility.EntityKey(orderArgs.instanceId));
#endif
                            break;

#if UNITY_6000_0_OR_NEWER
                        case ObjectChangeKind.ChangeRootOrder:
                            stream.GetChangeRootOrderEvent(i, out var rootOrderArgs);
                            change = new JObject
                            {
                                ["kind"] = "root_order_changed",
                                ["scene"] = rootOrderArgs.scene.name,
                                ["scenePath"] = rootOrderArgs.scene.path
                            };
                            break;
#endif
                    }

                    if (change == null)
                        continue;
                    if (changes.Count < MaxChangesPerFlush)
                        changes.Add(change);
                    else
                        omitted++;
                }

                if (changes.Count > 0)
                    PublishSceneChanges(changes, omitted, CurrentSource());
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Editor change tracker failed to process scene changes: " + ex.Message);
            }
        }

        internal static UndoPropertyModification[] OnPostprocessModifications(UndoPropertyModification[] modifications)
        {
            try
            {
                string source = CurrentSource();
                string agent = CurrentAgent();
                bool isPlaying = IsPlayingNow();
                foreach (var modification in modifications ?? Array.Empty<UndoPropertyModification>())
                    CapturePropertyModification(modification, source, agent, isPlaying);

                if (PendingProperties.Count > 0)
                    SchedulePropertyFlush();
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Editor change tracker failed to process property changes: " + ex.Message);
            }
            return modifications;
        }

        private static void CapturePropertyModification(UndoPropertyModification modification, string source, string agent, bool isPlaying)
        {
            var current = modification.currentValue;
            if (current?.target == null)
                return;

            string propertyPath = current.propertyPath ?? string.Empty;
            if (propertyPath == "m_RootOrder" || propertyPath.StartsWith("m_LocalEulerAnglesHint", StringComparison.Ordinal))
                return;

            var target = current.target;
            var go = target as GameObject ?? (target as Component)?.gameObject;
            string assetPath = EditorUtility.IsPersistent(target) ? AssetDatabase.GetAssetPath(target) : null;
            if (go == null && string.IsNullOrEmpty(assetPath))
                return;

            string targetKey = go != null
                ? UnityObjectIdUtility.GetEntityId(go) + ":" + target.GetType().FullName
                : assetPath + ":" + target.GetType().FullName;
            // Play state is part of the key: edit-mode and play-mode changes to one property must stay two entries,
            // because play-mode records are exempt from scope checks and the edit-mode one must not hide in them.
            string key = source + ":" + (isPlaying ? "play" : "edit") + ":" + targetKey + ":" + propertyPath;

            var change = new JObject
            {
                ["kind"] = "property_changed",
                ["targetType"] = target.GetType().Name,
                ["property"] = propertyPath,
                ["previousValue"] = Truncate(modification.previousValue?.value, MaxValueChars),
                ["value"] = Truncate(current.value, MaxValueChars)
            };

            if (go != null)
            {
                AddGameObjectIdentity(change, go);
            }

            // An object inside a prefab asset has no scene: its asset path is what places it (prefab_apply writes there).
            if (!string.IsNullOrEmpty(assetPath))
            {
                change["assetPath"] = assetPath;
            }

            if (current.objectReference != null)
            {
                var reference = current.objectReference;
                var referenceGo = reference as GameObject ?? (reference as Component)?.gameObject;
                change["objectReference"] = new JObject
                {
                    ["name"] = reference.name,
                    ["type"] = reference.GetType().Name,
                    ["path"] = EditorUtility.IsPersistent(reference)
                        ? AssetDatabase.GetAssetPath(reference)
                        : referenceGo != null ? GameObjectFinder.GetPath(referenceGo) : null
                };
            }

            if (PendingProperties.TryGetValue(key, out var existing))
            {
                existing.Change["value"] = change["value"];
                existing.Change["objectReference"] = change["objectReference"];
                if (!string.Equals(existing.Agent, agent, StringComparison.Ordinal))
                    existing.Agent = AgentMixed;
            }
            else
            {
                PendingProperties[key] = new PendingPropertyChange
                {
                    Source = source,
                    Agent = agent,
                    IsPlaying = isPlaying,
                    Change = change
                };
            }

            _propertyFlushDue = EditorApplication.timeSinceStartup + PropertyDebounceSeconds;
        }

        private static void SchedulePropertyFlush()
        {
            if (_propertyFlushScheduled)
                return;
            _propertyFlushScheduled = true;
            EditorApplication.update += FlushPropertiesWhenDue;
        }

        private static void FlushPropertiesWhenDue()
        {
            if (EditorApplication.timeSinceStartup < _propertyFlushDue)
                return;
            EditorApplication.update -= FlushPropertiesWhenDue;
            _propertyFlushScheduled = false;
            FlushPendingProperties();
        }

        internal static void FlushPendingProperties()
        {
            if (_propertyFlushScheduled)
            {
                EditorApplication.update -= FlushPropertiesWhenDue;
                _propertyFlushScheduled = false;
            }
            if (PendingProperties.Count == 0)
                return;

            // The debounce outlives the REST window that caused the change, so attribution is the value captured with each
            // change, not whatever is current now.
            foreach (var group in PendingProperties.Values.GroupBy(p => new { p.Source, p.Agent, p.IsPlaying }))
            {
                var changes = group.Take(MaxChangesPerFlush).Select(p => p.Change).ToList();
                PublishSceneChanges(changes, group.Count() - changes.Count, group.Key.Source, group.Key.Agent,
                    group.Key.IsPlaying);
            }
            PendingProperties.Clear();
        }

        /// <summary>
        /// One flush of scene changes as consecutive scene_changes entries of at most <see cref="MaxChangesPerEvent"/> changes
        /// each. <paramref name="omitted"/> (the changes past <see cref="MaxChangesPerFlush"/>) is counted on the last entry;
        /// a split flush numbers its entries with <c>part</c> / <c>parts</c>.
        /// </summary>
        private static void PublishSceneChanges(IList<JObject> changes, int omitted, string source, string agent = null,
            bool? isPlaying = null)
        {
            int parts = Math.Max(1, (changes.Count + MaxChangesPerEvent - 1) / MaxChangesPerEvent);
            for (int part = 0; part < parts; part++)
            {
                var chunk = new JArray(changes.Skip(part * MaxChangesPerEvent).Take(MaxChangesPerEvent));
                int chunkOmitted = part == parts - 1 ? omitted : 0;
                var payload = new JObject
                {
                    ["count"] = chunk.Count + chunkOmitted,
                    ["omitted"] = chunkOmitted,
                    ["changes"] = chunk
                };
                if (parts > 1)
                {
                    payload["part"] = part + 1;
                    payload["parts"] = parts;
                }
                Publish("scene_changes", source, payload, agent, isPlaying);
            }
        }

        private static void OnUndoRedoPerformed()
        {
            Publish("undo_redo", CurrentSource(), new JObject
            {
                ["note"] = "Unity does not expose whether this callback was undo or redo; inspect the related scene_changes entries."
            });
            RebuildCatalog();
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            Publish("scene_opened", CurrentSource(), new JObject
            {
                ["name"] = scene.name,
                ["path"] = scene.path,
                ["mode"] = mode.ToString()
            });
            RebuildCatalog();
        }

        private static void OnSceneSaved(Scene scene)
        {
            FlushPendingProperties();
            Publish("scene_saved", CurrentSource(), new JObject
            {
                ["name"] = scene.name,
                ["path"] = scene.path
            });
        }

        internal static void OnSelectionChanged()
        {
            if (!_largeSceneOnDemandCatalog)
                return;

            try
            {
                var selected = Selection.gameObjects;
                if (selected == null || selected.Length == 0)
                    return;

                int count = Math.Min(selected.Length, MaxSelectionWarmupObjects);
                for (int i = 0; i < count; i++)
                {
                    var go = selected[i];
                    if (go == null || IsIgnored(go))
                        continue;
                    UpsertCatalog(go);
                }
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Editor change tracker failed to warm selection catalog: " + ex.Message);
            }
        }

        private static int MaxFullCatalogObjects =>
            OverrideMaxFullCatalogObjectsForTests.HasValue
                ? Math.Max(0, OverrideMaxFullCatalogObjectsForTests.Value)
                : DefaultMaxFullCatalogObjects;

        internal static void RebuildCatalog()
        {
            ClearCatalog();
            _largeSceneOnDemandCatalog = false;

            int maxObjects = MaxFullCatalogObjects;
            if (ExceedsCatalogLimit(maxObjects))
            {
                _largeSceneOnDemandCatalog = true;
                SkillsLogger.LogVerbose(
                    $"EditorChangeTrackerService: loaded scene object count exceeds {maxObjects}; switched to on-demand catalog mode.");
                return;
            }

            int visited = 0;
            try
            {
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var scene = SceneManager.GetSceneAt(i);
                    if (!scene.IsValid() || !scene.isLoaded)
                        continue;

                    SharedRootObjects.Clear();
                    scene.GetRootGameObjects(SharedRootObjects);
                    string scenePath = scene.path;
                    for (int r = 0; r < SharedRootObjects.Count; r++)
                    {
                        var root = SharedRootObjects[r];
                        if (root == null)
                            continue;
                        if (!CatalogSubtree(root, root.name, null, scenePath, ref visited, maxObjects))
                        {
                            ClearCatalog();
                            _largeSceneOnDemandCatalog = true;
                            SkillsLogger.LogVerbose(
                                $"EditorChangeTrackerService: loaded scene object count exceeds {maxObjects}; switched to on-demand catalog mode.");
                            return;
                        }
                    }
                }
            }
            finally
            {
                SharedRootObjects.Clear();
            }
        }
    }
}

// Producer:Betsy
