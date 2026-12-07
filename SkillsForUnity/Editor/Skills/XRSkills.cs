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
    public static class XRSkills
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

        // ==================================================================================
        // Interactor skills (4)
        // ==================================================================================

        public static object XRAddRayInteractor(
            string name = null, int instanceId = 0, string path = null,
            float maxDistance = 30f,
            string lineType = "StraightLine",
            bool addLineVisual = true, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            Undo.RecordObject(go, "Add XRRayInteractor");

            var comp = XRReflectionHelper.AddXRComponent(go, "XRRayInteractor");
            if (comp == null)
                return new { error = "Failed to add XRRayInteractor. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add XRRayInteractor");

            XRReflectionHelper.SetProperty(comp, "maxRaycastDistance", maxDistance);
            if (!string.IsNullOrEmpty(lineType))
                XRReflectionHelper.SetEnumProperty(comp, "lineType", lineType);

            var lr = go.GetComponent<LineRenderer>();
            if (lr == null)
            {
                lr = go.AddComponent<LineRenderer>();
                lr.startWidth = 0.01f;
                lr.endWidth = 0.01f;
                lr.material = new Material(Shader.Find("Sprites/Default"));
                lr.startColor = Color.white;
                lr.endColor = new Color(1, 1, 1, 0.5f);
            }

            Component lineVisual = null;
            if (addLineVisual)
            {
                lineVisual = XRReflectionHelper.AddXRComponent(go, "XRInteractorLineVisual");
            }

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                interactorType = comp.GetType().Name,
                maxRaycastDistance = maxDistance,
                lineType,
                hasLineVisual = lineVisual != null,
                lineTypeOptions = XRReflectionHelper.GetEnumValues(comp, "lineType")
            };
#endif
        }

        public static object XRAddDirectInteractor(
            string name = null, int instanceId = 0, string path = null,
            float radius = 0.1f, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            Undo.RecordObject(go, "Add XRDirectInteractor");

            var comp = XRReflectionHelper.AddXRComponent(go, "XRDirectInteractor");
            if (comp == null)
                return new { error = "Failed to add XRDirectInteractor. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add XRDirectInteractor");

            var collider = go.GetComponent<Collider>();
            if (collider == null)
            {
                var sphere = go.AddComponent<SphereCollider>();
                sphere.isTrigger = true;
                sphere.radius = radius;
            }

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                interactorType = comp.GetType().Name,
                triggerRadius = radius
            };
#endif
        }

        public static object XRAddSocketInteractor(
            string name = null, int instanceId = 0, string path = null,
            bool showHoverMesh = true,
            float recycleDelay = 1f, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            Undo.RecordObject(go, "Add XRSocketInteractor");

            var comp = XRReflectionHelper.AddXRComponent(go, "XRSocketInteractor");
            if (comp == null)
                return new { error = "Failed to add XRSocketInteractor. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add XRSocketInteractor");

            XRReflectionHelper.SetProperty(comp, "showInteractableHoverMeshes", showHoverMesh);
            XRReflectionHelper.SetProperty(comp, "recycleDelayTime", recycleDelay);

            if (go.GetComponent<Collider>() == null)
            {
                var sphere = go.AddComponent<SphereCollider>();
                sphere.isTrigger = true;
                sphere.radius = 0.15f;
            }

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                interactorType = comp.GetType().Name,
                showHoverMesh,
                recycleDelay
            };
#endif
        }

        public static object XRListInteractors(bool verbose = false)
        {
#if !XRI
            return NoXRI();
#else
            var interactorTypes = new[] { "XRRayInteractor", "XRDirectInteractor", "XRSocketInteractor", "NearFarInteractor" };
            var results = new List<object>();

            foreach (var typeName in interactorTypes)
            {
                var found = XRReflectionHelper.FindComponentsOfXRType(typeName);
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

                    results.Add(entry);
                }
            }

            return new
            {
                success = true,
                count = results.Count,
                interactors = results,
                xriVersion = XRReflectionHelper.XRIMajorVersion
            };
