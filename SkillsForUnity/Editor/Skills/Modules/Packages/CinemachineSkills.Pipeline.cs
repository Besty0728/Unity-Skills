using UnityEngine;
using UnityEditor;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Object = UnityEngine.Object;
using UnitySkills.Internal;

#if CINEMACHINE_3
using Unity.Cinemachine;
#elif CINEMACHINE_2
using Cinemachine;
#endif

#if SPLINES_2
using UnityEngine.Splines;
#endif

namespace UnitySkills
{
    public static partial class CinemachineSkills
    {
        // ===================== Body / Aim stage configuration =====================

        public static object CinemachineConfigureBody(
            string vcamName = null, int instanceId = 0, string path = null,
            // Follow / Transposer offset
            float? offsetX = null, float? offsetY = null, float? offsetZ = null,
            string bindingMode = null,
            float? dampingX = null, float? dampingY = null, float? dampingZ = null,
            // OrbitalFollow / OrbitalTransposer
            string orbitStyle = null, float? radius = null,
            float? topHeight = null, float? topRadius = null,
            float? midHeight = null, float? midRadius = null,
            float? bottomHeight = null, float? bottomRadius = null,
            // ThirdPersonFollow
            float? shoulderX = null, float? shoulderY = null, float? shoulderZ = null,
            float? verticalArmLength = null, float? cameraSide = null,
            // PositionComposer / FramingTransposer
            float? cameraDistance = null,
            float? screenX = null, float? screenY = null,
            float? deadZoneWidth = null, float? deadZoneHeight = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var body = CinemachineAdapter.GetPipelineComponent(go, "Body");
            if (body == null) return new { error = "No Body stage component found. Add one first (e.g. CinemachineFollow, CinemachineOrbitalFollow)." };

            WorkflowManager.SnapshotObject(body);
            Undo.RecordObject(body, "Configure Body");
            var typeName = body.GetType().Name;
            var changes = new List<string>();
            var warnings = new List<string>();

            void TrySet(string prop, object val, string label)
            {
                if (val == null) return;
                if (SetFieldOrProperty(body, prop, val)) changes.Add($"{label}={val}");
                else warnings.Add($"Failed to set {label} ({prop})");
            }

            // --- Follow / Transposer ---
            if (typeName.Contains("Follow") && !typeName.Contains("ThirdPerson") && !typeName.Contains("Orbital")
                || typeName.Contains("Transposer") && !typeName.Contains("Orbital") && !typeName.Contains("Framing"))
            {
#if CINEMACHINE_3
                if (offsetX.HasValue || offsetY.HasValue || offsetZ.HasValue)
                {
                    var f = (CinemachineFollow)body;
                    var cur = f.FollowOffset;
                    f.FollowOffset = new Vector3(offsetX ?? cur.x, offsetY ?? cur.y, offsetZ ?? cur.z);
                    changes.Add($"offset=({f.FollowOffset.x},{f.FollowOffset.y},{f.FollowOffset.z})");
                }
                TrySet("TrackerSettings.BindingMode", bindingMode, "bindingMode");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var f = (CinemachineFollow)body;
                    var cur = f.TrackerSettings.PositionDamping;
                    var ts = f.TrackerSettings;
                    ts.PositionDamping = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    f.TrackerSettings = ts;
                    changes.Add($"damping=({ts.PositionDamping.x},{ts.PositionDamping.y},{ts.PositionDamping.z})");
                }
#else
                TrySet("m_FollowOffset", offsetX.HasValue || offsetY.HasValue || offsetZ.HasValue ? (object)null : null, "");
                if (offsetX.HasValue || offsetY.HasValue || offsetZ.HasValue)
                {
                    var cur = (Vector3)body.GetType().GetField("m_FollowOffset")?.GetValue(body);
                    var v = new Vector3(offsetX ?? cur.x, offsetY ?? cur.y, offsetZ ?? cur.z);
                    body.GetType().GetField("m_FollowOffset")?.SetValue(body, v);
                    changes.Add($"offset=({v.x},{v.y},{v.z})");
                }
                TrySet("m_BindingMode", bindingMode, "bindingMode");
                TrySet("m_XDamping", dampingX, "dampingX");
                TrySet("m_YDamping", dampingY, "dampingY");
                TrySet("m_ZDamping", dampingZ, "dampingZ");
#endif
            }
            // --- OrbitalFollow / OrbitalTransposer ---
            else if (typeName.Contains("Orbital"))
            {
#if CINEMACHINE_3
                TrySet("OrbitStyle", orbitStyle, "orbitStyle");
                TrySet("Radius", radius, "radius");
                TrySet("TrackerSettings.BindingMode", bindingMode, "bindingMode");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var o = (CinemachineOrbitalFollow)body;
                    var cur = o.TrackerSettings.PositionDamping;
                    var ts = o.TrackerSettings;
                    ts.PositionDamping = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    o.TrackerSettings = ts;
                    changes.Add($"damping=({ts.PositionDamping.x},{ts.PositionDamping.y},{ts.PositionDamping.z})");
                }
                if (topHeight.HasValue || topRadius.HasValue || midHeight.HasValue || midRadius.HasValue || bottomHeight.HasValue || bottomRadius.HasValue)
                {
                    var o = (CinemachineOrbitalFollow)body;
                    var orbits = o.Orbits;
                    if (topHeight.HasValue) { orbits.Top.Height = topHeight.Value; changes.Add($"topH={topHeight.Value}"); }
                    if (topRadius.HasValue) { orbits.Top.Radius = topRadius.Value; changes.Add($"topR={topRadius.Value}"); }
                    if (midHeight.HasValue) { orbits.Center.Height = midHeight.Value; changes.Add($"midH={midHeight.Value}"); }
                    if (midRadius.HasValue) { orbits.Center.Radius = midRadius.Value; changes.Add($"midR={midRadius.Value}"); }
                    if (bottomHeight.HasValue) { orbits.Bottom.Height = bottomHeight.Value; changes.Add($"botH={bottomHeight.Value}"); }
                    if (bottomRadius.HasValue) { orbits.Bottom.Radius = bottomRadius.Value; changes.Add($"botR={bottomRadius.Value}"); }
                    o.Orbits = orbits;
                }
#else
                TrySet("m_BindingMode", bindingMode, "bindingMode");
                TrySet("m_XDamping", dampingX, "dampingX");
                TrySet("m_YDamping", dampingY, "dampingY");
                TrySet("m_ZDamping", dampingZ, "dampingZ");
#endif
            }
            // --- ThirdPersonFollow ---
            else if (typeName.Contains("ThirdPerson") || typeName.Contains("3rdPerson"))
            {
#if CINEMACHINE_3
                if (shoulderX.HasValue || shoulderY.HasValue || shoulderZ.HasValue)
                {
                    var tp = (CinemachineThirdPersonFollow)body;
                    var cur = tp.ShoulderOffset;
                    tp.ShoulderOffset = new Vector3(shoulderX ?? cur.x, shoulderY ?? cur.y, shoulderZ ?? cur.z);
                    changes.Add($"shoulder=({tp.ShoulderOffset.x},{tp.ShoulderOffset.y},{tp.ShoulderOffset.z})");
                }
                TrySet("VerticalArmLength", verticalArmLength, "armLength");
                TrySet("CameraSide", cameraSide, "cameraSide");
                TrySet("CameraDistance", cameraDistance, "distance");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var tp = (CinemachineThirdPersonFollow)body;
                    var cur = tp.Damping;
                    tp.Damping = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    changes.Add($"damping=({tp.Damping.x},{tp.Damping.y},{tp.Damping.z})");
                }
#else
                TrySet("ShoulderOffset", shoulderX.HasValue || shoulderY.HasValue || shoulderZ.HasValue ? (object)null : null, "");
                if (shoulderX.HasValue || shoulderY.HasValue || shoulderZ.HasValue)
                {
                    var cur = (Vector3)(body.GetType().GetField("ShoulderOffset")?.GetValue(body) ?? Vector3.zero);
                    var v = new Vector3(shoulderX ?? cur.x, shoulderY ?? cur.y, shoulderZ ?? cur.z);
                    body.GetType().GetField("ShoulderOffset")?.SetValue(body, v);
                    changes.Add($"shoulder=({v.x},{v.y},{v.z})");
                }
                TrySet("VerticalArmLength", verticalArmLength, "armLength");
                TrySet("CameraSide", cameraSide, "cameraSide");
                TrySet("CameraDistance", cameraDistance, "distance");
                TrySet("Damping", dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue ? (object)null : null, "");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var cur = (Vector3)(body.GetType().GetField("Damping")?.GetValue(body) ?? Vector3.zero);
                    var v = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    body.GetType().GetField("Damping")?.SetValue(body, v);
                    changes.Add($"damping=({v.x},{v.y},{v.z})");
                }
