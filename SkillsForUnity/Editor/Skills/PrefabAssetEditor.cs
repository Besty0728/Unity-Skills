using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnitySkills.Internal
{
    /// <summary>
    /// Isolated prefab asset reader and atomic transactional editor for <c>prefab</c> / <c>prefab_edit</c>.
    /// Preserves prefab variants and nested prefab connections, performs all-or-nothing saves, and records Undo + Workflow snapshots.
    /// </summary>
    internal static partial class PrefabAssetEditor
    {
        private sealed class EditFailure : Exception
        {
            internal readonly SkillErrorCode Code;
            internal readonly object Details;
            internal EditFailure(string message, SkillErrorCode code = SkillErrorCode.SemanticInvalid, object details = null)
                : base(message) { Code = code; Details = details; }
        }

        private sealed class Receipt
        {
            internal string Op;
            internal GameObject Target;
            internal Component Component;
            internal string Property;
            internal string Requested;
            internal string Warning;
            internal string OriginalPath;
            internal string FinalPath;
            internal bool Deleted;
            internal bool RemovedComponent;
            internal Type MatchType;
            internal Func<GameObject, object> ReadBack;
        }

        internal sealed class AssetEditGroup
        {
            public string prefabPath;
            public JArray ops;
        }

        internal static Func<GameObject, string, bool> SaveOverrideForTests;

        internal static readonly Dictionary<string, string[]> OperationFields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        internal static readonly Dictionary<string, string[]> OperationRequiredFields = new Dictionary<string, string[]>(StringComparer.Ordinal);

        static PrefabAssetEditor()
        {
            InitializeFields();
        }

        private static JObject Json(object value) => value as JObject ?? JObject.FromObject(value, JsonSerializer.Create(SkillsCommon.JsonSettings));

        private static object Error(Exception exception, bool rolledBack = false)
        {
            var failure = exception as EditFailure;
            return JObject.Parse(SkillErrorResponse.Build(failure?.Code ?? SkillErrorCode.SkillError,
                exception.Message, details: failure?.Details,
                suggestedFixes: new[] { new SuggestedFix { action = "fix_param", reason = "Inspect the prefab hierarchy and correct the failed operation before retrying." } },
                retryStrategy: SkillErrorResponse.RetryFixAndRetry,
                extra: new Dictionary<string, object> { ["rolledBack"] = rolledBack }));
        }

        internal static GameObject RequireAsset(string path, bool writing = false)
        {
            var required = Validate.Required(path, "prefabPath");
            if (required != null) throw new EditFailure("prefabPath is required", SkillErrorCode.MissingParam);
            if (Validate.SafePath(path, "prefabPath") != null || !path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                throw new EditFailure("prefabPath must be a safe .prefab asset path");
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null || PrefabUtility.GetPrefabAssetType(asset) == PrefabAssetType.Model)
                throw new EditFailure($"Prefab asset not found or not editable: {path}", SkillErrorCode.TargetNotFound);
            if (writing && (!WorkflowFileStore.TryGetSafeAssetFullPath(path, out var fullPath) ||
                (File.GetAttributes(fullPath) & FileAttributes.ReadOnly) != 0 || !AssetDatabase.IsOpenForEdit(path)))
                throw new EditFailure($"Prefab asset is not writable: {path}");
            return asset;
        }

        internal static object Read(string prefabPath, Func<GameObject, object> reader)
        {
            try
            {
                var response = Json(reader(RequireAsset(prefabPath)));
                response["success"] = true;
                response["prefabPath"] = prefabPath;
                return response;
            }
            catch (Exception ex) { return Error(ex); }
        }

        internal static GameObject Resolve(GameObject root, string path, bool allowBareName = false)
        {
            if (string.IsNullOrEmpty(path)) return root;
            if (path.StartsWith("/", StringComparison.Ordinal) || path.EndsWith("/", StringComparison.Ordinal))
                throw new EditFailure("gameObjectPath must be a root-relative path without leading or trailing slashes");
            var segments = path.Split('/');
            var current = root.transform;
            foreach (var segment in segments)
            {
                if (segment.Length == 0 || segment == "." || segment == "..") throw new EditFailure("Invalid hierarchy path");
                var matches = new List<Transform>();
                for (var i = 0; i < current.childCount; i++)
                    if (current.GetChild(i).name == segment) matches.Add(current.GetChild(i));
                if (matches.Count == 0 && allowBareName && segments.Length == 1)
                {
                    var byName = root.GetComponentsInChildren<Transform>(true).Where(t => t.name == path).ToArray();
                    if (byName.Length == 1)
                        return Resolve(root, PathOf(root, byName[0].gameObject));
                    if (byName.Length > 1) throw AmbiguousPath(root, path, byName);
                }
                if (matches.Count == 0) throw new EditFailure($"Prefab node not found: {path}", SkillErrorCode.TargetNotFound);
                if (matches.Count > 1) throw AmbiguousPath(root, path, matches);
                current = matches[0];
            }
            return current.gameObject;
        }

        private static EditFailure AmbiguousPath(GameObject root, string path, IEnumerable<Transform> matches)
        {
            var candidates = matches.Select(t => new { gameObjectPath = PathOf(root, t.gameObject), siblingIndex = t.GetSiblingIndex() }).ToArray();
            var paths = candidates.Select(c => c.gameObjectPath.Length == 0 ? "<root>" : c.gameObjectPath);
            return new EditFailure($"Ambiguous prefab node path '{path}'. Candidates: {string.Join(", ", paths)}", details: new { candidates });
        }

        internal static string PathOf(GameObject root, GameObject target)
        {
            if (target == root) return "";
            var parts = new List<string>();
            for (var node = target.transform; node != root.transform; node = node.parent)
            {
                if (node == null) throw new EditFailure("Object is outside the requested prefab");
                parts.Add(node.name);
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static Type ConcreteComponentType(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new EditFailure("componentType is required", SkillErrorCode.MissingParam);
            var type = ComponentSkills.FindComponentType(name);
            if (type == null || !typeof(Component).IsAssignableFrom(type) || type.IsAbstract || type.ContainsGenericParameters)
                throw new EditFailure($"Component type not found or not concrete: {name}", SkillErrorCode.TargetNotFound);
            return type;
        }

        private static Type LookupComponentType(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new EditFailure("componentType is required", SkillErrorCode.MissingParam);
            var type = ComponentSkills.FindComponentType(name);
            if (type == null || !typeof(Component).IsAssignableFrom(type) || type.ContainsGenericParameters)
                throw new EditFailure($"Component type not found: {name}", SkillErrorCode.TargetNotFound);
            return type;
        }

        private static Component FindComponent(GameObject target, string typeName, int index)
        {
            var matches = ComponentsOfType(target, LookupComponentType(typeName));
            if (index < 0 || index >= matches.Length)
                throw new EditFailure($"Component index {index} not found for {typeName} on {target.name}", SkillErrorCode.TargetNotFound);
            return matches[index];
        }

        private static Component[] ComponentsOfType(GameObject target, Type type)
        {
            var all = target.GetComponents(type);
            var exact = all.Where(c => c != null && c.GetType() == type).ToArray();
            return exact.Length > 0 ? exact : all;
        }

        internal static int IndexOfComponent(GameObject target, Component component) =>
            Array.IndexOf(ComponentsOfType(target, component.GetType()), component);

        internal static object DescribeNode(GameObject root, GameObject target)
        {
            var t = target.transform;
            var result = new JObject
            {
                ["gameObject"] = target.name,
                ["gameObjectPath"] = PathOf(root, target),
                ["parentPath"] = target == root ? JValue.CreateNull() : new JValue(PathOf(root, t.parent.gameObject)),
                ["activeSelf"] = target.activeSelf,
                ["layer"] = target.layer,
                ["tag"] = target.tag,
                ["siblingIndex"] = t.GetSiblingIndex(),
                ["childCount"] = t.childCount,
                ["localPosition"] = Vector(t.localPosition),
                ["localEulerAngles"] = Vector(t.localEulerAngles),
                ["localScale"] = Vector(t.localScale),
                ["prefabAssetType"] = PrefabUtility.GetPrefabAssetType(root).ToString()
            };
            if (t is RectTransform rect)
            {
                result["anchoredPosition"] = Vector(rect.anchoredPosition);
                result["anchorMin"] = Vector(rect.anchorMin);
                result["anchorMax"] = Vector(rect.anchorMax);
                result["pivot"] = Vector(rect.pivot);
                result["sizeDelta"] = Vector(rect.sizeDelta);
            }
            return result;
        }

        private static JObject Vector(Vector3 v) => new JObject { ["x"] = v.x, ["y"] = v.y, ["z"] = v.z };
        private static JObject Vector(Vector2 v) => new JObject { ["x"] = v.x, ["y"] = v.y };

        internal static object DescribeHierarchy(GameObject root, int limit)
        {
            if (limit < 1) throw new EditFailure("limit must be positive");
            var transforms = root.GetComponentsInChildren<Transform>(true);
            return new
            {
                total = transforms.Length,
                truncated = transforms.Length > limit,
                nodes = transforms.Take(limit).Select(t => DescribeNode(root, t.gameObject)).ToArray()
            };
        }

        internal static object DescribeComponents(GameObject root, GameObject target, bool includeProperties, bool includeHidden = false)
        {
            var indexes = new Dictionary<Type, int>();
            var list = new List<object>();
            foreach (var component in target.GetComponents<Component>())
            {
                if (component == null) { list.Add(new { missingScript = true }); continue; }
                var type = component.GetType();
                indexes.TryGetValue(type, out var index);
                indexes[type] = index + 1;
                var item = new JObject { ["componentType"] = type.FullName, ["componentIndex"] = index };
                var enabled = new SerializedObject(component).FindProperty("m_Enabled");
                if (enabled != null && enabled.propertyType == SerializedPropertyType.Boolean) item["enabled"] = enabled.boolValue;
                if (includeProperties) item["properties"] = JArray.FromObject(SerializedPropertySkillUtility.ListProperties(component, true, 200, includeHidden));
                list.Add(item);
            }
            return new { gameObjectPath = PathOf(root, target), components = list };
        }

        internal static object DescribeProperties(GameObject root, GameObject target, string typeName, int index, bool children, int limit, bool includeHidden = false)
        {
            var component = FindComponent(target, typeName, index);
            return new
            {
                gameObjectPath = PathOf(root, target),
                componentType = component.GetType().FullName,
                componentIndex = index,
                properties = SerializedPropertySkillUtility.ListProperties(component, children, limit, includeHidden)
            };
        }

        private static object JsonError(object error) => error is string text ? JObject.Parse(text) : error;

        /// <summary>Executes 1-50 ordered operations atomically on a single prefab asset.</summary>
        internal static object EditOps(string prefabPath, string opsJson, bool allowDeletion = true)
        {
            if (Validate.RequiredJsonArray(opsJson, "ops") is object error) return JsonError(error);
            try
            {
                return Run(prefabPath, JArray.Parse(opsJson), allowDeletion);
            }
            catch (JsonException ex)
            {
                return Error(new EditFailure(ex.Message, SkillErrorCode.InvalidJson));
            }
        }

        /// <summary>
        /// Executes atomic edits across multiple prefab assets. Each asset group is atomic (all-or-nothing);
        /// successful assets remain saved when another asset group fails.
        /// </summary>
        internal static object EditAssetsBatch(string itemsJson, bool allowDeletion = true)
        {
            if (Validate.RequiredJsonArray(itemsJson, "items") is object error) return JsonError(error);
            try
            {
                JArray array;
                try { array = JArray.Parse(itemsJson); }
                catch (JsonException ex) { throw new EditFailure(ex.Message, SkillErrorCode.InvalidJson); }

                if (array.Count == 0 || array.Count > 50)
                    throw new EditFailure("items must contain 1 to 50 asset edit groups");

                var groups = new List<AssetEditGroup>();
                int totalOps = 0;
                foreach (var token in array)
                {
                    if (!(token is JObject item))
                        throw new EditFailure("Each batch item must be an object {prefabPath, ops}", SkillErrorCode.InvalidJson);

                    var path = Required(item, "prefabPath");
                    JArray itemOps;
                    if (item["ops"] is JArray arr)
                        itemOps = arr;
                    else if (item["ops"] != null && item["ops"].Type == JTokenType.String)
                    {
                        try { itemOps = JArray.Parse(item["ops"].Value<string>()); }
                        catch (JsonException ex) { throw new EditFailure($"Invalid ops JSON for '{path}': {ex.Message}", SkillErrorCode.InvalidJson); }
                    }
                    else
                    {
                        throw new EditFailure($"ops array is required for '{path}'", SkillErrorCode.MissingParam);
                    }

                    if (itemOps.Count == 0)
                        throw new EditFailure($"ops must be non-empty for '{path}'");

                    // Reject deletion anywhere in the request before any asset group can be saved.
                    if (!allowDeletion)
                    {
                        foreach (var op in itemOps.OfType<JObject>())
                        {
                            if (op["op"]?.Type == JTokenType.String)
                                RequireAllowedOperation(op.Value<string>("op"), allowDeletion);
                        }
                    }

                    totalOps += itemOps.Count;
                    if (totalOps > 50)
                        throw new EditFailure("A prefab_edit batch accepts at most 50 total operations across all assets");

                    var group = groups.FirstOrDefault(g => string.Equals(g.prefabPath, path, StringComparison.Ordinal));
                    if (group == null)
                    {
                        group = new AssetEditGroup { prefabPath = path, ops = new JArray() };
                        groups.Add(group);
                    }
                    foreach (var opToken in itemOps)
                        group.ops.Add(opToken.DeepClone());
                }

                var result = Json(BatchExecutor.Execute<AssetEditGroup>(
                    JsonConvert.SerializeObject(groups, SkillsCommon.JsonSettings),
                    g => Run(g.prefabPath, g.ops, allowDeletion),
                    g => g.prefabPath));

                // Partial asset success is intentional: do not expose a top-level error that would make the router unwind successful assets.
                result.Remove("error");
                result.Remove("errorCode");
                result["completed"] = true;
                result["totalItems"] = totalOps;
                result["assetCount"] = groups.Count;
                result["countsUnit"] = "assets";
                return result;
            }
            catch (Exception ex)
            {
                return Error(ex);
            }
        }

        private static object Run(string prefabPath, JArray rawOps, bool allowDeletion)
        {
            GameObject contents = null;
            byte[] before = null;
            byte[] metaBefore = null;
            var saved = false;
            var workflowCount = WorkflowManager.CurrentTask?.snapshots?.Count ?? 0;
            try
            {
                var normalizedOps = NormalizeAndValidateOps(rawOps, allowDeletion);
                var asset = RequireAsset(prefabPath, true);
                before = File.ReadAllBytes(prefabPath);
                metaBefore = File.Exists(prefabPath + ".meta") ? File.ReadAllBytes(prefabPath + ".meta") : null;
                contents = PrefabUtility.LoadPrefabContents(prefabPath);

                var receipts = new List<Receipt>();
                foreach (var (op, args) in normalizedOps)
                    receipts.Add(Apply(contents, op, args));

                // Freeze final paths only after every op, so a rename/reparent later in the transaction is reflected.
                foreach (var receipt in receipts)
                    PrepareReadBack(contents, receipt);

                WorkflowManager.SnapshotObject(asset);
                saved = true;
                bool success;
                if (SaveOverrideForTests != null) success = SaveOverrideForTests(contents, prefabPath);
                else PrefabUtility.SaveAsPrefabAsset(contents, prefabPath, out success);
                if (!success) throw new EditFailure($"Unity refused to save prefab: {prefabPath}", SkillErrorCode.SkillError);

                PrefabUtility.UnloadPrefabContents(contents);
                contents = null;
                AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);

                var persisted = RequireAsset(prefabPath);
                var results = receipts.Select(r =>
                {
                    var result = Json(new { success = true, prefabPath, op = r.Op, gameObjectPath = r.FinalPath });
                    result.Merge(r.ReadBack(persisted));
                    return result;
                }).ToArray();

                PrefabAssetUndo.Record(prefabPath, before, metaBefore, File.ReadAllBytes(prefabPath),
                    File.Exists(prefabPath + ".meta") ? File.ReadAllBytes(prefabPath + ".meta") : null);

                return new { success = true, prefabPath, count = results.Length, results };
            }
            catch (Exception ex)
            {
                if (saved && before != null)
                {
                    File.WriteAllBytes(prefabPath, before);
                    if (metaBefore != null) File.WriteAllBytes(prefabPath + ".meta", metaBefore);
                    AssetDatabase.ImportAsset(prefabPath, ImportAssetOptions.ForceUpdate);
                }
                if (WorkflowManager.IsRecording) WorkflowManager.TruncateCurrentTask(workflowCount);
                return Error(ex, true);
            }
            finally
            {
                if (contents != null) PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        /// Normalizes and validates an ops array. Supports both flat <c>{op, ...fields}</c> (canonical) and
        /// nested <c>{op, args: {...}}</c>. Rejects unknown op names and unknown parameters.
        /// </summary>
        internal static List<(string op, JObject args)> NormalizeAndValidateOps(JArray rawOps, bool allowDeletion)
        {
            if (rawOps == null || rawOps.Count == 0 || rawOps.Count > 50)
                throw new EditFailure("ops must contain 1 to 50 operations");

            var normalized = new List<(string op, JObject args)>(rawOps.Count);
            foreach (var token in rawOps)
            {
                if (!(token is JObject opObj))
                    throw new EditFailure("Each op must be a JSON object with an 'op' field", SkillErrorCode.InvalidJson);

                var opName = opObj.Value<string>("op");
                if (string.IsNullOrWhiteSpace(opName))
                    throw new EditFailure("Each op must contain an 'op' field", SkillErrorCode.MissingParam);

                RequireAllowedOperation(opName, allowDeletion);
                if (!OperationFields.TryGetValue(opName, out var allowedFields))
                {
                    throw new EditFailure(
                        $"Unsupported prefab_edit op '{opName}'. Valid ops: {string.Join(", ", OperationFields.Keys)}.",
                        SkillErrorCode.SemanticInvalid);
                }

                JObject args;
                var propNames = opObj.Properties().Select(p => p.Name).ToArray();
                if (propNames.Length == 2 && opObj["args"] is JObject nestedArgs && propNames.All(n => n == "op" || n == "args"))
                {
                    args = (JObject)nestedArgs.DeepClone();
                }
                else
                {
                    if (opObj["args"] != null && !allowedFields.Contains("args"))
                        throw new EditFailure($"Unknown parameter 'args' for op '{opName}' (pass op fields flat, or use {{op, args}} only)", SkillErrorCode.UnknownParam);
                    args = (JObject)opObj.DeepClone();
                    args.Remove("op");
                }

                foreach (var field in args.Properties())
                {
                    if (!allowedFields.Contains(field.Name))
                        throw new EditFailure($"Unknown parameter '{field.Name}' for op '{opName}'", SkillErrorCode.UnknownParam);
                }

                if (OperationRequiredFields.TryGetValue(opName, out var reqFields))
                {
                    foreach (var req in reqFields)
                    {
                        if (args[req] == null || args[req].Type == JTokenType.Null)
                            throw new EditFailure($"'{req}' is required for op '{opName}'", SkillErrorCode.MissingParam);
                    }
                }

                normalized.Add((opName, args));
            }

            return normalized;
        }

        private static void RequireAllowedOperation(string op, bool allowDeletion)
        {
            if (!allowDeletion && (op == "delete_gameobject" || op == "remove_component"))
                throw new EditFailure($"Prefab operation '{op}' requires prefab_edit.");
        }

        private static string Required(JObject args, string name)
        {
            var value = args.Value<string>(name);
            if (Validate.Required(value, name) != null) throw new EditFailure($"{name} is required", SkillErrorCode.MissingParam);
            return value;
        }

        private static bool Boolean(JObject args, string name, bool fallback = false)
        {
            if (args[name] == null || args[name].Type == JTokenType.Null) return fallback;
            if (args[name].Type != JTokenType.Boolean) throw new EditFailure($"{name} must be boolean", SkillErrorCode.TypeMismatch);
            return args.Value<bool>(name);
        }

        private static int Integer(JObject args, string name, int fallback = 0)
        {
            if (args[name] == null || args[name].Type == JTokenType.Null) return fallback;
            if (args[name].Type != JTokenType.Integer) throw new EditFailure($"{name} must be integer", SkillErrorCode.TypeMismatch);
            return args.Value<int>(name);
        }

        private static void RequireField(JObject args, string name)
        {
            if (args[name] == null || args[name].Type == JTokenType.Null) throw new EditFailure($"{name} is required", SkillErrorCode.MissingParam);
        }

        private static void ValidName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name == "." || name == "..")
                throw new EditFailure("Node name must be nonempty and contain no path separators");
        }

        private static void UniqueName(Transform parent, string name, Transform except = null)
        {
            ValidName(name);
            for (var i = 0; i < parent.childCount; i++)
                if (parent.GetChild(i) != except && parent.GetChild(i).name == name)
                    throw new EditFailure($"Sibling name already exists: {name}");
        }

        private static void EditableStructure(GameObject root, GameObject target)
        {
            if (target == root) throw new EditFailure("Cannot delete, duplicate or reparent the prefab root");
            if (PrefabUtility.IsPartOfPrefabInstance(target) && !PrefabUtility.IsAddedGameObjectOverride(target))
                throw new EditFailure("Cannot remove or reparent a node inherited from a variant or nested prefab; edit its source explicitly");
        }
    }
}

// Producer:Betsy