#endif
        }

        // ==================================================================================
        // Interactable skills (4)
        // ==================================================================================

        public static object XRAddGrabInteractable(
            string name = null, int instanceId = 0, string path = null,
            string movementType = "VelocityTracking",
            bool throwOnDetach = true,
            bool smoothPosition = true,
            bool smoothRotation = true,
            float smoothPositionAmount = 5f,
            float smoothRotationAmount = 5f,
            bool useGravity = true,
            bool isKinematic = false,
            string attachTransformOffset = null, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            // Both checked before anything is added: a malformed offset used to skip the custom attach point, and an
            // unknown movementType was dropped by SetEnumProperty, while the call reported success either way.
            Vector3? attachOffset = null;
            if (!string.IsNullOrEmpty(attachTransformOffset))
            {
                attachOffset = ParseVector3(attachTransformOffset);
                if (!attachOffset.HasValue)
                {
                    return new
                    {
                        error = $"attachTransformOffset '{attachTransformOffset}' must be three comma-separated numbers, e.g. '0,0.1,0'.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        parameter = "attachTransformOffset",
                    };
                }
            }
            var movementProperty = XRReflectionHelper.ResolveXRType("XRGrabInteractable")?
                .GetProperty("movementType", BindingFlags.Public | BindingFlags.Instance);
            if (movementProperty != null && movementProperty.PropertyType.IsEnum)
            {
                var movementNames = Enum.GetNames(movementProperty.PropertyType);
                if (!movementNames.Any(n => string.Equals(n, movementType, StringComparison.OrdinalIgnoreCase)))
                    return SkillParamUtil.InvalidValueError(movementType, "movementType", movementNames);
            }

            Undo.RecordObject(go, "Add XRGrabInteractable");

            var rb = go.GetComponent<Rigidbody>();
            if (rb == null)
            {
                rb = go.AddComponent<Rigidbody>();
                rb.useGravity = useGravity;
                rb.isKinematic = isKinematic;
            }

            if (go.GetComponent<Collider>() == null)
            {
                // Automatically pick the most suitable collider based on the mesh
                var meshFilter = go.GetComponent<MeshFilter>();
                if (meshFilter != null && meshFilter.sharedMesh != null)
                    go.AddComponent<MeshCollider>().convex = true;
                else
                    go.AddComponent<BoxCollider>();
            }

            var comp = XRReflectionHelper.AddXRComponent(go, "XRGrabInteractable");
            if (comp == null)
                return new { error = "Failed to add XRGrabInteractable. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add XRGrabInteractable");

            if (!XRReflectionHelper.SetEnumProperty(comp, "movementType", movementType))
                return new { error = $"Could not set movementType '{movementType}' on XRGrabInteractable.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "movementType" };
            XRReflectionHelper.SetProperty(comp, "throwOnDetach", throwOnDetach);
            XRReflectionHelper.SetProperty(comp, "smoothPosition", smoothPosition);
            XRReflectionHelper.SetProperty(comp, "smoothRotation", smoothRotation);
            XRReflectionHelper.SetProperty(comp, "smoothPositionAmount", smoothPositionAmount);
            XRReflectionHelper.SetProperty(comp, "smoothRotationAmount", smoothRotationAmount);

            // When offset is specified, create and set a custom attach transform
            if (attachOffset.HasValue)
            {
                var attachGo = new GameObject("Attach Point");
                Undo.RegisterCreatedObjectUndo(attachGo, "Add XR Attach Point");
                attachGo.transform.SetParent(go.transform, false);
                attachGo.transform.localPosition = attachOffset.Value;
                XRReflectionHelper.SetProperty(comp, "attachTransform", attachGo.transform);
            }

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                movementType,
                throwOnDetach,
                smoothPosition,
                smoothRotation,
                movementTypeOptions = XRReflectionHelper.GetEnumValues(comp, "movementType")
            };
#endif
        }

        public static object XRAddSimpleInteractable(
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            Undo.RecordObject(go, "Add XRSimpleInteractable");

            var comp = XRReflectionHelper.AddXRComponent(go, "XRSimpleInteractable");
            if (comp == null)
                return new { error = "Failed to add XRSimpleInteractable. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add XRSimpleInteractable");

            // Interaction detection depends on a collider; make sure one exists
            if (go.GetComponent<Collider>() == null)
                go.AddComponent<BoxCollider>();

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                interactableType = comp.GetType().Name,
                note = "Use xr_component:add_interaction_event to wire up hover/select callbacks."
            };
