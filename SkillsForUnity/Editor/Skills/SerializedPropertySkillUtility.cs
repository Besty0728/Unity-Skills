using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace UnitySkills
{
    internal static class SerializedPropertySkillUtility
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

        public static List<object> CompareSerializedProperties(UnityEngine.Object source, UnityEngine.Object target, int limit = 50)
        {
            var sourceValues = SnapshotComparableProperties(source);
            var targetValues = SnapshotComparableProperties(target);
            var mismatches = new List<object>();

            foreach (var entry in sourceValues)
            {
                if (!targetValues.TryGetValue(entry.Key, out var targetValue))
                {
                    mismatches.Add(new { propertyPath = entry.Key, source = entry.Value, target = "(missing)" });
                    continue;
                }

                if (!string.Equals(entry.Value, targetValue, StringComparison.Ordinal))
                {
                    mismatches.Add(new { propertyPath = entry.Key, source = entry.Value, target = targetValue });
                }

                if (mismatches.Count >= limit)
                {
                    break;
                }
            }

            return mismatches;
        }

        public static string DescribeValue(SerializedProperty property)
        {
            if (property == null) return null;

            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.LayerMask:
                case SerializedPropertyType.ArraySize:
                    return property.longValue.ToString(CultureInfo.InvariantCulture);
                case SerializedPropertyType.Boolean:
                    return property.boolValue.ToString();
                case SerializedPropertyType.Float:
                    return property.doubleValue.ToString("G9", CultureInfo.InvariantCulture);
                case SerializedPropertyType.String:
                    return property.stringValue;
                case SerializedPropertyType.Color:
                    var c = property.colorValue;
                    return Join(c.r, c.g, c.b, c.a);
                case SerializedPropertyType.ObjectReference:
                    return property.objectReferenceValue == null
                        ? "null"
                        : $"{UnityObjectIdUtility.GetEntityId(property.objectReferenceValue)}:{property.objectReferenceValue.GetType().FullName}:{property.objectReferenceValue.name}";
                case SerializedPropertyType.Enum:
                    // A combined [Flags] mask leaves enumValueIndex at -1; fall back to the raw bitmask.
                    return property.enumValueIndex >= 0
                        ? property.enumValueIndex.ToString(CultureInfo.InvariantCulture)
                        : $"flags:{property.intValue.ToString(CultureInfo.InvariantCulture)}";
                case SerializedPropertyType.Vector2:
                    return Format(property.vector2Value);
                case SerializedPropertyType.Vector3:
                    return Format(property.vector3Value);
                case SerializedPropertyType.Vector4:
                    return Format(property.vector4Value);
                case SerializedPropertyType.Rect:
                    return Format(property.rectValue);
                case SerializedPropertyType.Bounds:
                    return Format(property.boundsValue);
                case SerializedPropertyType.Quaternion:
                    return Format(property.quaternionValue);
                case SerializedPropertyType.Vector2Int:
                    return Join(property.vector2IntValue.x, property.vector2IntValue.y);
                case SerializedPropertyType.Vector3Int:
                    return Join(property.vector3IntValue.x, property.vector3IntValue.y, property.vector3IntValue.z);
                case SerializedPropertyType.RectInt:
                    var ri = property.rectIntValue;
                    return Join(ri.x, ri.y, ri.width, ri.height);
                case SerializedPropertyType.BoundsInt:
                    var bi = property.boundsIntValue;
                    return Join(bi.position.x, bi.position.y, bi.position.z, bi.size.x, bi.size.y, bi.size.z);
                case SerializedPropertyType.Character:
                    return property.intValue.ToString(CultureInfo.InvariantCulture);
                case SerializedPropertyType.Gradient:
                    var gradient = property.gradientValue;
                    return gradient == null
                        ? "null"
                        : $"Gradient(colorKeys={gradient.colorKeys.Length},alphaKeys={gradient.alphaKeys.Length},mode={gradient.mode})";
                case SerializedPropertyType.AnimationCurve:
                    var curve = property.animationCurveValue;
                    return curve == null ? "null" : $"AnimationCurve(keys={curve.length})";
                default:
                    return property.propertyType.ToString();
            }
        }

        private static Dictionary<string, string> SnapshotComparableProperties(UnityEngine.Object target)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var serializedObject = new SerializedObject(target);
            serializedObject.Update();

            var iterator = serializedObject.GetIterator();
            var enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = true;
                if (iterator.propertyPath == "m_Script") continue;
                if (iterator.propertyType == SerializedPropertyType.Generic ||
                    iterator.propertyType == SerializedPropertyType.ArraySize)
                {
                    continue;
                }

                var copy = iterator.Copy();
                result[copy.propertyPath] = DescribeValue(copy);
            }

            return result;
        }

        /// <summary>
        /// Writes an enum by name, display name, "A,B" flag combination or number. Numbers 0..n-1 are member
        /// indexes (so "3" is A|B only when the enum has at most 3 members), because reads report the index and a
        /// value read back must write back unchanged; a warning names the member when index and value differ.
        /// Larger numbers are raw values or bitmasks; bits no member declares are rejected.
        /// </summary>
        internal static bool TrySetEnum(SerializedProperty property, string value, out string error, out string warning)
        {
            error = null;
            warning = null;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                return TrySetEnumNumber(property, number, out error, out warning);

            for (var i = 0; i < property.enumNames.Length; i++)
            {
                if (string.Equals(property.enumNames[i], value, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(property.enumDisplayNames[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    property.enumValueIndex = i;
                    return true;
                }
            }

            if (value != null && value.IndexOfAny(new[] { ',', '|' }) >= 0)
            {
                return TrySetEnumFlags(property, value, out error);
            }

            error = $"Enum value '{value}' not found for '{property.propertyPath}'. Valid names: {string.Join(", ", property.enumNames)}. [Flags] enums accept comma-separated names or a raw bitmask number";
            return false;
        }

        private static bool TrySetEnumNumber(SerializedProperty property, int number, out string error, out string warning)
        {
            error = null;
            warning = null;
            var names = property.enumNames;
            var values = ReadEnumMemberValues(property);

            if (number >= 0 && number < names.Length)
            {
                property.enumValueIndex = number;
                if (values[number] != number)
                {
                    var meant = DescribeEnumBits(names, values, number);
                    warning = $"'{number}' was applied as enum index {number} ('{names[number]}' = {values[number]}), not as the value {number}." +
                              (meant != null ? $" For the value {number} pass '{meant}'." : string.Empty);
                }
                return true;
            }

            var declaredBits = values.Aggregate(0, (mask, v) => mask | v);
            if (number == -1 || Array.IndexOf(values, number) >= 0)
            {
                property.intValue = number;
                return true;
            }

            if ((number & ~declaredBits) == 0)
            {
                property.intValue = number;
                var bits = DescribeEnumBits(names, values, number);
                warning = $"'{number}' is not a declared member value of '{property.propertyPath}'; written as a raw bitmask" +
                          (bits != null ? $" ({bits})" : string.Empty) + ", meaningful only for a [Flags] enum.";
                return true;
            }

            error = $"Enum value '{number}' not found for '{property.propertyPath}': not a member index (0..{names.Length - 1}), a member value, or a combination of declared bits. Valid names: {string.Join(", ", names)}. [Flags] enums accept comma-separated names or a raw bitmask number";
            return false;
        }

        // Each member's underlying value, via the same enumValueIndex -> intValue round trip as TrySetEnumFlags (works for native enums too).
        private static int[] ReadEnumMemberValues(SerializedProperty property)
        {
            var original = property.intValue;
            var values = new int[property.enumNames.Length];
            for (var i = 0; i < values.Length; i++)
            {
                property.enumValueIndex = i;
                values[i] = property.intValue;
            }
            property.intValue = original;
            return values;
        }

        // The member whose value is exactly number, else the "A,B" set of members that ORs to it, else null.
        private static string DescribeEnumBits(string[] names, int[] values, int number)
        {
            var exact = Array.IndexOf(values, number);
            if (exact >= 0)
                return names[exact];
            if (number == 0)
                return null;

            var parts = new List<string>();
            var combined = 0;
            for (var i = 0; i < values.Length; i++)
            {
                if (values[i] != 0 && (values[i] & number) == values[i])
                {
                    parts.Add(names[i]);
                    combined |= values[i];
                }
            }
            return combined == number ? string.Join(",", parts) : null;
        }

        private static bool TrySetEnumFlags(SerializedProperty property, string value, out string error)
        {
            error = null;
            var names = property.enumNames;
            var displayNames = property.enumDisplayNames;
            var originalValue = property.intValue;
            var parts = value.Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                error = $"Enum value '{value}' not found for '{property.propertyPath}'. Valid names: {string.Join(", ", names)}";
                return false;
            }

            var combined = 0;
            foreach (var part in parts)
            {
                var token = part.Trim();
                var matchIndex = -1;
                for (var i = 0; i < names.Length; i++)
                {
                    if (string.Equals(names[i], token, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(displayNames[i], token, StringComparison.OrdinalIgnoreCase))
                    {
                        matchIndex = i;
                        break;
                    }
                }

                if (matchIndex < 0)
                {
                    property.intValue = originalValue;
                    error = $"Enum value '{token}' not found for '{property.propertyPath}'. Valid names: {string.Join(", ", names)}";
                    return false;
                }

                // Round-trips through enumValueIndex to resolve each name to its underlying constant, so combining bitmasks doesn't require reflecting the enum type
                // (this also works for native enums).
                property.enumValueIndex = matchIndex;
                combined |= property.intValue;
            }

            property.intValue = combined;
            return true;
        }

        private static bool TrySetRectInt(SerializedProperty property, string value, out string error)
        {
            var parts = ParseInts(value, 4, out error);
            if (parts == null) return false;
            property.rectIntValue = new RectInt(parts[0], parts[1], parts[2], parts[3]);
            return true;
        }

        private static bool TrySetBoundsInt(SerializedProperty property, string value, out string error)
        {
            var parts = ParseInts(value, 6, out error);
            if (parts == null) return false;
            property.boundsIntValue = new BoundsInt(parts[0], parts[1], parts[2], parts[3], parts[4], parts[5]);
            return true;
        }

        private static bool TrySetGradient(SerializedProperty property, string value, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                error = $"Expected gradient JSON for '{property.propertyPath}', e.g. {{\"colorKeys\":[{{\"color\":\"1,0,0,1\",\"time\":0}},{{\"color\":\"0,0,1,1\",\"time\":1}}],\"alphaKeys\":[{{\"alpha\":1,\"time\":0}},{{\"alpha\":1,\"time\":1}}],\"mode\":\"Blend\"}}";
                return false;
            }

            GradientPayload payload;
            try
            {
                payload = JsonConvert.DeserializeObject<GradientPayload>(value);
            }
            catch (Exception ex)
            {
                error = $"Invalid gradient JSON: {ex.Message}";
                return false;
            }

            if (payload?.colorKeys == null || payload.colorKeys.Length == 0)
            {
                error = "Gradient JSON must contain a non-empty colorKeys array";
                return false;
            }

            var colorKeys = payload.colorKeys
                .Select(k => new GradientColorKey((Color)ComponentSkills.ConvertValue(k.color, typeof(Color)), k.time))
                .ToArray();
            var alphaKeys = payload.alphaKeys != null && payload.alphaKeys.Length > 0
                ? payload.alphaKeys.Select(k => new GradientAlphaKey(k.alpha, k.time)).ToArray()
                : new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) };

            var gradient = new Gradient();
            gradient.SetKeys(colorKeys, alphaKeys);
            if (!string.IsNullOrEmpty(payload.mode))
            {
                if (!Enum.TryParse<GradientMode>(payload.mode, true, out var gradientMode))
                {
                    error = $"Unknown gradient mode '{payload.mode}' (expected Blend or Fixed)";
                    return false;
                }
                gradient.mode = gradientMode;
            }

            property.gradientValue = gradient;
            return true;
        }

        private static bool TrySetAnimationCurve(SerializedProperty property, string value, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                error = $"Expected animation curve JSON for '{property.propertyPath}', e.g. {{\"keys\":[{{\"time\":0,\"value\":0}},{{\"time\":1,\"value\":1,\"inTangent\":2,\"outTangent\":2}}],\"preWrapMode\":\"ClampForever\",\"postWrapMode\":\"Loop\"}}";
                return false;
            }

            if (!TryParseAnimationCurveJson(value, out var curve, out error))
                return false;

            property.animationCurveValue = curve;
            return true;
        }

        /// <summary>
        /// Parses <c>{"keys":[{time,value,inTangent,outTangent}],"preWrapMode","postWrapMode"}</c>; shared with
        /// ComponentSkills.ConvertValue so reflection writes accept the same curve JSON as serialized ones.
        /// </summary>
        internal static bool TryParseAnimationCurveJson(string value, out AnimationCurve curve, out string error)
        {
            curve = null;
            error = null;

            AnimationCurvePayload payload;
            try
            {
                payload = JsonConvert.DeserializeObject<AnimationCurvePayload>(value);
            }
            catch (Exception ex)
            {
                error = $"Invalid animation curve JSON: {ex.Message}";
                return false;
            }

            if (payload?.keys == null || payload.keys.Length == 0)
            {
                error = "Animation curve JSON must contain a non-empty keys array";
                return false;
            }

            var parsed = new AnimationCurve(payload.keys
                .Select(k => new Keyframe(k.time, k.value, k.inTangent, k.outTangent))
                .ToArray());
            if (!TryParseWrapMode(payload.preWrapMode, out var preWrap, out error)) return false;
            if (preWrap.HasValue) parsed.preWrapMode = preWrap.Value;
            if (!TryParseWrapMode(payload.postWrapMode, out var postWrap, out error)) return false;
            if (postWrap.HasValue) parsed.postWrapMode = postWrap.Value;

            curve = parsed;
            return true;
        }

        private static bool TryParseWrapMode(string text, out WrapMode? mode, out string error)
        {
            mode = null;
            error = null;
            if (string.IsNullOrEmpty(text)) return true;
            if (Enum.TryParse<WrapMode>(text, true, out var parsed))
            {
                mode = parsed;
                return true;
            }
            error = $"Unknown wrap mode '{text}' (expected Default, Once, Loop, PingPong or ClampForever)";
            return false;
        }

        private class GradientPayload
        {
            public GradientColorKeyPayload[] colorKeys { get; set; }
            public GradientAlphaKeyPayload[] alphaKeys { get; set; }
            public string mode { get; set; }
        }

        private class GradientColorKeyPayload
        {
            public string color { get; set; }
            public float time { get; set; }
        }

        private class GradientAlphaKeyPayload
        {
            public float alpha { get; set; }
            public float time { get; set; }
        }

        private class AnimationCurvePayload
        {
            public KeyframePayload[] keys { get; set; }
            public string preWrapMode { get; set; }
            public string postWrapMode { get; set; }
        }

        private class KeyframePayload
        {
            public float time { get; set; }
            public float value { get; set; }
            public float inTangent { get; set; }
            public float outTangent { get; set; }
        }

        private static int[] ParseInts(string value, int expectedCount, out string error)
        {
            error = null;
            var parts = (value ?? string.Empty)
                .Trim('(', ')', '[', ']', '{', '}')
                .Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != expectedCount)
            {
                error = $"Expected {expectedCount} integer values, got {parts.Length}";
                return null;
            }
            return parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        }

        // Blank or "null" means the type default, as in ComponentSkills.ConvertValue.
        internal static bool IsTypeDefaultText(string value) =>
            string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "null", StringComparison.OrdinalIgnoreCase);

        internal static Type ResolveUnityObjectType(string objectType)
        {
            if (string.IsNullOrWhiteSpace(objectType)) return null;
            if (string.Equals(objectType, "GameObject", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(objectType, "UnityEngine.GameObject", StringComparison.OrdinalIgnoreCase))
            {
                return typeof(GameObject);
            }
            if (string.Equals(objectType, "Transform", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(objectType, "UnityEngine.Transform", StringComparison.OrdinalIgnoreCase))
            {
                return typeof(Transform);
            }
            if (string.Equals(objectType, "RectTransform", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(objectType, "UnityEngine.RectTransform", StringComparison.OrdinalIgnoreCase))
            {
                return typeof(RectTransform);
            }

            if (_unityObjectTypes.TryGetValue(objectType, out var known)) return known;

            var resolved = ComponentSkills.FindComponentType(objectType) ?? SkillsCommon.GetAllLoadedTypes()
                .FirstOrDefault(t =>
                    typeof(UnityEngine.Object).IsAssignableFrom(t) &&
                    (string.Equals(t.Name, objectType, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(t.FullName, objectType, StringComparison.Ordinal)));
            if (_unityObjectTypes.Count > 5000) _unityObjectTypes.Clear();
            _unityObjectTypes[objectType] = resolved;
            return resolved;
        }

        // Culture-invariant: a comma-decimal or non-ASCII-minus current culture must not change the comma-separated values.
        private static string Join(params float[] values) =>
            string.Join(",", values.Select(v => v.ToString("G9", CultureInfo.InvariantCulture)));

        private static string Join(params int[] values) =>
            string.Join(",", values.Select(v => v.ToString(CultureInfo.InvariantCulture)));

        private static string Format(Vector2 v) => Join(v.x, v.y);
        private static string Format(Vector3 v) => Join(v.x, v.y, v.z);
        private static string Format(Vector4 v) => Join(v.x, v.y, v.z, v.w);
        private static string Format(Rect r) => Join(r.x, r.y, r.width, r.height);
        private static string Format(Bounds b) => $"{Format(b.center)},{Format(b.size)}";
        private static string Format(Quaternion q) => Join(q.x, q.y, q.z, q.w);
    }
}

// Producer:Betsy
