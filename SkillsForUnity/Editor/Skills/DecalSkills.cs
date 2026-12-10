using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnitySkills.Internal;
#if URP
using UnityEngine.Rendering.Universal;
#endif

namespace UnitySkills
{
    /// <summary>
    /// Consolidated URP Decal Projector skill (<c>decal</c>, v3.5.0): create, get_info, configure
    /// (properties, batch items, or ensure DecalRendererFeature), and delete (with <c>items</c> batch).
    /// Compiles cleanly with <see cref="RenderPipelineSkillsCommon.NoURP"/> stubs when URP is absent.
    /// </summary>
    public static class DecalSkills
    {
        private static readonly string[] ValidActions =
        {
            "create", "get_info", "configure", "delete"
        };

        #region Consolidated Skill Entry Point

        [UnitySkill("decal",
            "Manage URP Decal Projectors via action (create, get_info, configure, delete). Locates scene DecalProjectors by name/entityId/instanceId/path and supports items batching on create, configure, and delete.",
            Category = SkillCategory.Decal,
            Operation = SkillOperation.Query | SkillOperation.Create | SkillOperation.Modify | SkillOperation.Delete,
            Tags = new[] { "decal", "projector", "urp", "renderer feature" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "material", "size", "count", "decals", "deleted", "renderer", "feature" },
            TracksWorkflow = true,
            MutatesScene = true,
            MutatesAssets = true,
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            RiskLevel = "medium")]
        [SkillAction("create",
            "Create one or more URP Decal Projector GameObjects (supports items batch).",
            Operation = SkillOperation.Create, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "name", "materialPath", "x", "y", "z", "items" },
            Outputs = new[] { "name", "entityId", "instanceId", "material", "size" })]
        [SkillAction("get_info",
            "Inspect one Decal Projector (name/entityId/instanceId/path) or find all Decal Projectors in the scene (omit locator or set findAll=true).",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "name", "entityId", "instanceId", "path", "findAll", "limit" },
            Outputs = new[] { "name", "entityId", "instanceId", "path", "material", "size", "count", "decals" })]
        [SkillAction("configure",
            "Modify Decal Projector properties (single or items batch) and/or ensure the active URP renderer has a DecalRendererFeature (ensureRendererFeature=true).",
            Operation = SkillOperation.Modify, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true, MutatesAssets = true, SupportsBatchItems = true, RiskLevel = "low",
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[]
            {
                "name", "entityId", "instanceId", "path",
                "materialPath", "drawDistance", "fadeScale", "fadeFactor",
                "startAngleFade", "endAngleFade", "uvScale", "uvBias", "size", "pivot",
                "renderingLayerMask", "scaleMode",
                "ensureRendererFeature", "assetPath", "rendererIndex", "rendererDataPath",
                "items"
            },
            Outputs = new[] { "success" })]
        [SkillAction("delete",
            "Delete one or more Decal Projector GameObjects (NeverInSemi; supports items batch).",
            Operation = SkillOperation.Delete, Mode = SkillMode.FullAuto,
            TracksWorkflow = true, SkipAutoPresnapshot = true, MutatesScene = true, SupportsBatchItems = true, RiskLevel = "high",
            RequiresPackages = new[] { "com.unity.render-pipelines.universal" },
            Params = new[] { "name", "entityId", "instanceId", "path", "items" },
            RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "deleted" })]
        public static object ManageDecal(
            [SkillParam("Action to perform: create, get_info, configure, or delete.")]
            string action,
            [SkillParam("Target Decal Projector GameObject name (defaults to 'Decal Projector' on create).")]
            string name = null,
            [SkillParam("Exact entityId of target Decal Projector GameObject (preferred when known).")]
            string entityId = null,
            int instanceId = 0,
            [SkillParam("Scene hierarchy path of target Decal Projector GameObject.")]
            string path = null,
            [SkillParam("Decal material asset path under Assets/.")]
            string materialPath = null,
            float x = 0f, float y = 0f, float z = 0f,
            float? drawDistance = null,
            float? fadeScale = null,
            float? fadeFactor = null,
            float? startAngleFade = null,
            float? endAngleFade = null,
            [SkillParam("UV scale as 'x,y'.")]
            string uvScale = null,
            [SkillParam("UV bias as 'x,y'.")]
            string uvBias = null,
            [SkillParam("Projector volume size as 'x,y,z'.")]
            string size = null,
            [SkillParam("Projector pivot offset as 'x,y,z'.")]
            string pivot = null,
            uint? renderingLayerMask = null,
            [SkillParam("DecalScaleMode enum name (ScaleInvariant, InheritFromHierarchy).")]
            string scaleMode = null,
            [SkillParam("Set true on action='get_info' (or omit target locator) to list all DecalProjectors in the scene.")]
            bool findAll = false,
            [SkillParam("Max DecalProjectors returned by get_info when listing all (default 50).")]
            int limit = 50,
            [SkillParam("Set true on action='configure' to ensure the URP renderer has a DecalRendererFeature.")]
            bool ensureRendererFeature = false,
            [SkillParam("Optional URP asset path for ensureRendererFeature.")]
            string assetPath = null,
            [SkillParam("URP renderer index (-1 = default renderer) for ensureRendererFeature.")]
            int rendererIndex = -1,
            [SkillParam("Takes precedence over rendererIndex; must be a UniversalRendererData asset that belongs to the resolved URP asset.")]
            string rendererDataPath = null,
            [SkillParam("JSON array of per-item objects for batch execution on create, configure, or delete.")]
            string items = null)
        {
            if (Validate.Required(action, "action") is object actionErr) return actionErr;

#if !URP
            return RenderPipelineSkillsCommon.NoURP();
#else
            switch (action.Trim().ToLowerInvariant())
            {
                case "create":
                    return !string.IsNullOrEmpty(items)
                        ? CreateBatch(items)
                        : CreateSingle(string.IsNullOrWhiteSpace(name) ? "Decal Projector" : name, materialPath, x, y, z);
                case "get_info":
                {
                    bool hasTarget = !string.IsNullOrWhiteSpace(name) || instanceId != 0 ||
                                     !string.IsNullOrWhiteSpace(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);
                    if (findAll || !hasTarget)
                        return FindAllDecals(limit);
                    return GetInfoSingle(name, instanceId, path, entityId);
                }
                case "configure":
                    return ConfigureDecals(name, instanceId, path, entityId, materialPath, drawDistance, fadeScale, fadeFactor,
                        startAngleFade, endAngleFade, uvScale, uvBias, size, pivot, renderingLayerMask, scaleMode,
                        ensureRendererFeature, assetPath, rendererIndex, rendererDataPath, items);
                case "delete":
                    return !string.IsNullOrEmpty(items)
                        ? DeleteBatch(items)
                        : DeleteSingle(name, instanceId, path, entityId);
                default:
                    return new
                    {
                        error = $"Unknown decal action '{action}'. Valid actions: {string.Join(", ", ValidActions)}.",
                        errorCode = SkillParamUtil.SemanticInvalidCode,
                        retryStrategy = SkillErrorResponse.RetryFixAndRetry,
                        parameter = "action",
                        validValues = ValidActions
                    };
            }
#endif
        }

        #endregion

