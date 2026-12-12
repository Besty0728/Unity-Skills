using UnityEngine;
using UnityEditor;
using System.Linq;
using System.Collections.Generic;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Optimization skills: batch operations like texture compression settings.
    /// </summary>
    public static class OptimizationSkills
    {
        [UnitySkill("project_optimize", "Measure scene and asset cost, configure compression and LOD, and preview common optimizations.",
            Category = SkillCategory.Optimization, Operation = SkillOperation.Analyze | SkillOperation.Execute | SkillOperation.Modify | SkillOperation.Query | SkillOperation.Create,
            Tags = new[] { "optimize", "compression", "lod", "materials", "performance" })]
        [SkillAction("analyze_scene", "Analyze scene for performance bottlenecks (high-poly meshes, excessive materials)",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "polyThreshold", "materialThreshold" },
            Outputs = new[] { "totalRenderers", "totalTriangles", "totalMaterialSlots", "issueCount", "issues" })]
        [SkillAction("textures", "Optimize texture settings (maxSize, compression). Returns list of modified textures. limit caps how many textures are modified; 0 means no cap.",
            Operation = SkillOperation.Execute | SkillOperation.Modify, MutatesAssets = true,
            Params = new[] { "maxTextureSize", "enableCrunch", "compressionQuality", "filter", "limit" },
            Outputs = new[] { "count", "message", "modified" })]
        [SkillAction("meshes", "Set mesh compression for 3D models",
            Operation = SkillOperation.Execute | SkillOperation.Modify, MutatesAssets = true,
            Params = new[] { "compressionLevel", "filter" }, Outputs = new[] { "count", "compression", "modified" })]
        [SkillAction("audio", "Batch set audio compression. compressionFormat: PCM/Vorbis/ADPCM. loadType: DecompressOnLoad/CompressedInMemory/Streaming",
            Operation = SkillOperation.Execute | SkillOperation.Modify, TracksWorkflow = true, MutatesAssets = true,
            Params = new[] { "compressionFormat", "loadType", "quality", "filter" },
            Outputs = new[] { "count", "compressionFormat", "loadType", "modified" })]
        [SkillAction("static_flags", "Get static flags of a GameObject",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "name", "instanceId", "path", "entityId" }, RequiresInput = new[] { "gameObject" },
            Outputs = new[] { "gameObject", "flags", "isStatic" })]
        [SkillAction("set_static_flags", "Set static flags on GameObjects. flags: comma-separated, from ContributeGI/OccluderStatic/OccludeeStatic/BatchingStatic/ReflectionProbeStatic plus the deprecated NavigationStatic/OffMeshLinkGeneration. Everything = the five non-deprecated flags (the two navigation ones must be named explicitly); Nothing = clear all",
            Operation = SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "flags", "includeChildren", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "gameObject", "flags", "affectedCount" })]
        [SkillAction("lod", "Add or configure LOD Group. lodDistances: comma-separated screen-relative heights (e.g. '0.6,0.3,0.1')",
            Operation = SkillOperation.Modify | SkillOperation.Create, TracksWorkflow = true, MutatesScene = true,
            Params = new[] { "name", "instanceId", "path", "lodDistances", "entityId" },
            RequiresInput = new[] { "gameObject" }, Outputs = new[] { "gameObject", "lodLevels", "distances" })]
        [SkillAction("duplicate_materials", "Find materials with identical shader and properties",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "limit" },
            Outputs = new[] { "duplicateGroups", "groups" })]
        [SkillAction("overdraw", "Analyze transparent objects that may cause overdraw",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "limit" },
            Outputs = new[] { "transparentObjectCount", "objects" })]
        [SkillAction("large_assets", "Find assets exceeding a size threshold (in KB)",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "thresholdKB", "assetType", "limit" }, Outputs = new[] { "threshold", "count", "assets" })]
        [SkillAction("replace_material", "Preview replacing materials in batch. Execute with batch_job:execute(confirmToken).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "materialPath", "sampleLimit" }, RequiredParams = new[] { "materialPath" },
            Outputs = new[] { "confirmToken", "targetCount", "totalMatched", "truncated", "sampleChanges", "riskLevel" })]
        [SkillAction("set_render_layer", "Preview setting GameObject layers in batch. Execute with batch_job:execute(confirmToken).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "layer", "recursive", "sampleLimit" }, RequiredParams = new[] { "layer" },
            Outputs = new[] { "confirmToken", "targetCount", "totalMatched", "truncated", "sampleChanges", "riskLevel" })]
        public static object OptimizeProject(string action,
            int polyThreshold = 10000, int materialThreshold = 5, int maxTextureSize = 2048, bool enableCrunch = true,
            int compressionQuality = 50, string filter = "", int? limit = null, string compressionLevel = "Medium",
            string compressionFormat = "Vorbis", string loadType = "CompressedInMemory", float quality = 0.5f,
            string name = null, int instanceId = 0, string path = null, string entityId = null,
            string flags = "Everything", bool includeChildren = false, string lodDistances = "0.6,0.3,0.1",
            int thresholdKB = 1024, string assetType = "", string queryJson = null, string materialPath = null,
            [SkillParam("Maximum preview changes returned. Defaults to 10.")] int? sampleLimit = null,
            string layer = null, bool recursive = false)
        {
            switch (action?.ToLowerInvariant())
            {
                case "analyze_scene":
                    return OptimizeAnalyzeScene(polyThreshold, materialThreshold);
                case "textures":
                    return OptimizeTextures(maxTextureSize, enableCrunch, compressionQuality, filter, limit ?? 0);
                case "meshes":
                    return OptimizeMeshCompression(compressionLevel, filter);
                case "audio":
                    return OptimizeAudioCompression(compressionFormat, loadType, quality, filter);
                case "static_flags":
                    return OptimizeGetStaticFlags(name, instanceId, path, entityId);
                case "set_static_flags":
                    return OptimizeSetStaticFlags(name, instanceId, path, flags, includeChildren, entityId);
                case "lod":
                    return OptimizeSetLodGroup(name, instanceId, path, lodDistances, entityId);
                case "duplicate_materials":
                    return OptimizeFindDuplicateMaterials(limit ?? 50);
                case "overdraw":
                    return OptimizeAnalyzeOverdraw(limit ?? 50);
                case "large_assets":
                    return OptimizeFindLargeAssets(thresholdKB, assetType, limit ?? 50);
                case "replace_material":
                    return BatchSkills.BatchReplaceMaterial(queryJson, materialPath, sampleLimit ?? BatchSkills.DefaultSampleLimit);
                case "set_render_layer":
                    return BatchSkills.BatchSetRenderLayer(queryJson, layer, recursive, sampleLimit ?? BatchSkills.DefaultSampleLimit);
                default:
                    return new { error = $"Unknown project_optimize action: {action}." };
            }
        }

        public static object OptimizeTextures(int maxTextureSize = 2048, bool enableCrunch = true, int compressionQuality = 50, string filter = "", int limit = 0)
        {
            var guids = AssetDatabase.FindAssets("t:Texture2D " + filter);
            var modified = new List<object>();

            foreach (var guid in guids)
            {
                if (limit > 0 && modified.Count >= limit) break;

                var path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                bool changed = false;

                if (importer.maxTextureSize > maxTextureSize)
                {
                    importer.maxTextureSize = maxTextureSize;
                    changed = true;
                }

                if (importer.textureCompression != TextureImporterCompression.Compressed)
                {
                    // Only compress the Default type, to avoid breaking textures like UI ones that have special import requirements
                    if (importer.textureType == TextureImporterType.Default) 
                    {
                         importer.textureCompression = TextureImporterCompression.Compressed;
                         changed = true;
                    }
                }

                if (enableCrunch && importer.crunchedCompression != true)
                {
                     if (importer.textureType == TextureImporterType.Default)
                     {
                        importer.crunchedCompression = true;
                        importer.compressionQuality = compressionQuality;
                        changed = true;
                     }
                }

                if (changed)
                {
                    importer.SaveAndReimport();
                    modified.Add(new { path, name = System.IO.Path.GetFileName(path) });
                }
            }

            return new
            {
                success = true,
                count = modified.Count,
                message = $"Optimized {modified.Count} textures",
                modified
            };
        }

        public static object OptimizeMeshCompression(string compressionLevel = "Medium", string filter = "")
        {
            // Must not fall back to Medium on an invalid value: that would silently reimport
            // every model in the project at a compression level nobody asked for, which is the
            // most expensive possible outcome of an enum parse failure. Reject outright instead.
            if (!SkillParamUtil.TryParseRequiredEnum<ModelImporterMeshCompression>(compressionLevel, "compressionLevel", out var comp, out var compError))
                return compError;

            var guids = AssetDatabase.FindAssets("t:Model " + filter);
            var modified = new List<object>();

            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null) continue;

                if (importer.meshCompression != comp)
                {
                    importer.meshCompression = comp;
                    importer.SaveAndReimport();
                    modified.Add(new { path, name = System.IO.Path.GetFileName(path) });
                }
            }

            return new
            {
                success = true,
                count = modified.Count,
                compression = comp.ToString(),
                modified
            };
        }

        public static object OptimizeAnalyzeScene(int polyThreshold = 10000, int materialThreshold = 5)
        {
            var renderers = FindHelper.FindAll<Renderer>();
            var issues = new List<object>();
            int totalTris = 0, totalMats = 0;

            foreach (var r in renderers)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    int tris = SkillsCommon.GetTriangleCount(mf.sharedMesh);
                    totalTris += tris;
                    if (tris > polyThreshold)
                        issues.Add(new { type = "HighPoly", gameObject = r.name, path = GameObjectFinder.GetPath(r.gameObject), triangles = tris });
                }
                int matCount = r.sharedMaterials.Length;
                totalMats += matCount;
                if (matCount > materialThreshold)
                    issues.Add(new { type = "ExcessiveMaterials", gameObject = r.name, path = GameObjectFinder.GetPath(r.gameObject), materialCount = matCount });
            }

            return new { success = true, totalRenderers = renderers.Length, totalTriangles = totalTris, totalMaterialSlots = totalMats, issueCount = issues.Count, issues };
        }

        public static object OptimizeFindLargeAssets(int thresholdKB = 1024, string assetType = "", int limit = 50)
        {
            var filter = string.IsNullOrEmpty(assetType) ? "" : $"t:{assetType}";
            var guids = AssetDatabase.FindAssets(filter);
            var large = new List<object>();

            foreach (var guid in guids)
            {
                if (large.Count >= limit) break;
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/")) continue;
                var fullPath = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), path);
                if (!System.IO.File.Exists(fullPath)) continue;
                var sizeKB = (int)(new System.IO.FileInfo(fullPath).Length / 1024);
                if (sizeKB >= thresholdKB)
                    large.Add(new { path, sizeKB, name = System.IO.Path.GetFileName(path) });
            }

            return new { success = true, threshold = $"{thresholdKB}KB", count = large.Count, assets = large };
        }

        public static object OptimizeSetStaticFlags(string name = null, int instanceId = 0, string path = null, string flags = "Everything", bool includeChildren = false, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            // StaticEditorFlags doesn't declare Everything or Nothing members, so a plain enum
            // parse would reject this skill's own documented default value, "Everything".
            // TryParseFlagsParam adds these two aliases, accepts a comma-separated list of the
            // real members, and rejects values carrying undeclared bits.
            if (!SkillParamUtil.TryParseFlagsParam<StaticEditorFlags>(flags, "flags", out var staticFlags, out var flagsError))
                return flagsError;

            var targets = new List<GameObject> { go };
            if (includeChildren)
                targets.AddRange(go.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject));

            foreach (var t in targets)
            {
                Undo.RecordObject(t, "Set Static Flags");
                GameObjectUtility.SetStaticEditorFlags(t, staticFlags);
            }

            return new { success = true, gameObject = go.name, flags = staticFlags.ToString(), affectedCount = targets.Count };
        }

        public static object OptimizeGetStaticFlags(string name = null, int instanceId = 0, string path = null, string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var flags = GameObjectUtility.GetStaticEditorFlags(go);
            return new { success = true, gameObject = go.name, flags = flags.ToString(), isStatic = go.isStatic };
        }

        public static object OptimizeAudioCompression(string compressionFormat = "Vorbis", string loadType = "CompressedInMemory", float quality = 0.5f, string filter = "")
        {
            if (!SkillParamUtil.TryParseRequiredEnum<AudioCompressionFormat>(compressionFormat, "compressionFormat", out var cf, out var cfError))
                return cfError;
            if (!SkillParamUtil.TryParseRequiredEnum<AudioClipLoadType>(loadType, "loadType", out var lt, out var ltError))
                return ltError;

            var guids = AssetDatabase.FindAssets("t:AudioClip " + filter);
            var modified = new List<object>();

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var guid in guids)
                {
                    var p = AssetDatabase.GUIDToAssetPath(guid);
                    var importer = AssetImporter.GetAtPath(p) as AudioImporter;
                    if (importer == null) continue;
                    var ss = importer.defaultSampleSettings;
                    if (ss.compressionFormat == cf && ss.loadType == lt) continue;
                    ss.compressionFormat = cf;
                    ss.loadType = lt;
                    ss.quality = Mathf.Clamp01(quality);
                    importer.defaultSampleSettings = ss;
                    importer.SaveAndReimport();
                    modified.Add(new { path = p });
                }
            }
            finally { AssetDatabase.StopAssetEditing(); AssetDatabase.Refresh(); }

            return new { success = true, count = modified.Count, compressionFormat, loadType, modified };
        }

        public static object OptimizeFindDuplicateMaterials(int limit = 50)
        {
            var guids = AssetDatabase.FindAssets("t:Material");
            var matInfos = new List<(string path, string key)>();

            foreach (var guid in guids)
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(p);
                if (mat == null || mat.shader == null) continue;
                var colorStr = TryGetMaterialColorString(mat);
                matInfos.Add((p, mat.shader.name + "|" + colorStr + "|" + mat.renderQueue));
            }

            var duplicates = matInfos.GroupBy(m => m.key).Where(g => g.Count() > 1).Take(limit)
                .Select(g => new { shader = g.Key.Split('|')[0], count = g.Count(), paths = g.Select(m => m.path).ToArray() }).ToArray();

            return new { success = true, duplicateGroups = duplicates.Length, groups = duplicates, note = "Comparison is approximate (color/texture similarity). Manual review recommended." };
        }

        /// <summary>
        /// The color component of the duplicate-material identification key.
        ///
        /// <para>Cannot use <c>HasProperty</c> as the guard: it returns true for a same-named
        /// property of <em>any</em> type. The many hidden/Decal shaders in URP projects
        /// ("Hidden/…", plus decal shaders where <c>_Color</c> isn't a color type) make
        /// <c>GetColor</c> throw the native error "Material doesn't have a color property".
        /// That error is engine-logged rather than thrown, so no outer <c>try/catch</c> can
        /// catch it — a purely read-only analysis would flood the console red, one line per
        /// material scanned across the whole project.</para>
        ///
        /// <para><c>Material.HasColor</c> asks the question that actually needs asking
        /// ("does a property of type Color exist under this name"), and is the official guard
        /// provided for this scenario. Every Unity version this package supports has this API —
        /// not just checked against docs, but verified in practice against the
        /// UnityEngine.CoreModule shipped with 2022.3 and 6000.3. The catch is kept as a
        /// fallback for when a shader is mid-reimport.</para>
        /// </summary>
        private static string TryGetMaterialColorString(Material mat)
        {
            foreach (var prop in new[] { "_Color", "_BaseColor" })
            {
                if (!HasReadableColor(mat, prop)) continue;
                try { return mat.GetColor(prop).ToString(); }
                catch { /* shader was swapped out mid-scan */ }
            }
            return "none";
        }

        /// <summary>
        /// The guard itself is pulled out separately as a testable seam: the property that must
        /// hold is that a same-named property of the wrong type returns false here, while
        /// <c>HasProperty</c> returns true — this can be asserted against any built-in shader
        /// without triggering the console error described above.
        /// </summary>
        internal static bool HasReadableColor(Material mat, string propertyName) =>
            mat != null && !string.IsNullOrEmpty(propertyName) && mat.HasColor(propertyName);

        public static object OptimizeAnalyzeOverdraw(int limit = 50)
        {
            var renderers = FindHelper.FindAll<Renderer>();
            var transparent = new List<object>();

            foreach (var r in renderers)
            {
                if (transparent.Count >= limit) break;
                foreach (var mat in r.sharedMaterials)
                {
                    if (mat != null && mat.renderQueue >= 2500)
                    {
                        transparent.Add(new { gameObject = r.name, path = GameObjectFinder.GetPath(r.gameObject), material = mat.name, renderQueue = mat.renderQueue, shader = mat.shader != null ? mat.shader.name : "null" });
                        break;
                    }
                }
            }

            return new { success = true, transparentObjectCount = transparent.Count, objects = transparent };
        }

        public static object OptimizeSetLodGroup(string name = null, int instanceId = 0, string path = null, string lodDistances = "0.6,0.3,0.1", string entityId = null)
        {
            var (go, error) = GameObjectFinder.FindOrError(name, instanceId, path, entityId: entityId);
            if (error != null) return error;

            var distanceParts = lodDistances.Split(',');
            var distances = new List<float>();
            foreach (var part in distanceParts)
            {
                if (!float.TryParse(part.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float dist))
                    return new { error = $"Invalid LOD distance value: '{part.Trim()}'" };
                distances.Add(dist);
            }
            var lodGroup = go.GetComponent<LODGroup>();
            if (lodGroup == null)
                lodGroup = Undo.AddComponent<LODGroup>(go);
            else
                Undo.RecordObject(lodGroup, "Set LOD Group");

            var renderers = go.GetComponentsInChildren<Renderer>();
            var lods = new LOD[distances.Count + 1];
            for (int i = 0; i < distances.Count; i++)
                lods[i] = new LOD(distances[i], i == 0 ? renderers : new Renderer[0]);
            lods[distances.Count] = new LOD(0, new Renderer[0]);

            lodGroup.SetLODs(lods);
            lodGroup.RecalculateBounds();

            return new { success = true, gameObject = go.name, lodLevels = lods.Length, distances = lodDistances };
        }
    }
}

// Producer:Betsy
