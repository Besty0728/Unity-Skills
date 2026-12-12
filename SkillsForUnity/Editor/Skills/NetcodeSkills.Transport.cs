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
        // 2. Transport configuration (4 skills)
        // ==================================================================================

        public static object SetTransportAddress(
            string address,
            int port,
            string serverListenAddress = null,
            string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (Validate.Required(address, "address") is object addrErr) return addrErr;
            if (Validate.InRange(port, 1, 65535, "port") is object portErr) return portErr;

            var nm = FindManager(name);
            if (nm == null) return new { error = "NetworkManager not found." };
            var utp = nm.GetComponent<UnityTransport>();
            if (utp == null) return new { error = "UnityTransport not found on NetworkManager." };

            Undo.RecordObject(utp, "Set Transport Address");
            utp.SetConnectionData(address, (ushort)port, serverListenAddress);
            EditorUtility.SetDirty(utp);
            WorkflowManager.SnapshotObject(utp);

            return new
            {
                success = true,
                address = utp.ConnectionData.Address,
                port = (int)utp.ConnectionData.Port,
                serverListenAddress = utp.ConnectionData.ServerListenAddress
            };
#endif
        }

        public static object SetRelayServerData(
            string address,
            int port,
            string allocationIdBase64,
            string keyBase64,
            string connectionDataBase64,
            string hostConnectionDataBase64 = null,
            bool isSecure = false,
            string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (Validate.Required(address, "address") is object e1) return e1;
            if (Validate.InRange(port, 1, 65535, "port") is object e2) return e2;
            if (Validate.Required(allocationIdBase64, "allocationIdBase64") is object e3) return e3;
            if (Validate.Required(keyBase64, "keyBase64") is object e4) return e4;
            if (Validate.Required(connectionDataBase64, "connectionDataBase64") is object e5) return e5;

            var nm = FindManager(name);
            if (nm == null) return new { error = "NetworkManager not found." };
            var utp = nm.GetComponent<UnityTransport>();
            if (utp == null) return new { error = "UnityTransport not found on NetworkManager." };

            byte[] alloc, key, conn, hostConn = null;
            try
            {
                alloc = Convert.FromBase64String(allocationIdBase64);
                key = Convert.FromBase64String(keyBase64);
                conn = Convert.FromBase64String(connectionDataBase64);
                if (!string.IsNullOrEmpty(hostConnectionDataBase64))
                    hostConn = Convert.FromBase64String(hostConnectionDataBase64);
            }
            catch (FormatException ex)
            {
                return new { error = $"Base64 decode failed: {ex.Message}" };
            }

            Undo.RecordObject(utp, "Set Relay Server Data");
            utp.SetRelayServerData(address, (ushort)port, alloc, key, conn, hostConn, isSecure);
            EditorUtility.SetDirty(utp);
            WorkflowManager.SnapshotObject(utp);
            return new { success = true, address, port, isSecure };
#endif
        }

        public static object SetDebugSimulator(
            int packetDelay = 0,
            int packetJitter = 0,
            int dropRate = 0,
            string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (Validate.InRange(packetDelay, 0, 5000, "packetDelay") is object e1) return e1;
            if (Validate.InRange(packetJitter, 0, 5000, "packetJitter") is object e2) return e2;
            if (Validate.InRange(dropRate, 0, 100, "dropRate") is object e3) return e3;

            // UnityTransport.DebugSimulator / SetDebugSimulatorParameters are [Obsolete] no-ops from 2.2.0 and a compile error in 3.x, so nothing is written.
            return new
            {
                error = "UnityTransport's debug simulator has been non-functional since Netcode for GameObjects 2.2.0 " +
                        "(its Inspector section was removed and its members do nothing), so this skill changes nothing. " +
                        "Use the Network Simulator component from the Multiplayer Tools package (com.unity.multiplayer.tools) " +
                        "to test latency, jitter and packet loss.",
                errorCode = SkillErrorCode.SkillError.ToWireString(),
                retryStrategy = SkillErrorResponse.Abort,
                suggestedFixes = new[]
                {
                    new SuggestedFix
                    {
                        action = "retry",
                        skill = "package",
                        args = new { action = "list" },
                        reason = "Check whether com.unity.multiplayer.tools is already part of the project."
                    },
                    new SuggestedFix
                    {
                        action = "ask_user",
                        reason = "Adding the Multiplayer Tools package to get the Network Simulator is the user's call."
                    }
                }
            };
#endif
        }

        public static object GetTransportInfo(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var nm = FindManager(name);
            if (nm == null) return new { found = false, error = "NetworkManager not found." };
            var transport = nm.NetworkConfig?.NetworkTransport;
            if (transport == null) return new { found = false, error = "NetworkTransport not assigned." };

            var utp = transport as UnityTransport;
            if (utp == null)
            {
                return new { found = true, type = transport.GetType().Name, isUnityTransport = false };
            }

            bool relayActive = utp.Protocol == UnityTransport.ProtocolType.RelayUnityTransport;
            if (relayActive)
            {
                // ConnectionData.Address/Port are direct-connect fields that SetRelayServerData never touches;
                // after switching to Relay they still hold whatever direct-connect values were configured before
                // (or UnityTransport's defaults) — reporting them here would read as "current connection" when they are neither current nor in use.
                return new
                {
                    found = true,
                    type = nameof(UnityTransport),
                    isUnityTransport = true,
                    protocol = utp.Protocol.ToString(),
                    address = (string)null,
                    port = (int?)null,
                    serverListenAddress = (string)null,
                    note = "Protocol is RelayUnityTransport (set via netcode:relay); the direct-connect address/port are not used and UnityTransport exposes no public getter for the active relay allocation, so they are omitted rather than shown stale."
                };
            }

            return new
            {
                found = true,
                type = nameof(UnityTransport),
                isUnityTransport = true,
                protocol = utp.Protocol.ToString(),
                address = utp.ConnectionData.Address,
                port = (int)utp.ConnectionData.Port,
                serverListenAddress = utp.ConnectionData.ServerListenAddress
            };
#endif
        }

        // ==================================================================================
        // 3. NetworkObject management (5 skills)
        // ==================================================================================

        public static object AddNetworkObject(
            string name = null,
            int instanceId = 0,
            string path = null,
            bool? alwaysReplicateAsRoot = null,
            bool? synchronizeTransform = null,
            bool? activeSceneSynchronization = null,
            bool? spawnWithObservers = null,
            bool? dontDestroyWithOwner = null,
            bool? autoObjectParentSync = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var existing = go.GetComponent<NetworkObject>();
            if (existing != null)
                return new { error = $"GameObject '{go.name}' already has a NetworkObject (entityId={UnityObjectIdUtility.GetEntityId(existing)}, instanceId={UnityObjectIdUtility.GetObjectId(existing)})." };

            var no = Undo.AddComponent<NetworkObject>(go);
            if (alwaysReplicateAsRoot.HasValue) no.AlwaysReplicateAsRoot = alwaysReplicateAsRoot.Value;
            if (synchronizeTransform.HasValue) no.SynchronizeTransform = synchronizeTransform.Value;
            if (activeSceneSynchronization.HasValue) no.ActiveSceneSynchronization = activeSceneSynchronization.Value;
            if (spawnWithObservers.HasValue) no.SpawnWithObservers = spawnWithObservers.Value;
            if (dontDestroyWithOwner.HasValue) no.DontDestroyWithOwner = dontDestroyWithOwner.Value;
            if (autoObjectParentSync.HasValue) no.AutoObjectParentSync = autoObjectParentSync.Value;

            EditorUtility.SetDirty(go);
            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                globalObjectIdHash = GetGlobalObjectIdHash(no)
            };
