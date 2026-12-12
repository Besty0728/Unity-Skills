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
    }
}

// Producer:Betsy
