using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.SceneManagement;
using UnitySkills.Internal;

#if NETCODE_GAMEOBJECTS
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
#endif

namespace UnitySkills
{
    public static partial class NetcodeSkills
    {
        // ==================================================================================
        // 8. NGO 2.5+ features — Attachable / ComponentController (6 skills)
        // ==================================================================================

        public static object Version()
        {
            const string packageId = "com.unity.netcode.gameobjects";
            PackageManagerHelper.EnsurePackageListRefresh();
            bool installed = PackageManagerHelper.IsPackageInstalled(packageId);
            string version = installed ? PackageManagerHelper.GetInstalledVersion(packageId) : null;

#if !NETCODE_GAMEOBJECTS
            return new
            {
                installed,
                version,
                supports25Features = false,
                features = new { attachableBehaviour = false, attachableNode = false, componentController = false },
                note = installed
                    ? $"com.unity.netcode.gameobjects {version} is installed but outside the supported [2.0,3.0) range " +
                      "(NETCODE_GAMEOBJECTS is not active), so all netcode_* skills are disabled. " + UnsupportedVersionHint(version)
                    : "com.unity.netcode.gameobjects is not installed. Install via: Window > Package Manager > Unity Registry > Netcode for GameObjects."
            };
#else
            bool has25 = Has25Features();
            string normalized = StripPrereleaseSuffix(version);
            System.Version parsed = null;
            bool parsedOk = !string.IsNullOrEmpty(normalized) && System.Version.TryParse(normalized, out parsed);
            bool? meetsMinimumFor25 = parsedOk ? (bool?)(parsed.Major > 2 || (parsed.Major == 2 && parsed.Minor >= 5)) : null;

            return new
            {
                installed = true,
                version,
                meetsMinimumFor25,
                supports25Features = has25,
                features = new
                {
                    attachableBehaviour = ResolveAttachableBehaviourType() != null,
                    attachableNode = ResolveAttachableNodeType() != null,
                    componentController = ResolveComponentControllerType() != null,
                },
                note = has25
                    ? "AttachableBehaviour/AttachableNode/ComponentController and NetworkBehaviour.OnNetworkPreDespawn are available. " +
                      "Use netcode_object:attachable_add / netcode_object:attachable_node_add / netcode_object:component_controller_add."
                    : "NGO 2.5+ features are unavailable on this version (added in 2.5.0). Upgrade via Window > Package Manager to unlock " +
                      "netcode_attachable_* and netcode_component_controller_* skills."
            };
#endif
        }

        public static object AttachableInfo(bool includeInactive = true)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Has25Features()) return No25Features("netcode_object:attachable_info");

            var abType = ResolveAttachableBehaviourType();
            var anType = ResolveAttachableNodeType();
            var ccType = ResolveComponentControllerType();

            var autoDetachField = abType.GetField("AutoDetach", BindingFlags.Public | BindingFlags.Instance);
            var attachStateProp = abType.GetProperty("m_AttachState", BindingFlags.NonPublic | BindingFlags.Instance);
            var detachOnDespawnField = anType.GetField("DetachOnDespawn", BindingFlags.Public | BindingFlags.Instance);
            var hasAttachmentsProp = anType.GetProperty("HasAttachments", BindingFlags.Public | BindingFlags.Instance);
            var startEnabledField = ccType.GetField("StartEnabled", BindingFlags.Public | BindingFlags.Instance);
            var enabledStateProp = ccType.GetProperty("EnabledState", BindingFlags.Public | BindingFlags.Instance);

            var transforms = FindHelper.FindAll<Transform>(includeInactive: includeInactive);
            var abList = new List<object>();
            var anList = new List<object>();
            var ccList = new List<object>();

            foreach (var t in transforms)
            {
                var go = t.gameObject;

                foreach (var comp in go.GetComponents(abType))
                {
                    abList.Add(new
                    {
                        gameObject = go.name,
                        entityId = UnityObjectIdUtility.GetEntityId(go),
                        instanceId = UnityObjectIdUtility.GetObjectId(go),
                        path = GameObjectFinder.GetPath(go),
                        autoDetach = SafeGetMemberValue(autoDetachField, comp)?.ToString(),
                        attachState = SafeGetMemberValue(attachStateProp, comp)?.ToString()
                    });
                }
                foreach (var comp in go.GetComponents(anType))
                {
                    anList.Add(new
                    {
                        gameObject = go.name,
                        entityId = UnityObjectIdUtility.GetEntityId(go),
                        instanceId = UnityObjectIdUtility.GetObjectId(go),
                        path = GameObjectFinder.GetPath(go),
                        detachOnDespawn = SafeGetMemberValue(detachOnDespawnField, comp) as bool?,
                        hasAttachments = SafeGetMemberValue(hasAttachmentsProp, comp) as bool?
                    });
                }
                foreach (var comp in go.GetComponents(ccType))
                {
                    ccList.Add(new
                    {
                        gameObject = go.name,
                        entityId = UnityObjectIdUtility.GetEntityId(go),
                        instanceId = UnityObjectIdUtility.GetObjectId(go),
                        path = GameObjectFinder.GetPath(go),
                        startEnabled = SafeGetMemberValue(startEnabledField, comp) as bool?,
                        enabledState = SafeGetMemberValue(enabledStateProp, comp) as bool?
                    });
                }
            }