#endif
        }

        public static object ConfigureNetworkObject(
            string name = null,
            int instanceId = 0,
            string path = null,
            bool? alwaysReplicateAsRoot = null,
            bool? synchronizeTransform = null,
            bool? activeSceneSynchronization = null,
            bool? sceneMigrationSynchronization = null,
            bool? spawnWithObservers = null,
            bool? dontDestroyWithOwner = null,
            bool? autoObjectParentSync = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;
            var no = go.GetComponent<NetworkObject>();
            if (no == null) return new { error = $"'{go.name}' has no NetworkObject component. Use netcode_object:add_component first." };

            Undo.RecordObject(no, "Configure NetworkObject");
            var applied = new Dictionary<string, object>();
            if (alwaysReplicateAsRoot.HasValue) { no.AlwaysReplicateAsRoot = alwaysReplicateAsRoot.Value; applied["alwaysReplicateAsRoot"] = alwaysReplicateAsRoot.Value; }
            if (synchronizeTransform.HasValue) { no.SynchronizeTransform = synchronizeTransform.Value; applied["synchronizeTransform"] = synchronizeTransform.Value; }
            if (activeSceneSynchronization.HasValue) { no.ActiveSceneSynchronization = activeSceneSynchronization.Value; applied["activeSceneSynchronization"] = activeSceneSynchronization.Value; }
            if (sceneMigrationSynchronization.HasValue) { no.SceneMigrationSynchronization = sceneMigrationSynchronization.Value; applied["sceneMigrationSynchronization"] = sceneMigrationSynchronization.Value; }
            if (spawnWithObservers.HasValue) { no.SpawnWithObservers = spawnWithObservers.Value; applied["spawnWithObservers"] = spawnWithObservers.Value; }
            if (dontDestroyWithOwner.HasValue) { no.DontDestroyWithOwner = dontDestroyWithOwner.Value; applied["dontDestroyWithOwner"] = dontDestroyWithOwner.Value; }
            if (autoObjectParentSync.HasValue) { no.AutoObjectParentSync = autoObjectParentSync.Value; applied["autoObjectParentSync"] = autoObjectParentSync.Value; }

            EditorUtility.SetDirty(no);
            WorkflowManager.SnapshotObject(no);
            return new { success = true, applied };
#endif
        }

        public static object RemoveNetworkObject(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;
            var no = go.GetComponent<NetworkObject>();
            if (no == null) return new { error = $"'{go.name}' has no NetworkObject component." };
            if (Application.isPlaying && no.IsSpawned)
                return new { error = $"NetworkObject '{go.name}' is currently spawned. Despawn before removing the component." };

            if (!WorkflowManager.DeleteSceneObject(no))
                return new { error = $"Failed to capture and remove NetworkObject from '{go.name}'." };
            return new { success = true };
#endif
        }

        public static object ListNetworkObjects(bool includeInactive = true)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var all = FindHelper.FindAll<NetworkObject>(includeInactive: includeInactive);
            var list = all.Select(no => new
            {
                name = no.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(no.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(no.gameObject),
                globalObjectIdHash = GetGlobalObjectIdHash(no),
                isSpawned = Application.isPlaying && no.IsSpawned,
                networkObjectId = Application.isPlaying && no.IsSpawned ? (ulong?)no.NetworkObjectId : null,
                ownerClientId = Application.isPlaying && no.IsSpawned ? (ulong?)no.OwnerClientId : null,
                isPlayerObject = Application.isPlaying && no.IsSpawned && no.IsPlayerObject,
                activeInHierarchy = no.gameObject.activeInHierarchy,
                path = GameObjectFinder.GetPath(no.gameObject)
            }).ToArray();

            return new { count = list.Length, objects = list };
#endif
        }

        public static object GetNetworkObjectInfo(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return new { found = false, error = SkillResultHelper.TryGetError(findErr, out var message) ? message : "GameObject not found." };
            var no = go.GetComponent<NetworkObject>();
            if (no == null) return new { found = false, error = $"'{go.name}' has no NetworkObject." };

            return new
            {
                found = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                globalObjectIdHash = GetGlobalObjectIdHash(no),
                alwaysReplicateAsRoot = no.AlwaysReplicateAsRoot,
                synchronizeTransform = no.SynchronizeTransform,
                activeSceneSynchronization = no.ActiveSceneSynchronization,
                sceneMigrationSynchronization = no.SceneMigrationSynchronization,
                spawnWithObservers = no.SpawnWithObservers,
                dontDestroyWithOwner = no.DontDestroyWithOwner,
                autoObjectParentSync = no.AutoObjectParentSync,
                isSpawned = Application.isPlaying && no.IsSpawned,
                networkObjectId = Application.isPlaying && no.IsSpawned ? (ulong?)no.NetworkObjectId : null,
                ownerClientId = Application.isPlaying && no.IsSpawned ? (ulong?)no.OwnerClientId : null,
                isPlayerObject = Application.isPlaying && no.IsSpawned && no.IsPlayerObject,
                isOwner = Application.isPlaying && no.IsOwner,
                path = GameObjectFinder.GetPath(go)
            };
#endif
        }

        // ==================================================================================
        // 4. NetworkPrefabsList (5 skills)
        // ==================================================================================

        public static object CreatePrefabsList(string path, bool assignToManager = true, string managerName = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (Validate.SafePath(path, "path") is object pathErr) return pathErr;
            if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase))
                return new { error = "path must end with '.asset'." };

            if (AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(path) != null)
                return new { error = $"Asset already exists at {path}." };

            Validate.EnsureDirectoryExists(path);
            var list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
            AssetDatabase.CreateAsset(list, path);
            AssetDatabase.SaveAssets();

            bool assigned = false;
            if (assignToManager)
            {
                var nm = FindManager(managerName);
                if (nm != null)
                {
                    if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();
                    Undo.RecordObject(nm, "Assign NetworkPrefabsList");
                    if (nm.NetworkConfig.Prefabs.NetworkPrefabsLists == null)
                        nm.NetworkConfig.Prefabs.NetworkPrefabsLists = new List<NetworkPrefabsList>();
                    if (!nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(list))
                        nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(list);
                    EditorUtility.SetDirty(nm);
                    assigned = true;
                }
            }

            WorkflowManager.SnapshotObject(list, SnapshotType.Created);
            return new { success = true, path, assignedToManager = assigned };
