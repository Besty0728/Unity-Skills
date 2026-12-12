using UnityEngine;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditorInternal;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class PerceptionSkills
    {
        private static void BuildHierarchyTree(StringBuilder sb, Transform t, int depth, int maxDepth, bool includeInactive, int maxItems, ref int total, List<Component> componentBuffer)
        {
            if (depth > maxDepth) return;
            if (!includeInactive && !t.gameObject.activeInHierarchy) return;

            total++;
            string indent = new string(' ', depth * 2);
            string prefix = depth == 0 ? "► " : "├─";
            string activeMarker = t.gameObject.activeSelf ? "" : " [inactive]";
            string componentHint = GetComponentHint(t.gameObject, componentBuffer);

            sb.AppendLine($"{indent}{prefix} {t.name}{componentHint}{activeMarker}");

            int childrenShown = 0;
            foreach (Transform child in t)
            {
                if (childrenShown >= maxItems)
                {
                    sb.AppendLine($"{indent}  ... and {t.childCount - childrenShown} more children");
                    break;
                }
                BuildHierarchyTree(sb, child, depth + 1, maxDepth, includeInactive, maxItems, ref total, componentBuffer);
                childrenShown++;
            }
        }

        private static string GetComponentHint(GameObject go, List<Component> componentBuffer)
        {
            componentBuffer.Clear();
            go.GetComponents(componentBuffer);

            bool hasCamera = false;
            bool hasLight = false;
            bool hasCanvas = false;
            bool hasButton = false;
            bool hasAnimator = false;
            bool hasAudioSource = false;
            bool hasParticleSystem = false;
            bool hasCollider = false;
            bool hasRigidbody = false;
            bool hasSkinnedMeshRenderer = false;
            bool hasMeshRenderer = false;
            bool hasSpriteRenderer = false;
            bool hasUiGraphic = false;

            foreach (var component in componentBuffer)
            {
                if (component == null)
                    continue;

                if (component is Camera) hasCamera = true;
                else if (component is Light) hasLight = true;
                else if (component is Canvas) hasCanvas = true;
                else if (component is UnityEngine.UI.Button) hasButton = true;
                else if (component is Animator) hasAnimator = true;
                else if (component is AudioSource) hasAudioSource = true;
#if COM_UNITY_MODULES_PARTICLESYSTEM
                else if (component is ParticleSystem) hasParticleSystem = true;
#endif
                else if (component is Collider || component is Collider2D) hasCollider = true;
                else if (component is Rigidbody || component is Rigidbody2D) hasRigidbody = true;
                else if (component is SkinnedMeshRenderer) hasSkinnedMeshRenderer = true;
                else if (component is MeshRenderer) hasMeshRenderer = true;
                else if (component is SpriteRenderer) hasSpriteRenderer = true;
                else if (component is UnityEngine.UI.Text || component is UnityEngine.UI.Image) hasUiGraphic = true;
            }

            if (hasCamera) return " [Camera]";
            if (hasLight) return " [Light]";
            if (hasCanvas) return " [Canvas]";
            if (hasButton) return " [Button]";
            if (hasAnimator) return " [Animator]";
            if (hasAudioSource) return " [AudioSource]";
            if (hasParticleSystem) return " [ParticleSystem]";
            if (hasCollider) return " [Collider]";
            if (hasRigidbody) return " [Rigidbody]";
            if (hasSkinnedMeshRenderer) return " [SkinnedMeshRenderer]";
            if (hasMeshRenderer) return " [MeshRenderer]";
            if (hasSpriteRenderer) return " [SpriteRenderer]";
            if (hasUiGraphic) return " [UI]";
            return "";
        }

        private static string GetComponentHintLegacy(Transform t)
        {
            if (t.GetComponent<Camera>()) return " 📷";
            if (t.GetComponent<Light>()) return " 💡";
            if (t.GetComponent<Canvas>()) return " 🖼";
            if (t.GetComponent<UnityEngine.UI.Button>()) return " 🔘";
            if (t.GetComponent<Animator>()) return " 🎬";
            if (t.GetComponent<AudioSource>()) return " 🔊";
#if COM_UNITY_MODULES_PARTICLESYSTEM
            if (t.GetComponent<ParticleSystem>()) return " ✨";
#endif
            if (t.GetComponent<Collider>() || t.GetComponent<Collider2D>()) return " 🧱";
            if (t.GetComponent<Rigidbody>() || t.GetComponent<Rigidbody2D>()) return " ⚙";
            if (t.GetComponent<SkinnedMeshRenderer>()) return " 🦴";
            if (t.GetComponent<MeshRenderer>()) return " ▣";
            if (t.GetComponent<SpriteRenderer>()) return " 🖾";
            if (t.GetComponent<UnityEngine.UI.Text>() || t.GetComponent<UnityEngine.UI.Image>()) return " 🎨";
            return "";
        }

        public static object ScriptAnalyze(string scriptName, bool includePrivate = false)
        {
            if (Validate.Required(scriptName, "scriptName") is object reqErr) return reqErr;
            var type = SkillsCommon.GetAllLoadedTypes()
                .FirstOrDefault(t => t.Name.Equals(scriptName, StringComparison.OrdinalIgnoreCase) &&
                                     (typeof(MonoBehaviour).IsAssignableFrom(t) ||
                                      typeof(ScriptableObject).IsAssignableFrom(t) ||
                                      (t.IsClass && !t.IsAbstract && t.Namespace != null &&
                                       !t.Namespace.StartsWith("Unity") && !t.Namespace.StartsWith("System"))));

            if (type == null)
            {
                return new { success = false, error = $"Script '{scriptName}' not found (searched MonoBehaviour, ScriptableObject, and user classes)" };
            }

            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly;
            if (includePrivate) flags |= BindingFlags.NonPublic;

            var fields = type.GetFields(flags)
                .Where(f => !f.Name.StartsWith("<"))
                .Select(f => new
                {
                    name = f.Name,
                    type = GetFriendlyTypeName(f.FieldType),
                    isSerializable = f.IsPublic || f.GetCustomAttribute<SerializeField>() != null
                })
                .ToList();

            var properties = type.GetProperties(flags)
                .Where(p => p.CanRead)
                .Select(p => new
                {
                    name = p.Name,
                    type = GetFriendlyTypeName(p.PropertyType),
                    canWrite = p.CanWrite
                })
                .ToList();

            var methods = type.GetMethods(flags)
                .Where(m => !m.IsSpecialName)
                .Select(m => new
                {
                    name = m.Name,
                    returnType = GetFriendlyTypeName(m.ReturnType),
                    parameters = string.Join(", ", m.GetParameters().Select(p => $"{GetFriendlyTypeName(p.ParameterType)} {p.Name}"))
                })
                .ToList();

            // Only MonoBehaviour has Unity callbacks
            List<string> unityEvents = null;
            if (typeof(MonoBehaviour).IsAssignableFrom(type))
            {
                unityEvents = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    .Where(m => UnityCallbacks.Contains(m.Name))
                    .Select(m => m.Name)
                    .ToList();
            }

            string scriptKind = typeof(MonoBehaviour).IsAssignableFrom(type) ? "MonoBehaviour"
                : typeof(ScriptableObject).IsAssignableFrom(type) ? "ScriptableObject"
                : "Class";

            return new
            {
                success = true,
                script = scriptName,
                fullName = type.FullName,
                kind = scriptKind,
                baseClass = type.BaseType?.Name,
                fields,
                properties,
                methods,
                unityCallbacks = unityEvents
            };
        }

        public static object SceneSpatialQuery(
            float x = 0, float y = 0, float z = 0,
            float radius = 10f,
            string nearObject = null,
            string componentFilter = null,
            int maxResults = 50)
        {
            Vector3 center;

            if (!string.IsNullOrEmpty(nearObject))
            {
                var go = GameObjectFinder.Find(nearObject);
                if (go == null)
                    return new { success = false, error = $"Object '{nearObject}' not found" };
                center = go.transform.position;
            }
            else
            {
                center = new Vector3(x, y, z);
            }

            var allObjects = GameObjectFinder.GetSceneObjects();
            float radiusSq = radius * radius;

            Type filterType = string.IsNullOrEmpty(componentFilter)
                ? null
                : ComponentSkills.FindComponentType(componentFilter);
            // An unresolvable filter used to fall through as "no filter" and return every object in range.
            if (!string.IsNullOrEmpty(componentFilter) && filterType == null)
                return ComponentSkills.UnknownComponentTypeError(componentFilter, "componentFilter");

            var found = new List<(float dist, object info)>();
            foreach (var go in allObjects)
            {
                if (filterType != null && go.GetComponent(filterType) == null) continue;

                var pos = go.transform.position;
                float distSq = (pos - center).sqrMagnitude;
                if (distSq <= radiusSq)
                {
                    float dist = Mathf.Sqrt(distSq);
                    found.Add((dist, new
                    {
                        name = go.name,
                        path = GameObjectFinder.GetCachedPath(go),
                        distance = dist,
                        position = new { x = pos.x, y = pos.y, z = pos.z }
                    }));
                }
            }

            var results = found.Count <= maxResults
                ? found.Select(f => f.info).ToList()
                : found.OrderBy(f => f.dist).Take(maxResults).Select(f => f.info).ToList();

            return new
            {
                success = true,
                center = new { x = center.x, y = center.y, z = center.z },
                radius,
                totalFound = found.Count,
                results
            };
        }

        public static object SceneMaterials(bool includeProperties = false)
        {
            var renderers = FindHelper.FindAll<Renderer>();
            var materialMap = new Dictionary<string, MaterialInfo>();

            foreach (var renderer in renderers)
            {
                foreach (var mat in renderer.sharedMaterials)
                {
                    if (mat == null) continue;
                    var key = UnityObjectIdUtility.GetEntityId(mat);
                    if (!materialMap.ContainsKey(key))
                    {
                        materialMap[key] = new MaterialInfo
                        {
                            name = mat.name,
                            shader = mat.shader != null ? mat.shader.name : "null",
                            renderQueue = mat.renderQueue,
                            path = AssetDatabase.GetAssetPath(mat),
                            users = new List<string>()
                        };
                        if (includeProperties && mat.shader != null)
                        {
                            var props = new List<object>();
                            int count = mat.shader.GetPropertyCount();
                            for (int i = 0; i < count; i++)
                            {
                                props.Add(new
                                {
                                    name = mat.shader.GetPropertyName(i),
                                    type = mat.shader.GetPropertyType(i).ToString()
                                });
                            }
                            materialMap[key].properties = props;
                        }
                    }
                    materialMap[key].users.Add(renderer.gameObject.name);
                }
            }

            var shaderGroups = materialMap.Values
                .GroupBy(m => m.shader)
                .Select(g => new
                {
                    shader = g.Key,
                    materialCount = g.Count(),
                    materials = g.Select(m => new
                    {
                        m.name, m.path, m.renderQueue,
                        userCount = m.users.Count,
                        users = m.users.Take(5).ToList(),
                        properties = includeProperties ? m.properties : null
                    }).ToList()
                })
                .OrderByDescending(g => g.materialCount)
                .ToList();

            return new
            {
                success = true,
                totalMaterials = materialMap.Count,
                totalShaders = shaderGroups.Count,
                shaders = shaderGroups
            };
        }

        private class MaterialInfo
        {
            public string name, shader, path;
            public int renderQueue;
            public List<string> users;
            public List<object> properties;
        }

        public static object SceneContext(
            int maxDepth = 10,
            int maxObjects = 200,
            string rootPath = null,
            bool includeValues = false,
            bool includeReferences = true,
            bool includeCodeDeps = false)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var totalObjects = GameObjectFinder.GetSceneObjects().Count;
            int scopeObjects;

            Transform[] roots;
            if (!string.IsNullOrEmpty(rootPath))
            {
                var rootGo = GameObjectFinder.FindByPath(rootPath);
                if (rootGo == null)
                    return new { success = false, error = $"Root path '{rootPath}' not found" };
                roots = new[] { rootGo.transform };
                scopeObjects = CountSubtreeObjects(rootGo.transform);
            }
            else
            {
                // Include the DontDestroyOnLoad pseudo-scene roots, which SceneManager never lists;
                // totalObjects already counts them via GameObjectFinder.
                roots = scene.GetRootGameObjects().Select(g => g.transform)
                    .Concat(GameObjectFinder.GetDontDestroyOnLoadRoots().Select(g => g.transform))
                    .ToArray();
                scopeObjects = totalObjects;
            }

            var objects = new List<object>();
            var references = new List<object>();
            var queue = new Queue<(Transform t, int depth)>();
            var componentBuffer = new List<Component>(8);
            var relevantUserScripts = includeCodeDeps ? new HashSet<string>() : null;
            foreach (var r in roots) queue.Enqueue((r, 0));

            while (queue.Count > 0 && objects.Count < maxObjects)
            {
                var (t, depth) = queue.Dequeue();
                objects.Add(BuildObjectInfo(t.gameObject, includeValues, includeReferences, references, componentBuffer, relevantUserScripts));

                if (depth + 1 <= maxDepth)
                {
                    foreach (Transform child in t)
                        queue.Enqueue((child, depth + 1));
                }
            }

            // Optional: code-level dependencies
            List<object> codeDeps = null;
            if (includeCodeDeps)
            {
                codeDeps = CollectCodeDependencies(relevantUserScripts).Select(e => (object)new
                {
                    from = e.fromScript,
                    to = e.toObject,
                    type = e.fieldType,
                    detail = e.fieldName
                }).ToList();
            }

            var result = new
            {
                success = true,
                sceneName = scene.name,
                totalObjects,
                scopeObjects,
                exportedObjects = objects.Count,
                truncated = objects.Count < scopeObjects || queue.Count > 0,
                objects,
                references = includeReferences ? references : null,
                codeDependencies = codeDeps
            };
            return result;
        }

        private static object BuildObjectInfo(GameObject go, bool includeValues, bool includeReferences, List<object> refs, List<Component> componentBuffer, HashSet<string> relevantUserScripts = null)
        {
            var path = GameObjectFinder.GetCachedPath(go);
            var components = new List<object>();

            componentBuffer.Clear();
            go.GetComponents(componentBuffer);
            foreach (var comp in componentBuffer)
            {
                if (comp == null) continue;
                if (relevantUserScripts != null && comp is MonoBehaviour mono && mono != null && IsUserScript(mono.GetType()))
                    relevantUserScripts.Add(mono.GetType().Name);
                components.Add(BuildComponentInfo(comp, path, includeValues, includeReferences, refs));
            }

            var children = new List<string>();
            foreach (Transform child in go.transform)
                children.Add(GameObjectFinder.GetCachedPath(child.gameObject));

            return new
            {
                path,
                name = go.name,
                active = go.activeInHierarchy,
                tag = go.tag,
                layer = LayerMask.LayerToName(go.layer),
                components,
                children
            };
        }

        private static object BuildComponentInfo(Component comp, string objPath, bool includeValues, bool includeReferences, List<object> refs)
        {
            var type = comp.GetType();
            var typeName = type.Name;

            // MonoBehaviour goes through serialized fields
            if (comp is MonoBehaviour)
            {
                var fields = ExtractSerializedFields(comp, objPath, includeValues, includeReferences, refs);
                return new { type = typeName, kind = "MonoBehaviour", fields };
            }

            // Built-in component: only emit props when includeValues is true
            if (includeValues)
            {
                var props = GetBuiltinComponentProps(comp);
                return new { type = typeName, props };
            }
            return new { type = typeName };
        }

        private static readonly HashSet<string> SkipFields = new HashSet<string>
        {
            "m_Script", "m_ObjectHideFlags", "m_CorrespondingSourceObject",
            "m_PrefabInstance", "m_PrefabAsset", "m_GameObject", "m_Enabled"
        };

        private static Dictionary<string, object> ExtractSerializedFields(Component comp, string objPath, bool includeValues, bool includeReferences, List<object> refs)
        {
            var fields = new Dictionary<string, object>();
            var so = new SerializedObject(comp);
            var prop = so.GetIterator();
            bool enterChildren = true;

            while (prop.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (SkipFields.Contains(prop.name)) continue;
                if (prop.propertyType == SerializedPropertyType.ArraySize) continue;

                var fieldType = prop.propertyType.ToString();

                // ObjectReference references are always extracted, regardless of includeValues
                if (prop.propertyType == SerializedPropertyType.ObjectReference && prop.objectReferenceValue != null)
                {
                    var refObj = prop.objectReferenceValue;
                    fieldType = refObj.GetType().Name;
                    string refPath = GetObjectReferencePath(refObj);

                    if (includeReferences && refPath != null)
                        refs.Add(new { from = $"{objPath}:{comp.GetType().Name}.{prop.name}", to = refPath });

                    if (includeValues)
                        fields[prop.name] = new { type = fieldType, value = (object)(refPath ?? refObj.name) };
                    else
                        fields[prop.name] = fieldType;
                    continue;
                }

                if (!includeValues)
                {
                    fields[prop.name] = fieldType;
                    continue;
                }

                // includeValues=true: extract the actual value
                object value;
                switch (prop.propertyType)
                {
                    case SerializedPropertyType.Integer: value = prop.intValue; break;
                    case SerializedPropertyType.Float: value = prop.floatValue; break;
                    case SerializedPropertyType.Boolean: value = prop.boolValue; break;
                    case SerializedPropertyType.String:
                        var sv = prop.stringValue;
                        value = sv != null && sv.Length > 100 ? sv.Substring(0, 100) + "..." : sv;
                        break;
                    case SerializedPropertyType.Enum: value = prop.enumDisplayNames != null && prop.enumValueIndex >= 0 && prop.enumValueIndex < prop.enumDisplayNames.Length ? prop.enumDisplayNames[prop.enumValueIndex] : prop.enumValueIndex; break;
                    case SerializedPropertyType.Vector2: value = FormatVec(prop.vector2Value); break;
                    case SerializedPropertyType.Vector3: value = FormatVec(prop.vector3Value); break;
                    case SerializedPropertyType.Vector4: value = FormatVec(prop.vector4Value); break;
                    case SerializedPropertyType.Color: var c = prop.colorValue; value = $"({c.r:F2}, {c.g:F2}, {c.b:F2}, {c.a:F2})"; break;
                    case SerializedPropertyType.ObjectReference: value = "null"; break; // Reference is null (non-null already handled above)
                    default:
                        value = prop.isArray ? $"{prop.arrayElementType}[{prop.arraySize}]" : fieldType;
                        break;
                }
                fields[prop.name] = new { type = fieldType, value };
            }
            return fields;
        }

        private static string FormatVec(Vector2 v) => $"({v.x}, {v.y})";
        private static string FormatVec(Vector3 v) => $"({v.x}, {v.y}, {v.z})";
        private static string FormatVec(Vector4 v) => $"({v.x}, {v.y}, {v.z}, {v.w})";

        private static Dictionary<string, object> GetBuiltinComponentProps(Component comp)
        {
            var props = new Dictionary<string, object>();

            switch (comp)
            {
                case RectTransform rt:
                    props["anchoredPosition"] = FormatVec(rt.anchoredPosition);
                    props["sizeDelta"] = FormatVec(rt.sizeDelta);
                    props["anchorMin"] = FormatVec(rt.anchorMin);
                    props["anchorMax"] = FormatVec(rt.anchorMax);
                    props["pivot"] = FormatVec(rt.pivot);
                    break;
                case Transform t:
                    props["position"] = FormatVec(t.position);
                    props["rotation"] = FormatVec(t.eulerAngles);
                    props["scale"] = FormatVec(t.localScale);
                    break;
                case Camera cam:
                    props["fieldOfView"] = cam.fieldOfView;
                    props["orthographic"] = cam.orthographic;
                    props["clearFlags"] = cam.clearFlags.ToString();
                    props["cullingMask"] = cam.cullingMask;
                    break;
                case Light light:
                    props["type"] = light.type.ToString();
                    props["color"] = $"({light.color.r:F2}, {light.color.g:F2}, {light.color.b:F2})";
                    props["intensity"] = light.intensity;
                    props["range"] = light.range;
                    break;
                case Renderer rend:
                    props["material"] = rend.sharedMaterial != null ? rend.sharedMaterial.name : "null";
                    props["enabled"] = rend.enabled;
                    break;
                case Canvas canvas:
                    props["renderMode"] = canvas.renderMode.ToString();
                    props["sortingOrder"] = canvas.sortingOrder;
                    break;
                case CanvasGroup cg:
                    props["alpha"] = cg.alpha;
                    props["interactable"] = cg.interactable;
                    props["blocksRaycasts"] = cg.blocksRaycasts;
                    break;
                case UnityEngine.UI.Button btn:
                    props["interactable"] = btn.interactable;
                    props["transition"] = btn.transition.ToString();
                    break;
                case UnityEngine.UI.Text txt:
                    var textVal = txt.text;
                    props["text"] = textVal != null && textVal.Length > 50 ? textVal.Substring(0, 50) + "..." : textVal;
                    props["fontSize"] = txt.fontSize;
                    props["color"] = $"({txt.color.r:F2}, {txt.color.g:F2}, {txt.color.b:F2}, {txt.color.a:F2})";
                    break;
                case UnityEngine.UI.Image img:
                    props["sprite"] = img.sprite != null ? img.sprite.name : "null";
                    props["color"] = $"({img.color.r:F2}, {img.color.g:F2}, {img.color.b:F2}, {img.color.a:F2})";
                    props["raycastTarget"] = img.raycastTarget;
                    break;
                case Animator anim:
                    props["controller"] = anim.runtimeAnimatorController != null ? anim.runtimeAnimatorController.name : "null";
                    props["enabled"] = anim.enabled;
                    break;
                case AudioSource audio:
                    props["clip"] = audio.clip != null ? audio.clip.name : "null";
                    props["playOnAwake"] = audio.playOnAwake;
                    props["loop"] = audio.loop;
                    props["volume"] = audio.volume;
                    break;
                case Collider col:
                    props["isTrigger"] = col.isTrigger;
                    props["enabled"] = col.enabled;
                    break;
                case Collider2D col2d:
                    props["isTrigger"] = col2d.isTrigger;
                    props["enabled"] = col2d.enabled;
                    break;
                case Rigidbody rb:
                    props["mass"] = rb.mass;
                    props["useGravity"] = rb.useGravity;
                    props["isKinematic"] = rb.isKinematic;
                    break;
                default:
                    props["enabled"] = IsComponentEnabled(comp);
                    break;
            }
            return props;
        }
    }
}

// Producer:Betsy