#if URP
        #region URP Implementation

        private static object CreateSingle(string name, string materialPath, float x, float y, float z)
        {
            Material material = null;
            if (!string.IsNullOrWhiteSpace(materialPath))
            {
                if (Validate.SafePath(materialPath, "materialPath") is object pathErr) return pathErr;
                material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (material == null)
                    return new { error = $"Material not found: {materialPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            }

            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create Decal Projector");
            go.transform.position = new Vector3(x, y, z);
            var projector = go.AddComponent<DecalProjector>();
            projector.material = material;
            WorkflowManager.SnapshotObject(go, SnapshotType.Created);

            return DescribeProjector(projector);
        }

        private static object CreateBatch(string items)
        {
            return BatchExecutor.Execute<DecalCreateBatchItem>(items, item =>
            {
                var res = CreateSingle(string.IsNullOrWhiteSpace(item.name) ? "Decal Projector" : item.name, item.materialPath, item.x, item.y, item.z);
                if (SkillResultHelper.TryGetError(res, out var errText))
                    throw new ArgumentException(errText);
                return res;
            }, item => item.name ?? "Decal Projector");
        }

        private static object GetInfoSingle(string name, int instanceId, string path, string entityId)
        {
            var projectorResult = GetProjector(name, instanceId, path, entityId);
            if (projectorResult.error != null) return projectorResult.error;
            return DescribeProjector(projectorResult.projector);
        }

        private static object FindAllDecals(int limit)
        {
            var decals = FindHelper.FindAll<DecalProjector>()
                .Take(Math.Max(1, limit))
                .Select(DescribeProjector)
                .ToArray();

            return new { success = true, count = decals.Length, decals };
        }

        private static object ConfigureDecals(
            string name, int instanceId, string path, string entityId,
            string materialPath, float? drawDistance, float? fadeScale, float? fadeFactor,
            float? startAngleFade, float? endAngleFade, string uvScale, string uvBias,
            string size, string pivot, uint? renderingLayerMask, string scaleMode,
            bool ensureRendererFeature, string assetPath, int rendererIndex, string rendererDataPath,
            string items)
        {
            object featureResult = null;
            if (ensureRendererFeature)
            {
                featureResult = URPSkills.EnsureRendererFeature("DecalRendererFeature", assetPath, rendererIndex, rendererDataPath);
                if (SkillResultHelper.TryGetError(featureResult, out _))
                    return featureResult;
            }

            bool hasBatch = !string.IsNullOrEmpty(items);
            bool hasTarget = !string.IsNullOrWhiteSpace(name) || instanceId != 0 ||
                             !string.IsNullOrWhiteSpace(path) || UnityObjectIdUtility.IsGivenEntityId(entityId);

            if (ensureRendererFeature && !hasBatch && !hasTarget)
                return featureResult;

            if (hasBatch)
                return ConfigureBatch(items);

            return ConfigureSingle(name, instanceId, path, entityId, materialPath, drawDistance, fadeScale, fadeFactor,
                startAngleFade, endAngleFade, uvScale, uvBias, size, pivot, renderingLayerMask, scaleMode);
        }

        private static object ConfigureSingle(
            string name, int instanceId, string path, string entityId,
            string materialPath, float? drawDistance, float? fadeScale, float? fadeFactor,
            float? startAngleFade, float? endAngleFade, string uvScale, string uvBias,
            string size, string pivot, uint? renderingLayerMask, string scaleMode)
        {
            var projectorResult = GetProjector(name, instanceId, path, entityId);
            if (projectorResult.error != null) return projectorResult.error;

            // Validate and parse everything before any write so rejected calls leave the projector untouched.
            Material material = null;
            if (!string.IsNullOrWhiteSpace(materialPath))
            {
                if (Validate.SafePath(materialPath, "materialPath") is object pathErr) return pathErr;
                material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                if (material == null)
                    return new { error = $"Material not found: {materialPath}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };
            }

            Vector2 parsedUvScale = default, parsedUvBias = default;
            Vector3 parsedSize = default, parsedPivot = default;
            if (!string.IsNullOrWhiteSpace(uvScale) && !TryParseVector2(uvScale, out parsedUvScale))
                return new { error = $"Invalid uvScale '{uvScale}'. Use 'x,y'." };
            if (!string.IsNullOrWhiteSpace(uvBias) && !TryParseVector2(uvBias, out parsedUvBias))
                return new { error = $"Invalid uvBias '{uvBias}'. Use 'x,y'." };
            if (!string.IsNullOrWhiteSpace(size) && !TryParseVector3(size, out parsedSize))
                return new { error = $"Invalid size '{size}'. Use 'x,y,z'." };
            if (!string.IsNullOrWhiteSpace(pivot) && !TryParseVector3(pivot, out parsedPivot))
                return new { error = $"Invalid pivot '{pivot}'. Use 'x,y,z'." };
            if (!SkillParamUtil.TryParseEnumParam<DecalScaleMode>(scaleMode, "scaleMode", out var parsedScaleMode, out var scaleModeError))
                return scaleModeError;

            var projector = projectorResult.projector;
            WorkflowManager.SnapshotObject(projector);
            Undo.RegisterCompleteObjectUndo(projector, "Modify Decal Projector");

            if (material != null) projector.material = material;
            if (drawDistance.HasValue) projector.drawDistance = drawDistance.Value;
            if (fadeScale.HasValue) projector.fadeScale = fadeScale.Value;
            if (fadeFactor.HasValue) projector.fadeFactor = fadeFactor.Value;
            if (startAngleFade.HasValue) projector.startAngleFade = startAngleFade.Value;
            if (endAngleFade.HasValue) projector.endAngleFade = endAngleFade.Value;
            if (!string.IsNullOrWhiteSpace(uvScale)) projector.uvScale = parsedUvScale;
            if (!string.IsNullOrWhiteSpace(uvBias)) projector.uvBias = parsedUvBias;
            if (!string.IsNullOrWhiteSpace(size)) projector.size = parsedSize;
            if (!string.IsNullOrWhiteSpace(pivot)) projector.pivot = parsedPivot;
            // Through the public property (URP 14 vs 17 compatibility).
            if (renderingLayerMask.HasValue) projector.renderingLayerMask = renderingLayerMask.Value;
            if (!string.IsNullOrWhiteSpace(scaleMode)) projector.scaleMode = parsedScaleMode;

            EditorUtility.SetDirty(projector);
            return DescribeProjector(projector);
        }

        private static object ConfigureBatch(string items)
        {
            if (Validate.RequiredJsonArray(items, "items") is object err) return err;

            return BatchExecutor.Execute<DecalBatchItem>(items, item =>
            {
                var result = ConfigureSingle(
                    item.name, item.instanceId, item.path, item.entityId,
                    item.materialPath, item.drawDistance, item.fadeScale, item.fadeFactor,
                    item.startAngleFade, item.endAngleFade, item.uvScale, item.uvBias,
                    item.size, item.pivot, item.renderingLayerMask, item.scaleMode);

                if (SkillResultHelper.TryGetError(result, out var errorText))
                    throw new ArgumentException(errorText);

                return result;
            }, item => item.name ?? item.path ?? item.entityId);
        }

        private static object DeleteSingle(string name, int instanceId, string path, string entityId)
        {
            var projectorResult = GetProjector(name, instanceId, path, entityId);
            if (projectorResult.error != null) return projectorResult.error;

            var go = projectorResult.projector.gameObject;
            var deletedName = go.name;
            if (!WorkflowManager.DeleteSceneObject(go))
                return new { error = $"Failed to capture and delete decal: {deletedName}" };

            return new { success = true, deleted = deletedName };
        }

        private static object DeleteBatch(string items)
        {
            return BatchExecutor.Execute<DecalLocatorBatchItem>(items, item =>
            {
                var result = DeleteSingle(item.name, item.instanceId, item.path, item.entityId);
                if (SkillResultHelper.TryGetError(result, out var errorText))
                    throw new ArgumentException(errorText);
                return result;
            }, item => item.name ?? item.path ?? item.entityId);
        }

        private static (DecalProjector projector, object error) GetProjector(string name, int instanceId, string path, string entityId)
        {
            var (go, goErr) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (goErr != null) return (null, goErr);

            var projector = go.GetComponent<DecalProjector>();
            if (projector == null)
                return (null, new { error = $"No DecalProjector on {go.name}", errorCode = SkillErrorCode.TargetNotFound.ToWireString() });

            return (projector, null);
        }

        private static object DescribeProjector(DecalProjector projector)
        {
            return new
            {
                success = true,
                name = projector.gameObject.name,
                entityId = UnityObjectIdUtility.GetEntityId(projector.gameObject),
                instanceId = UnityObjectIdUtility.GetObjectId(projector.gameObject),
                path = GameObjectFinder.GetPath(projector.gameObject),
                material = projector.material != null ? new
                {
                    name = projector.material.name,
                    path = AssetDatabase.GetAssetPath(projector.material)
                } : null,
                drawDistance = projector.drawDistance,
                fadeScale = projector.fadeScale,
                fadeFactor = projector.fadeFactor,
                startAngleFade = projector.startAngleFade,
                endAngleFade = projector.endAngleFade,
                uvScale = RenderPipelineSkillsCommon.ToSerializableValue(projector.uvScale),
                uvBias = RenderPipelineSkillsCommon.ToSerializableValue(projector.uvBias),
                size = RenderPipelineSkillsCommon.ToSerializableValue(projector.size),
                pivot = RenderPipelineSkillsCommon.ToSerializableValue(projector.pivot),
                renderingLayerMask = (uint)projector.renderingLayerMask,
                scaleMode = projector.scaleMode.ToString()
            };
        }

        private static bool TryParseVector2(string value, out Vector2 result)
        {
            result = default;
            if (!RenderPipelineSkillsCommon.TryParseVector(value, 2, out var v)) return false;
            result = new Vector2(v[0], v[1]);
            return true;
        }

        private static bool TryParseVector3(string value, out Vector3 result)
        {
            result = default;
            if (!RenderPipelineSkillsCommon.TryParseVector(value, 3, out var v)) return false;
            result = new Vector3(v[0], v[1], v[2]);
            return true;
        }

        private sealed class DecalCreateBatchItem
        {
            public string name { get; set; }
            public string materialPath { get; set; }
            public float x { get; set; }
            public float y { get; set; }
            public float z { get; set; }
        }

        private sealed class DecalLocatorBatchItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
        }

        private sealed class DecalBatchItem
        {
            public string name { get; set; }
            public string entityId { get; set; }
            public int instanceId { get; set; }
            public string path { get; set; }
            public string materialPath { get; set; }
            public float? drawDistance { get; set; }
            public float? fadeScale { get; set; }
            public float? fadeFactor { get; set; }
            public float? startAngleFade { get; set; }
            public float? endAngleFade { get; set; }
            public string uvScale { get; set; }
            public string uvBias { get; set; }
            public string size { get; set; }
            public string pivot { get; set; }
            public uint? renderingLayerMask { get; set; }
            public string scaleMode { get; set; }
        }

        #endregion
#endif
    }
}

// Producer:Betsy
