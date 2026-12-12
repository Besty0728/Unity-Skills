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
    public static partial class EditorChangeTrackerService
    {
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

        private static JObject CaptureCreated(string entityId)
        {
            var go = ResolveGameObject(entityId);
            if (go == null || IsIgnored(go))
                return null;
            UpsertCatalog(go);
            CatalogHierarchy(go);

            var change = new JObject { ["kind"] = "gameobject_created" };
            AddGameObjectIdentity(change, go);
            change["components"] = JArray.FromObject(SnapshotComponentTypes(go));
            return change;
        }

        /// <summary>
        /// A GameObject created and destroyed within one change stream (a transactional batch rolled back in the same
        /// request) left no net change, yet its create can no longer resolve the object and its destroy finds no catalog
        /// entry, which would publish a pathless destroy. <paramref name="vanished"/> pairs the two so both are dropped.
        /// </summary>
        internal static JObject CaptureCreatedInStream(string entityId, HashSet<string> vanished)
        {
            var change = CaptureCreated(entityId);
            if (change == null && ResolveGameObject(entityId) == null)
                vanished.Add(entityId);
            return change;
        }

        internal static JObject CaptureDestroyedInStream(string entityId, HashSet<string> vanished)
        {
            if (vanished.Remove(entityId) && !Catalog.ContainsKey(entityId))
                return null;
            return CaptureDestroyed(entityId);
        }

        internal static JObject CaptureDestroyed(string entityId)
        {
            if (!Catalog.TryGetValue(entityId, out var entry))
                return new JObject
                {
                    ["kind"] = "gameobject_destroyed",
                    ["entityId"] = entityId,
                    ["instanceId"] = LegacyInstanceIdFromKey(entityId)
                };

            var change = new JObject
            {
                ["kind"] = "gameobject_destroyed",
                ["name"] = entry.Name,
                ["path"] = entry.Path,
                ["scenePath"] = entry.ScenePath,
                ["components"] = JArray.FromObject(entry.ComponentTypes ?? new List<string>()),
                ["entityId"] = entry.EntityId,
                ["instanceId"] = entry.InstanceId
            };

            string childPrefix = string.IsNullOrEmpty(entry.Path) ? null : entry.Path + "/";
            var removed = Catalog.Where(kv => kv.Key == entityId ||
                    (childPrefix != null && !string.IsNullOrEmpty(kv.Value.Path) &&
                     kv.Value.Path.StartsWith(childPrefix, StringComparison.Ordinal)))
                .Select(kv => kv.Key).ToArray();
            foreach (string id in removed)
                Catalog.Remove(id);
            return change;
        }

        internal static JObject CaptureReparented(string entityId, string newParentEntityId)
        {
            Catalog.TryGetValue(entityId, out var before);
            var go = ResolveGameObject(entityId);
            if (go == null || IsIgnored(go))
                return null;

            var change = new JObject
            {
                ["kind"] = "gameobject_reparented",
                ["name"] = go.name,
                ["fromPath"] = before?.Path,
                ["toPath"] = GameObjectFinder.GetPath(go),
                ["newParentPath"] = go.transform.parent != null ? GameObjectFinder.GetPath(go.transform.parent.gameObject) : null,
                ["newParentEntityId"] = newParentEntityId,
                ["entityId"] = UnityObjectIdUtility.GetEntityId(go),
                ["instanceId"] = UnityObjectIdUtility.GetObjectId(go),
                ["scenePath"] = go.scene.path
            };
            CatalogHierarchy(go);
            return change;
        }

        private static JObject CaptureStructure(string entityId)
        {
            var go = ResolveGameObject(entityId);
            if (go == null || IsIgnored(go))
                return null;

            Catalog.TryGetValue(entityId, out var before);
            var after = SnapshotComponentTypes(go);
            DiffComponentTypes(before?.ComponentTypes, after, out var added, out var removed);
            UpsertCatalog(go);

            var change = new JObject
            {
                ["kind"] = "components_changed",
                ["added"] = JArray.FromObject(added),
                ["removed"] = JArray.FromObject(removed)
            };
            AddGameObjectIdentity(change, go);
            return change;
        }

        private static JObject CaptureReordered(string entityId)
        {
            var go = ResolveGameObject(entityId);
            if (go == null || IsIgnored(go))
                return null;
            var change = new JObject { ["kind"] = "children_reordered" };
            AddGameObjectIdentity(change, go);
            return change;
        }

        private static void RefreshCatalogForObject(string entityId)
        {
            var obj = UnityObjectIdUtility.EntityIdToObject(entityId);
            var go = obj as GameObject ?? (obj as Component)?.gameObject;
            if (go != null && !IsIgnored(go))
                CatalogHierarchy(go);
        }

        private static void RebuildCatalog()
        {
            Catalog.Clear();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.IsValid() || !scene.isLoaded)
                    continue;
                foreach (var root in scene.GetRootGameObjects())
                    CatalogHierarchy(root);
            }
        }

        private static void CatalogHierarchy(GameObject go)
        {
            if (go == null || IsIgnored(go))
                return;
            UpsertCatalog(go);
            foreach (Transform child in go.transform)
                CatalogHierarchy(child.gameObject);
        }

        internal static void UpsertCatalog(GameObject go)
        {
            string id = UnityObjectIdUtility.GetEntityId(go);
            if (id == null)
                return;
            Catalog[id] = new CatalogEntry
            {
                EntityId = id,
                InstanceId = UnityObjectIdUtility.GetObjectId(go),
                Name = go.name,
                Path = GameObjectFinder.GetPath(go),
                ScenePath = go.scene.path,
                ComponentTypes = SnapshotComponentTypes(go)
            };
        }

        private static List<string> SnapshotComponentTypes(GameObject go)
        {
            return go.GetComponents<Component>()
                .Where(component => component != null)
                .Select(component => component.GetType().Name)
                .ToList();
        }

        private static void DiffComponentTypes(List<string> before, List<string> after,
            out string[] added, out string[] removed)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string type in before ?? new List<string>())
            {
                counts.TryGetValue(type, out int count);
                counts[type] = count - 1;
            }
            foreach (string type in after ?? new List<string>())
            {
                counts.TryGetValue(type, out int count);
                counts[type] = count + 1;
            }

            var addedList = new List<string>();
            var removedList = new List<string>();
            foreach (var pair in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                for (int i = 0; i < pair.Value; i++)
                    addedList.Add(pair.Key);
                for (int i = 0; i > pair.Value; i--)
                    removedList.Add(pair.Key);
            }
            added = addedList.ToArray();
            removed = removedList.ToArray();
        }

        private static GameObject ResolveGameObject(string entityId)
        {
            var obj = UnityObjectIdUtility.EntityIdToObject(entityId);
            return obj as GameObject ?? (obj as Component)?.gameObject;
        }

        private static bool IsIgnored(GameObject go)
        {
            return go == null || !go.scene.IsValid() ||
                (go.hideFlags & (HideFlags.DontSave | HideFlags.HideAndDontSave)) != 0;
        }

        private static void AddGameObjectIdentity(JObject target, GameObject go)
        {
            target["name"] = go.name;
            target["entityId"] = UnityObjectIdUtility.GetEntityId(go);
            target["instanceId"] = UnityObjectIdUtility.GetObjectId(go);
            target["path"] = GameObjectFinder.GetPath(go);
            target["scenePath"] = go.scene.path;
        }

        /// <param name="agent">Attribution to store. Null derives it from <paramref name="source"/>: the current REST window's agent for "rest", null for "editor".</param>
        /// <param name="isPlaying">Play state to store. Null reads it now.</param>
        private static void Publish(string type, string source, JObject payload, string agent = null, bool? isPlaying = null)
        {
            EnsureLoaded();
            string entryAgent = agent ??
                (string.Equals(source, "rest", StringComparison.Ordinal) ? (_restAgent ?? AgentUnknown) : null);
            var entry = new JObject
            {
                ["seq"] = ++_seq,
                ["type"] = type,
                ["source"] = source,
                ["agent"] = entryAgent == null ? (JToken)JValue.CreateNull() : new JValue(entryAgent),
                ["isPlaying"] = isPlaying ?? IsPlayingNow(),
                ["tsUtc"] = DateTime.UtcNow.ToString("o"),
                ["payload"] = payload ?? new JObject()
            };
            Buffer.Enqueue(entry);
            while (Buffer.Count > BufferCapacity)
                Buffer.Dequeue();
            Persist(entry);
        }

        private static void EnsureLoaded()
        {
            if (_loaded)
                return;
            _loaded = true;
            Buffer.Clear();
            _seq = 0;
            _activeEntries = 0;
            _activeBytes = 0;

            var ring = new List<JObject>();
            string active = LogPath;
            if (File.Exists(active) && TryReadSegmentTail(active, BufferCapacity, out var activeTail, out int lines, out long activeMaxSeq))
            {
                ring = activeTail;
                _activeEntries = lines;
                _activeBytes = new FileInfo(active).Length;
                _seq = activeMaxSeq;
            }

            // Rotated segments (newest first) top the ring up when the active one holds fewer than BufferCapacity entries, and
            // stand in for the seq counter when the active one is absent or empty, e.g. just after a rotation.
            for (int n = 1; n <= MaxRotatedSegments && (ring.Count < BufferCapacity || _seq == 0); n++)
            {
                string segment = SegmentPath(n);
                if (!File.Exists(segment) || !TryReadSegmentTail(segment, BufferCapacity - ring.Count, out var older, out _, out long segmentMaxSeq))
                    continue;
                _seq = Math.Max(_seq, segmentMaxSeq);
                ring.InsertRange(0, older);
            }

            foreach (var entry in ring)
                Buffer.Enqueue(entry);
        }

        /// <summary>
        /// Reads one segment, keeping only the last <paramref name="keep"/> lines for parsing: a segment can hold thousands of
        /// entries and the ring needs a few hundred. Seq grows with the line order, so the newest line decides the max.
        /// </summary>
        private static bool TryReadSegmentTail(string path, int keep, out List<JObject> entries, out int lineCount, out long maxSeq)
        {
            entries = new List<JObject>();
            lineCount = 0;
            maxSeq = 0;
            try
            {
                var window = new Queue<string>();
                foreach (string line in ReadLinesShared(path))
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    lineCount++;
                    window.Enqueue(line);
                    if (window.Count > keep)
                        window.Dequeue();
                }

                foreach (string line in window)
                {
                    JObject entry;
                    try { entry = JObject.Parse(line); }
                    catch { continue; }
                    long seq = entry.Value<long?>("seq") ?? 0;
                    if (seq <= 0)
                        continue;
                    maxSeq = Math.Max(maxSeq, seq);
                    entries.Add(entry);
                }
                return true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Failed to load editor change journal segment: " + ex.Message);
                return false;
            }
        }

        private static IEnumerable<string> ReadLinesShared(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream, SkillsCommon.Utf8NoBom))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                    yield return line;
            }
        }

        /// <summary>One write per entry, so a concurrent reader sees a whole line or none of it.</summary>
        private static void Persist(JObject entry)
        {
            try
            {
                byte[] bytes = SkillsCommon.Utf8NoBom.GetBytes(entry.ToString(Formatting.None) + Environment.NewLine);
                // A kill can cut a write short; the append starts a new line after such a tail, so it costs one row, not two.
                LibraryStateFile.AppendLines(LogPath, bytes);
                _activeEntries++;
                _activeBytes += bytes.Length;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning("Failed to persist editor change journal: " + ex.Message);
                return;
            }
            RotateIfNeeded();
        }

        private static int EntryCap => OverrideSegmentMaxEntriesForTests > 0 ? OverrideSegmentMaxEntriesForTests : SegmentMaxEntries;

        private static long ByteCap => OverrideSegmentMaxBytesForTests > 0 ? OverrideSegmentMaxBytesForTests : SegmentMaxBytes;

        /// <summary>
        /// Moves the active segment to <c>.1</c> once it is full, shifting older ones up and dropping the oldest. Nothing is
        /// ever overwritten, and any failure (a reader holding a file open on Windows, a read-only folder) just leaves the
        /// segment growing: the next append retries.
        /// </summary>
        private static void RotateIfNeeded()
        {
            if (_activeEntries < EntryCap && _activeBytes < ByteCap)
                return;

            try
            {
                // The lowest free slot is where the shift ends. Normally that is right after the contiguous run of segments;
                // a gap left by an earlier failed shift gets closed first, so a retry never drops a segment that is not due.
                int free = 1;
                while (free <= MaxRotatedSegments && File.Exists(SegmentPath(free)))
                    free++;
                if (free > MaxRotatedSegments)
                {
                    File.Delete(SegmentPath(MaxRotatedSegments));
                    free = MaxRotatedSegments;
                }

                for (int n = free - 1; n >= 1; n--)
                    File.Move(SegmentPath(n), SegmentPath(n + 1));
                File.Move(LogPath, SegmentPath(1));

                _activeEntries = 0;
                _activeBytes = 0;
                _rotationFailureLogged = false;
            }
            catch (Exception ex)
            {
                if (!_rotationFailureLogged)
                {
                    _rotationFailureLogged = true;
                    SkillsLogger.LogWarning("Editor change journal rotation failed; it is retried on the next change: " + ex.Message);
                }
            }
        }

        /// <summary>Rotated segment <paramref name="n"/> (1 = newest) next to the active file: <c>editor_changes.1.jsonl</c>.</summary>
        internal static string SegmentPath(int n)
        {
            string active = LogPath;
            string directory = Path.GetDirectoryName(active) ?? string.Empty;
            return Path.Combine(directory, Path.GetFileNameWithoutExtension(active) + "." + n + Path.GetExtension(active));
        }

        private static string LogPath => !string.IsNullOrEmpty(OverrideLogPathForTests)
            ? OverrideLogPathForTests
            : Path.GetFullPath(Path.Combine(Application.dataPath, "..", RelativeLogPath));

        private static string CurrentSource() => _restDepth > 0 ? "rest" : "editor";

        private static string CurrentAgent() => _restDepth > 0 ? (_restAgent ?? AgentUnknown) : null;

        private static bool IsPlayingNow() => OverrideIsPlayingForTests ?? EditorApplication.isPlaying;

        /// <summary>The raw id from an ObjectChangeEvent key as a legacy instance id; 0 where Unity no longer has one (6000.4+).</summary>
        private static int LegacyInstanceIdFromKey(string entityId)
        {
#if UNITY_6000_4_OR_NEWER
            return 0;
#else
            return int.TryParse(entityId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int instanceId) ? instanceId : 0;
#endif
        }

        /// <param name="total">Distinct non-blank paths before the per-flush bound.</param>
        private static string[] CleanPaths(string[] paths, out int total)
        {
            var distinct = (paths ?? Array.Empty<string>())
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            total = distinct.Length;
            return total <= MaxChangesPerFlush ? distinct : distinct.Take(MaxChangesPerFlush).ToArray();
        }

        private static string Truncate(string value, int maxChars)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maxChars)
                return value;
            return value.Substring(0, maxChars);
        }

        private static bool TryParseTypes(string raw, out HashSet<string> types, out string error)
        {
            types = null;
            error = null;
            if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "all", StringComparison.OrdinalIgnoreCase))
                return true;

            var aliases = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                ["scene"] = new[] { "scene_changes", "scene_opened", "scene_saved" },
                ["file"] = new[] { "file_changes" },
                ["undo"] = new[] { "undo_redo" },
                ["lifecycle"] = new[] { "scene_opened", "scene_saved" },
                ["scene_changes"] = new[] { "scene_changes" },
                ["file_changes"] = new[] { "file_changes" },
                ["undo_redo"] = new[] { "undo_redo" },
                ["scene_opened"] = new[] { "scene_opened" },
                ["scene_saved"] = new[] { "scene_saved" }
            };

            types = new HashSet<string>(StringComparer.Ordinal);
            foreach (string token in raw.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
            {
                if (!aliases.TryGetValue(token, out var expanded))
                {
                    error = $"Unknown change type '{token}'. Valid values: all, scene, file, undo, lifecycle.";
                    types = null;
                    return false;
                }
                foreach (string value in expanded)
                    types.Add(value);
            }
            return true;
        }

        private static bool TryNormalizeSource(string raw, out string source, out string error)
        {
            source = string.IsNullOrWhiteSpace(raw) ? "all" : raw.Trim().ToLowerInvariant();
            error = null;
            if (source == "manual")
                source = "editor";
            if (source == "all" || source == "editor" || source == "rest")
                return true;
            error = $"Unknown source '{raw}'. Valid values: all, editor (or manual), rest.";
            return false;
        }

        internal static void ResetForTests(bool deleteFile)
        {
            if (_propertyFlushScheduled)
            {
                EditorApplication.update -= FlushPropertiesWhenDue;
                _propertyFlushScheduled = false;
            }
            PendingProperties.Clear();
            Buffer.Clear();
            _seq = 0;
            _loaded = true;
            _restDepth = 0;
            _restAgent = null;
            _activeEntries = 0;
            _activeBytes = 0;
            _rotationFailureLogged = false;
            if (deleteFile)
                DeleteJournalFilesForTests();
        }

        private static void DeleteJournalFilesForTests()
        {
            if (File.Exists(LogPath))
                File.Delete(LogPath);
            // One past the last rotated slot as well, so a test can assert that slot never appears.
            for (int n = 1; n <= MaxRotatedSegments + 1; n++)
            {
                string segment = SegmentPath(n);
                if (File.Exists(segment))
                    File.Delete(segment);
                else if (Directory.Exists(segment))
                    Directory.Delete(segment, true);
            }
        }

        internal static void ReloadForTests()
        {
            Buffer.Clear();
            _seq = 0;
            _loaded = false;
            EnsureLoaded();
        }

        internal static void PublishForTests(string type, string source, JObject payload = null)
        {
            Publish(type, source, payload ?? new JObject());
        }

        /// <summary>Closes one REST depth step at once, standing in for the next-frame tick <see cref="EndRestExecution"/> schedules.</summary>
        internal static void EndRestExecutionNowForTests() => EndRestWindowStep();

        /// <summary>Closes every open REST window at once, so a test can make changes that the journal records as editor changes.</summary>
        internal static void ResetRestWindowForTests()
        {
            _restDepth = 0;
            _restAgent = null;
        }
    }
}

// Producer:Betsy