#endif
        }

        public static object XRConfigureInteractable(
            string name = null, int instanceId = 0, string path = null,
            string selectMode = null,
            string movementType = null,
            bool? throwOnDetach = null,
            bool? smoothPosition = null,
            bool? smoothRotation = null,
            float? smoothPositionAmount = null,
            float? smoothRotationAmount = null,
            bool? trackPosition = null,
            bool? trackRotation = null, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var comp = XRReflectionHelper.GetXRComponent(go, "XRGrabInteractable")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRSimpleInteractable")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRBaseInteractable");

            if (comp == null)
                return new { error = $"No XR interactable found on '{go.name}'. Add one via xr_component:add_grab_interactable or xr_component:add_simple_interactable." };

            Undo.RecordObject(comp, "Configure XR Interactable");
            WorkflowManager.SnapshotObject(comp);

            var changed = new List<string>();

            if (!string.IsNullOrEmpty(selectMode) && XRReflectionHelper.SetEnumProperty(comp, "selectMode", selectMode))
                changed.Add("selectMode");
            if (!string.IsNullOrEmpty(movementType) && XRReflectionHelper.SetEnumProperty(comp, "movementType", movementType))
                changed.Add("movementType");
            if (throwOnDetach.HasValue && XRReflectionHelper.SetProperty(comp, "throwOnDetach", throwOnDetach.Value))
                changed.Add("throwOnDetach");
            if (smoothPosition.HasValue && XRReflectionHelper.SetProperty(comp, "smoothPosition", smoothPosition.Value))
                changed.Add("smoothPosition");
            if (smoothRotation.HasValue && XRReflectionHelper.SetProperty(comp, "smoothRotation", smoothRotation.Value))
                changed.Add("smoothRotation");
            if (smoothPositionAmount.HasValue && XRReflectionHelper.SetProperty(comp, "smoothPositionAmount", smoothPositionAmount.Value))
                changed.Add("smoothPositionAmount");
            if (smoothRotationAmount.HasValue && XRReflectionHelper.SetProperty(comp, "smoothRotationAmount", smoothRotationAmount.Value))
                changed.Add("smoothRotationAmount");
            if (trackPosition.HasValue && XRReflectionHelper.SetProperty(comp, "trackPosition", trackPosition.Value))
                changed.Add("trackPosition");
            if (trackRotation.HasValue && XRReflectionHelper.SetProperty(comp, "trackRotation", trackRotation.Value))
                changed.Add("trackRotation");

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                interactableType = comp.GetType().Name,
                changedProperties = changed,
                selectModeOptions = XRReflectionHelper.GetEnumValues(comp, "selectMode"),
                movementTypeOptions = XRReflectionHelper.GetEnumValues(comp, "movementType")
            };