            return new
            {
                supported = true,
                attachableBehaviourCount = abList.Count,
                attachableBehaviours = abList,
                attachableNodeCount = anList.Count,
                attachableNodes = anList,
                componentControllerCount = ccList.Count,
                componentControllers = ccList
            };
#endif
        }

        public static object AttachableAdd(
            string name = null,
            int instanceId = 0,
            string path = null,
            string autoDetach = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Has25Features()) return No25Features("netcode_object:attachable_add");

            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var abType = ResolveAttachableBehaviourType();
            if (go.GetComponent(abType) != null)
                return new { error = $"'{go.name}' already has an AttachableBehaviour." };
            if (go.GetComponentInParent<NetworkObject>() == null)
                return new { error = $"'{go.name}' is not nested under any NetworkObject. AttachableBehaviour must live on a child GameObject under a NetworkObject's hierarchy (not required to be spawned yet)." };

            var autoDetachField = abType.GetField("AutoDetach", BindingFlags.Public | BindingFlags.Instance);
            object parsedAutoDetach = null;
            if (!string.IsNullOrEmpty(autoDetach))
            {
                // NGO declares AutoDetachTypes as [Flags], but its members take implicit sequential values
                // 0,1,2,3 instead of powers of two, so combinations collide: OnOwnershipChange|OnDespawn == 1|2
                // == 3 == OnAttachNodeDestroy, and a comma-separated list would silently write an unrelated
                // member. Reject rather than pollute the field — only one flag at a time round-trips on this enum.
                if (autoDetach.IndexOf(',') >= 0)
                {
                    return new
                    {
                        error = $"Invalid autoDetach '{autoDetach}': combining values is not supported. " +
                                "com.unity.netcode.gameobjects declares AutoDetachTypes as [Flags] but assigns its members " +
                                "sequential values (None=0, OnOwnershipChange=1, OnDespawn=2, OnAttachNodeDestroy=3), so a " +
                                "comma-separated list ORs into a different, unrelated member instead of a combination.",
                        available = new[] { "None", "OnOwnershipChange", "OnDespawn", "OnAttachNodeDestroy" },
                        hint = "Pass exactly one value. A real combination has to be set in the Inspector; verify the result with netcode_object:attachable_info."
                    };
                }

                try { parsedAutoDetach = Enum.Parse(autoDetachField.FieldType, autoDetach.Trim(), ignoreCase: true); }
                catch (Exception ex)
                {
                    return new
                    {
                        error = $"Invalid autoDetach '{autoDetach}': {ex.Message}",
                        available = new[] { "None", "OnOwnershipChange", "OnDespawn", "OnAttachNodeDestroy" }
                    };
                }
            }

            var comp = Undo.AddComponent(go, abType);
            if (parsedAutoDetach != null) autoDetachField.SetValue(comp, parsedAutoDetach);

            EditorUtility.SetDirty(go);
            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                autoDetach = SafeGetMemberValue(autoDetachField, comp)?.ToString()
            };
#endif
        }

        public static object AttachableNodeAdd(
            string name = null,
            int instanceId = 0,
            string path = null,
            bool? detachOnDespawn = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Has25Features()) return No25Features("netcode_object:attachable_node_add");

            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var anType = ResolveAttachableNodeType();
            if (go.GetComponent(anType) != null)
                return new { error = $"'{go.name}' already has an AttachableNode." };
            if (go.GetComponent<NetworkObject>() == null && go.GetComponentInParent<NetworkObject>() == null)
                return new { error = $"'{go.name}' is not associated with any NetworkObject. AttachableNode must belong to a NetworkObject's hierarchy and must be a different NetworkObject than the AttachableBehaviour attaching to it." };

            var comp = Undo.AddComponent(go, anType);
            var detachOnDespawnField = anType.GetField("DetachOnDespawn", BindingFlags.Public | BindingFlags.Instance);
            if (detachOnDespawn.HasValue) detachOnDespawnField.SetValue(comp, detachOnDespawn.Value);

            EditorUtility.SetDirty(go);
            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                detachOnDespawn = SafeGetMemberValue(detachOnDespawnField, comp) as bool?
            };
