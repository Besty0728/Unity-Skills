using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class WorkflowManager
    {
        private static List<WorkflowStoredPath> CaptureDirectoryEntries(string rootFullPath)
        {
            var entries = new List<WorkflowStoredPath>();
            string normalizedRoot = Path.GetFullPath(rootFullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            try
            {
                foreach (string directory in Directory.EnumerateDirectories(normalizedRoot, "*", SearchOption.AllDirectories))
                {
                    string metaPath = directory + ".meta";
                    string metaHash = File.Exists(metaPath)
                        ? WorkflowFileStore.StoreFileAtPath(metaPath)
                        : null;
                    if (File.Exists(metaPath) && string.IsNullOrEmpty(metaHash))
                        return null;

                    entries.Add(new WorkflowStoredPath
                    {
                        relativePath = GetRelativePath(normalizedRoot, directory),
                        isDirectory = true,
                        metaFileHash = metaHash
                    });
                }

                foreach (string file in Directory.EnumerateFiles(normalizedRoot, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string fileHash = WorkflowFileStore.StoreFileAtPath(file);
                    string metaPath = file + ".meta";
                    string metaHash = File.Exists(metaPath)
                        ? WorkflowFileStore.StoreFileAtPath(metaPath)
                        : null;
                    if (string.IsNullOrEmpty(fileHash) || (File.Exists(metaPath) && string.IsNullOrEmpty(metaHash)))
                        return null;

                    entries.Add(new WorkflowStoredPath
                    {
                        relativePath = GetRelativePath(normalizedRoot, file),
                        fileHash = fileHash,
                        metaFileHash = metaHash
                    });
                }

                string rootMetaPath = normalizedRoot + ".meta";
                string rootMetaHash = File.Exists(rootMetaPath)
                    ? WorkflowFileStore.StoreFileAtPath(rootMetaPath)
                    : null;
                if (File.Exists(rootMetaPath) && string.IsNullOrEmpty(rootMetaHash))
                    return null;

                entries.Add(new WorkflowStoredPath
                {
                    relativePath = "",
                    isDirectory = true,
                    metaFileHash = rootMetaHash
                });
                return entries;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogWarning($"[WorkflowManager] Failed to capture directory backup: {ex.Message}");
                return null;
            }
        }

        private static string GetRelativePath(string rootPath, string fullPath)
        {
            var rootUri = new Uri(rootPath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar);
            return Uri.UnescapeDataString(rootUri.MakeRelativeUri(new Uri(fullPath)).ToString()).Replace('/', Path.DirectorySeparatorChar);
        }

        /// <summary>
        /// Captures transform and component data from a live GameObject into a new ObjectSnapshot,
        /// copying its base fields from the given baseSnapshot.
        /// </summary>
        private static ObjectSnapshot CaptureGameObjectState(GameObject go, ObjectSnapshot baseSnapshot)
        {
            var t = go.transform;
            var result = new ObjectSnapshot
            {
                globalObjectId = baseSnapshot.globalObjectId,
                objectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(go),
                entityId = UnityObjectIdUtility.GetEntityId(go),
                originalJson = baseSnapshot.originalJson,
                objectReferencesCaptured = baseSnapshot.objectReferencesCaptured,
                objectReferences = baseSnapshot.objectReferences ?? new List<ObjectReferenceData>(),
                objectName = baseSnapshot.objectName,
                typeName = baseSnapshot.typeName,
                type = baseSnapshot.type,
                componentTypeName = baseSnapshot.componentTypeName,
                parentGameObjectId = baseSnapshot.parentGameObjectId,
                parentGameObjectInstanceId = baseSnapshot.parentGameObjectInstanceId,
                assetPath = baseSnapshot.assetPath,
                fileHash = baseSnapshot.fileHash,
                metaFileHash = baseSnapshot.metaFileHash,
                primitiveType = baseSnapshot.primitiveType,
                gameObjectHierarchy = CaptureGameObjectHierarchy(go),
                posX = t.position.x, posY = t.position.y, posZ = t.position.z,
                rotX = t.rotation.x, rotY = t.rotation.y, rotZ = t.rotation.z, rotW = t.rotation.w,
                scaleX = t.localScale.x, scaleY = t.localScale.y, scaleZ = t.localScale.z,
                components = new List<ComponentData>()
            };

            foreach (var comp in go.GetComponents<Component>())
            {
                if (comp == null || comp is Transform) continue;
                try
                {
                    var objectReferences = CaptureObjectReferences(comp, out bool objectReferencesCaptured);
                    result.components.Add(new ComponentData
                    {
                        typeName = comp.GetType().AssemblyQualifiedName,
                        json = EditorJsonUtility.ToJson(comp),
                        globalObjectId = GetGlobalObjectIdString(comp),
                        objectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(comp),
                        entityId = UnityObjectIdUtility.GetEntityId(comp),
                        objectReferencesCaptured = objectReferencesCaptured,
                        objectReferences = objectReferences
                    });
                }
                catch { /* Some components may not be serializable, skip safely */ }
            }

            return result;
        }

        private static List<GameObjectSnapshotData> CaptureGameObjectHierarchy(GameObject go)
        {
            var nodes = new List<GameObjectSnapshotData>();
            CaptureGameObjectNode(go, -1, nodes);
            return nodes;
        }

        private static void CaptureGameObjectNode(GameObject go, int parentIndex,
            List<GameObjectSnapshotData> nodes)
        {
            var transform = go.transform;
            var data = new GameObjectSnapshotData
            {
                globalObjectId = GetGlobalObjectIdString(go),
                objectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(go),
                entityId = UnityObjectIdUtility.GetEntityId(go),
                transformGlobalObjectId = GetGlobalObjectIdString(transform),
                transformInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(transform),
                transformEntityId = UnityObjectIdUtility.GetEntityId(transform),
                name = go.name,
                parentIndex = parentIndex,
                activeSelf = go.activeSelf,
                layer = go.layer,
                tag = go.tag,
                siblingIndex = transform.GetSiblingIndex(),
                externalParentGlobalObjectId = parentIndex < 0 && transform.parent != null
                    ? GetGlobalObjectIdString(transform.parent.gameObject)
                    : null,
                externalParentInstanceId = parentIndex < 0 && transform.parent != null
                    ? UnityObjectIdUtility.GetLegacyInstanceId(transform.parent.gameObject)
                    : 0,
                externalParentEntityId = parentIndex < 0 && transform.parent != null
                    ? UnityObjectIdUtility.GetEntityId(transform.parent.gameObject)
                    : null,
                posX = transform.localPosition.x,
                posY = transform.localPosition.y,
                posZ = transform.localPosition.z,
                rotX = transform.localRotation.x,
                rotY = transform.localRotation.y,
                rotZ = transform.localRotation.z,
                rotW = transform.localRotation.w,
                scaleX = transform.localScale.x,
                scaleY = transform.localScale.y,
                scaleZ = transform.localScale.z
            };
            int currentIndex = nodes.Count;
            nodes.Add(data);

            foreach (var component in go.GetComponents<Component>())
            {
                if (component == null || component is Transform) continue;
                try
                {
                    var objectReferences = CaptureObjectReferences(component, out bool objectReferencesCaptured);
                    data.components.Add(new ComponentData
                    {
                        typeName = component.GetType().AssemblyQualifiedName,
                        json = EditorJsonUtility.ToJson(component),
                        globalObjectId = GetGlobalObjectIdString(component),
                        objectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(component),
                        entityId = UnityObjectIdUtility.GetEntityId(component),
                        objectReferencesCaptured = objectReferencesCaptured,
                        objectReferences = objectReferences
                    });
                }
                catch { /* unsupported component serialization is non-fatal */ }
            }

            foreach (Transform child in transform)
                CaptureGameObjectNode(child.gameObject, currentIndex, nodes);
        }

        /// <summary>
        /// GlobalObjectId as a string. A persistent asset's id is cached for the session (it is fixed by GUID and file id), so
        /// the material slots every snapshot's reference walk visits cost one lookup each instead of one per snapshot. Scene
        /// objects are always computed: a scene's first save changes the ids of everything in it.
        /// </summary>
        private static string GetGlobalObjectIdString(UnityEngine.Object obj)
        {
            string cacheKey = EditorUtility.IsPersistent(obj) ? UnityObjectIdUtility.GetEntityId(obj) : null;
            if (cacheKey != null && _persistentGidCache.TryGetValue(cacheKey, out string cached))
                return cached;

            GlobalObjectIdComputationsForTests++;
            string gid = GlobalObjectId.GetGlobalObjectIdSlow(obj).ToString();
            if (cacheKey != null)
            {
                if (_persistentGidCache.Count >= MaxPersistentGidCacheEntries)
                    _persistentGidCache.Clear();
                _persistentGidCache[cacheKey] = gid;
            }
            return gid;
        }

        /// <summary>Drops every cached asset GlobalObjectId; called when assets are deleted or moved.</summary>
        internal static void InvalidateGlobalObjectIdCache()
        {
            _persistentGidCache.Clear();
        }

        private static List<ObjectReferenceData> CaptureObjectReferences(UnityEngine.Object obj,
            out bool captureSucceeded)
        {
            captureSucceeded = false;
            var references = new List<ObjectReferenceData>();
            if (obj == null) return references;

            try
            {
                var serializedObject = new SerializedObject(obj);
                var iterator = serializedObject.GetIterator();
                var walkTimer = System.Diagnostics.Stopwatch.StartNew();
                // Managed references form a graph, not a tree: the same instance can be reached via
                // multiple paths, and can even reference itself. Visiting each referenceId only once turns
                // this graph back into a bounded traversal. Revisiting one wouldn't surface any new
                // restorable property path anyway.
                var visitedManagedRefs = new HashSet<long>();
                int visitedNodes = 0;
                bool truncated = false;
                bool enterChildren = true;

                while (iterator.Next(enterChildren))
                {
                    enterChildren = true;

                    if (++visitedNodes > MaxReferenceWalkNodes ||
                        walkTimer.ElapsedMilliseconds > MaxReferenceWalkMilliseconds)
                    {
                        truncated = true;
                        break;
                    }

                    if (iterator.depth >= MaxReferenceWalkDepth)
                    {
                        enterChildren = false;
                        truncated = true;
                    }

                    if (iterator.propertyType == SerializedPropertyType.ManagedReference)
                    {
                        long referenceId = iterator.managedReferenceId;
                        if (referenceId != 0 && !visitedManagedRefs.Add(referenceId))
                        {
                            enterChildren = false;
                            continue;
                        }
                    }

                    if (iterator.propertyType != SerializedPropertyType.ObjectReference ||
                        !IsRestorableObjectReferencePath(iterator.propertyPath))
                        continue;

                    var referencedObject = iterator.objectReferenceValue;
                    references.Add(new ObjectReferenceData
                    {
                        propertyPath = iterator.propertyPath,
                        globalObjectId = referencedObject != null
                            ? GetGlobalObjectIdString(referencedObject)
                            : string.Empty,
                        objectInstanceId = UnityObjectIdUtility.GetLegacyInstanceId(referencedObject),
                        entityId = UnityObjectIdUtility.GetEntityId(referencedObject)
                    });
                }

                if (truncated)
                {
                    // A partial capture is still useful: undo restores object references by property path,
                    // and the paths already collected each remain valid. Assets additionally carry a
                    // content-addressed file backup, which is their real path to restoration.
                    SkillsLogger.LogVerbose(
                        $"Object reference snapshot for '{obj.name}' ({obj.GetType().Name}) stopped at " +
                        $"{visitedNodes} properties / {walkTimer.ElapsedMilliseconds}ms; captured {references.Count} references.");
                }

                captureSucceeded = true;
            }
            catch (Exception ex)
            {
                SkillsLogger.LogVerbose($"Object reference snapshot failed: {ex.Message}");
            }

            return references;
        }
    }
}

// Producer:Betsy