#endif
        }

        public static object XRListInteractables(bool verbose = false)
        {
#if !XRI
            return NoXRI();
#else
            var interactableTypes = new[] { "XRGrabInteractable", "XRSimpleInteractable" };
            var results = new List<object>();

            foreach (var typeName in interactableTypes)
            {
                var found = XRReflectionHelper.FindComponentsOfXRType(typeName);
                foreach (var comp in found)
                {
                    var entry = new Dictionary<string, object>
                    {
                        ["type"] = comp.GetType().Name,
                        ["gameObject"] = comp.gameObject.name,
                        ["entityId"] = UnityObjectIdUtility.GetEntityId(comp.gameObject),
                        ["instanceId"] = UnityObjectIdUtility.GetObjectId(comp.gameObject),
                        ["path"] = GameObjectFinder.GetPath(comp.gameObject),
                        ["enabled"] = comp is Behaviour b ? b.enabled : true,
                        ["isSelected"] = (bool)(XRReflectionHelper.GetProperty(comp, "isSelected") ?? false),
                        ["isHovered"] = (bool)(XRReflectionHelper.GetProperty(comp, "isHovered") ?? false)
                    };

                    if (verbose)
                        entry["properties"] = XRReflectionHelper.GetComponentInfo(comp);

                    results.Add(entry);
                }
            }

            // TeleportationArea/Anchor are interactables too; include them in the lookup
            foreach (var typeName in new[] { "TeleportationArea", "TeleportationAnchor" })
            {
                var found = XRReflectionHelper.FindComponentsOfXRType(typeName);
                foreach (var comp in found)
                {
                    results.Add(new Dictionary<string, object>
                    {
                        ["type"] = comp.GetType().Name,
                        ["gameObject"] = comp.gameObject.name,
                        ["entityId"] = UnityObjectIdUtility.GetEntityId(comp.gameObject),
                        ["instanceId"] = UnityObjectIdUtility.GetObjectId(comp.gameObject),
                        ["path"] = GameObjectFinder.GetPath(comp.gameObject),
                        ["enabled"] = comp is Behaviour b2 ? b2.enabled : true
                    });
                }
            }

            return new
            {
                success = true,
                count = results.Count,
                interactables = results,
                xriVersion = XRReflectionHelper.XRIMajorVersion
            };
#endif
        }

        // ==================================================================================
        // Locomotion skills (5)
        // ==================================================================================

        public static object XRSetupTeleportation(
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            // Locate the XR Origin
            GameObject go;
            if (string.IsNullOrEmpty(name) && instanceId == 0 && string.IsNullOrEmpty(path) && !UnityObjectIdUtility.IsGivenEntityId(entityId))
            {
                var origin = XRReflectionHelper.FindFirstOfXRType("XROrigin");
                if (origin == null)
                    return new { error = "No XR Origin found in scene. Create one via xr:setup_rig, or specify the target object." };
                go = origin.gameObject;
            }
            else
            {
                var (found, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
                if (findErr != null) return findErr;
                go = found;
            }

            Undo.RecordObject(go, "Setup Teleportation");

            var comp = XRReflectionHelper.AddXRComponent(go, "TeleportationProvider");
            if (comp == null)
                return new { error = "Failed to add TeleportationProvider. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add TeleportationProvider");
            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                providerType = comp.GetType().Name,
                note = "Now create teleport targets via xr:add_teleport_area or xr:add_teleport_anchor."
            };
#endif
        }

        public static object XRAddTeleportArea(
            string name = null, int instanceId = 0, string path = null,
            string matchOrientation = "WorldSpaceUp", string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            Undo.RecordObject(go, "Add TeleportationArea");

            var comp = XRReflectionHelper.AddXRComponent(go, "TeleportationArea");
            if (comp == null)
                return new { error = "Failed to add TeleportationArea. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add TeleportationArea");

            if (!string.IsNullOrEmpty(matchOrientation))
                XRReflectionHelper.SetEnumProperty(comp, "matchOrientation", matchOrientation);

            // Raycast detection depends on a collider; make sure one exists
            if (go.GetComponent<Collider>() == null)
            {
                var meshFilter = go.GetComponent<MeshFilter>();
                if (meshFilter != null && meshFilter.sharedMesh != null)
                    go.AddComponent<MeshCollider>();
                else
                    go.AddComponent<BoxCollider>();
            }

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                teleportType = "TeleportationArea",
                matchOrientation,
                matchOrientationOptions = XRReflectionHelper.GetEnumValues(comp, "matchOrientation")
            };