#endif
            }
            // --- PositionComposer / FramingTransposer ---
            else if (typeName.Contains("PositionComposer") || typeName.Contains("FramingTransposer"))
            {
                TrySet("CameraDistance", cameraDistance, "distance");
#if CINEMACHINE_3
                TrySet("Composition.ScreenPosition", screenX.HasValue && screenY.HasValue ? (object)new Vector2(screenX.Value, screenY.Value) : null, "screen");
                if (screenX.HasValue && !screenY.HasValue) TrySet("Composition.ScreenPosition.x", screenX, "screenX");
                if (screenY.HasValue && !screenX.HasValue) TrySet("Composition.ScreenPosition.y", screenY, "screenY");
                TrySet("Composition.DeadZone.Size", deadZoneWidth.HasValue && deadZoneHeight.HasValue ? (object)new Vector2(deadZoneWidth.Value, deadZoneHeight.Value) : null, "deadZone");
                if (dampingX.HasValue || dampingY.HasValue || dampingZ.HasValue)
                {
                    var cur = (Vector3)(body.GetType().GetField("Damping")?.GetValue(body) ?? Vector3.zero);
                    var v = new Vector3(dampingX ?? cur.x, dampingY ?? cur.y, dampingZ ?? cur.z);
                    body.GetType().GetField("Damping")?.SetValue(body, v);
                    changes.Add($"damping=({v.x},{v.y},{v.z})");
                }
#else
                TrySet("m_ScreenX", screenX, "screenX");
                TrySet("m_ScreenY", screenY, "screenY");
                TrySet("m_DeadZoneWidth", deadZoneWidth, "deadZoneW");
                TrySet("m_DeadZoneHeight", deadZoneHeight, "deadZoneH");
                TrySet("m_XDamping", dampingX, "dampingX");
                TrySet("m_YDamping", dampingY, "dampingY");
                TrySet("m_ZDamping", dampingZ, "dampingZ");
#endif
            }
            else
            {
                // Generic fallback: for unrecognized component types, just try each offset/damping parameter.
                TrySet("FollowOffset", offsetX.HasValue || offsetY.HasValue || offsetZ.HasValue ? (object)new Vector3(offsetX ?? 0, offsetY ?? 0, offsetZ ?? 0) : null, "offset");
            }

            EditorUtility.SetDirty(body);
            // Like configure_extension / configure_impulse_source: nothing applied is a failure, not success with a note.
            if (changes.Count == 0)
                return new { error = $"No changes applied to {typeName}: the supplied parameters do not apply to it, or every write failed (see warnings).", componentType = typeName, warnings };
            return new { success = true, componentType = typeName, changes = string.Join(", ", changes), warnings };
