using UnityEngine;
using UnityEditor;
using UnityEngine.Rendering;
using System;
using System.Collections.Generic;
using System.Linq;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Consolidated Light and Lighting skills (<c>light</c>, <c>lighting</c>): create, inspect, find,
    /// configure, toggle, and delete lights (with atomic <c>items</c> batching), plus light probe groups,
    /// reflection probes, lightmap baking/settings, and ambient lighting.
    /// </summary>
    public static class LightSkills
    {
        private const string ShadowsNote = "None, Hard or Soft (case-insensitive).";
        private static readonly string[] ValidLightActions = { "create", "get_info", "find", "configure", "toggle", "delete" };
        private static readonly string[] ValidLightingActions = { "probe_group", "reflection_probe", "lightmap_bake", "clear_lightmaps", "lightmap_settings", "ambient" };
        private static readonly string[] ValidBakeOps = { "status", "bake", "bake_async", "cancel" };
        private static readonly string[] ValidAmbientOps = { "get", "set" };

        [UnitySkill("light",
            "Manage scene Light components via action (create, get_info, find, configure, toggle, delete). Locates targets by entityId > instanceId > path > name. Write actions (create, configure, toggle, delete) accept an atomic items JSON array for batching.",
            Category = SkillCategory.Light,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "light", "illumination", "color", "intensity", "shadow", "batch" },
            Outputs = new[] { "name", "lightType", "intensity", "shadows" },
            SharedParams = new[] { "name", "entityId", "instanceId", "path" },
            TracksWorkflow = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create one or more Light GameObjects (Directional, Point, Spot, Area/Rectangle, Disc; supports atomic items batch).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "lightType", "x", "y", "z", "r", "g", "b", "intensity", "range", "spotAngle", "shadows", "items" },
            Outputs = new[] { "name", "entityId", "instanceId", "lightType", "position", "color", "intensity", "range", "spotAngle", "shadows" })]
        [SkillAction("get_info",
            "Get full properties of a Light component (type, color, intensity, range, spotAngle, shadows, enabled, cullingMask, bounceIntensity).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "lightType", "color", "intensity", "range", "spotAngle", "shadows", "enabled", "cullingMask", "bounceIntensity" })]
        [SkillAction("find",
            "Find all Light components in the scene, optionally filtered by lightType.",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new[] { "lightType", "limit" },
            Outputs = new[] { "count", "lights" })]
        [SkillAction("configure",
            "Set light properties (r/g/b/a, intensity, range, spotAngle, shadows; supports atomic items batch). Validates shadows before writing and reports applied/skipped parameters.",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "r", "g", "b", "a", "intensity", "range", "spotAngle", "shadows", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "lightType", "color", "intensity", "range", "spotAngle", "shadows", "applied", "skipped" })]
        [SkillAction("toggle",
            "Enable or disable Light component(s) (supports atomic items batch where each item requires explicit enabled true/false).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            Params = new[] { "enabled", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "name", "enabled" })]
        [SkillAction("delete",
            "Delete Light GameObject(s) from the scene (NeverInSemi; supports atomic items batch).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "medium",
            Params = new[] { "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "deleted" })]
        public static object ManageLight(
            [SkillParam("Action: create, get_info, find, configure, toggle, or delete.")]
            string action,
            string name = null,
            int instanceId = 0,
            string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known; the only id on Unity 6000.4+).")]
            string entityId = null,
            [SkillParam("Directional, Point, Spot, Area (= Rectangle) or Disc, case-insensitive.")]
            string lightType = null,
            [SkillParam("x/y/z: world position on create (default 0, 3, 0).")]
            float x = 0, float y = 3, float z = 0,
            [SkillParam("r/g/b/a: 0-1 floats. On create omitted r/g/b default to 1; on configure omitted channels keep current values.")]
            float? r = null, float? g = null, float? b = null, float? a = null,
            [SkillParam("Light.intensity as-is (default 1 on create; omitted keeps current on configure).")]
            float? intensity = null,
            [SkillParam("Distance in world units; Point and Spot only (default 10 on create; reported in skipped for other types on configure).")]
            float? range = null,
            [SkillParam("Cone angle in degrees; Spot only (default 30 on create; reported in skipped for other types on configure).")]
            float? spotAngle = null,
            [SkillParam(ShadowsNote)]
            string shadows = null,
            [SkillParam("Target enabled state for toggle (single call defaults to true; batch items require explicit enabled).")]
            bool enabled = true,
            [SkillParam("Max lights returned by find (default 50).")]
            int limit = 50,
            [SkillParam("JSON array of per-action item objects (atomic batch on create, configure, toggle, delete).")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            bool hasItems = !string.IsNullOrEmpty(items);
            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return hasItems
                        ? LightCreateBatch(items)
                        : LightCreate(
                            string.IsNullOrWhiteSpace(name) ? "New Light" : name,
                            string.IsNullOrWhiteSpace(lightType) ? "Point" : lightType,
                            x, y, z,
                            r ?? 1f, g ?? 1f, b ?? 1f,
                            intensity ?? 1f,
                            range ?? 10f,
                            spotAngle ?? 30f,
                            string.IsNullOrWhiteSpace(shadows) ? "Soft" : shadows);

                case "get_info":
                    return ReadLight(name, instanceId, path, entityId);

                case "find":
                    return LightFindAll(lightType, limit);

                case "configure":
                    return hasItems
                        ? LightSetPropertiesBatch(items)
                        : LightSetProperties(name, instanceId, path, r, g, b, a, intensity, range, spotAngle, shadows, entityId);

                case "toggle":
                    return hasItems
                        ? LightSetEnabledBatch(items)
                        : LightSetEnabled(name, instanceId, path, enabled, entityId);

                case "delete":
                    return hasItems
                        ? LightDeleteBatch(items)
                        : LightDelete(name, instanceId, path, entityId);

                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidLightActions);
            }
        }

        [UnitySkill("lighting",
            "Manage scene GI and environment lighting via action (probe_group, reflection_probe, lightmap_bake, lightmap_settings, ambient).",
            Category = SkillCategory.Light,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Execute,
            Tags = new[] { "lighting", "gi", "lightmap", "lightProbe", "reflectionProbe", "ambient", "bake" },
            Outputs = new[] { "isRunning" },
            TracksWorkflow = true,
            MutatesScene = true,
            RiskLevel = "medium")]
        [SkillAction("probe_group",
            "Add a LightProbeGroup to a GameObject, optionally generating a centered 3D probe grid (gridX/Y/Z all > 0).",
            Operation = SkillOperation.Create | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "name", "entityId", "instanceId", "path", "gridX", "gridY", "gridZ", "spacingX", "spacingY", "spacingZ" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "probeCount", "existed", "hasGrid" })]
        [SkillAction("reflection_probe",
            "Create a ReflectionProbe GameObject at the given world position with box size and cubemap resolution.",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "probeName", "x", "y", "z", "sizeX", "sizeY", "sizeZ", "resolution" },
            Outputs = new[] { "name", "entityId", "instanceId", "resolution", "size", "position" })]
        [SkillAction("lightmap_bake",
            "Control lightmap baking (operation: status, bake_async [default], bake [synchronous, blocks main thread], cancel).",
            Operation = SkillOperation.Execute, Mode = SkillMode.FullAuto,
            MutatesScene = true, MutatesAssets = true, LongRunning = true, RiskLevel = "medium",
            Params = new[] { "operation" },
            Outputs = new[] { "operation", "isRunning", "lightmapCount" })]
        [SkillAction("clear_lightmaps",
            "Clear baked lightmap data (NeverInSemi).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            MutatesScene = true, MutatesAssets = true, RiskLevel = "medium",
            Params = new string[0],
            Outputs = new[] { "operation", "isRunning", "lightmapCount" })]
        [SkillAction("lightmap_settings",
            "Get current Lightmap baking settings (reports Unity built-in defaults cleanly when no LightingSettings asset is assigned).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            Params = new string[0],
            Outputs = new[] { "bakedGI", "realtimeGI", "lightmapSize", "lightmapPadding", "isRunning", "lightmapCount", "hasLightingSettings" })]
        [SkillAction("ambient",
            "Get or set RenderSettings ambient lighting (mode: get [default] or set; ambientMode: Skybox/Trilight/Flat, ambientIntensity, r/g/b, sky/equator/ground colors).",
            Operation = SkillOperation.Query | SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, RiskLevel = "low",
            Params = new[] { "mode", "ambientMode", "ambientIntensity", "r", "g", "b", "equatorR", "equatorG", "equatorB", "groundR", "groundG", "groundB" },
            Outputs = new[] { "ambientMode", "ambientIntensity", "ambientLight", "ambientSkyColor", "ambientEquatorColor", "ambientGroundColor" })]
        public static object ManageLighting(
            [SkillParam("Action: probe_group, reflection_probe, lightmap_bake, lightmap_settings, or ambient.")]
            string action,
            // probe_group target locators
            string name = null, int instanceId = 0, string path = null,
            [SkillParam("Exact Unity entityId string (preferred when known).")]
            string entityId = null,
            [SkillParam("Probes per axis; a grid is built only when gridX, gridY and gridZ are all > 0, replacing existing probes.")]
            int gridX = 0, int gridY = 0, int gridZ = 0,
            float spacingX = 2f, float spacingY = 1.5f, float spacingZ = 2f,
            // reflection_probe params
            string probeName = "ReflectionProbe",
            float x = 0, float y = 1, float z = 0,
            float sizeX = 10, float sizeY = 10, float sizeZ = 10,
            int resolution = 256,
            // lightmap_bake param
            [SkillParam("Bake operation: bake_async (default), bake (synchronous), status, or cancel. Use clear_lightmaps to clear baked data.")]
            string operation = "bake_async",
            // ambient params
            [SkillParam("Ambient action mode: get (default) or set.")]
            string mode = "get",
            [SkillParam("Unity AmbientMode: Skybox, Trilight, or Flat (case-insensitive).")]
            string ambientMode = null,
            float? ambientIntensity = null,
            [SkillParam("r/g/b: 0-1 floats for ambientLight (Flat) or ambientSkyColor (Trilight).")]
            float? r = null, float? g = null, float? b = null,
            float? equatorR = null, float? equatorG = null, float? equatorB = null,
            float? groundR = null, float? groundG = null, float? groundB = null)
        {
            if (Validate.Required(action, "action") is object actionErr)
                return actionErr;

            switch (action.Trim().ToLowerInvariant())
            {
                case "probe_group":
                    return LightAddProbeGroup(name, instanceId, path, gridX, gridY, gridZ, spacingX, spacingY, spacingZ, entityId);
                case "reflection_probe":
                    return LightAddReflectionProbe(probeName, x, y, z, sizeX, sizeY, sizeZ, resolution);
                case "lightmap_bake":
                    if (string.Equals(operation?.Trim(), "clear", StringComparison.OrdinalIgnoreCase))
                        return Newtonsoft.Json.Linq.JObject.Parse(SkillErrorResponse.Build(
                            SkillErrorCode.SemanticInvalid, "Use lighting action 'clear_lightmaps' to clear baked lightmaps.",
                            skill: "lighting", suggestedFixes: new[]
                            {
                                new SuggestedFix { action = "retry", skill = "lighting", args = new { action = "clear_lightmaps" }, reason = "Clearing lightmaps requires the delete action's permission gate." }
                            }, retryStrategy: SkillErrorResponse.RetryFixAndRetry));
                    return LightmapBake(operation);
                case "clear_lightmaps":
                    return LightmapBake("clear");
                case "lightmap_settings":
                    return LightGetLightmapSettings();
                case "ambient":
                    return ManageAmbient(mode, ambientMode, ambientIntensity, r, g, b, equatorR, equatorG, equatorB, groundR, groundG, groundB);
                default:
                    return SkillParamUtil.InvalidValueError(action, "action", ValidLightingActions);
            }
        }

        /// <summary>
        /// Applies the optional light properties shared by light_set_properties and its batch sibling
        /// (bugs.md B5, H9), so both use the same "parse first, then write" order and the same
        /// applied/skipped bookkeeping. Colour channels are one unit: if any of r/g/b/a is given, the
        /// others default to the light's current value, and each supplied channel is added to
        /// <paramref name="applied"/> by its own name (r/g/b/a), never the aggregate "color".
        /// </summary>
        private static void ApplyLightProperties(Light light, float? r, float? g, float? b, float? a,
            float? intensity, float? range, float? spotAngle, LightShadows? shadows,
            List<string> applied, List<string> skipped)
        {
            if (r.HasValue || g.HasValue || b.HasValue || a.HasValue)
            {
                var currentColor = light.color;
                light.color = new Color(
                    r ?? currentColor.r,
                    g ?? currentColor.g,
                    b ?? currentColor.b,
                    a ?? currentColor.a
                );
                if (r.HasValue) applied.Add("r");
                if (g.HasValue) applied.Add("g");
                if (b.HasValue) applied.Add("b");
                if (a.HasValue) applied.Add("a");
            }

            if (intensity.HasValue)
            {
                light.intensity = intensity.Value;
                applied.Add("intensity");
            }

            if (range.HasValue)
            {
                if (light.type == LightType.Point || light.type == LightType.Spot)
                {
                    light.range = range.Value;
                    applied.Add("range");
                }
                else
                {
                    skipped.Add($"range (ignored: {light.type} lights have no range)");
                }
            }

            if (spotAngle.HasValue)
            {
                if (light.type == LightType.Spot)
                {
                    light.spotAngle = spotAngle.Value;
                    applied.Add("spotAngle");
                }
                else
                {
                    skipped.Add($"spotAngle (ignored: only Spot lights have a cone angle, this is {light.type})");
                }
            }

            if (shadows.HasValue)
            {
                light.shadows = shadows.Value;
                applied.Add("shadows");
            }
        }

        public static object LightCreate(
            string name = "New Light",
            string lightType = "Point",
            float x = 0, float y = 3, float z = 0,
            float r = 1, float g = 1, float b = 1,
            float intensity = 1,
            float range = 10,
            float spotAngle = 30,
            string shadows = "Soft")
        {
            // Both enums are validated before the GameObject is created, so an invalid value never
            // leaves behind a half-configured light (a switch fallback would let an invalid shadows
            // value silently fall through to None).
            if (!SkillParamUtil.TryParseRequiredEnum<LightType>(lightType, "lightType", out var lt, out var typeError))
                return typeError;
            if (!SkillParamUtil.TryParseRequiredEnum<LightShadows>(shadows, "shadows", out var shadowMode, out var shadowsError))
                return shadowsError;

            var go = new GameObject(name);
            var light = go.AddComponent<Light>();
            light.type = lt;

            go.transform.position = new Vector3(x, y, z);

            light.color = new Color(r, g, b);
            light.intensity = intensity;

            if (lt == LightType.Point || lt == LightType.Spot)
                light.range = range;

            if (lt == LightType.Spot)
                light.spotAngle = spotAngle;

            light.shadows = shadowMode;

            Undo.RegisterCreatedObjectUndo(go, "Create Light");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            // Read back from the created light, so the response shows what Unity stored rather than the request.
            var position = go.transform.position;
            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                lightType = light.type.ToString(),
                position = new { x = position.x, y = position.y, z = position.z },
                color = new { r = light.color.r, g = light.color.g, b = light.color.b },
                intensity = light.intensity,
                range = light.range,
                spotAngle = light.spotAngle,
                shadows = light.shadows.ToString()
            };
        }

        public static object LightCreateBatch(string items)
        {
            return BatchExecutor.Execute<BatchLightCreateItem>(items, item =>
            {
                var targetName = string.IsNullOrWhiteSpace(item.name) ? "New Light" : item.name;
                var ltStr = string.IsNullOrWhiteSpace(item.lightType) ? "Point" : item.lightType;
                var shadowsStr = string.IsNullOrWhiteSpace(item.shadows) ? "Soft" : item.shadows;
                if (!SkillParamUtil.TryParseRequiredEnum<LightType>(ltStr, "lightType", out var lt, out _))
                    return SkillParamUtil.InvalidEnumError<LightType>(ltStr, "lightType", targetName);
                if (!SkillParamUtil.TryParseRequiredEnum<LightShadows>(shadowsStr, "shadows", out var shadowMode, out _))
                    return SkillParamUtil.InvalidEnumError<LightShadows>(shadowsStr, "shadows", targetName);

                var go = new GameObject(targetName);
                var light = go.AddComponent<Light>();
                light.type = lt;
                go.transform.position = new Vector3(item.x, item.y, item.z);
                light.color = new Color(item.r ?? 1f, item.g ?? 1f, item.b ?? 1f);
                light.intensity = item.intensity ?? 1f;
                if (lt == LightType.Point || lt == LightType.Spot)
                    light.range = item.range ?? 10f;
                if (lt == LightType.Spot)
                    light.spotAngle = item.spotAngle ?? 30f;
                light.shadows = shadowMode;

                Undo.RegisterCreatedObjectUndo(go, "Batch Create Light");
                WorkflowManager.SnapshotObject(go, SnapshotType.Created);

                var position = go.transform.position;
                return new
                {
                    success = true,
                    name = go.name,
                    entityId = UnityObjectIdUtility.GetEntityId(go),
                    instanceId = UnityObjectIdUtility.GetObjectId(go),
                    lightType = light.type.ToString(),
                    position = new { x = position.x, y = position.y, z = position.z },
                    color = new { r = light.color.r, g = light.color.g, b = light.color.b },
                    intensity = light.intensity,
                    range = light.range,
                    spotAngle = light.spotAngle,
                    shadows = light.shadows.ToString()
                };
            }, item => item.name ?? "New Light", atomic: true);
        }

        private class BatchLightCreateItem
        {
            public string name { get; set; }
            public string lightType { get; set; }
            public float x { get; set; }
            public float y { get; set; } = 3f;
            public float z { get; set; }
            public float? r { get; set; }
            public float? g { get; set; }
            public float? b { get; set; }
            public float? intensity { get; set; }
            public float? range { get; set; }
            public float? spotAngle { get; set; }
            public string shadows { get; set; }
        }

        public static object LightSetProperties(
            string name = null, int instanceId = 0, string path = null,
            float? r = null, float? g = null, float? b = null, float? a = null,
            float? intensity = null,
            float? range = null,
            float? spotAngle = null,
            string shadows = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var light = go.GetComponent<Light>();
            if (light == null)
                return new { error = $"No Light component on {go.name}" };

            // All validation must complete before the first write. Writing color/intensity/range
            // and then checking shadows would mean an invalid value returns a { warning } object —
            // the router treats that as neither success nor failure, so the caller gets no payload
            // at all even though those earlier fields have already been written.
            if (!SkillParamUtil.TryParseOptionalEnum<LightShadows>(shadows, "shadows", out var shadowMode, out var shadowsError))
                return shadowsError;

            WorkflowManager.SnapshotObject(light);
            Undo.RecordObject(light, "Set Light Properties");

            var applied = new List<string>();
            var skipped = new List<string>();
            ApplyLightProperties(light, r, g, b, a, intensity, range, spotAngle, shadowMode, applied, skipped);

            return new
            {
                success = true,
                name = go.name,
                applied = applied.ToArray(),
                skipped = skipped.ToArray(),
                lightType = light.type.ToString(),
                color = new { r = light.color.r, g = light.color.g, b = light.color.b, a = light.color.a },
                intensity = light.intensity,
                range = light.range,
                spotAngle = light.spotAngle,
                shadows = light.shadows.ToString()
            };
        }

        public static object LightGetInfo(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            return ReadLight(name, instanceId, path, entityId);
        }

        public static object LightGetProperties(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            return ReadLight(name, instanceId, path, entityId);
        }

        private static object ReadLight(string name, int instanceId, string path, string entityId)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var light = go.GetComponent<Light>();
            if (light == null)
                return new { error = $"No Light component on {go.name}" };

            return new
            {
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                path = GameObjectFinder.GetPath(go),
                lightType = light.type.ToString(),
                color = new { r = light.color.r, g = light.color.g, b = light.color.b, a = light.color.a },
                intensity = light.intensity,
                range = light.range,
                spotAngle = light.spotAngle,
                shadows = light.shadows.ToString(),
                enabled = light.enabled,
                cullingMask = light.cullingMask,
                bounceIntensity = light.bounceIntensity
            };
        }

        public static object LightFindAll(string lightType = null, int limit = 50)
        {
            // A misspelled filter value must be an error: letting it through would return every
            // light in the scene, and the caller would interpret that as "they're all Directional."
            if (!SkillParamUtil.TryParseOptionalEnum<LightType>(lightType, "lightType", out var lt, out var typeError))
                return typeError;

            var lights = FindHelper.FindAll<Light>();

            if (lt.HasValue)
                lights = lights.Where(l => l.type == lt.Value).ToArray();

            var results = lights.Take(limit).Select(l => new
            {
                name = l.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(l.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(l.gameObject),
                path = GameObjectFinder.GetPath(l.gameObject),
                lightType = l.type.ToString(),
                intensity = l.intensity,
                enabled = l.enabled
            }).ToArray();

            return new { count = results.Length, lights = results };
        }

        public static object LightSetEnabled(string name = null, int instanceId = 0, string path = null, bool enabled = true, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var light = go.GetComponent<Light>();
            if (light == null)
                return new { error = $"No Light component on {go.name}" };

            WorkflowManager.SnapshotObject(light);
            Undo.RecordObject(light, "Set Light Enabled");
            light.enabled = enabled;

            return new { success = true, name = go.name, enabled = light.enabled };
        }

        public static object LightSetEnabledBatch(string items)
        {
            return BatchExecutor.Execute<BatchLightEnabledItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var light = go.GetComponent<Light>();
                if (light == null) return new { error = "No Light component", target = go.name };

                if (!item.enabled.HasValue)
                {
                    return new
                    {
                        error = "enabled is required for each item (true or false); an omitted value is not guessed, because light_set_enabled defaults to true while this batch used to default to false.",
                        errorCode = "MISSING_PARAM",
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "enabled",
                        target = go.name,
                        suggestedFixes = new object[] {
                            new { action = "fix_param", args = new { enabled = false }, reason = "Pass enabled:false to switch the light off, enabled:true to switch it on." }
                        },
                    };
                }

                WorkflowManager.SnapshotObject(light);
                Undo.RecordObject(light, "Batch Set Light Enabled");
                light.enabled = item.enabled.Value;
                return new { target = go.name, success = true, enabled = light.enabled };
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchLightEnabledItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public bool? enabled { get; set; }
        }

        public static object LightSetPropertiesBatch(string items)
        {
            return BatchExecutor.Execute<BatchLightPropsItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var light = go.GetComponent<Light>();
                if (light == null) return new { error = "No Light component", target = go.name };

                // Same "parse first, then write" rule as the single-object setter, scoped to this item.
                if (!SkillParamUtil.TryParseOptionalEnum<LightShadows>(item.shadows, "shadows", out var shadowMode, out _))
                    return SkillParamUtil.InvalidEnumError<LightShadows>(item.shadows, "shadows", go.name);

                WorkflowManager.SnapshotObject(light);
                Undo.RecordObject(light, "Batch Set Light Properties");

                var applied = new List<string>();
                var skipped = new List<string>();
                ApplyLightProperties(light, item.r, item.g, item.b, item.a, item.intensity, item.range, item.spotAngle, shadowMode, applied, skipped);

                return new
                {
                    target = go.name,
                    success = true,
                    lightType = light.type.ToString(),
                    applied = applied.ToArray(),
                    skipped = skipped.ToArray(),
                    color = new { r = light.color.r, g = light.color.g, b = light.color.b, a = light.color.a },
                    intensity = light.intensity,
                    range = light.range,
                    spotAngle = light.spotAngle,
                    shadows = light.shadows.ToString()
                };
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchLightPropsItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public float? r { get; set; }
            public float? g { get; set; }
            public float? b { get; set; }
            public float? a { get; set; }
            public float? intensity { get; set; }
            public float? range { get; set; }
            public float? spotAngle { get; set; }
            public string shadows { get; set; }
        }

        public static object LightDelete(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var light = go.GetComponent<Light>();
            if (light == null)
                return new { error = $"No Light component on {go.name}" };

            var deletedName = go.name;
            WorkflowManager.SnapshotObject(go, SnapshotType.Deleted);
            Undo.DestroyObjectImmediate(go);
            GameObjectFinder.InvalidateCache();
            return new { success = true, deleted = deletedName };
        }

        public static object LightDeleteBatch(string items)
        {
            return BatchExecutor.Execute<BatchLightDeleteItem>(items, item =>
            {
                var (go, error) = GameObjectFinder.FindOrError(item.name, item.instanceId, item.path, entityId: item.entityId);
                if (error != null) return new { error = "Object not found", target = item.name ?? item.path ?? item.entityId };

                var light = go.GetComponent<Light>();
                if (light == null) return new { error = "No Light component", target = go.name };

                var deletedName = go.name;
                WorkflowManager.SnapshotObject(go, SnapshotType.Deleted);
                Undo.DestroyObjectImmediate(go);
                GameObjectFinder.InvalidateCache();
                return new { target = deletedName, success = true, deleted = deletedName };
            }, item => item.name ?? item.path ?? item.entityId ?? item.instanceId.ToString(), atomic: true);
        }

        private class BatchLightDeleteItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
        }

        public static object LightAddProbeGroup(string name = null, int instanceId = 0, string path = null,
            int gridX = 0, int gridY = 0, int gridZ = 0,
            float spacingX = 2f, float spacingY = 1.5f, float spacingZ = 2f, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var lpg = go.GetComponent<LightProbeGroup>();
            bool existed = lpg != null;
            if (!existed)
                lpg = Undo.AddComponent<LightProbeGroup>(go);

            if (gridX > 0 && gridY > 0 && gridZ > 0)
            {
                Undo.RecordObject(lpg, "Set Light Probe Positions");
                var probes = new Vector3[gridX * gridY * gridZ];
                int idx = 0;
                float offsetX = (gridX - 1) * spacingX * 0.5f;
                float offsetZ = (gridZ - 1) * spacingZ * 0.5f;
                for (int iy = 0; iy < gridY; iy++)
                    for (int ix = 0; ix < gridX; ix++)
                        for (int iz = 0; iz < gridZ; iz++)
                            probes[idx++] = new Vector3(ix * spacingX - offsetX, iy * spacingY, iz * spacingZ - offsetZ);
                lpg.probePositions = probes;
                EditorUtility.SetDirty(lpg);
            }

            return new { success = true, gameObject = go.name, probeCount = lpg.probePositions.Length,
                existed, hasGrid = gridX > 0 && gridY > 0 && gridZ > 0 };
        }

        public static object LightAddReflectionProbe(string probeName = "ReflectionProbe", float x = 0, float y = 1, float z = 0,
            float sizeX = 10, float sizeY = 10, float sizeZ = 10, int resolution = 256)
        {
            var go = new GameObject(probeName);
            go.transform.position = new Vector3(x, y, z);
            var probe = go.AddComponent<ReflectionProbe>();
            probe.size = new Vector3(sizeX, sizeY, sizeZ);
            probe.resolution = resolution;

            Undo.RegisterCreatedObjectUndo(go, "Create Reflection Probe");
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return new
            {
                success = true,
                name = go.name,
                entityId = UnityObjectIdUtility.GetEntityId(go),
                instanceId = UnityObjectIdUtility.GetObjectId(go),
                resolution = probe.resolution,
                size = new { x = probe.size.x, y = probe.size.y, z = probe.size.z },
                position = new { x = go.transform.position.x, y = go.transform.position.y, z = go.transform.position.z }
            };
        }

        public static object LightmapBake(string operation = "bake_async")
        {
            var op = string.IsNullOrWhiteSpace(operation) ? "bake_async" : operation.Trim().ToLowerInvariant();
            switch (op)
            {
                case "status":
                    return new
                    {
                        success = true,
                        operation = "status",
                        isRunning = Lightmapping.isRunning,
                        lightmapCount = LightmapSettings.lightmaps.Length
                    };
                case "bake_async":
                {
                    bool started = Lightmapping.BakeAsync();
                    return new
                    {
                        success = started,
                        operation = "bake_async",
                        started,
                        isRunning = Lightmapping.isRunning,
                        lightmapCount = LightmapSettings.lightmaps.Length
                    };
                }
                case "bake":
                {
                    bool baked = Lightmapping.Bake();
                    return new
                    {
                        success = baked,
                        operation = "bake",
                        baked,
                        isRunning = Lightmapping.isRunning,
                        lightmapCount = LightmapSettings.lightmaps.Length
                    };
                }
                case "cancel":
                    Lightmapping.Cancel();
                    return new
                    {
                        success = true,
                        operation = "cancel",
                        isRunning = Lightmapping.isRunning,
                        lightmapCount = LightmapSettings.lightmaps.Length
                    };
                case "clear":
                    Lightmapping.Clear();
                    return new
                    {
                        success = true,
                        operation = "clear",
                        isRunning = Lightmapping.isRunning,
                        lightmapCount = LightmapSettings.lightmaps.Length
                    };
                default:
                    return SkillParamUtil.InvalidValueError(operation, "operation", ValidBakeOps);
            }
        }

        public static object ManageAmbient(
            string mode = "get",
            string ambientMode = null,
            float? ambientIntensity = null,
            float? r = null, float? g = null, float? b = null,
            float? equatorR = null, float? equatorG = null, float? equatorB = null,
            float? groundR = null, float? groundG = null, float? groundB = null)
        {
            var normalized = string.IsNullOrWhiteSpace(mode) ? "get" : mode.Trim().ToLowerInvariant();
            if (normalized != "get" && normalized != "set")
                return SkillParamUtil.InvalidValueError(mode, "mode", ValidAmbientOps);

            if (normalized == "set")
            {
                AmbientMode? parsedMode = null;
                if (!string.IsNullOrWhiteSpace(ambientMode))
                {
                    if (!Enum.TryParse<AmbientMode>(ambientMode.Trim(), true, out var m) ||
                        (m != AmbientMode.Skybox && m != AmbientMode.Trilight && m != AmbientMode.Flat))
                    {
                        return SkillParamUtil.InvalidValueError(ambientMode, "ambientMode", new[] { "Skybox", "Trilight", "Flat" });
                    }
                    parsedMode = m;
                }

                if (parsedMode.HasValue) RenderSettings.ambientMode = parsedMode.Value;
                if (ambientIntensity.HasValue) RenderSettings.ambientIntensity = ambientIntensity.Value;
                if (r.HasValue || g.HasValue || b.HasValue)
                {
                    var cur = RenderSettings.ambientMode == AmbientMode.Trilight ? RenderSettings.ambientSkyColor : RenderSettings.ambientLight;
                    var col = new Color(r ?? cur.r, g ?? cur.g, b ?? cur.b, 1f);
                    if (RenderSettings.ambientMode == AmbientMode.Trilight)
                        RenderSettings.ambientSkyColor = col;
                    else
                        RenderSettings.ambientLight = col;
                }
                if (equatorR.HasValue || equatorG.HasValue || equatorB.HasValue)
                {
                    var cur = RenderSettings.ambientEquatorColor;
                    RenderSettings.ambientEquatorColor = new Color(equatorR ?? cur.r, equatorG ?? cur.g, equatorB ?? cur.b, 1f);
                }
                if (groundR.HasValue || groundG.HasValue || groundB.HasValue)
                {
                    var cur = RenderSettings.ambientGroundColor;
                    RenderSettings.ambientGroundColor = new Color(groundR ?? cur.r, groundG ?? cur.g, groundB ?? cur.b, 1f);
                }
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            }

            return new
            {
                success = true,
                ambientMode = RenderSettings.ambientMode.ToString(),
                ambientIntensity = RenderSettings.ambientIntensity,
                ambientLight = new { r = RenderSettings.ambientLight.r, g = RenderSettings.ambientLight.g, b = RenderSettings.ambientLight.b },
                ambientSkyColor = new { r = RenderSettings.ambientSkyColor.r, g = RenderSettings.ambientSkyColor.g, b = RenderSettings.ambientSkyColor.b },
                ambientEquatorColor = new { r = RenderSettings.ambientEquatorColor.r, g = RenderSettings.ambientEquatorColor.g, b = RenderSettings.ambientEquatorColor.b },
                ambientGroundColor = new { r = RenderSettings.ambientGroundColor.r, g = RenderSettings.ambientGroundColor.g, b = RenderSettings.ambientGroundColor.b }
            };
        }

        public static object LightGetLightmapSettings()
        {
            // A default project (or a scene that has never created/assigned a Lighting Settings asset)
            // has no active LightingSettings. bakedGI/realtimeGI are underneath just properties on that
            // asset, so accessing them when none is assigned throws
            // "Lightmapping.lightingSettings is null..." instead of returning a usable response.
            //
            // The key thing is that the getter itself throws, rather than returning null and letting
            // the caller check — so a plain settings == null check never gets a chance to run, and this
            // read-only query would count as a smoke-test failure on any project without a Lighting
            // Settings asset. Both outcomes (null or throw) are treated identically: both are handled
            // as "no asset assigned" and report Unity's built-in defaults.
            try
            {
                var settings = Lightmapping.lightingSettings;
                if (settings != null)
                {
                    return new
                    {
                        success = true,
                        hasLightingSettings = true,
                        bakedGI = Lightmapping.bakedGI,
                        realtimeGI = Lightmapping.realtimeGI,
                        lightmapSize = settings.lightmapMaxSize,
                        lightmapPadding = settings.lightmapPadding,
                        isRunning = Lightmapping.isRunning,
                        lightmapCount = LightmapSettings.lightmaps.Length
                    };
                }
            }
            catch (System.Exception)
            {
                // Falls through to the "no settings" branch below; deliberately not an error: "this
                // scene has no Lighting Settings asset" is a normal project state, and the defaults
                // reported below are exactly what Unity itself uses when baking.
            }

            return new
            {
                success = true,
                hasLightingSettings = false,
                note = "No Lighting Settings asset is assigned to this scene; reporting Unity's baked-in defaults.",
                bakedGI = false,
                realtimeGI = false,
                lightmapSize = 1024,
                lightmapPadding = 2,
                isRunning = Lightmapping.isRunning,
                lightmapCount = LightmapSettings.lightmaps.Length
            };
        }
    }
}

// Producer:Betsy
