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
    /// <summary>
    /// Netcode for GameObjects skills: NetworkManager configuration, NetworkObject/NetworkTransform
    /// management, prefab list registration, host/server/client runtime control.
    ///
    /// Depends on com.unity.netcode.gameobjects 2.x (NETCODE_GAMEOBJECTS covers [2.0,3.0), validated
    /// against 2.13.3). Degrades gracefully without it: every skill returns an explicit NoNetcode()
    /// error, a MISSING_PACKAGE answer when the package is absent and a structured unsupported-version
    /// answer when a version outside the range is installed. NGO 3.x needs Unity 6000.7 and is not adapted yet.
    ///
    /// All API calls follow the NGO 2.x source as ground truth (see the netcode-design advisory
    /// module for the full contract: lifecycle, ownership, RPC, variables, spawn, scene, transport, pitfalls).
    ///
    /// NGO 2.5+ features (AttachableBehaviour / AttachableNode / ComponentController) cannot be gated by
    /// the versionDefine range this file compiles against (NETCODE_GAMEOBJECTS covers the whole
    /// [2.0,3.0) range, but they exist from 2.5.0 only), so these types are never referenced at compile time and are instead probed
    /// via runtime reflection (see Has25Features()/ResolveXxxType() below) — the same optional-subfeature pattern DOTweenReflectionHelper uses for DOTween Pro-only features.
    /// </summary>
    public static partial class NetcodeSkills
    {
        private const string NetcodePackageId = "com.unity.netcode.gameobjects";

#if !NETCODE_GAMEOBJECTS
        private static object NoNetcode()
        {
            var installedVersion = PackageManagerHelper.GetInstalledVersion(NetcodePackageId);
            if (!string.IsNullOrEmpty(installedVersion) && !PackageManagerHelper.IsVersionInRange(installedVersion, "2.0", "3.0"))
                return SkillErrorResponse.UnsupportedPackageVersion(
                    NetcodePackageId, installedVersion, "2.x ([2.0,3.0))", UnsupportedVersionHint(installedVersion));

            return new
            {
                error = "Netcode for GameObjects package (com.unity.netcode.gameobjects) is not installed. " +
                        "Install via: Window > Package Manager > Unity Registry > Netcode for GameObjects"
            };
        }

        // Must stay free of the classifier's dependency markers, or the answer is read as MISSING_PACKAGE again.
        private static string UnsupportedVersionHint(string version) =>
            int.TryParse((version ?? string.Empty).Split('.')[0], out var major) && major >= 3
                ? "Netcode for GameObjects 3.x needs Unity 6000.7 and this module has not been adapted to it yet. " +
                  "The 2.x line is still maintained, and the user can pin com.unity.netcode.gameobjects to 2.13.3."
                : "This module targets the 2.x line of Netcode for GameObjects; the user can move the project to 2.13.3.";
#endif

#if NETCODE_GAMEOBJECTS
        private static object NoBuiltInModule(string module, string component) => new
        {
            error = $"{component} needs the built-in module {module}, which is disabled in this project. " +
                    "Enable it under Window > Package Manager > Built-in.",
            errorCode = "MISSING_PACKAGE",
        };
#endif

        // ==================================================================================
        // 1. Configuration & validation (5 skills)
        // ==================================================================================

        [UnitySkill("netcode", "Configure NGO NetworkManager, transport, registered prefabs, and play-mode network sessions.",
            Category = SkillCategory.Netcode, Operation = SkillOperation.Query | SkillOperation.Analyze | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Execute,
            Tags = new[] { "netcode", "network", "manager", "transport", "prefab" })]
        [SkillAction("version", "Report the installed Netcode for GameObjects package version and which 2.5+ features (AttachableBehaviour/AttachableNode/ComponentController, NetworkBehaviour.OnNetworkPreDespawn) are available",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Outputs = new[] { "installed", "version", "supports25Features", "features" })]
        [SkillAction("check", "Full Netcode setup validation: package, NetworkManager count, Transport, PlayerPrefab, PrefabsList",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "verbose" },
            Outputs = new[] { "installed", "managerCount", "transportType", "issueCount", "issues" })]
        [SkillAction("setup", "Create a NetworkManager GameObject with UnityTransport attached. Fails if one already exists.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name" }, Outputs = new[] { "success", "name", "instanceId", "transportType" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("configure", "Batch-set NetworkConfig fields on an existing NetworkManager (TickRate, ConnectionApproval, EnableSceneManagement, etc.)",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "tickRate", "protocolVersion", "clientConnectionBufferTimeout", "connectionApproval", "enableTimeResync", "timeResyncInterval", "ensureNetworkVariableLengthSafety", "enableSceneManagement", "forceSamePrefabs", "recycleNetworkIds", "networkIdRecycleDelay", "loadSceneTimeOut", "spawnTimeout", "enableNetworkLogs", "autoSpawnPlayerPrefabClientSide", "networkTopology" },
            Outputs = new[] { "success", "applied" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("get_info", "Read full NetworkConfig + runtime state from the scene NetworkManager",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "name" },
            Outputs = new[] { "found", "name", "config", "runtime" })]
        [SkillAction("remove", "Remove the NetworkManager GameObject from the scene",
            Operation = SkillOperation.Delete, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            RiskLevel = "medium", Params = new[] { "name" }, Outputs = new[] { "success", "removed" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("transport", "Configure UnityTransport direct connection (address, port, server listen address). On a client, address is the server to connect to; on a server, serverListenAddress is the bind address.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "address", "port", "serverListenAddress", "name" },
            RequiredParams = new[] { "address", "port" },
            Outputs = new[] { "success", "address", "port", "serverListenAddress" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("relay", "Configure UnityTransport to use Unity Relay. Mutually exclusive with direct connection.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "address", "port", "allocationIdBase64", "keyBase64", "connectionDataBase64", "hostConnectionDataBase64", "isSecure", "name" },
            RequiredParams = new[] { "address", "port", "allocationIdBase64", "keyBase64", "connectionDataBase64" },
            Outputs = new[] { "success" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("simulator", "Not functional: UnityTransport's debug simulator (packetDelay/packetJitter/dropRate) has done nothing since NGO 2.2.0, so this skill validates the parameters, writes nothing and returns an error that points to the Network Simulator of com.unity.multiplayer.tools.",
            Operation = SkillOperation.Query, RiskLevel = "low",
            Params = new[] { "packetDelay", "packetJitter", "dropRate", "name" },
            Outputs = new[] { "errorCode", "suggestedFixes" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("transport_info", "Read current UnityTransport connection data and type. When protocol is RelayUnityTransport (set via netcode:relay), address/port/serverListenAddress are omitted rather than shown, because UnityTransport keeps the active relay allocation in a private field with no public getter — those fields would otherwise still show the stale direct-connect values.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "name" },
            Outputs = new[] { "found", "type", "isUnityTransport", "protocol", "address", "port", "serverListenAddress", "note" })]
        [SkillAction("create_prefabs", "Create a NetworkPrefabsList ScriptableObject asset and optionally assign to NetworkManager",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, MutatesAssets = true,
            RiskLevel = "low", Params = new[] { "path", "assignToManager", "managerName" },
            RequiredParams = new[] { "path" }, Outputs = new[] { "success", "path" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("add_prefab", "Add a prefab to a NetworkPrefabsList (prefab must have NetworkObject)",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "listPath", "prefabPath", "overrideMode", "sourcePrefabPath", "sourceHash", "targetPrefabPath" },
            RequiredParams = new[] { "listPath", "prefabPath" }, Outputs = new[] { "success", "count" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("remove_prefab", "Remove a prefab from a NetworkPrefabsList",
            Operation = SkillOperation.Delete, TracksWorkflow = true, MutatesAssets = true, RiskLevel = "low",
            Params = new[] { "listPath", "prefabPath" }, RequiredParams = new[] { "listPath", "prefabPath" },
            Outputs = new[] { "success", "count" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("list_prefabs", "List all entries in a NetworkPrefabsList (name, override mode, hash)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "listPath" },
            RequiredParams = new[] { "listPath" }, Outputs = new[] { "count", "entries" })]
        [SkillAction("set_player_prefab", "Assign a prefab as the NetworkConfig.PlayerPrefab (prefab must have NetworkObject and be in a prefabs list)",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "prefabPath", "name" }, RequiredParams = new[] { "prefabPath" },
            Outputs = new[] { "success", "prefab" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("configure_scene_manager", "Toggle EnableSceneManagement and related scene config fields",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "enable", "timeout", "clientSynchronizationMode" },
            Outputs = new[] { "success", "enableSceneManagement" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("spawn_manager", "Runtime: list SpawnManager.SpawnedObjects (requires NetworkManager started)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "name" },
            Outputs = new[] { "running", "spawnedCount", "objects" })]
        [SkillAction("scene_manager", "Runtime: read NetworkSceneManager state (loaded scenes, client sync mode)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "name" },
            Outputs = new[] { "running", "activeScene", "loadedScenes" })]
        [SkillAction("start_host", "Call NetworkManager.Singleton.StartHost() at runtime",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, RiskLevel = "medium", Params = new[] { "name" },
            Outputs = new[] { "success", "isHost" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("start_server", "Call NetworkManager.Singleton.StartServer() at runtime",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, RiskLevel = "medium", Params = new[] { "name" },
            Outputs = new[] { "success", "isServer" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("start_client", "Call NetworkManager.Singleton.StartClient() at runtime",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, RiskLevel = "medium", Params = new[] { "name" },
            Outputs = new[] { "success", "isClient" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("shutdown", "Call NetworkManager.Shutdown() to stop host/server/client",
            Operation = SkillOperation.Execute, MayEnterPlayMode = true, RiskLevel = "medium",
            Params = new[] { "discardMessageQueue", "name" }, Outputs = new[] { "success" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("status", "Runtime: read IsHost/IsServer/IsClient/IsListening/LocalClientId/ConnectedClients/NetworkTime",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "name" },
            Outputs = new[] { "isListening", "isHost", "isServer", "isClient", "localClientId", "connectedClientsCount", "networkTime" })]
        public static object ManageNetcode(string action,
            bool verbose = false, string name = null, uint? tickRate = null, ushort? protocolVersion = null,
            int? clientConnectionBufferTimeout = null, bool? connectionApproval = null, bool? enableTimeResync = null,
            int? timeResyncInterval = null, bool? ensureNetworkVariableLengthSafety = null,
            bool? enableSceneManagement = null, bool? forceSamePrefabs = null, bool? recycleNetworkIds = null,
            float? networkIdRecycleDelay = null, int? loadSceneTimeOut = null, float? spawnTimeout = null,
            bool? enableNetworkLogs = null, bool? autoSpawnPlayerPrefabClientSide = null,
            string networkTopology = null, string address = null, int? port = null, string serverListenAddress = null,
            string allocationIdBase64 = null, string keyBase64 = null, string connectionDataBase64 = null,
            string hostConnectionDataBase64 = null, bool isSecure = false, int packetDelay = 0, int packetJitter = 0,
            int dropRate = 0, string path = null, bool assignToManager = true, string managerName = null,
            string listPath = null, string prefabPath = null, string overrideMode = "None",
            string sourcePrefabPath = null, uint sourceHash = 0, string targetPrefabPath = null, bool? enable = null,
            int? timeout = null, string clientSynchronizationMode = null, bool discardMessageQueue = false)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "version":
                    return Version();
                case "check":
                    return CheckSetup(verbose);
                case "setup":
                    return CreateManager(name ?? "NetworkManager");
                case "configure":
                    return ConfigureManager(
                        name, tickRate, protocolVersion, clientConnectionBufferTimeout, connectionApproval,
                        enableTimeResync, timeResyncInterval, ensureNetworkVariableLengthSafety,
                        enableSceneManagement, forceSamePrefabs, recycleNetworkIds, networkIdRecycleDelay,
                        loadSceneTimeOut, spawnTimeout, enableNetworkLogs, autoSpawnPlayerPrefabClientSide,
                        networkTopology);
                case "get_info":
                    return GetManagerInfo(name);
                case "remove":
                    return RemoveManager(name);
                case "transport":
                    return SetTransportAddress(address, port.GetValueOrDefault(), serverListenAddress, name);
                case "relay":
                    return SetRelayServerData(
                        address, port.GetValueOrDefault(), allocationIdBase64, keyBase64, connectionDataBase64,
                        hostConnectionDataBase64, isSecure, name);
                case "simulator":
                    return SetDebugSimulator(packetDelay, packetJitter, dropRate, name);
                case "transport_info":
                    return GetTransportInfo(name);
                case "create_prefabs":
                    return CreatePrefabsList(path, assignToManager, managerName);
                case "add_prefab":
                    return AddToPrefabsList(
                        listPath, prefabPath, overrideMode, sourcePrefabPath, sourceHash, targetPrefabPath);
                case "remove_prefab":
                    return RemoveFromPrefabsList(listPath, prefabPath);
                case "list_prefabs":
                    return ListNetworkPrefabs(listPath);
                case "set_player_prefab":
                    return SetPlayerPrefab(prefabPath, name);
                case "configure_scene_manager":
                    return ConfigureSceneManagement(name, enable, timeout, clientSynchronizationMode);
                case "spawn_manager":
                    return GetSpawnManagerInfo(name);
                case "scene_manager":
                    return GetSceneManagerInfo(name);
                case "start_host":
                    return StartHost(name);
                case "start_server":
                    return StartServer(name);
                case "start_client":
                    return StartClient(name);
                case "shutdown":
                    return Shutdown(discardMessageQueue, name);
                case "status":
                    return GetStatus(name);
                default:
                    return new { error = $"Unknown netcode action: {action}." };
            }
        }

        [UnitySkill("netcode_object", "Inspect and configure networked GameObjects, transforms, physics and attachable components.",
            Category = SkillCategory.Netcode, Operation = SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete | SkillOperation.Query,
            Tags = new[] { "netcode", "object", "component", "ownership", "transform" })]
        [SkillAction("add_component", "Add a NetworkObject component to a GameObject (prerequisite for spawning/syncing)",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "alwaysReplicateAsRoot", "synchronizeTransform", "activeSceneSynchronization", "spawnWithObservers", "dontDestroyWithOwner", "autoObjectParentSync", "entityId" },
            Outputs = new[] { "success", "instanceId", "globalObjectIdHash" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("configure", "Modify fields of an existing NetworkObject (AlwaysReplicateAsRoot, DontDestroyWithOwner, etc.)",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "alwaysReplicateAsRoot", "synchronizeTransform", "activeSceneSynchronization", "sceneMigrationSynchronization", "spawnWithObservers", "dontDestroyWithOwner", "autoObjectParentSync", "entityId" },
            Outputs = new[] { "success", "applied" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("remove", "Remove the NetworkObject component from a GameObject (must be unspawned)",
            Operation = SkillOperation.Delete, TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true,
            RiskLevel = "medium", Params = new[] { "name", "instanceId", "path", "entityId" },
            Outputs = new[] { "success" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("list", "List all NetworkObject instances in loaded scenes (includes unspawned by default)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "includeInactive" }, Outputs = new[] { "count", "objects" })]
        [SkillAction("get_info", "Query a single NetworkObject's full state (identity, ownership, spawn, parent)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "instanceId", "path", "entityId" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "found", "networkObjectId", "ownerClientId", "isSpawned", "isPlayerObject" })]
        [SkillAction("add_transform", "Add NetworkTransform component (syncs position/rotation/scale automatically)",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "interpolate", "inLocalSpace", "syncPositionX", "syncPositionY", "syncPositionZ", "syncRotAngleX", "syncRotAngleY", "syncRotAngleZ", "syncScaleX", "syncScaleY", "syncScaleZ", "useHalfFloatPrecision", "useQuaternionSynchronization", "useQuaternionCompression", "slerpPosition", "entityId" },
            Outputs = new[] { "success" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("configure_transform", "Modify fields of an existing NetworkTransform (sync axes, thresholds, compression)",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "interpolate", "inLocalSpace", "syncPositionX", "syncPositionY", "syncPositionZ", "syncRotAngleX", "syncRotAngleY", "syncRotAngleZ", "syncScaleX", "syncScaleY", "syncScaleZ", "useHalfFloatPrecision", "useQuaternionSynchronization", "useQuaternionCompression", "slerpPosition", "positionThreshold", "rotAngleThreshold", "scaleThreshold", "entityId" },
            Outputs = new[] { "success" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("add_rigidbody", "Add NetworkRigidbody or NetworkRigidbody2D component (requires Rigidbody/Rigidbody2D)",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "useRigidbody2D", "useRigidBodyForMotion", "entityId" },
            Outputs = new[] { "success", "type" }, RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("add_animator", "Add NetworkAnimator component (requires Animator on same GameObject)",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "entityId" }, Outputs = new[] { "success" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("attachable_info", "Inspect the scene distribution of NGO 2.5+ attachment/component-toggle helpers: AttachableBehaviour, AttachableNode, ComponentController (requires NGO 2.5+)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "includeInactive" },
            Outputs = new[] { "supported", "attachableBehaviours", "attachableNodes", "componentControllers" })]
        [SkillAction("attachable_add", "Add an AttachableBehaviour component to a GameObject — NGO 2.5+ alternate parenting ('attach') system that avoids NetworkObject parenting pitfalls. Target must be nested under a NetworkObject, not placed directly on one.",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "autoDetach", "entityId" },
            Outputs = new[] { "success", "instanceId", "autoDetach" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("attachable_node_add", "Add an AttachableNode component to a GameObject — the socket/target that AttachableBehaviour instances attach to (NGO 2.5+)",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "detachOnDespawn", "entityId" },
            Outputs = new[] { "success", "instanceId", "detachOnDespawn" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("component_controller_add", "Add a ComponentController component to a GameObject — network-synchronizes the enabled/disabled state of a list of components across connected and late-joining clients (NGO 2.5+)",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "startEnabled", "entityId" },
            Outputs = new[] { "success", "instanceId", "startEnabled" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("component_controller_configure", "Configure an existing ComponentController: set StartEnabled and/or populate its synchronized component list from target GameObjects. Adding a GameObject mirrors dragging it onto the Components field in the Inspector — Unity expands it to every eligible child component (public bool `enabled`, excluding NetworkBehaviour/NetworkObject/NetworkManager). NGO 2.5+.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "instanceId", "path", "targetPaths", "clearExisting", "startEnabled", "entityId" },
            Outputs = new[] { "success", "startEnabled", "componentCount", "entries", "warning" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        public static object ManageNetworkObjects(string action,
            string name = null, int instanceId = 0, string path = null, bool? alwaysReplicateAsRoot = null,
            bool? synchronizeTransform = null, bool? activeSceneSynchronization = null,
            bool? spawnWithObservers = null, bool? dontDestroyWithOwner = null, bool? autoObjectParentSync = null,
            string entityId = null, bool? sceneMigrationSynchronization = null, bool includeInactive = true,
            bool? interpolate = null, bool? inLocalSpace = null, bool? syncPositionX = null,
            bool? syncPositionY = null, bool? syncPositionZ = null, bool? syncRotAngleX = null,
            bool? syncRotAngleY = null, bool? syncRotAngleZ = null, bool? syncScaleX = null, bool? syncScaleY = null,
            bool? syncScaleZ = null, bool? useHalfFloatPrecision = null, bool? useQuaternionSynchronization = null,
            bool? useQuaternionCompression = null, bool? slerpPosition = null, float? positionThreshold = null,
            float? rotAngleThreshold = null, float? scaleThreshold = null, bool useRigidbody2D = false,
            bool? useRigidBodyForMotion = null, string autoDetach = null, bool? detachOnDespawn = null,
            bool? startEnabled = null, string[] targetPaths = null, bool clearExisting = false)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "add_component":
                    return AddNetworkObject(
                        name, instanceId, path, alwaysReplicateAsRoot, synchronizeTransform,
                        activeSceneSynchronization, spawnWithObservers, dontDestroyWithOwner, autoObjectParentSync,
                        entityId);
                case "configure":
                    return ConfigureNetworkObject(
                        name, instanceId, path, alwaysReplicateAsRoot, synchronizeTransform,
                        activeSceneSynchronization, sceneMigrationSynchronization, spawnWithObservers,
                        dontDestroyWithOwner, autoObjectParentSync, entityId);
                case "remove":
                    return RemoveNetworkObject(name, instanceId, path, entityId);
                case "list":
                    return ListNetworkObjects(includeInactive);
                case "get_info":
                    return GetNetworkObjectInfo(name, instanceId, path, entityId);
                case "add_transform":
                    return AddNetworkTransform(
                        name, instanceId, path, interpolate, inLocalSpace, syncPositionX, syncPositionY,
                        syncPositionZ, syncRotAngleX, syncRotAngleY, syncRotAngleZ, syncScaleX, syncScaleY,
                        syncScaleZ, useHalfFloatPrecision, useQuaternionSynchronization, useQuaternionCompression,
                        slerpPosition, entityId);
                case "configure_transform":
                    return ConfigureNetworkTransform(
                        name, instanceId, path, interpolate, inLocalSpace, syncPositionX, syncPositionY,
                        syncPositionZ, syncRotAngleX, syncRotAngleY, syncRotAngleZ, syncScaleX, syncScaleY,
                        syncScaleZ, useHalfFloatPrecision, useQuaternionSynchronization, useQuaternionCompression,
                        slerpPosition, positionThreshold, rotAngleThreshold, scaleThreshold, entityId);
                case "add_rigidbody":
                    return AddNetworkRigidbody(name, instanceId, path, useRigidbody2D, useRigidBodyForMotion, entityId);
                case "add_animator":
                    return AddNetworkAnimator(name, instanceId, path, entityId);
                case "attachable_info":
                    return AttachableInfo(includeInactive);
                case "attachable_add":
                    return AttachableAdd(name, instanceId, path, autoDetach, entityId);
                case "attachable_node_add":
                    return AttachableNodeAdd(name, instanceId, path, detachOnDespawn, entityId);
                case "component_controller_add":
                    return ComponentControllerAdd(name, instanceId, path, startEnabled ?? true, entityId);
                case "component_controller_configure":
                    return ComponentControllerConfigure(
                        name, instanceId, path, targetPaths, clearExisting, startEnabled, entityId);
                default:
                    return new { error = $"Unknown netcode_object action: {action}." };
            }
        }

        [UnitySkill("netcode_codegen", "Generate a NetworkBehaviour script and inspect attached network behaviours.",
            Category = SkillCategory.Netcode, Operation = SkillOperation.Create | SkillOperation.Query,
            Tags = new[] { "netcode", "script", "networkbehaviour", "codegen" })]
        [SkillAction("script_template", "Generate a NetworkBehaviour C# script template at the given path (OnNetworkSpawn/Despawn, optional NetworkVariable / Rpc / Ownership callbacks / NGO 2.5+ OnNetworkPreDespawn)",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesAssets = true, MayTriggerReload = true,
            RiskLevel = "medium",
            Params = new[] { "className", "path", "includeRpc", "includeNetworkVariable", "includeOwnershipCallbacks", "includePreDespawn", "namespaceName" },
            RequiredParams = new[] { "className", "path" }, Outputs = new[] { "success", "path" },
            RequiresPackages = new[] { "com.unity.netcode.gameobjects" })]
        [SkillAction("list_behaviours", "List all NetworkBehaviour subclass instances in the scene (by derived type)",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "includeInactive" }, Outputs = new[] { "count", "behaviours" })]
        public static object ManageNetworkScripts(string action,
            string className = null, string path = null, bool includeRpc = true, bool includeNetworkVariable = true,
            bool includeOwnershipCallbacks = false, bool includePreDespawn = false, string namespaceName = null,
            bool includeInactive = true)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "script_template":
                    return AddNetworkBehaviourScript(
                        className, path, includeRpc, includeNetworkVariable, includeOwnershipCallbacks,
                        includePreDespawn, namespaceName);
                case "list_behaviours":
                    return ListNetworkBehaviours(includeInactive);
                default:
                    return new { error = $"Unknown netcode_codegen action: {action}." };
            }
        }

        public static object CheckSetup(bool verbose = false)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var issues = new List<string>();
            var info = new Dictionary<string, object>();
            info["installed"] = true;
            info["packageVersion"] = PackageManagerHelper.GetInstalledVersion(NetcodePackageId) ?? "2.x";

            var managers = FindHelper.FindAll<NetworkManager>(includeInactive: true);
            info["managerCount"] = managers.Length;
            if (managers.Length == 0)
                issues.Add("No NetworkManager in scene. Use netcode:setup.");
            if (managers.Length > 1)
                issues.Add($"Multiple NetworkManagers found ({managers.Length}). Only one Singleton is supported.");

            if (managers.Length > 0)
            {
                var nm = managers[0];
                var transport = nm.NetworkConfig?.NetworkTransport;
                info["transportType"] = transport != null ? transport.GetType().Name : null;
                info["tickRate"] = nm.NetworkConfig?.TickRate ?? 0;
                info["enableSceneManagement"] = nm.NetworkConfig?.EnableSceneManagement ?? false;
                info["connectionApproval"] = nm.NetworkConfig?.ConnectionApproval ?? false;
                info["playerPrefab"] = nm.NetworkConfig?.PlayerPrefab != null
                    ? nm.NetworkConfig.PlayerPrefab.name : null;

                if (transport == null)
                    issues.Add("NetworkConfig.NetworkTransport is null. Use netcode:setup or add UnityTransport manually.");

                if (nm.NetworkConfig?.PlayerPrefab != null)
                {
                    var pp = nm.NetworkConfig.PlayerPrefab;
                    if (pp.GetComponent<NetworkObject>() == null)
                        issues.Add($"PlayerPrefab '{pp.name}' lacks NetworkObject component.");
                    var list = nm.NetworkConfig.Prefabs?.NetworkPrefabsLists;
                    var inList = pp.GetComponent<NetworkObject>() != null && list != null && list.Any(l =>
                        l != null && l.PrefabList.Any(p => p.Prefab == pp));
                    info["playerPrefabInList"] = inList;
                    if (!inList && list != null && list.Count > 0)
                        issues.Add($"PlayerPrefab '{pp.name}' not found in any assigned NetworkPrefabsList.");
                }

                if (Application.isPlaying)
                {
                    info["isListening"] = nm.IsListening;
                    info["isHost"] = nm.IsHost;
                    info["isServer"] = nm.IsServer;
                    info["isClient"] = nm.IsClient;
                }
            }

            // A NetworkObject placed in the scene (not yet spawned in edit mode) can exist entirely
            // without any NetworkManager — e.g. a prefab instance dragged in before a NetworkManager was
            // added. So this cannot live inside the managers.Length > 0 branch above: that would silently
            // drop the count for a zero-NetworkManager scene instead of reporting it (netcode_list_network_objects
            // uses the same includeInactive:true call and finds them regardless of whether a NetworkManager exists).
            var netObjects = FindHelper.FindAll<NetworkObject>(includeInactive: true);
            info["scenePlacedNetworkObjects"] = netObjects.Length;

            info["issueCount"] = issues.Count;
            info["issues"] = issues;

            if (verbose && managers.Length > 0)
            {
                var nm = managers[0];
                info["verboseConfig"] = new
                {
                    protocolVersion = nm.NetworkConfig.ProtocolVersion,
                    spawnTimeout = nm.NetworkConfig.SpawnTimeout,
                    loadSceneTimeOut = nm.NetworkConfig.LoadSceneTimeOut,
                    autoSpawnPlayerPrefabClientSide = nm.NetworkConfig.AutoSpawnPlayerPrefabClientSide,
                    ensureNetworkVariableLengthSafety = nm.NetworkConfig.EnsureNetworkVariableLengthSafety,
                    forceSamePrefabs = nm.NetworkConfig.ForceSamePrefabs,
                    recycleNetworkIds = nm.NetworkConfig.RecycleNetworkIds,
                    networkTopology = nm.NetworkConfig.NetworkTopology.ToString(),
                };
            }
            return info;
#endif
        }

        public static object CreateManager(string name = "NetworkManager")
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var existing = FindHelper.FindAll<NetworkManager>(includeInactive: true);
            if (existing.Length > 0)
                return new { error = $"NetworkManager already exists: '{existing[0].gameObject.name}' (entityId={UnityObjectIdUtility.GetEntityId(existing[0].gameObject)}, instanceId={UnityObjectIdUtility.GetObjectId(existing[0].gameObject)}). Only one is supported." };

            var go = new GameObject(string.IsNullOrEmpty(name) ? "NetworkManager" : name);
            Undo.RegisterCreatedObjectUndo(go, "Create NetworkManager");
            var nm = Undo.AddComponent<NetworkManager>(go);
            var transport = Undo.AddComponent<UnityTransport>(go);
            nm.NetworkConfig = new NetworkConfig { NetworkTransport = transport };
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                transportType = nameof(UnityTransport)
            };
#endif
        }

        public static object ConfigureManager(
            string name = null,
            uint? tickRate = null,
            ushort? protocolVersion = null,
            int? clientConnectionBufferTimeout = null,
            bool? connectionApproval = null,
            bool? enableTimeResync = null,
            int? timeResyncInterval = null,
            bool? ensureNetworkVariableLengthSafety = null,
            bool? enableSceneManagement = null,
            bool? forceSamePrefabs = null,
            bool? recycleNetworkIds = null,
            float? networkIdRecycleDelay = null,
            int? loadSceneTimeOut = null,
            float? spawnTimeout = null,
            bool? enableNetworkLogs = null,
            bool? autoSpawnPlayerPrefabClientSide = null,
            string networkTopology = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var nm = FindManager(name);
            if (nm == null) return new { error = $"NetworkManager not found (name={name ?? "<any>"})." };
            // Validated before the first write (an invalid topology used to be rejected after the other fields were
            // applied), and the snapshot is taken before the writes so a workflow undo restores the old config.
            if (!SkillParamUtil.TryParseEnumParam<NetworkTopologyTypes>(networkTopology, "networkTopology", out var topo, out var topoErr))
                return topoErr;
            WorkflowManager.SnapshotObject(nm.gameObject);
            Undo.RecordObject(nm, "Configure NetworkManager");
            if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();

            var applied = new Dictionary<string, object>();

            if (tickRate.HasValue) { nm.NetworkConfig.TickRate = tickRate.Value; applied["tickRate"] = tickRate.Value; }
            if (protocolVersion.HasValue) { nm.NetworkConfig.ProtocolVersion = protocolVersion.Value; applied["protocolVersion"] = protocolVersion.Value; }
            if (clientConnectionBufferTimeout.HasValue) { nm.NetworkConfig.ClientConnectionBufferTimeout = clientConnectionBufferTimeout.Value; applied["clientConnectionBufferTimeout"] = clientConnectionBufferTimeout.Value; }
            if (connectionApproval.HasValue) { nm.NetworkConfig.ConnectionApproval = connectionApproval.Value; applied["connectionApproval"] = connectionApproval.Value; }
            if (enableTimeResync.HasValue) { nm.NetworkConfig.EnableTimeResync = enableTimeResync.Value; applied["enableTimeResync"] = enableTimeResync.Value; }
            if (timeResyncInterval.HasValue) { nm.NetworkConfig.TimeResyncInterval = timeResyncInterval.Value; applied["timeResyncInterval"] = timeResyncInterval.Value; }
            if (ensureNetworkVariableLengthSafety.HasValue) { nm.NetworkConfig.EnsureNetworkVariableLengthSafety = ensureNetworkVariableLengthSafety.Value; applied["ensureNetworkVariableLengthSafety"] = ensureNetworkVariableLengthSafety.Value; }
            if (enableSceneManagement.HasValue) { nm.NetworkConfig.EnableSceneManagement = enableSceneManagement.Value; applied["enableSceneManagement"] = enableSceneManagement.Value; }
            if (forceSamePrefabs.HasValue) { nm.NetworkConfig.ForceSamePrefabs = forceSamePrefabs.Value; applied["forceSamePrefabs"] = forceSamePrefabs.Value; }
            if (recycleNetworkIds.HasValue) { nm.NetworkConfig.RecycleNetworkIds = recycleNetworkIds.Value; applied["recycleNetworkIds"] = recycleNetworkIds.Value; }
            if (networkIdRecycleDelay.HasValue) { nm.NetworkConfig.NetworkIdRecycleDelay = networkIdRecycleDelay.Value; applied["networkIdRecycleDelay"] = networkIdRecycleDelay.Value; }
            if (loadSceneTimeOut.HasValue) { nm.NetworkConfig.LoadSceneTimeOut = loadSceneTimeOut.Value; applied["loadSceneTimeOut"] = loadSceneTimeOut.Value; }
            if (spawnTimeout.HasValue) { nm.NetworkConfig.SpawnTimeout = spawnTimeout.Value; applied["spawnTimeout"] = spawnTimeout.Value; }
            if (enableNetworkLogs.HasValue) { nm.NetworkConfig.EnableNetworkLogs = enableNetworkLogs.Value; applied["enableNetworkLogs"] = enableNetworkLogs.Value; }
            if (autoSpawnPlayerPrefabClientSide.HasValue) { nm.NetworkConfig.AutoSpawnPlayerPrefabClientSide = autoSpawnPlayerPrefabClientSide.Value; applied["autoSpawnPlayerPrefabClientSide"] = autoSpawnPlayerPrefabClientSide.Value; }
            if (!string.IsNullOrWhiteSpace(networkTopology))
            {
                nm.NetworkConfig.NetworkTopology = topo;
                applied["networkTopology"] = topo.ToString();
            }

            EditorUtility.SetDirty(nm);
            return new { success = true, applied };
#endif
        }

        public static object GetManagerInfo(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var nm = FindManager(name);
            if (nm == null) return new { found = false, error = $"NetworkManager not found (name={name ?? "<any>"})." };

            var cfg = nm.NetworkConfig;
            object cfgSnap = cfg == null ? null : (object)new
            {
                protocolVersion = cfg.ProtocolVersion,
                tickRate = cfg.TickRate,
                clientConnectionBufferTimeout = cfg.ClientConnectionBufferTimeout,
                connectionApproval = cfg.ConnectionApproval,
                enableTimeResync = cfg.EnableTimeResync,
                timeResyncInterval = cfg.TimeResyncInterval,
                ensureNetworkVariableLengthSafety = cfg.EnsureNetworkVariableLengthSafety,
                enableSceneManagement = cfg.EnableSceneManagement,
                forceSamePrefabs = cfg.ForceSamePrefabs,
                recycleNetworkIds = cfg.RecycleNetworkIds,
                networkIdRecycleDelay = cfg.NetworkIdRecycleDelay,
                loadSceneTimeOut = cfg.LoadSceneTimeOut,
                spawnTimeout = cfg.SpawnTimeout,
                enableNetworkLogs = cfg.EnableNetworkLogs,
                autoSpawnPlayerPrefabClientSide = cfg.AutoSpawnPlayerPrefabClientSide,
                networkTopology = cfg.NetworkTopology.ToString(),
                transportType = cfg.NetworkTransport != null ? cfg.NetworkTransport.GetType().Name : null,
                playerPrefab = cfg.PlayerPrefab != null ? cfg.PlayerPrefab.name : null,
                prefabsListCount = cfg.Prefabs?.NetworkPrefabsLists?.Count ?? 0
            };

            object runtime = Application.isPlaying ? (object)new
            {
                isListening = nm.IsListening,
                isHost = nm.IsHost,
                isServer = nm.IsServer,
                isClient = nm.IsClient,
                isConnectedClient = nm.IsConnectedClient,
                localClientId = nm.LocalClientId,
                connectedClientsCount = nm.IsServer ? nm.ConnectedClientsIds?.Count ?? 0 : 0
            } : null;

            return new
            {
                found = true,
                name = nm.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(nm.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(nm.gameObject),
                config = cfgSnap,
                runtime
            };
#endif
        }

        public static object RemoveManager(string name = null)
        {
#if !NETCODE_GAMEOBJECTS
            return NoNetcode();
#else
            var nm = FindManager(name);
            if (nm == null) return new { success = false, error = "NetworkManager not found." };
            if (Application.isPlaying && nm.IsListening)
                return new { success = false, error = "NetworkManager is currently running. Call netcode:shutdown first." };

            var goName = nm.gameObject.name;
            if (!WorkflowManager.DeleteSceneObject(nm.gameObject))
                return new { success = false, error = "Failed to capture and remove NetworkManager." };
            return new { success = true, removed = goName };
#endif
        }
    }
}

// Producer:Betsy
