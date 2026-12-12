using UnityEngine;
using UnityEditor;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using UnitySkills.Internal;

namespace UnitySkills
{
    public static partial class XRSkills
    {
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
