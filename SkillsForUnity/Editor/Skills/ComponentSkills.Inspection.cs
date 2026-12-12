using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace UnitySkills
{
    public static partial class ComponentSkills
    {
        private static string FormatBatchValue(object value)
        {
            if (value == null) return null;
            if (value is JToken token)
                return token.Type == JTokenType.String ? token.Value<string>() : token.ToString(Formatting.None);
            return SkillParamUtil.FormatScalarR(value);
        }

        private class BatchSetComponentItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
            public string propertyName { get; set; }
            public string propertyPath { get; set; }
            public bool? serialized { get; set; }
            public object value { get; set; }
            public string referencePath { get; set; }
            public string referenceName { get; set; }
            public int referenceInstanceId { get; set; }
            public string referenceEntityId { get; set; }
            public string assetPath { get; set; }
            public string objectType { get; set; }
        }

        public static object ComponentSetProperty(
            string name = null, int instanceId = 0, string path = null,
            string componentType = null, string propertyName = null, string value = null,
            string referencePath = null, string referenceName = null,
            string assetPath = null, string entityId = null, string referenceEntityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object typeErr) return typeErr;
            if (Validate.Required(propertyName, "propertyName") is object propErr) return propErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null)
                return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null)
                return new { error = $"Component not found: {componentType}" };

            var (prop, field) = FindMember(type, propertyName);

            if (prop == null && field == null)
                return new
                {
                    error = $"Property/field not found: {propertyName}",
                    availableProperties = GetAvailableProperties(type)
                };

            WorkflowManager.SnapshotObject(comp);
            Undo.RecordObject(comp, "Set Property");

            try
            {
                var targetType = prop?.PropertyType ?? field.FieldType;
                object converted;

                // Project asset reference (ScriptableObject, Prefab, Material, Texture, etc.).
                if (!string.IsNullOrEmpty(assetPath))
                {
                    converted = ResolveAssetReference(targetType, assetPath);
                    if (converted == null)
                        return new { error = $"Asset not found or type mismatch: '{assetPath}' (expected {targetType.Name})" };
                }
                // In-scene reference (Transform / GameObject / Component).
                else if (!string.IsNullOrEmpty(referencePath) || !string.IsNullOrEmpty(referenceName) || UnityObjectIdUtility.IsGivenEntityId(referenceEntityId))
                {
                    converted = ResolveReference(targetType, referencePath, referenceName, referenceEntityId);
                    if (converted == null)
                        return new { error = $"Could not resolve reference for {propertyName}. Target: path='{referencePath}', name='{referenceName}', entityId='{referenceEntityId}'" };
                }
                else
                {
                    converted = ConvertValue(value, targetType);
                }

                bool viaProperty = prop != null && prop.CanWrite;
                if (viaProperty)
                    prop.SetValue(comp, converted);
                else if (field != null)
                    field.SetValue(comp, converted);
                else
                    return new { error = $"Property {propertyName} is read-only" };

                EditorUtility.SetDirty(comp);

                var stored = ReadStoredValue(comp, viaProperty ? prop : null, viaProperty ? null : field, converted);
                var response = new Dictionary<string, object>
                {
                    ["success"] = true,
                    ["gameObject"] = go.name,
                    ["component"] = type.Name,
                    ["property"] = viaProperty ? prop.Name : field.Name,
                    ["valueSet"] = stored.valueSet,
                };
                if (stored.valueRequested != null)
                    response["valueRequested"] = stored.valueRequested;
                if (!stored.readBack)
                    response["readBack"] = false;
                response["valueType"] = targetType.Name;
                response["fullTypeName"] = type.FullName;
                return response;
            }
            catch (PropertyValueException ex)
            {
                // This is "the value was rejected", not "the skill is broken": declare an explicit error code
                // so the router sends back "fix the value and retry" instead of SKILL_ERROR + abort.
                return new
                {
                    error = ex.Message,
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "value",
                };
            }
            catch (Exception ex)
            {
                return new { error = ex.Message };
            }
        }

        public static object ComponentSetPropertyBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetPropertyItem>(items, item =>
            {
                if (Validate.Required(item.componentType, "componentType") is object typeErr) return typeErr;
                if (Validate.Required(item.propertyName, "propertyName") is object propErr) return propErr;

                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var type = FindComponentType(item.componentType);
                if (type == null)
                    return new { error = $"Component type not found: {item.componentType}" };

                var comp = go.GetComponent(type);
                if (comp == null)
                    return new { error = $"Component not found: {item.componentType}", target = go.name };

                var (prop, field) = FindMember(type, item.propertyName);

                if (prop == null && field == null)
                    return new { error = $"Property/field not found: {item.propertyName}" };

                WorkflowManager.SnapshotObject(comp);
                Undo.RecordObject(comp, "Batch Set Property");

                var targetType = prop?.PropertyType ?? field.FieldType;
                object converted;

                if (!string.IsNullOrEmpty(item.assetPath))
                {
                    converted = ResolveAssetReference(targetType, item.assetPath);
                    if (converted == null)
                        return new { error = $"Asset not found or type mismatch: '{item.assetPath}' (expected {targetType.Name})" };
                }
                else if (!string.IsNullOrEmpty(item.referencePath) || !string.IsNullOrEmpty(item.referenceName) || UnityObjectIdUtility.IsGivenEntityId(item.referenceEntityId))
                {
                    converted = ResolveReference(targetType, item.referencePath, item.referenceName, item.referenceEntityId);
                    if (converted == null)
                        return new { error = $"Reference resolution failed for {item.propertyName}" };
                }
                else
                {
                    converted = ConvertValue(FormatBatchValue(item.value), targetType);
                }

                bool viaProperty = prop != null && prop.CanWrite;
                if (viaProperty)
                    prop.SetValue(comp, converted);
                else if (field != null)
                    field.SetValue(comp, converted);
                else
                    return new { error = $"Property {item.propertyName} is read-only" };

                EditorUtility.SetDirty(comp);

                var stored = ReadStoredValue(comp, viaProperty ? prop : null, viaProperty ? null : field, converted);
                var itemResult = new Dictionary<string, object>
                {
                    ["target"] = go.name,
                    ["success"] = true,
                    ["property"] = viaProperty ? prop.Name : field.Name,
                    ["valueSet"] = stored.valueSet,
                };
                if (stored.valueRequested != null)
                    itemResult["valueRequested"] = stored.valueRequested;
                if (!stored.readBack)
                    itemResult["readBack"] = false;
                itemResult["valueType"] = targetType.Name;
                itemResult["component"] = type.Name;
                return itemResult;
            }, item => item.name ?? item.path ?? item.entityId, atomic: true);
        }

        public static object ComponentGetSerializedProperties(
            string name = null, int instanceId = 0, string path = null,
            string componentType = null, bool includeChildren = true,
            int limit = 200, bool includeHidden = false, string entityId = null) =>
            ComponentGetSerializedProperties(name, instanceId, path, componentType, includeChildren, limit, includeHidden, entityId, null);

        private static object ComponentGetSerializedProperties(string name, int instanceId, string path, string componentType,
            bool? includeChildren, int limit, bool includeHidden, string entityId, string propertyPath)
        {
            if (Validate.Required(componentType, "componentType") is object reqErr) return reqErr;
            if (propertyPath != null && Validate.Required(propertyPath.Trim(), "propertyPath") is object selectorErr) return selectorErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null) return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null) return new { error = $"Component not found: {componentType}" };

            var properties = propertyPath == null
                ? SerializedPropertySkillUtility.ListProperties(comp, includeChildren ?? true, limit, includeHidden)
                : SerializedPropertySkillUtility.ReadProperties(comp, propertyPath, includeChildren == true, limit, includeHidden);
            if (properties == null)
            {
                int arrayIndex = propertyPath.LastIndexOf(".Array.data[", StringComparison.Ordinal);
                string hint = arrayIndex >= 0
                    ? $"Read {propertyPath.Substring(0, arrayIndex)}.Array.size and check the element index and path."
                    : "Get the Inspector paths with serialized:true and no propertyPath.";
                if (!includeHidden)
                    hint += " Set includeHidden:true to read a hidden Inspector field.";
                return MissingReadMember($"Serialized property not found: {propertyPath}", hint);
            }

            return new
            {
                success = true,
                gameObject = go.name,
                component = componentType,
                fullTypeName = type.FullName,
                properties
            };
        }

        public static object ComponentSetSerializedProperty(
            string name = null, int instanceId = 0, string path = null,
            string componentType = null, string propertyPath = null, string value = null,
            string referenceName = null, int referenceInstanceId = 0, string referencePath = null,
            string assetPath = null, string objectType = null, string entityId = null, string referenceEntityId = null)
        {
            if (Validate.Required(componentType, "componentType") is object reqErr1) return reqErr1;
            if (Validate.Required(propertyPath, "propertyPath") is object reqErr2) return reqErr2;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null) return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null) return new { error = $"Component not found: {componentType}" };

            var serializedObject = new SerializedObject(comp);
            serializedObject.Update();
            var property = SerializedPropertySkillUtility.FindProperty(serializedObject, propertyPath);
            if (property == null)
            {
                return new
                {
                    error = $"Serialized property not found: {propertyPath}",
                    availableProperties = SerializedPropertySkillUtility.ListProperties(comp, true, 60)
                };
            }

            // Only the SerializedObject copy changes here, so a rejected value leaves the component and its history untouched.
            if (!SerializedPropertySkillUtility.TrySetProperty(
                    property, value, referenceName, referenceInstanceId, referencePath, assetPath, objectType, out var setError, out var setWarning,
                    referenceEntityId))
            {
                return new { error = setError };
            }

            WorkflowManager.SnapshotObject(comp);
            Undo.RecordObject(comp, "Set Serialized Property");
            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(comp);

            // Re-read after applying: OnValidate and native setters may adjust what was written.
            serializedObject.Update();
            var stored = SerializedPropertySkillUtility.FindProperty(serializedObject, property.propertyPath) ?? property;

            var response = new Dictionary<string, object>
            {
                ["success"] = true,
                ["gameObject"] = go.name,
                ["component"] = componentType,
                ["propertyPath"] = property.propertyPath,
                ["valueSet"] = SerializedPropertySkillUtility.DescribeValue(stored)
            };
            if (setWarning != null)
                response["warnings"] = new[] { setWarning };
            return response;
        }

        public static object ComponentSetSerializedPropertyBatch(string items)
        {
            return BatchExecutor.Execute<BatchSetSerializedPropertyItem>(items, item =>
            {
                var result = ComponentSetSerializedProperty(
                    item.name, item.instanceId, item.path,
                    item.componentType, item.propertyPath, item.value,
                    item.referenceName, item.referenceInstanceId, item.referencePath,
                    item.assetPath, item.objectType, entityId: item.entityId, referenceEntityId: item.referenceEntityId);
                if (SkillResultHelper.TryGetError(result, out var error))
                    return new { error = error, target = item.name ?? item.path ?? item.entityId };
                return result;
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchSetPropertyItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
            public string propertyName { get; set; }
            public object value { get; set; }
            public string referencePath { get; set; }
            public string referenceName { get; set; }
            public string referenceEntityId { get; set; }
            public string assetPath { get; set; }
        }

        private class BatchSetSerializedPropertyItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string componentType { get; set; }
            public string propertyPath { get; set; }
            public string value { get; set; }
            public string referenceName { get; set; }
            public string referenceEntityId { get; set; }
            public int referenceInstanceId { get; set; }
            public string referencePath { get; set; }
            public string assetPath { get; set; }
            public string objectType { get; set; }
        }

        public static object ComponentGetMethods(string componentType, bool isStatic = false, bool includePrivate = true, string methodName = null, string assembly = null)
        {
            return ComponentInvocationService.GetMethods(componentType, isStatic, includePrivate, methodName, assembly);
        }

        public static object ComponentGetMethodsBatch(string items)
        {
            return BatchExecutor.Execute<MethodDiscoveryItem>(items, item => ComponentGetMethods(item.componentType, item.isStatic, item.includePrivate, item.methodName, item.assembly), item => item.componentType);
        }

        private sealed class MethodDiscoveryItem
        {
            public string componentType, methodName, assembly;
            public bool isStatic;
            public bool includePrivate = true;
        }

        public static object ComponentInvokeMethod(string componentType, string methodName, string name = null, int instanceId = 0,
            string path = null, int componentIndex = 0, bool isStatic = false, string parameterTypes = null,
            string genericTypeArguments = null, string arguments = null,
            string executionMode = "play", int timeoutSeconds = 30, string assembly = null, string entityId = null)
        {
            return ComponentInvocationService.Start(new ComponentInvocationService.Request
            {
                componentType = componentType,
                methodName = methodName,
                name = name,
                instanceId = instanceId,
                path = path,
                entityId = entityId,
                componentIndex = componentIndex,
                isStatic = isStatic,
                parameterTypes = parameterTypes,
                genericTypeArguments = genericTypeArguments,
                arguments = arguments,
                executionMode = executionMode,
                timeoutSeconds = timeoutSeconds,
                assembly = assembly
            });
        }

        public static object ComponentInvokeMethodBatch(string items)
        {
            return BatchExecutor.Execute<ComponentInvocationService.Request>(items, ComponentInvocationService.Start, item => item.componentType + "." + item.methodName, atomic: false);
        }

        public static object ComponentGetProperties(string name = null, int instanceId = 0, string path = null,
            string componentType = null, bool includePrivate = false, string entityId = null) =>
            ComponentGetProperties(name, instanceId, path, componentType, includePrivate, entityId, null);

        private static object ComponentGetProperties(string name, int instanceId, string path, string componentType,
            bool includePrivate, string entityId, string propertyName)
        {
            if (Validate.Required(componentType, "componentType") is object err) return err;
            if (propertyName != null && Validate.Required(propertyName.Trim(), "propertyName") is object selectorErr) return selectorErr;

            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var type = FindComponentType(componentType);
            if (type == null)
                return new { error = $"Component type not found: {componentType}" };

            var comp = go.GetComponent(type);
            if (comp == null)
                return new { error = $"Component not found: {componentType}" };

            var bindingFlags = BindingFlags.Public | BindingFlags.Instance;
            if (includePrivate)
                bindingFlags |= BindingFlags.NonPublic;

            var properties = type.GetProperties(bindingFlags).Where(p => p.CanRead && !p.GetIndexParameters().Any());
            IEnumerable<FieldInfo> fields = type.GetFields(bindingFlags);
            if (propertyName != null)
            {
                var members = properties.Cast<MemberInfo>().Concat(fields);
                var selected = members.FirstOrDefault(m => m.Name == propertyName) ??
                    members.FirstOrDefault(m => m.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase));
                if (selected == null)
                {
                    string hint = includePrivate
                        ? "Check the C# member name or use propertyPath for an Inspector field."
                        : "propertyName reads public C# members. Use propertyPath for an Inspector field, including private [SerializeField] fields, or includePrivate:true for non-public C# members.";
                    return MissingReadMember($"Property/field not found: {propertyName}", hint);
                }
                properties = selected is PropertyInfo property ? new[] { property } : Array.Empty<PropertyInfo>();
                fields = selected is FieldInfo field ? new[] { field } : Array.Empty<FieldInfo>();
            }

            var props = properties
                .Select(p =>
                {
                    try
                    {
                        var val = ReadPropertyValueSafely(comp, p);
                        return new
                        {
                            name = p.Name,
                            type = p.PropertyType.Name,
                            fullType = p.PropertyType.FullName,
                            value = FormatValue(val),
                            canWrite = p.CanWrite
                        };
                    }
                    catch { return new { name = p.Name, type = p.PropertyType.Name, fullType = p.PropertyType.FullName, value = "(error reading)", canWrite = p.CanWrite }; }
                })
                .ToArray();

            var fieldValues = fields
                .Select(f =>
                {
                    try
                    {
                        var val = f.GetValue(comp);
                        return new
                        {
                            name = f.Name,
                            type = f.FieldType.Name,
                            fullType = f.FieldType.FullName,
                            value = FormatValue(val),
                            isSerializable = f.IsPublic || f.GetCustomAttribute<SerializeField>() != null
                        };
                    }
                    catch { return new { name = f.Name, type = f.FieldType.Name, fullType = f.FieldType.FullName, value = "(error reading)", isSerializable = false }; }
                })
                .ToArray();

            return new
            {
                gameObject = go.name,
                component = componentType,
                fullTypeName = type.FullName,
                properties = props,
                fields = fieldValues
            };
        }

        private static JObject MissingReadMember(string message, string hint)
        {
            return JObject.Parse(SkillErrorResponse.Build(SkillErrorCode.SemanticInvalid, message, "component",
                suggestedFixes: new[] { new SuggestedFix { action = "fix_param", skill = "component", reason = hint } },
                relatedSkills: new[] { "component" }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));
        }

        private static object ReadPropertyValueSafely(Component comp, PropertyInfo property)
        {
            // These getters instantiate a private copy in edit mode (and leak it), so read the shared asset instead.
            if (comp is Renderer renderer)
            {
                if (property.Name == "material")
                    return renderer.sharedMaterial;
                if (property.Name == "materials")
                    return renderer.sharedMaterials;
            }
            else if (comp is MeshFilter meshFilter && property.Name == "mesh")
                return meshFilter.sharedMesh;
            else if (comp is Collider collider && property.Name == "material")
                return collider.sharedMaterial;

            return property.GetValue(comp);
        }

        /// <summary>
        /// Reads back the member just written — setters clamp, normalise or wrap what they are given (spotAngle clamps,
        /// localEulerAngles wraps into [0,360)), so echoing the request could report a value the component never stored.
        /// valueRequested is non-null only when the two differ; readBack is false for a write-only member, whose valueSet
        /// then falls back to the converted request.
        /// </summary>
        private static (string valueSet, string valueRequested, bool readBack) ReadStoredValue(Component comp, PropertyInfo prop, FieldInfo field, object requested)
        {
            var requestedText = FormatValue(requested);
            try
            {
                object stored;
                if (prop != null && prop.CanRead)
                    stored = ReadPropertyValueSafely(comp, prop);
                else if (field != null)
                    stored = field.GetValue(comp);
                else
                    return (requestedText, null, false);

                var storedText = FormatValue(stored);
                return (storedText, string.Equals(storedText, requestedText, StringComparison.Ordinal) ? null : requestedText, true);
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Read-back of {comp.GetType().Name}.{prop?.Name ?? field?.Name} failed: {ex.Message}");
                return (requestedText, null, false);
            }
        }
    }
}

// Producer:Betsy
