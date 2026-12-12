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
        // 5. Components (6 skills)
        // ==================================================================================

        public static object AddNetworkTransform(
            string name = null,
            int instanceId = 0,
            string path = null,
            bool? interpolate = null,
            bool? inLocalSpace = null,
            bool? syncPositionX = null, bool? syncPositionY = null, bool? syncPositionZ = null,
            bool? syncRotAngleX = null, bool? syncRotAngleY = null, bool? syncRotAngleZ = null,
            bool? syncScaleX = null, bool? syncScaleY = null, bool? syncScaleZ = null,
            bool? useHalfFloatPrecision = null,
            bool? useQuaternionSynchronization = null,
            bool? useQuaternionCompression = null,
            bool? slerpPosition = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;
            if (go.GetComponent<NetworkObject>() == null)
                return new { error = $"'{go.name}' lacks a NetworkObject component. Add one first (NetworkTransform requires NetworkBehaviour's NetworkObject)." };
            if (go.GetComponent<NetworkTransform>() != null)
                return new { error = $"'{go.name}' already has a NetworkTransform." };

            var nt = Undo.AddComponent<NetworkTransform>(go);
            ApplyNetworkTransformFields(nt, interpolate, inLocalSpace,
                syncPositionX, syncPositionY, syncPositionZ,
                syncRotAngleX, syncRotAngleY, syncRotAngleZ,
                syncScaleX, syncScaleY, syncScaleZ,
                useHalfFloatPrecision, useQuaternionSynchronization, useQuaternionCompression, slerpPosition);

            EditorUtility.SetDirty(go);
            WorkflowManager.SnapshotObject(go);
            return new { success = true };
#endif
        }

        public static object ConfigureNetworkTransform(
            string name = null,
            int instanceId = 0,
            string path = null,
            bool? interpolate = null,
            bool? inLocalSpace = null,
            bool? syncPositionX = null, bool? syncPositionY = null, bool? syncPositionZ = null,
            bool? syncRotAngleX = null, bool? syncRotAngleY = null, bool? syncRotAngleZ = null,
            bool? syncScaleX = null, bool? syncScaleY = null, bool? syncScaleZ = null,
            bool? useHalfFloatPrecision = null,
            bool? useQuaternionSynchronization = null,
            bool? useQuaternionCompression = null,
            bool? slerpPosition = null,
            float? positionThreshold = null,
            float? rotAngleThreshold = null,
            float? scaleThreshold = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;
            var nt = go.GetComponent<NetworkTransform>();
            if (nt == null) return new { error = $"'{go.name}' has no NetworkTransform." };

            Undo.RecordObject(nt, "Configure NetworkTransform");
            ApplyNetworkTransformFields(nt, interpolate, inLocalSpace,
                syncPositionX, syncPositionY, syncPositionZ,
                syncRotAngleX, syncRotAngleY, syncRotAngleZ,
                syncScaleX, syncScaleY, syncScaleZ,
                useHalfFloatPrecision, useQuaternionSynchronization, useQuaternionCompression, slerpPosition);
            if (positionThreshold.HasValue) nt.PositionThreshold = positionThreshold.Value;
            if (rotAngleThreshold.HasValue) nt.RotAngleThreshold = rotAngleThreshold.Value;
            if (scaleThreshold.HasValue) nt.ScaleThreshold = scaleThreshold.Value;

            EditorUtility.SetDirty(nt);
            WorkflowManager.SnapshotObject(nt);
            return new { success = true };
#endif
        }