#endif
        }

        public static object CinemachineConfigureAim(
            string vcamName = null, int instanceId = 0, string path = null,
            // Composer / RotationComposer
            float? screenX = null, float? screenY = null,
            float? deadZoneWidth = null, float? deadZoneHeight = null,
            float? softZoneWidth = null, float? softZoneHeight = null,
            float? horizontalDamping = null, float? verticalDamping = null,
            float? lookaheadTime = null, float? lookaheadSmoothing = null,
            bool? centerOnActivate = null,
            // PanTilt / POV
            string referenceFrame = null,
            float? panValue = null, float? tiltValue = null,
            // Target offset
            float? targetOffsetX = null, float? targetOffsetY = null, float? targetOffsetZ = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            var aim = CinemachineAdapter.GetPipelineComponent(go, "Aim");
            if (aim == null) return new { error = "No Aim stage component found. Add one first (e.g. CinemachineRotationComposer, CinemachinePanTilt)." };

            WorkflowManager.SnapshotObject(aim);
            Undo.RecordObject(aim, "Configure Aim");
            var typeName = aim.GetType().Name;
            var changes = new List<string>();
            var warnings = new List<string>();

            void TrySet(string prop, object val, string label)
            {
                if (val == null) return;
                if (SetFieldOrProperty(aim, prop, val)) changes.Add($"{label}={val}");
                else warnings.Add($"Failed to set {label} ({prop})");
            }

            if (typeName.Contains("Composer") || typeName.Contains("GroupComposer"))
            {
#if CINEMACHINE_3
                TrySet("CenterOnActivate", centerOnActivate, "centerOnActivate");
                if (screenX.HasValue || screenY.HasValue)
                {
                    var rc = (CinemachineRotationComposer)aim;
                    var cur = rc.Composition.ScreenPosition;
                    var pos = new Vector2(screenX ?? cur.x, screenY ?? cur.y);
                    var comp = rc.Composition;
                    comp.ScreenPosition = pos;
                    rc.Composition = comp;
                    changes.Add($"screen=({pos.x},{pos.y})");
                }
                // CM3's RotationComposer has no m_DeadZoneWidth/Height, m_SoftZoneWidth/Height
                // fields (those belong to CM2's Composer); the equivalents are Composition.DeadZone.Size and
                // Composition.HardLimits.Size (Unity's own CM2->CM3 upgrader maps SoftZone to
                // HardLimits, not to a same-named "SoftZone" field). Without this branch these four parameters silently fail:
                // TrySet only recognizes the old field names, and the old names don't exist here, so nothing actually gets tried.
                if (deadZoneWidth.HasValue || deadZoneHeight.HasValue)
                {
                    var rc = (CinemachineRotationComposer)aim;
                    var comp = rc.Composition;
                    var cur = comp.DeadZone.Size;
                    comp.DeadZone.Size = new Vector2(deadZoneWidth ?? cur.x, deadZoneHeight ?? cur.y);
                    comp.DeadZone.Enabled = true;
                    rc.Composition = comp;
                    changes.Add($"deadZone=({comp.DeadZone.Size.x},{comp.DeadZone.Size.y})");
                }
                if (softZoneWidth.HasValue || softZoneHeight.HasValue)
                {
                    var rc = (CinemachineRotationComposer)aim;
                    var comp = rc.Composition;
                    var cur = comp.HardLimits.Size;
                    comp.HardLimits.Size = new Vector2(softZoneWidth ?? cur.x, softZoneHeight ?? cur.y);
                    comp.HardLimits.Enabled = true;
                    rc.Composition = comp;
                    changes.Add($"softZone=({comp.HardLimits.Size.x},{comp.HardLimits.Size.y})");
                }
                TrySet("Damping", horizontalDamping.HasValue && verticalDamping.HasValue ? (object)new Vector2(horizontalDamping.Value, verticalDamping.Value) : null, "damping");
                if (horizontalDamping.HasValue && !verticalDamping.HasValue) TrySet("Damping.x", horizontalDamping, "hDamping");
                if (verticalDamping.HasValue && !horizontalDamping.HasValue) TrySet("Damping.y", verticalDamping, "vDamping");
                TrySet("Lookahead.Time", lookaheadTime, "lookaheadTime");
                TrySet("Lookahead.Smoothing", lookaheadSmoothing, "lookaheadSmooth");
                if (targetOffsetX.HasValue || targetOffsetY.HasValue || targetOffsetZ.HasValue)
                {
                    var rc = (CinemachineRotationComposer)aim;
                    var cur = rc.TargetOffset;
                    rc.TargetOffset = new Vector3(targetOffsetX ?? cur.x, targetOffsetY ?? cur.y, targetOffsetZ ?? cur.z);
                    changes.Add($"targetOffset=({rc.TargetOffset.x},{rc.TargetOffset.y},{rc.TargetOffset.z})");
                }
#else
                TrySet("m_CenterOnActivate", centerOnActivate, "centerOnActivate");
                TrySet("m_ScreenX", screenX, "screenX");
                TrySet("m_ScreenY", screenY, "screenY");
                TrySet("m_DeadZoneWidth", deadZoneWidth, "deadZoneW");
                TrySet("m_DeadZoneHeight", deadZoneHeight, "deadZoneH");
                TrySet("m_SoftZoneWidth", softZoneWidth, "softZoneW");
                TrySet("m_SoftZoneHeight", softZoneHeight, "softZoneH");
                TrySet("m_HorizontalDamping", horizontalDamping, "hDamping");
                TrySet("m_VerticalDamping", verticalDamping, "vDamping");
                TrySet("m_LookaheadTime", lookaheadTime, "lookaheadTime");
                TrySet("m_LookaheadSmoothing", lookaheadSmoothing, "lookaheadSmooth");
                if (targetOffsetX.HasValue || targetOffsetY.HasValue || targetOffsetZ.HasValue)
                {
                    var cur = (Vector3)(aim.GetType().GetField("m_TrackedObjectOffset")?.GetValue(aim) ?? Vector3.zero);
                    var v = new Vector3(targetOffsetX ?? cur.x, targetOffsetY ?? cur.y, targetOffsetZ ?? cur.z);
                    aim.GetType().GetField("m_TrackedObjectOffset")?.SetValue(aim, v);
                    changes.Add($"targetOffset=({v.x},{v.y},{v.z})");
                }
#endif
            }
            else if (typeName.Contains("PanTilt") || typeName.Contains("POV"))
            {
#if CINEMACHINE_3
                TrySet("ReferenceFrame", referenceFrame, "referenceFrame");
                TrySet("PanAxis.Value", panValue, "pan");
                TrySet("TiltAxis.Value", tiltValue, "tilt");
#else
                TrySet("m_HorizontalAxis.Value", panValue, "pan");
                TrySet("m_VerticalAxis.Value", tiltValue, "tilt");
#endif
            }

            EditorUtility.SetDirty(aim);
            if (changes.Count == 0)
                return new { error = $"No changes applied to {typeName}: the supplied parameters do not apply to it, or every write failed (see warnings).", componentType = typeName, warnings };
            return new { success = true, componentType = typeName, changes = string.Join(", ", changes), warnings };
#endif
        }

        // ===================== Extensions / Impulse configuration =====================

        public static object CinemachineConfigureExtension(
            string vcamName = null, int instanceId = 0, string path = null,
            string extensionName = null,
            // Confiner
            string boundingShapeName = null,
            float? damping = null,
            float? slowingDistance = null,
            // Deoccluder / Collider
            float? cameraRadius = null,
            string strategy = null,
            int? maximumEffort = null,
            float? smoothingTime = null,
            // FollowZoom
            float? width = null,
            float? fovMin = null,
            float? fovMax = null,
            // GroupFraming
            string framingMode = null,
            float? framingSize = null,
            string sizeAdjustment = null, string entityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            var (go, err) = GameObjectFinder.FindOrError(vcamName, instanceId, path, entityId: entityId);
            if (err != null) return err;

            // An unresolved extensionName used to fall back to the first extension, configuring a different one.
            MonoBehaviour ext = null;
            if (!string.IsNullOrEmpty(extensionName))
            {
                var type = FindCinemachineType(extensionName);
                if (type != null && typeof(CinemachineExtension).IsAssignableFrom(type)) ext = go.GetComponent(type) as MonoBehaviour;
                if (ext == null)
                {
                    var present = go.GetComponents<CinemachineExtension>().Select(e => e.GetType().Name).ToArray();
                    return new
                    {
                        error = $"'{go.name}' has no extension '{extensionName}'. Extensions on it: {(present.Length > 0 ? string.Join(", ", present) : "none")}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        parameter = "extensionName",
                    };
                }
            }
            else
            {
                // When unspecified, automatically use the first CinemachineExtension on the object.
                var exts = go.GetComponents<CinemachineExtension>();
                ext = exts.Length > 0 ? exts[0] : null;
            }
            if (ext == null) return new { error = "No Cinemachine extension found. Add one first with cinemachine_rig:add_extension." };

            Collider2D shape2D = null;
            Collider shape3D = null;
            if (!string.IsNullOrEmpty(boundingShapeName))
            {
                var (shapeGo, shapeErr) = GameObjectFinder.FindOrError(name: boundingShapeName);
                if (shapeErr != null) return shapeErr;
                shape2D = shapeGo.GetComponent<Collider2D>();
                shape3D = shapeGo.GetComponent<Collider>();
                if (shape2D == null && shape3D == null)
                    return new { error = $"'{shapeGo.name}' has no Collider or Collider2D to confine to.", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "boundingShapeName" };
            }

            WorkflowManager.SnapshotObject(ext);
            Undo.RecordObject(ext, "Configure Extension");
            var typeName = ext.GetType().Name;
            var changes = new List<string>();
            var warnings = new List<string>();
            var attempted = new List<string>();
            var applied = new HashSet<string>();

            // Several branches try two candidate names for one setting (CM3 "Damping" vs CM2 "m_Damping"), and one of the
            // pair always misses, so a setting is only reported as failed when none of its candidates took.
            void TrySet(string prop, object val, string label)
            {
                if (val == null) return;
                if (!attempted.Contains(label)) attempted.Add(label);
                if (SetFieldOrProperty(ext, prop, val) && applied.Add(label)) changes.Add($"{label}={val}");
            }

            // Confiner (CM2: CinemachineConfiner, CM3: CinemachineConfiner2D/3D)
            if (typeName.Contains("Confiner"))
            {
                if (!string.IsNullOrEmpty(boundingShapeName))
                {
                    // Try Collider2D first, then fall back to Collider.
                    if (shape2D != null && SetFieldOrProperty(ext, "BoundingShape2D", shape2D))
                        changes.Add($"boundingShape={boundingShapeName}(2D)");
                    else if (shape2D != null && SetFieldOrProperty(ext, "m_BoundingShape2D", shape2D))
                        changes.Add($"boundingShape={boundingShapeName}(2D)");
                    else if (shape3D != null && SetFieldOrProperty(ext, "BoundingVolume", shape3D))
                        changes.Add($"boundingVolume={boundingShapeName}(3D)");
                    else if (shape3D != null && SetFieldOrProperty(ext, "m_BoundingVolume", shape3D))
                        changes.Add($"boundingVolume={boundingShapeName}(3D)");
                    else
                        warnings.Add($"Failed to set boundingShape on {typeName} (it takes a {(typeName.Contains("2D") ? "Collider2D" : "Collider")})");
                }
                TrySet("Damping", damping, "damping");
                TrySet("m_Damping", damping, "damping");
                TrySet("SlowingDistance", slowingDistance, "slowingDist");
                TrySet("m_SlowingDistance", slowingDistance, "slowingDist");
            }
            // Deoccluder / Collider
            else if (typeName.Contains("Deoccluder") || typeName.Contains("Collider"))
            {
                TrySet("AvoidObstacles.CameraRadius", cameraRadius, "camRadius");
                TrySet("m_AvoidOcclusionRadius", cameraRadius, "camRadius");
                TrySet("AvoidObstacles.Strategy", strategy, "strategy");
                TrySet("m_Strategy", strategy, "strategy");
                TrySet("AvoidObstacles.MaximumEffort", maximumEffort, "maxEffort");
                TrySet("m_MaximumEffort", maximumEffort, "maxEffort");
                TrySet("AvoidObstacles.SmoothingTime", smoothingTime, "smoothTime");
                TrySet("m_SmoothingTime", smoothingTime, "smoothTime");
                TrySet("AvoidObstacles.Damping", damping, "damping");
                TrySet("m_Damping", damping, "damping");
            }
            // FollowZoom
            else if (typeName.Contains("FollowZoom"))
            {
                TrySet("Width", width, "width");
                TrySet("m_Width", width, "width");
                TrySet("Damping", damping, "damping");
                TrySet("m_Damping", damping, "damping");
                if (fovMin.HasValue && fovMax.HasValue)
                {
                    var range = new Vector2(fovMin.Value, fovMax.Value);
                    if (SetFieldOrProperty(ext, "FovRange", range) || SetFieldOrProperty(ext, "m_MinFOV", fovMin))
                    {
                        SetFieldOrProperty(ext, "m_MaxFOV", fovMax);
                        changes.Add($"fovRange=({fovMin},{fovMax})");
                    }
                    else
                        warnings.Add($"Failed to set fovRange on {typeName}");
                }
                else if (fovMin.HasValue || fovMax.HasValue)
                    warnings.Add("fovMin and fovMax are applied together; pass both");
            }
            // GroupFraming
            else if (typeName.Contains("GroupFraming"))
            {
                TrySet("FramingMode", framingMode, "framingMode");
                TrySet("FramingSize", framingSize, "framingSize");
                TrySet("SizeAdjustment", sizeAdjustment, "sizeAdjust");
                TrySet("Damping", damping, "damping");
            }
            else
            {
                // Generic fallback: try each parameter.
                TrySet("Damping", damping, "damping");
                TrySet("CameraRadius", cameraRadius, "camRadius");
            }

            warnings.AddRange(attempted.Where(label => !applied.Contains(label)).Select(label => $"Failed to set {label} on {typeName}"));
            if (changes.Count == 0)
                return new { error = $"No compatible properties were changed on {typeName}. Check the extension type and supplied parameters.", warnings };
            EditorUtility.SetDirty(ext);
            return new { success = true, extensionType = typeName, changes = string.Join(", ", changes), warnings };
#endif
        }

        public static object CinemachineConfigureImpulseSource(
            string sourceName = null, int sourceInstanceId = 0, string sourcePath = null,
            float? amplitudeGain = null,
            float? frequencyGain = null,
            float? impactRadius = null,
            float? duration = null,
            float? dissipationRate = null, string sourceEntityId = null)
        {
#if !CINEMACHINE_2 && !CINEMACHINE_3
            return NoCinemachine();
#else
            MonoBehaviour source = null;
            if (!string.IsNullOrEmpty(sourceName) || sourceInstanceId != 0 || !string.IsNullOrEmpty(sourcePath) || UnityObjectIdUtility.IsGivenEntityId(sourceEntityId))
            {
                var (go, err) = GameObjectFinder.FindOrError(sourceName, sourceInstanceId, sourcePath, entityId: sourceEntityId);
                if (err != null) return err;
                source = go.GetComponent<CinemachineImpulseSource>();
            }
            else
            {
                var sources = FindAllObjects<CinemachineImpulseSource>();
                source = sources.Length > 0 ? sources[0] : null;
            }
            if (source == null) return new { error = "No CinemachineImpulseSource found." };

            WorkflowManager.SnapshotObject(source);
            Undo.RecordObject(source, "Configure Impulse Source");
            var changes = new List<string>();
            var warnings = new List<string>();

            void TrySet(string prop, object val, string label)
            {
                if (val == null) return;
                if (SetFieldOrProperty(source, prop, val)) changes.Add($"{label}={val}");
                else warnings.Add($"Failed to set {label} ({prop})");
            }

            // Field name differs by version: CM3 uses ImpulseDefinition, CM2 uses m_ImpulseDefinition.
#if CINEMACHINE_3
            TrySet("ImpulseDefinition.ImpactRadius", impactRadius, "impactRadius");
            TrySet("ImpulseDefinition.DissipationRate", dissipationRate, "dissipationRate");
            TrySet("ImpulseDefinition.AmplitudeGain", amplitudeGain, "amplitudeGain");
            TrySet("ImpulseDefinition.FrequencyGain", frequencyGain, "frequencyGain");
            TrySet("ImpulseDefinition.ImpulseDuration", duration, "duration");
            TrySet("ImpulseDefinition.TimeEnvelope.SustainTime", duration, "legacyDuration");
#else
            TrySet("m_ImpulseDefinition.m_ImpactRadius", impactRadius, "impactRadius");
            TrySet("m_ImpulseDefinition.m_DissipationRate", dissipationRate, "dissipationRate");
            TrySet("m_ImpulseDefinition.m_AmplitudeGain", amplitudeGain, "amplitudeGain");
            TrySet("m_ImpulseDefinition.m_FrequencyGain", frequencyGain, "frequencyGain");
            TrySet("m_ImpulseDefinition.m_ImpulseDuration", duration, "duration");
            TrySet("m_ImpulseDefinition.m_TimeEnvelope.m_SustainTime", duration, "legacyDuration");
#endif

            if (changes.Count == 0)
                return new { error = "No compatible impulse properties were changed. Check the installed Cinemachine version and supplied parameters.", warnings };
            EditorUtility.SetDirty(source);
            return new { success = true, source = source.gameObject.name, changes = string.Join(", ", changes), warnings };
#endif
        }
    }
}

// Producer:Betsy