#endif
        }

        public static object AddToPrefabsList(
            string listPath,
            string prefabPath,
            string overrideMode = "None",
            string sourcePrefabPath = null,
            uint sourceHash = 0,
            string targetPrefabPath = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (Validate.Required(listPath, "listPath") is object e1) return e1;
            if (Validate.Required(prefabPath, "prefabPath") is object e2) return e2;
            if (!Enum.TryParse<NetworkPrefabOverride>(overrideMode, true, out var ovr))
                return new { error = $"Invalid overrideMode '{overrideMode}'. Valid: None, Prefab, Hash." };

            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(listPath);
            if (list == null) return new { error = $"NetworkPrefabsList not found at {listPath}." };

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return new { error = $"Prefab not found at {prefabPath}." };
            if (prefab.GetComponent<NetworkObject>() == null)
                return new { error = $"Prefab '{prefab.name}' has no NetworkObject. Add it first via netcode_object:add_component." };

            var np = new NetworkPrefab { Override = ovr, Prefab = prefab };
            if (ovr == NetworkPrefabOverride.Prefab)
            {
                if (string.IsNullOrEmpty(sourcePrefabPath))
                    return new { error = "sourcePrefabPath required when overrideMode=Prefab." };
                np.SourcePrefabToOverride = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePrefabPath);
                if (np.SourcePrefabToOverride == null) return new { error = $"sourcePrefab not found at {sourcePrefabPath}." };
                if (string.IsNullOrEmpty(targetPrefabPath)) return new { error = "targetPrefabPath required when overrideMode=Prefab." };
                np.OverridingTargetPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(targetPrefabPath);
                if (np.OverridingTargetPrefab == null) return new { error = $"targetPrefab not found at {targetPrefabPath}." };
            }
            else if (ovr == NetworkPrefabOverride.Hash)
            {
                if (sourceHash == 0) return new { error = "sourceHash required (nonzero) when overrideMode=Hash." };
                np.SourceHashToOverride = sourceHash;
                if (string.IsNullOrEmpty(targetPrefabPath)) return new { error = "targetPrefabPath required when overrideMode=Hash." };
                np.OverridingTargetPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(targetPrefabPath);
                if (np.OverridingTargetPrefab == null) return new { error = $"targetPrefab not found at {targetPrefabPath}." };
            }

            if (list.Contains(prefab))
                return new { error = $"Prefab '{prefab.name}' already in list." };

            Undo.RecordObject(list, "Add to NetworkPrefabsList");
            list.Add(np);
            EditorUtility.SetDirty(list);
            AssetDatabase.SaveAssets();
            WorkflowManager.SnapshotObject(list);

            return new { success = true, count = list.PrefabList.Count };
