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
    internal static class PrefabAssetEditor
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

        private static Receipt Apply(GameObject root, string op, JObject args)
        {
            var target = Resolve(root, args.Value<string>("gameObjectPath"), allowBareName: op == "set_serialized_property");
            var receipt = new Receipt { Op = op, Target = target, OriginalPath = PathOf(root, target) };
            var typeName = args.Value<string>("componentType");
            var index = Integer(args, "componentIndex");

            switch (op)
            {
                case "add_component":
                {
                    var type = ConcreteComponentType(typeName);
                    if (typeof(Transform).IsAssignableFrom(type)) throw new EditFailure("Transform cannot be added or replaced");
                    var old = target.GetComponents(type);
                    for (var constrained = type; constrained != null && typeof(Component).IsAssignableFrom(constrained); constrained = constrained.BaseType)
                        if (constrained.IsDefined(typeof(DisallowMultipleComponent), false) && target.GetComponent(constrained) != null)
                            throw new EditFailure($"Component disallows multiple instances: {typeName}");
                    var component = target.AddComponent(type);
                    if (component == null || old.Contains(component)) throw new EditFailure($"Unity refused to add component: {typeName}");
                    receipt.Component = component;
                    receipt.MatchType = component.GetType();
                    break;
                }
                case "remove_component":
                {
                    var component = FindComponent(target, typeName, index);
                    if (component is Transform) throw new EditFailure("Transform cannot be removed");
                    var dependents = ComponentSkills.FindBlockingDependents(target, new[] { component });
                    if (dependents.Length > 0) throw new EditFailure($"Component is required by: {string.Join(", ", dependents)}");
                    var concreteType = component.GetType();
                    Object.DestroyImmediate(component);
                    if (component != null) throw new EditFailure($"Unity refused to remove component: {typeName}");
                    receipt.RemovedComponent = true;
                    receipt.MatchType = concreteType;
                    break;
                }
                case "set_component_enabled":
                {
                    RequireField(args, "enabled");
                    var component = FindComponent(target, typeName, index);
                    var so = new SerializedObject(component);
                    var prop = so.FindProperty("m_Enabled");
                    if (prop == null || prop.propertyType != SerializedPropertyType.Boolean)
                        throw new EditFailure($"Component cannot be enabled/disabled: {typeName}");
                    prop.boolValue = Boolean(args, "enabled");
                    so.ApplyModifiedPropertiesWithoutUndo();
                    receipt.Component = component;
                    receipt.MatchType = component.GetType();
                    receipt.Property = "m_Enabled";
                    break;
                }
                case "set_serialized_property":
                    SetProperty(root, receipt, args);
                    break;
                case "create_gameobject":
                {
                    var parent = Resolve(root, args.Value<string>("parentPath"));
                    var name = Required(args, "name");
                    UniqueName(parent.transform, name);
                    var created = new GameObject(name, Boolean(args, "rectTransform") ? typeof(RectTransform) : typeof(Transform));
                    created.transform.SetParent(parent.transform, false);
                    receipt.Target = created;
                    break;
                }
                case "delete_gameobject":
                    EditableStructure(root, target);
                    Object.DestroyImmediate(target);
                    receipt.Deleted = true;
                    break;
                case "duplicate_gameobject":
                {
                    if (target == root) throw new EditFailure("Cannot duplicate the prefab root");
                    var name = args.Value<string>("newName") ?? target.name + "_Copy";
                    UniqueName(target.transform.parent, name);
                    var duplicate = Object.Instantiate(target, target.transform.parent, false);
                    duplicate.name = name;
                    RestoreNestedConnections(target, duplicate);
                    receipt.Target = duplicate;
                    break;
                }
                case "rename_gameobject":
                {
                    var name = Required(args, "newName");
                    ValidName(name);
                    if (target != root) UniqueName(target.transform.parent, name, target.transform);
                    target.name = name;
                    break;
                }
                case "set_transform":
                    SetTransform(target.transform, args);
                    break;
                case "set_parent":
                {
                    EditableStructure(root, target);
                    var parent = Resolve(root, args.Value<string>("parentPath"));
                    if (parent == target || parent.transform.IsChildOf(target.transform))
                        throw new EditFailure("Reparent would create a hierarchy cycle");
                    UniqueName(parent.transform, target.name, target.transform);
                    target.transform.SetParent(parent.transform, Boolean(args, "worldPositionStays"));
                    break;
                }
                case "set_active":
                    RequireField(args, "active");
                    target.SetActive(Boolean(args, "active"));
                    break;
                case "set_sibling_index":
                    RequireField(args, "index");
                    if (target == root) throw new EditFailure("The prefab root has no editable sibling index");
                    EditableStructure(root, target);
                    target.transform.SetSiblingIndex(Integer(args, "index"));
                    break;
                default:
                    throw new EditFailure($"Unknown op: {op}", SkillErrorCode.SemanticInvalid);
            }

            if (receipt.Target != null && PrefabUtility.IsPartOfPrefabInstance(receipt.Target))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(receipt.Target);
                PrefabUtility.RecordPrefabInstancePropertyModifications(receipt.Target.transform);
                if (receipt.Component != null) PrefabUtility.RecordPrefabInstancePropertyModifications(receipt.Component);
            }
            return receipt;
        }

        private static void RestoreNestedConnections(GameObject original, GameObject duplicate)
        {
            var originals = original.GetComponentsInChildren<Transform>(true);
            var copies = duplicate.GetComponentsInChildren<Transform>(true);
            var copyByOriginal = new Dictionary<GameObject, GameObject>();
            for (var i = 0; i < originals.Length; i++) copyByOriginal[originals[i].gameObject] = copies[i].gameObject;

            foreach (var node in originals)
            {
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(node.gameObject)) continue;
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(node.gameObject));
                var copy = copyByOriginal[node.gameObject];
                if (copy == null || source == null) throw new EditFailure("Cannot preserve a missing nested prefab connection");
                if (PrefabUtility.GetCorrespondingObjectFromSource(copy) == source) continue;
                var removed = PrefabUtility.GetRemovedComponents(node.gameObject);
                PrefabUtility.ConvertToPrefabInstance(copy, source, new ConvertToPrefabInstanceSettings
                {
                    objectMatchMode = ObjectMatchMode.ByHierarchy,
                    changeRootNameToAssetName = false,
                    componentsNotMatchedBecomesOverride = true,
                    gameObjectsNotMatchedBecomesOverride = true,
                    recordPropertyOverridesOfMatches = true,
                    logInfo = false
                }, InteractionMode.AutomatedAction);
                foreach (var removal in removed)
                {
                    if (!copyByOriginal.TryGetValue(removal.containingInstanceGameObject, out var containingCopy) || containingCopy == null)
                        throw new EditFailure("Cannot preserve a removed component override during duplication");
                    foreach (var component in containingCopy.GetComponents<Component>())
                        if (component != null && PrefabUtility.GetCorrespondingObjectFromSource(component) == removal.assetComponent)
                            Object.DestroyImmediate(component);
                }
                if (PrefabUtility.GetCorrespondingObjectFromSource(copy) != source)
                    throw new EditFailure("Unity refused to preserve the nested prefab connection");
            }
        }

        private static void SetProperty(GameObject root, Receipt receipt, JObject args)
        {
            var typeName = Required(args, "componentType");
            var component = FindComponent(receipt.Target, typeName, Integer(args, "componentIndex"));
            var property = PrepareProperty(root, component, args, out var so, out var requestedReference,
                out var requested, out var warning);
            var isReference = property.propertyType == SerializedPropertyType.ObjectReference;
            receipt.Requested = requested;
            receipt.Warning = warning;
            receipt.Property = property.propertyPath;
            so.ApplyModifiedPropertiesWithoutUndo();
            so.Update();
            if (isReference && so.FindProperty(receipt.Property).objectReferenceValue != requestedReference)
                throw new EditFailure("The component refused the requested reference");
            receipt.Component = component;
            receipt.MatchType = component.GetType();
        }

        private static SerializedProperty PrepareProperty(GameObject root, Component component, JObject args,
            out SerializedObject so, out Object requestedReference, out string requested, out string warning)
        {
            so = new SerializedObject(component);
            var property = SerializedPropertySkillUtility.FindProperty(so, Required(args, "propertyPath"));
            if (property == null)
                throw new EditFailure("Serialized property not found", SkillErrorCode.TargetNotFound,
                    new { properties = SerializedPropertySkillUtility.ListProperties(component, true, 60) });
            if (!property.editable || property.propertyPath == "m_Script" || property.propertyPath.StartsWith("m_GameObject", StringComparison.Ordinal) ||
                property.propertyPath.StartsWith("m_Father", StringComparison.Ordinal) || property.propertyPath.StartsWith("m_Children", StringComparison.Ordinal) ||
                property.propertyPath.StartsWith("m_Prefab", StringComparison.Ordinal) || property.propertyPath == "m_CorrespondingSourceObject")
                throw new EditFailure("Cannot write structural or script bookkeeping properties");

            var referencePath = args.Value<string>("referenceGameObjectPath");
            var assetPath = args.Value<string>("assetPath");
            var clear = Boolean(args, "clearReference");
            var sources = (referencePath != null ? 1 : 0) + (!string.IsNullOrEmpty(assetPath) ? 1 : 0) + (clear ? 1 : 0);
            if (sources > 1) throw new EditFailure("Specify only one reference source");

            requestedReference = null;
            requested = null;
            warning = null;
            var isReference = property.propertyType == SerializedPropertyType.ObjectReference;
            if (sources > 0 && !isReference) throw new EditFailure("Reference arguments require an ObjectReference property");

            if (isReference)
            {
                if (referencePath != null)
                {
                    var referenced = Resolve(root, referencePath);
                    var referenceType = args.Value<string>("referenceComponentType");
                    requestedReference = string.IsNullOrEmpty(referenceType)
                        ? (Object)referenced
                        : FindComponent(referenced, referenceType, Integer(args, "referenceComponentIndex"));
                }
                else if (!string.IsNullOrEmpty(assetPath))
                {
                    if (Validate.SafePath(assetPath, "assetPath") != null) throw new EditFailure("Invalid assetPath");
                    requestedReference = AssetDatabase.LoadAssetAtPath<Object>(assetPath);
                    if (requestedReference == null) throw new EditFailure($"Asset not found: {assetPath}", SkillErrorCode.TargetNotFound);
                }
                else if (!clear && args.Value<string>("value") != "null")
                {
                    throw new EditFailure("Object references need assetPath, referenceGameObjectPath or clearReference:true; scene references are not supported");
                }
                property.objectReferenceValue = requestedReference;
                if (property.objectReferenceValue != requestedReference)
                    throw new EditFailure("Reference type is incompatible with the field");
            }
            else
            {
                RequireField(args, "value");
                if (!SerializedPropertySkillUtility.TrySetProperty(property, args.Value<string>("value"), null, 0, null, null, null,
                        out var error, out warning))
                    throw new EditFailure(error);
                requested = SerializedPropertySkillUtility.DescribeValue(property);
            }
            return property;
        }

        private static float Axis(JObject args, string field, float current)
        {
            var value = args[field];
            if (value == null || value.Type == JTokenType.Null) return current;
            if (value.Type != JTokenType.Float && value.Type != JTokenType.Integer)
                throw new EditFailure($"{field} must be numeric", SkillErrorCode.TypeMismatch);
            var result = value.Value<float>();
            if (float.IsNaN(result) || float.IsInfinity(result)) throw new EditFailure($"{field} must be finite");
            return result;
        }

        private static Vector3 Axes(JObject a, string prefix, Vector3 v) =>
            new Vector3(Axis(a, prefix + "X", v.x), Axis(a, prefix + "Y", v.y), Axis(a, prefix + "Z", v.z));

        private static Vector2 Axes(JObject a, string prefix, Vector2 v) =>
            new Vector2(Axis(a, prefix + "X", v.x), Axis(a, prefix + "Y", v.y));

        private static void SetTransform(Transform transform, JObject args)
        {
            transform.localPosition = Axes(args, "pos", transform.localPosition);
            transform.localEulerAngles = Axes(args, "rot", transform.localEulerAngles);
            transform.localScale = Axes(args, "scale", transform.localScale);
            if (transform is RectTransform rect)
            {
                rect.anchorMin = Axes(args, "anchorMin", rect.anchorMin);
                rect.anchorMax = Axes(args, "anchorMax", rect.anchorMax);
                rect.pivot = Axes(args, "pivot", rect.pivot);
                rect.sizeDelta = Axes(args, "sizeDelta", rect.sizeDelta);
                rect.anchoredPosition = Axes(args, "anchoredPos", rect.anchoredPosition);
            }
            else if (args.Properties().Any(p => p.Value.Type != JTokenType.Null &&
                (p.Name.StartsWith("anchor", StringComparison.Ordinal) || p.Name.StartsWith("pivot", StringComparison.Ordinal) || p.Name.StartsWith("sizeDelta", StringComparison.Ordinal))))
            {
                throw new EditFailure("RectTransform layout fields require a RectTransform");
            }
        }

        private static void PrepareReadBack(GameObject root, Receipt receipt)
        {
            var path = receipt.FinalPath = receipt.Target != null ? PathOf(root, receipt.Target) : receipt.OriginalPath;
            var gone = receipt.Target == null;
            var componentGone = receipt.Component == null;
            var index = componentGone ? -1 : Array.IndexOf(ComponentsOfType(receipt.Target, receipt.MatchType), receipt.Component);
            receipt.ReadBack = persisted =>
            {
                var result = new JObject();
                if (gone) { result["deleted"] = true; return result; }
                var target = Resolve(persisted, path);
                result.Merge(Json(DescribeNode(persisted, target)));
                if (receipt.RemovedComponent)
                {
                    result["removed"] = true;
                    result["componentType"] = receipt.MatchType.FullName;
                    result["remainingCount"] = ComponentsOfType(target, receipt.MatchType).Length;
                }
                else if (receipt.MatchType != null)
                {
                    result["componentType"] = receipt.MatchType.FullName;
                    if (componentGone) { result["removed"] = true; return result; }
                    var component = FindComponent(target, receipt.MatchType.FullName, index);
                    result["componentIndex"] = index;
                    if (receipt.Property != null)
                    {
                        var prop = new SerializedObject(component).FindProperty(receipt.Property);
                        if (prop == null) throw new EditFailure("Saved property was not found", SkillErrorCode.SkillError);
                        result["propertyPath"] = receipt.Property;
                        result["valueSet"] = DescribePropertyValue(persisted, prop);
                        if (receipt.Requested != null && result.Value<string>("valueSet") != receipt.Requested) result["valueRequested"] = receipt.Requested;
                        if (receipt.Warning != null) result["warnings"] = new JArray(receipt.Warning);
                    }
                }
                return result;
            };
        }

        private static string DescribePropertyValue(GameObject root, SerializedProperty property)
        {
            if (property.propertyType != SerializedPropertyType.ObjectReference)
                return SerializedPropertySkillUtility.DescribeValue(property);
            var value = property.objectReferenceValue;
            if (value == null) return "null";
            var go = value as GameObject ?? (value as Component)?.gameObject;
            if (go != null && (go == root || go.transform.IsChildOf(root.transform)))
                return PathOf(root, go) + (value is Component comp ? ":" + comp.GetType().FullName + "[" + IndexOfComponent(go, comp) + "]" : "");
            return AssetDatabase.GetAssetPath(value);
        }

        /// <summary>Checks one validated op against existing saved prefab asset state only (dryRun never loads contents or saves).</summary>
        internal static string PreviewOp(string prefabPath, string op, JObject args)
        {
            var root = RequireAsset(prefabPath, true);
            var target = Resolve(root, args.Value<string>("gameObjectPath"), allowBareName: op == "set_serialized_property");
            var targetPath = PathOf(root, target);

            if (op == "delete_gameobject" || op == "set_parent")
                EditableStructure(root, target);

            if (op == "set_parent")
            {
                var parent = Resolve(root, args.Value<string>("parentPath"));
                if (parent == target || parent.transform.IsChildOf(target.transform))
                    throw new EditFailure("Reparent would create a hierarchy cycle");
                UniqueName(parent.transform, target.name, target.transform);
            }
            if (op == "create_gameobject")
                UniqueName(Resolve(root, args.Value<string>("parentPath")).transform, Required(args, "name"));
            if (op == "rename_gameobject")
            {
                var name = Required(args, "newName");
                ValidName(name);
                if (target != root) UniqueName(target.transform.parent, name, target.transform);
            }
            if (op == "duplicate_gameobject")
            {
                if (target == root) throw new EditFailure("Cannot duplicate the prefab root");
                UniqueName(target.transform.parent, args.Value<string>("newName") ?? target.name + "_Copy");
            }
            if (op == "set_active")
                Boolean(args, "active");
            if (op == "set_sibling_index")
            {
                EditableStructure(root, target);
                Integer(args, "index");
            }
            if (op == "set_transform")
            {
                foreach (var field in args.Properties().Where(p => p.Name != "gameObjectPath"))
                    Axis(args, field.Name, 0);
                if (!(target.transform is RectTransform) && args.Properties().Any(p => p.Value.Type != JTokenType.Null &&
                    (p.Name.StartsWith("anchor", StringComparison.Ordinal) || p.Name.StartsWith("pivot", StringComparison.Ordinal) || p.Name.StartsWith("sizeDelta", StringComparison.Ordinal))))
                    throw new EditFailure("RectTransform layout fields require a RectTransform");
            }

            if (op != "add_component" && op != "remove_component" && op != "set_component_enabled" && op != "set_serialized_property")
                return targetPath;

            if (op == "add_component")
            {
                var type = ConcreteComponentType(Required(args, "componentType"));
                if (typeof(Transform).IsAssignableFrom(type)) throw new EditFailure("Transform cannot be added or replaced");
                for (var constrained = type; constrained != null && typeof(Component).IsAssignableFrom(constrained); constrained = constrained.BaseType)
                    if (constrained.IsDefined(typeof(DisallowMultipleComponent), false) && target.GetComponent(constrained) != null)
                        throw new EditFailure("Component disallows multiple instances");
                return targetPath;
            }

            var component = FindComponent(target, Required(args, "componentType"), Integer(args, "componentIndex"));
            if (op == "remove_component")
            {
                if (component is Transform) throw new EditFailure("Transform cannot be removed");
                var dependents = ComponentSkills.FindBlockingDependents(target, new[] { component });
                if (dependents.Length > 0) throw new EditFailure("Component is required by: " + string.Join(", ", dependents));
            }
            if (op == "set_component_enabled")
            {
                Boolean(args, "enabled");
                if (new SerializedObject(component).FindProperty("m_Enabled") == null)
                    throw new EditFailure("Component cannot be enabled/disabled");
            }
            if (op == "set_serialized_property")
            {
                // Conversion mutates only this transient SerializedObject copy; dryRun never calls ApplyModifiedProperties.
                PrepareProperty(root, component, args, out _, out _, out _, out _);
            }
            return targetPath;
        }

        private static void InitializeFields()
        {
            OperationFields["add_component"] = new[] { "componentType", "gameObjectPath" };
            OperationFields["remove_component"] = new[] { "componentType", "gameObjectPath", "componentIndex" };
            OperationFields["set_component_enabled"] = new[] { "componentType", "enabled", "gameObjectPath", "componentIndex" };
            OperationFields["set_serialized_property"] = new[] { "componentType", "propertyPath", "gameObjectPath", "componentIndex", "value", "assetPath", "referenceGameObjectPath", "referenceComponentType", "referenceComponentIndex", "clearReference" };
            OperationFields["create_gameobject"] = new[] { "name", "parentPath", "rectTransform" };
            OperationFields["delete_gameobject"] = new[] { "gameObjectPath" };
            OperationFields["duplicate_gameobject"] = new[] { "gameObjectPath", "newName" };
            OperationFields["rename_gameobject"] = new[] { "newName", "gameObjectPath" };
            OperationFields["set_transform"] = new[] { "gameObjectPath", "posX", "posY", "posZ", "rotX", "rotY", "rotZ", "scaleX", "scaleY", "scaleZ", "anchoredPosX", "anchoredPosY", "anchorMinX", "anchorMinY", "anchorMaxX", "anchorMaxY", "pivotX", "pivotY", "sizeDeltaX", "sizeDeltaY" };
            OperationFields["set_parent"] = new[] { "gameObjectPath", "parentPath", "worldPositionStays" };
            OperationFields["set_active"] = new[] { "active", "gameObjectPath" };
            OperationFields["set_sibling_index"] = new[] { "index", "gameObjectPath" };

            OperationRequiredFields["add_component"] = new[] { "componentType" };
            OperationRequiredFields["remove_component"] = new[] { "componentType" };
            OperationRequiredFields["set_component_enabled"] = new[] { "componentType", "enabled" };
            OperationRequiredFields["set_serialized_property"] = new[] { "componentType", "propertyPath" };
            OperationRequiredFields["create_gameobject"] = new[] { "name" };
            OperationRequiredFields["delete_gameobject"] = new[] { "gameObjectPath" };
            OperationRequiredFields["duplicate_gameobject"] = new[] { "gameObjectPath" };
            OperationRequiredFields["rename_gameobject"] = new[] { "newName" };
            OperationRequiredFields["set_transform"] = Array.Empty<string>();
            OperationRequiredFields["set_parent"] = new[] { "gameObjectPath" };
            OperationRequiredFields["set_active"] = new[] { "active" };
            OperationRequiredFields["set_sibling_index"] = new[] { "index", "gameObjectPath" };
        }
    }
}

// Producer:Betsy