#endif
        }

        public static object XRAddTeleportAnchor(
            string name = "Teleport Anchor",
            float x = 0, float y = 0, float z = 0,
            float rotY = 0,
            string matchOrientation = "TargetUpAndForward",
            string parent = null)
        {
#if !XRI
            return NoXRI();
#else
            var go = new GameObject(name);
            go.transform.position = new Vector3(x, y, z);
            go.transform.rotation = Quaternion.Euler(0, rotY, 0);

            if (!string.IsNullOrEmpty(parent))
            {
                var parentGo = GameObjectFinder.Find(parent);
                if (parentGo != null)
                    go.transform.SetParent(parentGo.transform, true);
            }

            var comp = XRReflectionHelper.AddXRComponent(go, "TeleportationAnchor");
            if (comp == null)
            {
                UnityEngine.Object.DestroyImmediate(go);
                return new { error = "Failed to add TeleportationAnchor. Type not found in current XRI version." };
            }

            if (!string.IsNullOrEmpty(matchOrientation))
                XRReflectionHelper.SetEnumProperty(comp, "matchOrientation", matchOrientation);

            // Add a small collider for raycast detection
            var collider = go.AddComponent<BoxCollider>();
            collider.size = new Vector3(1, 0.01f, 1);
            var visual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            visual.name = "Anchor Visual";
            visual.transform.SetParent(go.transform, false);
            visual.transform.localScale = new Vector3(1, 0.02f, 1);
            var renderer = visual.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
                renderer.sharedMaterial.color = new Color(0, 0.8f, 1, 0.5f);
            }
            // Remove the collider the visualization primitive comes with
            var visualCollider = visual.GetComponent<Collider>();
            if (visualCollider != null)
                UnityEngine.Object.DestroyImmediate(visualCollider);

            Undo.RegisterCreatedObjectUndo(go, "Create Teleport Anchor");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                teleportType = "TeleportationAnchor",
                position = new { x, y, z },
                rotationY = rotY,
                matchOrientation
            };