#endif
        }

        public static object ComponentControllerAdd(
            string name = null,
            int instanceId = 0,
            string path = null,
            bool startEnabled = true, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Has25Features()) return No25Features("netcode_object:component_controller_add");

            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var ccType = ResolveComponentControllerType();
            if (go.GetComponent(ccType) != null)
                return new { error = $"'{go.name}' already has a ComponentController." };
            if (go.GetComponentInParent<NetworkObject>() == null)
                return new { error = $"'{go.name}' is not nested under any NetworkObject. ComponentController is a NetworkBehaviour and must belong to a NetworkObject's hierarchy." };

            var comp = Undo.AddComponent(go, ccType);
            var startEnabledField = ccType.GetField("StartEnabled", BindingFlags.Public | BindingFlags.Instance);
            startEnabledField.SetValue(comp, startEnabled);

            EditorUtility.SetDirty(go);
            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                startEnabled = SafeGetMemberValue(startEnabledField, comp) as bool?
            };
#endif
        }

        public static object ComponentControllerConfigure(
            string name = null,
            int instanceId = 0,
            string path = null,
            string[] targetPaths = null,
            bool clearExisting = false,
            bool? startEnabled = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Has25Features()) return No25Features("netcode_object:component_controller_configure");

            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var ccType = ResolveComponentControllerType();
            var comp = go.GetComponent(ccType);
            if (comp == null)
                return new { error = $"'{go.name}' has no ComponentController. Use netcode_object:component_controller_add first." };

            // `Components` on ComponentController is internally `internal [SerializeField] List<ComponentEntry>`
            // (verified against NGO PR #3518), not public API, so every access below uses reflection, not a compile-time reference.
            var componentsField = ccType.GetField("Components", BindingFlags.NonPublic | BindingFlags.Instance);
            var entryType = ccType.GetNestedType("ComponentEntry", BindingFlags.NonPublic);
            if (componentsField == null || entryType == null)
                return new { error = "Internal: ComponentController.Components / ComponentEntry not found via reflection. The NGO internal layout may have changed on this version." };

            try
            {
                // Must be recorded before any reflection-based mutation below (list contents + StartEnabled),
                // consistent with every netcode_configure_* skill's "Undo.RecordObject first, then write" convention.
                Undo.RecordObject(comp, "Configure ComponentController");

                var currentList = componentsField.GetValue(comp) as IList;
                if (currentList == null || clearExisting)
                {
                    var listType = typeof(List<>).MakeGenericType(entryType);
                    currentList = (IList)Activator.CreateInstance(listType);
                    componentsField.SetValue(comp, currentList);
                }

                var resolvedTargets = new List<string>();
                var missingTargets = new List<string>();
                if (targetPaths != null)
                {
                    var componentFieldOnEntry = entryType.GetField("Component", BindingFlags.Public | BindingFlags.Instance);
                    foreach (var target in targetPaths)
                    {
                        if (string.IsNullOrEmpty(target)) continue;
                        var targetGo = GameObjectFinder.SmartFind(target);
                        if (targetGo == null) { missingTargets.Add(target); continue; }

                        var entry = Activator.CreateInstance(entryType, nonPublic: true);
                        componentFieldOnEntry.SetValue(entry, targetGo);
                        currentList.Add(entry);
                        resolvedTargets.Add(GameObjectFinder.GetPath(targetGo));
                    }
                }

                var startEnabledField = ccType.GetField("StartEnabled", BindingFlags.Public | BindingFlags.Instance);
                if (startEnabled.HasValue)
                    startEnabledField.SetValue(comp, startEnabled.Value);

                // Reproduces the Inspector's own drag-and-drop expansion logic: OnValidate() strips whole-GameObject
                // entries and replaces them with every eligible child component underneath, skipping
                // NetworkBehaviour/NetworkObject/NetworkManager. Calling it here matches a human dragging the same GameObject onto this field.
                // A missing or throwing OnValidate used to surface only in the Editor console, invisible to a REST caller.
                string expansionWarning = null;
                var onValidate = ccType.GetMethod("OnValidate", BindingFlags.NonPublic | BindingFlags.Instance);
                if (onValidate == null)
                    expansionWarning = "ComponentController.OnValidate was not found on this NGO version, so GameObject entries were not expanded into their components.";
                else
                {
                    try { onValidate.Invoke(comp, null); }
                    catch (Exception ex)
                    {
                        expansionWarning = $"ComponentController.OnValidate failed ({(ex.InnerException ?? ex).Message}), so GameObject entries were not expanded into their components.";
                        SkillsLogger.LogWarning($"[netcode_object:component_controller_configure] {expansionWarning}");
                    }
                }

                EditorUtility.SetDirty(comp);
                WorkflowManager.SnapshotObject(comp);

                var finalList = componentsField.GetValue(comp) as IList;
                var entries = new List<object>();
                if (finalList != null)
                {
                    var compField = entryType.GetField("Component", BindingFlags.Public | BindingFlags.Instance);
                    var invertField = entryType.GetField("InvertEnabled", BindingFlags.Public | BindingFlags.Instance);
                    foreach (var e in finalList)
                    {
                        var compObj = compField?.GetValue(e) as UnityEngine.Object;
                        entries.Add(new
                        {
                            component = compObj != null ? compObj.GetType().Name : null,
                            gameObject = compObj is Component c ? c.gameObject.name : compObj?.name,
                            invertEnabled = invertField != null ? (bool)(invertField.GetValue(e) ?? false) : false
                        });
                    }
                }

                return new
                {
                    success = true,
                    startEnabled = SafeGetMemberValue(startEnabledField, comp) as bool?,
                    componentCount = finalList?.Count ?? 0,
                    entries,
                    resolvedTargets,
                    missingTargets = missingTargets.Count > 0 ? missingTargets : null,
                    warning = expansionWarning
                };
            }
            catch (Exception ex)
            {
                return new { error = $"Failed to configure ComponentController via reflection: {ex.Message}" };
            }
