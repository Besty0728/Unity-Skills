using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// XR Interaction Toolkit skills — rig setup, interactors, interactables, locomotion, and UI.
    /// Requires com.unity.xr.interaction.toolkit (2.x or 3.x).
    /// All XRI API calls go through reflection for cross-version compatibility.
    /// </summary>
    public static partial class XRSkills
    {
#if !XRI
        private static object NoXRI() =>
            new { error = "XR Interaction Toolkit package (com.unity.xr.interaction.toolkit) is not installed. Install via: Window > Package Manager > Unity Registry > XR Interaction Toolkit" };
#endif

        // ==================================================================================
        // Setup and validation (5 skills)
        // ==================================================================================

        [UnitySkill("xr", "Set up an XR rig, interaction systems, teleportation, locomotion, UI and interaction layers.",
            Category = SkillCategory.XR, Operation = SkillOperation.Analyze | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Query,
            Tags = new[] { "xr", "xri", "rig", "locomotion" })]
        [SkillAction("check", "Comprehensive XR project setup validation: checks XRI package, XR Origin, InteractionManager, EventSystem, InputSystem, controllers",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "verbose" },
            Outputs = new[] { "xriInstalled", "interactionManagerCount", "xrOriginCount", "issueCount", "issues" })]
        [SkillAction("setup_rig", "Create a complete XR Origin rig with Camera, Left/Right Controllers",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "name", "x", "y", "z", "cameraYOffset" },
            Outputs = new[] { "name", "instanceId", "xriVersion", "hierarchy", "position" },
            RequiresPackages = new[] { "com.unity.xr.interaction.toolkit" })]
        [SkillAction("setup_interaction_manager", "Add or get XRInteractionManager in the scene",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true, RiskLevel = "medium",
            Params = new[] { "name" }, Outputs = new[] { "alreadyExists", "name", "instanceId" },
            RequiresPackages = new[] { "com.unity.xr.interaction.toolkit" })]
        [SkillAction("setup_event_system", "Set up XR-compatible EventSystem (replace StandaloneInputModule with XRUIInputModule)",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            RiskLevel = "medium",
            Outputs = new[] { "name", "instanceId", "created", "removedStandaloneInputModule", "addedXRUIInputModule" },
            RequiresPackages = new[] { "com.unity.xr.interaction.toolkit" })]
        [SkillAction("get_info", "Generate comprehensive XR scene diagnostic report: all XR components, configuration, and issues",
            Operation = SkillOperation.Query | SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "verbose" }, Outputs = new[] { "xriVersion", "totalXRComponents", "components", "summary" })]
        [SkillAction("setup_teleportation", "Set up TeleportationProvider on XR Origin for teleport locomotion",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "entityId" },
            Outputs = new[] { "name", "instanceId", "providerType" })]
        [SkillAction("add_teleport_area", "Add TeleportationArea to a surface for teleport destination",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "matchOrientation", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "teleportType", "matchOrientation" })]
        [SkillAction("add_teleport_anchor", "Create a teleport anchor at a specific position and rotation",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "x", "y", "z", "rotY", "matchOrientation", "parent" },
            Outputs = new[] { "name", "instanceId", "teleportType", "position", "rotationY" })]
        [SkillAction("setup_continuous_move", "Add continuous movement provider to XR Origin (joystick-based locomotion)",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "moveSpeed", "enableStrafe", "enableFly", "entityId" },
            Outputs = new[] { "name", "instanceId", "providerType", "moveSpeed", "enableStrafe", "enableFly" })]
        [SkillAction("setup_turn_provider", "Add snap or continuous turn provider to XR Origin",
            Operation = SkillOperation.Create, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "turnType", "turnAmount", "turnSpeed", "entityId" },
            Outputs = new[] { "name", "instanceId", "providerType", "turnType", "turnAmount", "turnSpeed" })]
        [SkillAction("setup_ui", "Make a Canvas XR-compatible by adding TrackedDeviceGraphicRaycaster",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "entityId" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "removedStandardRaycaster", "addedTrackedDeviceRaycaster", "renderMode" })]
        [SkillAction("interaction_layers", "Configure interaction layer mask on an XR interactor or interactable",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "layers", "isInteractor", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "name", "instanceId", "componentType", "layers" })]
        public static object ManageXrSetup(string action,
            bool verbose = false, string name = null, float x = 0, float y = 0, float z = 0,
            float cameraYOffset = 1.36144f, int instanceId = 0, string path = null, string entityId = null,
            string matchOrientation = null, float rotY = 0, string parent = null, float moveSpeed = 2f,
            bool enableStrafe = true, bool enableFly = false, string turnType = "Snap", float turnAmount = 45f,
            float turnSpeed = 90f, string layers = "Default", bool isInteractor = true)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "check":
                    return XRCheckSetup(verbose);
                case "setup_rig":
                    return XRSetupRig(name ?? "XR Origin", x, y, z, cameraYOffset);
                case "setup_interaction_manager":
                    return XRSetupInteractionManager(name);
                case "setup_event_system":
                    return XRSetupEventSystem();
                case "get_info":
                    return XRGetSceneReport(verbose);
                case "setup_teleportation":
                    return XRSetupTeleportation(name, instanceId, path, entityId);
                case "add_teleport_area":
                    return XRAddTeleportArea(name, instanceId, path, matchOrientation ?? "WorldSpaceUp", entityId);
                case "add_teleport_anchor":
                    return XRAddTeleportAnchor(
                        name ?? "Teleport Anchor", x, y, z, rotY, matchOrientation ?? "TargetUpAndForward", parent);
                case "setup_continuous_move":
                    return XRSetupContinuousMove(name, instanceId, path, moveSpeed, enableStrafe, enableFly, entityId);
                case "setup_turn_provider":
                    return XRSetupTurnProvider(name, instanceId, path, turnType, turnAmount, turnSpeed, entityId);
                case "setup_ui":
                    return XRSetupUICanvas(name, instanceId, path, entityId);
                case "interaction_layers":
                    return XRConfigureInteractionLayers(name, instanceId, path, layers, isInteractor, entityId);
                default:
                    return new { error = $"Unknown xr action: {action}." };
            }
        }

        [UnitySkill("xr_component", "Inspect or configure XR interactors, interactables, events, and haptics.",
            Category = SkillCategory.XR, Operation = SkillOperation.Create | SkillOperation.Modify | SkillOperation.Query,
            Tags = new[] { "xr", "interactor", "interactable", "grab", "haptics" })]
        [SkillAction("add_ray_interactor", "Add XRRayInteractor to a controller GameObject (with LineRenderer and line visual)",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "maxDistance", "lineType", "addLineVisual", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "interactorType", "maxRaycastDistance", "hasLineVisual" })]
        [SkillAction("add_direct_interactor", "Add XRDirectInteractor for close-range grab (with SphereCollider trigger)",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "radius", "entityId" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "interactorType", "triggerRadius" })]
        [SkillAction("add_socket_interactor", "Add XRSocketInteractor for snap-to-slot object placement",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "showHoverMesh", "recycleDelay", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "interactorType", "showHoverMesh", "recycleDelay" })]
        [SkillAction("list_interactors", "List all XR interactors in the scene with type and configuration",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "verbose" },
            Outputs = new[] { "count", "interactors", "xriVersion" })]
        [SkillAction("add_grab_interactable", "Make an object grabbable (adds XRGrabInteractable + Rigidbody + Collider if needed)",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "movementType", "throwOnDetach", "smoothPosition", "smoothRotation", "smoothPositionAmount", "smoothRotationAmount", "useGravity", "isKinematic", "attachTransformOffset", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "movementType", "throwOnDetach" })]
        [SkillAction("add_simple_interactable", "Add XRSimpleInteractable for hover/select event triggers (no grab physics)",
            Operation = SkillOperation.Create | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "entityId" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "interactableType" })]
        [SkillAction("configure", "Configure properties of an existing XR interactable (selectMode, movementType, throwOnDetach, etc.). A value that cannot be applied is left out of changedProperties while success stays true; compare the list with the request.",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "selectMode", "movementType", "throwOnDetach", "smoothPosition", "smoothRotation", "smoothPositionAmount", "smoothRotationAmount", "trackPosition", "trackRotation", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "interactableType", "changedProperties" })]
        [SkillAction("list_interactables", "List all XR interactables in the scene with type and status",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "verbose" },
            Outputs = new[] { "count", "interactables", "xriVersion" })]
        [SkillAction("haptics", "Configure haptic feedback parameters on an XR interactor",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "selectIntensity", "selectDuration", "hoverIntensity", "hoverDuration", "entityId" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "interactorType", "changedProperties" })]
        [SkillAction("add_interaction_event", "Wire up an interaction event (selectEntered/selectExited/hoverEntered/hoverExited/activated) to a target method via UnityEvent",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "eventType", "targetName", "targetMethod", "entityId" },
            RequiredParams = new[] { "targetName", "targetMethod" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "instanceId", "eventType", "targetObject", "targetMethod" })]
        public static object ManageXrComponents(string action,
            string name = null, int instanceId = 0, string path = null, float maxDistance = 30f,
            string lineType = "StraightLine", bool addLineVisual = true, string entityId = null, float radius = 0.1f,
            bool showHoverMesh = true, float recycleDelay = 1f, bool verbose = false, string movementType = null,
            bool? throwOnDetach = null, bool? smoothPosition = null, bool? smoothRotation = null,
            float? smoothPositionAmount = null, float? smoothRotationAmount = null, bool useGravity = true,
            bool isKinematic = false, string attachTransformOffset = null, string selectMode = null,
            bool? trackPosition = null, bool? trackRotation = null, float selectIntensity = 0.5f,
            float selectDuration = 0.1f, float hoverIntensity = 0.1f, float hoverDuration = 0.05f,
            string eventType = "selectEntered", string targetName = null, string targetMethod = null)
        {
            switch (action?.Trim().ToLowerInvariant())
            {
                case "add_ray_interactor":
                    return XRAddRayInteractor(name, instanceId, path, maxDistance, lineType, addLineVisual, entityId);
                case "add_direct_interactor":
                    return XRAddDirectInteractor(name, instanceId, path, radius, entityId);
                case "add_socket_interactor":
                    return XRAddSocketInteractor(name, instanceId, path, showHoverMesh, recycleDelay, entityId);
                case "list_interactors":
                    return XRListInteractors(verbose);
                case "add_grab_interactable":
                    return XRAddGrabInteractable(
                        name, instanceId, path, movementType ?? "VelocityTracking", throwOnDetach ?? true,
                        smoothPosition ?? true, smoothRotation ?? true, smoothPositionAmount ?? 5f,
                        smoothRotationAmount ?? 5f, useGravity, isKinematic, attachTransformOffset, entityId);
                case "add_simple_interactable":
                    return XRAddSimpleInteractable(name, instanceId, path, entityId);
                case "configure":
                    return XRConfigureInteractable(
                        name, instanceId, path, selectMode, movementType, throwOnDetach, smoothPosition,
                        smoothRotation, smoothPositionAmount, smoothRotationAmount, trackPosition, trackRotation,
                        entityId);
                case "list_interactables":
                    return XRListInteractables(verbose);
                case "haptics":
                    return XRConfigureHaptics(
                        name, instanceId, path, selectIntensity, selectDuration, hoverIntensity, hoverDuration,
                        entityId);
                case "add_interaction_event":
                    return XRAddInteractionEvent(name, instanceId, path, eventType, targetName, targetMethod, entityId);
                default:
                    return new { error = $"Unknown xr_component action: {action}." };
            }
        }

        public static object XRCheckSetup(bool verbose = false)
        {
#if !XRI
            return NoXRI();
#else
            var issues = new List<string>();
            var info = new Dictionary<string, object>();

            // 1. XRI version
            info["xriInstalled"] = XRReflectionHelper.IsXRIInstalled;
            info["xriMajorVersion"] = XRReflectionHelper.XRIMajorVersion;

            // 2. XRInteractionManager
            var managers = XRReflectionHelper.FindComponentsOfXRType("XRInteractionManager");
            info["interactionManagerCount"] = managers.Length;
            if (managers.Length == 0)
                issues.Add("No XRInteractionManager found in scene. Add one via xr:setup_interaction_manager.");
            if (managers.Length > 1)
                issues.Add($"Multiple XRInteractionManagers found ({managers.Length}). Typically only one is needed.");

            // 3. XR Origin root node
            var origins = XRReflectionHelper.FindComponentsOfXRType("XROrigin");
            info["xrOriginCount"] = origins.Length;
            if (origins.Length == 0)
                issues.Add("No XR Origin found in scene. Create one via xr:setup_rig.");

            // 4. Camera
            var mainCam = Camera.main;
            info["mainCamera"] = mainCam != null ? mainCam.gameObject.name : null;
            if (mainCam == null)
                issues.Add("No Main Camera found. XR Origin rig should include a tagged MainCamera.");

            // 5. EventSystem
            var eventSystems = FindHelper.FindAll<UnityEngine.EventSystems.EventSystem>();
            info["eventSystemCount"] = eventSystems.Length;
            if (eventSystems.Length == 0)
                issues.Add("No EventSystem found. Create one via xr:setup_event_system.");
            else
            {
                bool hasXRInput = false;
                foreach (var es in eventSystems)
                {
                    if (XRReflectionHelper.GetXRComponent(es.gameObject, "XRUIInputModule") != null)
                    {
                        hasXRInput = true;
                        break;
                    }
                }
                info["hasXRUIInputModule"] = hasXRInput;
                if (!hasXRInput)
                    issues.Add("EventSystem exists but lacks XRUIInputModule. Fix via xr:setup_event_system.");
            }

            // 6. Interactors and interactables
            var interactors = XRReflectionHelper.FindComponentsOfXRType("XRBaseInteractor");
            var interactables = XRReflectionHelper.FindComponentsOfXRType("XRBaseInteractable");
            info["interactorCount"] = interactors.Length;
            info["interactableCount"] = interactables.Length;

            // 7. Locomotion system
            var teleportProvider = XRReflectionHelper.FindFirstOfXRType("TeleportationProvider");
            var moveProvider = XRReflectionHelper.FindFirstOfXRType("ActionBasedContinuousMoveProvider")
                               ?? XRReflectionHelper.FindFirstOfXRType("ContinuousMoveProvider");
            var turnProvider = XRReflectionHelper.FindFirstOfXRType("ActionBasedSnapTurnProvider")
                               ?? XRReflectionHelper.FindFirstOfXRType("SnapTurnProvider")
                               ?? XRReflectionHelper.FindFirstOfXRType("ActionBasedContinuousTurnProvider")
                               ?? XRReflectionHelper.FindFirstOfXRType("ContinuousTurnProvider");
            info["hasTeleportation"] = teleportProvider != null;
            info["hasContinuousMove"] = moveProvider != null;
            info["hasTurnProvider"] = turnProvider != null;

            // 8. Collider validation — the most common XR setup mistake
            var colliderIssues = new List<string>();
            foreach (var interactor in interactors)
            {
                var typeName = interactor.GetType().Name;
                if (typeName.Contains("Direct") || typeName.Contains("Socket"))
                {
                    var col = interactor.GetComponent<Collider>();
                    if (col == null)
                        colliderIssues.Add($"{interactor.gameObject.name} ({typeName}): missing trigger Collider — will not detect targets");
                    else if (!col.isTrigger)
                        colliderIssues.Add($"{interactor.gameObject.name} ({typeName}): Collider.isTrigger must be TRUE for interactors");
                }
            }
            foreach (var interactable in interactables)
            {
                var typeName = interactable.GetType().Name;
                if (typeName.Contains("Grab"))
                {
                    var rb = interactable.GetComponent<Rigidbody>();
                    if (rb == null)
                        colliderIssues.Add($"{interactable.gameObject.name} ({typeName}): missing Rigidbody — grab will not work");
                    var col = interactable.GetComponent<Collider>();
                    if (col == null)
                        colliderIssues.Add($"{interactable.gameObject.name} ({typeName}): missing Collider — cannot be detected by interactors");
                    else if (col.isTrigger)
                        colliderIssues.Add($"{interactable.gameObject.name} ({typeName}): Collider.isTrigger should be FALSE for interactables");
                }
            }
            if (colliderIssues.Count > 0)
            {
                issues.AddRange(colliderIssues);
                info["colliderIssues"] = colliderIssues;
            }

            // 9. TrackedPoseDriver check
            var tpdType = FindTrackedPoseDriverType();
            if (tpdType != null && origins.Length > 0)
            {
                var originGo = origins[0].gameObject;
                var controllers = new[] { "Left Controller", "Right Controller" };
                foreach (var ctrlName in controllers)
                {
                    var ctrlTransform = originGo.transform.Find(ctrlName);
                    if (ctrlTransform != null && ctrlTransform.GetComponent(tpdType) == null)
                        issues.Add($"'{ctrlName}' lacks TrackedPoseDriver — controller position will not update");
                }
            }

            info["issues"] = issues;
            info["issueCount"] = issues.Count;
            info["success"] = true;

            if (verbose)
            {
                info["interactorDetails"] = interactors.Select(c => new {
                    name = c.gameObject.name, type = c.GetType().Name,
                    entityId = UnityObjectIdUtility.GetEntityId(c.gameObject),
                    instanceId = UnityObjectIdUtility.GetObjectId(c.gameObject)
                }).ToArray();
                info["interactableDetails"] = interactables.Select(c => new {
                    name = c.gameObject.name, type = c.GetType().Name,
                    entityId = UnityObjectIdUtility.GetEntityId(c.gameObject),
                    instanceId = UnityObjectIdUtility.GetObjectId(c.gameObject)
                }).ToArray();
            }

            return info;
#endif
        }

        public static object XRSetupRig(
            string name = "XR Origin",
            float x = 0, float y = 0, float z = 0,
            float cameraYOffset = 1.36144f)
        {
#if !XRI
            return NoXRI();
#else
            var xrOriginType = XRReflectionHelper.ResolveXRType("XROrigin");
            if (xrOriginType == null)
                return new { error = "XROrigin type not found. Ensure com.unity.xr.core-utils is installed." };

            var root = new GameObject(name);
            root.transform.position = new Vector3(x, y, z);

            var originComp = root.AddComponent(xrOriginType);
            if (originComp == null)
            {
                UnityEngine.Object.DestroyImmediate(root);
                return new { error = "Failed to add XROrigin component." };
            }

            var cameraOffset = new GameObject("Camera Offset");
            cameraOffset.transform.SetParent(root.transform, false);
            cameraOffset.transform.localPosition = new Vector3(0, cameraYOffset, 0);

            XRReflectionHelper.SetProperty(originComp, "CameraFloorOffsetObject", cameraOffset);

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(cameraOffset.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.01f;
            camGo.AddComponent<AudioListener>();

            var tpdType = FindTrackedPoseDriverType();
            if (tpdType != null)
                camGo.AddComponent(tpdType);

            XRReflectionHelper.SetProperty(originComp, "Camera", cam);

            var leftCtrl = new GameObject("Left Controller");
            leftCtrl.transform.SetParent(root.transform, false);
            if (tpdType != null)
                leftCtrl.AddComponent(tpdType);

            var rightCtrl = new GameObject("Right Controller");
            rightCtrl.transform.SetParent(root.transform, false);
            if (tpdType != null)
                rightCtrl.AddComponent(tpdType);

            var managerComp = XRReflectionHelper.FindFirstOfXRType("XRInteractionManager");
            if (managerComp == null)
            {
                var managerType = XRReflectionHelper.ResolveXRType("XRInteractionManager");
                if (managerType != null)
                    root.AddComponent(managerType);
            }

            Undo.RegisterCreatedObjectUndo(root, "Create XR Origin Rig");
            WorkflowManager.SnapshotObject(root, SnapshotType.Created);

            return new
            {
                success = true,
                name = root.name,
                entityId = UnityObjectIdUtility.GetEntityId(root),
                instanceId = UnityObjectIdUtility.GetObjectId(root),
                xriVersion = XRReflectionHelper.XRIMajorVersion,
                hierarchy = new
                {
                    cameraOffset = cameraOffset.name,
                    mainCamera = camGo.name,
                    leftController = leftCtrl.name,
                    rightController = rightCtrl.name
                },
                position = new { x, y, z },
                cameraYOffset,
                note = "Add interactors to controllers via xr_component:add_ray_interactor or xr_component:add_direct_interactor."
            };
#endif
        }

        public static object XRSetupInteractionManager(string name = null)
        {
#if !XRI
            return NoXRI();
#else
            var managerType = XRReflectionHelper.ResolveXRType("XRInteractionManager");
            if (managerType == null)
                return new { error = "XRInteractionManager type not found." };

            var existing = XRReflectionHelper.FindFirstOfXRType("XRInteractionManager");
            if (existing != null)
                return new
                {
                    success = true,
                    alreadyExists = true,
                    name = existing.gameObject.name,
                    entityId = UnityObjectIdUtility.GetEntityId(existing.gameObject),
                    instanceId = UnityObjectIdUtility.GetObjectId(existing.gameObject)
                };

            var go = new GameObject(name ?? "XR Interaction Manager");
            go.AddComponent(managerType);

            Undo.RegisterCreatedObjectUndo(go, "Create XRInteractionManager");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                alreadyExists = false,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go)
            };