#if NETCODE_GAMEOBJECTS
        private static void ApplyNetworkTransformFields(
            NetworkTransform nt,
            bool? interpolate, bool? inLocalSpace,
            bool? syncPositionX, bool? syncPositionY, bool? syncPositionZ,
            bool? syncRotAngleX, bool? syncRotAngleY, bool? syncRotAngleZ,
            bool? syncScaleX, bool? syncScaleY, bool? syncScaleZ,
            bool? useHalfFloatPrecision,
            bool? useQuaternionSynchronization,
            bool? useQuaternionCompression,
            bool? slerpPosition)
        {
            if (interpolate.HasValue) nt.Interpolate = interpolate.Value;
            if (inLocalSpace.HasValue) nt.InLocalSpace = inLocalSpace.Value;
            if (syncPositionX.HasValue) nt.SyncPositionX = syncPositionX.Value;
            if (syncPositionY.HasValue) nt.SyncPositionY = syncPositionY.Value;
            if (syncPositionZ.HasValue) nt.SyncPositionZ = syncPositionZ.Value;
            if (syncRotAngleX.HasValue) nt.SyncRotAngleX = syncRotAngleX.Value;
            if (syncRotAngleY.HasValue) nt.SyncRotAngleY = syncRotAngleY.Value;
            if (syncRotAngleZ.HasValue) nt.SyncRotAngleZ = syncRotAngleZ.Value;
            if (syncScaleX.HasValue) nt.SyncScaleX = syncScaleX.Value;
            if (syncScaleY.HasValue) nt.SyncScaleY = syncScaleY.Value;
            if (syncScaleZ.HasValue) nt.SyncScaleZ = syncScaleZ.Value;
            if (useHalfFloatPrecision.HasValue) nt.UseHalfFloatPrecision = useHalfFloatPrecision.Value;
            if (useQuaternionSynchronization.HasValue) nt.UseQuaternionSynchronization = useQuaternionSynchronization.Value;
            if (useQuaternionCompression.HasValue) nt.UseQuaternionCompression = useQuaternionCompression.Value;
            if (slerpPosition.HasValue) nt.SlerpPosition = slerpPosition.Value;
        }