#endif
        }

        public static object XRSetupContinuousMove(
            string name = null, int instanceId = 0, string path = null,
            float moveSpeed = 2f,
            bool enableStrafe = true,
            bool enableFly = false, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            // Locate the XR Origin
            GameObject go;
            if (string.IsNullOrEmpty(name) && instanceId == 0 && string.IsNullOrEmpty(path) && !UnityObjectIdUtility.IsGivenEntityId(entityId))
            {
                var origin = XRReflectionHelper.FindFirstOfXRType("XROrigin");
                if (origin == null)
                    return new { error = "No XR Origin found in scene. Create one via xr:setup_rig, or specify the target object." };
                go = origin.gameObject;
            }
            else
            {
                var (found, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
                if (findErr != null) return findErr;
                go = found;
            }

            Undo.RecordObject(go, "Setup Continuous Move");

            // Try ActionBased first, then fall back to the generic type
            var comp = XRReflectionHelper.AddXRComponent(go, "ActionBasedContinuousMoveProvider")
                    ?? XRReflectionHelper.AddXRComponent(go, "ContinuousMoveProvider");

            if (comp == null)
                return new { error = "Failed to add ContinuousMoveProvider. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add ContinuousMoveProvider");

            XRReflectionHelper.SetProperty(comp, "moveSpeed", moveSpeed);
            XRReflectionHelper.SetProperty(comp, "enableStrafe", enableStrafe);
            XRReflectionHelper.SetProperty(comp, "enableFly", enableFly);

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                providerType = comp.GetType().Name,
                moveSpeed,
                enableStrafe,
                enableFly
            };
#endif
        }

        public static object XRSetupTurnProvider(
            string name = null, int instanceId = 0, string path = null,
            string turnType = "Snap",
            float turnAmount = 45f,
            float turnSpeed = 90f, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            // Locate the XR Origin
            GameObject go;
            if (string.IsNullOrEmpty(name) && instanceId == 0 && string.IsNullOrEmpty(path) && !UnityObjectIdUtility.IsGivenEntityId(entityId))
            {
                var origin = XRReflectionHelper.FindFirstOfXRType("XROrigin");
                if (origin == null)
                    return new { error = "No XR Origin found in scene. Create one via xr:setup_rig, or specify the target object." };
                go = origin.gameObject;
            }
            else
            {
                var (found, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
                if (findErr != null) return findErr;
                go = found;
            }

            Undo.RecordObject(go, "Setup Turn Provider");

            bool isSnap = turnType.Equals("Snap", StringComparison.OrdinalIgnoreCase);
            Component comp;

            if (isSnap)
            {
                comp = XRReflectionHelper.AddXRComponent(go, "ActionBasedSnapTurnProvider")
                    ?? XRReflectionHelper.AddXRComponent(go, "SnapTurnProvider");
                if (comp != null)
                    XRReflectionHelper.SetProperty(comp, "turnAmount", turnAmount);
            }
            else
            {
                comp = XRReflectionHelper.AddXRComponent(go, "ActionBasedContinuousTurnProvider")
                    ?? XRReflectionHelper.AddXRComponent(go, "ContinuousTurnProvider");
                if (comp != null)
                    XRReflectionHelper.SetProperty(comp, "turnSpeed", turnSpeed);
            }

            if (comp == null)
                return new { error = $"Failed to add {turnType}TurnProvider. Type not found in current XRI version." };

            Undo.RegisterCreatedObjectUndo(comp, "Add Turn Provider");
            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                providerType = comp.GetType().Name,
                turnType,
                turnAmount = isSnap ? turnAmount : 0f,
                turnSpeed = isSnap ? 0f : turnSpeed
            };
#endif
        }

        // ==================================================================================
        // Advanced skills (4)
        // ==================================================================================

        public static object XRSetupUICanvas(
            string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var canvas = go.GetComponent<Canvas>();
            if (canvas == null)
                return new { error = $"'{go.name}' does not have a Canvas component." };

            Undo.RecordObject(go, "Setup XR UI Canvas");

            if (canvas.renderMode != RenderMode.WorldSpace)
            {
                canvas.renderMode = RenderMode.WorldSpace;
                // Set sensible defaults for world-space XR canvases
                var rt = canvas.GetComponent<RectTransform>();
                if (rt != null)
                {
                    rt.sizeDelta = new Vector2(400, 300);
                    rt.localScale = new Vector3(0.001f, 0.001f, 0.001f);
                }
            }

            var standardRaycaster = go.GetComponent<UnityEngine.UI.GraphicRaycaster>();
            bool removedStandard = false;
            if (standardRaycaster != null)
            {
                Undo.DestroyObjectImmediate(standardRaycaster);
                removedStandard = true;
            }

            var trackedRaycaster = XRReflectionHelper.AddXRComponent(go, "TrackedDeviceGraphicRaycaster");
            bool addedTracked = trackedRaycaster != null;

            WorkflowManager.SnapshotObject(go);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                removedStandardRaycaster = removedStandard,
                addedTrackedDeviceRaycaster = addedTracked,
                renderMode = "WorldSpace",
                note = addedTracked ? null : "TrackedDeviceGraphicRaycaster type not found. Ensure XRI UI module is installed."
            };
#endif
        }

        public static object XRConfigureHaptics(
            string name = null, int instanceId = 0, string path = null,
            float selectIntensity = 0.5f,
            float selectDuration = 0.1f,
            float hoverIntensity = 0.1f,
            float hoverDuration = 0.05f, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var comp = XRReflectionHelper.GetXRComponent(go, "XRRayInteractor")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRDirectInteractor")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRSocketInteractor")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRBaseInteractor");

            if (comp == null)
                return new { error = $"No XR interactor found on '{go.name}'." };

            Undo.RecordObject(comp, "Configure Haptics");
            WorkflowManager.SnapshotObject(comp);

            var changed = new List<string>();

            // Haptic property names differ across versions; try common naming conventions one by one
            if (XRReflectionHelper.SetProperty(comp, "playHapticsOnSelectEntered", true))
                changed.Add("playHapticsOnSelectEntered");
            if (XRReflectionHelper.SetProperty(comp, "hapticSelectEnterIntensity", selectIntensity))
                changed.Add("hapticSelectEnterIntensity");
            if (XRReflectionHelper.SetProperty(comp, "hapticSelectEnterDuration", selectDuration))
                changed.Add("hapticSelectEnterDuration");
            if (XRReflectionHelper.SetProperty(comp, "playHapticsOnHoverEntered", hoverIntensity > 0))
                changed.Add("playHapticsOnHoverEntered");
            if (XRReflectionHelper.SetProperty(comp, "hapticHoverEnterIntensity", hoverIntensity))
                changed.Add("hapticHoverEnterIntensity");
            if (XRReflectionHelper.SetProperty(comp, "hapticHoverEnterDuration", hoverDuration))
                changed.Add("hapticHoverEnterDuration");

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                interactorType = comp.GetType().Name,
                changedProperties = changed,
                selectIntensity,
                selectDuration,
                hoverIntensity,
                hoverDuration,
                note = changed.Count == 0 ? "Haptic properties not found on this interactor type. Haptics API may differ in your XRI version." : null
            };
