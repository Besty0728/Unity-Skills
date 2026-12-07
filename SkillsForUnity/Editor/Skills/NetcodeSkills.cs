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
    public static class NetcodeSkills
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