#endif

        public static object AddNetworkRigidbody(
            string name = null,
            int instanceId = 0,
            string path = null,
            bool useRigidbody2D = false,
            bool? useRigidBodyForMotion = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;
            if (go.GetComponent<NetworkObject>() == null)
                return new { error = $"'{go.name}' lacks a NetworkObject component. Add one first." };

            // NGO compiles NetworkRigidbody / NetworkRigidbody2D only when the matching built-in physics module is
            // enabled (its own COM_UNITY_MODULES_* version defines, mirrored in UnitySkills.Editor.asmdef); referencing
            // them unguarded broke compilation of the whole package in projects without that module.
            if (useRigidbody2D)
            {
#if COM_UNITY_MODULES_PHYSICS2D
                if (go.GetComponent<Rigidbody2D>() == null)
                    return new { error = $"'{go.name}' lacks a Rigidbody2D. Add it before NetworkRigidbody2D." };
                if (go.GetComponent<NetworkRigidbody2D>() != null)
                    return new { error = $"'{go.name}' already has a NetworkRigidbody2D." };
                var nrb2d = Undo.AddComponent<NetworkRigidbody2D>(go);
                if (useRigidBodyForMotion.HasValue) nrb2d.UseRigidBodyForMotion = useRigidBodyForMotion.Value;
                EditorUtility.SetDirty(go);
                WorkflowManager.SnapshotObject(go);
                return new { success = true, type = nameof(NetworkRigidbody2D) };
#else
                return NoBuiltInModule("com.unity.modules.physics2d", "NetworkRigidbody2D");
#endif
            }
            else
            {
#if COM_UNITY_MODULES_PHYSICS
                if (go.GetComponent<Rigidbody>() == null)
                    return new { error = $"'{go.name}' lacks a Rigidbody. Add it before NetworkRigidbody." };
                if (go.GetComponent<NetworkRigidbody>() != null)
                    return new { error = $"'{go.name}' already has a NetworkRigidbody." };
                var nrb = Undo.AddComponent<NetworkRigidbody>(go);
                if (useRigidBodyForMotion.HasValue) nrb.UseRigidBodyForMotion = useRigidBodyForMotion.Value;
                EditorUtility.SetDirty(go);
                WorkflowManager.SnapshotObject(go);
                return new { success = true, type = nameof(NetworkRigidbody) };
#else
                return NoBuiltInModule("com.unity.modules.physics", "NetworkRigidbody");
#endif
            }
#endif
        }

        public static object AddNetworkAnimator(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;
            if (go.GetComponent<NetworkObject>() == null)
                return new { error = $"'{go.name}' lacks a NetworkObject component." };
#if COM_UNITY_MODULES_ANIMATION
            if (go.GetComponent<Animator>() == null)
                return new { error = $"'{go.name}' lacks an Animator. Add one first." };
            if (go.GetComponent<NetworkAnimator>() != null)
                return new { error = $"'{go.name}' already has a NetworkAnimator." };

            Undo.AddComponent<NetworkAnimator>(go);
            EditorUtility.SetDirty(go);
            WorkflowManager.SnapshotObject(go);
            return new { success = true };
#else
            return NoBuiltInModule("com.unity.modules.animation", "NetworkAnimator");
#endif
#endif
        }

        public static object AddNetworkBehaviourScript(
            string className,
            string path,
            bool includeRpc = true,
            bool includeNetworkVariable = true,
            bool includeOwnershipCallbacks = false,
            bool includePreDespawn = false,
            string namespaceName = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (Validate.Required(className, "className") is object e1) return e1;
            if (Validate.SafePath(path, "path") is object e2) return e2;
            if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                return new { error = "path must end with '.cs'." };
            if (System.IO.File.Exists(path))
                return new { error = $"File already exists at {path}." };
            if (includePreDespawn && !Has25Features())
                return new { error = "includePreDespawn requires Netcode for GameObjects 2.5.0+ (NetworkBehaviour.OnNetworkPreDespawn was added in 2.5.0). Call netcode:version to check the installed version, or generate without includePreDespawn." };

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("using Unity.Netcode;");
            sb.AppendLine("using UnityEngine;");
            sb.AppendLine();
            bool hasNs = !string.IsNullOrEmpty(namespaceName);
            if (hasNs) { sb.AppendLine($"namespace {namespaceName}"); sb.AppendLine("{"); }

            string indent = hasNs ? "    " : "";
            sb.AppendLine($"{indent}public class {className} : NetworkBehaviour");
            sb.AppendLine($"{indent}{{");

            if (includeNetworkVariable)
            {
                sb.AppendLine($"{indent}    // NetworkVariable — declared at field scope (required by ILPP).");
                sb.AppendLine($"{indent}    public NetworkVariable<int> ExampleValue = new NetworkVariable<int>(");
                sb.AppendLine($"{indent}        0,");
                sb.AppendLine($"{indent}        NetworkVariableReadPermission.Everyone,");
                sb.AppendLine($"{indent}        NetworkVariableWritePermission.Server);");
                sb.AppendLine();
            }

            sb.AppendLine($"{indent}    public override void OnNetworkSpawn()");
            sb.AppendLine($"{indent}    {{");
            sb.AppendLine($"{indent}        base.OnNetworkSpawn();");
            if (includeNetworkVariable)
            {
                sb.AppendLine($"{indent}        ExampleValue.OnValueChanged += OnExampleValueChanged;");
                sb.AppendLine($"{indent}        if (IsServer) ExampleValue.Value = 100;");
            }
            sb.AppendLine($"{indent}        // TODO: init local player state inside `if (IsOwner) {{ ... }}`");
            sb.AppendLine($"{indent}    }}");
            sb.AppendLine();

            if (includePreDespawn)
            {
                sb.AppendLine($"{indent}    public override void OnNetworkPreDespawn()");
                sb.AppendLine($"{indent}    {{");
                sb.AppendLine($"{indent}        // NGO 2.5+: runs before OnNetworkDespawn for this NetworkObject and all its NetworkBehaviours.");
                sb.AppendLine($"{indent}        base.OnNetworkPreDespawn();");
                sb.AppendLine($"{indent}    }}");
                sb.AppendLine();
            }

            sb.AppendLine($"{indent}    public override void OnNetworkDespawn()");
            sb.AppendLine($"{indent}    {{");
            if (includeNetworkVariable)
                sb.AppendLine($"{indent}        ExampleValue.OnValueChanged -= OnExampleValueChanged;");
            sb.AppendLine($"{indent}        base.OnNetworkDespawn();");
            sb.AppendLine($"{indent}    }}");

            if (includeNetworkVariable)
            {
                sb.AppendLine();
                sb.AppendLine($"{indent}    private void OnExampleValueChanged(int oldVal, int newVal) {{ /* UI / FX */ }}");
            }

            if (includeOwnershipCallbacks)
            {
                sb.AppendLine();
                sb.AppendLine($"{indent}    public override void OnGainedOwnership() {{ base.OnGainedOwnership(); }}");
                sb.AppendLine($"{indent}    public override void OnLostOwnership() {{ base.OnLostOwnership(); }}");
            }

            if (includeRpc)
            {
                sb.AppendLine();
                sb.AppendLine($"{indent}    // Client -> Server request");
                sb.AppendLine($"{indent}    [Rpc(SendTo.Server)]");
                sb.AppendLine($"{indent}    public void DoSomethingServerRpc(int payload, RpcParams rpcParams = default)");
                sb.AppendLine($"{indent}    {{");
                sb.AppendLine($"{indent}        // Optional owner check: rpcParams.Receive.SenderClientId == OwnerClientId");
                if (includeNetworkVariable)
                    sb.AppendLine($"{indent}        ExampleValue.Value += payload;");
                sb.AppendLine($"{indent}    }}");
                sb.AppendLine();
                sb.AppendLine($"{indent}    // Server -> clients broadcast");
                sb.AppendLine($"{indent}    [Rpc(SendTo.ClientsAndHost)]");
                sb.AppendLine($"{indent}    public void NotifyClientsRpc(int payload) {{ /* play fx / update UI */ }}");
            }

            sb.AppendLine($"{indent}}}");
            if (hasNs) sb.AppendLine("}");

            Validate.EnsureDirectoryExists(path);
            System.IO.File.WriteAllText(path, sb.ToString());
            AssetDatabase.Refresh();
            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
            if (asset != null) WorkflowManager.SnapshotObject(asset, SnapshotType.Created);
            return new { success = true, path, className };
#endif
        }

        public static object ListNetworkBehaviours(bool includeInactive = true)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var all = FindHelper.FindAll<NetworkBehaviour>(includeInactive: includeInactive);
            var list = all.Select(nb => new
            {
                type = nb.GetType().Name,
                gameObject = nb.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(nb.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(nb.gameObject),
                isSpawned = Application.isPlaying && nb.IsSpawned,
                isOwner = Application.isPlaying && nb.IsOwner
            }).ToArray();
            return new { count = list.Length, behaviours = list };
#endif
        }

        // ==================================================================================
        // 6. Scene & spawn queries (3 skills)
        // ==================================================================================

        public static object ConfigureSceneManagement(
            string name = null,
            bool? enable = null,
            int? timeout = null,
            string clientSynchronizationMode = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var nm = FindManager(name);
            if (nm == null) return new { error = "NetworkManager not found." };
            if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();

            Undo.RecordObject(nm, "Configure Scene Management");
            var applied = new Dictionary<string, object>();
            if (enable.HasValue) { nm.NetworkConfig.EnableSceneManagement = enable.Value; applied["enableSceneManagement"] = enable.Value; }
            if (timeout.HasValue) { nm.NetworkConfig.LoadSceneTimeOut = timeout.Value; applied["loadSceneTimeOut"] = timeout.Value; }

            if (!string.IsNullOrEmpty(clientSynchronizationMode))
            {
                if (!Enum.TryParse<LoadSceneMode>(clientSynchronizationMode, true, out var mode))
                    return new { error = $"Invalid clientSynchronizationMode '{clientSynchronizationMode}'. Valid: Single, Additive." };
                if (Application.isPlaying && nm.SceneManager != null)
                {
                    nm.SceneManager.SetClientSynchronizationMode(mode);
                    applied["clientSynchronizationMode"] = mode.ToString();
                    applied["note"] = "Applied to live SceneManager (runtime).";
                }
                else
                {
                    applied["warning"] = "clientSynchronizationMode is a runtime call; requires NetworkManager to be started.";
                }
            }

            EditorUtility.SetDirty(nm);
            WorkflowManager.SnapshotObject(nm);
            return new { success = true, applied };
#endif
        }

        public static object GetSpawnManagerInfo(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Application.isPlaying)
                return new { running = false, error = "SpawnManager only accessible in PlayMode." };
            var nm = FindManager(name);
            if (nm == null) return new { running = false, error = "NetworkManager not found." };
            if (!nm.IsListening) return new { running = false, error = "NetworkManager is not started." };

            var sm = nm.SpawnManager;
            if (sm == null) return new { running = false, error = "SpawnManager not initialized." };

            var items = sm.SpawnedObjects.Values.Select(no => new
            {
                networkObjectId = no.NetworkObjectId,
                globalObjectIdHash = GetGlobalObjectIdHash(no),
                name = no.gameObject.name,
                ownerClientId = no.OwnerClientId,
                isPlayerObject = no.IsPlayerObject
            }).ToArray();

            return new { running = true, spawnedCount = items.Length, objects = items };
