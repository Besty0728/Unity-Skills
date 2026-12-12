using UnityEngine;
using UnityEditor;
using UnityEngine.SceneManagement;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnitySkills.Internal;

namespace UnitySkills
{
    /// <summary>
    /// Validation and cleanup skills — find issues, optimize assets, clean up the project.
    /// </summary>
    public static class ValidationSkills
    {
        private class ValidationIssue
        {
            public string type;
            public string severity;
            public string gameObject;
            public string path;
            public string message;
            public string prefabPath;
            public int count;
        }

        [UnitySkill("project_validate", "Audit project assets and the open scene, and explicitly request cleanup or repairs.",
            Category = SkillCategory.Validation, Operation = SkillOperation.Analyze | SkillOperation.Delete | SkillOperation.Query | SkillOperation.Execute | SkillOperation.Modify,
            Tags = new[] { "validation", "repair", "clean", "missing", "duplicate" })]
        [SkillAction("check_all", "Validate current scene for common issues",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "checkMissingScripts", "checkMissingPrefabs", "checkDuplicateNames", "checkEmptyGameObjects" },
            Outputs = new[] { "scene", "totalIssues", "summary", "issues" })]
        [SkillAction("missing_scripts", "Find all GameObjects with missing scripts",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "searchInPrefabs" }, Outputs = new[] { "totalFound", "objects" })]
        [SkillAction("check_empty_folders", "Find and optionally delete empty folders",
            Operation = SkillOperation.Analyze | SkillOperation.Delete, TracksWorkflow = true, MutatesAssets = true,
            RiskLevel = "medium", Params = new[] { "rootPath", "dryRun" },
            Outputs = new[] { "dryRun", "emptyFolderCount", "folders", "message" })]
        [SkillAction("unused_assets", "Find potentially unused assets",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetType", "limit" }, Outputs = new[] { "assetType", "potentiallyUnusedCount", "assets" })]
        [SkillAction("texture_sizes", "Find textures that may need optimization",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "maxRecommendedSize", "limit" },
            Outputs = new[] { "maxRecommendedSize", "largeTextureCount", "textures" })]
        [SkillAction("structure", "Get overview of project structure",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "rootPath", "maxDepth" }, Outputs = new[] { "rootPath", "assetCounts", "structure" })]
        [SkillAction("fix_missing_scripts", "Remove missing script components from GameObjects",
            Operation = SkillOperation.Execute | SkillOperation.Delete, TracksWorkflow = true, MutatesScene = true,
            RiskLevel = "medium", Params = new[] { "dryRun" },
            Outputs = new[] { "dryRun", "fixedCount", "objects", "message" })]
        [SkillAction("broken_refs", "Find null/missing object references on components in the scene",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "limit" },
            Outputs = new[] { "count", "issues" })]
        [SkillAction("mesh_colliders", "Find non-convex MeshColliders (potential performance issue)",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "limit" },
            Outputs = new[] { "count", "nonConvexColliders" })]
        [SkillAction("shader_errors", "Find shaders with compilation errors",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true, Params = new[] { "limit" },
            Outputs = new[] { "count", "shaders" })]
        [SkillAction("scan_unused_assets", "Find potentially unused assets of a specific type",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetType", "searchPath", "limit" },
            Outputs = new[] { "assetType", "potentiallyUnusedCount", "assets" })]
        [SkillAction("duplicate_files", "Find duplicate files by content hash",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetType", "searchPath", "limit" },
            Outputs = new[] { "duplicateGroupCount", "totalWastedBytes", "totalWastedMB", "groups", "skipped" })]
        [SkillAction("scene_missing_references", "Find components with missing script or asset references",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "includeInactive" },
            Outputs = new[] { "issueCount", "missingScripts", "missingReferences", "issues" })]
        [SkillAction("delete_assets", "Delete specified assets. Step 1: Call without confirmToken to preview. Step 2: Call with confirmToken to execute.",
            Operation = SkillOperation.Delete, TracksWorkflow = true, RiskLevel = "high",
            Params = new[] { "paths", "confirmToken" },
            Outputs = new[] { "action", "deletedCount", "totalMB", "confirmToken", "assetsToDelete" })]
        [SkillAction("asset_usage", "Find what objects reference a specific asset",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetPath", "limit" }, RequiredParams = new[] { "assetPath" },
            Outputs = new[] { "asset", "usedByCount", "usedBy" })]
        [SkillAction("empty_folders", "Find empty folders in the project",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "searchPath" }, Outputs = new[] { "count", "folders" })]
        [SkillAction("large_assets", "Find largest assets by file size",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "searchPath", "limit", "minSizeBytes" }, Outputs = new[] { "count", "assets" })]
        [SkillAction("delete_empty_folders", "Delete all empty folders",
            Operation = SkillOperation.Delete, TracksWorkflow = true, RiskLevel = "medium",
            Params = new[] { "searchPath" }, Outputs = new[] { "deleted", "total" })]
        [SkillAction("fix_scene_scripts", "Remove missing script components from GameObjects",
            Operation = SkillOperation.Execute | SkillOperation.Modify, TracksWorkflow = true, MutatesScene = true,
            RiskLevel = "medium", Params = new[] { "includeInactive" }, Outputs = new[] { "removedComponents" })]
        [SkillAction("dependency_tree", "Get dependency tree for an asset",
            Operation = SkillOperation.Query, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "assetPath", "recursive" }, RequiredParams = new[] { "assetPath" },
            Outputs = new[] { "assetPath", "dependencyCount", "dependencies" })]
        [SkillAction("preview_fix_missing_scripts", "Preview batch removal of missing scripts. Execute with batch_job:execute(confirmToken).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "sampleLimit" },
            Outputs = new[] { "confirmToken", "targetCount", "totalMatched", "truncated", "sampleChanges", "riskLevel" })]
        [SkillAction("standardize_naming", "Preview standardizing names by trimming whitespace and normalizing separators. Execute with batch_job:execute(confirmToken).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "separator", "sampleLimit" },
            Outputs = new[] { "confirmToken", "targetCount", "totalMatched", "truncated", "sampleChanges", "riskLevel" })]
        [SkillAction("validate_scene_objects", "Analyze scene objects for missing scripts, missing references, duplicate names, and empty objects.",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "issueLimit" }, Outputs = new[] { "summary", "scene", "missingReferences" })]
        [SkillAction("cleanup_temp", "Preview deleting temporary helper objects by common temp-name patterns. Execute with batch_job:execute(confirmToken).",
            Operation = SkillOperation.Analyze, Mode = SkillMode.SemiAuto, ReadOnly = true,
            Params = new[] { "queryJson", "patternsCsv", "sampleLimit" },
            Outputs = new[] { "confirmToken", "targetCount", "totalMatched", "truncated", "sampleChanges", "riskLevel" })]
        public static object ValidateProject(string action,
            bool checkMissingScripts = true, bool checkMissingPrefabs = true, bool checkDuplicateNames = true,
            bool checkEmptyGameObjects = false, bool searchInPrefabs = true, string rootPath = "Assets",
            bool dryRun = true, string assetType = null, int? limit = null, int maxRecommendedSize = 2048,
            int maxDepth = 2, string searchPath = "Assets", bool includeInactive = true, string[] paths = null,
            string confirmToken = null, string assetPath = null, long minSizeBytes = 0, bool recursive = true,
            [SkillParam(BatchSkills.QueryJsonNote)] string queryJson = null,
            [SkillParam("Maximum preview changes returned. Defaults to 10.")] int? sampleLimit = null,
            string separator = "_",
            int issueLimit = 100,
            [SkillParam("Comma- or semicolon-separated, case-insensitive name substrings. Defaults to temp, tmp, preview, _copy, (clone).")]
            string patternsCsv = null)
        {
            switch (action?.ToLowerInvariant())
            {
                case "check_all":
                    return ValidateScene(
                        checkMissingScripts, checkMissingPrefabs, checkDuplicateNames, checkEmptyGameObjects);
                case "missing_scripts":
                    return ValidateFindMissingScripts(searchInPrefabs);
                case "check_empty_folders":
                    return ValidateCleanupEmptyFolders(rootPath, dryRun);
                case "unused_assets":
                    return ValidateFindUnusedAssets(assetType ?? "Material", limit ?? 100);
                case "texture_sizes":
                    return ValidateTextureSizes(maxRecommendedSize, limit ?? 50);
                case "structure":
                    return ValidateProjectStructure(rootPath, maxDepth);
                case "fix_missing_scripts":
                    return ValidateFixMissingScripts(dryRun);
                case "broken_refs":
                    return ValidateMissingReferences(limit ?? 50);
                case "mesh_colliders":
                    return ValidateMeshColliderConvex(limit ?? 50);
                case "shader_errors":
                    return ValidateShaderErrors(limit ?? 50);
                case "scan_unused_assets":
                    return CleanerSkills.CleanerFindUnusedAssets(assetType ?? "Material", searchPath, limit ?? 100);
                case "duplicate_files":
                    return CleanerSkills.CleanerFindDuplicates(assetType ?? "Texture2D", searchPath, limit ?? 50);
                case "scene_missing_references":
                    return CleanerSkills.CleanerFindMissingReferences(includeInactive);
                case "delete_assets":
                    return CleanerSkills.CleanerDeleteAssets(paths, confirmToken);
                case "asset_usage":
                    return CleanerSkills.CleanerGetAssetUsage(assetPath, limit ?? 50);
                case "empty_folders":
                    return CleanerSkills.CleanerFindEmptyFolders(searchPath);
                case "large_assets":
                    return CleanerSkills.CleanerFindLargeAssets(searchPath, limit ?? 20, minSizeBytes);
                case "delete_empty_folders":
                    return CleanerSkills.CleanerDeleteEmptyFolders(searchPath);
                case "fix_scene_scripts":
                    return CleanerSkills.CleanerFixMissingScripts(includeInactive);
                case "dependency_tree":
                    return CleanerSkills.CleanerGetDependencyTree(assetPath, recursive);
                case "preview_fix_missing_scripts":
                    return BatchSkills.BatchFixMissingScripts(queryJson, sampleLimit ?? BatchSkills.DefaultSampleLimit);
                case "standardize_naming":
                    return BatchSkills.BatchStandardizeNaming(queryJson, separator, sampleLimit ?? BatchSkills.DefaultSampleLimit);
                case "validate_scene_objects":
                    return BatchSkills.BatchValidateSceneObjects(issueLimit);
                case "cleanup_temp":
                    return BatchSkills.BatchCleanupTempObjects(queryJson, patternsCsv, sampleLimit ?? BatchSkills.DefaultSampleLimit);
                default:
                    return new { error = $"Unknown project_validate action: {action}." };
            }
        }

        public static object ValidateScene(bool checkMissingScripts = true, bool checkMissingPrefabs = true, bool checkDuplicateNames = true, bool checkEmptyGameObjects = false)
        {
            var issues = new List<ValidationIssue>();
            var scene = SceneManager.GetActiveScene();
            var allObjects = FindHelper.FindAll<GameObject>();

            if (checkMissingScripts)
            {
                foreach (var go in allObjects)
                {
                    var components = go.GetComponents<Component>();
                    for (int i = 0; i < components.Length; i++)
                    {
                        if (components[i] == null)
                        {
                            issues.Add(new ValidationIssue
                            {
                                type = "MissingScript",
                                severity = "Error",
                                gameObject = go.name,
                                path = GameObjectFinder.GetPath(go),
                                message = $"Missing script at component index {i}"
                            });
                        }
                    }
                }
            }

            if (checkMissingPrefabs)
            {
                foreach (var go in allObjects)
                {
                    if (PrefabUtility.IsPrefabAssetMissing(go))
                    {
                        issues.Add(new ValidationIssue
                        {
                            type = "MissingPrefab",
                            severity = "Warning",
                            gameObject = go.name,
                            path = GameObjectFinder.GetPath(go),
                            message = "Prefab asset is missing"
                        });
                    }
                }
            }

            if (checkDuplicateNames)
            {
                var nameGroups = allObjects.GroupBy(go => go.name).Where(g => g.Count() > 1);
                foreach (var group in nameGroups)
                {
                    issues.Add(new ValidationIssue
                    {
                        type = "DuplicateName",
                        severity = "Info",
                        gameObject = group.Key,
                        count = group.Count(),
                        message = $"{group.Count()} objects share the name '{group.Key}'"
                    });
                }
            }

            if (checkEmptyGameObjects)
            {
                foreach (var go in allObjects)
                {
                    var components = go.GetComponents<Component>();
                    if (components.Length == 1 && go.transform.childCount == 0) // Transform only
                    {
                        issues.Add(new ValidationIssue
                        {
                            type = "EmptyGameObject",
                            severity = "Info",
                            gameObject = go.name,
                            path = GameObjectFinder.GetPath(go),
                            message = "GameObject has no components (except Transform) and no children"
                        });
                    }
                }
            }

            var summary = new
            {
                errors = issues.Count(i => i.severity == "Error"),
                warnings = issues.Count(i => i.severity == "Warning"),
                info = issues.Count(i => i.severity == "Info")
            };

            return new
            {
                scene = scene.name,
                totalIssues = issues.Count,
                summary,
                issues = issues.Select(i => new { i.type, i.severity, i.gameObject, i.path, i.message, i.count }).ToArray()
            };
        }

        public static object ValidateFindMissingScripts(bool searchInPrefabs = true)
        {
            var results = new List<object>();

            var sceneObjects = FindHelper.FindAll<GameObject>();
            foreach (var go in sceneObjects)
            {
                var components = go.GetComponents<Component>();
                var missingCount = components.Count(c => c == null);
                if (missingCount > 0)
                {
                    results.Add(new
                    {
                        source = "Scene",
                        gameObject = go.name,
                        path = GameObjectFinder.GetPath(go),
                        missingCount
                    });
                }
            }

            if (searchInPrefabs)
            {
                var prefabGuids = AssetDatabase.FindAssets("t:Prefab");
                foreach (var guid in prefabGuids)
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) continue;

                    var allChildren = prefab.GetComponentsInChildren<Transform>(true);
                    foreach (var t in allChildren)
                    {
                        var components = t.gameObject.GetComponents<Component>();
                        var missingCount = components.Count(c => c == null);
                        if (missingCount > 0)
                        {
                            results.Add(new
                            {
                                source = "Prefab",
                                prefabPath = path,
                                gameObject = t.name,
                                missingCount
                            });
                        }
                    }
                }
            }

            return new { totalFound = results.Count, objects = results };
        }

        public static object ValidateCleanupEmptyFolders(string rootPath = "Assets", bool dryRun = true)
        {
            if (Validate.SafePath(rootPath, "rootPath") is object pathErr) return pathErr;

            var emptyFolders = new List<string>();
            FindEmptyFolders(rootPath, emptyFolders);

            if (!dryRun && emptyFolders.Count > 0)
            {
                // Delete in reverse order (deepest first) to handle nested empty folders
                var sorted = emptyFolders.OrderByDescending(f => f.Length).ToList();
                foreach (var folder in sorted)
                {
                    if (Directory.Exists(folder))
                    {
                        WorkflowManager.DeleteAssetToTrash(folder);
                    }
                }
            }

            return new
            {
                success = true,
                dryRun,
                emptyFolderCount = emptyFolders.Count,
                folders = emptyFolders,
                message = dryRun ? "Dry run - no folders deleted" : $"Deleted {emptyFolders.Count} empty folders"
            };
        }

        private static void FindEmptyFolders(string path, List<string> emptyFolders)
        {
            if (!Directory.Exists(path)) return;

            var subDirectories = Directory.GetDirectories(path);
            foreach (var subDir in subDirectories)
            {
                FindEmptyFolders(subDir, emptyFolders);
            }

            var files = Directory.GetFiles(path);
            var directories = Directory.GetDirectories(path);

            // Determine whether the folder is empty (a folder with only .meta files doesn't count as having content)
            var hasRealFiles = files.Any(f => !f.EndsWith(".meta"));
            var hasSubDirs = directories.Length > 0;

            if (!hasRealFiles && !hasSubDirs)
            {
                emptyFolders.Add(path.Replace("\\", "/"));
            }
        }

        public static object ValidateFindUnusedAssets(string assetType = "Material", int limit = 100)
        {
            var filter = $"t:{assetType}";
            var guids = AssetDatabase.FindAssets(filter);
            var candidatePaths = new HashSet<string>(
                guids.Select(AssetDatabase.GUIDToAssetPath).Where(p => !string.IsNullOrEmpty(p)),
                System.StringComparer.OrdinalIgnoreCase);

            // Pre-build a dependency index: collect every path that's depended on by any asset
            var allGuids = AssetDatabase.FindAssets("t:Object", new[] { "Assets" });
            var referencedPaths = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var g in allGuids)
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(g);
                if (string.IsNullOrEmpty(assetPath)) continue;
                foreach (var dep in AssetDatabase.GetDependencies(assetPath, true))
                {
                    if (dep != assetPath && candidatePaths.Contains(dep))
                        referencedPaths.Add(dep);
                }
            }

            // Pick out candidates that aren't in the referenced set
            var potentiallyUnused = new List<object>();
            foreach (var path in candidatePaths)
            {
                if (potentiallyUnused.Count >= limit) break;
                if (referencedPaths.Contains(path)) continue;

                var asset = AssetDatabase.LoadMainAssetAtPath(path);
                potentiallyUnused.Add(new
                {
                    path,
                    name = asset?.name,
                    type = asset?.GetType().Name
                });
            }

            return new
            {
                assetType,
                potentiallyUnusedCount = potentiallyUnused.Count,
                note = "These assets may still be used via scripts or Resources.Load",
                assets = potentiallyUnused
            };
        }

        public static object ValidateTextureSizes(int maxRecommendedSize = 2048, int limit = 50)
        {
            var largeTextures = new List<object>();
            var guids = AssetDatabase.FindAssets("t:Texture2D");

            foreach (var guid in guids)
            {
                if (largeTextures.Count >= limit) break;

                var path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                if (texture == null) continue;

                if (texture.width > maxRecommendedSize || texture.height > maxRecommendedSize)
                {
                    largeTextures.Add(new
                    {
                        path,
                        name = texture.name,
                        width = texture.width,
                        height = texture.height,
                        maxTextureSize = importer.maxTextureSize,
                        format = texture.format.ToString(),
                        recommendation = $"Consider reducing to {maxRecommendedSize}x{maxRecommendedSize} or smaller"
                    });
                }
            }

            return new
            {
                maxRecommendedSize,
                largeTextureCount = largeTextures.Count,
                textures = largeTextures
            };
        }

        public static object ValidateProjectStructure(string rootPath = "Assets", int maxDepth = 2)
        {
            var structure = GetFolderStructure(rootPath, 0, maxDepth);

            var assetCounts = new Dictionary<string, int>();
            var commonTypes = new[] { "Material", "Prefab", "Script", "Texture2D", "AudioClip", "Scene", "Shader" };
            
            foreach (var type in commonTypes)
            {
                var count = AssetDatabase.FindAssets($"t:{type}", new[] { rootPath }).Length;
                assetCounts[type] = count;
            }

            return new
            {
                rootPath,
                assetCounts,
                structure
            };
        }

        private static object GetFolderStructure(string path, int depth, int maxDepth)
        {
            if (!Directory.Exists(path) || depth >= maxDepth)
                return null;

            var subDirs = Directory.GetDirectories(path)
                .Select(d => new DirectoryInfo(d))
                .Select(d => new
                {
                    name = d.Name,
                    fileCount = Directory.GetFiles(d.FullName).Count(f => !f.EndsWith(".meta")),
                    children = depth < maxDepth - 1 ? GetFolderStructure(d.FullName, depth + 1, maxDepth) : null
                })
                .ToArray();

            return subDirs;
        }

        public static object ValidateFixMissingScripts(bool dryRun = true)
        {
            var fixedObjects = new List<object>();
            var sceneObjects = FindHelper.FindAll<GameObject>();

            foreach (var go in sceneObjects)
            {
                var missingCount = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
                if (missingCount > 0)
                {
                    fixedObjects.Add(new
                    {
                        gameObject = go.name,
                        path = GameObjectFinder.GetPath(go),
                        missingCount
                    });

                    if (!dryRun)
                    {
                        WorkflowManager.SnapshotObject(go);
                        Undo.RegisterCompleteObjectUndo(go, "Remove Missing Scripts");
                        GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go);
                    }
                }
            }

            return new
            {
                success = true,
                dryRun,
                fixedCount = fixedObjects.Count,
                message = dryRun ? "Dry run - no scripts removed" : $"Removed missing scripts from {fixedObjects.Count} objects",
                objects = fixedObjects
            };
        }
        public static object ValidateMissingReferences(int limit = 50)
        {
            var results = new List<object>();
            foreach (var go in FindHelper.FindAll<GameObject>())
            {
                if (results.Count >= limit) break;
                foreach (var comp in go.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    var so = new SerializedObject(comp);
                    var prop = so.GetIterator();
                    while (prop.NextVisible(true))
                    {
                        if (UnityObjectIdUtility.HasMissingObjectReference(prop))
                        {
                            results.Add(new { gameObject = go.name, path = GameObjectFinder.GetPath(go),
                                component = comp.GetType().Name, property = prop.propertyPath });
                            break;
                        }
                    }
                }
            }
            return new { success = true, count = results.Count, issues = results };
        }

        public static object ValidateMeshColliderConvex(int limit = 50)
        {
            var colliders = FindHelper.FindAll<MeshCollider>()
                .Where(mc => !mc.convex)
                .Take(limit)
                .Select(mc => new { gameObject = mc.gameObject.name, path = GameObjectFinder.GetPath(mc.gameObject),
                    vertexCount = mc.sharedMesh != null ? mc.sharedMesh.vertexCount : 0 })
                .ToArray();
            return new { success = true, count = colliders.Length, nonConvexColliders = colliders };
        }

        public static object ValidateShaderErrors(int limit = 50)
        {
            var guids = AssetDatabase.FindAssets("t:Shader");
            var errors = new List<object>();
            foreach (var guid in guids)
            {
                if (errors.Count >= limit) break;
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (shader == null) continue;
                int msgCount = UnityEditor.ShaderUtil.GetShaderMessageCount(shader);
                if (msgCount > 0)
                    errors.Add(new { name = shader.name, path, errorCount = msgCount });
            }
            return new { success = true, count = errors.Count, shaders = errors };
        }
    }
}

// Producer:Betsy
