using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// The workflow history on disk: an append-only JSONL log in segments, with snapshot payloads and asset bytes as
    /// content-addressed blobs in <see cref="WorkflowFileStore"/>. A record states one task's whole current state in one
    /// stack ("t"), drops it, clears a stack or rebinds an agent, so replaying the log in order rebuilds the tasks. Records
    /// of the retired "u" (undone) stack are ignored. The log is the only source of truth; memory keeps task headers and
    /// snapshot stubs, and a payload is read back when its snapshot is restored. Blobs are written before the record naming
    /// them, so a crash leaves at most an orphan blob. Main thread only.
    /// </summary>
    internal static partial class WorkflowStore
    {
        internal const string TasksStack = "t";
        internal const string UndoneStack = "u";

        private const string ActiveLogName = "log.jsonl";
        private const string HeadName = "head.json";
        private const string LegacyHistoryName = "workflow_history.json";
        private const string LegacyFilesName = "workflow_files";
        private const string LegacyDirectoryName = "workflow_legacy";
        private const long SegmentMaxBytes = 4L * 1024 * 1024;
        private const int SegmentMaxLines = 5000;
        private const int TailWindowBytes = 64 * 1024;
        internal const int LegacyBackupKeepDays = 14;

        private static readonly JsonSerializerSettings RecordSettings = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            DefaultValueHandling = DefaultValueHandling.Ignore,
            StringEscapeHandling = StringEscapeHandling.Default
        };

        private static string _defaultRoot;
        private static string _rootOverride;
        private static bool _initialized;
        private static Head _head = new Head();
        private static bool _headReadable;
        private static long _activeBytes;
        private static int _activeLines = -1;
        private static long _nextSeqWithoutReplay;
        private static long _bytesSinceSizeCheck;

        internal static long SegmentMaxBytesForTests;
        internal static int SegmentMaxLinesForTests;
        internal static Func<string, bool> SegmentReadFailsForTests;
        internal static bool AppendFailsForTests;
        internal static int AppendsForTests;
        internal static int DirectoryEnumerationsForTests;
        internal static int FullReplaysForTests;

        /// <summary>Torn or unparsable lines the last full replay skipped.</summary>
        internal static int LastReplaySkippedLines { get; private set; }

        internal static string Root => _rootOverride ?? (_defaultRoot ??=
            Path.GetFullPath(Path.Combine(Application.dataPath, "../Library/UnitySkills/workflow")));

        internal static string BlobsRoot
        {
            get
            {
                EnsureInitialized();
                return Path.Combine(Root, "blobs");
            }
        }

        internal static string LegacyRoot => Path.Combine(ParentDirectory, LegacyDirectoryName);

        private static string ParentDirectory => Path.GetDirectoryName(Root) ?? string.Empty;
        private static string ActiveLogPath => Path.Combine(Root, ActiveLogName);
        private static string HeadPath => Path.Combine(Root, HeadName);
        private static string SegmentPath(int n) => Path.Combine(Root, "log." + n.ToString("D6", CultureInfo.InvariantCulture) + ".jsonl");
        private static string RefsPath(int n) => Path.Combine(Root, "log." + n.ToString("D6", CultureInfo.InvariantCulture) + ".refs");

        private static long SegmentByteCap => SegmentMaxBytesForTests > 0 ? SegmentMaxBytesForTests : SegmentMaxBytes;
        private static int SegmentLineCap => SegmentMaxLinesForTests > 0 ? SegmentMaxLinesForTests : SegmentMaxLines;

        /// <summary>The active segment has reached the size or line cap; sealing waits for the deferred maintenance pass.</summary>
        internal static bool NeedsSeal => _activeBytes >= SegmentByteCap || (_activeLines >= 0 && _activeLines >= SegmentLineCap);

        #region Records

        private sealed class Record
        {
            [JsonProperty("r")] public string Kind;
            [JsonProperty("st")] public string Stack;
            [JsonProperty("new")] public int IsNew;
            [JsonProperty("id")] public string Id;
            [JsonProperty("s")] public long Seq;
            [JsonProperty("k")] public string Tag;
            [JsonProperty("d")] public string Description;
            [JsonProperty("ts")] public long Timestamp;
            [JsonProperty("ss")] public string SessionId;
            [JsonProperty("a")] public string Agent;
            [JsonProperty("g")] public string Group;
            [JsonProperty("tg")] public string Target;
            [JsonProperty("is")] public string IdSession;
            [JsonProperty("c")] public List<Change> Changes;
            [JsonProperty("kd")] public string CheckpointKind;
            [JsonProperty("l")] public string Label;
            [JsonProperty("cu")] public long Cursor;
            [JsonProperty("cs")] public long CursorStart;
            [JsonProperty("ce")] public long CursorEnd;
            [JsonProperty("to")] public string To;
            [JsonProperty("gd")] public string Guard;
            [JsonProperty("sp")] public List<long> Steps;
            [JsonProperty("al")] public List<string[]> Aliases;
            [JsonProperty("sc")] public string Scope;
            [JsonProperty("ns")] public int SnapshotsSkipped;
        }

        /// <summary>
        /// A snapshot's header: what listing, classification, restore planning, rollback and GC read without its payload. Restoring the
        /// header after a payload is read back keeps it authoritative over the payload's copy of the same fields.
        /// </summary>
        internal sealed class Change
        {
            [JsonProperty("t")] public int Type;
            [JsonProperty("g")] public string GlobalObjectId;
            [JsonProperty("e")] public string EntityId;
            [JsonProperty("i")] public int InstanceId;
            [JsonProperty("n")] public string Name;
            [JsonProperty("tn")] public string TypeName;
            [JsonProperty("a")] public string AssetPath;
            [JsonProperty("pa")] public string PreviousAssetPath;
            [JsonProperty("ah")] public string AssetFingerprint;
            [JsonProperty("sh")] public string AfterStateHash;
            [JsonProperty("ct")] public string ComponentTypeName;
            [JsonProperty("sk")] public string SettingKey;
            [JsonProperty("pg")] public string ParentGlobalObjectId;
            [JsonProperty("pe")] public string ParentEntityId;
            [JsonProperty("pi")] public int ParentInstanceId;
            [JsonProperty("is")] public string IdSession;
            [JsonProperty("p")] public string Payload;
            [JsonProperty("fh")] public string FileHash;
            [JsonProperty("mh")] public string MetaFileHash;
            [JsonProperty("f")] public List<string> Files;
        }

        private sealed class Head
        {
            [JsonProperty("nextSeq")] public long NextSeq = 1;
            [JsonProperty("lastSegment")] public int LastSegment;
            [JsonProperty("legacyMovedAtMs")] public long LegacyMovedAtMs;
        }

        /// <summary>
        /// The record of <paramref name="task"/>'s current state in <paramref name="stack"/>, storing the payload of every
        /// snapshot that has none yet; null when a payload could not be stored. <paramref name="isNew"/> marks a newly
        /// recorded task.
        /// </summary>
        internal static string BuildTaskLine(string stack, WorkflowTask task, bool isNew)
        {
            var changes = new List<Change>(task.snapshots?.Count ?? 0);
            if (task.snapshots != null)
            {
                foreach (var snapshot in task.snapshots)
                {
                    if (snapshot == null)
                        continue;
                    if (!EnsurePayloadStored(snapshot))
                        return null;
                    changes.Add(CaptureHeader(snapshot));
                }
            }

            return Serialize(new Record
            {
                Kind = "task", Stack = stack, IsNew = isNew ? 1 : 0, Id = task.id, Seq = task.seq, Tag = task.tag,
                Description = task.description, Timestamp = task.timestamp, SessionId = task.sessionId, Agent = task.agent,
                Group = task.group, Target = task.target, IdSession = task.idSession, Changes = changes,
                CursorStart = task.cursorStart, CursorEnd = task.cursorEnd, SnapshotsSkipped = task.snapshotsSkipped
            });
        }

        internal static string BuildCheckpointLine(WorkflowCheckpoint checkpoint) => Serialize(new Record
        {
            Kind = "cp", Id = checkpoint.id, Seq = checkpoint.seq, Timestamp = checkpoint.timestampMs, Agent = checkpoint.agent,
            CheckpointKind = checkpoint.kind, Label = checkpoint.label, Cursor = checkpoint.cursor
        });

        internal static string BuildLabelLine(string id, string label) => Serialize(new Record { Kind = "label", Id = id, Label = label });

        internal static string BuildRestoreLine(WorkflowRestoreRecord restore) => Serialize(new Record
        {
            Kind = "restore", Seq = restore.seq, To = restore.to, Guard = restore.guard, Agent = restore.agent,
            Steps = restore.steps, Aliases = restore.aliases, Scope = restore.scope
        });

        internal static string BuildDropLine(string stack, string id) => Serialize(new Record { Kind = "drop", Stack = stack, Id = id });

        internal static string BuildClearLine(string stack) => Serialize(new Record { Kind = "clear", Stack = stack });

        internal static string BuildAgentLine(string stack, string id, string agent) =>
            Serialize(new Record { Kind = "agent", Stack = stack, Id = id, Agent = agent });

        private static string Serialize(Record record) => JsonConvert.SerializeObject(record, Formatting.None, RecordSettings);

        /// <summary>
        /// Reads one log line by hand: Newtonsoft's reflection-based deserializer is several times slower on Unity's Mono
        /// runtime, and parsing dominated replay. Unknown properties are skipped, so newer records still load; a line that
        /// is not one JSON object, is truncated or has trailing content is rejected, as is one without a kind.
        /// </summary>
        private static Record Parse(string line)
        {
            try
            {
                using (var reader = new JsonTextReader(new StringReader(line)) { DateParseHandling = DateParseHandling.None })
                {
                    if (!reader.Read() || reader.TokenType != JsonToken.StartObject)
                        return null;
                    var record = ReadRecord(reader);
                    if (reader.Read() && reader.TokenType != JsonToken.Comment)
                        return null;
                    return string.IsNullOrEmpty(record.Kind) ? null : record;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Reads a record object; the reader sits on its StartObject and leaves on its EndObject.</summary>
        private static Record ReadRecord(JsonTextReader reader)
        {
            var record = new Record();
            while (true)
            {
                ReadRequired(reader);
                if (reader.TokenType == JsonToken.EndObject)
                    return record;
                switch (ReadPropertyName(reader))
                {
                    case "r": record.Kind = reader.ReadAsString(); break;
                    case "st": record.Stack = reader.ReadAsString(); break;
                    case "new": record.IsNew = reader.ReadAsInt32() ?? 0; break;
                    case "id": record.Id = reader.ReadAsString(); break;
                    case "s": record.Seq = ReadLong(reader); break;
                    case "k": record.Tag = reader.ReadAsString(); break;
                    case "d": record.Description = reader.ReadAsString(); break;
                    case "ts": record.Timestamp = ReadLong(reader); break;
                    case "ss": record.SessionId = reader.ReadAsString(); break;
                    case "a": record.Agent = reader.ReadAsString(); break;
                    case "g": record.Group = reader.ReadAsString(); break;
                    case "tg": record.Target = reader.ReadAsString(); break;
                    case "is": record.IdSession = reader.ReadAsString(); break;
                    case "c": record.Changes = ReadChanges(reader); break;
                    case "cs": record.CursorStart = ReadLong(reader); break;
                    case "ce": record.CursorEnd = ReadLong(reader); break;
                    case "kd": record.CheckpointKind = reader.ReadAsString(); break;
                    case "l": record.Label = reader.ReadAsString(); break;
                    case "cu": record.Cursor = ReadLong(reader); break;
                    case "to": record.To = reader.ReadAsString(); break;
                    case "gd": record.Guard = reader.ReadAsString(); break;
                    case "sp": record.Steps = ReadSeqs(reader); break;
                    case "al": record.Aliases = ReadAliases(reader); break;
                    case "sc": record.Scope = reader.ReadAsString(); break;
                    case "ns": record.SnapshotsSkipped = reader.ReadAsInt32() ?? 0; break;
                    default: reader.Skip(); break;
                }
            }
        }

        /// <summary>Reads the "c" array (or null) of a record; the reader sits on the property name.</summary>
        private static List<Change> ReadChanges(JsonTextReader reader)
        {
            ReadRequired(reader);
            if (reader.TokenType == JsonToken.Null)
                return null;
            if (reader.TokenType != JsonToken.StartArray)
                throw new JsonReaderException("A workflow record's changes must be an array.");

            var changes = new List<Change>();
            while (true)
            {
                ReadRequired(reader);
                if (reader.TokenType == JsonToken.EndArray)
                    return changes;
                changes.Add(reader.TokenType == JsonToken.Null ? null : ReadChange(reader));
            }
        }

        /// <summary>Reads one change object; the reader sits on its StartObject and leaves on its EndObject.</summary>
        private static Change ReadChange(JsonTextReader reader)
        {
            if (reader.TokenType != JsonToken.StartObject)
                throw new JsonReaderException("A workflow change must be an object.");

            var change = new Change();
            while (true)
            {
                ReadRequired(reader);
                if (reader.TokenType == JsonToken.EndObject)
                    return change;
                switch (ReadPropertyName(reader))
                {
                    case "t": change.Type = reader.ReadAsInt32() ?? 0; break;
                    case "g": change.GlobalObjectId = reader.ReadAsString(); break;
                    case "e": change.EntityId = reader.ReadAsString(); break;
                    case "i": change.InstanceId = reader.ReadAsInt32() ?? 0; break;
                    case "n": change.Name = reader.ReadAsString(); break;
                    case "tn": change.TypeName = reader.ReadAsString(); break;
                    case "a": change.AssetPath = reader.ReadAsString(); break;
                    case "pa": change.PreviousAssetPath = reader.ReadAsString(); break;
                    case "ah": change.AssetFingerprint = reader.ReadAsString(); break;
                    case "sh": change.AfterStateHash = reader.ReadAsString(); break;
                    case "ct": change.ComponentTypeName = reader.ReadAsString(); break;
                    case "sk": change.SettingKey = reader.ReadAsString(); break;
                    case "pg": change.ParentGlobalObjectId = reader.ReadAsString(); break;
                    case "pe": change.ParentEntityId = reader.ReadAsString(); break;
                    case "pi": change.ParentInstanceId = reader.ReadAsInt32() ?? 0; break;
                    case "is": change.IdSession = reader.ReadAsString(); break;
                    case "p": change.Payload = reader.ReadAsString(); break;
                    case "fh": change.FileHash = reader.ReadAsString(); break;
                    case "mh": change.MetaFileHash = reader.ReadAsString(); break;
                    case "f": change.Files = ReadHashes(reader); break;
                    default: reader.Skip(); break;
                }
            }
        }

        /// <summary>Reads the "f" array (or null) of a change; the reader sits on the property name.</summary>
        private static List<string> ReadHashes(JsonTextReader reader)
        {
            ReadRequired(reader);
            if (reader.TokenType == JsonToken.Null)
                return null;
            if (reader.TokenType != JsonToken.StartArray)
                throw new JsonReaderException("A workflow change's files must be an array.");

            var hashes = new List<string>();
            while (true)
            {
                ReadRequired(reader);
                if (reader.TokenType == JsonToken.EndArray)
                    return hashes;
                if (reader.TokenType == JsonToken.Null)
                    hashes.Add(null);
                else if (reader.TokenType == JsonToken.String)
                    hashes.Add((string)reader.Value);
                else if (reader.TokenType is JsonToken.StartObject or JsonToken.StartArray)
                    throw new JsonReaderException("A workflow file hash must be a string.");
                else
                    hashes.Add(Convert.ToString(reader.Value, CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Reads the "sp" array (or null) of a restore record, its steps' seqs; the reader sits on the property name.</summary>
        private static List<long> ReadSeqs(JsonTextReader reader)
        {
            ReadRequired(reader);
            if (reader.TokenType == JsonToken.Null)
                return null;
            if (reader.TokenType != JsonToken.StartArray)
                throw new JsonReaderException("A workflow restore's steps must be an array.");

            var seqs = new List<long>();
            while (true)
            {
                ReadRequired(reader);
                if (reader.TokenType == JsonToken.EndArray)
                    return seqs;
                if (reader.TokenType != JsonToken.Integer)
                    throw new JsonReaderException("A workflow step seq must be an integer.");
                seqs.Add(Convert.ToInt64(reader.Value, CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Reads the "al" array (or null) of a restore record, its [old, new] alias pairs; the reader sits on the property name.</summary>
        private static List<string[]> ReadAliases(JsonTextReader reader)
        {
            ReadRequired(reader);
            if (reader.TokenType == JsonToken.Null)
                return null;
            if (reader.TokenType != JsonToken.StartArray)
                throw new JsonReaderException("A workflow restore's aliases must be an array.");

            var pairs = new List<string[]>();
            while (true)
            {
                ReadRequired(reader);
                if (reader.TokenType == JsonToken.EndArray)
                    return pairs;
                pairs.Add(reader.TokenType == JsonToken.Null ? null : ReadStrings(reader));
            }
        }

        /// <summary>Reads one array of strings; the reader sits on its StartArray and leaves on its EndArray.</summary>
        private static string[] ReadStrings(JsonTextReader reader)
        {
            if (reader.TokenType != JsonToken.StartArray)
                throw new JsonReaderException("A workflow alias pair must be an array.");

            var values = new List<string>();
            while (true)
            {
                ReadRequired(reader);
                if (reader.TokenType == JsonToken.EndArray)
                    return values.ToArray();
                if (reader.TokenType == JsonToken.Null)
                    values.Add(null);
                else if (reader.TokenType == JsonToken.String)
                    values.Add((string)reader.Value);
                else
                    throw new JsonReaderException("A workflow alias must be a string.");
            }
        }

        /// <summary>Reads an integral value as a long; decimal holds every integer a record writes exactly.</summary>
        private static long ReadLong(JsonTextReader reader) => (long)(reader.ReadAsDecimal() ?? 0);

        private static string ReadPropertyName(JsonTextReader reader)
        {
            if (reader.TokenType != JsonToken.PropertyName)
                throw new JsonReaderException("A workflow record property name was expected.");
            return (string)reader.Value;
        }

        /// <summary>Reads the next token, which a truncated line does not have.</summary>
        private static void ReadRequired(JsonTextReader reader)
        {
            if (!reader.Read())
                throw new JsonReaderException("A workflow record ended before its closing brace.");
        }

        private static bool EnsurePayloadStored(ObjectSnapshot snapshot)
        {
            if (!string.IsNullOrEmpty(snapshot.payloadHash))
                return true;
            // Dropped unsaved (see DropUnsavedPayload): there is no payload left to store, and storing the cleared one would lose it.
            if (snapshot.payloadError != null)
                return false;
            string hash = WorkflowFileStore.StoreBytes(SkillsCommon.Utf8NoBom.GetBytes(JsonUtility.ToJson(snapshot)));
            if (string.IsNullOrEmpty(hash))
                return false;
            snapshot.payloadHash = hash;
            return true;
        }

        internal static Change CaptureHeader(ObjectSnapshot snapshot) => new Change
        {
            Type = (int)snapshot.type,
            GlobalObjectId = snapshot.globalObjectId,
            EntityId = snapshot.entityId,
            InstanceId = snapshot.objectInstanceId,
            Name = snapshot.objectName,
            TypeName = snapshot.typeName,
            AssetPath = snapshot.assetPath,
            PreviousAssetPath = snapshot.previousAssetPath,
            AssetFingerprint = snapshot.assetFingerprint,
            AfterStateHash = snapshot.afterStateHash,
            ComponentTypeName = snapshot.componentTypeName,
            SettingKey = snapshot.settingKey,
            ParentGlobalObjectId = snapshot.parentGameObjectId,
            ParentEntityId = snapshot.parentGameObjectEntityId,
            ParentInstanceId = snapshot.parentGameObjectInstanceId,
            IdSession = snapshot.idSession,
            Payload = snapshot.payloadHash,
            FileHash = snapshot.fileHash,
            MetaFileHash = snapshot.metaFileHash,
            Files = DirectoryHashes(snapshot)
        };

        internal static void ApplyHeader(Change change, ObjectSnapshot snapshot)
        {
            snapshot.type = (SnapshotType)change.Type;
            snapshot.globalObjectId = change.GlobalObjectId;
            snapshot.entityId = change.EntityId;
            snapshot.objectInstanceId = change.InstanceId;
            snapshot.objectName = change.Name;
            snapshot.typeName = change.TypeName;
            snapshot.assetPath = change.AssetPath;
            snapshot.previousAssetPath = change.PreviousAssetPath;
            snapshot.assetFingerprint = change.AssetFingerprint;
            snapshot.afterStateHash = change.AfterStateHash;
            snapshot.componentTypeName = change.ComponentTypeName;
            snapshot.settingKey = change.SettingKey;
            snapshot.parentGameObjectId = change.ParentGlobalObjectId;
            snapshot.parentGameObjectEntityId = change.ParentEntityId;
            snapshot.parentGameObjectInstanceId = change.ParentInstanceId;
            snapshot.idSession = change.IdSession;
            snapshot.payloadHash = change.Payload;
            snapshot.fileHash = change.FileHash;
            snapshot.metaFileHash = change.MetaFileHash;
            snapshot.fileRefs = change.Files;
        }

        /// <summary>The blob hashes of a deleted folder's entries; a stub keeps them from its header.</summary>
        private static List<string> DirectoryHashes(ObjectSnapshot snapshot)
        {
            if (snapshot.payloadReleased)
                return snapshot.fileRefs;
            if (snapshot.directoryEntries == null || snapshot.directoryEntries.Count == 0)
                return null;

            var hashes = new List<string>();
            foreach (var entry in snapshot.directoryEntries)
            {
                if (entry == null) continue;
                if (!string.IsNullOrEmpty(entry.fileHash)) hashes.Add(entry.fileHash);
                if (!string.IsNullOrEmpty(entry.metaFileHash)) hashes.Add(entry.metaFileHash);
            }
            return hashes.Count > 0 ? hashes : null;
        }

        private static ObjectSnapshot ToStub(Change change)
        {
            var snapshot = new ObjectSnapshot();
            ApplyHeader(change, snapshot);
            if (!string.IsNullOrEmpty(change.Payload))
                ClearPayloadFields(snapshot);
            return snapshot;
        }

        /// <summary>Drops a stored snapshot's payload from memory; <see cref="TryReadPayload"/> brings it back.</summary>
        internal static void ReleasePayload(ObjectSnapshot snapshot)
        {
            if (snapshot == null || snapshot.payloadReleased || string.IsNullOrEmpty(snapshot.payloadHash))
                return;
            snapshot.fileRefs = DirectoryHashes(snapshot);
            ClearPayloadFields(snapshot);
        }

        /// <summary>
        /// Drops the payload of a snapshot whose task was never appended, so it stays in memory only as its header. Restoring it then
        /// reports <see cref="UnsavedPayloadError"/>. A snapshot already released to the log keeps its payload, which the log names.
        /// </summary>
        internal static void DropUnsavedPayload(ObjectSnapshot snapshot)
        {
            if (snapshot == null || snapshot.payloadReleased)
                return;
            ClearPayloadFields(snapshot);
            snapshot.payloadError = UnsavedPayloadError;
        }

        private const string UnsavedPayloadError =
            "This change was never saved (workflow history write failed), so it cannot be restored.";

        private static void ClearPayloadFields(ObjectSnapshot snapshot)
        {
            snapshot.originalJson = null;
            snapshot.objectReferencesCaptured = false;
            snapshot.objectReferences = null;
            snapshot.isDirectory = false;
            snapshot.deleteRecursively = false;
            snapshot.directoryEntries = null;
            snapshot.settingOldValueJson = null;
            snapshot.afterJson = null;
            snapshot.afterObjectReferencesCaptured = false;
            snapshot.afterObjectReferences = null;
            snapshot.settingAfterValueJson = null;
            snapshot.primitiveType = null;
            snapshot.posX = snapshot.posY = snapshot.posZ = 0;
            snapshot.rotX = snapshot.rotY = snapshot.rotZ = snapshot.rotW = 0;
            snapshot.scaleX = snapshot.scaleY = snapshot.scaleZ = 1;
            snapshot.components = null;
            snapshot.gameObjectHierarchy = null;
            snapshot.payloadReleased = true;
        }

        /// <summary>The payload JSON a stub's hash names, verified against the hash; a damaged blob is quarantined.</summary>
        internal static bool TryReadPayload(string hash, out string json, out string error)
        {
            json = null;
            if (!WorkflowFileStore.TryReadBlob(hash, out byte[] bytes, out error))
                return false;
            json = SkillsCommon.Utf8NoBom.GetString(bytes);
            return true;
        }

        private static void AddRecordRefs(Record record, HashSet<string> refs)
        {
            if (record.Changes == null)
                return;
            foreach (var change in record.Changes)
            {
                if (change == null) continue;
                if (!string.IsNullOrEmpty(change.Payload)) refs.Add(change.Payload);
                if (!string.IsNullOrEmpty(change.FileHash)) refs.Add(change.FileHash);
                if (!string.IsNullOrEmpty(change.MetaFileHash)) refs.Add(change.MetaFileHash);
                if (change.Files == null) continue;
                foreach (string hash in change.Files)
                    if (!string.IsNullOrEmpty(hash)) refs.Add(hash);
            }
        }

        #endregion
    }
}

// Producer:Betsy