#endif
        }

        public static object GetSceneManagerInfo(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Application.isPlaying)
                return new { running = false, error = "SceneManager info only available in PlayMode." };
            var nm = FindManager(name);
            if (nm == null) return new { running = false, error = "NetworkManager not found." };
            if (!nm.IsListening) return new { running = false, error = "NetworkManager is not started." };
            if (nm.SceneManager == null) return new { running = false, error = "NetworkSceneManager not initialized (EnableSceneManagement=false?)." };

            var loaded = new List<object>();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                loaded.Add(new { name = s.name, isLoaded = s.isLoaded, buildIndex = s.buildIndex, isActive = s == SceneManager.GetActiveScene() });
            }
            return new
            {
                running = true,
                activeScene = SceneManager.GetActiveScene().name,
                loadedSceneCount = loaded.Count,
                loadedScenes = loaded
            };
#endif
        }

        // ==================================================================================
        // 7. Runtime control (5 skills, all flagged MayEnterPlayMode)
        // ==================================================================================

        public static object StartHost(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Application.isPlaying) return new { success = false, error = "StartHost requires PlayMode." };
            var nm = FindManager(name);
            if (nm == null) return new { success = false, error = "NetworkManager not found." };
            if (nm.IsListening) return new { success = false, error = "NetworkManager is already listening. Call netcode:shutdown first." };

            bool ok = nm.StartHost();
            return new { success = ok, isHost = nm.IsHost, isListening = nm.IsListening };
