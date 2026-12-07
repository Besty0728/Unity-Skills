using UnityEngine;
using UnityEditor;
using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitySkills
{
    /// <summary>
    /// Internal ModelImporter helpers invoked by the consolidated <c>asset_import</c> skill.
    /// </summary>
    internal static class ModelSkills
    {
        /// <summary>
        /// Rejects model-import writes that could never actually land on disk before attempting them: paths
        /// under Packages/ (registry or otherwise immutable packages), and paths where
        /// AssetDatabase.MakeEditable refuses to unlock them (read-only on disk, or checkout rejected by version control).
        /// </summary>
        internal static object CheckModelAssetWritable(string assetPath, string target = null)
        {
            var normalized = assetPath.Replace('\\', '/');
            bool underPackages = normalized.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);

            if (underPackages || !AssetDatabase.MakeEditable(assetPath))
            {
                return new
                {
                    error = $"Model import settings cannot be persisted for a read-only asset: {assetPath}",
                    errorCode = SkillParamUtil.SemanticInvalidCode,
                    parameter = "assetPath",
                    reason = underPackages
                        ? "Path is under Packages/ (registry or immutable package); its .meta file cannot be written."
                        : "AssetDatabase.MakeEditable(assetPath) failed - read-only on disk or rejected by version control.",
                    suggestion = "Copy the model under Assets/ first if its import settings need to change.",
                    target = target ?? assetPath
                };
            }
            return null;
        }

        internal static object GetSettings(ModelImporter importer, string assetPath)
        {
            return new
            {
                success = true,
                importerType = "Model",
                assetPath,
                path = assetPath,
                // Scene
                globalScale = importer.globalScale,
                useFileScale = importer.useFileScale,
                importBlendShapes = importer.importBlendShapes,
                importVisibility = importer.importVisibility,
                importCameras = importer.importCameras,
                importLights = importer.importLights,
                // Mesh
                meshCompression = importer.meshCompression.ToString(),
                readable = importer.isReadable,
                isReadable = importer.isReadable,
                optimizeMeshPolygons = importer.optimizeMeshPolygons,
                optimizeMeshVertices = importer.optimizeMeshVertices,
                generateSecondaryUV = importer.generateSecondaryUV,
                generateColliders = importer.addCollider,
                // Geometry
                keepQuads = importer.keepQuads,
                weldVertices = importer.weldVertices,
                // Normals and tangents
                importNormals = importer.importNormals.ToString(),
                importTangents = importer.importTangents.ToString(),
                // Animation
                animationType = importer.animationType.ToString(),
                importAnimation = importer.importAnimation,
                // Material
                materialImportMode = importer.materialImportMode.ToString(),
                importMaterials = importer.materialImportMode != ModelImporterMaterialImportMode.None
            };
        }

        internal static object SetSettings(
            ModelImporter importer,
            string assetPath,
            float? globalScale = null,
            bool? useFileScale = null,
            bool? importBlendShapes = null,
            bool? importVisibility = null,
            bool? importCameras = null,
            bool? importLights = null,
            string meshCompression = null,
            bool? readable = null,
            bool? optimizeMeshPolygons = null,
            bool? optimizeMeshVertices = null,
            bool? generateSecondaryUV = null,
            bool? generateColliders = null,
            bool? keepQuads = null,
            bool? weldVertices = null,
            string importNormals = null,
            string importTangents = null,
            string animationType = null,
            bool? importAnimation = null,
            string materialImportMode = null,
            bool? importMaterials = null,
            string targetForError = null)
        {
            // Parse all five enums BEFORE writability check and BEFORE any mutation.
            if (!SkillParamUtil.TryParseOptionalEnum<ModelImporterMeshCompression>(meshCompression, "meshCompression", out var mc, out var mcError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<ModelImporterMeshCompression>(meshCompression, "meshCompression", targetForError)
                    : mcError;
            if (!SkillParamUtil.TryParseOptionalEnum<ModelImporterNormals>(importNormals, "importNormals", out var normals, out var normalsError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<ModelImporterNormals>(importNormals, "importNormals", targetForError)
                    : normalsError;
            if (!SkillParamUtil.TryParseOptionalEnum<ModelImporterTangents>(importTangents, "importTangents", out var tangents, out var tangentsError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<ModelImporterTangents>(importTangents, "importTangents", targetForError)
                    : tangentsError;
            if (!SkillParamUtil.TryParseOptionalEnum<ModelImporterAnimationType>(
                    animationType, "animationType", SkillParamUtil.ModelAnimationTypeAliases, out var at, out var atError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<ModelImporterAnimationType>(animationType, "animationType", SkillParamUtil.ModelAnimationTypeAliases, targetForError)
                    : atError;
            if (!SkillParamUtil.TryParseOptionalEnum<ModelImporterMaterialImportMode>(materialImportMode, "materialImportMode", out var mim, out var mimError))
                return targetForError != null
                    ? SkillParamUtil.InvalidEnumError<ModelImporterMaterialImportMode>(materialImportMode, "materialImportMode", targetForError)
                    : mimError;

            // Enum validation must happen before the writability check to avoid VCS checkout side effects on bad input.
            if (CheckModelAssetWritable(assetPath, targetForError ?? assetPath) is object writableErr)
                return writableErr;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            var changes = new List<string>();

            if (globalScale.HasValue)
            {
                importer.globalScale = globalScale.Value;
                changes.Add($"globalScale={globalScale.Value}");
            }
            if (useFileScale.HasValue)
            {
                importer.useFileScale = useFileScale.Value;
                changes.Add($"useFileScale={useFileScale.Value}");
            }
            if (importBlendShapes.HasValue)
            {
                importer.importBlendShapes = importBlendShapes.Value;
                changes.Add($"importBlendShapes={importBlendShapes.Value}");
            }
            if (importVisibility.HasValue)
            {
                importer.importVisibility = importVisibility.Value;
                changes.Add($"importVisibility={importVisibility.Value}");
            }
            if (importCameras.HasValue)
            {
                importer.importCameras = importCameras.Value;
                changes.Add($"importCameras={importCameras.Value}");
            }
            if (importLights.HasValue)
            {
                importer.importLights = importLights.Value;
                changes.Add($"importLights={importLights.Value}");
            }
            if (mc.HasValue)
            {
                importer.meshCompression = mc.Value;
                changes.Add($"meshCompression={mc.Value}");
            }
            if (readable.HasValue)
            {
                importer.isReadable = readable.Value;
                changes.Add($"readable={readable.Value}");
            }
            if (optimizeMeshPolygons.HasValue)
            {
                importer.optimizeMeshPolygons = optimizeMeshPolygons.Value;
                changes.Add($"optimizeMeshPolygons={optimizeMeshPolygons.Value}");
            }
            if (optimizeMeshVertices.HasValue)
            {
                importer.optimizeMeshVertices = optimizeMeshVertices.Value;
                changes.Add($"optimizeMeshVertices={optimizeMeshVertices.Value}");
            }
            if (generateSecondaryUV.HasValue)
            {
                importer.generateSecondaryUV = generateSecondaryUV.Value;
                changes.Add($"generateSecondaryUV={generateSecondaryUV.Value}");
            }
            if (generateColliders.HasValue)
            {
                importer.addCollider = generateColliders.Value;
                changes.Add($"generateColliders={generateColliders.Value}");
            }
            if (keepQuads.HasValue)
            {
                importer.keepQuads = keepQuads.Value;
                changes.Add($"keepQuads={keepQuads.Value}");
            }
            if (weldVertices.HasValue)
            {
                importer.weldVertices = weldVertices.Value;
                changes.Add($"weldVertices={weldVertices.Value}");
            }
            if (normals.HasValue)
            {
                importer.importNormals = normals.Value;
                changes.Add($"importNormals={normals.Value}");
            }
            if (tangents.HasValue)
            {
                importer.importTangents = tangents.Value;
                changes.Add($"importTangents={tangents.Value}");
            }
            if (at.HasValue)
            {
                importer.animationType = at.Value;
                changes.Add($"animationType={at.Value}");
            }
            if (importAnimation.HasValue)
            {
                importer.importAnimation = importAnimation.Value;
                changes.Add($"importAnimation={importAnimation.Value}");
            }
            if (mim.HasValue)
            {
                importer.materialImportMode = mim.Value;
                changes.Add($"materialImportMode={mim.Value}");
            }
            else if (importMaterials.HasValue)
            {
                importer.materialImportMode = importMaterials.Value
                    ? ModelImporterMaterialImportMode.ImportViaMaterialDescription
                    : ModelImporterMaterialImportMode.None;
                changes.Add($"materialImportMode={importer.materialImportMode}");
            }

            if (changes.Count > 0)
                importer.SaveAndReimport();

            return new
            {
                success = true,
                importerType = "Model",
                assetPath,
                path = assetPath,
                globalScale = importer.globalScale,
                importAnimation = importer.importAnimation,
                meshCompression = importer.meshCompression.ToString(),
                changesApplied = changes.Count,
                changes
            };
        }

        internal static object GetMeshInfo(string name = null, int instanceId = 0, string path = null, string assetPath = null, string entityId = null)
        {
            Mesh mesh = null;
            if (!string.IsNullOrEmpty(assetPath))
            {
                mesh = AssetDatabase.LoadAssetAtPath<Mesh>(assetPath);
                if (mesh == null)
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                    if (go != null)
                    {
                        var mf = go.GetComponentInChildren<MeshFilter>();
                        if (mf != null) mesh = mf.sharedMesh;
                        if (mesh == null)
                        {
                            var smr = go.GetComponentInChildren<SkinnedMeshRenderer>();
                            if (smr != null) mesh = smr.sharedMesh;
                        }
                    }
                }
            }
            else
            {
                var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
                if (error != null) return error;
                var mf = go.GetComponent<MeshFilter>();
                var smr = go.GetComponent<SkinnedMeshRenderer>();
                mesh = mf != null ? mf.sharedMesh : smr != null ? smr.sharedMesh : null;
            }

            if (mesh == null)
                return new { error = "No mesh found", errorCode = SkillErrorCode.TargetNotFound.ToWireString() };

            return new
            {
                success = true,
                name = mesh.name,
                vertexCount = mesh.vertexCount,
                triangles = SkillsCommon.GetTriangleCount(mesh),
                subMeshCount = mesh.subMeshCount,
                bounds = new { center = $"{mesh.bounds.center}", size = $"{mesh.bounds.size}" },
                hasNormals = mesh.normals.Length > 0,
                hasTangents = mesh.tangents.Length > 0,
                hasUV = mesh.uv.Length > 0,
                hasUV2 = mesh.uv2.Length > 0,
                hasColors = mesh.colors.Length > 0,
                blendShapeCount = mesh.blendShapeCount,
                isReadable = mesh.isReadable
            };
        }

        internal static object GetMaterialMapping(string assetPath)
        {
            if (Validate.Required(assetPath, "assetPath") is object err) return err;
            var importer = AssetImporter.GetAtPath(assetPath) as ModelImporter;
            if (importer == null)
                return new { error = $"Not a model or asset not found: {assetPath}" };

            var allAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            var materials = allAssets.OfType<Material>()
                .Select(m => new { name = m.name, shader = m.shader != null ? m.shader.name : "null" })
                .ToArray();
            var meshes = allAssets.OfType<Mesh>()
                .Select(m => new { name = m.name, vertices = m.vertexCount, triangles = SkillsCommon.GetTriangleCount(m) })
                .ToArray();

            return new
            {
                success = true,
                assetPath,
                path = assetPath,
                materialCount = materials.Length,
                materials,
                meshCount = meshes.Length,
                meshes
            };
        }

        internal static object AnimationClips(string assetPath, string clips = null)
        {
            if (Validate.Required(assetPath, "assetPath") is object err) return err;
            var importer = AssetImporter.GetAtPath(assetPath) as ModelImporter;
            if (importer == null)
                return new { error = $"Not a model or asset not found: {assetPath}" };

            if (string.IsNullOrWhiteSpace(clips))
            {
                var allAssets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
                var loadedClips = allAssets.OfType<AnimationClip>()
                    .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                    .Select(c => new
                    {
                        name = c.name,
                        length = c.length,
                        frameRate = c.frameRate,
                        wrapMode = c.wrapMode.ToString(),
                        isLooping = c.isLooping
                    }).ToArray();

                var importedClips = importer.clipAnimations;
                var clipDefs = importedClips != null
                    ? importedClips.Select(c => new { name = c.name, takeName = c.takeName, firstFrame = c.firstFrame, lastFrame = c.lastFrame, loop = c.loopTime }).ToArray()
                    : null;

                return new
                {
                    success = true,
                    assetPath,
                    path = assetPath,
                    importAnimation = importer.importAnimation,
                    clipCount = loadedClips.Length,
                    clips = loadedClips,
                    clipDefinitions = clipDefs
                };
            }

            List<ClipDef> clipList;
            try
            {
                clipList = Newtonsoft.Json.JsonConvert.DeserializeObject<List<ClipDef>>(clips, SkillsCommon.JsonSettings);
            }
            catch (Exception ex)
            {
                return new { error = $"Invalid clips JSON: {ex.Message}", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "clips" };
            }

            if (clipList == null || clipList.Count == 0)
                return new { error = "No clips provided", errorCode = SkillParamUtil.SemanticInvalidCode, parameter = "clips" };

            if (CheckModelAssetWritable(assetPath) is object writableErr) return writableErr;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            importer.clipAnimations = clipList.Select(c => new ModelImporterClipAnimation
            {
                name = c.name,
                takeName = c.takeName ?? "Take 001",
                firstFrame = c.firstFrame,
                lastFrame = c.lastFrame,
                loopTime = c.loop
            }).ToArray();
            importer.SaveAndReimport();

            return new { success = true, assetPath, path = assetPath, clipCount = clipList.Count };
        }

        internal static object Skeleton(string assetPath, string animationType = null, string avatarSetup = null, bool? optimizeGameObjects = null)
        {
            if (Validate.Required(assetPath, "assetPath") is object err) return err;
            var importer = AssetImporter.GetAtPath(assetPath) as ModelImporter;
            if (importer == null)
                return new { error = $"Not a model or asset not found: {assetPath}" };

            bool isWrite = !string.IsNullOrEmpty(animationType) || !string.IsNullOrEmpty(avatarSetup) || optimizeGameObjects.HasValue;
            if (!isWrite)
            {
                return new
                {
                    success = true,
                    assetPath,
                    path = assetPath,
                    animationType = importer.animationType.ToString(),
                    avatarSetup = importer.avatarSetup.ToString(),
                    sourceAvatar = importer.sourceAvatar != null ? importer.sourceAvatar.name : "null",
                    optimizeGameObjects = importer.optimizeGameObjects,
                    isHuman = importer.animationType == ModelImporterAnimationType.Human
                };
            }

            if (!SkillParamUtil.TryParseOptionalEnum<ModelImporterAnimationType>(
                    animationType, "animationType", SkillParamUtil.ModelAnimationTypeAliases, out var at, out var atError))
                return atError;
            if (!SkillParamUtil.TryParseOptionalEnum<ModelImporterAvatarSetup>(avatarSetup, "avatarSetup", out var avs, out var avsError))
                return avsError;

            if (CheckModelAssetWritable(assetPath) is object writableErr) return writableErr;

            var asset = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(assetPath);
            if (asset != null) WorkflowManager.SnapshotObject(asset);

            if (at.HasValue) importer.animationType = at.Value;
            if (avs.HasValue) importer.avatarSetup = avs.Value;
            if (optimizeGameObjects.HasValue) importer.optimizeGameObjects = optimizeGameObjects.Value;
            importer.SaveAndReimport();

            return new
            {
                success = true,
                assetPath,
                path = assetPath,
                animationType = importer.animationType.ToString(),
                avatarSetup = importer.avatarSetup.ToString(),
                optimizeGameObjects = importer.optimizeGameObjects,
                isHuman = importer.animationType == ModelImporterAnimationType.Human
            };
        }

        private class ClipDef
        {
            public string name { get; set; }
            public string takeName { get; set; }
            public float firstFrame { get; set; }
            public float lastFrame { get; set; }
            public bool loop { get; set; }
        }
    }
}

// Producer:Betsy