#endif
        }

        public static object XRAddInteractionEvent(
            string name = null, int instanceId = 0, string path = null,
            string eventType = "selectEntered",
            string targetName = null,
            string targetMethod = null, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            if (Validate.Required(targetName, "targetName") is object err1) return err1;
            if (Validate.Required(targetMethod, "targetMethod") is object err2) return err2;

            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            var comp = XRReflectionHelper.GetXRComponent(go, "XRGrabInteractable")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRSimpleInteractable")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRBaseInteractable");

            if (comp == null)
                return new { error = $"No XR interactable found on '{go.name}'." };

            var targetGo = GameObjectFinder.Find(targetName);
            if (targetGo == null)
                return new { error = $"Target GameObject '{targetName}' not found." };

            var eventProp = comp.GetType().GetProperty(eventType,
                BindingFlags.Public | BindingFlags.Instance);
            if (eventProp == null)
                return new
                {
                    error = $"Event '{eventType}' not found on {comp.GetType().Name}.",
                    availableEvents = new[] { "selectEntered", "selectExited", "hoverEntered", "hoverExited",
                        "firstSelectEntered", "lastSelectExited", "firstHoverEntered", "lastHoverExited",
                        "activated", "deactivated" }
                };

            Undo.RecordObject(comp, "Add XR Interaction Event");
            WorkflowManager.SnapshotObject(comp);

            var eventObj = eventProp.GetValue(comp);
            if (eventObj == null)
                return new { error = $"Event '{eventType}' returned null." };

            MonoBehaviour targetComponent = null;
            MethodInfo targetMethodInfo = null;
            foreach (var targetComp in targetGo.GetComponents<MonoBehaviour>())
            {
                var method = targetComp.GetType().GetMethod(targetMethod,
                    BindingFlags.Public | BindingFlags.Instance);
                if (method != null)
                {
                    targetComponent = targetComp;
                    targetMethodInfo = method;
                    break;
                }
            }

            if (targetComponent == null || targetMethodInfo == null)
                return new { error = $"Method '{targetMethod}' not found on any component of '{targetName}'." };

            var addMethod = typeof(UnityEditor.Events.UnityEventTools).GetMethods()
                .FirstOrDefault(m => m.Name == "AddVoidPersistentListener" && m.GetParameters().Length == 2);

            if (addMethod != null)
            {
                var action = Delegate.CreateDelegate(typeof(UnityEngine.Events.UnityAction), targetComponent, targetMethodInfo, false);
                if (action != null)
                {
                    addMethod.Invoke(null, new object[] { eventObj, action });
                }
            }

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                eventType,
                targetObject = targetName,
                targetMethod,
                interactableType = comp.GetType().Name
            };
