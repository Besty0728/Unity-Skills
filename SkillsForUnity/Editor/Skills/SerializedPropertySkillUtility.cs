using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    internal static partial class SerializedPropertySkillUtility
    {
        // A miss scans every loaded type, over a second per call on Unity 6; loaded types only change with a domain
        // reload, which also resets this cache, so misses are cached too.
        private static readonly Dictionary<string, Type> _unityObjectTypes = new Dictionary<string, Type>(StringComparer.Ordinal);

        public static SerializedProperty FindProperty(SerializedObject serializedObject, string propertyPath)
        {
            if (serializedObject == null || string.IsNullOrWhiteSpace(propertyPath))
            {
                return null;
            }

            var property = serializedObject.FindProperty(propertyPath);
            if (property != null) return property;

            var mName = "m_" + char.ToUpperInvariant(propertyPath[0]) + propertyPath.Substring(1);
            property = serializedObject.FindProperty(mName);
            if (property != null) return property;

            property = serializedObject.FindProperty("_" + propertyPath);
            if (property != null) return property;

            return serializedObject.FindProperty("m_" + propertyPath);
        }

        /// <summary>The [SkillParam] note of every serialized-property reader's includeHidden parameter.</summary>
        internal const string IncludeHiddenNote =
            "false (default) lists what the Inspector shows. true also lists fields it hides, e.g. HingeJoint m_ConnectedBody, [HideInInspector] members and Unity's m_ObjectHideFlags / m_PrefabInstance bookkeeping, which count toward limit.";

        /// <summary>
        /// Lists the target's serialized properties. <paramref name="includeHidden"/> walks with Next instead of
        /// NextVisible, so fields the Inspector hides (HingeJoint.m_ConnectedBody, [HideInInspector] members, Unity's
        /// own m_ObjectHideFlags / m_PrefabInstance bookkeeping) are listed too and count toward <paramref name="limit"/>.
        /// An ObjectReference entry carries <c>referenceState</c>; other entries carry no such key.
        /// </summary>
        public static object[] ListProperties(UnityEngine.Object target, bool includeChildren = true, int limit = 200, bool includeHidden = false)
        {
            using var serializedObject = new SerializedObject(target);
            serializedObject.Update();

            using var iterator = serializedObject.GetIterator();
            return DescribeProperties(iterator, includeChildren, limit, includeHidden);
        }

        internal static object[] ReadProperties(UnityEngine.Object target, string propertyPath, bool includeChildren, int limit, bool includeHidden)
        {
            using var serializedObject = new SerializedObject(target);
            serializedObject.Update();
            using var property = FindProperty(serializedObject, propertyPath);
            if (property == null) return null;

            // FindProperty also returns hidden fields. Use the same visibility rules as the list and skip unrelated subtrees.
            string resolvedPath = property.propertyPath;
            using var iterator = serializedObject.GetIterator();
            bool enterChildren = true;
            while (includeHidden ? iterator.Next(enterChildren) : iterator.NextVisible(enterChildren))
            {
                string path = iterator.propertyPath;
                if (path == resolvedPath)
                    return DescribeProperties(iterator, includeChildren, limit, includeHidden, resolvedPath);
                enterChildren = resolvedPath.StartsWith(path + ".", StringComparison.Ordinal) &&
                    !(includeHidden && IsLeafValue(iterator));
            }
            return null;
        }

        private static object[] DescribeProperties(SerializedProperty iterator, bool includeChildren, int limit, bool includeHidden, string rootPath = null)
        {
            int maxEntries = Math.Max(1, limit);
            if (rootPath != null && (!includeChildren || maxEntries == 1 || (includeHidden && IsLeafValue(iterator))))
                return new[] { DescribeProperty(iterator) };

            var results = new List<object>();
            string descendantPrefix = null;
            if (rootPath != null)
            {
                results.Add(DescribeProperty(iterator));
                descendantPrefix = rootPath + ".";
            }

            bool enterChildren = true;
            while (results.Count < maxEntries && (includeHidden ? iterator.Next(enterChildren) : iterator.NextVisible(enterChildren)))
            {
                if (descendantPrefix != null && !iterator.propertyPath.StartsWith(descendantPrefix, StringComparison.Ordinal))
                    break;

                // Next can enter a string's character array and an object reference's m_FileID / m_PathID.
                enterChildren = includeChildren && !(includeHidden && IsLeafValue(iterator));
                results.Add(DescribeProperty(iterator));
            }

            return results.ToArray();
        }

        private static object DescribeProperty(SerializedProperty property)
        {
            if (property.propertyType == SerializedPropertyType.ObjectReference)
            {
                return new
                {
                    propertyPath = property.propertyPath,
                    name = property.name,
                    displayName = property.displayName,
                    propertyType = property.propertyType.ToString(),
                    type = property.type,
                    isArray = property.isArray,
                    editable = property.editable,
                    value = DescribeValue(property),
                    referenceState = DescribeReferenceState(property)
                };
            }
            return new
            {
                propertyPath = property.propertyPath,
                name = property.name,
                displayName = property.displayName,
                propertyType = property.propertyType.ToString(),
                type = property.type,
                isArray = property.isArray,
                editable = property.editable,
                value = DescribeValue(property)
            };
        }

        private static bool IsLeafValue(SerializedProperty property) =>
            property.propertyType == SerializedPropertyType.String || property.propertyType == SerializedPropertyType.ObjectReference;

        /// <summary>
        /// What an ObjectReference property holds, which its <c>"null"</c> value cannot say: <c>none</c> (never assigned or
        /// cleared), <c>missing</c> (assigned, but the target was destroyed or its asset deleted) or <c>assigned</c>.
        /// Null for any other property type.
        /// </summary>
        public static string DescribeReferenceState(SerializedProperty property)
        {
            if (property == null || property.propertyType != SerializedPropertyType.ObjectReference)
                return null;
            if (property.objectReferenceValue != null)
                return "assigned";
            return UnityObjectIdUtility.HasMissingObjectReference(property) ? "missing" : "none";
        }

        public static bool TrySetProperty(
            SerializedProperty property,
            string value,
            string referenceName,
            int referenceInstanceId,
            string referencePath,
            string assetPath,
            string objectType,
            out string error) =>
            TrySetProperty(property, value, referenceName, referenceInstanceId, referencePath, assetPath, objectType, out error, out _);

        /// <summary>
        /// Writes <paramref name="value"/> into the SerializedObject copy (nothing reaches the target until the
        /// caller applies it). <paramref name="warning"/> is non-null when the write succeeded but may not mean what
        /// the caller intended, e.g. an enum number taken as a member index. An object reference is located by
        /// <paramref name="referenceEntityId"/>, instance id, path or name, as <see cref="TryResolveObjectReference"/> orders them.
        /// </summary>
        public static bool TrySetProperty(
            SerializedProperty property,
            string value,
            string referenceName,
            int referenceInstanceId,
            string referencePath,
            string assetPath,
            string objectType,
            out string error,
            out string warning,
            string referenceEntityId = null)
        {
            error = null;
            warning = null;
            if (property == null)
            {
                error = "SerializedProperty is null";
                return false;
            }

            if (!property.editable)
            {
                error = $"Property '{property.propertyPath}' is not editable";
                return false;
            }

            try
            {
                switch (property.propertyType)
                {
                    case SerializedPropertyType.Integer:
                    case SerializedPropertyType.ArraySize:
                        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longValue))
                        {
                            property.longValue = longValue;
                            return true;
                        }
                        error = $"Expected integer value for '{property.propertyPath}'";
                        return false;

                    case SerializedPropertyType.LayerMask:
                        if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mask))
                        {
                            property.longValue = mask;
                            return true;
                        }
                        var layer = string.IsNullOrEmpty(value) ? -1 : LayerMask.NameToLayer(value);
                        if (layer >= 0)
                        {
                            property.intValue = 1 << layer;
                            return true;
                        }
                        error = $"Expected a numeric mask or an existing Unity layer name for '{property.propertyPath}': '{value}'";
                        return false;

                    case SerializedPropertyType.Boolean:
                        if (IsTypeDefaultText(value))
                        {
                            property.boolValue = false;
                            return true;
                        }
                        if (SkillParamUtil.TryParseBoolText(value, out var boolValue))
                        {
                            property.boolValue = boolValue;
                            return true;
                        }
                        error = $"Invalid value '{value}' for Boolean property '{property.propertyPath}'. Valid values: true, false, 1, 0, yes, no, on, off.";
                        return false;

                    case SerializedPropertyType.Float:
                        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleValue))
                        {
                            property.doubleValue = doubleValue;
                            return true;
                        }
                        error = $"Expected float value for '{property.propertyPath}'";
                        return false;

                    case SerializedPropertyType.String:
                        property.stringValue = value ?? string.Empty;
                        return true;

                    case SerializedPropertyType.Color:
                        property.colorValue = (Color)ComponentSkills.ConvertValue(value, typeof(Color));
                        return true;

                    case SerializedPropertyType.ObjectReference:
                        if (string.IsNullOrWhiteSpace(assetPath) &&
                            string.IsNullOrWhiteSpace(referenceName) &&
                            referenceInstanceId == 0 &&
                            string.IsNullOrWhiteSpace(referencePath) &&
                            !UnityObjectIdUtility.IsGivenEntityId(referenceEntityId) &&
                            (value == null || string.Equals(value, "null", StringComparison.OrdinalIgnoreCase)))
                        {
                            property.objectReferenceValue = null;
                            return true;
                        }

                        if (!TryResolveObjectReference(referenceName, referenceInstanceId, referencePath, assetPath, objectType, out var objectValue, out error, referenceEntityId))
                        {
                            return false;
                        }
                        property.objectReferenceValue = objectValue;
                        return true;

                    case SerializedPropertyType.Enum:
                        return TrySetEnum(property, value, out error, out warning);

                    case SerializedPropertyType.Vector2:
                        property.vector2Value = (Vector2)ComponentSkills.ConvertValue(value, typeof(Vector2));
                        return true;

                    case SerializedPropertyType.Vector3:
                        property.vector3Value = (Vector3)ComponentSkills.ConvertValue(value, typeof(Vector3));
                        return true;

                    case SerializedPropertyType.Vector4:
                        property.vector4Value = (Vector4)ComponentSkills.ConvertValue(value, typeof(Vector4));
                        return true;

                    case SerializedPropertyType.Rect:
                        property.rectValue = (Rect)ComponentSkills.ConvertValue(value, typeof(Rect));
                        return true;

                    case SerializedPropertyType.Bounds:
                        property.boundsValue = (Bounds)ComponentSkills.ConvertValue(value, typeof(Bounds));
                        return true;

                    case SerializedPropertyType.Quaternion:
                        property.quaternionValue = (Quaternion)ComponentSkills.ConvertValue(value, typeof(Quaternion));
                        return true;

                    case SerializedPropertyType.Vector2Int:
                        property.vector2IntValue = (Vector2Int)ComponentSkills.ConvertValue(value, typeof(Vector2Int));
                        return true;

                    case SerializedPropertyType.Vector3Int:
                        property.vector3IntValue = (Vector3Int)ComponentSkills.ConvertValue(value, typeof(Vector3Int));
                        return true;

                    case SerializedPropertyType.RectInt:
                        return TrySetRectInt(property, value, out error);

                    case SerializedPropertyType.BoundsInt:
                        return TrySetBoundsInt(property, value, out error);

                    case SerializedPropertyType.Character:
                        if (string.IsNullOrEmpty(value))
                        {
                            property.intValue = 0;
                        }
                        else
                        {
                            property.intValue = value[0];
                        }
                        return true;

                    case SerializedPropertyType.Gradient:
                        return TrySetGradient(property, value, out error);

                    case SerializedPropertyType.AnimationCurve:
                        return TrySetAnimationCurve(property, value, out error);

                    default:
                        error = $"Unsupported SerializedPropertyType '{property.propertyType}' for '{property.propertyPath}'";
                        return false;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Resolves an object reference to write: an asset by <paramref name="assetPath"/>, otherwise the object
        /// <see cref="TryFindObject"/> locates. A component's id binds that exact component when <paramref name="objectType"/>
        /// names its type or a base type, and an id may name an asset or any other object, which is the reference as it is.
        /// </summary>
        public static bool TryResolveObjectReference(
            string referenceName,
            int referenceInstanceId,
            string referencePath,
            string assetPath,
            string objectType,
            out UnityEngine.Object result,
            out string error,
            string referenceEntityId = null)
        {
            var resolved = TryResolveObjectReferenceDetailed(
                referenceName, referenceInstanceId, referencePath, assetPath, objectType, referenceEntityId, out result, out var detail);
            error = null;
            if (!resolved)
                error = SkillResultHelper.TryGetError(detail, out var text) ? text : "Object reference could not be resolved";
            return resolved;
        }

        /// <summary>
        /// <see cref="TryResolveObjectReference"/> with the failure as a ready-to-return skill result, so an ambiguous name
        /// keeps its candidate list.
        /// </summary>
        internal static bool TryResolveObjectReferenceDetailed(
            string referenceName,
            int referenceInstanceId,
            string referencePath,
            string assetPath,
            string objectType,
            string referenceEntityId,
            out UnityEngine.Object result,
            out object error)
        {
            result = null;
            error = null;

            if (!string.IsNullOrWhiteSpace(assetPath))
            {
                var assetType = ResolveUnityObjectType(objectType) ?? typeof(UnityEngine.Object);
                result = AssetDatabase.LoadAssetAtPath(assetPath, assetType);
                if (result == null)
                {
                    result = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
                }

                if (result == null)
                {
                    error = new { error = $"Asset not found: {assetPath}" };
                    return false;
                }

                if (assetType != typeof(UnityEngine.Object) && !assetType.IsAssignableFrom(result.GetType()))
                {
                    error = new { error = $"Asset '{assetPath}' is {result.GetType().Name}, expected {assetType.Name}" };
                    result = null;
                    return false;
                }

                return true;
            }

            if (string.IsNullOrWhiteSpace(referenceEntityId) && referenceInstanceId == 0 &&
                string.IsNullOrWhiteSpace(referencePath) && string.IsNullOrWhiteSpace(referenceName))
            {
                error = new { error = "Scene reference not found: pass one of entityId, instanceId, path or name" };
                return false;
            }

            if (!TryFindObject(referenceName, referenceInstanceId, referenceEntityId, referencePath, "Scene reference", out var found, out error))
                return false;

            var named = found as Component;
            var go = found as GameObject ?? named?.gameObject;
            if (go == null)
            {
                // An id named an asset or another object outside the scene: it is the reference as it is, if the bound type accepts it.
                var boundType = ResolveUnityObjectType(objectType) ?? typeof(UnityEngine.Object);
                if (!boundType.IsAssignableFrom(found.GetType()))
                {
                    error = new { error = $"'{found.name}' is a {found.GetType().Name}, expected {boundType.Name}" };
                    return false;
                }

                result = found;
                return true;
            }

            if (string.IsNullOrWhiteSpace(objectType) ||
                string.Equals(objectType, "GameObject", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(objectType, "UnityEngine.GameObject", StringComparison.OrdinalIgnoreCase))
            {
                result = go;
                return true;
            }

            Type wanted;
            if (string.Equals(objectType, "Transform", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(objectType, "UnityEngine.Transform", StringComparison.OrdinalIgnoreCase))
            {
                wanted = typeof(Transform);
            }
            else if (string.Equals(objectType, "RectTransform", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(objectType, "UnityEngine.RectTransform", StringComparison.OrdinalIgnoreCase))
            {
                wanted = typeof(RectTransform);
            }
            else
            {
                wanted = ComponentSkills.FindComponentType(objectType);
                if (wanted == null)
                {
                    error = new { error = $"Unity Object type not found: {objectType}" };
                    return false;
                }
            }

            // A component's own id names that component, even when its GameObject carries several of the type.
            result = named != null && wanted.IsAssignableFrom(named.GetType()) ? named : go.GetComponent(wanted);
            if (result == null)
            {
                error = new { error = $"Component '{objectType}' not found on '{go.name}'" };
                return false;
            }

            return true;
        }

        /// <summary>
        /// Finds the object a reference names. One locator decides, in this order: entityId, instance id, path, name. The
        /// first one given is never replaced by a lower one, so a stale id or a mistyped path is an error and cannot land on
        /// a same-name object. An id may name a GameObject, a component or an asset; a path or a name names a GameObject,
        /// and an ambiguous name is reported with its candidates, as <see cref="GameObjectFinder.FindOrError"/> does.
        /// <paramref name="error"/> is a ready-to-return skill result.
        /// </summary>
        internal static bool TryFindObject(string name, int instanceId, string entityId, string path, string what,
            out UnityEngine.Object found, out object error)
        {
            found = null;
            error = null;

            if (!string.IsNullOrWhiteSpace(entityId))
            {
                found = UnityObjectIdUtility.EntityIdToObject(entityId);
                if (found == null)
                {
                    error = NotFoundError($"{what} not found for entityId {entityId.Trim()}");
                    return false;
                }

                return true;
            }

            if (instanceId != 0)
            {
                found = UnityObjectIdUtility.ObjectIdToObject(instanceId);
                if (found == null)
                {
                    error = NotFoundError($"{what} not found for instanceId {instanceId}"
#if UNITY_6000_4_OR_NEWER
                        + " (this Unity version has no legacy instance ids: pass the entityId)"
#endif
                    );
                    return false;
                }

                return true;
            }

            var (go, findError) = !string.IsNullOrWhiteSpace(path)
                ? GameObjectFinder.FindOrError(path: path)
                : GameObjectFinder.FindOrError(name: name);
            if (findError != null)
            {
                error = findError;
                return false;
            }

            found = go;
            return true;
        }

        private static object NotFoundError(string message) => new
        {
            error = message,
            errorCode = SkillErrorCode.TargetNotFound.ToWireString(),
            retryStrategy = SkillErrorResponse.RetryFindAndRetry,
            relatedSkills = new[] { "gameobject", "scene:get_hierarchy" },
            suggestedFixes = new[] { new SuggestedFix { action = "find_target", skill = "gameobject", args = new { action = "find" }, reason = "Locate the target GameObject before retrying." } }
        };
    }
}

// Producer:Betsy