#endif
        }

        public static object RemoveFromPrefabsList(string listPath, string prefabPath)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(listPath);
            if (list == null) return new { error = $"NetworkPrefabsList not found at {listPath}." };
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return new { error = $"Prefab not found at {prefabPath}." };

            var entry = list.PrefabList.FirstOrDefault(p => p.Prefab == prefab);
            if (entry == null) return new { error = $"Prefab '{prefab.name}' not in list." };

            Undo.RecordObject(list, "Remove from NetworkPrefabsList");
            list.Remove(entry);
            EditorUtility.SetDirty(list);
            AssetDatabase.SaveAssets();
            WorkflowManager.SnapshotObject(list);

            return new { success = true, count = list.PrefabList.Count };
#endif
        }

        public static object ListNetworkPrefabs(string listPath)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(listPath);
            if (list == null) return new { error = $"NetworkPrefabsList not found at {listPath}." };

            var entries = list.PrefabList.Select(p => new
            {
                prefab = p.Prefab != null ? p.Prefab.name : null,
                overrideMode = p.Override.ToString(),
                sourcePrefab = p.SourcePrefabToOverride != null ? p.SourcePrefabToOverride.name : null,
                sourceHash = p.SourceHashToOverride,
                targetPrefab = p.OverridingTargetPrefab != null ? p.OverridingTargetPrefab.name : null,
                sourceGlobalHash = SafeSourceHash(p),
                targetGlobalHash = SafeTargetHash(p)
            }).ToArray();
            return new { count = entries.Length, entries };