#endif
        }

        public static object XRConfigureInteractionLayers(
            string name = null, int instanceId = 0, string path = null,
            string layers = "Default",
            bool isInteractor = true, string entityId = null)
        {
#if !XRI
            return NoXRI();
#else
            var (go, findErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (findErr != null) return findErr;

            Component comp;
            if (isInteractor)
            {
                comp = XRReflectionHelper.GetXRComponent(go, "XRRayInteractor")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRDirectInteractor")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRSocketInteractor")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRBaseInteractor");
            }
            else
            {
                comp = XRReflectionHelper.GetXRComponent(go, "XRGrabInteractable")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRSimpleInteractable")
                    ?? XRReflectionHelper.GetXRComponent(go, "XRBaseInteractable");
            }

            if (comp == null)
                return new { error = $"No XR {(isInteractor ? "interactor" : "interactable")} found on '{go.name}'." };

            // Resolved before anything is recorded: an unknown layer name used to yield mask 0 (Nothing), and garbage
            // input that also failed the integer fallback wrote nothing, while the call reported success.
            if (!TryResolveInteractionLayerMask(layers, out var mask, out var maskError))
                return maskError;

            Undo.RecordObject(comp, "Configure Interaction Layers");
            WorkflowManager.SnapshotObject(comp);
            if (!XRReflectionHelper.SetProperty(comp, "interactionLayers", mask))
                return new { error = $"Could not write interactionLayers on {comp.GetType().Name}.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "layers" };

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                componentType = comp.GetType().Name,
                layers,
                isInteractor
            };
#endif
        }

        // ==================================================================================
        // Helper methods
        // ==================================================================================

        private static Vector3? ParseVector3(string csv)
        {
            if (string.IsNullOrEmpty(csv)) return null;
            var parts = csv.Split(',');
            if (parts.Length != 3) return null;
            var style = System.Globalization.NumberStyles.Float;
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            if (float.TryParse(parts[0].Trim(), style, culture, out var x) &&
                float.TryParse(parts[1].Trim(), style, culture, out var y) &&
                float.TryParse(parts[2].Trim(), style, culture, out var z))
                return new Vector3(x, y, z);
            return null;
        }

        /// <summary>
        /// An integer is taken as the mask itself; otherwise every comma-separated name must be a defined interaction
        /// layer (InteractionLayerMask.GetMask returns 0 for an unknown name instead of failing).
        /// </summary>
        private static bool TryResolveInteractionLayerMask(string layers, out object mask, out object error)
        {
            mask = null;
            error = null;
            if (int.TryParse(layers?.Trim(), out var numeric))
            {
                mask = numeric;
                return true;
            }

            var getMask = XRReflectionHelper.ResolveXRType("InteractionLayerMask")?
                .GetMethod("GetMask", BindingFlags.Public | BindingFlags.Static);
            if (getMask == null)
            {
                error = new { error = "InteractionLayerMask.GetMask was not found in this XR Interaction Toolkit version; nothing was changed." };
                return false;
            }

            var names = (layers ?? string.Empty).Split(',').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            if (names.Length == 0)
            {
                error = new { error = "layers is empty; pass layer names (comma-separated) or an integer mask.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "layers" };
                return false;
            }

            var unknown = names.Where(n => Convert.ToInt32(getMask.Invoke(null, new object[] { new[] { n } })) == 0).ToArray();
            if (unknown.Length > 0)
            {
                error = new
                {
                    error = $"Unknown interaction layer(s): {string.Join(", ", unknown)}. Define them in the XR Interaction Toolkit's interaction layer settings, or pass an integer mask.",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "layers",
                };
                return false;
            }

            mask = getMask.Invoke(null, new object[] { names });
            return true;
        }

        private static Type FindTrackedPoseDriverType()
        {
            // Unity 2022+: UnityEngine.InputSystem.XR.TrackedPoseDriver (Input System package)
            var newType = XRReflectionHelper.FindTypeInAssemblies("UnityEngine.InputSystem.XR.TrackedPoseDriver");
            if (newType != null) return newType;

            // Legacy: UnityEngine.XR.TrackedPoseDriver (built-in)
            var legacyType = XRReflectionHelper.FindTypeInAssemblies("UnityEngine.XR.TrackedPoseDriver");
            if (legacyType != null) return legacyType;

            // One more fallback: UnityEngine.SpatialTracking.TrackedPoseDriver
            return XRReflectionHelper.FindTypeInAssemblies("UnityEngine.SpatialTracking.TrackedPoseDriver");
        }
    }
}

// Producer:Betsy