#endif
        }

        public static object XRSetupEventSystem()
        {
#if !XRI
            return NoXRI();
#else
            var xrInputType = XRReflectionHelper.ResolveXRType("XRUIInputModule");
            if (xrInputType == null)
                return new { error = "XRUIInputModule type not found in current XRI version." };

            var eventSystems = FindHelper.FindAll<UnityEngine.EventSystems.EventSystem>();
            GameObject esGo;
            bool created = false;

            if (eventSystems.Length > 0)
            {
                esGo = eventSystems[0].gameObject;
            }
            else
            {
                esGo = new GameObject("EventSystem");
                esGo.AddComponent<UnityEngine.EventSystems.EventSystem>();
                created = true;
            }

            Undo.RecordObject(esGo, "Setup XR EventSystem");

            var standalone = esGo.GetComponent<UnityEngine.EventSystems.StandaloneInputModule>();
            bool removedStandalone = false;
            if (standalone != null)
            {
                Undo.DestroyObjectImmediate(standalone);
                removedStandalone = true;
            }

            bool addedXRInput = false;
            var xrInput = esGo.GetComponent(xrInputType);
            if (xrInput == null)
            {
                xrInput = esGo.AddComponent(xrInputType);
                addedXRInput = true;
            }

            if (created)
                Undo.RegisterCreatedObjectUndo(esGo, "Create XR EventSystem");

            WorkflowManager.SnapshotObject(esGo, created ? SnapshotType.Created : SnapshotType.Modified);

            return new
            {
                success = true,
                name = esGo.name,
                entityId = UnityObjectIdUtility.GetEntityId(esGo),
                instanceId = UnityObjectIdUtility.GetObjectId(esGo),
                created,
                removedStandaloneInputModule = removedStandalone,
                addedXRUIInputModule = addedXRInput
            };
#endif
        }

        public static object XRGetSceneReport(bool verbose = false)
        {
#if !XRI
            return NoXRI();
#else
            var report = new Dictionary<string, object>();

            report["xriVersion"] = XRReflectionHelper.XRIMajorVersion;

            var componentTypes = new[]
            {
                "XRInteractionManager", "XROrigin",
                "XRRayInteractor", "XRDirectInteractor", "XRSocketInteractor", "NearFarInteractor",
                "XRGrabInteractable", "XRSimpleInteractable",
                "TeleportationProvider", "TeleportationArea", "TeleportationAnchor",
                "ActionBasedContinuousMoveProvider", "ContinuousMoveProvider",
                "ActionBasedSnapTurnProvider", "SnapTurnProvider",
                "ActionBasedContinuousTurnProvider", "ContinuousTurnProvider",
                "TrackedDeviceGraphicRaycaster", "XRUIInputModule",
                "ActionBasedController", "XRController"
            };

            var components = new List<object>();
            int totalCount = 0;

            foreach (var typeName in componentTypes)
            {
                var found = XRReflectionHelper.FindComponentsOfXRType(typeName);
                if (found.Length > 0)
                {
                    totalCount += found.Length;
                    foreach (var comp in found)
                    {
                        var entry = new Dictionary<string, object>
                        {
                            ["type"] = comp.GetType().Name,
                            ["gameObject"] = comp.gameObject.name,
                            ["entityId"] = UnityObjectIdUtility.GetEntityId(comp.gameObject),
                            ["instanceId"] = UnityObjectIdUtility.GetObjectId(comp.gameObject),
                            ["path"] = GameObjectFinder.GetPath(comp.gameObject),
                            ["enabled"] = comp is Behaviour b ? b.enabled : true
                        };

                        if (verbose)
                            entry["properties"] = XRReflectionHelper.GetComponentInfo(comp);

                        components.Add(entry);
                    }
                }
            }

            report["totalXRComponents"] = totalCount;
            report["components"] = components;

            report["summary"] = new
            {
                interactionManagers = XRReflectionHelper.FindComponentsOfXRType("XRInteractionManager").Length,
                origins = XRReflectionHelper.FindComponentsOfXRType("XROrigin").Length,
                interactors = XRReflectionHelper.FindComponentsOfXRType("XRBaseInteractor").Length,
                interactables = XRReflectionHelper.FindComponentsOfXRType("XRBaseInteractable").Length,
                teleportTargets =
                    XRReflectionHelper.FindComponentsOfXRType("TeleportationArea").Length +
                    XRReflectionHelper.FindComponentsOfXRType("TeleportationAnchor").Length
            };

            report["success"] = true;
            return report;
#endif
        }
    }
}

// Producer:Betsy