#endif
        }

        // ==================================================================================
        // Internal helpers
        // ==================================================================================

#if NETCODE_GAMEOBJECTS
        private static NetworkManager FindManager(string name)
        {
            var all = FindHelper.FindAll<NetworkManager>(includeInactive: true);
            if (all.Length == 0) return null;
            if (string.IsNullOrEmpty(name)) return all[0];
            return all.FirstOrDefault(n => string.Equals(n.gameObject.name, name, StringComparison.Ordinal))
                ?? all.FirstOrDefault(n => string.Equals(n.gameObject.name, name, StringComparison.OrdinalIgnoreCase));
        }

        // ---- NGO 2.5+ reflection gate (AttachableBehaviour / AttachableNode / ComponentController) ----
        // These types sit in the same [2.0,3.0) versionDefine window (NETCODE_GAMEOBJECTS) as the rest
        // of this file, so without editing the asmdef's versionDefines there is no compile-time symbol
        // exclusive to "2.5+" to branch on. Looking types up by name instead means every skill above
        // degrades to No25Features() on NGO 2.0–2.4.x rather than failing to compile — the same tradeoff DOTweenReflectionHelper makes for DOTween Pro-only features.
        private const string AttachableBehaviourTypeName = "Unity.Netcode.Components.AttachableBehaviour";
        private const string AttachableNodeTypeName = "AttachableNode"; // NGO puts this type in the global namespace
        private const string ComponentControllerTypeName = "Unity.Netcode.Components.ComponentController";

        private static Type ResolveAttachableBehaviourType() => SkillsCommon.FindTypeByName(AttachableBehaviourTypeName);
        private static Type ResolveAttachableNodeType() => SkillsCommon.FindTypeByName(AttachableNodeTypeName);
        private static Type ResolveComponentControllerType() => SkillsCommon.FindTypeByName(ComponentControllerTypeName);

        private static bool Has25Features() =>
            ResolveAttachableBehaviourType() != null &&
            ResolveAttachableNodeType() != null &&
            ResolveComponentControllerType() != null;

        private static object No25Features(string skillName) => new
        {
            error = $"{skillName} requires the Netcode for GameObjects 2.5.0+ attachment/component-toggle helpers " +
                    "(AttachableBehaviour, AttachableNode, ComponentController — added in NGO 2.5.0). " +
                    "Call netcode:version to check the installed version, then install via Window > Package Manager > Netcode for GameObjects."
        };

        private static object SafeGetMemberValue(MemberInfo member, object instance)
        {
            if (member == null || instance == null) return null;
            try
            {
                if (member is FieldInfo f) return f.GetValue(instance);
                if (member is PropertyInfo p) return p.GetValue(instance);
            }
            catch { /* tolerate field-layout drift across versions */ }
            return null;
        }
#endif

        /// <summary>Strips prerelease/build suffixes (e.g. "2.5.0-pre.1" -&gt; "2.5.0") so System.Version can parse it.</summary>
        private static string StripPrereleaseSuffix(string version)
        {
            if (string.IsNullOrEmpty(version)) return null;
            int cut = version.Length;
            for (int i = 0; i < version.Length; i++)
            {
                if (!char.IsDigit(version[i]) && version[i] != '.') { cut = i; break; }
            }
            var core = version.Substring(0, cut).Trim('.');
            return string.IsNullOrEmpty(core) ? null : core;
        }
    }
}

// Producer:Betsy