#endif
        }

        public static object StartServer(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Application.isPlaying) return new { success = false, error = "StartServer requires PlayMode." };
            var nm = FindManager(name);
            if (nm == null) return new { success = false, error = "NetworkManager not found." };
            if (nm.IsListening) return new { success = false, error = "NetworkManager is already listening." };

            bool ok = nm.StartServer();
            return new { success = ok, isServer = nm.IsServer, isListening = nm.IsListening };
#endif
        }

        public static object StartClient(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Application.isPlaying) return new { success = false, error = "StartClient requires PlayMode." };
            var nm = FindManager(name);
            if (nm == null) return new { success = false, error = "NetworkManager not found." };
            if (nm.IsListening) return new { success = false, error = "NetworkManager is already listening." };

            bool ok = nm.StartClient();
            return new { success = ok, isClient = nm.IsClient, isListening = nm.IsListening };
#endif
        }

        public static object Shutdown(bool discardMessageQueue = false, string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            if (!Application.isPlaying) return new { success = false, error = "Shutdown requires PlayMode." };
            var nm = FindManager(name);
            if (nm == null) return new { success = false, error = "NetworkManager not found." };
            if (!nm.IsListening) return new { success = true, noop = true, message = "NetworkManager is not listening; nothing to shutdown." };

            nm.Shutdown(discardMessageQueue);
            return new { success = true, shutdownInProgress = nm.ShutdownInProgress };
#endif
        }

        public static object GetStatus(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var nm = FindManager(name);
            if (nm == null) return new { error = "NetworkManager not found." };
            if (!Application.isPlaying)
                return new { isListening = false, note = "Not in PlayMode." };

            return new
            {
                isListening = nm.IsListening,
                isHost = nm.IsHost,
                isServer = nm.IsServer,
                isClient = nm.IsClient,
                isConnectedClient = nm.IsConnectedClient,
                localClientId = nm.LocalClientId,
                connectedClientsCount = nm.IsServer && nm.ConnectedClientsIds != null ? nm.ConnectedClientsIds.Count : 0,
                networkTime = nm.IsListening ? nm.ServerTime.Time : 0.0,
                tick = nm.IsListening ? nm.ServerTime.Tick : 0
            };
#endif
        }
    }
}

// Producer:Betsy
