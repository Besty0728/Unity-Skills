using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated ScriptableObject skill (<c>scriptable_object</c>, v3.5.0): create (or duplicate),
    /// find (assets or types), get (reflection or serialized), set (single/fields/items), set_serialized
    /// (single/items), export_json, import_json, and delete (single/items).
    /// </summary>
    public static class ScriptableObjectSkills
    {
        private static readonly string[] ValidActions =
        {
            "create", "find", "get", "set", "set_serialized", "export_json", "import_json", "delete"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("scriptable_object",
            "Create, find, inspect, edit, serialize, and delete ScriptableObject assets via action (create, find, get, set, set_serialized, get_json, export_json, import_json, delete). Supports reflection and Inspector SerializedProperty editing plus items batching.",
            Category = SkillCategory.ScriptableObject,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "scriptableobject", "asset", "data", "serialized", "json", "inspector" },
            Outputs = new[] { "path", "type", "original", "copy", "count", "assets", "types", "typeName", "fields", "properties", "assetPath", "field", "value", "fieldsSet", "failed", "results", "propertyPath", "valueSet", "json", "deleted" },
            TracksWorkflow = true,
            MutatesAssets = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create a new ScriptableObject asset from typeName + savePath, or duplicate an existing asset via sourcePath (optional savePath). Supports items batch.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "typeName", "savePath", "sourcePath", "items" },
            Outputs = new[] { "path" })]
        [SkillAction("find",
            "Find ScriptableObject assets by typeName under searchPath, or list available ScriptableObject C# types (set listTypes=true or omit typeName, with optional filter).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "typeName", "searchPath", "listTypes", "filter", "limit" },
            Outputs = new[] { "count", "types", "assets" })]
        [SkillAction("get",
            "Read public fields/properties via reflection (serialized=false) or Inspector SerializedProperties (serialized=true, including private [SerializeField] and nested/array paths).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "assetPath", "serialized", "includeChildren", "limit", "includeHidden" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "path", "typeName", "properties" })]
        [SkillAction("set",
            "Set one public field/property (fieldName + value) or multiple fields (fields JSON object {fieldName: value}) on a ScriptableObject via reflection. Supports items batch across multiple assets or entries.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "assetPath", "fieldName", "value", "fields", "items" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath" })]
        [SkillAction("set_serialized",
            "Set one or more Inspector SerializedProperties by propertyPath (nested paths, arrays, resize via Array.size, private [SerializeField], object refs via valueAssetPath, gradients, curves, flags). Supports items batch.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "assetPath", "propertyPath", "value", "valueAssetPath", "valueObjectType", "items" },
            RequiredParams = new[] { "assetPath", "propertyPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath" })]
        [SkillAction("get_json", "Serialize a ScriptableObject to EditorJsonUtility JSON and return the string.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetPath" }, RequiredParams = new[] { "assetPath" }, RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "json" })]
        [SkillAction("export_json",
            "Export a ScriptableObject to a JSON file at savePath. Use get_json to return the JSON in the response.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "assetPath", "savePath" },
            RequiredParams = new[] { "assetPath", "savePath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "path" })]
        [SkillAction("import_json",
            "Import JSON into a ScriptableObject (accepts bare {\"field\":value} auto-wrapped or {\"MonoBehaviour\":{...}} from export_json). Warns when no serialized field changed.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new[] { "assetPath", "json", "jsonFilePath" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "assetPath" })]
        [SkillAction("delete",
            "Delete one or more ScriptableObject assets to trash with workflow rollback snapshot (NeverInSemi; supports items batch).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "high",
            Params = new[] { "assetPath", "items" },
            RequiredParams = new[] { "assetPath" },
            RequiresInput = new[] { "assetPath" },
            Outputs = new[] { "deleted" })]
        public static object ManageScriptableObject(
            [SkillParam("Action to perform: create, find, get, set, set_serialized, get_json, export_json, import_json, or delete.")]
            string action,
            [SkillParam("Project path to the ScriptableObject asset (e.g. Assets/Data/Config.asset).")]
            string assetPath = null,
            [SkillParam("ScriptableObject C# type name (simple or full name) for create or find.")]
            string typeName = null,
            [SkillParam("Destination asset path for create (or JSON file path for export_json).")]
            string savePath = null,
            [SkillParam("Existing ScriptableObject asset path to duplicate on action='create'.")]
            string sourcePath = null,
            [SkillParam("Folder scope under Assets/ for find (default 'Assets').")]
            string searchPath = "Assets",
            [SkillParam("On action='find', set true (or omit typeName) to list available ScriptableObject C# types instead of assets.")]
            bool listTypes = false,
            [SkillParam("Substring filter on type name when listing ScriptableObject types in find.")]
            string filter = null,
            [SkillParam("On action='get', true reads Inspector SerializedProperties (including private [SerializeField]); false reads public reflection fields/properties.")]
            bool serialized = false,
            [SkillParam("On action='get' with serialized=true, recurse into nested/array child properties (default true).")]
            bool includeChildren = true,
            [SkillParam(SerializedPropertySkillUtility.IncludeHiddenNote)]
            bool includeHidden = false,
            [SkillParam("Public field/property name for action='set'.")]
            string fieldName = null,
            [SkillParam("SerializedProperty path for action='set_serialized' (e.g. stats.speed, items.Array.data[0], items.Array.size).")]
            string propertyPath = null,
            [SkillParam("Value string for set or set_serialized. Gradient: JSON {colorKeys:[{color,time}],alphaKeys:[{alpha,time}],mode}. AnimationCurve: JSON {keys:[{time,value,inTangent,outTangent}]}.")]
            string value = null,
            [SkillParam("JSON object {fieldName: value, ...} to set multiple public fields/properties in one call on action='set'.")]
            string fields = null,
            [SkillParam("Project asset path for an ObjectReference property on set_serialized.")]
            string valueAssetPath = null,
            [SkillParam("Optional sub-asset type name filter for valueAssetPath on set_serialized.")]
            string valueObjectType = null,
            [SkillParam("JSON payload string for import_json.")]
            string json = null,
            [SkillParam("Project file path containing JSON for import_json when inline json is omitted.")]
            string jsonFilePath = null,
            [SkillParam("Max entries returned (default 50 for find, 200 for get with serialized=true).")]
            int? limit = null,
            [SkillParam("JSON array of per-item objects for batch execution on create, set, set_serialized, or delete.")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return !string.IsNullOrEmpty(items)
                        ? CreateBatch(items)
                        : CreateSingle(typeName, savePath, sourcePath);
                case "find":
                    return FindOrListTypes(typeName, searchPath, listTypes, filter, limit ?? 50);
                case "get":
                    return serialized
                        ? GetSerializedProperties(assetPath, includeChildren, limit ?? 200, includeHidden)
                        : GetReflectionInfo(assetPath);
                case "set":
                    if (!string.IsNullOrEmpty(items))
                        return SetItemsBatch(assetPath, items);
                    if (!string.IsNullOrEmpty(fields))
                        return SetFieldsBatch(assetPath, fields);
                    return SetSingleField(assetPath, fieldName, value);
                case "set_serialized":
                    return !string.IsNullOrEmpty(items)
                        ? SetSerializedBatch(assetPath, items)
                        : SetSerializedSingle(assetPath, propertyPath, value, valueAssetPath, valueObjectType);
                case "get_json":
                    return ExportJson(assetPath, null);
                case "export_json":
                    if (Validate.Required(savePath, "savePath") is object saveErr) return saveErr;
                    return ExportJson(assetPath, savePath);
                case "import_json":
                    return ImportJson(assetPath, json, jsonFilePath);
                case "delete":
                    return !string.IsNullOrEmpty(items)
                        ? DeleteBatch(items)
                        : DeleteSingle(assetPath);
                default:
                    return new
                    {
                        error = $"Unknown scriptable_object action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
        }

        #endregion

        #region Action: create & delete

        private static object CreateSingle(string typeName, string savePath, string sourcePath)
        {
            if (!string.IsNullOrWhiteSpace(sourcePath))
            {
                if (Validate.SafePath(sourcePath, "sourcePath") is object srcErr) return srcErr;
                var existing = AssetDatabase.LoadAssetAtPath<ScriptableObject>(sourcePath);
                if (existing == null)
                    return new { error = $"ScriptableObject not found: {sourcePath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

                string newPath;
                if (!string.IsNullOrWhiteSpace(savePath))
                {
                    if (Validate.SafePath(savePath, "savePath") is object dstErr) return dstErr;
                    newPath = savePath.EndsWith(".asset", StringComparison.OrdinalIgnoreCase) ? savePath : savePath + ".asset";
                    RenderPipelineSkillsCommon.EnsureAssetFolderExists(newPath);
                }
                else
                {
                    newPath = AssetDatabase.GenerateUniqueAssetPath(sourcePath);
                }

                if (!AssetDatabase.CopyAsset(sourcePath, newPath))
                    return new { error = $"Failed to duplicate ScriptableObject from '{sourcePath}' to '{newPath}'" };

                var copyAsset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(newPath);
                if (copyAsset != null)
                    WorkflowManager.SnapshotObject(copyAsset, SnapshotType.Created);

                return new { success = true, original = sourcePath, copy = newPath, path = newPath, type = existing.GetType().Name };
            }

            if (Validate.Required(typeName, "typeName") is object typeErr) return typeErr;
            if (Validate.Required(savePath, "savePath") is object pathReq) return pathReq;
            if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;

            var type = FindScriptableObjectType(typeName);
            if (type == null)
                return new { error = $"ScriptableObject type not found: {typeName}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var instance = ScriptableObject.CreateInstance(type);
            if (instance == null)
                return new { error = $"Failed to create instance of: {typeName}" };

            var dir = Path.GetDirectoryName(savePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            AssetDatabase.CreateAsset(instance, savePath);
            WorkflowManager.SnapshotObject(instance, SnapshotType.Created);
            AssetDatabase.SaveAssets();

            return new { success = true, type = typeName, path = savePath };
        }

        private static object CreateBatch(string items)
        {
            return BatchExecutor.Execute<BatchSoCreateItem>(items, item =>
                CreateSingle(item.typeName, item.savePath, item.sourcePath),
                item => item.savePath ?? item.sourcePath ?? item.typeName);
        }

        private class BatchSoCreateItem
        {
            public string typeName { get; set; }
            public string savePath { get; set; }
            public string sourcePath { get; set; }
        }

        private static object DeleteSingle(string assetPath)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            if (Validate.SafePath(assetPath, "assetPath", isDelete: true) is object pathErr) return pathErr;
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (asset == null)
                return new { error = $"ScriptableObject not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            if (!WorkflowManager.DeleteAssetToTrash(assetPath))
                return new { error = $"Failed to delete ScriptableObject: {assetPath}" };
            return new { success = true, deleted = assetPath };
        }

        private static object DeleteBatch(string items)
        {
            return BatchExecutor.Execute<BatchSoDeleteItem>(items, item => DeleteSingle(item.assetPath),
                item => item.assetPath);
        }

        private class BatchSoDeleteItem
        {
            public string assetPath { get; set; }
        }

        #endregion

        #region Action: find & get

        private static object FindOrListTypes(string typeName, string searchPath, bool listTypes, string filter, int limit)
        {
            if (limit < 1)
                return new { error = "limit must be positive", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "limit" };

            if (listTypes || string.IsNullOrWhiteSpace(typeName))
            {
                var effectiveFilter = !string.IsNullOrWhiteSpace(filter) ? filter : typeName;
                var types = SkillsCommon.GetAllLoadedTypes()
                    .Where(t => t.IsSubclassOf(typeof(ScriptableObject)) && !t.IsAbstract)
                    .Where(t => string.IsNullOrEmpty(effectiveFilter) ||
                                t.Name.IndexOf(effectiveFilter, StringComparison.OrdinalIgnoreCase) >= 0)
                    .Take(limit)
                    .Select(t => new { name = t.Name, fullName = t.FullName })
                    .ToArray();

                return new { success = true, count = types.Length, types };
            }

            if (!string.IsNullOrEmpty(searchPath) && Validate.SafePath(searchPath, "searchPath") is object spErr)
                return spErr;

            var guids = AssetDatabase.FindAssets($"t:{typeName}", new[] { string.IsNullOrEmpty(searchPath) ? "Assets" : searchPath });
            var results = guids.Take(limit).Select(g =>
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                return new { path = p, name = Path.GetFileNameWithoutExtension(p) };
            }).ToArray();

            return new { success = true, count = results.Length, assets = results };
        }

        private static object GetReflectionInfo(string assetPath)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (asset == null)
                return new { error = $"ScriptableObject not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var type = asset.GetType();
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Select(f => new { name = f.Name, type = f.FieldType.Name, value = f.GetValue(asset)?.ToString() })
                .ToArray();

            var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p => p.CanRead && !p.GetIndexParameters().Any())
                .Select(p =>
                {
                    try { return new { name = p.Name, type = p.PropertyType.Name, value = p.GetValue(asset)?.ToString() }; }
                    catch { return new { name = p.Name, type = p.PropertyType.Name, value = "(error)" }; }
                })
                .ToArray();

            return new
            {
                success = true,
                path = assetPath,
                typeName = type.Name,
                fields,
                properties = props
            };
        }

        internal static object GetSerializedProperties(string assetPath, bool includeChildren = true, int limit = 200, bool includeHidden = false)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset == null)
                return new { error = $"Asset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            return new
            {
                success = true,
                path = assetPath,
                typeName = asset.GetType().Name,
                properties = SerializedPropertySkillUtility.ListProperties(asset, includeChildren, limit, includeHidden)
            };
        }

        #endregion

        #region Action: set & set_serialized

        internal static object SetSingleField(string assetPath, string fieldName, string value)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            if (Validate.Required(fieldName, "fieldName") is object fieldErr) return fieldErr;

            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (asset == null)
                return new { error = $"ScriptableObject not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var type = asset.GetType();
            var field = type.GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            var prop = type.GetProperty(fieldName, BindingFlags.Public | BindingFlags.Instance);

            if (field == null && prop == null)
                return new { error = $"Field/property not found: {fieldName}" };
            if (field == null && !prop.CanWrite)
                return new { error = $"Property '{fieldName}' on {type.Name} is read-only.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "fieldName" };

            WorkflowManager.SnapshotObject(asset);
            Undo.RecordObject(asset, "Set ScriptableObject Field");

            try
            {
                if (field != null)
                {
                    var converted = ComponentSkills.ConvertValue(value, field.FieldType);
                    field.SetValue(asset, converted);
                }
                else if (prop != null && prop.CanWrite)
                {
                    var converted = ComponentSkills.ConvertValue(value, prop.PropertyType);
                    prop.SetValue(asset, converted);
                }

                EditorUtility.SetDirty(asset);
                AssetDatabase.SaveAssets();

                return new { success = true, assetPath, field = fieldName, value };
            }
            catch (Exception ex)
            {
                return new { error = ex.Message };
            }
        }

        internal static object SetFieldsBatch(string assetPath, string fields)
        {
            if (Validate.Required(assetPath, "assetPath") is object pathReq) return pathReq;
            if (Validate.Required(fields, "fields") is object fieldsErr) return fieldsErr;
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (asset == null)
                return new { error = $"ScriptableObject not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            Dictionary<string, string> dict;
            try
            {
                dict = JsonConvert.DeserializeObject<Dictionary<string, string>>(fields ?? string.Empty);
            }
            catch (JsonException ex)
            {
                return new
                {
                    error = $"Invalid value for parameter 'fields': {ex.Message}. Expected a JSON object of fieldName: value strings.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                    parameter = "fields"
                };
            }
            if (dict == null || dict.Count == 0) return new { error = "No fields provided" };

            WorkflowManager.SnapshotObject(asset);
            Undo.RecordObject(asset, "Set SO Batch");
            var type = asset.GetType();
            int set = 0;
            var failures = new List<(string field, string error)>();
            foreach (var kv in dict)
            {
                var field = type.GetField(kv.Key, BindingFlags.Public | BindingFlags.Instance);
                var prop = field == null ? type.GetProperty(kv.Key, BindingFlags.Public | BindingFlags.Instance) : null;
                if (field == null && (prop == null || !prop.CanWrite))
                {
                    failures.Add((kv.Key, "Field/property not found or not writable"));
                    continue;
                }

                try
                {
                    if (field != null)
                        field.SetValue(asset, ComponentSkills.ConvertValue(kv.Value, field.FieldType));
                    else
                        prop.SetValue(asset, ComponentSkills.ConvertValue(kv.Value, prop.PropertyType));
                    set++;
                }
                catch (Exception ex)
                {
                    failures.Add((kv.Key, (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message));
                }
            }
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            return new
            {
                success = failures.Count == 0,
                assetPath,
                fieldsSet = set,
                failed = failures.Count,
                results = failures.Select(f => new { field = f.field, error = f.error }).ToArray()
            };
        }

        private static object SetItemsBatch(string defaultAssetPath, string items)
        {
            return BatchExecutor.Execute<BatchSoSetItem>(items, item =>
            {
                var targetPath = item.assetPath ?? defaultAssetPath;
                if (!string.IsNullOrEmpty(item.fields))
                    return SetFieldsBatch(targetPath, item.fields);
                return SetSingleField(targetPath, item.fieldName, item.value);
            }, item => item.fieldName ?? item.assetPath ?? defaultAssetPath);
        }

        private class BatchSoSetItem
        {
            public string assetPath { get; set; }
            public string fieldName { get; set; }
            public string value { get; set; }
            public string fields { get; set; }
        }

        private static object SetSerializedSingle(string assetPath, string propertyPath, string value, string valueAssetPath, string valueObjectType)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr1) return reqErr1;
            if (Validate.Required(propertyPath, "propertyPath") is object reqErr2) return reqErr2;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset == null)
                return new { error = $"Asset not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var serializedObject = new SerializedObject(asset);
            serializedObject.Update();
            var property = SerializedPropertySkillUtility.FindProperty(serializedObject, propertyPath);
            if (property == null)
            {
                return new
                {
                    error = $"Serialized property not found: {propertyPath}",
                    availableProperties = SerializedPropertySkillUtility.ListProperties(asset, true, 60)
                };
            }

            if (!SerializedPropertySkillUtility.TrySetProperty(
                    property, value, null, 0, null, valueAssetPath, valueObjectType, out var setError, out var setWarning))
            {
                return new { error = setError };
            }

            WorkflowManager.SnapshotObject(asset);
            Undo.RecordObject(asset, "Set SO Serialized Property");
            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();

            var response = new Dictionary<string, object>
            {
                ["success"] = true,
                ["assetPath"] = assetPath,
                ["propertyPath"] = property.propertyPath,
                ["valueSet"] = SerializedPropertySkillUtility.DescribeValue(property)
            };
            if (setWarning != null)
                response["warnings"] = new[] { setWarning };
            return response;
        }

        private static object SetSerializedBatch(string defaultAssetPath, string items)
        {
            return BatchExecutor.Execute<BatchSetSerializedPropertyItem>(items, item =>
            {
                var targetPath = item.assetPath ?? defaultAssetPath;
                var result = SetSerializedSingle(targetPath, item.propertyPath, item.value, item.valueAssetPath, item.valueObjectType);
                if (SkillResultHelper.TryGetError(result, out var error))
                    throw new Exception(error);
                return result;
            }, item => item.propertyPath ?? item.assetPath ?? defaultAssetPath);
        }

        private class BatchSetSerializedPropertyItem
        {
            public string assetPath { get; set; }
            public string propertyPath { get; set; }
            public string value { get; set; }
            public string valueAssetPath { get; set; }
            public string valueObjectType { get; set; }
        }

        #endregion

        #region Action: export_json & import_json

        private static object ExportJson(string assetPath, string savePath)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (asset == null)
                return new { error = $"ScriptableObject not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var json = EditorJsonUtility.ToJson(asset, true);
            if (!string.IsNullOrEmpty(savePath))
            {
                if (Validate.SafePath(savePath, "savePath") is object pathErr) return pathErr;
                var dir = Path.GetDirectoryName(savePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(savePath, json, SkillsCommon.Utf8NoBom);
                return new { success = true, assetPath, path = savePath };
            }
            return new { success = true, assetPath, json };
        }

        private static object ImportJson(string assetPath, string json, string jsonFilePath)
        {
            if (Validate.Required(assetPath, "assetPath") is object reqErr) return reqErr;
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>(assetPath);
            if (asset == null)
                return new { error = $"ScriptableObject not found: {assetPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            var data = json;
            if (string.IsNullOrEmpty(data) && !string.IsNullOrEmpty(jsonFilePath))
            {
                if (Validate.SafePath(jsonFilePath, "jsonFilePath") is object pathErr) return pathErr;
                if (!File.Exists(jsonFilePath)) return new { error = $"JSON file not found: {jsonFilePath}" };
                data = File.ReadAllText(jsonFilePath, System.Text.Encoding.UTF8);
            }
            if (string.IsNullOrEmpty(data)) return new { error = "No JSON data provided" };

            try
            {
                var root = JToken.Parse(data);
                if (!(root is JObject rootObject))
                    return new { error = "JSON root must be an object" };
                if (rootObject.Property("MonoBehaviour") == null)
                    data = new JObject { ["MonoBehaviour"] = rootObject }.ToString();
            }
            catch (Exception ex)
            {
                return new { error = $"Invalid JSON: {ex.Message}" };
            }

            WorkflowManager.SnapshotObject(asset);
            Undo.RecordObject(asset, "Import JSON to SO");
            var before = EditorJsonUtility.ToJson(asset);
            EditorJsonUtility.FromJsonOverwrite(data, asset);
            var changed = !string.Equals(EditorJsonUtility.ToJson(asset), before, StringComparison.Ordinal);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();

            if (!changed)
            {
                return new
                {
                    success = true,
                    assetPath,
                    warning = "No serialized field changed - either the values already match or no field name matched. Compare field names with scriptable_object (action='export_json') output."
                };
            }
            return new { success = true, assetPath };
        }

        #endregion

        #region Helpers

        internal static Type FindScriptableObjectType(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            return SkillsCommon.GetAllLoadedTypes()
                .FirstOrDefault(t =>
                    (string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(t.FullName, name, StringComparison.OrdinalIgnoreCase)) &&
                    t.IsSubclassOf(typeof(ScriptableObject)) &&
                    !t.IsAbstract);
        }

        #endregion
    }
}

// Producer:Betsy