#endif
        }

#if NETCODE_GAMEOBJECTS
        private static uint GetGlobalObjectIdHash(NetworkObject networkObject)
        {
            return networkObject != null ? networkObject.PrefabIdHash : 0;
        }

        private static uint SafeSourceHash(NetworkPrefab p)
        {
            try { return p.SourcePrefabGlobalObjectIdHash; } catch { return 0; }
        }
        private static uint SafeTargetHash(NetworkPrefab p)
        {
            try { return p.TargetPrefabGlobalObjectIdHash; } catch { return 0; }
        }
#endif

        public static object SetPlayerPrefab(string prefabPath, string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (Validate.Required(prefabPath, "prefabPath") is object e) return e;

            var nm = FindManager(name);
            if (nm == null) return new { error = "NetworkManager not found." };
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) return new { error = $"Prefab not found at {prefabPath}." };
            if (prefab.GetComponent<NetworkObject>() == null)
                return new { error = $"Prefab '{prefab.name}' has no NetworkObject. Add it first." };

            Undo.RecordObject(nm, "Set PlayerPrefab");
            if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();
            nm.NetworkConfig.PlayerPrefab = prefab;
            EditorUtility.SetDirty(nm);
            WorkflowManager.SnapshotObject(nm);

            var lists = nm.NetworkConfig.Prefabs?.NetworkPrefabsLists;
            bool inList = lists != null && lists.Any(l => l != null && l.Contains(prefab));

            return new
            {
                success = true,
                prefab = prefab.name,
                prefabInList = inList,
                warning = inList ? null : "PlayerPrefab is not in any assigned NetworkPrefabsList; NetworkManager registers it on its own when it starts, but listing it keeps the registration explicit and allows an override."
            };
#endif
        }
    }
}

// Producer:Betsy
